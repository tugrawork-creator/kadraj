using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kadraj.Design
{
    /// <summary>
    /// The light that a picture throws on the ground around it, as a screen does in a dark room. It is computed once for
    /// each picture and stands still: the picture much smaller and more colourful, blurred twice, and never so bright that
    /// what is written on the ground could not be read.
    /// </summary>
    static class Glow
    {
        /// <summary>Points for each cell of the small picture.</summary>
        const int Cell = 10;

        /// <param name="picture">Frozen. On any thread.</param>
        /// <param name="place">Where the picture is on the ground, in points</param>
        /// <param name="scale">Pixels per point</param>
        public static BitmapSource Of(BitmapSource picture, Rect place, Size ground, double scale, bool isLight)
        {
            int w = (int)Math.Ceiling(ground.Width / Cell) + 1, h = (int)Math.Ceiling(ground.Height / Cell) + 1, n = w * h;
            // Red, green, blue and their weight: what is colourful counts more than what is grey. And how much there is at all.
            float[][] near = { new float[n], new float[n], new float[n], new float[n], new float[n] };
            Shrink(picture, place, w, h, near, isLight ? 1.7 : 2);
            float[][] far = new float[5][];
            for (int k = 0; k < 5; k++)
            {
                far[k] = Blur(near[k], w, h, 16);
                near[k] = Blur(near[k], w, h, 4);
            }

            double[] back = isLight ? new double[] { 233, 232, 238 } : new double[] { 23, 21, 27 };
            double gain = isLight ? 0.62 : 0.92, most = isLight ? 0.6 : 0.68;
            float[][] cells = { new float[n], new float[n], new float[n] };
            double[] c = new double[3];
            for (int i = 0; i < n; i++)
            {
                double weight = near[3][i] * 0.5 + far[3][i] + 1e-6, amount = near[4][i] * 0.5 + far[4][i] + 1e-6;
                double colorful = 0.4 + 0.6 * Math.Min(1, weight / amount * 1.35), m = Math.Min(most, amount * gain) * colorful;
                for (int k = 0; k < 3; k++) c[k] = (near[k][i] * 0.5 + far[k][i]) / weight;
                GiveColor(c);
                for (int k = 0; k < 3; k++) c[k] = back[k] + (c[k] * (isLight ? 1 : 0.85) - back[k]) * m;
                if (isLight) Lift(c, 0.6);
                else Dim(c, 0.05);
                for (int k = 0; k < 3; k++) cells[k][i] = (float)Math.Max(0, Math.Min(255, c[k]));
            }
            return Enlarge(cells, w, h, (int)Math.Round(ground.Width * scale), (int)Math.Round(ground.Height * scale), scale);
        }

        static void Shrink(BitmapSource picture, Rect place, int w, int h, float[][] cells, double saturation)
        {
            int left = (int)Math.Round(place.X / Cell), top = (int)Math.Round(place.Y / Cell);
            double kx = Math.Max(1, place.Width / Cell) / picture.PixelWidth, ky = Math.Max(1, place.Height / Cell) / picture.PixelHeight;
            BitmapSource small = new FormatConvertedBitmap(new TransformedBitmap(picture, new ScaleTransform(kx, ky)), PixelFormats.Bgr32, null, 0);
            byte[] pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
            small.CopyPixels(pixels, small.PixelWidth * 4, 0);
            for (int y = 0; y < small.PixelHeight; y++)
                for (int x = 0; x < small.PixelWidth; x++)
                {
                    int column = left + x, row = top + y;
                    if (column < 0 || row < 0 || column >= w || row >= h) continue;
                    int from = (y * small.PixelWidth + x) * 4, to = row * w + column;
                    double b = pixels[from], g = pixels[from + 1], r = pixels[from + 2], l = 0.3 * r + 0.59 * g + 0.11 * b;
                    double weight = 0.06 + Math.Min(1, (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 110);
                    cells[0][to] = (float)(Math.Max(0, Math.Min(255, l + (r - l) * saturation)) * weight);
                    cells[1][to] = (float)(Math.Max(0, Math.Min(255, l + (g - l) * saturation)) * weight);
                    cells[2][to] = (float)(Math.Max(0, Math.Min(255, l + (b - l) * saturation)) * weight);
                    cells[3][to] = (float)weight;
                    cells[4][to] = 1;
                }
        }

        /// <summary>White windows on white would throw a muddy grey: they get a cool light, and weak colours become clear ones.</summary>
        static void GiveColor(double[] c)
        {
            const double least = 52;
            double l = 0.3 * c[0] + 0.59 * c[1] + 0.11 * c[2];
            double known = Math.Max(0, Math.Min(1, (Spread(c) - 10) / 26));
            c[0] = Motion.Between(l - 20, c[0], known);
            c[1] = Motion.Between(l - 3, c[1], known);
            c[2] = Motion.Between(l + 32, c[2], known);
            double k = Math.Min(3, Math.Max(1, least / Math.Max(1, Spread(c))));
            for (int i = 0; i < 3; i++) c[i] = Math.Max(0, l + (c[i] - l) * k);
        }

        static double Spread(double[] c)
        {
            return Math.Max(c[0], Math.Max(c[1], c[2])) - Math.Min(c[0], Math.Min(c[1], c[2]));
        }

        static double Luminance(double[] c)
        {
            return 0.2126 * Math.Pow(c[0] / 255, 2.2) + 0.7152 * Math.Pow(c[1] / 255, 2.2) + 0.0722 * Math.Pow(c[2] / 255, 2.2);
        }

        /// <summary>Light letters stand on it.</summary>
        static void Dim(double[] c, double most)
        {
            double l = Luminance(c);
            if (l <= most) return;
            double k = Math.Pow(most / l, 1 / 2.2);
            for (int i = 0; i < 3; i++) c[i] *= k;
        }

        /// <summary>Dark letters stand on it: as much white comes into the colour as they need.</summary>
        static void Lift(double[] c, double least)
        {
            for (int i = 0; i < 3; i++) c[i] = Math.Max(0, Math.Min(255, c[i]));
            double l = Luminance(c);
            if (l >= least) return;
            double white = (least - l) / (1 - l);
            for (int i = 0; i < 3; i++) c[i] = 255 * Math.Pow(Math.Pow(c[i] / 255, 2.2) * (1 - white) + white, 1 / 2.2);
        }

        /// <summary>Three times the mean of 2 r + 1 cells in both directions: hardly to be told from a true blur.</summary>
        static float[] Blur(float[] cells, int w, int h, int r)
        {
            for (int i = 0; i < 3; i++) cells = Mean(Mean(cells, 1, w, w, h, r), w, h, 1, w, r);
            return cells;
        }

        static float[] Mean(float[] cells, int step, int length, int next, int rows, int r)
        {
            float[] result = new float[cells.Length];
            for (int row = 0; row < rows; row++)
            {
                int start = row * next;
                double sum = 0;
                for (int i = 0; i <= r && i < length; i++) sum += cells[start + i * step];
                for (int i = 0; i < length; i++)
                {
                    result[start + i * step] = (float)(sum / (2 * r + 1));
                    if (i + r + 1 < length) sum += cells[start + (i + r + 1) * step];
                    if (i - r >= 0) sum -= cells[start + (i - r) * step];
                }
            }
            return result;
        }

        /// <summary>As large as the window. Dark colours have few steps: a little noise hides them.</summary>
        static BitmapSource Enlarge(float[][] cells, int w, int h, int width, int height, double scale)
        {
            int[] pixels = new int[width * height];
            int[] column = new int[width];
            float[] part = new float[width];
            for (int x = 0; x < width; x++)
            {
                double at = Math.Max(0, Math.Min(w - 1.001, (x + 0.5) / (scale * Cell) - 0.5));
                column[x] = (int)at;
                part[x] = (float)(at - (int)at);
            }
            float[] line = new float[w * 3];
            uint noise = 2463534242;
            for (int y = 0; y < height; y++)
            {
                double at = Math.Max(0, Math.Min(h - 1.001, (y + 0.5) / (scale * Cell) - 0.5));
                int row = (int)at * w;
                float down = (float)(at - (int)at);
                for (int x = 0; x < w; x++)
                    for (int k = 0; k < 3; k++) line[x * 3 + k] = cells[k][row + x] * (1 - down) + cells[k][row + w + x] * down;
                for (int x = 0; x < width; x++)
                {
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    int i = column[x] * 3;
                    float f = part[x], e = 1 - f;
                    int r = (int)(line[i] * e + line[i + 3] * f + (noise & 1023) / 1024f);
                    int g = (int)(line[i + 1] * e + line[i + 4] * f + (noise >> 10 & 1023) / 1024f);
                    int b = (int)(line[i + 2] * e + line[i + 5] * f + (noise >> 20 & 1023) / 1024f);
                    pixels[y * width + x] = Math.Min(255, r) << 16 | Math.Min(255, g) << 8 | Math.Min(255, b);
                }
            }
            BitmapSource result = BitmapSource.Create(width, height, 96 * scale, 96 * scale, PixelFormats.Bgr32, null, pixels, width * 4);
            result.Freeze();
            return result;
        }
    }

    /// <summary>The ground of a window with the light of a picture on it. A new light slowly takes the place of the old one.</summary>
    sealed class LitGround : Grid
    {
        Image light;
        bool hasShone;
        int last;

        public LitGround()
        {
            IsHitTestVisible = false;
        }

        /// <param name="picture">Frozen; null = no light</param>
        /// <param name="place">Where it is on this ground</param>
        public async void Take(BitmapSource picture, Rect place)
        {
            int mine = ++last;
            // Whoever needs strong contrasts gets a plain ground.
            if (picture == null || SystemParameters.HighContrast)
            {
                Put(null);
                return;
            }
            Size size = new Size(ActualWidth, ActualHeight);
            if (size.Width < 1 || size.Height < 1) return;
            bool isLight = Theme.IsLight;
            Matrix toPixels = PresentationSource.FromVisual(this) == null ? Matrix.Identity : PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
            BitmapSource b = await Task.Run(delegate { return Glow.Of(picture, place, size, toPixels.M11, isLight); });
            if (mine == last) Put(b);
        }

        void Put(BitmapSource source)
        {
            Image old = light;
            light = null;
            if (source == null)
            {
                // Also one that is still there from before: a movement that another one replaces does not always say that it is over.
                UIElement[] all = new UIElement[Children.Count];
                Children.CopyTo(all, 0);
                foreach (UIElement e in all) PutOut(e);
                return;
            }
            light = new Image { Source = source, Stretch = Stretch.Fill };
            Children.Add(light);
            // The first one is simply there. An old one stays below the new one until that covers it.
            if (hasShone) Motion.From(light, OpacityProperty, 0, 0.4, delegate { if (old != null) Children.Remove(old); });
            hasShone = true;
        }

        void PutOut(UIElement one)
        {
            Motion.To(one, OpacityProperty, 0, 0.4, delegate { Children.Remove(one); });
        }
    }
}
