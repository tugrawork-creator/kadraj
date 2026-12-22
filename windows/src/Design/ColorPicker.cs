using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Design
{
    /// <summary>
    /// A field or a strip of colours with a knob that shows the chosen one. Coordinates 0 ... 1 from the upper left. As
    /// with every slider a click does not take the focus; whoever comes with the Tab key moves the knob with the arrow keys.
    /// </summary>
    sealed class ColorField : FrameworkElement
    {
        /// <summary>From the ends of a strip to the edges of the element: half of the knob, which reaches that far beyond.</summary>
        public const double Reach = ValueSlider.Reach;
        const double Line = 10, Round = 12;
        static readonly DependencyProperty GroundProperty = Colour("Ground"), FocusColorProperty = Colour("FocusColor");
        static readonly Pen Edge = Paint.Line(0x59000000, 1);

        readonly bool isStrip;
        double x, y;
        bool isOver;
        Brush chosen;
        Brush[] layers = new Brush[0];

        public event Action DragBegan, DragEnded;
        public event Action<double, double> Moved;

        public ColorField(bool isStrip, string name)
        {
            this.isStrip = isStrip;
            Height = isStrip ? 28 : 132;
            Cursor = isStrip ? Cursors.Arrow : Cursors.Cross;
            Focusable = true;
            FocusVisualStyle = null;
            AutomationProperties.SetName(this, name);
            Theme.Paint(this, GroundProperty, Theme.Menu);
            Theme.Paint(this, FocusColorProperty, Theme.Focus);
        }

        static DependencyProperty Colour(string name)
        {
            return DependencyProperty.Register(name, typeof(Brush), typeof(ColorField), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        /// <param name="chosen">What the knob is filled with</param>
        /// <param name="layers">Drawn one over the other</param>
        public void Show(double x, double y, Brush chosen, params Brush[] layers)
        {
            this.x = x;
            this.y = y;
            this.chosen = chosen;
            this.layers = layers;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight, r = isOver || IsMouseCaptured ? Reach : Reach - 1;
            Rect all = isStrip ? new Rect(Reach, (h - Line) / 2, Math.Max(0, w - 2 * Reach), Line) : new Rect(0, 0, w, h);
            Point knob = new Point(all.X + x * all.Width, isStrip ? h / 2 : y * h);
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            foreach (Brush b in layers) d.DrawRoundedRectangle(b, null, all, isStrip ? Line / 2 : Round, isStrip ? Line / 2 : Round);
            // On a strip there is a gap around the knob, on the field a dark edge: so it can be made out on every colour.
            if (isStrip) d.DrawEllipse((Brush)GetValue(GroundProperty), null, knob, r + 3, r + 3);
            else d.DrawEllipse(null, Edge, knob, r + 0.5, r + 0.5);
            d.DrawEllipse(Theme.Knob, null, knob, r, r);
            d.DrawEllipse(chosen, null, knob, r - 3, r - 3);
            if (IsKeyboardFocused) d.DrawEllipse(null, new Pen((Brush)GetValue(FocusColorProperty), 2.5), knob, r + 3.5, r + 3.5);
        }

        void Take(Point p)
        {
            double inset = isStrip ? Reach : 0;
            Move((p.X - inset) / Math.Max(1, ActualWidth - 2 * inset), p.Y / Math.Max(1, ActualHeight));
        }

        void Move(double x, double y)
        {
            if (Moved != null) Moved(Math.Max(0, Math.Min(1, x)), Math.Max(0, Math.Min(1, y)));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!CaptureMouse()) return;
            if (DragBegan != null) DragBegan();
            Take(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) Take(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (DragEnded != null) DragEnded();
            InvalidateVisual();
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            isOver = true;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            isOver = false;
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.1 : 0.01;
            switch (e.Key)
            {
                case Key.Left: Move(x - step, y); break;
                case Key.Right: Move(x + step, y); break;
                case Key.Up: Move(isStrip ? x + step : x, y - step); break;
                case Key.Down: Move(isStrip ? x - step : x, y + step); break;
                case Key.Home: Move(0, y); break;
                case Key.End: Move(1, y); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            InvalidateVisual();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            InvalidateVisual();
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return isStrip ? new Peer(this) : new FrameworkElementAutomationPeer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
        {
            public Peer(ColorField owner) : base(owner) { }

            ColorField Strip { get { return (ColorField)Owner; } }

            public override object GetPattern(PatternInterface pattern)
            {
                return pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
            }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }
            protected override string GetClassNameCore() { return "Slider"; }

            public bool IsReadOnly { get { return false; } }
            public double Value { get { return Strip.x * 100; } }
            public double Minimum { get { return 0; } }
            public double Maximum { get { return 100; } }
            public double SmallChange { get { return 1; } }
            public double LargeChange { get { return 10; } }
            public void SetValue(double value) { Strip.Move(value / 100, Strip.y); }
        }
    }

    /// <summary>Shows a colour; a click opens the palette to choose another one.</summary>
    sealed class ColorWell : Button
    {
        const double PaletteWidth = 236;

        readonly bool hasOpacity;
        readonly Border swatch = new Border { CornerRadius = new CornerRadius(5) };
        readonly ColorField field = new ColorField(false, Text.Get("Doygunluk ve parlaklık")), hues = new ColorField(true, Text.Get("Renk tonu")), opacities = new ColorField(true, Text.Get("Opaklık"));
        readonly TextBox code = new TextBox { Width = 104 };
        readonly TextBlock percent = Ui.Text("", 13, null, Theme.Text2);
        readonly Popup popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 4, PopupAnimation = PopupAnimation.Fade };
        readonly Grid palette = new Grid { UseLayoutRounding = true, Focusable = true, FocusVisualStyle = null };
        Rgba color;
        double hue, saturation, brightness, alpha = 1;

        public event Action DragBegan, DragEnded;
        /// <summary>By the user, not by setting Color.</summary>
        public event Action<Rgba> Changed;

        public ColorWell(string title, bool hasOpacity)
        {
            this.hasOpacity = hasOpacity;
            Style = Theme.Style("BareButton");
            FocusVisualStyle = Theme.Style("RoundedFocus");
            Cursor = Cursors.Hand;
            Ui.Tip(this, title);
            // A gap between the rim and the colour: so one sees where it ends, dark or light.
            Grid inside = new Grid();
            inside.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = Checks });
            inside.Children.Add(swatch);
            Border rim = new Border { Width = 44, Height = 28, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), Padding = new Thickness(2.5), Background = Brushes.Transparent, Child = inside };
            Theme.Paint(rim, Border.BorderBrushProperty, Theme.FieldEdge);
            MouseEnter += delegate { Theme.Paint(rim, Border.BorderBrushProperty, Theme.Text); };
            MouseLeave += delegate { Theme.Paint(rim, Border.BorderBrushProperty, Theme.FieldEdge); };
            Content = rim;
            Click += delegate
            {
                Dress();
                popup.IsOpen = true;
            };

            foreach (ColorField f in new[] { field, hues, opacities })
            {
                f.DragBegan += delegate { if (DragBegan != null) DragBegan(); };
                f.DragEnded += delegate { if (DragEnded != null) DragEnded(); };
            }
            field.Moved += delegate(double x, double y)
            {
                saturation = x;
                brightness = 1 - y;
                Choose();
            };
            hues.Moved += delegate(double x, double y)
            {
                hue = x;
                Choose();
            };
            opacities.Moved += delegate(double x, double y)
            {
                alpha = Math.Round(x, 2);
                Choose();
            };
            code.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Return) return;
                e.Handled = true;
                TakeCode();
            };
            code.LostKeyboardFocus += delegate { TakeCode(); };
            AutomationProperties.SetName(code, Text.Get("Renk kodu"));
            Fill(title);
            Update();
        }

        void Fill(string title)
        {
            foreach (ColorField strip in new[] { hues, opacities }) strip.Margin = new Thickness(-ColorField.Reach, 0, -ColorField.Reach, 0);
            Stack content = Ui.Column(12, Ui.Text(title, 16, FontWeights.ExtraBold), field,
                Ui.Column(0, Ui.Text(Text.Get("Renk tonu"), 13, null, Theme.Text2), hues),
                hasOpacity ? Ui.Column(0, Ui.Row(8, Ui.Text(Text.Get("Opaklık"), 13, null, Theme.Text2), Ui.Spacer(), percent), opacities) : null,
                Ui.Row(8, Ui.Text(Text.Get("Renk kodu"), 13, null, Theme.Text2), Ui.Spacer(), code));
            content.Width = PaletteWidth;
            // The shadow belongs to a plate of its own: it is not drawn anew with every colour one passes.
            Border plate = new Border { Margin = new Thickness(12, 2, 14, 18), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
            Theme.Paint(plate, Border.BackgroundProperty, Theme.Menu);
            Theme.Paint(plate, Border.BorderBrushProperty, Theme.Line);
            plate.SetResourceReference(EffectProperty, "Shadow");
            palette.Children.Add(plate);
            palette.Children.Add(new Border { Margin = plate.Margin, Padding = new Thickness(17), Child = content });
            TextElement.SetFontFamily(palette, Theme.Font);
            TextOptions.SetTextFormattingMode(palette, TextFormattingMode.Ideal);
            KeyboardNavigation.SetTabNavigation(palette, KeyboardNavigationMode.Cycle);
            popup.PlacementTarget = this;
            popup.Child = palette;

            // The palette has the focus itself, so that the Tab key leads into it and nobody else sees a ring.
            popup.Opened += delegate
            {
                IsHitTestVisible = false;       // the click that closes it must not open it again
                palette.Focus();
            };
            popup.Closed += delegate { Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { IsHitTestVisible = true; })); };
            palette.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                popup.IsOpen = false;
                Focus();
            };
        }

        /// <summary>What a click opens, in the colours of the window that the well is in.</summary>
        public FrameworkElement Palette
        {
            get
            {
                Dress();
                return palette;
            }
        }

        /// <summary>A pop-up is in no window: without this it would have the colours of the system.</summary>
        void Dress()
        {
            Window window = Window.GetWindow(this);
            if (window == null || window.Resources.MergedDictionaries.Count == 0) return;
            palette.Resources.MergedDictionaries.Clear();
            palette.Resources.MergedDictionaries.Add(window.Resources.MergedDictionaries[0]);
        }

        public Rgba Color
        {
            get { return color; }
            set
            {
                if (Json.Same(color, value)) return;
                color = value;
                alpha = value.A;
                double h, s, b;
                ToHsb(value, out h, out s, out b);
                // Grey has no hue and black no saturation: then the marks stay where they are.
                if (s > 0.0001 && b > 0.0001) hue = h;
                if (b > 0.0001) saturation = s;
                brightness = b;
                Update();
            }
        }

        void Choose()
        {
            color = FromHsb(hue, saturation, brightness, alpha);
            Update();
            if (Changed != null) Changed(color);
        }

        void TakeCode()
        {
            string text = code.Text.Trim().TrimStart('#');
            uint value;
            if (text.Length == 3) text = string.Concat(text[0], text[0], text[1]) + string.Concat(text[1], text[2], text[2]);
            if (text.Length == 6 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) && Code(color) != "#" + text.ToUpperInvariant())
            {
                Rgba c = Rgba.Hex(value, alpha);
                Color = c;
                if (Changed != null) Changed(c);
            }
            code.Text = Code(color);
        }

        /// <summary>"#1E1E2E"</summary>
        public static string Code(Rgba c)
        {
            return "#" + Byte(c.R).ToString("X2") + Byte(c.G).ToString("X2") + Byte(c.B).ToString("X2");
        }

        static byte Byte(double v)
        {
            return (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
        }

        public static Color ToColor(Rgba c)
        {
            return System.Windows.Media.Color.FromArgb(Byte(c.A), Byte(c.R), Byte(c.G), Byte(c.B));
        }

        void Update()
        {
            Color opaque = ToColor(new Rgba(color.R, color.G, color.B));
            swatch.Background = Theme.Brush(hasOpacity ? ToColor(color) : opaque);
            Color pure = ToColor(FromHsb(hue, 1, 1, 1));
            Color white = Colors.White, none = System.Windows.Media.Color.FromArgb(0, 255, 255, 255), clear = System.Windows.Media.Color.FromArgb(0, 0, 0, 0);
            field.Show(saturation, 1 - brightness, Theme.Brush(opaque), Theme.Brush(pure), Blend(white, none, false), Blend(clear, Colors.Black, true));
            hues.Show(hue, 0, Theme.Brush(pure), Rainbow);
            opacities.Show(alpha, 0, Theme.Brush(opaque), Checks, Blend(System.Windows.Media.Color.FromArgb(0, opaque.R, opaque.G, opaque.B), opaque, false));
            if (!code.IsKeyboardFocused) code.Text = Code(color);
            percent.Text = Text.Percent(alpha);
        }

        static Brush Blend(Color a, Color b, bool isVertical)
        {
            LinearGradientBrush g = new LinearGradientBrush(a, b, isVertical ? 90 : 0);
            g.Freeze();
            return g;
        }

        static readonly Brush Rainbow = MakeRainbow(), Checks = MakeChecks();

        static Brush MakeRainbow()
        {
            LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i <= 6; i++) g.GradientStops.Add(new GradientStop(ToColor(FromHsb(i / 6.0, 1, 1, 1)), i / 6.0));
            g.Freeze();
            return g;
        }

        /// <summary>What can be seen through something transparent.</summary>
        static Brush MakeChecks()
        {
            DrawingGroup g = new DrawingGroup();
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFFC4C4C4), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFF8A8A8A), null, new RectangleGeometry(new Rect(0, 0, 4, 4))));
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFF8A8A8A), null, new RectangleGeometry(new Rect(4, 4, 4, 4))));
            DrawingBrush b = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute };
            b.Freeze();
            return b;
        }

        static Rgba FromHsb(double h, double s, double b, double a)
        {
            double six = (h - Math.Floor(h)) * 6, f = six - Math.Floor(six), p = b * (1 - s), q = b * (1 - s * f), t = b * (1 - s * (1 - f));
            switch ((int)Math.Floor(six))
            {
                case 0: return new Rgba(b, t, p, a);
                case 1: return new Rgba(q, b, p, a);
                case 2: return new Rgba(p, b, t, a);
                case 3: return new Rgba(p, q, b, a);
                case 4: return new Rgba(t, p, b, a);
                default: return new Rgba(b, p, q, a);
            }
        }

        static void ToHsb(Rgba c, out double h, out double s, out double b)
        {
            double low = Math.Min(c.R, Math.Min(c.G, c.B)), range;
            b = Math.Max(c.R, Math.Max(c.G, c.B));
            range = b - low;
            s = b > 0 ? range / b : 0;
            h = 0;
            if (range <= 0) return;
            if (b == c.R) h = (c.G - c.B) / range / 6;
            else if (b == c.G) h = ((c.B - c.R) / range + 2) / 6;
            else h = ((c.R - c.G) / range + 4) / 6;
            if (h < 0) h += 1;
        }
    }
}
