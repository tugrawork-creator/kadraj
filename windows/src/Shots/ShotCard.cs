using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Recorder;

namespace Kadraj.Shots
{
    /// <summary>
    /// What became of a screenshot: a small card in the lower right corner of its display. It goes by itself, does not take the
    /// focus and is in no recording. The picture can be dragged from it into any program, and a click opens it for editing.
    /// </summary>
    sealed class ShotCardWindow : OverlayWindow
    {
        /// <summary>For the shadow; the width of the card; that of the picture in it</summary>
        const double Room = 22, Side = 360, Edge = 14, Inner = Side - 2 * Edge - 2;
        const double Seconds = 6;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Seconds) };
        readonly string path;

        /// <param name="path">null: it could not be saved, for this reason.</param>
        /// <param name="edit">Opens it for that; null = not now</param>
        public ShotCardWindow(BitmapSource small, string path, bool isCopied, string problem, CaptureSource display, Action edit = null) : base(Side + 2 * Room, 100, display)
        {
            Action open = edit == null ? (Action)null : delegate
            {
                Close();
                edit();
            };
            this.path = path;
            double high = Math.Round(Math.Max(60, Math.Min(188, Inner * small.PixelHeight / small.PixelWidth)));
            bool isLarge = small.PixelWidth >= Inner || small.PixelHeight >= high;
            Grid picture = new Grid { Height = high, Background = Brushes.Transparent };
            Border shown = new Border { CornerRadius = new CornerRadius(10), Background = new ImageBrush(small) { Stretch = isLarge ? Stretch.Uniform : Stretch.None } };
            RenderOptions.SetBitmapScalingMode(shown, BitmapScalingMode.HighQuality);
            Marking corners = new Marking(9, 3, 24) { Margin = new Thickness(-6) };
            picture.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Black });
            picture.Children.Add(shown);
            picture.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) }, Border.BorderBrushProperty, Theme.Rim));
            picture.Children.Add(corners);
            if (path != null || open != null)
            {
                picture.Cursor = Cursors.Hand;
                picture.ToolTip = open == null ? Text.Get("Başka bir programa sürükleyebilirsin") : path == null ? Text.Get("Düzenle") : Text.Get("Düzenlemek için tıkla. Başka bir programa da sürükleyebilirsin.");
                picture.MouseEnter += delegate { corners.Color = Theme.Accent; };
                picture.MouseLeave += delegate { corners.Color = null; };
                // The time that has passed on the way does not count.
                DragOut.From(picture, delegate { return path; }, open, delegate { if (IsVisible) Restart(2); });
            }

            // Whoever only glances at it has to see that one half is missing: the next thing that is copied takes its place.
            bool isGood = isCopied && path != null;
            string lost = Text.Get("Ekran görüntüsü kaydedilemedi.");
            string news = isGood ? Text.Get("Panoya kopyalandı") : isCopied ? Text.Get("Kopyalandı, ama kaydedilemedi") : path != null ? Text.Get("Kaydedildi, ama kopyalanamadı") : lost;
            TextBlock what = Ui.Text(news, 15, FontWeights.Bold);
            Stack words = Ui.Column(0, what);
            if (isCopied) words.Children.Add(Ui.Text(Text.Get("Ctrl+V ile yapıştır"), 13, null, Theme.Text2));
            Border mark = Theme.Paint(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = Ui.Icon(isGood ? Glyph.Check : Glyph.Warning, 15, isGood ? Theme.Good : Theme.Warning) }, Border.BackgroundProperty, Theme.Fill);
            Stack column = Ui.Column(12, Ui.Row(11, Ui.Middle(mark), Ui.Stretch(Ui.Middle(words)), Ui.Middle(Small(Glyph.Close, Text.Get("Kapat"), Close, "IconButton"))), picture);
            if (problem != null) column.Children.Add(Ui.Tip(Ui.Note(Reason(problem, lost)), problem));
            Stack below = Ui.Row(8);
            if (open != null) below.Children.Add(Large(Text.Get("Düzenle"), Glyph.Edit, open));
            if (path != null)
            {
                below.Children.Add(Large(Text.Get("Klasörde Göster"), Glyph.Folder, delegate
                {
                    ProjectStore.Reveal(path);
                    Close();
                }));
                below.Children.Add(Ui.Spacer());
                below.Children.Add(Small(Glyph.Delete, Text.Get("Geri Dönüşüm Kutusu'na taşı"), Delete, "RoundButton"));
            }
            if (below.Children.Count > 0) column.Children.Add(below);
            Grid card = Plate(column, new Thickness(Edge, 12, Edge, Edge));
            card.Width = Side;
            card.Margin = new Thickness(Room);
            card.VerticalAlignment = VerticalAlignment.Bottom;
            Content = card;
            Corner = 20;
            Shade = Room;
            card.Measure(new Size(Side + 2 * Room, double.PositiveInfinity));
            Height = Math.Ceiling(card.DesiredSize.Height);

            timer.Tick += delegate
            {
                // Whoever has the pointer on it is not done yet.
                if (!IsMouseOver && !DragOut.IsRunning) Close();
            };
            Closed += delegate { timer.Stop(); };
            MouseLeave += delegate { Restart(2); };
            Loaded += delegate
            {
                Restart(Seconds);
                Motion.From(card, OpacityProperty, 0, 0.16);
            };
        }

        /// <summary>
        /// Why, without what stands above already, and of a long path only the last name. The name of a file that was only there
        /// until the picture was complete says nothing; its folder does.
        /// </summary>
        public static string Reason(string problem, string lost)
        {
            string why = problem.StartsWith(lost, StringComparison.Ordinal) ? problem.Substring(lost.Length).Trim() : problem;
            why = Regex.Replace(why, @"\\[0-9a-f]{32}\.tmp\b", "");
            return Regex.Replace(why.Length > 0 ? why : problem, @"(?:[A-Za-z]:\\|\\\\)(?:[^\\/"":<>|*?\r\n]*\\)*(?=[^\\""'\s])", "");
        }

        static Button Large(string title, string glyph, Action action)
        {
            Button b = Ui.Button(title, action, "Button", glyph);
            b.Height = 36;
            b.Padding = new Thickness(14, 0, 15, 0);
            b.Focusable = false;
            Look.SetRadius(b, new CornerRadius(18));
            return b;
        }

        static Button Small(string glyph, string tip, Action action, string style)
        {
            Button b = Ui.IconButton(glyph, tip, action, style, 13);
            b.Width = b.Height = 36;
            b.Focusable = false;
            Look.SetRadius(b, new CornerRadius(18));
            return b;
        }

        void Restart(double seconds)
        {
            timer.Stop();
            timer.Interval = TimeSpan.FromSeconds(seconds);
            timer.Start();
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            // The shadow may reach over the edge.
            int edge = (int)((16 - Room) * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Bottom - height - edge);
        }

        void Delete()
        {
            if (File.Exists(path) && !RecycleBin.Move(path))
            {
                // A drive without a bin. It is not for this card to delete something for good.
                ProjectStore.Reveal(path);
            }
            else ShotPast.Forget(path);
            Close();
        }
    }

    /// <summary>All that is seen of a screenshot in a game: a small sign in the upper right corner, for a moment. Clicks go through it.</summary>
    sealed class ShotSignWindow : OverlayWindow
    {
        readonly bool isLower;

        /// <param name="isLower">The sign of a recording is there already.</param>
        public ShotSignWindow(string text, bool isGood, CaptureSource display, bool isLower) : base(360, 44, display)
        {
            this.isLower = isLower;
            IsHitTestVisible = false;
            IsOnlySeen = true;
            Corner = 10;
            Content = new Border
            {
                // As the sign of a recording
                CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 0, 11, 1), Height = 28, Background = Theme.Brush(0xE009080B),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Row(8, Ui.Icon(isGood ? Glyph.Check : Glyph.Warning, 13, isGood ? Theme.Good : Theme.Warning), Ui.Text(text, 13.5, FontWeights.Bold))
            };
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(isGood ? 2 : 4) };
            timer.Tick += delegate { Close(); };
            Loaded += delegate { timer.Start(); };
            Closed += delegate { timer.Stop(); };
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int edge = (int)(10 * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Top + edge + (isLower ? (int)(34 * Scale) : 0));
        }
    }
}
