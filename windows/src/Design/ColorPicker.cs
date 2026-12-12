using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Design
{
    /// <summary>A field or strip of colours with a mark that can be moved. Coordinates 0 ... 1 from the upper left.</summary>
    sealed class ColorField : FrameworkElement
    {
        static readonly Pen Ring = MakePen(0xFFFFFFFF, 2), Edge = MakePen(0x80000000, 1);

        readonly bool isStrip;
        double x, y;
        Brush[] layers = new Brush[0];

        public event Action DragBegan, DragEnded;
        public event Action<double, double> Moved;

        public ColorField(bool isStrip, double width, double height)
        {
            this.isStrip = isStrip;
            Width = width;
            Height = height;
            Cursor = Cursors.Cross;
        }

        static Pen MakePen(uint color, double width)
        {
            Pen p = new Pen(Theme.Brush(color), width);
            p.Freeze();
            return p;
        }

        /// <param name="layers">Drawn one over the other</param>
        public void Show(double x, double y, params Brush[] layers)
        {
            this.x = x;
            this.y = y;
            this.layers = layers;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            double radius = isStrip ? ActualHeight / 2 : 7;
            foreach (Brush b in layers) d.DrawRoundedRectangle(b, null, all, radius, radius);
            double r = isStrip ? ActualHeight / 2 - 1 : 7, inset = isStrip ? ActualHeight / 2 : 0;
            Point p = new Point(inset + x * (ActualWidth - 2 * inset), isStrip ? ActualHeight / 2 : y * ActualHeight);
            d.DrawEllipse(null, Edge, p, r + 1, r + 1);
            d.DrawEllipse(null, Ring, p, r - 0.5, r - 0.5);
        }

        void Take(Point p)
        {
            double inset = isStrip ? ActualHeight / 2 : 0;
            if (Moved != null) Moved(Math.Max(0, Math.Min(1, (p.X - inset) / (ActualWidth - 2 * inset))), Math.Max(0, Math.Min(1, p.Y / ActualHeight)));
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
        }
    }

    /// <summary>Shows a colour; a click opens the palette to choose another one.</summary>
    sealed class ColorWell : Button
    {
        const double PaletteWidth = 224;

        readonly bool hasOpacity;
        readonly Border swatch = new Border { CornerRadius = new CornerRadius(5) };
        readonly ColorField field = new ColorField(false, PaletteWidth, 140), hues = new ColorField(true, PaletteWidth, 14), opacities = new ColorField(true, PaletteWidth, 14);
        readonly TextBox code = new TextBox { Width = 92 };
        readonly TextBlock percent = Ui.Text("", 12, null, Theme.Text2);
        readonly Popup popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 6, PopupAnimation = PopupAnimation.Fade };
        Rgba color;
        double hue, saturation, brightness, alpha = 1;

        public event Action DragBegan, DragEnded;
        /// <summary>By the user, not by setting Color.</summary>
        public event Action<Rgba> Changed;

        public ColorWell(string title, bool hasOpacity)
        {
            this.hasOpacity = hasOpacity;
            Style = Theme.Style("PlainButton");
            Padding = new Thickness(0);
            Ui.Tip(this, title);
            Grid all = new Grid { Width = 46, Height = 24 };
            all.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = Checks });
            all.Children.Add(swatch);
            all.Children.Add(new Border { CornerRadius = new CornerRadius(5), BorderBrush = Theme.Brush(0x59FFFFFF), BorderThickness = new Thickness(1) });
            Content = all;
            Click += delegate { popup.IsOpen = !popup.IsOpen; };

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

            Stack line = Ui.Row(8, code, Ui.Spacer(), hasOpacity ? percent : null);
            Stack content = Ui.Column(10, field, hues, hasOpacity ? opacities : null, line);
            popup.PlacementTarget = this;
            popup.Child = new Border
            {
                Margin = new Thickness(12, 2, 14, 18), Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Background = Theme.Brush(0xFA1C1C27),
                BorderBrush = Theme.Line, BorderThickness = new Thickness(1), Child = content, UseLayoutRounding = true,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 5, Direction = 270, Opacity = 0.5 }
            };
            TextOptions.SetTextFormattingMode(popup.Child, TextFormattingMode.Display);
            Update();
        }

        public Popup Palette { get { return popup; } }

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

        static string Code(Rgba c)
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
            field.Show(saturation, 1 - brightness, Theme.Brush(pure), Blend(white, none, false), Blend(clear, Colors.Black, true));
            hues.Show(hue, 0, Rainbow);
            opacities.Show(alpha, 0, Checks, Blend(System.Windows.Media.Color.FromArgb(0, opaque.R, opaque.G, opaque.B), opaque, false));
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
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFFB9BCC6), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFF7F838F), null, new RectangleGeometry(new Rect(0, 0, 4, 4))));
            g.Children.Add(new GeometryDrawing(Theme.Brush(0xFF7F838F), null, new RectangleGeometry(new Rect(4, 4, 4, 4))));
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
