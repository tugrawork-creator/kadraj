using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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

        /// <summary>
        /// Brings the windows of Kadraj back that have made room, while one of ours is still in front: later, Windows would not let
        /// them come to the front any more. null = there are none, or they come back after something else.
        /// </summary>
        public Action ComeBack;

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
            if (ComeBack != null && windows.Any(w => w.IsActive)) ComeBack();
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
        readonly Border hint, size;
        readonly TextBlock sizeText = Ui.Text("", 15, FontWeights.Bold);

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

            // The darkness is ours, whatever Windows is set to.
            Resources.MergedDictionaries.Add(Theme.Glass);
            FontFamily = Theme.Font;
            FontSize = 14;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Image picture = new Image { Source = Pictures.FromPixels(shot.Pixels, shot.Width, shot.Height), Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            hint = Plate(Ui.Row(24, Hint(Sign(Glyph.Crop), Text.Get("Alan için sürükle")), Hint(Sign(Glyph.Window), Text.Get("Pencere için tıkla")), Hint(KeyCap("Enter"), Text.Get("Bütün ekran")), Hint(KeyCap("Esc"), Text.Get("Vazgeç"))), 54, 24);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 30, 0, 0);
            // The figures change all the time: they must not push each other about.
            Typography.SetNumeralAlignment(sizeText, FontNumeralAlignment.Tabular);
            size = Plate(sizeText, 34, 13);
            size.HorizontalAlignment = HorizontalAlignment.Left;
            Grid all = new Grid();
            foreach (UIElement e in new UIElement[] { picture, veil, size, hint }) all.Children.Add(e);
            Content = all;
        }

        static Border Plate(UIElement content, double height, double edge)
        {
            Border b = new Border
            {
                Background = Theme.Brush(0xF209080B), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Math.Min(20, height / 2)), Height = height, Padding = new Thickness(edge, 0, edge, 1),
                VerticalAlignment = VerticalAlignment.Top, Child = content, IsHitTestVisible = false
            };
            return Theme.Paint(b, Border.BorderBrushProperty, Theme.Rim);
        }

        static UIElement Hint(UIElement sign, string what)
        {
            return Ui.Row(9, sign, Ui.Text(what, 14.5, FontWeights.Bold));
        }

        static UIElement Sign(string glyph)
        {
            return Ui.Icon(glyph, 17, Theme.Text2);
        }

        static UIElement KeyCap(string name)
        {
            Border b = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text(name, 13, FontWeights.Bold) };
            return Theme.Paint(b, Border.BackgroundProperty, Theme.FillOver);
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
            veil.Show(light, isWhole && !isPressed);
            RectI pixels = isLit ? ShotRules.InPicture(area, Shot) : new RectI();
            sizeText.Text = pixels.Width + " × " + pixels.Height;
            size.Visibility = isLit && (!isWhole || isPressed) ? Visibility.Visible : Visibility.Hidden;
            if (isLit) PlaceSize(light);
            // The words must not hide what somebody wants to point at.
            Point at = new Point((pointer.X - Shot.Bounds.Left) * x, (pointer.Y - Shot.Bounds.Top) * y);
            bool isNear = at.Y < 110 && Math.Abs(at.X - Width / 2) < hint.ActualWidth / 2 + 40;
            hint.Visibility = isLit && !isPressed && !isNear ? Visibility.Visible : Visibility.Hidden;
        }

        /// <summary>Below the right end of what is chosen; at the edge of the display within it.</summary>
        void PlaceSize(Rect light)
        {
            const double away = 14;
            size.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double wide = size.DesiredSize.Width - size.Margin.Left, x = light.Right - wide, y = light.Bottom + away;
            if (y + size.Height > Height - 6)
            {
                y = light.Bottom - size.Height - away;
                x -= away;
            }
            size.Margin = new Thickness(Math.Max(6, Math.Min(x, Width - wide - 6)), Math.Max(6, y), 0, 0);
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

    /// <summary>Darkness with a hole in it, and the corners of the viewfinder around that: what is between them will be in the picture.</summary>
    sealed class Veil : FrameworkElement
    {
        /// <summary>The corners, and the darkness between them and what they stand around: that can be white as well.</summary>
        const double Thick = 4.5, Away = 4;
        static readonly Brush Dark = Theme.Brush(0x99000000);
        static readonly Pen Edge = Corners.Pen(Theme.Brush(0xB3F6F4F8), 1), Corner = Corners.Pen(Theme.Brush(0xFFF6F4F8), Thick);
        /// <summary>Around a whole display nothing is dark: there they need an edge of their own.</summary>
        static readonly Pen Shade = Corners.Pen(Theme.Brush(0x73000000), 13), Large = Corners.Pen(Theme.Brush(0xFFF6F4F8), 8);
        static readonly Geometry LargeCorner = Corners.UpperLeft(96, 16);
        Rect light = Rect.Empty;
        bool isWhole;

        public Veil()
        {
            IsHitTestVisible = false;
        }

        /// <param name="isWhole">The hole is everything there is.</param>
        public void Show(Rect hole, bool isWhole)
        {
            if (light == hole && this.isWhole == isWhole) return;
            light = hole;
            this.isWhole = isWhole;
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
            if (isWhole)
            {
                Rect inside = Rect.Inflate(new Rect(0, 0, w, h), -Math.Min(22, w / 8), -Math.Min(22, h / 8));
                Corners.Draw(d, inside, LargeCorner, Shade);
                Corners.Draw(d, inside, LargeCorner, Large);
                return;
            }
            if (light.Top > 0) d.DrawRectangle(Dark, null, new Rect(0, 0, w, light.Top));
            if (light.Bottom < h) d.DrawRectangle(Dark, null, new Rect(0, light.Bottom, w, h - light.Bottom));
            if (light.Left > 0) d.DrawRectangle(Dark, null, new Rect(0, light.Top, light.Left, light.Height));
            if (light.Right < w) d.DrawRectangle(Dark, null, new Rect(light.Right, light.Top, w - light.Right, light.Height));
            // Around the hole, not over what will be in the picture; at the edge of the display there is no other place.
            Rect edge = Rect.Inflate(light, 0.5, 0.5);
            edge.Intersect(new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)));
            if (!edge.IsEmpty) d.DrawRectangle(null, Edge, edge);
            double shorter = Math.Min(light.Width, light.Height);
            if (shorter < 16) return;
            Rect around = Rect.Inflate(light, Away + Thick / 2, Away + Thick / 2);
            around.Intersect(new Rect(Thick / 2, Thick / 2, Math.Max(0, w - Thick), Math.Max(0, h - Thick)));
            if (!around.IsEmpty) Corners.Draw(d, around, Corners.UpperLeft(Math.Min(34, shorter / 2.6), Math.Min(5, shorter / 8)), Corner);
        }
    }
}
