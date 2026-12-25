using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Design
{
    /// <summary>
    /// A window of Kadraj: its ground reaches into the title bar, and with it whatever the window puts there. Windows
    /// still draws the frame and the shadow, and offers its layouts over the button that maximizes.
    /// </summary>
    class KadrajWindow : Window
    {
        public const double TitleHeight = 48;

        /// <summary>For the automatic tests: windows open beyond the edge of the desktop and leave the focus where it is.</summary>
        public static bool IsTest;
        public const int Beyond = -20000;
        /// <summary>The windows of a test never have the focus; it says whether they would have it.</summary>
        public static bool PretendsFocus = true;
        /// <summary>For the automatic tests, whose windows never have the focus: as if the Tab key had led there</summary>
        public static DependencyObject RobotFocus;

        readonly Border frame = new Border();
        readonly Grid inner = new Grid();
        readonly Button maximize;
        readonly ResourceDictionary always;
        readonly WindowChrome chrome;
        readonly double titleHeight;
        /// <summary>The key that moved the focus belongs to whoever has it; the mouse only clicks.</summary>
        bool isFocusFromKeys;
        /// <summary>Everything, also behind the title bar.</summary>
        protected readonly Grid Root = new Grid();
        protected readonly Grid TitleBar = new Grid { VerticalAlignment = VerticalAlignment.Top };

        /// <param name="kind">CanResize, CanMinimize or NoResize</param>
        /// <param name="always">The colours of the window whatever Windows is set to, or null</param>
        public KadrajWindow(string title, ResizeMode kind, ResourceDictionary always = null, double titleHeight = TitleHeight)
        {
            this.always = always;
            this.titleHeight = titleHeight;
            Theme.Follow();
            Resources.MergedDictionaries.Add(Theme.Colors(always));
            Theme.Changed += OnTheme;
            Closed += delegate { Theme.Changed -= OnTheme; };
            Title = title;
            ResizeMode = kind;
            Theme.Paint(this, BackgroundProperty, Theme.Ground);
            Theme.Paint(this, ForegroundProperty, Theme.Text);
            FontFamily = Theme.Font;
            FontSize = 14;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            // Manrope is drawn for smooth edges: forced onto whole points its letters would stand unevenly.
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = AppIcon(32);
            // The whole window belongs to us; what is left of the glass gives it the shadow of Windows.
            WindowChrome.SetWindowChrome(this, chrome = new WindowChrome
            {
                CaptionHeight = titleHeight, GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = false,
                ResizeBorderThickness = new Thickness(kind == ResizeMode.CanResize ? 6 : 0), CornerRadius = new CornerRadius(0)
            });

            TitleBar.Height = titleHeight;
            frame.Child = inner;
            inner.Children.Add(Root);
            inner.Children.Add(TitleBar);
            // It lies over the rest, but with the Tab key one begins there.
            foreach (Grid part in new[] { TitleBar, Root }) KeyboardNavigation.SetTabNavigation(part, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(TitleBar, 0);
            KeyboardNavigation.SetTabIndex(Root, 1);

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
            Content = frame;
            StateChanged += delegate
            {
                if (WindowState != WindowState.Minimized) IsFilling = WindowState == WindowState.Maximized;
                FitToState();
            };
            GotKeyboardFocus += delegate { isFocusFromKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice; };
            // Most of what can be clicked leaves the focus where it is, but whoever clicks goes on with the mouse.
            PreviewMouseDown += delegate { isFocusFromKeys = false; };
            if (!IsTest) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Beyond;
            Top = 0;
            ShowActivated = ShowInTaskbar = false;
        }

        /// <summary>A control that takes away what is in it with Delete or Backspace. For the rest of the window they mean something else.</summary>
        public static readonly DependencyProperty DeletesProperty = DependencyProperty.RegisterAttached("Deletes", typeof(bool), typeof(KadrajWindow), new PropertyMetadata(false));

        public static void SetDeletes(DependencyObject control, bool value)
        {
            control.SetValue(DeletesProperty, value);
        }

        /// <summary>
        /// This key is not for the window. Somebody who goes from control to control with the Tab key wants to use them with
        /// the keys, and a menu or a palette that is open above the window has all of them for itself.
        /// </summary>
        protected bool IsForControl(Key key)
        {
            DependencyObject focused = RobotFocus ?? Keyboard.FocusedElement as DependencyObject;
            if (focused == null || focused == this) return false;
            if (GetWindow(focused) != this) return true;
            bool deletes = (key == Key.Delete || key == Key.Back) && (bool)focused.GetValue(DeletesProperty);
            // Whoever clicks something in the window afterwards means that, although the focus stays where it is.
            if (!isFocusFromKeys && RobotFocus == null) return deletes && focused is UIElement && ((UIElement)focused).IsMouseOver;
            switch (key)
            {
                case Key.Space:
                case Key.Enter: return focused is ButtonBase || focused is ComboBox;        // nothing else can be pressed
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                case Key.Home:
                case Key.End: return true;
                case Key.PageUp:
                case Key.PageDown: return focused is ValueSlider;
                default: return deletes;
            }
        }

        /// <summary>
        /// The key went down some time ago, and repeats itself. IsRepeat is also true for one that goes down anew if another program
        /// has seen it go up the last time; Windows knows whether it was down.
        /// </summary>
        public static bool IsHeld(KeyEventArgs e)
        {
            const long wasDown = 1 << 30;
            MSG message = ComponentDispatcher.CurrentKeyboardMessage;
            return e.IsRepeat && (message.message == 0 || ((long)message.lParam & wasDown) != 0);
        }

        /// <summary>The room the buttons of the window take at the right end of the title bar.</summary>
        protected double CaptionWidth { get; private set; }

        /// <summary>Everything in the window is that much larger or smaller.</summary>
        protected void Zoom(double factor)
        {
            inner.LayoutTransform = factor == 1 ? Transform.Identity : new ScaleTransform(factor, factor);
            chrome.CaptionHeight = titleHeight * factor;
        }

        Button CaptionButton(string glyph, string tip, Action action)
        {
            Button b = new Button { Style = Theme.Style("CaptionButton"), Content = glyph, Height = titleHeight > TitleHeight ? titleHeight : 44 };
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

        /// <summary>The window fills the screen, or does so again as soon as it comes out of the taskbar.</summary>
        public bool IsFilling { get; private set; }

        /// <summary>Opens the window or brings it to the front.</summary>
        public void Reveal()
        {
            if (!IsVisible)
            {
                // It may have been shown without the front the last time. WPF throws if one that fills the screen shall do that.
                if (!IsTest || WindowState == WindowState.Maximized) ShowActivated = true;
                Show();
            }
            if (WindowState == WindowState.Minimized) WindowState = IsFilling ? WindowState.Maximized : WindowState.Normal;
            if (IsTest) return;
            // As long as another window asks something, this one does not react: the question must not lie behind it.
            Dialog asking = Desktop.IsWindowEnabled(Handle) ? null : Application.Current.Windows.OfType<Dialog>().LastOrDefault(d => d.IsVisible);
            (asking ?? this).Activate();
        }

        /// <summary>
        /// Shows a window that was hidden. Whoever is in another program by now stays there. Windows cannot let one fill the
        /// screen behind that, and WPF throws: such a window waits in the taskbar and fills the screen from there.
        /// </summary>
        public static void ShowAgain(Window w, bool isInFront)
        {
            if (!isInFront && w.WindowState == WindowState.Maximized) w.WindowState = WindowState.Minimized;
            w.ShowActivated = isInFront;
            w.Show();
        }

        void ToggleMaximized()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        // ------------------------------------------------------------------ What Windows wants to know

        const int DisplayChange = 0x7E, SettingChange = 0x1A, WorkArea = 0x2F, Placed = 0x47, HitTest = 0x84, NcMouseMove = 0xA0, NcMouseLeave = 0x2A2, NcButtonDown = 0xA1, NcButtonUp = 0xA2, NcDoubleClick = 0xA3, MaximizeButton = 9;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource source = HwndSource.FromHwnd(Handle);
            source.AddHook(Procedure);
            ColorFrame();
            if (SizeToContent != SizeToContent.Manual)
            {
                // Otherwise the size is wrong by the frame that we have taken away.
                SizeToContent wanted = SizeToContent;
                SizeToContent = SizeToContent.Manual;
                SizeToContent = wanted;
            }
        }

        void OnTheme()
        {
            Resources.MergedDictionaries[0] = Theme.Colors(always);
            ColorFrame();
        }

        /// <summary>What Windows draws of the window: the line around it, and the ground before we have drawn ours.</summary>
        void ColorFrame()
        {
            HwndSource source = HwndSource.FromHwnd(Handle);
            if (source == null) return;
            ResourceDictionary colors = Theme.Colors(always);
            source.CompositionTarget.BackgroundColor = ((SolidColorBrush)colors["Ground"]).Color;
            int isDark = colors == Theme.Day ? 0 : 1;
            const uint darkMode = 20;
            Desktop.DwmSetWindowAttribute(Handle, darkMode, ref isDark, 4);
        }

        /// <summary>FitToState has its turn soon.</summary>
        bool willFit;

        IntPtr Procedure(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == SettingChange && l != IntPtr.Zero && Marshal.PtrToStringUni(l) == "ImmersiveColorSet") Theme.Follow();
            if (maximize == null) return IntPtr.Zero;
            // Displays that sleep go and come back, some again and again. Windows places the window anew then, before it says so or
            // some time later, and also when a hidden one is shown again. Its state stays the same all the while.
            if (!willFit && WindowState == WindowState.Maximized && (message == Placed || message == DisplayChange || message == SettingChange && w.ToInt64() == WorkArea))
            {
                willFit = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                {
                    willFit = false;
                    FitToState();
                });
            }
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
            if (!large)
            {
                frame.Margin = new Thickness(0);
                return;
            }
            // Without a display the window stays as it is: what is beyond the edge would not come back otherwise.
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
        /// <summary>From the edge to what is in it, on all sides; and how wide a question gets: as its text needs it, between these.</summary>
        const double Edge = 28, Narrowest = 340, Widest = 420;

        /// <summary>
        /// As narrow as a text gets without another line: so its last line is not one lonely word. In a long text that does not
        /// matter, and it fills the whole width.
        /// </summary>
        sealed class Balanced : Decorator
        {
            /// <summary>Three lines of a note, or two of a heading.</summary>
            const double Long = 70;

            public Balanced(TextBlock text)
            {
                text.TextWrapping = TextWrapping.Wrap;
                Child = text;
            }

            protected override Size MeasureOverride(Size available)
            {
                Child.Measure(available);
                // What it wants is rounded to whole points, and may be a little less than what it needs.
                double high = Math.Min(available.Width, Child.DesiredSize.Width + 1), low = high / 2, height = Child.DesiredSize.Height;
                while (height < Long && high - low > 4)
                {
                    double middle = (low + high) / 2;
                    Child.Measure(new Size(middle, available.Height));
                    if (Child.DesiredSize.Height > height) low = middle;
                    else high = middle;
                }
                Child.Measure(new Size(Math.Ceiling(high), available.Height));
                return Child.DesiredSize;
            }

            protected override Size ArrangeOverride(Size final)
            {
                // In more room its lines would break somewhere else.
                Child.Arrange(new Rect(Child.DesiredSize));
                return final;
            }
        }

        int answer;

        /// <param name="content">Everything above the buttons</param>
        /// <param name="isPlain">Nothing but words, from Plain</param>
        Dialog(Window owner, string title, UIElement content, string[] buttons, int cancel, int dangerous, bool isPlain) : base(title, ResizeMode.NoResize, ColorsOf(owner))
        {
            answer = cancel;
            // Like a menu it lies over a window, and must not look like a piece of it.
            Theme.Paint(this, BackgroundProperty, Theme.Menu);
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            TitleBar.Visibility = Visibility.Collapsed;

            // What Kadraj would like to do then is as wide as the others leave room for.
            bool isLarge = !isPlain && dangerous < 0;
            Stack row = Ui.Row(10);
            row.HorizontalAlignment = isLarge ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                bool isMain = i == 0 && dangerous != 0;
                Button b = Ui.Button(buttons[i], delegate
                {
                    answer = index;
                    Close();
                }, i == dangerous ? "DangerButton" : isMain ? "AccentButton" : "Button");
                b.Height = 42;
                b.MinWidth = 96;
                b.Padding = new Thickness(20, 0, 20, 0);
                b.IsDefault = isMain;
                Look.SetRadius(b, new CornerRadius(21));
                if (isLarge && i == 0) Ui.Stretch(b);
                row.Children.Add(Clickable(b));
            }
            // The first line of a text begins below its upper edge: with less above it all sides look the same.
            Root.Children.Add(Ui.Margin(Ui.Column(24, content, row), Edge, isPlain ? Edge - 5 : Edge, Edge, Edge));
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                answer = cancel;
                Close();
            };
        }

        /// <summary>A question of the editor looks as the editor does, whatever Windows is set to; menus do that, too.</summary>
        static ResourceDictionary ColorsOf(Window owner)
        {
            ResourceDictionary colors = owner is KadrajWindow ? owner.Resources.MergedDictionaries[0] : null;
            return colors == Theme.Day || colors == Theme.Night ? null : colors;
        }

        static UIElement Plain(string title, string text, FrameworkElement field)
        {
            Stack all = Ui.Column(9, new Balanced(Ui.Text(title, 20, FontWeights.ExtraBold)));
            all.MinWidth = Narrowest;
            all.MaxWidth = Widest;
            if (!string.IsNullOrEmpty(text))
            {
                TextBlock note = Ui.Note(text, 14);
                note.LineHeight = 21;
                // The bar, if there has to be one, stands in the edge and not on the words.
                const double bar = Edge - 8;
                all.Children.Add(new ScrollViewer { Content = Ui.Margin(new Balanced(note), 0, 0, bar, 0), Margin = new Thickness(0, 0, -bar, 0), MaxHeight = 380, Focusable = false });
            }
            if (field != null) all.Children.Add(Ui.Margin(Clickable(field), 0, 9, 0, 0));
            return all;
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
            return new Dialog(owner, title, Plain(title, text, null), buttons, cancel < 0 ? buttons.Length - 1 : cancel, dangerous, true).Run(owner);
        }

        /// <summary>A question with more to it than a text, see Welcome.</summary>
        /// <param name="content">Everything above the buttons, the heading too. Only asked for when somebody sees it.</param>
        public static int Present(Window owner, string title, Func<UIElement> content, string[] buttons, int cancel = -1, int dangerous = -1)
        {
            if (Robot != null) return Robot(title, buttons);
            return new Dialog(owner, title, content(), buttons, cancel < 0 ? buttons.Length - 1 : cancel, dangerous, false).Run(owner);
        }

        public static void Tell(Window owner, string title, string text)
        {
            Ask(owner, title, text, new[] { Text.Get("Tamam") });
        }

        /// <summary>Asks for a line of text. Null = cancelled</summary>
        /// <param name="note">What this is about, if the title does not say it all</param>
        public static string Input(Window owner, string title, string value, string button, string note = null)
        {
            if (Robot != null) return Robot(title, new[] { button }) == 0 ? RobotText : null;
            TextBox box = new TextBox { Text = value, Width = 400, Height = 44, FontSize = 15, Padding = new Thickness(13, 0, 13, 0) };
            Look.SetRadius(box, new CornerRadius(12));
            System.Windows.Automation.AutomationProperties.SetName(box, title);
            Dialog d = new Dialog(owner, title, Plain(title, note, box), new[] { button, Text.Get("Vazgeç") }, 1, -1, true);
            d.Loaded += delegate
            {
                box.Focus();
                box.SelectAll();
            };
            return d.Run(owner) == 0 ? box.Text.Trim() : null;
        }
    }
}
