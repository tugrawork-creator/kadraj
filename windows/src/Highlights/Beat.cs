using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Kadraj.Design;

namespace Kadraj.Highlights
{
    /// <summary>A heartbeat as a line: the sign of the pulse. While Kadraj listens to a recording a light runs along it.</summary>
    sealed class Beat : Grid
    {
        const double Wide = 60, High = 32, Thick = 3.2, Bright = 13;
        static readonly Geometry Line = Geometry.Parse("M2,18 L17,18 L22,9 L29,28 L37,4 L43,22 L46,18 L58,18");
        /// <summary>How long the line is, in thicknesses: so WPF reckons its dashes.</summary>
        static readonly double Long = LengthOf(Line) / Thick;

        readonly Path light;

        /// <param name="width">The rest follows from it.</param>
        /// <param name="runs">The light runs. Otherwise the whole line has the colour of the text.</param>
        public Beat(double width, bool runs)
        {
            Grid all = new Grid { Width = Wide, Height = High };
            light = Stroke(Theme.Text);
            if (runs)
            {
                all.Children.Add(Stroke(Theme.FillStrong));
                if (Motion.IsOn) light.StrokeDashArray = new DoubleCollection { Bright, Long + Bright };
                IsVisibleChanged += delegate { Run(); };
            }
            all.Children.Add(light);
            Children.Add(new Viewbox { Width = width, Child = all });
            IsHitTestVisible = false;
        }

        static Path Stroke(Brush color)
        {
            Path p = new Path { Data = Line, StrokeThickness = Thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeDashCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            return Theme.Paint(p, Shape.StrokeProperty, color);
        }

        static double LengthOf(Geometry line)
        {
            double sum = 0;
            foreach (PathFigure f in PathGeometry.CreateFromGeometry(line).Figures)
            {
                Point last = f.StartPoint;
                foreach (PathSegment s in f.Segments)
                {
                    PolyLineSegment many = s as PolyLineSegment;
                    LineSegment one = s as LineSegment;
                    PointCollection points = many != null ? many.Points : one != null ? new PointCollection { one.Point } : new PointCollection();
                    foreach (Point p in points)
                    {
                        sum += (p - last).Length;
                        last = p;
                    }
                }
            }
            return sum;
        }

        void Run()
        {
            if (!Motion.IsOn) return;
            light.BeginAnimation(Shape.StrokeDashOffsetProperty, IsVisible ? new DoubleAnimation(Bright, -Long, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }
    }
}
