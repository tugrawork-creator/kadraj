using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Kadraj.Design
{
    /// <summary>
    /// The ring around whatever has the keyboard. It has the corners of that, a little further out. A Rectangle with large radii
    /// would not do: at the ends of a long button it draws half an ellipse.
    /// </summary>
    public sealed class FocusRing : FrameworkElement
    {
        const double Thickness = 2;

        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register("Stroke", typeof(Brush), typeof(FocusRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(FocusRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Stroke
        {
            get { return (Brush)GetValue(StrokeProperty); }
            set { SetValue(StrokeProperty, value); }
        }

        /// <summary>The corners of the ring around something that does not say how round its own are (Look.Radius). None: both ends are round.</summary>
        public double Radius
        {
            get { return (double)GetValue(RadiusProperty); }
            set { SetValue(RadiusProperty, value); }
        }

        protected override void OnRender(DrawingContext d)
        {
            double width = ActualWidth - Thickness, height = ActualHeight - Thickness;
            if (width <= 0 || height <= 0) return;
            double own = Inner(), most = Math.Min(width, height) / 2, radius = own > 0 ? own - Margin.Top - Thickness / 2 : Radius > 0 ? Radius : most;
            radius = Math.Min(radius, most);
            d.DrawRoundedRectangle(null, new Pen(Stroke, Thickness), new Rect(Thickness / 2, Thickness / 2, width, height), radius, radius);
        }

        /// <summary>How round that is around which this ring lies.</summary>
        double Inner()
        {
            for (DependencyObject o = this; o != null; o = VisualTreeHelper.GetParent(o))
            {
                Adorner a = o as Adorner;
                if (a != null) return Look.GetRadius(a.AdornedElement).TopLeft;
            }
            return 0;
        }
    }
}
