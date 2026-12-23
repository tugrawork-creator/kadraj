using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>What is written into the film: which attempt it is, and how many are left. Used with the lock of the graphics card held.</summary>
    sealed class AttemptSigns : IDisposable
    {
        static readonly Brush Dark = Theme.Brush(0xE6090909), Darker = Theme.Brush(0xF0090909), Quiet = Theme.Brush(0xFFBEBEBE), Track = Theme.Brush(0x24FFFFFF), Bright = Theme.Brush(0xFFFF6A3D);

        readonly Gpu gpu;
        readonly AttemptPlan plan;
        /// <summary>One pixel of a film that is 1080 high or wide</summary>
        readonly double unit;
        readonly Dictionary<string, Surface> pills = new Dictionary<string, Surface>();
        readonly Surface[] numbers;
        Surface counter;
        int counted = -1;

        public AttemptSigns(Gpu gpu, AttemptPlan plan)
        {
            this.gpu = gpu;
            this.plan = plan;
            unit = Math.Min(plan.Width, plan.Height) / 1080.0;
            numbers = new Surface[plan.Count];
        }

        public void Dispose()
        {
            foreach (Surface s in pills.Values) s.Dispose();
            pills.Clear();
            foreach (Surface s in numbers) if (s != null) s.Dispose();
            if (counter != null) counter.Dispose();
            counter = null;
        }

        static FormattedText Write(string text, double size, FontWeight weight, Brush color)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, weight, FontStretches.Normal), Math.Max(1, size), color, 1);
        }

        /// <summary>Which one it is, at the bottom left while one is the whole picture</summary>
        public void Pill(int attempt, double opacity)
        {
            if (opacity <= 0) return;
            string text = Text.Format("%lld. deneme", plan.Numbers[attempt]);
            Surface s;
            if (!pills.TryGetValue(text, out s))
            {
                FormattedText t = Write(text, 44 * unit, FontWeights.ExtraBold, Brushes.White);
                double height = 88 * unit, width = t.Width + 64 * unit;
                DrawingVisual v = new DrawingVisual();
                using (DrawingContext d = v.RenderOpen())
                {
                    d.DrawRoundedRectangle(Dark, null, new Rect(0, 0, width, height), height / 2, height / 2);
                    d.DrawText(t, new Point(32 * unit, (height - t.Height) / 2));
                }
                pills[text] = s = KeyOverlay.ToSurface(gpu, v, width, height);
            }
            double left = Math.Round(56 * unit), top = Math.Round(plan.Height - 56 * unit) - s.Height;
            Draw(s, new Area(left, top, left + s.Width, top + s.Height), opacity);
        }

        /// <summary>Its number in the corner of a tile, as long as there is room for one</summary>
        public void Number(int attempt, Area tile, double opacity)
        {
            double size = Math.Min(24 * unit, tile.Height * 0.16);
            if (size < 7 || opacity <= 0) return;
            Surface s = numbers[attempt];
            if (s == null)
            {
                FormattedText t = Write(plan.Numbers[attempt].ToString(CultureInfo.InvariantCulture), size, FontWeights.Bold, Brushes.White);
                double height = size * 1.5, width = Math.Max(height, t.Width + size * 0.8);
                DrawingVisual v = new DrawingVisual();
                using (DrawingContext d = v.RenderOpen())
                {
                    d.DrawRoundedRectangle(Dark, null, new Rect(0, 0, width, height), height / 2, height / 2);
                    d.DrawText(t, new Point((width - t.Width) / 2, (height - t.Height) / 2));
                }
                numbers[attempt] = s = KeyOverlay.ToSurface(gpu, v, width, height);
            }
            double left = Math.Round(tile.Left + size * 0.45 + plan.Gap), top = Math.Round(tile.Top + size * 0.45 + plan.Gap);
            Draw(s, new Area(left, top, left + s.Width, top + s.Height), opacity);
        }

        /// <summary>How many are left, in the middle</summary>
        /// <param name="since">Seconds since the last one was lost</param>
        public void Counter(int left, double since, double opacity)
        {
            if (opacity <= 0) return;
            double radius = Math.Min(132 * unit, plan.TileHeight * 0.62), k = radius / 132;
            if (counted != left)
            {
                if (counter != null) counter.Dispose();
                counter = null;
                FormattedText number = Write(left.ToString(CultureInfo.InvariantCulture), 104 * k, FontWeights.ExtraBold, Brushes.White);
                FormattedText word = Write(Text.Get("kaldı"), 27 * k, FontWeights.Bold, Quiet);
                DrawingVisual v = new DrawingVisual();
                using (DrawingContext d = v.RenderOpen())
                {
                    Point middle = new Point(radius, radius);
                    double way = radius - 14 * k;
                    d.DrawEllipse(Darker, null, middle, radius, radius);
                    d.DrawEllipse(null, new Pen(Track, 9 * k), middle, way, way);
                    Arc(d, new Pen(Bright, 9 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, middle, way, left / (double)plan.Count);
                    d.DrawText(number, new Point(radius - number.Width / 2, radius - 14 * k - number.Height / 2));
                    d.DrawText(word, new Point(radius - word.Width / 2, radius + 50 * k - word.Height / 2));
                }
                counter = KeyOverlay.ToSurface(gpu, v, 2 * radius, 2 * radius);
                counted = left;
            }
            double size = radius * (1 + 0.1 * Math.Max(0, 1 - since / 0.18)), x = plan.Width / 2.0, y = plan.Height / 2.0;
            Draw(counter, new Area(x - size, y - size, x + size, y + size), opacity);
        }

        static void Arc(DrawingContext d, Pen pen, Point middle, double radius, double share)
        {
            if (share >= 0.999)
            {
                d.DrawEllipse(null, pen, middle, radius, radius);
                return;
            }
            double angle = share * 2 * Math.PI;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(middle.X, middle.Y - radius), false, false);
                c.ArcTo(new Point(middle.X + radius * Math.Sin(angle), middle.Y - radius * Math.Cos(angle)), new Size(radius, radius), 0, share > 0.5, SweepDirection.Clockwise, true, false);
            }
            d.DrawGeometry(null, pen, g);
        }

        void Draw(Surface s, Area a, double opacity)
        {
            Constants c = new Constants();
            c.SetCanvas(plan.Width, plan.Height);
            c.Quad = a.ToFloat4();
            c.A = new Float4(1 / a.Width, 1 / a.Height, -a.Left / a.Width, -a.Top / a.Height);
            c.B = new Float4(opacity, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, s.View);
        }
    }
}
