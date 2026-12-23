using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Recorder
{
    /// <summary>The open windows in the viewfinder, each with its picture: one sees which one it is before choosing it.</summary>
    sealed class WindowGallery : Grid
    {
        const double Edge = 18, Head = 64, Foot = 24, Gap = 14, Inset = 8;
        /// <summary>The name below a picture, and the way to it.</summary>
        const double NameHeight = 30, ToName = 6;

        sealed class Tile : RadioButton
        {
            public readonly CaptureSource Window;
            readonly double width, height;
            readonly Border back = new Border { CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Top };
            readonly FadingPicture picture = new FadingPicture(6);
            readonly TextBlock sign = Ui.Icon(Glyph.Window, 30, Theme.Text3), tick, title;
            readonly Border name;
            /// <summary>Where the picture is in the tile.</summary>
            public Rect Place { get; private set; }

            public Tile(CaptureSource window, double width, double height)
            {
                Window = window;
                this.width = width;
                this.height = height;
                Style = Theme.Style("BareChoice");
                // As around a button: a little away from the name of the chosen one.
                FocusVisualStyle = Theme.Style("CapsuleFocus");
                Kadraj.Design.Look.SetRadius(this, back.CornerRadius);
                GroupName = "Window";
                Cursor = Cursors.Hand;
                back.Height = height;
                sign.Height = height;
                sign.VerticalAlignment = VerticalAlignment.Top;
                sign.LineHeight = height;
                sign.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                tick = Ui.Icon(Glyph.Check, 12, Theme.OnAccent);
                title = Ui.Text(window.Title, 14, FontWeights.Bold);
                title.MaxWidth = width - 46;
                name = new Border { Height = NameHeight, CornerRadius = new CornerRadius(15), Child = Ui.Row(7, tick, title) };
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.VerticalAlignment = VerticalAlignment.Bottom;
                Grid all = new Grid { Width = width, Height = height + ToName + NameHeight, Background = Brushes.Transparent };
                all.Children.Add(back);
                all.Children.Add(sign);
                all.Children.Add(picture);
                all.Children.Add(name);
                Content = all;
                AutomationProperties.SetName(this, window.Name);
                ToolTip = window.Name;
                RectI b = window.Bounds;
                Lay(b.Width > 0 && b.Height > 0 ? b.Width / (double)b.Height : 1.6);
                IsMouseDirectlyOverChanged += delegate { Look_(); };
                MouseEnter += delegate { Look_(); };
                MouseLeave += delegate { Look_(); };
                Checked += delegate { Look_(); };
                Unchecked += delegate { Look_(); };
                Look_();
            }

            void Lay(double proportion)
            {
                Rect r = Viewfinder.Fit(new Rect(Inset, Inset, width - 2 * Inset, height - 2 * Inset), proportion);
                r = new Rect(Math.Round(r.X), Math.Round(r.Y), Math.Round(r.Width), Math.Round(r.Height));
                Place = r;
                Ui.At(picture, r.X, r.Y, r.Width, r.Height);
            }

            public BitmapSource Picture
            {
                set
                {
                    if (value == null) return;
                    Lay(value.PixelWidth / (double)value.PixelHeight);
                    picture.Source = value;
                    Ui.Show(sign, false);
                }
            }

            void Look_()
            {
                bool on = IsChecked == true;
                Theme.Paint(back, Border.BackgroundProperty, on ? Theme.Ground : IsMouseOver ? Theme.FillOver : Theme.Card);
                Ui.Show(tick, on);
                name.Padding = on ? new Thickness(10, 0, 13, 0) : new Thickness(10, 0, 10, 0);
                if (on) Theme.Paint(name, Border.BackgroundProperty, Theme.Accent);
                else name.Background = null;
                Theme.Paint(title, TextBlock.ForegroundProperty, on ? Theme.OnAccent : Theme.Text);
            }
        }

        /// <summary>At the top: a scroller centers what is lower than itself, and Chosen reckons from above.</summary>
        readonly Canvas floor = Ui.OneStop(new Canvas { VerticalAlignment = VerticalAlignment.Top });
        readonly ScrollViewer scroller;
        readonly List<Tile> tiles = new List<Tile>();
        readonly TextBlock question = Ui.Text(Text.Get("Hangi pencere kaydedilsin?"), 15, FontWeights.Bold);
        bool isFilling;

        /// <summary>See Viewfinder.DirectorButton</summary>
        public readonly ToggleButton Director = Viewfinder.DirectorButton();

        /// <summary>The user has chosen this one.</summary>
        public event Action<CaptureSource> Picked;
        /// <summary>The user wants the list as it is now.</summary>
        public event Action Reload;
        public event Action Scrolled;

        public WindowGallery()
        {
            Button reload = Ui.Button(Text.Get("Yenile"), delegate { if (Reload != null) Reload(); }, "Button", Glyph.Refresh);
            reload.Height = 40;
            reload.Padding = new Thickness(14, 0, 16, 0);
            Look.SetRadius(reload, new CornerRadius(20));
            Theme.Paint(reload, BackgroundProperty, Theme.Card);
            Ui.Explain(reload, Text.Get("Pencere listesini yenile") + " (F5)");
            Stack head = Ui.Row(10, Ui.Stretch(question), Director, Viewfinder.ShotButton(), reload);
            head.Height = 44;
            head.VerticalAlignment = VerticalAlignment.Top;
            head.Margin = new Thickness(22, 10, 16, 0);
            scroller = new ScrollViewer { Content = floor, Margin = new Thickness(0, Head - 6, 0, 0), Focusable = false };
            scroller.ScrollChanged += delegate { if (Scrolled != null) Scrolled(); };
            Children.Add(scroller);
            Children.Add(head);
        }

        public void Fill(List<CaptureSource> windows, CaptureSource chosen, Func<CaptureSource, BitmapSource> pictureOf)
        {
            isFilling = true;
            bool isSame = windows.Count == tiles.Count;
            for (int i = 0; isSame && i < tiles.Count; i++) isSame = tiles[i].Window.Handle == windows[i].Handle && tiles[i].Window.Title == windows[i].Title;
            if (!isSame) Build(windows, pictureOf);
            foreach (Tile t in tiles) t.IsChecked = chosen != null && t.Window.Handle == chosen.Handle;
            question.Visibility = windows.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            isFilling = false;
        }

        /// <summary>Few windows get large pictures. From the seventh on the list scrolls.</summary>
        void Build(List<CaptureSource> windows, Func<CaptureSource, BitmapSource> pictureOf)
        {
            floor.Children.Clear();
            tiles.Clear();
            int columns = windows.Count == 1 ? 1 : windows.Count == 2 || windows.Count == 4 ? 2 : 3, rows = (windows.Count + columns - 1) / columns;
            double wide = Viewfinder.Wide - 2 * Edge, high = Viewfinder.High - Head - Foot, names = ToName + NameHeight;
            double width = Math.Floor((wide - Gap * (columns - 1)) / columns), height = rows == 1 ? Math.Min(high - names, Math.Round(width * 0.66)) : Math.Floor((high - Gap) / 2 - names);
            width = Math.Min(width, Math.Round(height * 1.7));
            double left = Math.Round((Viewfinder.Wide - columns * width - (columns - 1) * Gap) / 2), step = height + names + Gap, used = rows * step - Gap;
            // Six above, so that the ring of the keyboard and the corners are not cut off.
            double top = 6 + Math.Max(0, Math.Floor((high - used) / 2.4));
            for (int i = 0; i < windows.Count; i++)
            {
                Tile t = new Tile(windows[i], width, height) { Picture = pictureOf(windows[i]) };
                Canvas.SetLeft(t, left + i % columns * (width + Gap));
                Canvas.SetTop(t, top + i / columns * step);
                t.Checked += delegate(object sender, RoutedEventArgs e) { if (!isFilling && Picked != null) Picked(((Tile)sender).Window); };
                tiles.Add(t);
                floor.Children.Add(t);
            }
            floor.Width = Viewfinder.Wide;
            floor.Height = top + used + (rows > 2 ? Foot : 0);
            scroller.ScrollToTop();
        }

        /// <summary>Its picture has arrived.</summary>
        public void Show(CaptureSource window, BitmapSource picture)
        {
            foreach (Tile t in tiles) if (t.Window.Handle == window.Handle) t.Picture = picture;
        }

        /// <summary>Whether a part of the list is out of sight.</summary>
        public bool Scrolls { get { return tiles.Count > 6; } }
        /// <summary>The part of the viewfinder that the pictures scroll in.</summary>
        public static Rect Window { get { return new Rect(0, Head - 6, Viewfinder.Wide, Viewfinder.High - Head + 6); } }

        /// <summary>Where the picture of the chosen window is in the viewfinder; empty when none is chosen.</summary>
        public Rect Chosen
        {
            get
            {
                foreach (Tile t in tiles)
                    if (t.IsChecked == true) return Rect.Offset(t.Place, Canvas.GetLeft(t), Canvas.GetTop(t) + Head - 6 - scroller.VerticalOffset);
                return Rect.Empty;
            }
        }
    }
}
