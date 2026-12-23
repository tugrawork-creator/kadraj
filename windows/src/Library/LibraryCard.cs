using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Highlights;
using Kadraj.Models;

namespace Kadraj.Library
{
    /// <summary>What a recording is of: its sign, its name and its colour in the library.</summary>
    sealed class RecordingSort
    {
        public static readonly RecordingSort Display = new RecordingSort(Glyph.Display, Text.Get("Ekran"), 0xFF7CC0FF), Program = new RecordingSort(Glyph.Window, Text.Get("Pencere"), 0xFFBFA5FF),
            Game = new RecordingSort(Glyph.Game, Text.Get("Oyun"), 0xFF86DD8F), Clip = new RecordingSort(Glyph.History, Text.Get("Klip"), 0xFFFF9FD4),
            Stream = new RecordingSort(Glyph.Live, Text.Get("Yayın"), 0xFFFF4A35), Camera = new RecordingSort(Glyph.Video, Text.Get("Kamera"), 0xFFFFC766),
            Film = new RecordingSort(Glyph.Film, Text.Get("Video"), 0xFFC3CBD6);
        /// <summary>In the order in which one can choose from them.</summary>
        public static readonly RecordingSort[] All = { Display, Program, Game, Clip, Stream, Camera, Film };

        public readonly string Sign, Name;
        public readonly Brush Color;

        RecordingSort(string sign, string name, uint color)
        {
            Sign = sign;
            Name = name;
            Color = Theme.Brush(color);
        }

        public static RecordingSort Of(Project p)
        {
            ScreenSource s = p.Screen;
            return s.Live ? Stream : s.Clip ? Clip : s.IsCamera ? Camera : s.IsFilm ? Film : s.Game ? Game : s.Kind == ScreenSource.WindowKind ? Program : Display;
        }
    }

    /// <summary>One recording: a still picture, what it is of, its name, when it was made and what is in it. The newest one is shown large.</summary>
    sealed class LibraryCard : Grid
    {
        /// <summary>The height of what is written below the picture.</summary>
        public const double Words = 74;
        /// <summary>The same for the large card.</summary>
        public const double LargeWords = 108;

        readonly int pixels;
        readonly Border haze, picture, chip, over;
        readonly TextBlock name, date, sources, length = Ui.Text("", 13.5, FontWeights.Bold);
        readonly TextBlock bare = Ui.Icon("", 34, Theme.Text3), chipSign = Ui.Icon("", 14, Theme.Ink), chipName = Ui.Text("", 13.5, FontWeights.Bold, Theme.Ink);
        readonly Stack parts;
        readonly Marking corners;
        readonly ChatButton chat;
        readonly MomentsButton moments;
        bool isSelected, isOver, fitsChat, isChatBusy, isLoaded;
        string file;
        /// <summary>When the picture in the file was made.</summary>
        DateTime drawn;
        int readings;

        public Project Project { get; private set; }
        /// <summary>Frozen; null until it is there, or if there is none.</summary>
        public BitmapSource Picture { get; private set; }
        public event Action Opened;
        /// <summary>The button with the three dots was pressed.</summary>
        public event Action<FrameworkElement> Asked;
        /// <summary>It is wanted in a chat.</summary>
        public event Action Wanted;
        /// <summary>Its best moments are wanted.</summary>
        public event Action MomentsWanted;
        public event Action PictureChanged;

        public LibraryCard(bool isLarge = false)
        {
            pixels = isLarge ? 1120 : 480;
            double r = isLarge ? 20 : 16;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(isLarge ? LargeWords : Words) });
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Hand;

            Button edit = Ui.Button(Text.Get("Düzenle"), delegate { if (Opened != null) Opened(); }, "AccentButton", Glyph.Edit);
            Button more = Ui.IconButton(Glyph.More, Text.Get("Kaydın seçenekleri"), null, "RoundButton", 15);
            more.Click += delegate { if (Asked != null) Asked(more); };
            // All of this can be done with the keyboard as well, on the card itself. So the arrows go from card to card.
            edit.Focusable = more.Focusable = false;

