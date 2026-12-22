using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Kadraj.Design;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The number of a moment on its plate. It is the same in the list, above the pulse and on the film, so that one sees at once
    /// what belongs together: white with dark letters for what is looked at, dark with white ones for the rest.
    /// </summary>
    sealed class NumberSign : FrameworkElement
    {
        public const double Wide = 28, High = 24;
        static readonly Brush Quiet = Theme.Brush(0xFF2E2E2E), Pointed = Theme.Brush(0xFF565656);
        static readonly Pen Ring = MakeRing();

        int number;
        bool isShown;

        public NumberSign()
        {
            Width = Wide;
            Height = High;
            IsHitTestVisible = false;
        }

        static Pen MakeRing()
        {
            Pen p = new Pen(Theme.Knob, 2);
            p.Freeze();
            return p;
        }

        /// <param name="number">0 = one that the user has pointed to by themself: it has no place among the best</param>
        /// <param name="isShown">It is looked at.</param>
        public void Show(int number, bool isShown)
        {
            if (this.number == number && this.isShown == isShown) return;
            this.number = number;
            this.isShown = isShown;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            Draw(d, new Rect(RenderSize), number, isShown, false, false, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        /// <param name="isTicked">It will be a part of the video of several moments, but another one is looked at just now.</param>
        /// <param name="isPointed">The mouse is over it.</param>
        public static void Draw(DrawingContext d, Rect plate, int number, bool isShown, bool isTicked, bool isPointed, double dpi)
        {
            Brush ground = isShown ? Theme.Knob : isPointed ? Pointed : Quiet;
            double round = plate.Height / 2;
            if (isTicked && !isShown)
            {
                Rect ring = plate;
                ring.Inflate(-1, -1);
                d.DrawRoundedRectangle(ground, Ring, ring, round - 1, round - 1);
            }
            else
            {
                Rect edge = plate;
                edge.Inflate(-0.5, -0.5);
                d.DrawRoundedRectangle(ground, isShown ? null : Finder.Rim, isShown ? plate : edge, round, round);
            }
            Brush color = isShown ? Theme.Ink : Theme.Knob;
            FormattedText t = number > 0 ? Paint.Strong(number.ToString(CultureInfo.InvariantCulture), plate.Height < High ? 12.5 : 13.5, color, dpi) : Paint.Sign(Glyph.Pin, 12.5, color, dpi);
            d.DrawText(t, new Point(plate.Left + (plate.Width - t.Width) / 2, plate.Top + (plate.Height - t.Height) / 2 - (number > 0 ? 0.5 : 0)));
        }
    }
}
