using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>
    /// A window without a frame that floats above all others, never takes the focus from the recorded program and is not
    /// in the picture itself. Where nothing is drawn, clicks go through it.
    /// </summary>
    class OverlayWindow : Window
    {
        /// <summary>
        /// WPF's own way to a transparent window is the better one, but some versions of Windows show such windows in every
        /// recording. There it is a window that Windows draws as glass, and it is cut to what can be seen of it.
        /// </summary>
        public static bool UsesGlass = !Desktop.CanHideLayered;

        protected RectI Area;
        protected double Scale = 1;
        /// <summary>Of the content, for glass: the radius of its corners, and how far its shadow reaches</summary>
        protected double Corner, Shade = 1;
        /// <summary>Clicks go through all of it.</summary>
        protected bool IsOnlySeen;
        /// <summary>It belongs to a place on the recorded display, and nobody can move it there: if Windows takes it to another one, it returns.</summary>
        protected bool Returns;
        readonly bool isGlass = UsesGlass;
        readonly CaptureSource recorded;
        RectI cut;
        DispatcherTimer away, returning;

        /// <param name="source">What is recorded: the window appears on the same display.</param>
        protected OverlayWindow(double width, double height, CaptureSource source)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = !isGlass;
            Background = Brushes.Transparent;
            Foreground = Theme.Text;
            FontFamily = Theme.Font;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            // It floats over a picture that can have any colour: ink is right there, also when Windows is light.
            Resources.MergedDictionaries.Add(Theme.Glass);
            Width = width;
            Height = height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            recorded = source;
            // It went off just now: then on the main display.
            const uint main = 1;
            if (!FindDisplay() && !Measure(Desktop.MonitorFromPoint(new Desktop.PointI(), main))) Area = new RectI(0, 0, 1280, 720);
        }

        /// <summary>Where the recorded display is now; false = it is away.</summary>
        bool FindDisplay()
        {
            CaptureSource now = recorded.Now();
            return now != null && Measure(now.Monitor);
        }

        bool Measure(IntPtr monitor)
        {
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            if (!Desktop.GetMonitorInfo(monitor, ref info)) return false;
            Area = info.WorkArea;
            uint x, y;
            if (Desktop.GetDpiForMonitor(monitor, 0, out x, out y) >= 0) Scale = x / 96.0;
            return true;
        }

        protected IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            long style = Desktop.GetWindowLongPtr(Handle, Desktop.ExStyle).ToInt64();
            Desktop.SetWindowLongPtr(Handle, Desktop.ExStyle, new IntPtr(style | Desktop.NoActivate | Desktop.ToolWindow | (IsOnlySeen && !isGlass ? Desktop.Transparent : 0)));
            HwndSource source = HwndSource.FromHwnd(Handle);
            if (isGlass)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                Desktop.MakeGlass(Handle);
                LayoutUpdated += delegate { Cut(); };
            }
            Desktop.HideFromCapture(Handle);
            source.AddHook(delegate(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                const int mouseActivate = 0x21, doNotActivate = 3, hitTest = 0x84, displayChange = 0x7E;
                if (message == displayChange && Returns) ReturnSoon();
                if (message == hitTest && isGlass && IsOnlySeen) MakeWay();
                if (message != mouseActivate) return IntPtr.Zero;
                handled = true;
                return new IntPtr(doNotActivate);
            });
            Place();
        }

        /// <summary>The displays have changed. It takes Windows a moment until it knows them all.</summary>
        void ReturnSoon()
        {
            if (returning != null) returning.Stop();
            int tries = 0;
            returning = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            returning.Tick += delegate
            {
                bool isThere = FindDisplay();
                if (isThere) Place();
                // If it comes back later than that, Windows tells again.
                if (isThere || ++tries == 5) returning.Stop();
            };
            returning.Start();
        }

        // ------------------------------------------------------------------ Only for glass

        /// <summary>Glass takes the clicks on all of the window, so there must not be more of it than can be seen.</summary>
        void Cut()
        {
            FrameworkElement content = Content as FrameworkElement;
            if (content == null || !content.IsArrangeValid || Handle == IntPtr.Zero) return;
            Rect r = content.TransformToAncestor(this).TransformBounds(new Rect(content.RenderSize));
            r.Inflate(Shade, Shade);
            r.Intersect(new Rect(0, 0, ActualWidth, ActualHeight));
            // Not that of the display on which it appeared: somebody may have moved it to another one.
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            RectI next = r.IsEmpty || away != null ? new RectI() : new RectI((int)Math.Floor(r.Left * scale), (int)Math.Floor(r.Top * scale), (int)Math.Ceiling(r.Right * scale), (int)Math.Ceiling(r.Bottom * scale));
            if (next.Left == cut.Left && next.Top == cut.Top && next.Right == cut.Right && next.Bottom == cut.Bottom) return;
            cut = next;
            Desktop.CutTo(Handle, cut, (int)Math.Round((Corner + Shade) * scale));
        }

        /// <summary>Glass lets no clicks through. A window that is only to be seen goes away while the pointer is where it was.</summary>
        void MakeWay()
        {
            if (away != null || cut.Width == 0) return;
            RectI window, place = cut;
            Desktop.GetWindowRect(Handle, out window);
            place = new RectI(window.Left + place.Left, window.Top + place.Top, window.Left + place.Right, window.Top + place.Bottom);
            away = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            away.Tick += delegate
            {
                Desktop.PointI p;
                if (Desktop.GetCursorPos(out p) && p.X >= place.Left && p.X < place.Right && p.Y >= place.Top && p.Y < place.Bottom) return;
                away.Stop();
                away = null;
                Cut();
            };
            away.Start();
            Cut();
        }

        protected override void OnClosed(EventArgs e)
        {
            if (away != null) away.Stop();
            if (returning != null) returning.Stop();
            base.OnClosed(e);
        }

        /// <summary>Upper left corner on the desktop, in pixels.</summary>
        protected virtual Desktop.PointI Position(int width, int height)
        {
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Area.Top + (Area.Height - height) / 2);
        }

        void Place()
        {
            int w = (int)Math.Round(Width * Scale), h = (int)Math.Round(Height * Scale);
            Desktop.PointI p = KadrajWindow.IsTest ? new Desktop.PointI(KadrajWindow.Beyond, 0) : Position(w, h);
            const uint noActivate = 0x10, noOrder = 4;
            // Twice: the first time it may arrive on a display with another scale, and is resized there.
            for (int i = 0; i < 2; i++) Desktop.SetWindowPos(Handle, IntPtr.Zero, p.X, p.Y, w, h, noActivate | noOrder);
        }

        protected static Effect Shadow()
        {
            return new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.45, Color = Colors.Black };
        }

        /// <summary>A black plate that can be read on any background, with a shadow that is drawn only once.</summary>
        protected static Grid Plate(UIElement content, Thickness padding)
        {
            CornerRadius radius = new CornerRadius(20);
            Grid g = new Grid();
            g.Children.Add(new Border { Background = Brushes.Black, CornerRadius = radius, Margin = new Thickness(1), CacheMode = new BitmapCache(), Effect = Shadow() });
            Border plate = new Border { BorderThickness = new Thickness(1), CornerRadius = radius, Padding = padding, Child = content };
            Theme.Paint(plate, Border.BackgroundProperty, Theme.Ground);
            g.Children.Add(Theme.Paint(plate, Border.BorderBrushProperty, Theme.Rim));
            return g;
        }
    }

    /// <summary>A round live picture of the camera that can be dragged around, or whoever stands in for it.</summary>
    sealed class CameraBubbleWindow : OverlayWindow
    {
        const double Side = 200, Room = 20;
        /// <summary>The ears of a character are above its circle, its paws a little below. Without a card it is wider as well.</summary>
        const double Ears = 54, Paws = 26, Arms = CharacterView.Beside * Side;
        /// <summary>What there is of it below the circle</summary>
        readonly double below;
        /// <summary>Somebody without a card, and the place that they need; null: everybody else</summary>
        readonly CharacterView free;
        readonly Grid stand;
        /// <summary>The edge on which they stood when they were last looked at, on the desktop (pixels)</summary>
        int floor;
        /// <summary>The user has them at the mouse.</summary>
        bool isHeld;

        /// <summary>
        /// Whether something covers all of this display at this point, so that the taskbar is behind it. Tests, which must not
        /// look at the desktop, answer for themselves.
        /// </summary>
        public static Func<RectI, Desktop.PointI, bool> IsCovered = delegate(RectI display, Desktop.PointI at)
        {
            RectI window;
            return !KadrajWindow.IsTest && Desktop.GetWindowRect(Desktop.GetAncestor(Desktop.WindowFromPoint(at), 2), out window)
                && window.Left <= display.Left && window.Top <= display.Top && window.Right >= display.Right && window.Bottom >= display.Bottom;
        };

        public CameraBubbleWindow(CameraView view, CaptureSource source) : base(Side + 2 * Room, Side + 2 * Room, source)
        {
            Grid all = new Grid { Width = Side, Height = Side };
            all.Children.Add(new Ellipse { Fill = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black } });
            all.Children.Add(view);
            all.Children.Add(new Ellipse { Stroke = Theme.Brush(0xFFF6F4F8), StrokeThickness = 3 });
            all.Cursor = Cursors.SizeAll;
            all.MouseLeftButtonDown += delegate { DragMove(); };
            Content = all;
            Corner = Side / 2;
            Shade = Room;
        }

        /// <summary>It speaks with what the recording hears: so one sees that it does hear something.</summary>
        public CameraBubbleWindow(CharacterStyle who, RecordingCoordinator coordinator, CaptureSource source)
            : base(Side + 2 * (who.HasCard ? Room : Arms), Ears + Side + Paws + 2 * Room, source)
        {
            CharacterView view = new CharacterView { Character = who };
            Grid round = new Grid { Width = Side, Height = Side, Margin = new Thickness(0, Ears, 0, Paws) };
            if (who.HasCard)
            {
                round.Children.Add(new Ellipse { Fill = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black } });
                round.Children.Add(new Ellipse { Stroke = Theme.Brush(0xFFF6F4F8), StrokeThickness = 3, Margin = new Thickness(-3) });
            }
            round.Children.Add(view);
            // As large as all of it: where glass is needed, the window ends there.
            Border all = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Room, 0, 0), Child = round };
            FrameworkElement grip = round;
            if (!who.HasCard)
            {
                // It is held where it can be seen: Windows lets the clicks through everywhere else.
                all.Background = Brushes.Transparent;
                round.Margin = new Thickness(Arms, Ears, Arms, Paws);
                grip = all;
                free = view;
                stand = round;
                floor = Area.Bottom;
                LocationChanged += delegate { Stand(); };
            }
            grip.Cursor = Cursors.SizeAll;
            grip.MouseLeftButtonDown += delegate
            {
                isHeld = true;
                try
                {
                    DragMove();
                }
                finally
                {
                    isHeld = false;
                }
                Stand();
            };
            Content = all;
            Corner = who.HasCard ? Side / 2 : 0;
            Shade = who.HasCard ? Room : 0;
            below = Paws;
            Action hear = delegate
            {
                view.Hear(coordinator.Status.IsPaused ? -1 : coordinator.Status.Peak);
                Stand();
            };
            coordinator.StatusChanged += hear;
            Closed += delegate { coordinator.StatusChanged -= hear; };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Stand();
        }

        /// <summary>
        /// As in the video: somebody without a card stands on the lower edge, and is whole everywhere else. That edge is the
        /// taskbar, and the end of the display while a program covers that: whoever stands on it goes down with it and comes
        /// back up. Let go below it they stand on it, too.
        /// </summary>
        void Stand()
        {
            if (free == null) return;
            RectI window;
            Desktop.MonitorInfo display = new Desktop.MonitorInfo();
            display.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            if (!Desktop.GetWindowRect(Handle, out window) || !Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(Handle, 2), ref display)) return;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
            int feet = window.Top + Feet(scale), edge = display.WorkArea.Bottom, end = display.Bounds.Bottom;
            // Beside them: they may be standing in front of the taskbar themselves.
            if (edge < end && IsCovered(display.Bounds, new Desktop.PointI(window.Left - 4 < display.Bounds.Left ? window.Right + 4 : window.Left - 4, (edge + end) / 2))) edge = end;
            bool stood = Math.Abs(feet - floor) <= 1;
            floor = edge;
            if (!isHeld && (feet > edge || stood && feet < edge))
            {
                const uint noSize = 1, noOrder = 4, noActivate = 0x10;
                if (Desktop.SetWindowPos(Handle, IntPtr.Zero, window.Left, window.Top + edge - feet, 0, 0, noSize | noOrder | noActivate)) feet = edge;
            }
            StandOn((edge - feet) / scale);
        }

        /// <summary>From the upper end of the window to where they stand, in whole pixels as WPF lays it out.</summary>
        static int Feet(double scale)
        {
            return (int)(Math.Round(Room * scale) + Math.Round(Ears * scale) + Math.Round(Side * scale));
        }

        /// <param name="room">So far below their circle is the edge (units). Negative: they are held lower than that.</param>
        void StandOn(double room)
        {
            bool isNear = Math.Abs(room) < Paws;
            free.Ground = isNear ? Math.Max(0, room) : double.NaN;
            stand.Margin = new Thickness(Arms, Ears, Arms, isNear ? Math.Max(0, room) : Paws);
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            // Whoever has no card stands on the edge, which is where the taskbar begins.
            if (free != null) return new Desktop.PointI(Area.Right - width, Area.Bottom - Feet(Scale));
            int edge = (int)((32 - Room) * Scale), foot = (int)(Math.Max(0, 32 - Room - below) * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Bottom - height - foot);
        }
    }

    /// <summary>
    /// The large live picture of a recording of the camera alone: whoever speaks into a camera wants to see what it sees.
    /// It is near the upper edge, where most cameras are, so that the eyes stay with the lens.
    /// </summary>
    sealed class CameraStageWindow : OverlayWindow
    {
        const double Room = 20, Round = 18;

        /// <param name="proportions">Width of the camera's pictures by their height</param>
        public CameraStageWindow(CameraView view, double proportions, CaptureSource source) : base(100, 100, source)
        {
            // Two fifths of the display, but not so high that the bar below would not fit.
            double width = Math.Min(Math.Min(760, Area.Width / Scale * 0.4), (Area.Height / Scale - 170) * proportions), height = width / proportions;
            Width = width + 2 * Room;
            Height = height + 2 * Room;
            PictureHeight = (int)Math.Min(720, Math.Ceiling(height * Scale));
            view.Corner = Corner = Round;
            Shade = Room;
            Grid all = new Grid { Width = width, Height = height };
            all.Children.Add(new Border
            {
                Background = Brushes.Black, CornerRadius = new CornerRadius(Round),
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black }
            });
            all.Children.Add(view);
            all.Children.Add(new Border { BorderBrush = Theme.Brush(0xFFF6F4F8), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(Round) });
            all.Cursor = Cursors.SizeAll;
            all.MouseLeftButtonDown += delegate { DragMove(); };
            Content = all;
        }

        /// <summary>How many rows the pictures need to be sharp here.</summary>
        public readonly int PictureHeight;

        protected override Desktop.PointI Position(int width, int height)
        {
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Area.Top + (int)((28 - Room) * Scale));
        }
    }

    /// <summary>The live picture of a camera, mirrored, and cut to a circle or to a rectangle with round corners.</summary>
    sealed class CameraView : FrameworkElement, IDisposable
    {
        /// <summary>Of the rectangle; negative: a circle.</summary>
        public double Corner = -1;
        readonly CameraPicture picture;

        /// <param name="shared">A picture that other views show as well; null = one of its own</param>
        public CameraView(CameraPicture shared = null)
        {
            picture = shared ?? new CameraPicture();
            picture.Changed += InvalidateVisual;
        }

        /// <summary>Begins to show the camera.</summary>
        public Task Show(CameraCapture camera, int pixels)
        {
            return picture.Show(camera, pixels);
        }

        public bool HasPicture { get { return picture.Bitmap != null; } }

        protected override void OnRender(DrawingContext d)
        {
            WriteableBitmap bitmap = picture.Bitmap;
            if (bitmap == null) return;
            double side = Math.Min(ActualWidth, ActualHeight), scale = side / Math.Min(bitmap.PixelWidth, bitmap.PixelHeight);
            // A rectangle is filled, too: what does not fit is cut off at both sides.
            if (Corner >= 0) scale = Math.Max(ActualWidth / bitmap.PixelWidth, ActualHeight / bitmap.PixelHeight);
            double w = bitmap.PixelWidth * scale, h = bitmap.PixelHeight * scale, cx = ActualWidth / 2, cy = ActualHeight / 2;
            if (Corner >= 0) d.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), Corner, Corner));
            else d.PushClip(new EllipseGeometry(new Point(cx, cy), side / 2, side / 2));
            d.PushTransform(new ScaleTransform(-1, 1, cx, cy));
            d.DrawImage(bitmap, new Rect(cx - w / 2, cy - h / 2, w, h));
            d.Pop();
            d.Pop();
        }

        /// <summary>MTA threads, before the camera is closed.</summary>
        public void Dispose()
        {
            picture.Dispose();
        }
    }

    /// <summary>The floating windows of a recording. Thread of the interface.</summary>
    sealed class RecordingOverlays
    {
        CountdownWindow countdown;
        RecordingFrame frame;
        CameraBubbleWindow bubble;
        CameraStageWindow stage;
        CameraView view;
        ControlBarWindow bar;
        RecordingSignWindow sign;
        DeskWindow desk;
        ChatWindow chat;

        public readonly Dispatcher Dispatcher = Dispatcher.CurrentDispatcher;

        /// <summary>Only for tests: is told which window comes next, and may throw.</summary>
        public static Action<Type> Appears = delegate { };

        /// <param name="isLow">Below the middle of the display, see CountdownWindow</param>
        public async Task<bool> Count(int seconds, CaptureSource source, bool isLow = false, bool isLive = false)
        {
            Appears(typeof(CountdownWindow));
            countdown = new CountdownWindow(seconds, source, isLow, isLive);
            // The camera alone has no edges on the desktop.
            if (!isLow) frame = new RecordingFrame(source);
            if (frame != null) frame.Show();
            try
            {
                return await countdown.Run();
            }
            finally
            {
                CloseFrame();
            }
        }

        public void CancelCountdown()
        {
            if (countdown != null) countdown.Cancel();
            countdown = null;
            CloseFrame();
        }

        void CloseFrame()
        {
            if (frame != null) frame.Close();
            frame = null;
        }

        public async Task ShowBubble(CameraCapture camera, CaptureSource source)
        {
            Appears(typeof(CameraBubbleWindow));
            view = new CameraView();
            await view.Show(camera, 400);
            bubble = new CameraBubbleWindow(view, source);
            bubble.Show();
        }

        public void ShowBubble(CharacterStyle who, RecordingCoordinator coordinator, CaptureSource source)
        {
            Appears(typeof(CameraBubbleWindow));
            bubble = new CameraBubbleWindow(who, coordinator, source);
            bubble.Show();
        }

        /// <summary>For the recording of a game, in place of the bar.</summary>
        public void ShowSign(RecordingCoordinator coordinator, CaptureSource source)
        {
            Appears(typeof(RecordingSignWindow));
            sign = new RecordingSignWindow(coordinator, source);
            sign.Show();
        }

        /// <summary>For a recording of the camera alone.</summary>
        public async Task ShowStage(CameraCapture camera, CaptureSource source)
        {
            Appears(typeof(CameraStageWindow));
            view = new CameraView();
            stage = new CameraStageWindow(view, camera.Width / (double)Math.Max(1, camera.Height), source);
            await view.Show(camera, stage.PictureHeight);
            stage.Show();
        }

        public void ShowBar(RecordingCoordinator coordinator, CaptureSource source)
        {
            Appears(typeof(ControlBarWindow));
            bar = new ControlBarWindow(coordinator, source);
            bar.Show();
        }

        public void ShowChat(RecordingCoordinator coordinator, CaptureSource source, ChatOptions options)
        {
            Appears(typeof(ChatWindow));
            Kadraj.Live.TwitchChat reads = new Kadraj.Live.TwitchChat(options.Channel);
            try
            {
                chat = new ChatWindow(options, reads, coordinator.MarkForChat, source, coordinator.CountChat);
            }
            catch (Exception)
            {
                reads.Dispose();
                throw;
            }
            chat.Show();
        }

        public bool HasDesk { get { return desk != null; } }
        /// <summary>It stands on another display than what is recorded.</summary>
        public bool IsDeskElsewhere { get; private set; }

        /// <param name="above">See DeskWindow</param>
        public void ToggleDesk(RecordingCoordinator coordinator, CaptureSource source, Desktop.PointI? above, bool isElsewhere)
        {
            if (desk != null)
            {
                desk.Close();
                return;
            }
            Appears(typeof(DeskWindow));
            IsDeskElsewhere = isElsewhere;
            desk = new DeskWindow(coordinator, source, above);
            desk.Closed += delegate { desk = null; };
            desk.Show();
        }

        public Task Hide()
        {
            CancelCountdown();
            if (desk != null) desk.Close();
            if (bar != null) bar.Close();
            if (bubble != null) bubble.Close();
            if (stage != null) stage.Close();
            if (sign != null) sign.Close();
            if (chat != null) chat.Close();
            chat = null;
            sign = null;
            bar = null;
            bubble = null;
            stage = null;
            CameraView old = view;
            view = null;
            return old == null ? Task.FromResult(0) : Task.Run(delegate { old.Dispose(); });
        }
    }
}