            // The picture. Where pictures are looked at it is always dark.
            Grid top = new Grid();
            top.Resources.MergedDictionaries.Add(Theme.Glass);
            Border ground = Theme.Paint(new Border { CornerRadius = new CornerRadius(r, r, 0, 0) }, Border.BackgroundProperty, Theme.Ground);
            haze = new Border { CornerRadius = ground.CornerRadius, Opacity = 0.45 };
            picture = new Border { CornerRadius = ground.CornerRadius };
            chip = new Border
            {
                Height = 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 0, 12, 1), Margin = new Thickness(isLarge ? 12 : 9), Child = Ui.Row(7, chipSign, chipName),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            Typography.SetNumeralAlignment(length, FontNumeralAlignment.Tabular);
            Border plate = new Border
            {
                Height = 26, CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 0, 9, 1), Margin = chip.Margin, Child = length,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            };
            chat = new ChatButton(isLarge) { Focusable = false };
            chat.Click += delegate { if (Wanted != null) Wanted(); };
            moments = new MomentsButton(isLarge) { Focusable = false };
            moments.Click += delegate { if (MomentsWanted != null) MomentsWanted(); };
            Stack ways = Ui.Row(8, chat, moments);
            ways.Margin = chip.Margin;
            ways.HorizontalAlignment = HorizontalAlignment.Left;
            ways.VerticalAlignment = VerticalAlignment.Bottom;
            foreach (UIElement e in new UIElement[] { ground, bare, haze, picture, chip, Theme.Paint(plate, Border.BackgroundProperty, Theme.Ground), ways }) top.Children.Add(e);
            Children.Add(top);

            // The words
            name = Ui.Text("", isLarge ? 20 : 15, isLarge ? FontWeights.ExtraBold : FontWeights.Bold);
            date = Ui.Text("", isLarge ? 14 : 13, null, Theme.Text2);
            Border body = Theme.Paint(new Border { CornerRadius = new CornerRadius(0, 0, r, r) }, Border.BackgroundProperty, Theme.Card);
            SetRow(body, 1);
            Children.Add(body);
            if (isLarge)
            {
                edit.Height = more.Height = more.Width = 42;
                edit.FontSize = 15;
                edit.Padding = new Thickness(18, 0, 20, 0);
                foreach (Button b in new[] { edit, more }) Look.SetRadius(b, new CornerRadius(21));
                parts = Ui.Row(18);
                body.Child = Ui.Margin(Ui.Column(8, Ui.Row(8, Ui.Stretch(Ui.Column(0, name, date)), Ui.Middle(edit), Ui.Middle(more)), parts), 18, 11, 16, 0);
            }
            else
            {
                sources = Ui.Text("", 13, null, Theme.Text2);
                body.Child = Ui.Margin(Ui.Column(0, name, date, sources), 13, 8, 13, 0);
                more.Width = more.Height = 40;
                Look.SetRadius(more, new CornerRadius(20));
                more.Margin = new Thickness(6);
                more.HorizontalAlignment = HorizontalAlignment.Right;
                more.VerticalAlignment = VerticalAlignment.Top;
                Grid buttons = new Grid();
                buttons.Children.Add(Ui.Centered(edit));
                buttons.Children.Add(more);
                over = new Border { CornerRadius = ground.CornerRadius, Background = Theme.Brush(0x66000000), Child = buttons };
                Ui.Show(over, false);
                // Below the words on the picture, which stay to be read.
                top.Children.Insert(4, over);
                MouseEnter += delegate
                {
                    isOver = true;
                    Ui.Show(over, true);
                    Motion.From(over, OpacityProperty, 0, 0.14);
                    ShowWays();
                };
                MouseLeave += delegate
                {
                    isOver = false;
                    Ui.Show(over, false);
                    ShowWays();
                };
            }

            Border rim = Theme.Paint(new Border { CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(1), IsHitTestVisible = false }, Border.BorderBrushProperty, Theme.Rim);
            corners = new Marking(r + 5.5, 3, r + 10) { Margin = new Thickness(-7) };
            foreach (UIElement e in new UIElement[] { rim, corners })
            {
                SetRowSpan(e, 2);
                Children.Add(e);
            }
        }

        /// <param name="isNews">Something has changed on the disk, perhaps also the picture: Claude has a new one drawn when it changes its version.</param>
        public void Show(Project p, string folder, bool isNews)
        {
            Project = p;
            RecordingSort sort = RecordingSort.Of(p);
            name.Text = p.Name;
            name.ToolTip = p.Name;
            date.Text = Format.When(p.CreatedAt);
            date.ToolTip = Format.Date(p.CreatedAt);
            length.Text = Format.Clock(p.OutputDuration);
            chip.Background = sort.Color;
            chip.ToolTip = p.Screen.IsFilm ? Text.Get("Sonradan açılan video") : null;
            chipSign.Text = bare.Text = sort.Sign;
            chipName.Text = sort.Name;

            List<string[]> found = PartsOf(p);
            string all = string.Join(", ", found.ConvertAll(delegate(string[] part) { return part[1]; }));
            all = char.ToUpper(all[0], Text.Culture) + all.Substring(1);
            AutomationProperties.SetHelpText(this, sort.Name + ", " + date.Text + ", " + length.Text + ". " + all);
            if (sources != null)
            {
                // For the usual three there is a line of their own: the longer words of some languages do not fit.
                sources.Text = found.Count < 3 ? all : p.Character != null ? Text.Get("Karakter, mikrofon, bilgisayar sesi") : Text.Get("Kamera, mikrofon, bilgisayar sesi");
                sources.ToolTip = all;
            }
            else
            {
                parts.Children.Clear();
                foreach (string[] part in found)
                    parts.Children.Add(Ui.Row(7, Ui.Icon(part[0], 15), Ui.Text(char.ToUpper(part[1][0], Text.Culture) + part[1].Substring(1), 14, FontWeights.Bold)));
            }

            string path = Path.Combine(folder, Project.ThumbnailFileName);
            if (file == path && !isNews) return;
            DateTime at = TimeOf(path);
            if (file != path) Forget();
            // The old picture stays until the new one is there.
            else if (at != drawn) isLoaded = false;
            file = path;
            drawn = at;
        }

        /// <summary>When a file was written last. Without one it is the beginning of time.</summary>
        public static DateTime TimeOf(string path)
        {
            try
            {
                if (path != null) return File.GetLastWriteTimeUtc(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new DateTime();
        }

        /// <summary>What becomes of the copy for a chat, if it is this recording that is being copied.</summary>
        /// <param name="limit">Megabytes; what is too long for them has no button</param>
        public void ShowChat(ChatButton.Condition condition, double progress, int limit)
        {
            fitsChat = Project != null && !Fit.IsTooLong(limit * Exporter.Megabyte, Project.OutputDuration);
            isChatBusy = condition != ChatButton.Condition.Rests;
            chat.Say(condition, progress, limit);
            ShowWays();
        }

        /// <summary>
        /// Into a chat, and to the best moments. On the large card they are always there, on the others with the mouse, or as long
        /// as there is something to say. There it is only one of them: what is too long for a chat has parts that are not.
        /// </summary>
        void ShowWays()
        {
            bool isLarge = parts != null, isChatThere = isChatBusy || fitsChat && (isLarge || isOver);
            Ui.Show(chat, isChatThere);
            Ui.Show(moments, Project != null && HighlightsWindow.CanOpen(Project) && (isLarge || isOver && !isChatThere));
        }

        /// <summary>What was recorded beside the picture: a sign and a word for each. Never empty.</summary>
        static List<string[]> PartsOf(Project p)
        {
            List<string[]> all = new List<string[]>();
            if (p.Character != null) all.Add(new[] { CharacterPicker.Sign, Text.Get("karakter") });
            if (p.Screen.IsFilm)
            {
                if (p.HasMicAudio || p.Screen.HasSystemAudio) all.Add(new[] { Glyph.Speaker, Text.Get("sesli") });
            }
            else
            {
                if (p.Character == null && p.HasCameraVideo && !p.Screen.IsCamera) all.Add(new[] { Glyph.Video, Text.Get("kamera") });
                if (p.HasMicAudio) all.Add(new[] { Glyph.Microphone, Text.Get("mikrofon") });
                if (p.Screen.HasSystemAudio) all.Add(new[] { Glyph.Speaker, Text.Get("bilgisayar sesi") });
            }
            if (all.Count == 0) all.Add(new[] { Glyph.Muted, Text.Get("sessiz") });
            return all;
        }

        // ------------------------------------------------------------------ The picture

        /// <summary>Only what is near the part that is seen has its picture in memory: some have hundreds of recordings.</summary>
        /// <param name="away">How far it is from there, in heights of that part</param>
        public void Watch(double away)
        {
            if (away < 1) Load();
            else if (away > 3) Forget();
        }

        async void Load()
        {
            if (isLoaded) return;
            isLoaded = true;
            string wanted = file;
            int mine = ++readings;
            BitmapSource b = await Task.Run(delegate { return Thumbnail(wanted, pixels); });
            if (mine == readings && b != null) Put(b);
        }

        void Forget()
        {
            isLoaded = false;
            readings++;
            if (Picture != null) Put(null);
        }

        void Put(BitmapSource b)
        {
            Picture = b;
            // What is higher than wide, like a film of a phone, is seen whole; on both sides there is a haze of its colours.
            bool isUpright = b != null && b.PixelWidth < 1.25 * b.PixelHeight;
            picture.Background = b == null ? null : Of(b, isUpright ? Stretch.Uniform : Stretch.UniformToFill);
            haze.Background = isUpright ? Of(new TransformedBitmap(b, new ScaleTransform(2.0 / b.PixelWidth, 5.0 / b.PixelHeight)), Stretch.Fill) : null;
            Ui.Show(bare, b == null);
            if (PictureChanged != null) PictureChanged();
        }

        static Brush Of(BitmapSource picture, Stretch stretch)
        {
            ImageBrush b = new ImageBrush(picture) { Stretch = stretch };
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
            return b;
        }

        /// <summary>The picture of a recording, or null. On any thread.</summary>
        /// <param name="width">In pixels, at most</param>
        public static BitmapSource Thumbnail(string file, int width)
        {
            try
            {
                MemoryStream data = new MemoryStream(File.ReadAllBytes(file));
                int own = BitmapDecoder.Create(data, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
                data.Position = 0;
                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = data;
                b.CacheOption = BitmapCacheOption.OnLoad;
                if (own > width) b.DecodePixelWidth = width;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
            catch (FileFormatException) { }
            return null;
        }

        // ------------------------------------------------------------------ Chosen

        public bool IsSelected
        {
            get { return isSelected; }
            set
            {
                isSelected = value;
                corners.Color = value ? Theme.Accent : null;
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new CardPeer(this, delegate { return name.Text; }, delegate { if (Opened != null) Opened(); });
        }
    }
}
