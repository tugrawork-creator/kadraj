using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kadraj.Design
{
    /// <summary>
    /// What is drawn over a picture to show a part of it, as in the finder of a camera: white corners hold what can be
    /// pulled. Everything white has a dark rim, because the picture below may be white as well. What floats over a picture
    /// is of black glass.
    /// </summary>
    static class Finder
    {
        /// <summary>Over what does not belong to the part.</summary>
        public static readonly Brush Dim = Theme.Brush(0x80000000);
        public static readonly Pen WhiteLine = MakePen(Theme.Knob, 2), InkLine = MakePen(Theme.Ink, 5), ThinLine = MakePen(Theme.Knob, 1), ThinShade = MakePen(Theme.Brush(0x66000000), 3),
            Dashes = MakePen(Theme.Knob, 1.5, 4);
        /// <summary>On a black picture this is all that can be seen of the shape of what floats over it.</summary>
        public static readonly Brush GlassEdge = (Brush)Theme.Glass["Line"];
        static readonly Pen LabelEdge = MakePen(GlassEdge, 1);
        static readonly Pen Corner = MakePen(Theme.Knob, 4), CornerRim = MakePen(Theme.Ink, 7);

        /// <summary>How high a hint is, and how much air it needs to the edge of the picture.</summary>
        public const double HintHeight = 40, HintAir = 14;
        public const double LabelHeight = 28;

        static Pen MakePen(Brush color, double width, double dash = 0)
        {
            Pen p = new Pen(color, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashCap = PenLineCap.Flat };
            if (dash > 0) p.DashStyle = new DashStyle(new[] { dash, dash }, 0);
            p.Freeze();
            return p;
        }

        // ------------------------------------------------------------------ Frames

        /// <summary>The corners, and with sides a short bar in the middle of every edge. Small rectangles get small ones.</summary>
        public static void DrawCorners(DrawingContext d, Rect r, double arm, bool hasSides)
        {
            arm = Math.Max(4, Math.Min(arm, Math.Min(r.Width, r.Height) / 3));
            Geometry corner = Corners.UpperLeft(arm, Math.Min(4, arm / 2));
            double x = r.Left + r.Width / 2, y = r.Top + r.Height / 2, half = arm / 2;
            foreach (Pen pen in new[] { CornerRim, Corner })
            {
                Corners.Draw(d, r, corner, pen);
                if (!hasSides) continue;
                // Only where there is still room between the corners.
                if (r.Width > arm * 4)
                {
                    d.DrawLine(pen, new Point(x - half, r.Top), new Point(x + half, r.Top));
                    d.DrawLine(pen, new Point(x - half, r.Bottom), new Point(x + half, r.Bottom));
                }
                if (r.Height > arm * 4)
                {
                    d.DrawLine(pen, new Point(r.Left, y - half), new Point(r.Left, y + half));
                    d.DrawLine(pen, new Point(r.Right, y - half), new Point(r.Right, y + half));
                }
            }
        }

        /// <summary>Everything except a hole.</summary>
        public static void DrawAround(DrawingContext d, Rect all, Rect hole, double radius)
        {
            GeometryGroup g = new GeometryGroup { FillRule = FillRule.EvenOdd };
            g.Children.Add(new RectangleGeometry(all));
            g.Children.Add(new RectangleGeometry(hole, radius, radius));
            d.DrawGeometry(Dim, null, g);
        }

        /// <summary>The frame of what will be kept, with everything around it dimmed.</summary>
        /// <param name="all">The whole picture</param>
        /// <param name="isHeld">While it is pulled lines divide it into thirds.</param>
        public static void DrawCrop(DrawingContext d, Rect all, Rect part, bool isHeld)
        {
            DrawAround(d, all, part, 0);
            Rect line = part;
            // Inside of the part, because that may reach to the edge of the picture.
            if (line.Width > 12 && line.Height > 12) line.Inflate(-3.5, -3.5);
            if (isHeld)
                foreach (Pen pen in new[] { ThinShade, ThinLine })
                    for (int i = 1; i < 3; i++)
                    {
                        d.DrawLine(pen, new Point(line.Left + line.Width * i / 3, line.Top), new Point(line.Left + line.Width * i / 3, line.Bottom));
                        d.DrawLine(pen, new Point(line.Left, line.Top + line.Height * i / 3), new Point(line.Right, line.Top + line.Height * i / 3));
                    }
            d.DrawRectangle(null, ThinShade, line);
            d.DrawRectangle(null, ThinLine, line);
            DrawCorners(d, line, 26, true);
        }

        /// <summary>A point that can be pulled.</summary>
        public static void DrawKnob(DrawingContext d, Point p)
        {
            d.DrawEllipse(Theme.Ink, null, p, 8, 8);
            d.DrawEllipse(Theme.Knob, null, p, 6, 6);
        }

        // ------------------------------------------------------------------ Words

        /// <summary>Words on a black plate. It stays inside of the picture.</summary>
        /// <param name="room">Of the picture</param>
        /// <param name="share">What of the plate lies at that place: 0 = its left end, 0.5 = its middle, 1 = its right end</param>
        /// <param name="scale">Pixels per point of the display</param>
        public static void DrawLabel(DrawingContext d, Size room, string text, Point at, double share, double scale)
        {
            FormattedText t = Paint.Label(text, 14, true, Theme.Knob, scale);
            double width = t.Width + 24, x = Math.Max(6, Math.Min(Math.Max(6, room.Width - 6 - width), at.X - width * share));
            double y = Math.Max(6, Math.Min(Math.Max(6, room.Height - 6 - LabelHeight), at.Y - LabelHeight / 2));
            d.DrawRoundedRectangle(Theme.Well, LabelEdge, new Rect(x + 0.5, y + 0.5, width - 1, LabelHeight - 1), LabelHeight / 2, LabelHeight / 2);
            d.DrawText(t, new Point(x + (width - t.Width) / 2, y + (LabelHeight - t.Height) / 2));
        }

        /// <summary>What does not fit into a small frame stands below it, or above it where the picture ends.</summary>
        public static void DrawBeside(DrawingContext d, Size room, string text, Rect r, double scale)
        {
            const double Away = LabelHeight / 2 + 8;
            DrawLabel(d, room, text, new Point(r.Left + r.Width / 2, r.Bottom + LabelHeight + 14 < room.Height ? r.Bottom + Away : r.Top - Away), 0.5, scale);
        }

        /// <summary>How many pixels a frame keeps: in it, or beside it if it is small.</summary>
        public static void DrawSize(DrawingContext d, Size room, double width, double height, Rect r, double scale)
        {
            string size = Math.Round(width) + " × " + Math.Round(height);
            if (r.Width > 150 && r.Height > 110) DrawLabel(d, room, size, new Point(r.Left + r.Width / 2, r.Bottom - 18 - LabelHeight / 2), 0.5, scale);
            else DrawBeside(d, room, size, r, scale);
        }

        // ------------------------------------------------------------------ Plates

        public static Border Pill(UIElement content, Thickness padding)
        {
            return new Border
            {
                Background = Theme.Well, BorderBrush = GlassEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
                Padding = padding, HorizontalAlignment = HorizontalAlignment.Center, Child = content
            };
        }

        /// <summary>Says at the edge of the picture what can be done there.</summary>
        public static Border Hint(UIElement content, Thickness padding)
        {
            Border b = Pill(content, padding);
            b.Height = HintHeight;
            return b;
        }
    }
}
