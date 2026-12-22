using System;
using System.Windows;
using System.Windows.Media;
using Kadraj.Design;

namespace Kadraj.Highlights
{
    /// <summary>
    /// A strip with a marker that goes along it while something is playing. The marker is a picture of its own, and so is what
    /// lies above it: the rest is not drawn anew sixty times a second.
    /// </summary>
    abstract class MarkedStrip : FrameworkElement
    {
        protected static readonly Brush White = Theme.Brush(0xFFF6F7FC);
        static readonly Brush Shade = Theme.Brush(0x8C000000);

        readonly DrawingVisual marker = new DrawingVisual(), top = new DrawingVisual();

        protected MarkedStrip()
        {
            AddVisualChild(marker);
            AddVisualChild(top);
        }

        protected static Pen Line(uint color, double width)
        {
            return Line(Theme.Brush(color), width);
        }

        protected static Pen Line(Brush brush, double width)
        {
            Pen p = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        protected override int VisualChildrenCount { get { return 2; } }

        protected override Visual GetVisualChild(int index)
        {
            return index == 0 ? marker : top;
        }

        /// <summary>How it looks: white, with a dark edge, so that it is seen on every picture.</summary>
        protected void SetMarker(double width, double above, double below)
        {
            using (DrawingContext d = marker.RenderOpen())
            {
                d.DrawRoundedRectangle(Shade, null, new Rect(-width / 2 - 1.5, above - 1.5, width + 3, Math.Max(0, below - above + 3)), width / 2 + 1.5, width / 2 + 1.5);
                d.DrawRoundedRectangle(White, null, new Rect(-width / 2, above, width, Math.Max(0, below - above)), width / 2, width / 2);
            }
        }

        /// <summary>Where it is; null = nowhere</summary>
        protected double? Marker
        {
            set
            {
                marker.Opacity = value == null ? 0 : 1;
                if (value != null) marker.Offset = new Vector(value.Value, 0);
            }
        }

        /// <summary>What lies above the marker</summary>
        protected virtual void OnRenderTop(DrawingContext d) { }

        protected void InvalidateTop()
        {
            using (DrawingContext d = top.RenderOpen()) if (ActualWidth > 0) OnRenderTop(d);
        }
    }
}
