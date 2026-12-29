using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Path = System.IO.Path;

namespace Kadraj.Export
{
    /// <summary>
    /// The sheet over the editor: what the file shall be like, how far it is, and what has become of it. On the left there is
    /// always the video as one gets it, and below it, in large figures, what comes out. Only this editor has to wait for it;
    /// the other windows of Kadraj can be used meanwhile.
    /// </summary>
    sealed class ExportPanel : Grid
    {
        /// <summary>What has become of an export.</summary>
        public sealed class Outcome
        {
            public string File;
            /// <summary>Not the name that was chosen, see Exporter.Place.</summary>
            public bool HasOtherName;
            /// <summary>Bytes; negative: nobody knows</summary>
            public long Length = -1;
            public double Seconds;
            /// <summary>The subtitles beside it, or why there are none. Both null: nobody wanted them.</summary>
            public string Subtitles, SubtitleProblem;
            /// <summary>What Kadraj has chosen itself, because the file had to be small. 0: it is as the user wanted it.</summary>
            public int Width, Height, Fps;
        }

        const double Wide = 760, PictureWidth = 320, Edge = 24, Gap = 28;
        /// <summary>So much of the edge belongs to what scrolls: the bar stands there, beside what can be chosen.</summary>
        const double BarRoom = 18;
        /// <summary>The title bar of the editor stays in front of everything: the sheet keeps out of its way.</summary>
        const double TitleBar = 60;
        /// <summary>Around what scrolls, so that the ring of what has the keyboard is not cut off.</summary>
        const double RingRoom = 4, SideRoom = 8;
        static Task<int> hevc;

        readonly EditorModel model;
        readonly VideoPicture picture = new VideoPicture();
        /// <summary>What stands beside the picture.</summary>
        readonly Border page = new Border { Margin = new Thickness(SideRoom, RingRoom, BarRoom, RingRoom) };
        readonly Figure size = new Figure(Text.Get("Çözünürlük")), length = new Figure(Text.Get("Süre")), bytes = new Figure("");
        readonly Stack figures, buttons = Ui.Row(10);
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        PreviewPlayer player;

        // Settings
        readonly FrameworkElement settings, limitRow, qualityRow, fpsRow, message, loop;
        readonly FormatTile[] formats;
        readonly Segments limit, quality, fps;
        /// <summary>Who allows so much.</summary>
        readonly TextBlock limitOf = Ui.Text("", 13, null, Theme.Text2);
        readonly TextBlock messageSign = Ui.Icon("", 15), messageText = Ui.Note("", 14), formatNote = Ui.Note(""), limitNote = Ui.Note(""), qualityNote = Ui.Note("");
        readonly ToggleButton subtitles;
        bool wasCancelled;
        /// <summary>The highest picture that this computer can write as HEVC.</summary>
        int hevcRows = int.MaxValue;
        Button begin;

        // Running
        TextBlock stage, remaining;
        ProgressDisc disc;
        string destination;
        Task work;
        CancellationTokenSource cancel;
        readonly Stopwatch watch = new Stopwatch();
        volatile float progress;

        /// <summary>The sheet is to disappear.</summary>
        public event Action Closed;
        public bool IsRunning { get; private set; }
        /// <summary>For the automatic tests: where the file went, or why not.</summary>
        public string Result { get; private set; }
        public string Problem { get; private set; }
        /// <summary>For the automatic tests: the destination, instead of asking for it.</summary>
        public static Func<string> Robot;

        public ExportPanel(EditorModel model)
        {
            this.model = model;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);

