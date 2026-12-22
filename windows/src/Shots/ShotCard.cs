using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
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
        const double Room = 22, Side = 296, Inner = Side - 26;
        const double Seconds = 6;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Seconds) };
        readonly string path;
        Point? pressed;
        bool isDragging;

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
            double high = Math.Round(Math.Max(56, Math.Min(170, Inner * small.PixelHeight / small.PixelWidth)));
            bool isLarge = small.PixelWidth >= Inner || small.PixelHeight >= high;
            Border picture = new Border
            {
                Height = high, CornerRadius = new CornerRadius(8), Background = Theme.Brush(0xFF0B0B11),
                Child = new Border
                {
                    CornerRadius = new CornerRadius(8), BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
                    Background = new ImageBrush(small) { Stretch = isLarge ? Stretch.Uniform : Stretch.None }
                }
            };
            RenderOptions.SetBitmapScalingMode(picture.Child, BitmapScalingMode.HighQuality);
            if (path != null || open != null)
            {
                picture.Cursor = Cursors.Hand;
                picture.ToolTip = open == null ? Text.Get("Başka bir programa sürükleyebilirsin") : path == null ? Text.Get("Düzenle") : Text.Get("Düzenlemek için tıkla. Başka bir programa da sürükleyebilirsin.");
                picture.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { pressed = e.GetPosition(this); };
                picture.MouseLeftButtonUp += delegate
                {
                    bool isClick = pressed != null;
                    pressed = null;
                    if (isClick && open != null) open();
                };
                if (path != null) picture.MouseMove += delegate(object sender, MouseEventArgs e) { DragFrom(picture, e); };
            }

            string news = isCopied ? Text.Get("Panoya kopyalandı") : path != null ? Text.Get("Kaydedildi") : Text.Get("Ekran görüntüsü kaydedilemedi.");
            TextBlock mark = Ui.Icon(isCopied || path != null ? Glyph.Check : Glyph.Warning, 13, isCopied || path != null ? Theme.Accent : Theme.Warning);
            Button close = Small(Glyph.Close, Text.Get("Kapat"), Close);
            Stack title = Ui.Row(8, mark, Ui.Stretch(Ui.Text(news, 13, FontWeights.SemiBold)), close);
            Stack column = Ui.Column(10, title, picture);
            if (problem != null) column.Children.Add(Ui.Note(problem));
            else if (isCopied) title.ToolTip = Text.Get("Ctrl+V ile yapıştır");
            Action show = delegate
            {
                ProjectStore.Reveal(path);
                Close();
            };
            Stack below = Ui.Row(4, open != null ? Pill(Text.Get("Düzenle"), Glyph.Edit, Theme.FillOver, open) : path != null ? Pill(Text.Get("Klasörde Göster"), Glyph.Folder, Theme.FillOver, show) : null, Ui.Spacer());
            if (path != null && open != null) below.Children.Add(Small(Glyph.Folder, Text.Get("Klasörde Göster"), show));
            if (path != null) below.Children.Add(Small(Glyph.Delete, Text.Get("Geri Dönüşüm Kutusu'na taşı"), Delete));
            if (path != null || open != null) column.Children.Add(below);
            Grid card = Smoke(column, 16, new Thickness(12, 8, 12, 12));
            card.Width = Side;
            card.Margin = new Thickness(Room);
            card.VerticalAlignment = VerticalAlignment.Bottom;
            Content = card;
            Corner = 16;
            Shade = Room;
            card.Measure(new Size(Side + 2 * Room, double.PositiveInfinity));
            Height = Math.Ceiling(card.DesiredSize.Height);

            timer.Tick += delegate
            {
                // Whoever has the pointer on it is not done yet.
                if (!IsMouseOver && pressed == null && !isDragging) Close();
            };
            Closed += delegate { timer.Stop(); };
            MouseLeave += delegate { Restart(2); };
            Loaded += delegate { Restart(Seconds); };
        }

        static Button Small(string glyph, string tip, Action action)
        {
            Button b = Ui.IconButton(glyph, tip, action, "IconButton", 12);
            b.Focusable = false;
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

        void DragFrom(UIElement picture, MouseEventArgs e)
        {
            if (pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
            Vector way = e.GetPosition(this) - pressed.Value;
            if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            if (!File.Exists(path)) return;
            DataObject data = new DataObject();
            data.SetFileDropList(new StringCollection { path });
            isDragging = true;
            DragDrop.DoDragDrop(picture, data, DragDropEffects.Copy);
            isDragging = false;
            Restart(2);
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
        public ShotSignWindow(string text, bool isGood, CaptureSource display, bool isLower) : base(360, 40, display)
        {
            this.isLower = isLower;
            IsHitTestVisible = false;
            IsOnlySeen = true;
            Content = new Border
            {
                Background = Theme.Brush(0xD9101016), CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 0, 11, 0), Height = 22,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Row(7, Ui.Icon(isGood ? Glyph.Picture : Glyph.Warning, 11, isGood ? Theme.Text : Theme.Warning), Ui.Text(text, 12.5, FontWeights.SemiBold))
            };
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(isGood ? 2 : 4) };
            timer.Tick += delegate { Close(); };
            Loaded += delegate { timer.Start(); };
            Closed += delegate { timer.Stop(); };
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int edge = (int)(10 * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Top + edge + (isLower ? (int)(28 * Scale) : 0));
        }
    }
}
