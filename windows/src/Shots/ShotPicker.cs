using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// The desktop stands still, and the user says what of it the picture shall show: an area, a window or a whole display.
    /// Over each display lies a window with the picture taken a moment ago, so menus and tooltips stay in it as well.
    /// Thread of the interface; everything in pixels of the desktop.
    /// </summary>
    sealed class ShotPicker
    {
        readonly List<PickerWindow> windows = new List<PickerWindow>();
        readonly List<RectI> programs;
        readonly TaskCompletionSource<Shot> done = new TaskCompletionSource<Shot>();
        /// <summary>Where the mouse button went down, and on which display</summary>
        Desktop.PointI start;
        PickerWindow dragged;
        Desktop.PointI pointer;
        /// <summary>Where the user was; there the keyboard goes on afterwards.</summary>
        IntPtr former;

        /// <param name="shots">One for each display</param>
        /// <param name="now">The windows on them</param>
        public ShotPicker(List<Shot> shots, DesktopNow now)
        {
            programs = now.Windows.Select(w => w.Bounds).ToList();
            foreach (Shot s in shots) windows.Add(new PickerWindow(this, s));
            Move(now.Pointer);
        }

        /// <summary>The chosen part; null = the user would rather not.</summary>
        public Task<Shot> Choice { get { return done.Task; } }
        bool isEnding;
        public IEnumerable<PickerWindow> Windows { get { return windows; } }

        /// <summary>All at once, as soon as each of them has something to show.</summary>
        public void Show()
        {
            int missing = windows.Count;
            bool isShown = false;
            Action reveal = delegate
            {
                if (isShown || isEnding) return;
                isShown = true;
                foreach (PickerWindow w in windows) w.Uncover();
                if (KadrajWindow.IsTest) return;
                former = Desktop.GetForegroundWindow();
                Under(pointer).Activate();
            };
            foreach (PickerWindow w in windows)
            {
                w.ContentRendered += delegate { if (--missing <= 0) reveal(); };
                w.Show();
            }
            // Whatever keeps one of them from being drawn: it must not take the keyboard without being seen.
            DispatcherTimer late = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            late.Tick += delegate
            {
                late.Stop();
                reveal();
            };
            late.Start();
        }

        PickerWindow Under(Desktop.PointI p)
        {
            foreach (PickerWindow w in windows)
                if (p.X >= w.Shot.Bounds.Left && p.X < w.Shot.Bounds.Right && p.Y >= w.Shot.Bounds.Top && p.Y < w.Shot.Bounds.Bottom) return w;
            return windows[0];
        }

        /// <summary>What a click or the end of dragging would choose now.</summary>
        public RectI Area { get; private set; }

        public void Move(Desktop.PointI p)
        {
            pointer = p;
            PickerWindow at = dragged ?? Under(p);
            bool isDrawn = dragged != null && !ShotRules.IsClick(start, p, at.Shot.Source.Scale);
            Area = isDrawn ? ShotRules.Between(start, p, at.Shot.Bounds) : ShotRules.Under(dragged != null ? start : p, programs, at.Shot.Bounds);
            foreach (PickerWindow w in windows) w.Light(w == at ? Area : new RectI(), p, dragged != null);
        }

        public void Press(Desktop.PointI p)
        {
            dragged = Under(p);
            start = p;
            Move(p);
        }

        public void Release(Desktop.PointI p)
        {
            if (dragged == null) return;
            Move(p);
            Shot shot = dragged.Shot;
            dragged = null;
            End(shot.Part(ShotRules.InPicture(Area, shot)));
        }

        /// <summary>Nothing is drawn any more, but the user goes on choosing.</summary>
        public void Drop()
        {
            if (dragged == null) return;
            dragged = null;
            Move(pointer);
        }

        /// <summary>The whole display on which the pointer is.</summary>
        public void TakeDisplay()
        {
            End((dragged ?? Under(pointer)).Shot);
        }

        public void Cancel()
        {
            End(null);
        }

        /// <summary>One of our windows is not in front any more. If no other one is, the user goes on elsewhere: Esc would not reach us, and nothing may lie over it.</summary>
        public void Leave()
        {
            if (!windows.Any(w => w.IsActive)) Cancel();
        }

        void End(Shot chosen)
        {
            if (isEnding) return;
            isEnding = true;
            // As long as one of ours is in front, we may choose who is next. Left alone, Windows prefers another window of Kadraj.
            if (former != IntPtr.Zero && windows.Any(w => w.IsActive)) Desktop.SetForegroundWindow(former);
            foreach (PickerWindow w in windows) w.Close();
            done.TrySetResult(chosen);
        }
    }

    /// <summary>One display, standing still.</summary>
    sealed class PickerWindow : Window
    {
        public readonly Shot Shot;
        readonly ShotPicker picker;
        readonly Veil veil = new Veil();
        readonly Border hint;

        public PickerWindow(ShotPicker picker, Shot shot)
        {
            this.picker = picker;
            Shot = shot;
            Title = Text.Get("Ekran Görüntüsü");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // Its real size is given in pixels, see Place.
            Width = shot.Bounds.Width / shot.Source.Scale;
            Height = shot.Bounds.Height / shot.Source.Scale;

            Image picture = new Image { Source = Pictures.FromPixels(shot.Pixels, shot.Width, shot.Height), Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            Stack words = Ui.Row(18, Hint(null, Text.Get("Alan için sürükle")), Hint(null, Text.Get("Pencere için tıkla")), Hint("Enter", Text.Get("Bütün ekran")), Hint("Esc", Text.Get("Vazgeç")));
            hint = new Border
            {
                Background = Theme.Brush(0xF01B1B25), BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Height = 40,
                Padding = new Thickness(20, 0, 20, 0), Margin = new Thickness(0, 28, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top, Child = words, IsHitTestVisible = false
            };
            TextBlock.SetFontFamily(hint, Theme.Font);
            Grid all = new Grid();
            all.Children.Add(picture);
            all.Children.Add(veil);
            all.Children.Add(hint);
            Content = all;
        }

        static UIElement Hint(string key, string what)
        {
            TextBlock t = Ui.Text(what, 13);
            if (key == null) return t;
            return Ui.Row(7, new Border
            {
                Background = Theme.FillOver, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text(key, 11.5, FontWeights.SemiBold)
            }, t);
        }

        IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        const uint Cloak = 13;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // Unseen until it is drawn: otherwise the display would flash.
            int yes = 1;
            Desktop.DwmSetWindowAttribute(Handle, Cloak, ref yes, 4);
            long style = Desktop.GetWindowLongPtr(Handle, Desktop.ExStyle).ToInt64();
            Desktop.SetWindowLongPtr(Handle, Desktop.ExStyle, new IntPtr(style | Desktop.ToolWindow));
            // A recording that is running goes on showing what is below.
            Desktop.HideFromCapture(Handle);
            Place();
        }

        void Place()
        {
            RectI b = Shot.Bounds;
            Desktop.PointI p = KadrajWindow.IsTest ? new Desktop.PointI(KadrajWindow.Beyond, 0) : new Desktop.PointI(b.Left, b.Top);
            const uint noActivate = 0x10, noOrder = 4;
            // Twice: the first time it may arrive on a display with another scale, and is resized there.
            for (int i = 0; i < 2; i++) Desktop.SetWindowPos(Handle, IntPtr.Zero, p.X, p.Y, b.Width, b.Height, noActivate | noOrder);
        }

        public void Uncover()
        {
            int no = 0;
            Desktop.DwmSetWindowAttribute(Handle, Cloak, ref no, 4);
        }

        /// <summary>Everything but this area gets dark.</summary>
        /// <param name="area">Empty: the pointer is on another display.</param>
        public void Light(RectI area, Desktop.PointI pointer, bool isPressed)
        {
            double x = Width / Shot.Bounds.Width, y = Height / Shot.Bounds.Height;
            bool isLit = area.Width > 0, isWhole = isLit && area.Width == Shot.Bounds.Width && area.Height == Shot.Bounds.Height;
            Rect light = isLit ? new Rect((area.Left - Shot.Bounds.Left) * x, (area.Top - Shot.Bounds.Top) * y, area.Width * x, area.Height * y) : Rect.Empty;
            RectI pixels = isLit ? ShotRules.InPicture(area, Shot) : new RectI();
            veil.Show(light, isWhole && !isPressed ? null : pixels.Width + " × " + pixels.Height);
            // The words must not hide what somebody wants to point at.
            Point at = new Point((pointer.X - Shot.Bounds.Left) * x, (pointer.Y - Shot.Bounds.Top) * y);
            bool isNear = at.Y < 110 && Math.Abs(at.X - Width / 2) < hint.ActualWidth / 2 + 40;
            hint.Visibility = isLit && !isPressed && !isNear ? Visibility.Visible : Visibility.Hidden;
        }

        // ------------------------------------------------------------------ Mouse and keyboard

        /// <summary>
        /// From Windows and in pixels: between two displays with different scales the coordinates of WPF are of no use. Not where
        /// the pointer is by now: whoever pulls quickly has left the corner they pressed on before we hear of it.
        /// </summary>
        static Desktop.PointI Pointer { get { return Desktop.PointerOfMessage; } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            picker.Move(Pointer);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            CaptureMouse();
            picker.Press(Pointer);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            picker.Release(Pointer);
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            picker.Drop();
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            picker.Cancel();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key == Key.Escape) picker.Cancel();
            else if (e.Key == Key.Enter || e.Key == Key.Space) picker.TakeDisplay();
            else return;
            e.Handled = true;
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            // On the way from one display to the other nobody is in front for a moment.
            Dispatcher.BeginInvoke((Action)picker.Leave, DispatcherPriority.Background);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            picker.Cancel();
        }
    }

    /// <summary>Darkness with a hole in it, and how large the hole is.</summary>
    sealed class Veil : FrameworkElement
    {
        static readonly Brush Dark = Theme.Brush(0x8C000000), Plate = Theme.Brush(0xF01B1B25);
        static readonly Pen Edge = Line(Theme.Accent, 2);
        Rect light = Rect.Empty;
        string size;

        public Veil()
        {
            IsHitTestVisible = false;
        }

        static Pen Line(Brush brush, double width)
        {
            Pen p = new Pen(brush, width);
            p.Freeze();
            return p;
        }

        /// <param name="text">null: the hole is everything there is, and needs no edge.</param>
        public void Show(Rect hole, string text)
        {
            if (light == hole && size == text) return;
            light = hole;
            size = text;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            if (light.IsEmpty)
            {
                d.DrawRectangle(Dark, null, new Rect(0, 0, w, h));
                return;
            }
            if (light.Top > 0) d.DrawRectangle(Dark, null, new Rect(0, 0, w, light.Top));
            if (light.Bottom < h) d.DrawRectangle(Dark, null, new Rect(0, light.Bottom, w, h - light.Bottom));
            if (light.Left > 0) d.DrawRectangle(Dark, null, new Rect(0, light.Top, light.Left, light.Height));
            if (light.Right < w) d.DrawRectangle(Dark, null, new Rect(light.Right, light.Top, w - light.Right, light.Height));
            if (size == null) return;
            // Around the hole, not over what will be in the picture; at the edge of the display there is no other place.
            Rect edge = Rect.Inflate(light, 1, 1);
            edge.Intersect(new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2)));
            if (!edge.IsEmpty) d.DrawRectangle(null, Edge, edge);

            FormattedText t = new FormattedText(size, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12.5, Theme.Text,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double wide = Math.Ceiling(t.Width) + 18, high = 24;
            double x = Math.Max(4, Math.Min(light.Right - wide, w - wide - 4)), y = light.Bottom + 8;
            if (y + high > h - 4) y = light.Bottom - high - 8;
            d.DrawRoundedRectangle(Plate, null, new Rect(x, y, wide, high), 7, 7);
            d.DrawText(t, new Point(x + 9, y + (high - t.Height) / 2));
        }
    }
}
