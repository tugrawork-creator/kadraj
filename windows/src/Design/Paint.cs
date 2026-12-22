using System.Windows;
using System.Windows.Media;

namespace Kadraj.Design
{
    /// <summary>Helps elements that draw themselves.</summary>
    static class Paint
    {
        static readonly Typeface Regular = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            SemiBold = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            ExtraBold = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal),
            Signs = new Typeface(Theme.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        /// <param name="scale">Pixels per point of the display</param>
        public static FormattedText Label(string text, double size, bool isBold, Brush color, double scale)
        {
            return new FormattedText(text, App.Text.Culture, FlowDirection.LeftToRight, isBold ? SemiBold : Regular, size, color, null, TextFormattingMode.Ideal, scale);
        }

        /// <summary>The same as strong as the headings and the large numbers.</summary>
        public static FormattedText Strong(string text, double size, Brush color, double scale)
        {
            return new FormattedText(text, App.Text.Culture, FlowDirection.LeftToRight, ExtraBold, size, color, null, TextFormattingMode.Ideal, scale);
        }

        public static FormattedText Sign(string glyph, double size, Brush color, double scale)
        {
            return new FormattedText(glyph, App.Text.Culture, FlowDirection.LeftToRight, Signs, size, color, null, TextFormattingMode.Ideal, scale);
        }

        public static Pen Line(uint color, double width, double dash = 0)
        {
            Pen p = new Pen(Theme.Brush(color), width);
            if (dash > 0) p.DashStyle = new DashStyle(new[] { dash, dash }, 0);
            p.Freeze();
            return p;
        }

        /// <summary>From the upper to the lower edge.</summary>
        public static Brush Down(uint from, uint to, double start = 0)
        {
            LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0, start), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Theme.Brush(from).Color, 0));
            b.GradientStops.Add(new GradientStop(Theme.Brush(to).Color, 1));
            b.Freeze();
            return b;
        }
    }
}
