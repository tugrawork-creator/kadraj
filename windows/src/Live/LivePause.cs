using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;

namespace Kadraj.Live
{
    /// <summary>
    /// What a stream shows while the recording is paused. Somebody who pauses may be about to do something nobody should see,
    /// so nothing of the user goes out then: neither the screen nor the camera nor the sound.
    /// </summary>
    static class LivePause
    {
        /// <summary>An opaque BGRA picture of that size, painted on a thread of its own (WPF wants one).</summary>
        /// <param name="isAway">Instead: only the screen has nothing that may be shown (StreamShield). The stream goes on.</param>
        public static byte[] Paint(int width, int height, bool isAway = false)
        {
            byte[] pixels = null;
            Thread painter = new Thread(delegate()
            {
                DrawingVisual visual = new DrawingVisual();
                using (DrawingContext d = visual.RenderOpen())
                {
                    double unit = height / 100.0, bar = 3.2 * unit, tall = 12 * unit, gap = 3.2 * unit, top = height * 0.3;
                    d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x24)), null, new Rect(0, 0, width, height));
                    if (isAway) DrawClosedEye(d, new Point(width / 2.0, top + tall / 2), unit);
                    else
                    {
                        d.DrawRoundedRectangle(Brushes.White, null, new Rect(width / 2.0 - gap / 2 - bar, top, bar, tall), bar / 3, bar / 3);
                        d.DrawRoundedRectangle(Brushes.White, null, new Rect(width / 2.0 + gap / 2, top, bar, tall), bar / 3, bar / 3);
                    }
                    FormattedText title = new FormattedText(isAway ? Text.Get("Birazdan dönüyorum") : Text.Get("Kısa bir ara"), Text.Culture, FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 7.5 * unit, Brushes.White, 1);
                    double y = top + tall + 5 * unit;
                    d.DrawText(title, new Point((width - title.Width) / 2, y));
                    FormattedText line = new FormattedText(isAway ? Text.Get("Ekran şu an gizli") : Text.Get("Birazdan devam ediyoruz"), Text.Culture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 3.6 * unit, new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1);
                    d.DrawText(line, new Point((width - line.Width) / 2, y + title.Height + 1.5 * unit));
                }
                RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
            });
            painter.SetApartmentState(ApartmentState.STA);
            painter.IsBackground = true;
            painter.Start();
            painter.Join();
            return pixels;
        }

        /// <summary>A lid with its lashes</summary>
        static void DrawClosedEye(DrawingContext d, Point middle, double unit)
        {
            Pen pen = new Pen(Brushes.White, 1.5 * unit) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            const double wide = 9, deep = 5.2;
            StreamGeometry lid = new StreamGeometry();
            using (StreamGeometryContext g = lid.Open())
            {
                g.BeginFigure(new Point(middle.X - wide * unit, middle.Y - deep / 2 * unit), false, false);
                g.QuadraticBezierTo(new Point(middle.X, middle.Y + 1.5 * deep * unit), new Point(middle.X + wide * unit, middle.Y - deep / 2 * unit), true, true);
            }
            d.DrawGeometry(null, pen, lid);
            foreach (double t in new[] { 0.14, 0.38, 0.62, 0.86 })
            {
                // On the lid, and away from it at a right angle
                Point on = new Point(middle.X + (2 * t - 1) * wide * unit, middle.Y + (-deep / 2 + 4 * deep * t * (1 - t)) * unit);
                Vector away = new Vector(-4 * deep * (1 - 2 * t), 2 * wide);
                away.Normalize();
                d.DrawLine(pen, on, on + away * 3.4 * unit);
            }
        }
    }
}