            formats = new[]
            {
                Tile(ExportFormat.Mp4H264, "MP4", Text.Get("Her yerde açılır"), Text.Get("H.264 ile sıkıştırılır; bütün telefonlar, bilgisayarlar ve siteler açar.")),
                Tile(ExportFormat.Mp4HEVC, "MP4 HEVC", Text.Get("Daha küçük dosya"), Text.Get("Aynı görüntü daha az yer kaplar; eski telefon ve bilgisayarlarda açılmayabilir.")),
                Tile(ExportFormat.Gif, "GIF", Text.Get("Sessiz, kısa döngü"), Text.Get("Birkaç saniyelik anlar için; uzun kayıtta dosya çok büyür."))
            };
            UniformGrid kinds = Ui.OneStop(new UniformGrid { Rows = 1, Margin = new Thickness(-5, 18, -5, 0) });
            foreach (FormatTile t in formats) kinds.Children.Add(Ui.Margin(t, 5, 0, 5, 0));
            AutomationProperties.SetName(kinds, Text.Get("Biçim"));

            string[] limits = Array.ConvertAll(ChatCopy.Limits, l => l + " MB");
            limit = new Segments(new[] { Text.Get("Sınırsız"), limits[0], limits[1], limits[2], limits[3] }, -1) { Height = 40 };
            limit.Changed += i => Change(e => e.SizeLimit = i == 0 ? 0 : ChatCopy.Limits[i - 1]);
            AutomationProperties.SetName(limit, Text.Get("Dosya boyutu"));
            limitRow = Ui.Column(8, Ui.Row(12, Ui.Stretch(Ui.Text(Text.Get("Dosya boyutu"), 14.5, FontWeights.Bold)), limitOf), limit);
            quality = new Segments(Titles.Names<ExportQuality>(Titles.Of), -1) { Width = 272 };
            fps = new Segments(new[] { "30 fps", "60 fps" }, -1) { Width = 152 };
            foreach (ExportQuality q in Enum.GetValues(typeof(ExportQuality))) quality.Explain((int)q, GoodFor(q));
            quality.Changed += i => Change(e => e.Quality = (ExportQuality)i);
            fps.Changed += i => Change(e => e.Fps = i == 0 ? 30 : 60);
            qualityRow = Row(Text.Get("Kalite"), quality);
            fpsRow = Ui.Explain(Row(Text.Get("Kare hızı"), fps), Text.Get("Saniyedeki görüntü sayısı. 60 daha akıcı görünür."));
            // Room for two lines, whatever there is to say: the rows below stay where they are.
            qualityNote.MinHeight = 2 * qualityNote.LineHeight;

            subtitles = Ui.Switch(Text.Get("Altyazı dosyası"), false, on => Change(e => e.SubtitleFile = on));
            subtitles.Content = Ui.Column(1, Ui.Text(Text.Get("Altyazı dosyası"), 14.5, FontWeights.Bold), Ui.Note(Text.Get("Videonun yanına .srt olarak konur; YouTube'a ayrıca yükleyebilirsin.")));
            loop = Ui.Column(0, Fact(Glyph.Muted, Text.Get("Ses içermez")), Fact(Glyph.Refresh, Text.Get("Sonsuz döngüde oynar")), Fact(Glyph.FullScreen, Text.Get("En fazla 960 piksel, saniyede 15 kare")),
                Ui.Margin(Ui.Note(Text.Get("Birkaç saniyelik anlar için; uzun kayıtta dosya çok büyür.")), 0, 10, 0, 0));
            messageSign.VerticalAlignment = VerticalAlignment.Top;
            messageSign.Margin = new Thickness(0, 3, 0, 0);
            message = Ui.Row(9, messageSign, Ui.Stretch(messageText));
            settings = Ui.Column(0, Heading(Text.Get("Dışa Aktar")), Ui.Margin(message, 0, 8, 0, 0), kinds, Ui.Margin(formatNote, 0, 8, 0, 0),
                Ui.Margin(limitRow, 0, 18, 0, 0), Ui.Margin(limitNote, 0, 7, 0, 0), Ui.Margin(qualityRow, 0, 18, 0, 0),
                Ui.Margin(qualityNote, 0, 7, 0, 0), Ui.Margin(fpsRow, 0, 12, 0, 0), Ui.Margin(subtitles, 0, 14, 0, 0), Ui.Margin(loop, 0, 16, 0, 0));

