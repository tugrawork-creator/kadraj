using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
    /// The sheet over the editor: what the file shall be like, how far it is, and what has become of it. Only this editor
    /// has to wait for it; the other windows of Kadraj can be used meanwhile.
    /// </summary>
    sealed class ExportPanel : Grid
    {
        static Task<int> hevc;

        readonly EditorModel model;
        readonly Border body = new Border { Padding = new Thickness(20, 18, 20, 18) };
        readonly Grid footer = new Grid { Margin = new Thickness(20, 13, 20, 14) };
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };

        // Settings
        Segments format, limit, quality, fps;
        TextBlock formatNote, limitNote, qualityNote;
        UIElement limitField, qualityField, fpsField, empty, subtitleField;
        ToggleButton subtitles;
        Action updateSummary;
        Button begin;
        /// <summary>The highest picture that this computer can write as HEVC.</summary>
        int hevcRows = int.MaxValue;

        // Running
        TextBlock stage, percent, remaining;
        ProgressBar bar;
        string destination, subtitleFile, subtitleProblem;
        /// <summary>What Kadraj has chosen itself, because the file had to be small</summary>
        volatile string chosen;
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
            Children.Add(new Border { Background = Theme.Brush(0xA807070B) });

            Border sign = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = Theme.Gradient(0xFF4B97FF, 0xFF1F6FEB), Child = Ui.Icon(Glyph.Share, 17)
            };
            TextBlock name = Ui.Text(model.Project.Name, 12.5, null, Theme.Text2);
            Stack header = Ui.Row(12, sign, Ui.Stretch(Ui.Middle(Ui.Column(1, Ui.Text(Text.Get("Dışa Aktar"), 16, FontWeights.SemiBold), name))));
            header.Margin = new Thickness(20, 16, 20, 15);
            Border surface = new Border
            {
                Width = 460, CornerRadius = new CornerRadius(Theme.PanelRadius), Background = Theme.Brush(0xFA1C1C27), BorderBrush = Theme.Rim, BorderThickness = new Thickness(1),
                Child = Ui.Column(0, header, Line(), body, Line(), footer)
            };
            // The shadow is a thing of its own, so that it is not drawn anew whenever the bar moves.
            Border shadow = new Border
            {
                CornerRadius = surface.CornerRadius, Background = Brushes.Black, CacheMode = new BitmapCache(),
                Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 18, Direction = 270, Opacity = 0.6, Color = Colors.Black }
            };
            Grid sheet = new Grid();
            sheet.Children.Add(shadow);
            sheet.Children.Add(surface);
            Children.Add(Ui.Centered(sheet));

            timer.Tick += delegate { UpdateProgress(); };
            model.Changed += UpdateSettings;
            ShowSettings(false);
            LookForHevc();
        }

        static Rectangle Line()
        {
            return new Rectangle { Height = 1, Fill = Theme.Brush(0x17FFFFFF) };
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

        /// <param name="left">null = nothing there</param>
        /// <param name="buttons">The last one is the one for the Return key.</param>
        void ShowPage(UIElement content, UIElement left, params Button[] buttons)
        {
            body.Child = content;
            footer.Children.Clear();
            Stack row = Ui.Row(8);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            // Given with the main one last, shown in Windows' order, as Dialog shows its buttons: the main one first.
            for (int i = buttons.Length - 1; i >= 0; i--) row.Children.Add(buttons[i]);
            if (left != null)
            {
                ((FrameworkElement)left).HorizontalAlignment = HorizontalAlignment.Left;
                footer.Children.Add(left);
            }
            footer.Children.Add(row);
            if (buttons.Length == 0) return;
            Button first = buttons[buttons.Length - 1];
            first.IsDefault = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { if (first.IsVisible) first.Focus(); });
        }

        static Button Action(string title, Action action, string style = "Button", double width = 84)
        {
            Button b = Ui.Button(title, action, style);
            b.MinWidth = width;
            return b;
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

        void ShowSettings(bool wasCancelled)
        {
            format = new Segments(Titles.Names<ExportFormat>(Titles.Of), -1);
            string[] limits = Array.ConvertAll(ChatCopy.Limits, l => l + " MB");
            limit = new Segments(new[] { Text.Get("Sınırsız"), limits[0], limits[1], limits[2], limits[3] }, -1);
            quality = new Segments(Titles.Names<ExportQuality>(Titles.Of), -1);
            fps = new Segments(new[] { "30 fps", "60 fps" }, -1);
            format.Changed += i => Change(e => e.Format = (ExportFormat)i);
            limit.Changed += i => Change(e => e.SizeLimit = i == 0 ? 0 : ChatCopy.Limits[i - 1]);
            quality.Changed += i => Change(e => e.Quality = (ExportQuality)i);
            fps.Changed += i => Change(e => e.Fps = i == 0 ? 30 : 60);
            formatNote = Ui.Note("", 11.5);
            limitNote = Ui.Note("", 11.5);
            qualityNote = Ui.Note("", 11.5);
            limitField = Field(Text.Get("Dosya boyutu"), limit, limitNote);
            qualityField = Field(Text.Get("Kalite"), quality, qualityNote);
            fpsField = Field(Text.Get("Kare hızı"), fps, null);
            subtitles = Ui.Switch(Text.Get("Altyazı dosyası"), false, on => Change(e => e.SubtitleFile = on));
            subtitles.FontSize = 12.5;
            subtitleField = Ui.Column(3, subtitles, Ui.Note(Text.Get("Videonun yanına .srt olarak konur; YouTube'a ayrıca yükleyebilirsin."), 11.5));
            empty = Banner(Glyph.Warning, Text.Get("Dışa aktarılacak içerik yok. Zaman çizelgesinde en az bir klip bulunmalı."));
            begin = Action(Text.Get("Dışa Aktar…"), Begin, "AccentButton", 112);
            ShowPage(Ui.Column(16,
                wasCancelled ? Banner(Glyph.Info, Text.Get("Dışa aktarma iptal edildi. Ayarları değiştirip yeniden deneyebilirsin.")) : null,
                Field(Text.Get("Biçim"), format, formatNote), limitField, qualityField, fpsField, subtitleField, Summary(), empty),
                null, Action(Text.Get("Vazgeç"), Close), begin);
            UpdateSettings();
        }

        static UIElement Field(string title, Segments choice, TextBlock note)
        {
            AutomationProperties.SetName(choice, title);
            return Ui.Column(7, Ui.Text(title, 12.5, null, Theme.Text2), choice, note);
        }

        static Border Banner(string glyph, string text)
        {
            TextBlock sign = Ui.Icon(glyph, 14, Theme.Orange);
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 2, 0, 0);
            TextBlock note = Ui.Note(text, 12);
            note.Foreground = Theme.Text;
            return new Border { Background = Theme.Brush(0x1FFFA94D), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10), Child = Ui.Row(9, sign, Ui.Stretch(note)) };
        }

        UIElement Summary()
        {
            TextBlock size = Value(), length = Value(), rate = Value(), bytes = Value();
            updateSummary = delegate
            {
                Project p = model.Project;
                int width, height;
                Scene.CanvasSize(p, Exporter.LongSide(p), out width, out height);
                size.Text = Exporter.IsLimited(p) ? Text.Format("en fazla %@", width + " × " + height + " px") : width + " × " + height + " px";
                length.Text = Format.Clock(p.OutputDuration);
                rate.Text = Exporter.IsLimited(p) ? Text.Format("en fazla %@", Exporter.Fps(p) + " fps") : Exporter.Fps(p) + " fps";
                bytes.Text = Exporter.IsLimited(p) ? Text.Format("en fazla %@", p.Export.SizeLimit + " MB") : "≈ " + Format.FileSize(Exporter.Estimate(p));
            };
            return new Border
            {
                Background = Theme.Brush(0x0DFFFFFF), BorderBrush = Theme.Brush(0x14FFFFFF), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(13, 11, 13, 12),
                Child = Ui.Column(8, Row(Glyph.FullScreen, Text.Get("Çözünürlük"), size), Row(Glyph.Timer, Text.Get("Süre"), length), Row(Glyph.Film, Text.Get("Kare hızı"), rate),
                    Row(Glyph.Save, Text.Get("Tahmini boyut"), bytes))
            };
        }

        static TextBlock Value()
        {
            return Ui.Text("", 12.5);
        }

        static UIElement Row(string glyph, string title, TextBlock value)
        {
            return Ui.Row(9, new Border { Width = 16, Child = Ui.Icon(glyph, 12.5, Theme.Text2) }, Ui.Text(title, 12.5, null, Theme.Text2), Ui.Spacer(), value);
        }

        void Change(Action<ExportSettings> change)
        {
            model.Update(Text.Get("Dışa aktarma ayarı"), p => change(p.Export), false);
        }

        void UpdateSettings()
        {
            if (IsRunning) return;
            ExportSettings e = model.Project.Export;
            bool isGif = e.Format == ExportFormat.Gif, isLimited = Exporter.IsLimited(model.Project);
            format.Selected = (int)e.Format;
            format.Enable((int)ExportFormat.Mp4HEVC, hevcRows > 0);
            int known = Array.IndexOf(ChatCopy.Limits, e.SizeLimit);
            limit.Selected = e.SizeLimit <= 0 ? 0 : known < 0 ? -1 : known + 1;
            Ui.Show(limitField, !isGif);
            Ui.Show(qualityField, !isLimited);
            quality.Selected = (int)e.Quality;
            quality.IsEnabled = !isGif;
            quality.Opacity = isGif ? 0.45 : 1;
            fps.Selected = e.Fps == 30 ? 0 : e.Fps == 60 ? 1 : -1;
            Ui.Show(fpsField, !isGif);
            subtitles.IsChecked = e.SubtitleFile;
            Ui.Show(subtitleField, !isGif && model.Speech.Spoken != null);
            double side = Exporter.LongSide(model.Project);
            int width, height;
            Scene.CanvasSize(model.Project, side, out width, out height);
            Say(formatNote, isGif ? Text.Get("GIF'ler 15 fps ile ve sonsuz döngüde oluşturulur; ses içermez.")
                : hevcRows == 0 ? Text.Get("Bu bilgisayarda HEVC kodlayıcı yok; videolar H.264 ile oluşturulur.")
                : e.Format == ExportFormat.Mp4HEVC && height > hevcRows ? Text.Get("Bu bilgisayar bu boyutta HEVC oluşturamıyor; video H.264 ile oluşturulur.") : null);
            double shown, drawn;
            Say(qualityNote, isGif ? Text.Get("GIF en fazla 960px")
                : Exporter.IsEnlarged(model.Project, out shown, out drawn) ? Text.Format("Kaydın gösterilen bölümü %@ px genişliğinde; videoda %@ px'e büyütülür, bu onu keskinleştirmez.", shown, drawn)
                : side + 0.5 < Exporter.LongSideOf(e.Quality) ? Text.Format("Kayıt çözünürlüğü daha düşük olduğu için çıktı %@ px ile sınırlanır.", side) : null);
            bool hasContent = model.Duration > 0.01, isTooLong = isLimited && Fit.IsTooLong(e.SizeLimit * Exporter.Megabyte, model.Duration);
            Say(limitNote, isTooLong ? Fit.WhyTooLong(e.SizeLimit * Exporter.Megabyte) : isLimited ? Text.Get("Kadraj klibe bakar, bu boyuta sığan en iyi çözünürlüğü seçer.") : null);
            limitNote.Foreground = isTooLong ? Theme.Orange : Theme.Text2;
            Ui.Show(empty, !hasContent);
            begin.IsEnabled = hasContent && !isTooLong;
            updateSummary();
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
            bool isGif = model.Project.Export.Format == ExportFormat.Gif;
            string extension = isGif ? ".gif" : ".mp4";
            return Destination.Ask(Window.GetWindow(this), Text.Get("Dışa Aktar"), FileName(model.Project.Name) + extension, extension, isGif ? Text.Get("GIF görüntüsü") : Text.Get("MP4 videosu"));
        }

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
            ShowRunning();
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
            string written = null;
            chosen = null;
            Action<int, int, int> sized = Exporter.IsLimited(project) ? (width, height, rate) => chosen = width + " × " + height + " · " + rate + " fps · " : (Action<int, int, int>)null;
            subtitleFile = subtitleProblem = null;
            work = Task.Run(delegate
            {
                // The user was asked about it, but not about a file that somebody puts there while it is being written: that
                // stays, and this one gets another name.
                bool isThere = File.Exists(path);
                written = Exporter.Run(project, events, folder, path, v => progress = (float)v, token, isThere, sized);
                try
                {
                    subtitleFile = SubtitleFile.WriteBeside(written, isThere && written == path, project, spoken);
                }
                catch (Exception e)
                {
                    // The video is there, and it is what took so long.
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    subtitleProblem = e.Message.Trim();
                }
            });
            bool wasCancelled = false;
            try
            {
                await work;
                Result = destination = written;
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
            else if (Problem != null) ShowFailed();
            else ShowFinished(written != path);
            Window window = Window.GetWindow(this);
            if (!wasCancelled && window != null && !window.IsActive && !KadrajWindow.IsTest) Desktop.Flash(((KadrajWindow)window).Handle);
        }

        /// <summary>Ends a running export and returns once its files are closed.</summary>
        public void Stop()
        {
            if (!IsRunning) return;
            Closed = null;
            cancel.Cancel();
            try
            {
                work.Wait(10000);
            }
            catch (AggregateException) { }
            IsRunning = false;          // the rest of Start() runs later
        }

        void ShowInTaskbar(TaskbarItemProgressState state)
        {
            Window window = Window.GetWindow(this);
            if (window == null) return;
            if (window.TaskbarItemInfo == null) window.TaskbarItemInfo = new TaskbarItemInfo();
            window.TaskbarItemInfo.ProgressState = state;
            window.TaskbarItemInfo.ProgressValue = progress;
        }

        void ShowRunning()
        {
            stage = Ui.Text("", 14, FontWeights.SemiBold);
            percent = Ui.Text("", 21, FontWeights.SemiBold);
            bar = new ProgressBar { Maximum = 1 };
            remaining = Ui.Text("", 12, null, Theme.Text2);
            TextBlock file = Ui.Text(Path.GetFileName(destination), 12, null, Theme.Text2);
            file.ToolTip = destination;
            TextBlock note = Ui.Note(Text.Get("Bu sırada kütüphaneyi kullanabilir, yeni bir kayıt başlatabilirsin."), 11.5);
            note.Foreground = Theme.Text3;
            Button stop = null;
            stop = Action(Text.Get("İptal"), delegate
            {
                cancel.Cancel();
                stop.IsEnabled = false;
                stage.Text = Text.Get("Durduruluyor…");
            });
            ShowPage(Ui.Column(12, Ui.Row(10, stage, Ui.Spacer(), percent), bar, Ui.Row(14, Ui.Icon(Glyph.Film, 12.5, Theme.Text2), Ui.Stretch(file), remaining), note), null, new Button[0]);
            stop.HorizontalAlignment = HorizontalAlignment.Right;
            footer.Children.Add(stop);
            UpdateProgress();
        }

        void UpdateProgress()
        {
            double p = Maths.Clamp(progress, 0, 1);
            if (!cancel.IsCancellationRequested) stage.Text = p < 0.001 ? Text.Get("Hazırlanıyor…") : Text.Get("Dışa aktarılıyor…");
            percent.Text = Text.Percent(Math.Floor(p * 100) / 100);
            bar.Value = p;
            remaining.Text = p < 0.02 ? Text.Get("Kalan süre hesaplanıyor…") : Text.Format("Kalan süre: %@", Format.Roughly(watch.Elapsed.TotalSeconds * (1 - p) / p));
            ShowInTaskbar(TaskbarItemProgressState.Normal);
        }

        // ------------------------------------------------------------------ Afterwards

        /// <param name="isOther">Not the name that was chosen, see Exporter.Place</param>
        void ShowFinished(bool isOther)
        {
            string details = Format.Roughly(watch.Elapsed.TotalSeconds), folder = Path.GetFileName(Path.GetDirectoryName(destination));
            details = Text.Format("%@ sürdü", details) + (folder.Length > 0 ? " · " + folder : "");
            try
            {
                details = Format.FileSize(new FileInfo(destination).Length) + " · " + chosen + details;
            }
            catch (IOException) { }
            Border sign = new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = Theme.Brush(0xFF2EBD6B), HorizontalAlignment = HorizontalAlignment.Center, Child = Ui.Icon(Glyph.Check, 22) };
            TextBlock name = Middle(Ui.Text(Path.GetFileName(destination), 13)), about = Middle(Ui.Text(details, 12, null, Theme.Text2));
            name.ToolTip = about.ToolTip = destination;
            Button copy = null;
            copy = Ui.Button(Text.Get("Kopyala"), delegate { Copy(copy); }, "Button", Glyph.Copy);
            Ui.Explain(copy, Text.Get("Dosyayı panoya kopyalar; bir klasöre ya da sohbete yapıştırabilirsin."));
            Stack actions = Ui.Row(8, Ui.Button(Text.Get("Oynat"), Play, "Button", Glyph.Play), Ui.Button(Text.Get("Klasörde Göster"), delegate { ProjectStore.Reveal(destination); }, "Button", Glyph.Folder), copy);
            actions.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock note = Ui.Note(Text.Get("Aynı adlı eski dosya başka bir programda açık olduğu için video bu adla kaydedildi."), 12);
            note.TextAlignment = TextAlignment.Center;
            Ui.Show(note, isOther);
            TextBlock beside = Ui.Note(subtitleFile != null ? Text.Format("Altyazı dosyası yanında: %@", Path.GetFileName(subtitleFile)) : Text.Format("Altyazı dosyası kaydedilemedi: %@", subtitleProblem), 12);
            beside.TextAlignment = TextAlignment.Center;
            Ui.Show(beside, subtitleFile != null || subtitleProblem != null);
            ShowPage(Ui.Margin(Ui.Column(15, sign, Ui.Column(4, Middle(Ui.Text(Text.Get("Dışa aktarma tamamlandı"), 15, FontWeights.SemiBold)), name, about, beside, note), actions), 0, 6, 0, 4),
                Action(Text.Get("Yeniden Dışa Aktar"), delegate { ShowSettings(false); }), Action(Text.Get("Kapat"), Close, "AccentButton"));
        }

        static TextBlock Middle(TextBlock t)
        {
            t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }

        void Play()
        {
            try
            {
                Process.Start(destination);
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
            Ui.SetContent(b, Text.Get("Kopyalandı"), Glyph.Check);
            await Task.Delay(1800);
            Ui.SetContent(b, Text.Get("Kopyala"), Glyph.Copy);
        }

        void ShowFailed()
        {
            TextBlock sign = Ui.Icon(Glyph.Warning, 40, Theme.Orange), text = Ui.Note(Problem, 12.5);
            text.TextAlignment = TextAlignment.Center;
            ShowPage(Ui.Margin(Ui.Column(12, sign, Middle(Ui.Text(Text.Get("Dışa aktarma başarısız oldu"), 15, FontWeights.SemiBold)), text), 0, 6, 0, 6),
                Action(Text.Get("Kapat"), Close), Action(Text.Get("Ayarlara Dön"), delegate { ShowSettings(false); }), Action(Text.Get("Tekrar Dene"), delegate { Start(destination); }, "AccentButton"));
        }
    }
}
