using System.Windows;
using System.Windows.Media;

namespace Kadraj.Design
{
    /// <summary>The four corners that Kadraj puts around what is recorded: they are its sign, too.</summary>
    static class Corners
    {
        /// <summary>The upper left one, as a line; the middle of the line runs along the edges of the picture.</summary>
        /// <param name="arm">How far it reaches along each edge</param>
        public static Geometry UpperLeft(double arm, double radius)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(0, arm), false, false);
                c.LineTo(new Point(0, radius), true, true);
                c.ArcTo(new Point(radius, 0), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(arm, 0), true, true);
            }
            g.Freeze();
            return g;
        }

        /// <summary>Draws all four around a rectangle.</summary>
        public static void Draw(DrawingContext d, Rect around, Geometry upperLeft, Pen pen)
        {
            for (int i = 0; i < 4; i++)
            {
                bool right = i % 2 == 1, low = i >= 2;
                d.PushTransform(new MatrixTransform(right ? -1 : 1, 0, 0, low ? -1 : 1, right ? around.Right : around.Left, low ? around.Bottom : around.Top));
                d.DrawGeometry(null, pen, upperLeft);
                d.Pop();
            }
        }

        public static Pen Pen(Brush color, double thickness)
        {
            Pen p = new Pen(color, thickness);
            p.Freeze();
            return p;
        }
    }

    /// <summary>Four corners around something, as in the viewfinder: white around what is chosen, faint around what the mouse is on.</summary>
    sealed class Marking : FrameworkElement
    {
        static readonly DependencyProperty ColorProperty = DependencyProperty.Register("Color", typeof(Brush), typeof(Marking), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        readonly Geometry corner;
        readonly double thickness;

        /// <param name="arm">How far each corner reaches along the edges, at least</param>
        public Marking(double radius, double thickness = 2.5, double arm = 10)
        {
            this.thickness = thickness;
            corner = Corners.UpperLeft(System.Math.Max(arm, radius + 2), radius);
            IsHitTestVisible = false;
        }

        /// <summary>Null: there are none.</summary>
        public Brush Color
        {
            set
            {
                if (value == null) SetValue(ColorProperty, null);
                else Theme.Paint(this, ColorProperty, value);
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            Brush color = (Brush)GetValue(ColorProperty);
            if (color == null || ActualWidth <= thickness || ActualHeight <= thickness) return;
            Corners.Draw(d, new Rect(thickness / 2, thickness / 2, ActualWidth - thickness, ActualHeight - thickness), corner, new Pen(color, thickness));
        }
    }

    /// <summary>The sign of Kadraj in a title bar: the corners in the colour of the text, and what is recorded between them.</summary>
    sealed class Mark : FrameworkElement
    {
        static readonly DependencyProperty ColorProperty = DependencyProperty.Register("Color", typeof(Brush), typeof(Mark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly Geometry Corner = Corners.UpperLeft(7.2, 4.2);

        public Mark(double side)
        {
            Width = Height = side;
            IsHitTestVisible = false;
            Theme.Paint(this, ColorProperty, Theme.Text);
        }

        protected override void OnRender(DrawingContext d)
        {
            double k = ActualWidth / 24;
            d.PushTransform(new ScaleTransform(k, k));
            Corners.Draw(d, new Rect(1.8, 1.8, 20.4, 20.4), Corner, new Pen((Brush)GetValue(ColorProperty), 3.6));
            d.DrawEllipse(Theme.Record, null, new Point(12, 12), 4.6, 4.6);
            d.Pop();
        }
    }
}
