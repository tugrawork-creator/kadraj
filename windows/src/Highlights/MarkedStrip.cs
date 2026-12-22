using System;
using System.Windows;
using System.Windows.Automation.Peers;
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
        /// <summary>For what is not there any more: the user has cut it out in the editor.</summary>
        protected static readonly Brush Hatch = Stripes();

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

        static Brush Stripes()
        {
            const double wide = 8;
            GeometryGroup lines = new GeometryGroup();
            for (int i = -1; i <= 1; i++) lines.Children.Add(new LineGeometry(new Point(i * wide - 1, wide + 1), new Point(i * wide + wide + 1, -1)));
            DrawingBrush b = new DrawingBrush(new GeometryDrawing(null, Line(0x47FFFFFF, 1.5), lines))
            {
                TileMode = TileMode.Tile, Stretch = Stretch.None, ViewportUnits = BrushMappingMode.Absolute, ViewboxUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, wide, wide), Viewbox = new Rect(0, 0, wide, wide)
            };
            b.Freeze();
            return b;
        }

        /// <summary>Without one, nobody who listens to the screen would hear its name.</summary>
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        protected override int VisualChildrenCount { get { return 2; } }

        protected override Visual GetVisualChild(int index)
        {
            return index == 0 ? marker : top;
        }

        /// <summary>How it looks: white, with a dark rim, so that it is seen on every picture. The same as in the timeline of a video.</summary>
        /// <param name="head">How large the round head at its upper end is; 0 = it has none.</param>
        protected void SetMarker(double width, double above, double below, double head = 0)
        {
            const double around = 1.5;
            Rect line = new Rect(-width / 2, above, width, Math.Max(0, below - above)), rim = line;
            rim.Inflate(around, around);
            Point top = new Point(0, above + head / 2);
            using (DrawingContext d = marker.RenderOpen())
            {
                d.DrawRoundedRectangle(Theme.Ink, null, rim, width / 2 + 1, width / 2 + 1);
                if (head > 0) d.DrawEllipse(Theme.Ink, null, top, head / 2 + around, head / 2 + around);
                d.DrawRoundedRectangle(Theme.Knob, null, line, width / 2, width / 2);
                if (head > 0) d.DrawEllipse(Theme.Knob, null, top, head / 2, head / 2);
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