            ScrollViewer scroller = new ScrollViewer { Content = page, Focusable = false, Margin = new Thickness(Gap - SideRoom, -RingRoom, -BarRoom, -RingRoom) };
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PictureWidth) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(scroller, 1);
            body.Children.Add(picture);
            body.Children.Add(scroller);
            figures = Ui.Row(30, size.All, length.All, bytes.All);
            figures.HorizontalAlignment = HorizontalAlignment.Left;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.VerticalAlignment = VerticalAlignment.Center;
            Grid footer = new Grid { MinHeight = 48, Margin = new Thickness(0, Edge - 2, 0, 0) };
            footer.Children.Add(figures);
            footer.Children.Add(buttons);
            SetRow(footer, 1);
            Grid sheet = new Grid();
            sheet.RowDefinitions.Add(new RowDefinition());
            sheet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sheet.Children.Add(body);
            sheet.Children.Add(footer);
            Border surface = new Border
            {
                Width = Wide, CornerRadius = new CornerRadius(24), Padding = new Thickness(Edge, Edge, Edge, Edge - 2), Margin = new Thickness(12, TitleBar + 6, 12, 12),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = sheet
            };
            Theme.Paint(surface, Border.BackgroundProperty, Theme.Card);
            Children.Add(new Border { Background = Theme.Brush(0xB8000000) });
            Children.Add(surface);

