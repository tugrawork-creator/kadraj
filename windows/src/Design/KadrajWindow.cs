using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Design
{
    /// <summary>The dark, softly coloured field the glass panels float on.</summary>
    sealed class AmbientBackdrop : Grid
    {
        readonly double strength;

        /// <param name="strength">0 = only the stage, 1 = full colour in the corners</param>
        public AmbientBackdrop(Color[] palette, double strength)
        {
            this.strength = strength;
            IsHitTestVisible = false;
            Background = Theme.Brush(Theme.Stage);
            Children.Add(Picture(palette));
        }

        /// <summary>Fills what there is, but does not ask for anything: windows take the height of their content.</summary>
        protected override Size MeasureOverride(Size available)
        {
            base.MeasureOverride(available);
            return new Size();
        }

        /// <summary>Up to four colours: upper left, upper right, lower right, lower left. Fewer are repeated.</summary>
        public void Change(Color[] palette)
        {
            Image next = Picture(palette);
            Image last = (Image)Children[Children.Count - 1];
            next.Opacity = 0;
            Children.Add(next);
            Ui.Fade(next, 1, 0.7, delegate { Children.Remove(last); });
        }

        Image Picture(Color[] palette)
        {
            Image i = new Image { Source = Draw(palette, strength), Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.Linear);
            return i;
        }

        static double[] Mix(double[] a, double[] b, double t)
        {
            return new[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t };
        }

        static double[] Values(Color c)
        {
            return new double[] { c.R, c.G, c.B };
        }

        /// <summary>Three times three colours with soft passages, and a trace of noise, so that no bands show.</summary>
        static BitmapSource Draw(Color[] palette, double strength)
        {
            const int w = 480, h = 300;
            if (palette == null || palette.Length == 0) palette = Theme.Brand;
            double[] stage = Values(Theme.Stage);
            double[][] corner = new double[4][];
            for (int i = 0; i < 4; i++) corner[i] = Values(palette[i % palette.Length]);
            double[] tl = Mix(stage, corner[0], strength), tr = Mix(stage, corner[1], strength * 0.85),
                br = Mix(stage, corner[2], strength), bl = Mix(stage, corner[3], strength * 0.8);
            double[][] node =
            {
                tl, Mix(Mix(tl, tr, 0.5), stage, 0.55), tr,
                Mix(Mix(tl, bl, 0.5), stage, 0.5), Mix(stage, corner[0], strength * 0.1), Mix(Mix(tr, br, 0.5), stage, 0.35),
                bl, Mix(Mix(bl, br, 0.5), stage, 0.4), br
            };
            byte[] pixels = new byte[w * h * 4];
            Random random = new Random(1);
            for (int y = 0; y < h; y++)
            {
                int row;
                double ty = Position(y / (h - 1.0), out row);
                for (int x = 0; x < w; x++)
                {
                    int column;
                    double tx = Position(x / (w - 1.0), out column);
                    double[] a = node[row * 3 + column], b = node[row * 3 + column + 1], c = node[row * 3 + column + 3], d = node[row * 3 + column + 4];
                    double noise = (random.NextDouble() - random.NextDouble()) * 1.4;
                    int at = (y * w + x) * 4;
                    for (int k = 0; k < 3; k++)
                    {
                        double top = a[k] + (b[k] - a[k]) * tx, bottom = c[k] + (d[k] - c[k]) * tx;
                        pixels[at + 2 - k] = (byte)Math.Max(0, Math.Min(255, top + (bottom - top) * ty + noise + 0.5));
                    }
                }
            }
            BitmapSource s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
            s.Freeze();
            return s;
        }

        /// <summary>Between which two of three nodes, and how far.</summary>
        static double Position(double t, out int node)
        {
            const double middle = 0.46;
            node = t < middle ? 0 : 1;
            double s = node == 0 ? t / middle : (t - middle) / (1 - middle);
            return s * s * (3 - 2 * s);
        }
    }

    /// <summary>
    /// A window of Kadraj: the backdrop reaches into the title bar, and with it whatever the window puts there. Windows
    /// still draws the frame and the shadow, and offers its layouts over the button that maximizes.
    /// </summary>
    class KadrajWindow : Window
    {
        public const double TitleHeight = 48;

        /// <summary>For the automatic tests: windows open beyond the edge of the desktop and leave the focus where it is.</summary>
        public static bool IsTest;
        public const int Beyond = -20000;

        readonly Border frame = new Border();
        readonly Button maximize;
        protected readonly AmbientBackdrop Backdrop;
        /// <summary>Everything, also behind the title bar.</summary>
        protected readonly Grid Root = new Grid();
        protected readonly Grid TitleBar = new Grid { Height = TitleHeight, VerticalAlignment = VerticalAlignment.Top };

        /// <param name="kind">CanResize, CanMinimize or NoResize</param>
        public KadrajWindow(string title, ResizeMode kind, double glow)
        {
            Title = title;
            ResizeMode = kind;
            Background = Theme.Brush(Theme.Stage);
            Foreground = Theme.Text;
            FontFamily = Theme.Font;
            FontSize = 13;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = AppIcon(32);
            // The whole window belongs to us; what is left of the glass gives it the shadow of Windows.
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = TitleHeight, GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = false,
                ResizeBorderThickness = new Thickness(kind == ResizeMode.CanResize ? 6 : 0), CornerRadius = new CornerRadius(0)
            });

            Backdrop = new AmbientBackdrop(Theme.Brand, glow);
            Grid all = new Grid();
            all.Children.Add(Backdrop);
            all.Children.Add(frame);
            Grid inner = new Grid();
            frame.Child = inner;
            inner.Children.Add(Root);
            inner.Children.Add(TitleBar);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            if (kind != ResizeMode.NoResize) buttons.Children.Add(CaptionButton(Glyph.Minimize, Text.Get("Simge durumuna küçült"), delegate { WindowState = WindowState.Minimized; }));
            if (kind == ResizeMode.CanResize)
            {
                maximize = CaptionButton(Glyph.Maximize, Text.Get("Ekranı kapla"), ToggleMaximized);
                buttons.Children.Add(maximize);
            }
            Button close = CaptionButton(Glyph.CloseWindow, Text.Get("Kapat"), Close);
            Look.SetIsDangerous(close, true);
            buttons.Children.Add(close);
            CaptionWidth = buttons.Children.Count * 46;
            TitleBar.Children.Add(buttons);
            Content = all;
            StateChanged += delegate { FitToState(); };
            if (!IsTest) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Beyond;
            Top = 0;
            ShowActivated = ShowInTaskbar = false;
        }

        /// <summary>The room the buttons of the window take at the right end of the title bar.</summary>
        protected double CaptionWidth { get; private set; }

        static Button CaptionButton(string glyph, string tip, Action action)
        {
            Button b = new Button { Style = Theme.Style("CaptionButton"), Content = glyph, Height = 40 };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += delegate { action(); };
            return b;
        }

        /// <summary>Controls in the title bar must say that they want the clicks for themselves.</summary>
        protected static T Clickable<T>(T element) where T : UIElement
        {
            WindowChrome.SetIsHitTestVisibleInChrome(element, true);
            return element;
        }

        public static BitmapSource AppIcon(int size)
        {
            BitmapDecoder icon = BitmapDecoder.Create(Kadraj.Rendering.Resources.Open("kadraj.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapFrame best = icon.Frames[0];
            foreach (BitmapFrame f in icon.Frames)
                if (best.PixelWidth < size ? f.PixelWidth > best.PixelWidth : f.PixelWidth >= size && f.PixelWidth < best.PixelWidth) best = f;
            return best;
        }

        public IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        /// <summary>Opens the window or brings it to the front.</summary>
        public void Reveal()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!IsTest) Activate();
        }

        void ToggleMaximized()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        // ------------------------------------------------------------------ What Windows wants to know

        const int HitTest = 0x84, NcMouseMove = 0xA0, NcMouseLeave = 0x2A2, NcButtonDown = 0xA1, NcButtonUp = 0xA2, NcDoubleClick = 0xA3, MaximizeButton = 9;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource source = HwndSource.FromHwnd(Handle);
            source.CompositionTarget.BackgroundColor = Theme.Stage;
            source.AddHook(Procedure);
            int yes = 1;
            const uint darkMode = 20;
            Desktop.DwmSetWindowAttribute(Handle, darkMode, ref yes, 4);
            if (SizeToContent != SizeToContent.Manual)
            {
                // Otherwise the size is wrong by the frame that we have taken away.
                SizeToContent wanted = SizeToContent;
                SizeToContent = SizeToContent.Manual;
                SizeToContent = wanted;
            }
        }

        IntPtr Procedure(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (maximize == null) return IntPtr.Zero;
            switch (message)
            {
                case HitTest:
                    // Windows 11 shows its layouts when the mouse is over "the" button that maximizes.
                    if (!IsOverMaximize(l)) return IntPtr.Zero;
                    handled = true;
                    return new IntPtr(MaximizeButton);
                case NcMouseMove:
                    Look.SetIsHot(maximize, w.ToInt32() == MaximizeButton);
                    break;
                case NcMouseLeave:
                    Look.SetIsHot(maximize, false);
                    break;
                case NcButtonDown:
                case NcDoubleClick:
                    if (w.ToInt32() == MaximizeButton) handled = true;
                    break;
                case NcButtonUp:
                    if (w.ToInt32() != MaximizeButton) break;
                    handled = true;
                    Look.SetIsHot(maximize, false);
                    ToggleMaximized();
                    break;
            }
            return IntPtr.Zero;
        }

        bool IsOverMaximize(IntPtr position)
        {
            if (!maximize.IsVisible) return false;
            int packed = unchecked((int)position.ToInt64());
            Point p = maximize.PointFromScreen(new Point((short)(packed & 0xFFFF), (short)(packed >> 16)));
            // Not at the upper edge: there the window is made larger and smaller.
            return p.X >= 0 && p.X < maximize.ActualWidth && p.Y >= (WindowState == WindowState.Maximized ? -10 : 6) && p.Y < maximize.ActualHeight;
        }

        /// <summary>A maximized window is larger than the display; what lies beyond it must not hold anything.</summary>
        void FitToState()
        {
            bool large = WindowState == WindowState.Maximized;
            if (maximize != null)
            {
                maximize.Content = large ? Glyph.Restore : Glyph.Maximize;
                System.Windows.Automation.AutomationProperties.SetName(maximize, large ? Text.Get("Önceki boyut") : Text.Get("Ekranı kapla"));
            }
            frame.Margin = new Thickness(0);
            if (!large) return;
            RectI rect;
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            if (!Desktop.GetWindowRect(Handle, out rect) || !Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(Handle, 2), ref info)) return;
            double scale = Math.Max(96, Desktop.GetDpiForWindow(Handle)) / 96.0;
            frame.Margin = new Thickness(Math.Max(0, info.WorkArea.Left - rect.Left) / scale, Math.Max(0, info.WorkArea.Top - rect.Top) / scale,
                Math.Max(0, rect.Right - info.WorkArea.Right) / scale, Math.Max(0, rect.Bottom - info.WorkArea.Bottom) / scale);
        }
    }

    /// <summary>Questions and messages in the style of Kadraj.</summary>
    sealed class Dialog : KadrajWindow
    {
        int answer;
        readonly int cancel;

        Dialog(string title, string text, UIElement content, string[] buttons, int cancel, int dangerous) : base(title, ResizeMode.NoResize, 0.34)
        {
            this.cancel = answer = cancel;
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
            TitleBar.Visibility = Visibility.Collapsed;

            TextBlock heading = Ui.Text(title, 16, FontWeights.SemiBold);
            heading.TextWrapping = TextWrapping.Wrap;
            Stack row = Ui.Row(8);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                bool first = i == 0 && dangerous != 0;
                Button b = Ui.Button(buttons[i], delegate
                {
                    answer = index;
                    Close();
                }, i == dangerous ? "RecordButton" : first && buttons.Length > 1 || first && content != null ? "AccentButton" : "Button");
                b.MinWidth = 84;
                b.IsDefault = first;
                Clickable(b);
                row.Children.Add(b);
            }
            Stack all = Ui.Column(10, heading);
            if (!string.IsNullOrEmpty(text))
            {
                TextBlock note = Ui.Note(text, 13);
                note.MaxHeight = 320;
                all.Children.Add(note);
            }
            if (content != null) all.Children.Add(Clickable(content));
            all.Children.Add(Ui.Margin(row, 0, 10, 0, 0));
            Root.Children.Add(Ui.Margin(all, 24, 22, 24, 22));
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                answer = cancel;
                Close();
            };
        }

        int Run(Window owner)
        {
            if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized)
            {
                Owner = owner;
                if (!IsTest) WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else Topmost = !IsTest;
            if (IsHiddenFromCapture) SourceInitialized += delegate { Desktop.HideFromCapture(Handle); };
            if (!IsTest) Loaded += delegate { Activate(); };
            ShowDialog();
            return answer;
        }

        /// <summary>While something is recorded, questions must not be in the picture.</summary>
        public static bool IsHiddenFromCapture;

        /// <summary>For the automatic tests: answers instead of the user. Title, buttons -> index</summary>
        public static Func<string, string[], int> Robot;
        /// <summary>What the robot types.</summary>
        public static string RobotText;

        /// <param name="buttons">The first one is the recommended answer</param>
        /// <param name="cancel">The answer when the dialog is closed; -1 = the last one</param>
        /// <param name="dangerous">A button that destroys something. It does not react to the Return key.</param>
        public static int Ask(Window owner, string title, string text, string[] buttons, int cancel = -1, int dangerous = -1)
        {
            if (Robot != null) return Robot(title, buttons);
            return new Dialog(title, text, null, buttons, cancel < 0 ? buttons.Length - 1 : cancel, dangerous).Run(owner);
        }

        public static void Tell(Window owner, string title, string text)
        {
            Ask(owner, title, text, new[] { Text.Get("Tamam") });
        }

        /// <summary>Asks for a line of text. Null = cancelled</summary>
        public static string Input(Window owner, string title, string value, string button)
        {
            if (Robot != null) return Robot(title, new[] { button }) == 0 ? RobotText : null;
            TextBox box = new TextBox { Text = value };
            Dialog d = new Dialog(title, null, box, new[] { button, Text.Get("Vazgeç") }, 1, -1);
            d.Loaded += delegate
            {
                box.Focus();
                box.SelectAll();
            };
            return d.Run(owner) == 0 ? box.Text.Trim() : null;
        }
    }
}
