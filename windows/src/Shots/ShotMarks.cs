using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// How arrows, frames and texts look, and where one can take hold of them. Pixels of the screenshot everywhere. The same
    /// lines draw them on the stage and onto the finished picture.
    /// </summary>
    static class ShotMarks
    {
        /// <summary>Of a mark with the size 1: the shaft of an arrow, the line of a frame, the letters of a text</summary>
        const double Shaft = 9, Line = 5, Letters = 28;
        static readonly Brush Shade = Theme.Brush(0x2E000000);

        // ------------------------------------------------------------------ Drawing

        /// <param name="isWritten">The letters stand in a text field right now; only what is behind them is drawn.</param>
        public static void Draw(DrawingContext d, ShotMark m, double unit, bool isWritten = false)
        {
            Brush color = Theme.Brush(ColorWell.ToColor(m.Color));
            double edge = 3 * unit;
            switch (m.Kind)
            {
                case MarkKind.Arrow:
                    Geometry arrow = Arrow(m, unit);
                    double round = Thickness(m, unit) * 0.3;
                    d.DrawGeometry(null, Round(Shade, round + 2 * edge), arrow);
                    d.DrawGeometry(color, Round(color, round), arrow);
                    break;
                case MarkKind.Frame:
                    double line = LineOf(m, unit);
                    Rect r = RectOf(m);
                    // Lines with an odd width run through the middle of a pixel: so their edges are sharp.
                    if (line % 2 == 1) r.Offset(0.5, 0.5);
                    d.DrawRoundedRectangle(null, Round(Shade, line + 2 * edge), r, line, line);
                    d.DrawRoundedRectangle(null, Round(color, line), r, line, line);
                    break;
                case MarkKind.Text:
                    Rect all = SurfaceOf(m, unit);
                    double height = LetterHeight(m, unit), corner = height * 0.34;
                    d.DrawRoundedRectangle(null, Round(Shade, 2 * edge), all, corner, corner);
                    d.DrawRoundedRectangle(color, null, all, corner, corner);
                    Point inset = Inset(m, unit);
                    if (!isWritten) d.DrawText(Written(m, unit), new Point(all.X + inset.X, all.Y + inset.Y));
                    break;
            }
        }

        /// <summary>How thick the line of a frame is</summary>
        public static double LineOf(ShotMark m, double unit)
        {
            return Math.Max(1, Math.Round(Line * unit * m.Size));
        }

        static Pen Round(Brush brush, double width)
        {
            Pen p = new Pen(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            p.Freeze();
            return p;
        }

        static double LengthOf(ShotMark m)
        {
            return Math.Max(0.01, Math.Sqrt((m.X2 - m.X1) * (m.X2 - m.X1) + (m.Y2 - m.Y1) * (m.Y2 - m.Y1)));
        }

        /// <summary>Of the shaft where the head begins. Short arrows are thinner, so that a head and a shaft can be told apart.</summary>
        static double Thickness(ShotMark m, double unit)
        {
            double thick = Shaft * unit * m.Size;
            return Math.Min(thick, LengthOf(m) / 4.6);
        }

        /// <summary>Thin where it begins, and with a head that is swept back.</summary>
        static Geometry Arrow(ShotMark m, double unit)
        {
            double length = LengthOf(m), thick = Thickness(m, unit), head = 3 * thick, x = (m.X2 - m.X1) / length, y = (m.Y2 - m.Y1) / length;
            Func<double, double, Point> at = (along, across) => new Point(m.X1 + x * along - y * across, m.Y1 + y * along + x * across);
            StreamGeometry g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(at(0, -0.16 * thick), true, true);
                c.PolyLineTo(new[]
                {
                    at(length - head * 0.8, -0.5 * thick), at(length - head, -0.56 * head), at(length, 0), at(length - head, 0.56 * head), at(length - head * 0.8, 0.5 * thick), at(0, 0.16 * thick)
                }, true, true);
            }
            g.Freeze();
            return g;
        }

        // ------------------------------------------------------------------ Text

        public static double LetterHeight(ShotMark m, double unit)
        {
            return Letters * unit * m.Size;
        }

        /// <summary>White on what is dark, dark on what is light</summary>
        public static Brush LetterColor(ShotMark m)
        {
            return 0.299 * m.Color.R + 0.587 * m.Color.G + 0.114 * m.Color.B > 0.62 ? Theme.Brush(0xFF17151B) : Brushes.White;
        }

        public static readonly FontWeight Weight = FontWeights.SemiBold;

        static FormattedText Written(ShotMark m, double unit)
        {
            // A line that holds nothing yet is as high as one with letters.
            string text = m.Text.Length == 0 ? " " : m.Text.EndsWith("\n") ? m.Text + " " : m.Text;
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, Weight, FontStretches.Normal),
                LetterHeight(m, unit), LetterColor(m), null, TextFormattingMode.Ideal, 1);
        }

        /// <summary>From the surface of a text to its letters</summary>
        public static Point Inset(ShotMark m, double unit)
        {
            double height = LetterHeight(m, unit);
            return new Point(height * 0.5, height * 0.22);
        }

        static Rect SurfaceOf(ShotMark m, double unit)
        {
            FormattedText t = Written(m, unit);
            Point inset = Inset(m, unit);
            return new Rect(m.X1, m.Y1, t.WidthIncludingTrailingWhitespace + 2 * inset.X, t.Height + 2 * inset.Y);
        }

        // ------------------------------------------------------------------ Where they are

        static Rect RectOf(ShotMark m)
        {
            return new Rect(new Point(m.X1, m.Y1), new Point(m.X2, m.Y2));
        }

        /// <summary>What the user sees as its place: for a frame around it, and for holding it</summary>
        public static Rect PlaceOf(ShotMark m, double unit)
        {
            return m.Kind == MarkKind.Text ? SurfaceOf(m, unit) : RectOf(m);
        }

        /// <summary>Everything it touches, its shade included</summary>
        public static Area Bounds(ShotMark m, double unit)
        {
            Rect r = PlaceOf(m, unit);
            double more = m.Kind == MarkKind.Hide ? 0 : 4 * unit + (m.Kind == MarkKind.Arrow ? 2.2 * Thickness(m, unit) : m.Kind == MarkKind.Frame ? Line * unit * m.Size / 2 : 0);
            return new Area(r.Left - more, r.Top - more, r.Right + more, r.Bottom + more);
        }

        /// <param name="reach">So far beside it the pointer still counts</param>
        /// <param name="isWhole">Also its inside; otherwise a frame is only its line, and what is hidden is out of reach.</param>
        public static bool IsAt(ShotMark m, double unit, Vec p, double reach, bool isWhole)
        {
            Rect r = PlaceOf(m, unit);
            Rect wide = r;
            wide.Inflate(reach, reach);
            Point point = new Point(p.X, p.Y);
            switch (m.Kind)
            {
                case MarkKind.Arrow:
                    double length = LengthOf(m), along = Maths.Clamp(((p.X - m.X1) * (m.X2 - m.X1) + (p.Y - m.Y1) * (m.Y2 - m.Y1)) / (length * length), 0, 1);
                    double x = p.X - m.X1 - along * (m.X2 - m.X1), y = p.Y - m.Y1 - along * (m.Y2 - m.Y1);
                    return Math.Sqrt(x * x + y * y) <= Thickness(m, unit) / 2 + reach;
                case MarkKind.Frame:
                    reach += Line * unit * m.Size / 2;
                    wide = r;
                    wide.Inflate(reach, reach);
                    if (!wide.Contains(point)) return false;
                    return isWhole || r.Width <= 2 * reach || r.Height <= 2 * reach || !new Rect(r.X + reach, r.Y + reach, r.Width - 2 * reach, r.Height - 2 * reach).Contains(point);
                case MarkKind.Hide: return isWhole && wide.Contains(point);
                default: return wide.Contains(point);
            }
        }

        // ------------------------------------------------------------------ Onto the finished picture

        /// <summary>
        /// Puts the marks onto the pixels. Only where there are some is anything drawn; all others stay as they are, bit by bit.
        /// Thread of the interface.
        /// </summary>
        /// <param name="canvas">As the layout says, and not the screenshot itself: it is changed.</param>
        public static void Paint(Shot canvas, ShotEdit edit, ShotLayout layout, double unit)
        {
            Area all = new Area();
            List<ShotMark> marks = edit.Marks.FindAll(m => m.Kind != MarkKind.Hide);
            foreach (ShotMark m in marks)
            {
                Area b = Bounds(m, unit);
                all = all.IsEmpty ? b : new Area(Math.Min(all.Left, b.Left), Math.Min(all.Top, b.Top), Math.Max(all.Right, b.Right), Math.Max(all.Bottom, b.Bottom));
            }
            double x = layout.Left - layout.Part.Left, y = layout.Top - layout.Part.Top;
            all = all.Offset(x, y).Outward().Intersect(new Area(0, 0, canvas.Width, canvas.Height));
            if (marks.Count == 0 || all.IsEmpty) return;

            int left = (int)all.Left, top = (int)all.Top, width = (int)all.Width, height = (int)all.Height;
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.PushTransform(new TranslateTransform(x - left, y - top));
                foreach (ShotMark m in marks) Draw(d, m, unit);
                d.Pop();
            }
            RenderTargetBitmap drawn = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            drawn.Render(v);
            byte[] over = new byte[width * height * 4];
            drawn.CopyPixels(over, width * 4, 0);
            Blend(over, width, height, canvas, left, top);
        }

        static unsafe void Blend(byte[] over, int width, int height, Shot canvas, int left, int top)
        {
            byte[] pixels = canvas.Pixels;
            int stride = canvas.Width;
            Parallel.For(0, height, delegate(int row)
            {
                fixed (byte* o = over, c = pixels)
                {
                    byte* from = o + (long)row * width * 4, to = c + ((long)(top + row) * stride + left) * 4;
                    for (int i = 0; i < width; i++, from += 4, to += 4)
                    {
                        int rest = 255 - from[3];
                        if (rest == 255) continue;
                        for (int k = 0; k < 3; k++) to[k] = (byte)Math.Min(255, from[k] + (to[k] * rest + 127) / 255);
                    }
                }
            });
        }
    }
}
