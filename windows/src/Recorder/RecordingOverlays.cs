using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Live;
using Kadraj.Interop;
using Kadraj.Rendering;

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
        readonly bool isGlass = UsesGlass;
        RectI cut;
        DispatcherTimer away;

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
            Width = width;
            Height = height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

            IntPtr monitor = source.Monitor;
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            if (!Desktop.GetMonitorInfo(monitor, ref info))
            {
                // It went off just now: then on the main display.
                const uint main = 1;
                monitor = Desktop.MonitorFromPoint(new Desktop.PointI(), main);
                if (!Desktop.GetMonitorInfo(monitor, ref info)) info.WorkArea = new RectI(0, 0, 1280, 720);
            }
            Area = info.WorkArea;
            uint x, y;
            if (Desktop.GetDpiForMonitor(monitor, 0, out x, out y) >= 0) Scale = x / 96.0;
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
                const int mouseActivate = 0x21, doNotActivate = 3, hitTest = 0x84;
                if (message == hitTest && isGlass && IsOnlySeen) MakeWay();
                if (message != mouseActivate) return IntPtr.Zero;
                handled = true;
                return new IntPtr(doNotActivate);
            });
            Place();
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

        /// <summary>A dark panel that can be read on any background, with a shadow that is drawn only once.</summary>
        protected static Grid Smoke(UIElement content, double radius, Thickness padding)
        {
            Grid g = new Grid();
            g.Children.Add(new Border
            {
                Background = Brushes.Black, CornerRadius = new CornerRadius(radius), Margin = new Thickness(1), CacheMode = new BitmapCache(),
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Direction = 270, Opacity = 0.42, Color = Colors.Black }
            });
            g.Children.Add(new Border
            {
                Background = Theme.Brush(0xFF1B1B25), BorderBrush = Theme.Gradient(0x73FFFFFF, 0x1AFFFFFF, 0x40FFFFFF), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(radius), Padding = padding, Child = content
            });
            return g;
        }

        protected static Button Pill(string title, string glyph, Brush back, Action action)
        {
            Button b = Ui.Button(title, action, "Button", glyph);
            b.Background = back;
            b.BorderThickness = new Thickness(0);
            b.Foreground = Brushes.White;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.Focusable = false;
            return b;
        }
    }

    /// <summary>"3, 2, 1" in the middle of the display.</summary>
    sealed class CountdownWindow : OverlayWindow
    {
        readonly TextBlock number = Ui.Centered(Ui.Text("", 128, FontWeights.Bold));
        readonly TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        readonly int seconds;
        long start;
        int shown;
        bool hasKey;
        const int EscapeId = 0x4B45;

        /// <summary>Not in the middle of the display but below it: there the large picture of a camera stays free.</summary>
        readonly bool isLow;

        /// <param name="isLive">The recording is streamed as well: the countdown says so.</param>
        public CountdownWindow(int seconds, CaptureSource source, bool isLow = false, bool isLive = false) : base(300, 320, source)
        {
            this.seconds = seconds;
            this.isLow = isLow;
            number.RenderTransformOrigin = new Point(0.5, 0.5);
            number.RenderTransform = new ScaleTransform(1, 1);
            TextOptions.SetTextFormattingMode(number, TextFormattingMode.Ideal);
            Button cancel = Pill(Text.Get("İptal"), null, Theme.Brush(0x2EFFFFFF), Cancel);
            cancel.HorizontalAlignment = HorizontalAlignment.Center;
            cancel.Padding = new Thickness(20, 0, 20, 0);
            TextBlock note = Ui.Text(isLive ? Text.Get("Kayıt ve yayın başlıyor…") : Text.Get("Kayıt başlıyor…"), 13, FontWeights.Medium, Theme.Text2);
            note.HorizontalAlignment = HorizontalAlignment.Center;
            Grid card = Smoke(Ui.Centered(Ui.Column(12, new Border { Height = 140, Child = number }, note, cancel)), 44, new Thickness(0));
            card.Width = 240;
            card.Height = 264;
            Content = Ui.Centered(card);
            Corner = 44;
            Shade = 25;
            timer.Tick += delegate { Tick(); };
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            if (!isLow) return base.Position(width, height);
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Area.Top + (int)(Area.Height * 0.72) - height / 2);
        }

        /// <summary>False if it was cancelled.</summary>
        public Task<bool> Run()
        {
            Show();
            // Without taking the focus from the program that is recorded, the key has to be asked for system-wide.
            hasKey = Desktop.RegisterHotKey(Handle, EscapeId, 0x4000, 0x1B);
            HwndSource.FromHwnd(Handle).AddHook(delegate(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                if (message == 0x312 && w.ToInt32() == EscapeId) Cancel();
                return IntPtr.Zero;
            });
            start = RecordingClock.Now;
            Tick();
            timer.Start();
            return done.Task;
        }

        void Tick()
        {
            double passed = (RecordingClock.Now - start) / (double)RecordingClock.Second;
            if (passed >= seconds)
            {
                End(true);
                return;
            }
            int value = seconds - (int)passed;
            if (value == shown) return;
            shown = value;
            number.Text = value.ToString();
            DoubleAnimation grow = new DoubleAnimation(1.45, 1, TimeSpan.FromSeconds(0.35)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } };
            number.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            number.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            number.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.2)));
        }

        public void Cancel()
        {
            End(false);
        }

        void End(bool finished)
        {
            if (!timer.IsEnabled && done.Task.IsCompleted) return;
            timer.Stop();
            if (hasKey) Desktop.UnregisterHotKey(Handle, EscapeId);
            hasKey = false;
            Close();
            done.TrySetResult(finished);
        }
    }

    /// <summary>A round live picture of the camera that can be dragged around.</summary>
    sealed class CameraBubbleWindow : OverlayWindow
    {
        const double Side = 200, Room = 20;

        public CameraBubbleWindow(CameraView view, CaptureSource source) : base(Side + 2 * Room, Side + 2 * Room, source)
        {
            Grid all = new Grid { Width = Side, Height = Side };
            all.Children.Add(new Ellipse { Fill = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black } });
            all.Children.Add(view);
            all.Children.Add(new Ellipse { Stroke = Theme.Brush(0xEBFFFFFF), StrokeThickness = 3 });
            all.Cursor = Cursors.SizeAll;
            all.MouseLeftButtonDown += delegate { DragMove(); };
            Content = all;
            Corner = Side / 2;
            Shade = Room;
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int edge = (int)((32 - Room) * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Bottom - height - edge);
        }
    }

    /// <summary>
    /// The large live picture of a recording of the camera alone: whoever speaks into a camera wants to see what it sees.
    /// It is near the upper edge, where most cameras are, so that the eyes stay with the lens.
    /// </summary>
    sealed class CameraStageWindow : OverlayWindow
    {
        const double Room = 20, Round = 14;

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
            all.Children.Add(new Border { BorderBrush = Theme.Brush(0xEBFFFFFF), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(Round) });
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

    /// <summary>Four small bars that show how loud the microphone is. They fall one at a time.</summary>
    sealed class LevelMeter : FrameworkElement
    {
        static readonly double[] Limits = { 0.003, 0.012, 0.05, 0.2 };
        static readonly Brush On = Theme.Brush(0xF2FFFFFF), Off = Theme.Brush(0x40FFFFFF);
        int level;

        public LevelMeter()
        {
            Width = 17;
            Height = 14;
            VerticalAlignment = VerticalAlignment.Center;
        }

        public void Feed(float peak)
        {
            int now = 0;
            while (now < 4 && peak >= Limits[now]) now++;
            now = Math.Max(now, level - 1);
            if (now == level) return;
            level = now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            for (int i = 0; i < 4; i++)
            {
                double h = 5 + 3 * i;
                d.DrawRoundedRectangle(i < level ? On : Off, null, new Rect(i * 4.5, 14 - h, 2.5, h), 1.25, 1.25);
            }
        }
    }

    /// <summary>The small bar at the lower edge: time, devices, pause, stop, throw away.</summary>
    sealed class ControlBarWindow : OverlayWindow
    {
        const double Room = 22;
        readonly RecordingCoordinator coordinator;
        readonly Ellipse dot = new Ellipse { Width = 10, Height = 10, Fill = Theme.Record, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock clock = Ui.Text("00:00", 15, FontWeights.SemiBold), warning = Ui.Text("", 12, FontWeights.Medium, Theme.Warning);
        readonly TextBlock warningSign = Ui.Icon(Glyph.Warning, 12, Theme.Warning);
        readonly TextBlock microphone = Ui.Icon(Glyph.Microphone, 15), camera = Ui.Icon(Glyph.Video, 15);
        readonly LevelMeter meter = new LevelMeter();
        readonly TextBlock markCount = Ui.Text("", 13, FontWeights.SemiBold);
        readonly Border live = LiveBadge(11);
        readonly TextBlock liveRate = Ui.Text("", 12.5, FontWeights.Medium, Theme.Text2);
        readonly Stack warningRow, normal, question, marks;
        readonly Button pause;

        public ControlBarWindow(RecordingCoordinator coordinator, CaptureSource source) : base(620, 130, source)
        {
            this.coordinator = coordinator;
            clock.MinWidth = 46;
            clock.FontFamily = Theme.Display;
            System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
            warningRow = Ui.Row(6, warningSign, warning);
            warningRow.HorizontalAlignment = HorizontalAlignment.Center;
            warningRow.Margin = new Thickness(0, 9, 0, -5);
            Ui.Show(warningRow, false);

            pause = Round(Glyph.Pause, Text.Get("Duraklat"), coordinator.TogglePause);
            marks = Ui.Row(4, Ui.Icon(Glyph.Flag, 13, Theme.Orange), markCount);
            marks.ToolTip = Text.Format("İşaretlediğin anlar. Yenisi için: %@", HotKeys.MarkName);
            normal = Ui.Row(12,
                Ui.Row(6, microphone, meter), camera, marks, Ui.VerticalLine(22),
                pause,
                Ui.Explain(Pill(Text.Get("Durdur"), Glyph.Stop, Theme.Record, delegate { Task t = coordinator.Stop(); }), Text.Format("Kaydı durdur ve düzenleyicide aç (%@)", HotKeys.RecordName)),
                Round(Glyph.Delete, Text.Get("Kaydı iptal et ve Geri Dönüşüm Kutusu'na taşı"), delegate { Ask(true); }));
            question = Ui.Row(10, Ui.Text(Text.Get("Kayıt silinsin mi?"), 13, FontWeights.Medium),
                Pill(Text.Get("Sil"), Glyph.Delete, Theme.Record, delegate { Task t = coordinator.Cancel(); }),
                Pill(Text.Get("Vazgeç"), null, Theme.Brush(0x33FFFFFF), delegate { Ask(false); }));
            Ui.Show(question, false);
            Ui.Show(live, false);
            Ui.Show(liveRate, false);
            liveRate.MinWidth = 64;
            System.Windows.Documents.Typography.SetNumeralAlignment(liveRate, FontNumeralAlignment.Tabular);
            Stack controls = Ui.Row(12, dot, clock, Ui.Row(7, live, liveRate), Ui.VerticalLine(22), normal, question);
            controls.Height = 50;
            Grid pill = Smoke(Ui.Column(0, warningRow, controls), 25, new Thickness(18, 0, 12, 0));
            pill.HorizontalAlignment = HorizontalAlignment.Center;
            pill.VerticalAlignment = VerticalAlignment.Bottom;
            pill.Margin = new Thickness(Room, 0, Room, Room);
            pill.MouseLeftButtonDown += delegate { DragMove(); };
            Content = pill;
            Corner = 25;
            Shade = Room;

            coordinator.StatusChanged += Update;
            Closed += delegate { coordinator.StatusChanged -= Update; };
            Update();
        }

        static Button Round(string glyph, string tip, Action action)
        {
            Button b = Ui.IconButton(glyph, tip, action, "RoundButton");
            b.Background = Theme.Brush(0x24FFFFFF);
            b.Focusable = false;
            return b;
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Area.Bottom - height - (int)(2 * Scale));
        }

        void Ask(bool ask)
        {
            Ui.Show(question, ask);
            Ui.Show(normal, !ask);
        }

        void Update()
        {
            RecordingStatus s = coordinator.Status;
            string text = Format.Clock(s.Elapsed);
            if (clock.Text != text) clock.Text = text;
            // Ten times a second is enough for a pulse, and an animation would keep the processor busy all the time.
            dot.Opacity = s.IsPaused ? 1 : 0.65 + 0.35 * Math.Cos(s.Elapsed / 1.6 * 2 * Math.PI);
            dot.Fill = s.IsPaused ? Theme.Warning : Theme.Record;
            string glyph = s.IsPaused ? Glyph.Play : Glyph.Pause, tip = s.IsPaused ? Text.Get("Devam et") : Text.Get("Duraklat");
            if ((string)pause.ToolTip != tip)
            {
                ((TextBlock)pause.Content).Text = glyph;
                Ui.Tip(pause, tip);
            }

            microphone.Text = s.Microphone == DeviceState.On ? Glyph.Microphone : Glyph.MicrophoneOff;
            microphone.Foreground = Tint(s.Microphone);
            microphone.ToolTip = s.Microphone == DeviceState.On ? Text.Get("Mikrofon kaydediliyor") : Text.Get("Mikrofon kaydedilmiyor");
            Ui.Show(meter, s.Microphone == DeviceState.On);
            if (!s.IsPaused) meter.Feed(s.Peak);
            Ui.Show(camera, s.Camera != DeviceState.Off);
            camera.Foreground = Tint(s.Camera);
            Ui.Show(marks, s.Marks > 0);
            if (markCount.Text != s.Marks.ToString()) markCount.Text = s.Marks.ToString();
            camera.ToolTip = s.Camera == DeviceState.On ? Text.Get("Kamera kaydediliyor") : Text.Get("Kamera kaydedilmiyor");

            ShowLive(live, s);
            // How much goes out tells at a glance whether the stream flows.
            Ui.Show(liveRate, s.Live == LiveState.Live);
            string rate = Text.Format("%@ Mb/sn", s.LiveRate.ToString("0.0", Text.Culture));
            if (s.Live == LiveState.Live && liveRate.Text != rate) liveRate.Text = rate;
            liveRate.ToolTip = live.ToolTip;
            string problem = s.Warning ?? (s.IsPaused ? Text.Get("Duraklatıldı") : null);
            // Why the stream has trouble is told by the badge; the warning about it tells the same.
            bool aboutLive = s.Warning != null && !s.ClipFailed && !s.DiskLow && s.Live != null &&
                (s.Live == LiveState.Failed || s.Live == LiveState.Reconnecting || s.Live == LiveState.Connecting && s.LiveProblem != null);
            warningRow.ToolTip = aboutLive ? live.ToolTip : null;
            Ui.Show(warningRow, problem != null);
            if (problem == null) return;
            warning.Text = problem;
            warningSign.Text = s.Warning != null ? Glyph.Warning : Glyph.Pause;
        }

        static Brush Tint(DeviceState state)
        {
            return state == DeviceState.On ? Theme.Text : state == DeviceState.Lost ? Theme.Warning : Theme.Text3;
        }

        /// <summary>"LIVE" on red; on yellow while it connects, grey when it has stopped.</summary>
        public static Border LiveBadge(double size)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Text(Text.Get("CANLI"), size, FontWeights.Bold), Background = Theme.Record
            };
        }

        public static void ShowLive(Border badge, RecordingStatus s)
        {
            Ui.Show(badge, s.Live != null);
            if (s.Live == null) return;
            LiveState state = s.Live.Value;
            badge.Background = state == LiveState.Live ? Theme.Record : state == LiveState.Failed || state == LiveState.Ended ? Theme.Brush(0x45FFFFFF) : Theme.Brush(0xFFB8860B);
            string tip;
            switch (state)
            {
                case LiveState.Connecting:
                    tip = s.LiveProblem != null ? Text.Format("%@ ile bağlantı kurulamadı, yeniden deneniyor. %@", s.LiveName, s.LiveProblem) : Text.Format("%@ ile bağlantı kuruluyor…", s.LiveName);
                    break;
                case LiveState.Live: tip = Text.Format("%@ yayında: %@ Mb/sn, %@ kare gönderilemedi", s.LiveName, s.LiveRate.ToString("0.0", Text.Culture), s.LiveDropped.ToString(Text.Culture)); break;
                case LiveState.Reconnecting:
                    tip = s.LiveProblem != null ? Text.Format("%@ ile bağlantı koptu, yeniden deneniyor. %@", s.LiveName, s.LiveProblem) : Text.Format("%@ ile bağlantı koptu, yeniden deneniyor", s.LiveName);
                    break;
                default: tip = s.LiveProblem != null ? Text.Format("Yayın durdu: %@", s.LiveProblem) : Text.Get("Yayın durdu"); break;
            }
            if ((string)badge.ToolTip != tip) badge.ToolTip = tip;
        }
    }

    /// <summary>
    /// All that Kadraj shows while a game is recorded: a small sign in the upper right corner. Clicks go through it, and it
    /// is not in the picture.
    /// </summary>
    sealed class RecordingSignWindow : OverlayWindow
    {
        readonly RecordingCoordinator coordinator;
        readonly Ellipse dot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Record, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock clock = Ui.Text("00:00", 12.5, FontWeights.SemiBold), markCount = Ui.Text("", 12.5, FontWeights.SemiBold);
        readonly Stack marks;
        readonly Border live = ControlBarWindow.LiveBadge(9.5);
        /// <summary>While the last seconds are kept: what the sign says for a moment, and until when.</summary>
        string news;
        long newsUntil;
        int clips;
        bool wasSaving, hasFailed;

        public RecordingSignWindow(RecordingCoordinator coordinator, CaptureSource source) : base(260, 40, source)
        {
            marks = Ui.Row(3, Ui.Icon(coordinator.IsKeeping ? Glyph.Film : Glyph.Flag, 11, Theme.Orange), markCount);
            this.coordinator = coordinator;
            // Nobody can look it up in the middle of a game.
            if (coordinator.IsKeeping && HotKeys.CanMark) Say(Text.Format("Klip: %@", HotKeys.MarkName), 6);
            IsHitTestVisible = false;
            IsOnlySeen = true;
            clock.FontFamily = Theme.Display;
            System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
            Content = new Border
            {
                Background = Theme.Brush(0xB3101016), CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 0, 10, 0), Height = 22,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = Ui.Row(6, dot, clock, live, marks)
            };
            coordinator.StatusChanged += Update;
            Closed += delegate { coordinator.StatusChanged -= Update; };
            Update();
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int edge = (int)(10 * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Top + edge);
        }

        void Say(string text, double seconds)
        {
            news = text;
            newsUntil = RecordingClock.Now + (long)(seconds * RecordingClock.Second);
        }

        void Update()
        {
            RecordingStatus s = coordinator.Status;
            if (s.Clips != clips) Say(Text.Get("Klip kaydedildi"), 2.5);
            else if (s.ClipFailed && !hasFailed) Say(Text.Get("Klip kaydedilemedi"), 5);
            else if (s.IsSaving && !wasSaving) news = null;     // the shortcut gets its answer at once
            clips = s.Clips;
            wasSaving = s.IsSaving;
            hasFailed = s.ClipFailed;
            string text = news != null && RecordingClock.Now < newsUntil ? news : s.IsSaving ? Text.Get("Klip kaydediliyor…")
                : coordinator.IsKeeping ? Format.Last(s.Kept) : Format.Clock(s.Elapsed);
            if (clock.Text != text) clock.Text = text;
            // It waits, or something is wrong: the colour says so without a word.
            dot.Fill = s.IsPaused || s.Warning != null ? Theme.Warning : Theme.Record;
            // The only answer to the shortcut that marks a moment or makes a clip.
            ControlBarWindow.ShowLive(live, s);
            int count = Math.Max(s.Marks, s.Clips);
            Ui.Show(marks, count > 0);
            if (markCount.Text != count.ToString()) markCount.Text = count.ToString();
        }
    }

    /// <summary>The live picture of a camera, mirrored, and cut to a circle or to a rectangle with round corners.</summary>
    sealed class CameraView : FrameworkElement, IDisposable
    {
        /// <summary>Of the rectangle; negative: a circle.</summary>
        public double Corner = -1;
        CameraPreview preview;
        WriteableBitmap bitmap;
        byte[] next;
        int width, height;
        bool isWaiting;
        readonly object sync = new object();

        /// <summary>Begins to show the camera. The preview belongs to this view.</summary>
        public Task Show(CameraCapture camera, int pixels)
        {
            return Task.Run(delegate { preview = new CameraPreview(camera, pixels, OnPicture); });
        }

        public bool HasPicture { get { return bitmap != null; } }

        /// <summary>On a thread of the camera.</summary>
        void OnPicture(byte[] pixels, int w, int h)
        {
            lock (sync)
            {
                next = pixels;
                width = w;
                height = h;
                if (isWaiting) return;
                isWaiting = true;
            }
            Dispatcher.BeginInvoke((Action)Take, DispatcherPriority.Render);
        }

        void Take()
        {
            byte[] pixels;
            int w, h;
            lock (sync)
            {
                isWaiting = false;
                pixels = next;
                w = width;
                h = height;
            }
            if (bitmap == null || bitmap.PixelWidth != w || bitmap.PixelHeight != h)
            {
                bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                InvalidateVisual();
            }
            bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
        }

        protected override void OnRender(DrawingContext d)
        {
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
            if (preview != null) preview.Dispose();
            preview = null;
        }
    }

    /// <summary>The floating windows of a recording. Thread of the interface.</summary>
    sealed class RecordingOverlays
    {
        CountdownWindow countdown;
        CameraBubbleWindow bubble;
        CameraStageWindow stage;
        CameraView view;
        ControlBarWindow bar;
        RecordingSignWindow sign;

        public readonly Dispatcher Dispatcher = Dispatcher.CurrentDispatcher;

        /// <summary>Only for tests: is told which window comes next, and may throw.</summary>
        public static Action<Type> Appears = delegate { };

        /// <param name="isLow">Below the middle of the display, see CountdownWindow</param>
        public Task<bool> Count(int seconds, CaptureSource source, bool isLow = false, bool isLive = false)
        {
            Appears(typeof(CountdownWindow));
            countdown = new CountdownWindow(seconds, source, isLow, isLive);
            return countdown.Run();
        }

        public void CancelCountdown()
        {
            if (countdown != null) countdown.Cancel();
            countdown = null;
        }

        public async Task ShowBubble(CameraCapture camera, CaptureSource source)
        {
            Appears(typeof(CameraBubbleWindow));
            view = new CameraView();
            await view.Show(camera, 400);
            bubble = new CameraBubbleWindow(view, source);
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

        public Task Hide()
        {
            CancelCountdown();
            if (bar != null) bar.Close();
            if (bubble != null) bubble.Close();
            if (stage != null) stage.Close();
            if (sign != null) sign.Close();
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