            Loaded += delegate
            {
                Watch(true);
                picture.Hold();
            };
            Unloaded += delegate { Watch(false); };
            timer.Tick += delegate { UpdateProgress(); };
            model.Changed += UpdateSettings;
            ShowSettings(false);
            LookForHevc();
        }

        /// <summary>The video as the editor shows it at this moment. It may still be on its way.</summary>
        void Watch(bool on)
        {
            EditorWindow editor = on ? Window.GetWindow(this) as EditorWindow : null;
            if (player != null) player.Changed -= ShowPicture;
            player = editor != null ? editor.Player : null;
            if (player != null) player.Changed += ShowPicture;
            ShowPicture();
        }

        void ShowPicture()
        {
            picture.Show(player != null ? player.Picture : null, Scene.Aspect(model.Project));
        }

        public void Close()
        {
            if (IsRunning) return;
            timer.Stop();
            model.Changed -= UpdateSettings;
            Action closed = Closed;
            Closed = null;
            if (closed != null) closed();
        }

        /// <summary>The Escape key. While something is written it does nothing: that would be too easy to do by mistake.</summary>
        public void Escape()
        {
            Close();
        }

        /// <param name="main">What the Return key does; null: nothing</param>
        void ShowPage(FrameworkElement content, bool hasFigures, Button main, params Button[] others)
        {
            KeepHeight();
            page.Child = content;
            Motion.From(page, OpacityProperty, 0, 0.16);
            Ui.Show(figures, hasFigures);
            buttons.Children.Clear();
            if (main != null) buttons.Children.Add(main);
            foreach (Button b in others) buttons.Children.Add(b);
            if (main == null) return;
            main.IsDefault = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { if (main.IsVisible) main.Focus(); });
        }

        /// <summary>The sheet does not get smaller while it is open: so it does not jump from one page to the next.</summary>
        void KeepHeight()
        {
            page.MinHeight = Math.Max(page.MinHeight, page.ActualHeight);
        }

        static Button Action(string title, Action action, string style = "Button")
        {
            Button b = Ui.Button(title, action, style);
            b.Height = 42;
            b.MinWidth = 92;
            b.Padding = new Thickness(20, 0, 20, 0);
            Look.SetRadius(b, new CornerRadius(21));
            return b;
        }

        static TextBlock Heading(string text)
        {
            TextBlock t = Ui.Text(text, 22, FontWeights.ExtraBold);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        // ------------------------------------------------------------------ Settings

        /// <summary>Not every computer can write HEVC. Finding out takes a moment.</summary>
        async void LookForHevc()
        {
            if (hevc == null)
                hevc = Task.Run(delegate
                {
                    try
                    {
                        using (Gpu gpu = new Gpu()) return VideoEncoder.MostRows(gpu, VideoCodec.Hevc);
                    }
                    catch (Exception e)
                    {
                        CrashLog.Write(e);
                        return 0;
                    }
                });
            hevcRows = await hevc;
            UpdateSettings();
        }

        FormatTile Tile(ExportFormat format, string name, string words, string tip)
        {
            return new FormatTile(words, name, Titles.Of(format), tip, delegate { if (model.Project.Export.Format != format) Change(e => e.Format = format); });
        }

        static FrameworkElement Row(string title, Segments choice)
        {
            AutomationProperties.SetName(choice, title);
            choice.Height = 40;
            return Ui.Row(12, Ui.Stretch(Ui.Text(title, 14.5, FontWeights.Bold)), choice);
        }

        static UIElement Fact(string glyph, string text)
        {
            Stack row = Ui.Row(10, new Border { Width = 20, Child = Ui.Icon(glyph, 15, Theme.Text2) }, Ui.Text(text));
            row.Height = 40;
            return row;
        }

        static string GoodFor(ExportQuality q)
        {
            switch (q)
            {
                case ExportQuality.Hd720: return Text.Get("Küçük dosya; mesajla göndermek için yeter.");
                case ExportQuality.Fhd1080: return Text.Get("Çoğu ekran ve paylaşım için en iyi seçim.");
                case ExportQuality.Qhd1440: return Text.Get("Büyük ekranda daha net; dosya da büyür.");
                default: return Text.Get("En net görüntü, en büyük dosya.");
            }
        }

        public void ShowSettings(bool wasCancelled)
        {
            this.wasCancelled = wasCancelled;
            begin = Action(Text.Get("Dışa Aktar…"), Begin, "AccentButton");
            ShowPage(settings, true, begin, Action(Text.Get("Vazgeç"), Close));
            UpdateSettings();
        }

        void Change(Action<ExportSettings> change)
        {
            model.Update(Text.Get("Dışa aktarma ayarı"), p => change(p.Export), false);
        }

        void UpdateSettings()
        {
            // The other pages show what has been written, whatever happens to the video meanwhile.
            if (page.Child != settings) return;
            KeepHeight();
            ExportSettings e = model.Project.Export;
            bool isGif = e.Format == ExportFormat.Gif, hasContent = model.Duration > 0.01, isLimited = Exporter.IsLimited(model.Project);
            bool isTooLong = isLimited && Fit.IsTooLong(e.SizeLimit * Exporter.Megabyte, model.Duration);
            for (int i = 0; i < formats.Length; i++) formats[i].IsChecked = i == (int)e.Format;
            formats[(int)ExportFormat.Mp4HEVC].IsEnabled = hevcRows > 0;
            quality.Selected = (int)e.Quality;
            fps.Selected = e.Fps == 30 ? 0 : e.Fps == 60 ? 1 : -1;
            subtitles.IsChecked = e.SubtitleFile;
            int known = Array.IndexOf(ChatCopy.Limits, e.SizeLimit);
            limit.Selected = e.SizeLimit <= 0 ? 0 : known < 0 ? -1 : known + 1;
            limitOf.Text = !isLimited ? "" : e.SizeLimit == 20 ? Text.Get("Discord, ücretsiz") : e.SizeLimit == 50 ? "Discord Nitro Basic" : "";
            Say(limitNote, isTooLong ? Fit.WhyTooLong(e.SizeLimit * Exporter.Megabyte) : isLimited ? Text.Get("Kadraj klibe bakar, bu boyuta sığan en iyi çözünürlüğü seçer.") : null);
            Theme.Paint(limitNote, TextBlock.ForegroundProperty, isTooLong ? Theme.Orange : Theme.Text2);
            foreach (UIElement row in new UIElement[] { limitRow, fpsRow }) Ui.Show(row, !isGif);
            foreach (UIElement row in new UIElement[] { qualityRow, qualityNote }) Ui.Show(row, !isGif && !isLimited);
            Ui.Show(subtitles, !isGif && model.Speech.Spoken != null);
            Ui.Show(loop, isGif);

            double side = Exporter.LongSide(model.Project), shown, drawn;
            int width, height;
            Scene.CanvasSize(model.Project, side, out width, out height);
            Say(formatNote, isGif ? null
                : hevcRows == 0 ? Text.Get("Bu bilgisayarda HEVC kodlayıcı yok; videolar H.264 ile oluşturulur.")
                : e.Format == ExportFormat.Mp4HEVC && height > hevcRows ? Text.Get("Bu bilgisayar bu boyutta HEVC oluşturamıyor; video H.264 ile oluşturulur.") : null);
            qualityNote.Text = Exporter.IsEnlarged(model.Project, out shown, out drawn) ? Text.Format("Kaydın gösterilen bölümü %@ px genişliğinde; videoda %@ px'e büyütülür, bu onu keskinleştirmez.", shown, drawn)
                : side + 0.5 < Exporter.LongSideOf(e.Quality) ? Text.Format("Kayıt çözünürlüğü daha düşük olduğu için çıktı %@ px ile sınırlanır.", side) : GoodFor(e.Quality);

            Say(messageText, !hasContent ? Text.Get("Dışa aktarılacak içerik yok. Zaman çizelgesinde en az bir klip bulunmalı.")
                : wasCancelled ? Text.Get("Dışa aktarma iptal edildi.") : null);
            Ui.Show(message, messageText.Text.Length > 0);
            messageSign.Text = hasContent ? Glyph.Info : Glyph.Warning;
            Theme.Paint(messageSign, TextBlock.ForegroundProperty, hasContent ? Theme.Text2 : Theme.Orange);
            begin.IsEnabled = hasContent && !isTooLong;

            picture.Say(FileName(model.Project.Name) + Extension, null);
            size.Value.Text = width + " × " + height;
            size.Title.Text = isLimited ? Text.Get("En yüksek çözünürlük") : Text.Get("Çözünürlük");
            length.Value.Text = Format.Clock(model.Project.OutputDuration);
            bytes.Value.Text = isLimited ? Text.Format("en fazla %@", e.SizeLimit + " MB") : "≈ " + Format.FileSize(Exporter.Estimate(model.Project));
            bytes.Title.Text = isLimited ? Text.Get("Dosya boyutu") : Text.Get("Tahmini boyut");
            Ui.Show(bytes.All, true);
        }

        static void Say(TextBlock note, string text)
        {
            note.Text = text ?? "";
            Ui.Show(note, text != null);
        }

        // ------------------------------------------------------------------ Where to

        void Begin()
        {
            model.Pause();
            string path = Robot != null ? Robot() : AskForDestination();
            if (path != null) Start(path);
        }

        string AskForDestination()
        {
            return Destination.Ask(Window.GetWindow(this), Text.Get("Dışa Aktar"), FileName(model.Project.Name) + Extension, Extension, Extension == ".gif" ? Text.Get("GIF görüntüsü") : Text.Get("MP4 videosu"));
        }

        string Extension { get { return model.Project.Export.Format == ExportFormat.Gif ? ".gif" : ".mp4"; } }

        /// <summary>Longer ones are cut: with all the folders in front of it, a path may only have 259 characters.</summary>
        const int LongestName = 100;

        /// <summary>The name of the project as the name of a file.</summary>
        public static string FileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            // Not in the middle of an emoji
            if (name.Length > LongestName) name = name.Substring(0, char.IsHighSurrogate(name[LongestName - 1]) ? LongestName - 1 : LongestName);
            name = name.Trim().TrimEnd('.', ' ').TrimStart('.');
            if (name.Length == 0) return Text.Get("Kadraj Kaydı");
            // "CON.mp4" is still the console.
            string start = name.Split('.')[0].ToUpperInvariant();
            bool isDevice = Array.IndexOf(new[] { "CON", "PRN", "AUX", "NUL" }, start) >= 0
                || start.Length == 4 && (start.StartsWith("COM") || start.StartsWith("LPT")) && char.IsDigit(start[3]);
            return isDevice ? "Kadraj " + name : name;
        }

        // ------------------------------------------------------------------ Running

        async void Start(string path)
        {
            destination = path;
            Result = Problem = null;
            IsRunning = true;
            progress = 0;
            cancel = new CancellationTokenSource();
            CancellationToken token = cancel.Token;
            watch.Restart();
            ShowRunning(path);
            UpdateProgress();
            timer.Start();

            Project project = model.Project;
            RecordingEvents events = model.Events;
            // A new text may arrive while the video is written; the corrections of this project belong to this one.
            SpokenText spoken = events.Spoken;
            string folder = model.Folder;
            ExportSettings last = Json.Copy(project.Export);
            // Small enough for a chat is what this one has to be, not the next one.
            last.SizeLimit = 0;
            Settings.Shared.LastExport = last;
            Settings.Shared.Save();
            Outcome outcome = new Outcome();
            Action<int, int, int> sized = null;
            if (Exporter.IsLimited(project)) sized = delegate(int width, int height, int rate)
            {
                outcome.Width = width;
                outcome.Height = height;
                outcome.Fps = rate;
            };
            work = Task.Run(delegate
            {
                // The user was asked about it, but not about a file that somebody puts there while it is being written: that
                // stays, and this one gets another name.
                bool isThere = File.Exists(path);
                outcome.File = Exporter.Run(project, events, folder, path, v => progress = (float)v, token, isThere, sized);
                outcome.HasOtherName = outcome.File != path;
                try
                {
                    outcome.Subtitles = SubtitleFile.WriteBeside(outcome.File, isThere && !outcome.HasOtherName, project, spoken);
                }
                catch (Exception e)
                {
                    // The video is there, and it is what took so long.
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    outcome.SubtitleProblem = e.Message.Trim();
                }
            });
            bool wasCancelled = false;
            try
            {
                await work;
                Result = outcome.File;
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                Problem = e.Message;
            }
            watch.Stop();
            timer.Stop();
            IsRunning = false;
            ShowInTaskbar(TaskbarItemProgressState.None);
            if (Closed == null) return;         // the window is gone
            if (wasCancelled) ShowSettings(true);
            else if (Problem != null) ShowFailed(Problem);
            else
            {
                outcome.Seconds = watch.Elapsed.TotalSeconds;
                try
                {
                    outcome.Length = new FileInfo(outcome.File).Length;
                }
                catch (IOException) { }
                ShowFinished(outcome);
            }
            Window window = Window.GetWindow(this);
            if (!wasCancelled && window != null && !window.IsActive && !KadrajWindow.IsTest) Desktop.Flash(((KadrajWindow)window).Handle);
        }

        /// <summary>Ends a running export and returns once its files are closed.</summary>
        public void Stop()
        {
            Task ending = StopSoon();
            if (ending == null) return;
            try
            {
                ending.Wait(10000);
            }
            catch (AggregateException) { }
        }

        /// <summary>Ends a running export without waiting for it. The unfinished file is deleted before the task is over.</summary>
        /// <returns>Null: nothing was running.</returns>
        public Task StopSoon()
        {
            if (!IsRunning) return null;
            Closed = null;
            cancel.Cancel();
            IsRunning = false;          // the rest of Start() runs later
            return work;
        }

        void ShowInTaskbar(TaskbarItemProgressState state)
        {
            Window window = Window.GetWindow(this);
            if (window == null) return;
            try
            {
                if (window.TaskbarItemInfo == null) window.TaskbarItemInfo = new TaskbarItemInfo();
                window.TaskbarItemInfo.ProgressState = state;
                window.TaskbarItemInfo.ProgressValue = progress;
            }
            catch (Exception e)
            {
                // There is no taskbar while Explorer starts again. The video does not wait for that.
                if (!(e is NotImplementedException || e is COMException)) throw;
            }
        }

        /// <summary>The page while a file is written. It says what it is told by ShowProgress: the tests show it without writing anything.</summary>
        public void ShowRunning(string path)
        {
            destination = path;
            disc = Ui.Centered(new ProgressDisc());
            stage = Centered(Ui.Text("", 17, FontWeights.ExtraBold));
            remaining = Centered(Ui.Text("", 14, null, Theme.Text2));
            TextBlock note = Ui.Note(Text.Get("Bu sırada kütüphaneyi kullanabilir, yeni bir kayıt başlatabilirsin."));
            note.TextAlignment = TextAlignment.Center;
            note.MaxWidth = 228;
            Theme.Paint(note, TextBlock.ForegroundProperty, Theme.Text3);
            Button stop = null;
            stop = Action(Text.Get("İptal"), delegate
            {
                cancel.Cancel();
                stop.IsEnabled = false;
                UpdateProgress();
            });
            picture.Say(Path.GetFileName(path), path);
            // The Return key does nothing: what has taken long would be gone too easily.
            ShowPage(Ui.Middle(Ui.Column(0, disc, Ui.Margin(stage, 0, 16, 0, 0), Ui.Margin(remaining, 0, 3, 0, 0), Ui.Margin(note, 0, 14, 0, 0))), true, null, stop);
        }

        static TextBlock Centered(TextBlock t)
        {
            t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }

        void UpdateProgress()
        {
            ShowProgress(progress, watch.Elapsed.TotalSeconds, cancel.IsCancellationRequested);
            ShowInTaskbar(TaskbarItemProgressState.Normal);
        }

        /// <param name="share">0 ... 1</param>
        /// <param name="passed">Seconds since it began</param>
        public void ShowProgress(double share, double passed, bool isStopping)
        {
            double p = Maths.Clamp(share, 0, 1);
            disc.Value = p;
            stage.Text = isStopping ? Text.Get("Durduruluyor…") : p < 0.001 ? Text.Get("Hazırlanıyor…") : Text.Get("Dışa aktarılıyor…");
            AutomationProperties.SetName(disc, stage.Text);
            remaining.Text = p < 0.02 ? Text.Get("Kalan süre hesaplanıyor…") : Text.Format("Kalan süre: %@", Format.Roughly(passed * (1 - p) / p));
            remaining.Opacity = isStopping ? 0 : 1;
        }

        // ------------------------------------------------------------------ Afterwards

        /// <summary>What has become of it, beside its sign: a tick that is green, or an orange warning.</summary>
        static UIElement Verdict(string glyph, Brush color, Brush ink, string text)
        {
            Grid sign = new Grid { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Top };
            sign.Children.Add(Theme.Paint(new Ellipse(), Shape.FillProperty, color));
            sign.Children.Add(Ui.Icon(glyph, 20, ink));
            return Ui.Row(14, sign, Ui.Stretch(Ui.Middle(Heading(text))));
        }

        public void ShowFinished(Outcome o)
        {
            destination = o.File;
            string place = Path.GetDirectoryName(o.File), folder = Path.GetFileName(place);
            TextBlock about = Ui.Text(Text.Format("“%@” klasöründe", folder.Length > 0 ? folder : place) + " · " + Text.Format("%@ sürdü", Format.Roughly(o.Seconds)) + (o.Fps > 0 ? " · " + o.Fps + " fps" : ""), 14, null, Theme.Text2);
            about.ToolTip = o.File;
            TextBlock name = Ui.Note(Text.Get("Aynı adlı eski dosya başka bir programda açık olduğu için video bu adla kaydedildi.")), beside = Ui.Note("");
            Ui.Show(name, o.HasOtherName);
            Say(beside, o.Subtitles != null ? Text.Format("Altyazı dosyası yanında: %@", Path.GetFileName(o.Subtitles)) : o.SubtitleProblem != null ? Text.Format("Altyazı dosyası kaydedilemedi: %@", o.SubtitleProblem) : null);
            Button copy = null;
            copy = Next(Text.Get("Kopyala"), delegate { Copy(copy); }, Glyph.Copy);
            Ui.Explain(copy, Text.Get("Dosyayı panoya kopyalar; bir klasöre ya da sohbete yapıştırabilirsin."));

            picture.Say(Path.GetFileName(o.File), o.File);
            if (o.Width > 0) size.Value.Text = o.Width + " × " + o.Height;
            size.Title.Text = Text.Get("Çözünürlük");
            bytes.Value.Text = Format.FileSize(o.Length);
            bytes.Title.Text = Text.Get("Dosya boyutu");
            Ui.Show(bytes.All, o.Length >= 0);
            picture.Hold();
            ShowPage(Ui.Middle(Ui.Column(0, Verdict(Glyph.Check, Theme.On, Theme.Knob, Text.Get("Dışa aktarma tamamlandı")), Ui.Margin(about, 0, 12, 0, 0), Ui.Margin(beside, 0, 4, 0, 0), Ui.Margin(name, 0, 4, 0, 0),
                Ui.Margin(Ui.Column(8, Next(Text.Get("Oynat"), Play, Glyph.Play), Next(Text.Get("Klasörde Göster"), delegate { ProjectStore.Reveal(destination); }, Glyph.Folder), copy), 0, 18, 0, 0))),
                true, Action(Text.Get("Kapat"), Close, "AccentButton"), Action(Text.Get("Yeniden Dışa Aktar"), delegate { ShowSettings(false); }));
        }

        /// <summary>What one may want to do with the file: as wide as the page.</summary>
        static Button Next(string title, Action action, string glyph)
        {
            Button b = Ui.Button("", action);
            Say(b, title, glyph);
            b.Height = 46;
            b.Padding = new Thickness(16, 0, 16, 0);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.FocusVisualStyle = Theme.Style("RoundedFocus");
            Look.SetRadius(b, new CornerRadius(14));
            return Theme.Paint(b, Control.BackgroundProperty, Theme.Fill);
        }

        void Play()
        {
            try
            {
                Outside.Open(destination);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                // No program for such files, or the user did not choose one.
                Dialog.Tell(Window.GetWindow(this), Text.Get("Video açılamadı"), e.Message);
            }
            catch (FileNotFoundException e)
            {
                Dialog.Tell(Window.GetWindow(this), Text.Get("Video açılamadı"), e.Message);
            }
        }

        async void Copy(Button b)
        {
            if (!Ui.CopyFile(destination)) return;          // the button still says "copy"
            Say(b, Text.Get("Kopyalandı"), Glyph.Check);
            await Task.Delay(1800);
            Say(b, Text.Get("Kopyala"), Glyph.Copy);
        }

        /// <summary>The signs stand below each other in a column of their own.</summary>
        static void Say(Button b, string title, string glyph)
        {
            Ui.SetContent(b, title, glyph);
            Stack row = (Stack)b.Content;
            TextBlock sign = (TextBlock)row.Children[0];
            row.Spacing = 12;
            sign.FontSize = 16;
            sign.Width = 20;
        }

        public void ShowFailed(string problem)
        {
            TextBlock text = Ui.Note(problem, 14);
            text.LineHeight = 21;
            Theme.Paint(text, TextBlock.ForegroundProperty, Theme.Text);
            ShowPage(Ui.Middle(Ui.Column(16, Verdict(Glyph.Warning, Theme.Orange, Theme.Ink, Text.Get("Dışa aktarma başarısız oldu")), text)), false,
                Action(Text.Get("Tekrar Dene"), delegate { Start(destination); }, "AccentButton"), Action(Text.Get("Ayarlara Dön"), delegate { ShowSettings(false); }), Action(Text.Get("Kapat"), Close));
        }
    }
}
