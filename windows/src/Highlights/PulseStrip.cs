using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The pulse of the whole recording: how much was going on from beginning to end, the hotter the higher, with the best
    /// moments as numbers above it. A click on a number goes there, and a click anywhere else shows what was going on there.
    /// </summary>
    sealed class PulseStrip : MarkedStrip
    {
        const double Side = 16, Above = 30, Below = 20, Dot = 10;
        /// <summary>From the calm at the bottom to the top</summary>
        static readonly uint[] Heat = { 0x2F86FF, 0x7A5CFF, 0xD9468F, 0xFF6F61, 0xFFB04D };
        static readonly Brush Pointed = Theme.Brush(0x66FFFFFF), Night = Theme.Brush(0xFF14141E), Plain = Theme.Brush(0xF02A2A38), Lit = Theme.Gradient(0x24FFFFFF, 0x0AFFFFFF),
            Label = Theme.Brush(0xF01B1B26), Gone = Theme.Brush(0x66101018), Hatch = Stripes();
        static readonly Pen Base = Line(0x24FFFFFF, 1.5), Way = Line(0xFF2F86FF, 2.5), Rim = Line(0x52FFFFFF, 1), Stem = Line(0x59FFFFFF, 1), Ring = Line(0xFFF6F7FC, 1.5);

        readonly HighlightModel model;
        readonly ClipPlayer player;
        float[] curve;
        double progress = 1;
        Geometry area, line;
        double[] heights = new double[0];
        Project mapped;
        TimeMap map;
        Point? pointed;

        /// <summary>The user wants to see this one.</summary>
        public event Action<Highlight> Chosen;
        /// <summary>The user wants to see what was going on there (seconds of the recording).</summary>
        public event Action<double> Asked;

        public PulseStrip(HighlightModel model, ClipPlayer player)
        {
            this.model = model;
            this.player = player;
            Height = 112;
            Cursor = Cursors.Hand;
            System.Windows.Automation.AutomationProperties.SetName(this, Text.Get("Kaydın nabzı: hareketli yerler yüksek, en iyi anlar numaralı"));
            model.Changed += Follow;
            player.Moved += PlaceMarker;
        }

        /// <summary>For what is not there any more</summary>
        static Brush Stripes()
        {
            const double wide = 8;
            GeometryGroup lines = new GeometryGroup();
            for (int i = -1; i <= 1; i++) lines.Children.Add(new LineGeometry(new Point(i * wide - 1, wide + 1), new Point(i * wide + wide + 1, -1)));
            DrawingBrush b = new DrawingBrush(new GeometryDrawing(null, Line(0x1FFFFFFF, 1), lines))
            {
                TileMode = TileMode.Tile, Stretch = Stretch.None, ViewportUnits = BrushMappingMode.Absolute, ViewboxUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, wide, wide), Viewbox = new Rect(0, 0, wide, wide)
            };
            b.Freeze();
            return b;
        }

        void Follow()
        {
            InvalidateVisual();
            InvalidateTop();
            PlaceMarker();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            SetMarker(2.5, Above - 7, Bottom + 1);
            Build();
            Follow();
        }

        /// <summary>See HighlightReport.Curve; null = nobody knows (yet).</summary>
        public float[] Curve
        {
            set
            {
                curve = value;
                Build();
                Follow();
            }
        }

        /// <summary>So much of the recording has been listened to (0 ... 1).</summary>
        public double Progress
        {
            set
            {
                if (progress == value) return;
                progress = value;
                InvalidateVisual();
            }
        }

        double Long { get { return Math.Max(1, ActualWidth - 2 * Side); } }
        double Bottom { get { return ActualHeight - Below; } }
        double Duration { get { return Math.Max(0.001, model.Recording.Duration); } }

        public double PlaceOf(double time)
        {
            return Side + Long * Math.Max(0, Math.Min(1, time / Duration));
        }

        double At(double x)
        {
            return Duration * Math.Max(0, Math.Min(1, (x - Side) / Long));
        }

        /// <summary>The height of the curve there</summary>
        double TopAt(double x)
        {
            if (heights.Length == 0) return Bottom;
            double at = (x - Side) / Long * heights.Length - 0.5;
            int i = Math.Max(0, Math.Min(heights.Length - 1, (int)Math.Floor(at))), next = Math.Min(heights.Length - 1, i + 1);
            return heights[i] + (heights[next] - heights[i]) * Math.Max(0, Math.Min(1, at - i));
        }

        // ------------------------------------------------------------------ The curve

        void Build()
        {
            area = line = null;
            heights = new double[0];
            if (curve == null || curve.Length == 0 || ActualWidth <= 2 * Side) return;
            // Rather a mountain range than a saw: neighbours are put together, and each peak keeps its height.
            int count = Math.Max(2, Math.Min(curve.Length, (int)(Long / 5)));
            double[] values = new double[count];
            for (int n = 0; n < count; n++)
            {
                int first = (int)((long)n * curve.Length / count), next = Math.Max(first + 1, (int)((long)(n + 1) * curve.Length / count));
                double sum = 0, highest = 0;
                for (int i = first; i < Math.Min(next, curve.Length); i++)
                {
                    sum += curve[i];
                    highest = Math.Max(highest, curve[i]);
                }
                values[n] = (sum / (next - first) + highest) / 2;
            }
            double[] soft = new double[count];
            for (int n = 0; n < count; n++) soft[n] = (values[Math.Max(0, n - 1)] + 2 * values[n] + values[Math.Min(count - 1, n + 1)]) / 4;
            double top = Math.Max(0.35, soft.Max()), high = Bottom - Above;
            heights = soft.Select(v => Bottom - 2 - (high - 2) * Math.Pow(v / top, 1.25)).ToArray();

            List<Point> points = new List<Point> { new Point(Side, heights[0]) };
            for (int n = 0; n < count; n++) points.Add(new Point(Side + Long * (n + 0.5) / count, heights[n]));
            points.Add(new Point(Side + Long, heights[count - 1]));
            area = Hills(points, true);
            line = Hills(points, false);
        }

        Geometry Hills(List<Point> points, bool isFilled)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(isFilled ? new Point(Side, Bottom) : points[0], isFilled, isFilled);
                if (isFilled) c.LineTo(points[0], false, false);
                for (int i = 0; i + 1 < points.Count; i++)
                {
                    // Level at each point, so that nothing swings beyond a peak.
                    Point a = points[i], b = points[i + 1];
                    double before = i > 0 ? points[i - 1].Y : a.Y, after = i + 2 < points.Count ? points[i + 2].Y : b.Y, step = (b.X - a.X) / 3;
                    double first = (a.Y - before) * (b.Y - a.Y) <= 0 ? 0 : (b.Y - before) / 6, second = (b.Y - a.Y) * (after - b.Y) <= 0 ? 0 : (after - a.Y) / 6;
                    c.BezierTo(new Point(a.X + step, Within(a.Y + first, a.Y, b.Y)), new Point(b.X - step, Within(b.Y - second, a.Y, b.Y)), b, !isFilled, true);
                }
                if (isFilled) c.LineTo(new Point(Side + Long, Bottom), false, false);
            }
            g.Freeze();
            return g;
        }

        static double Within(double value, double a, double b)
        {
            return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), value));
        }

        /// <summary>The higher the hotter</summary>
        Brush Warm(uint low, uint high)
        {
            LinearGradientBrush b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, Bottom), EndPoint = new Point(0, Above) };
            for (int i = 0; i < Heat.Length; i++)
            {
                double share = i / (double)(Heat.Length - 1);
                uint alpha = (uint)Math.Round(low + (high - (double)low) * share);
                b.GradientStops.Add(new GradientStop(Theme.Brush(alpha << 24 | Heat[i]).Color, share));
            }
            b.Freeze();
            return b;
        }

        // ------------------------------------------------------------------ Drawing

        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));       // so that the mouse is heard everywhere
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            DrawTimes(d, dpi);
            d.DrawText(Letters(Text.Get("Kaydın nabzı"), 11, FontWeights.SemiBold, Theme.Text3, dpi), new Point(Side, 6));
            if (area == null)
            {
                d.DrawLine(Base, new Point(Side, Bottom - 1), new Point(Side + Long, Bottom - 1));
                if (progress < 1) d.DrawLine(Way, new Point(Side, Bottom - 1), new Point(Side + Long * progress, Bottom - 1));
            }
            else
            {
                Brush fill = Warm(0x30, 0xB8);
                Pen pen = new Pen(Warm(0xD0, 0xFF), 1.75) { LineJoin = PenLineJoin.Round };
                pen.Freeze();
                IList<Highlight> shown = model.Shown;
                d.PushOpacity(shown.Count > 0 ? 0.42 : 1);
                d.DrawGeometry(fill, null, area);
                d.DrawGeometry(null, pen, line);
                d.Pop();
                foreach (Highlight h in shown)
                {
                    double left = PlaceOf(h.From), width = Math.Max(3, PlaceOf(h.Until) - left);
                    Rect place = new Rect(left, Above - 6, width, Bottom - Above + 6);
                    d.DrawRoundedRectangle(Lit, null, place, 4, 4);
                    d.PushClip(new RectangleGeometry(place));
                    d.DrawGeometry(fill, null, area);
                    d.DrawGeometry(null, pen, line);
                    d.Pop();
                }
            }
            // What the user has cut out in the editor is no moment, however much was going on there.
            foreach (Highlight cut in model.CutBetween(0, Duration))
            {
                Rect place = new Rect(new Point(PlaceOf(cut.From), Above - 6), new Point(PlaceOf(cut.Until), Bottom));
                d.DrawRoundedRectangle(Gone, null, place, 4, 4);
                d.DrawRoundedRectangle(Hatch, null, place, 4, 4);
            }
        }

        /// <summary>The numbers, and where the mouse is</summary>
        protected override void OnRenderTop(DrawingContext d)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Highlight near = pointed == null ? null : DotAt(pointed.Value);
            // The best one lies above the others, and what is seen above all.
            IList<Highlight> shown = model.Shown;
            foreach (int i in Enumerable.Range(0, model.Moments.Count).OrderBy(i => shown.Contains(model.Moments[i])).ThenByDescending(i => i))
                DrawDot(d, model.Moments[i], i + 1, model.Moments[i] == near, dpi);
            if (pointed != null && near == null) DrawPointed(d, Math.Max(Side, Math.Min(Side + Long, pointed.Value.X)), dpi);
        }

        static FormattedText Letters(string text, double size, FontWeight weight, Brush brush, double dpi)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, weight, FontStretches.Normal), size, brush, dpi);
        }

        void DrawTimes(DrawingContext d, double dpi)
        {
            double[] steps = { 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 };
            double step = steps.FirstOrDefault(s => Long * s / Duration >= 84);
            if (step == 0) step = steps[steps.Length - 1];
            for (double t = 0; t <= Duration; t += step)
            {
                FormattedText f = Letters(Format.Clock(t), 10.5, FontWeights.Normal, Theme.Text3, dpi);
                double x = PlaceOf(t);
                if (x + f.Width / 2 > ActualWidth) break;
                d.DrawText(f, new Point(Math.Max(Side - 4, x - f.Width / 2), Bottom + 4));
            }
        }

        Point PlaceOf(Highlight h)
        {
            double x = PlaceOf(h.Best);
            return new Point(x, Math.Max(Dot + 1, Math.Min(TopAt(x), Bottom - 8) - 17));
        }

        void DrawDot(DrawingContext d, Highlight h, int number, bool isPointed, double dpi)
        {
            Point at = PlaceOf(h);
            bool isShown = model.Shown.Contains(h), isTicked = model.IsTicked(h);
            double size = isPointed || isShown ? Dot + 1 : Dot;
            d.DrawLine(Stem, new Point(at.X, at.Y + size), new Point(at.X, Math.Min(TopAt(at.X), Bottom - 8)));
            d.DrawEllipse(isTicked ? Theme.Accent : isShown ? White : Plain, isTicked && isShown ? Ring : Rim, at, size, size);
            Brush color = isShown && !isTicked ? Night : White;
            if (HighlightModel.IsOwn(h))
            {
                d.DrawEllipse(color, null, at, 3, 3);
                return;
            }
            FormattedText f = Letters(number.ToString(CultureInfo.InvariantCulture), number > 9 ? 10 : 11.5, FontWeights.Bold, color, dpi);
            d.DrawText(f, new Point(at.X - f.Width / 2, at.Y - f.Height / 2));
        }

        void PlaceMarker()
        {
            if (player.Clip != mapped)
            {
                mapped = player.Clip;
                map = mapped == null ? null : mapped.TimeMap;
            }
            Marker = map == null ? (double?)null : PlaceOf(map.SourceTime(player.Time));
        }

        void DrawPointed(DrawingContext d, double x, double dpi)
        {
            d.DrawRectangle(Pointed, null, new Rect(x - 0.75, Above - 6, 1.5, Bottom - Above + 6));
            double at = At(x);
            FormattedText f = Letters(Format.Clock(at) + (model.CutBetween(at, at).Count > 0 ? " · " + Text.Get("kesilmiş") : ""), 11.5, FontWeights.SemiBold, White, dpi);
            double width = f.Width + 14, left = Math.Max(2, Math.Min(ActualWidth - width - 2, x - width / 2));
            d.DrawRoundedRectangle(Label, Rim, new Rect(left, 2, width, 20), 10, 10);
            d.DrawText(f, new Point(left + 7, 2 + (20 - f.Height) / 2));
        }

        // ------------------------------------------------------------------ Mouse

        /// <summary>The moment whose number lies there; the best one if there are several.</summary>
        Highlight DotAt(Point p)
        {
            return model.Moments.FirstOrDefault(delegate(Highlight h)
            {
                Vector away = PlaceOf(h) - p;
                return away.Length <= Dot + 3;
            });
        }

        /// <summary>The mouse is there, or nowhere.</summary>
        public void Hover(Point? place)
        {
            pointed = place;
            InvalidateTop();
        }

        /// <summary>What a click there does</summary>
        public void Click(Point p)
        {
            double at = At(p.X);
            Highlight h = DotAt(p) ?? model.Moments.FirstOrDefault(m => at >= m.From && at <= m.Until);
            if (h != null && Chosen != null) Chosen(h);
            if (h == null && Asked != null) Asked(at);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            Click(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Hover(e.GetPosition(this));
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            Hover(null);
        }
    }
}
