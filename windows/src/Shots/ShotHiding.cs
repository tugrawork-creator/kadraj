using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// What takes the place of an area that nobody shall read. A picture stands still and is sharp, so somebody could try out
    /// which text leads to exactly these squares. Therefore only the averages of large pieces are taken from the original, with
    /// several letters in each of them, and even those are moved a little by chance. The finer pattern that makes it look
    /// like what one expects is nothing but chance.
    /// </summary>
    sealed class ShotHiding
    {
        /// <summary>Of 255: how far chance moves the average of a piece, if there is anything to be read in the area</summary>
        const double Slip = 7;
        /// <summary>The strongest pattern, of 255 as well</summary>
        const double Strongest = 38;

        /// <summary>For each area another one, and nowhere written down. The same as long as Kadraj runs: nothing flickers while it is moved, and what one sees is what one gets.</summary>
        static readonly Dictionary<Guid, byte[]> chances = new Dictionary<Guid, byte[]>();

        /// <summary>Whole pixels of the screenshot</summary>
        public readonly RectI Area;
        public readonly MaskKind Kind;
        /// <summary>What is taken from the original: pieces across and down</summary>
        public readonly int Across, Down;
        /// <summary>The pattern: row by row blue, green, red</summary>
        readonly int columns, rows;
        readonly double[] cells;

        /// <summary>Null if nothing of it lies on the picture. Any thread.</summary>
        /// <param name="unit">See ShotEdit.UnitOf</param>
        public static ShotHiding Of(Shot shot, ShotMark mark, double unit)
        {
            Area whole = mark.Area.Outward().Intersect(new Area(0, 0, shot.Width, shot.Height));
            if (whole.IsEmpty) return null;
            return new ShotHiding(shot, new RectI((int)whole.Left, (int)whole.Top, (int)whole.Right, (int)whole.Bottom), mark.Hiding, unit, ChanceOf(mark.Id));
        }

        static byte[] ChanceOf(Guid id)
        {
            lock (chances)
            {
                byte[] bytes;
                if (chances.TryGetValue(id, out bytes)) return bytes;
                bytes = new byte[8192];
                using (RNGCryptoServiceProvider random = new RNGCryptoServiceProvider()) random.GetBytes(bytes);
                return chances[id] = bytes;
            }
        }

        ShotHiding(Shot shot, RectI area, MaskKind kind, double unit, byte[] chance)
        {
            Area = area;
            Kind = kind;
            double shortSide = Math.Min(area.Width, area.Height), piece = Maths.Clamp(shortSide / 3, 48 * unit, 160 * unit), fine = Maths.Clamp(shortSide / 5, 9 * unit, 22 * unit);
            bool isPlain = kind == MaskKind.Cover;
            Across = isPlain ? 1 : Math.Max(1, (int)(area.Width / piece));
            Down = isPlain ? 1 : Math.Max(1, (int)(area.Height / piece));
            columns = isPlain ? 1 : Math.Max(1, (int)Math.Round(area.Width / fine));
            rows = isPlain ? 1 : Math.Max(1, (int)Math.Round(area.Height / fine));

            double spread;
            double[] pieces = Average(shot, out spread);
            // As strong as text of this contrast would leave it. An area in which there is nothing stays plain.
            double pattern = isPlain ? 0 : Math.Min(Strongest, spread * (kind == MaskKind.Blur ? 0.62 : 0.4)), slip = Math.Min(Slip, spread * 0.15);
            int next = 0;
            for (int i = 0; i < pieces.Length; i += 3)
            {
                double moved = Draw(chance, next++) * slip;
                for (int k = 0; k < 3; k++) pieces[i + k] += moved;
            }
            cells = new double[columns * rows * 3];
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                {
                    double moved = Draw(chance, next++) * pattern;
                    for (int k = 0; k < 3; k++) cells[(y * columns + x) * 3 + k] = Maths.Clamp(Between(pieces, (x + 0.5) * Across / columns, (y + 0.5) * Down / rows, k) + moved, 0, 255);
                }
        }

        /// <summary>-1 ... 1</summary>
        static double Draw(byte[] chance, int index)
        {
            return chance[index % chance.Length] / 127.5 - 1;
        }

        /// <summary>The average colour of each piece, and how much light and dark there is in all of them together (standard deviation).</summary>
        unsafe double[] Average(Shot shot, out double spread)
        {
            double[] pieces = new double[Across * Down * 3];
            double[] light = new double[Across * Down], squares = new double[Across * Down];
            Parallel.For(0, Across * Down, delegate(int i)
            {
                int column = i % Across, row = i / Across;
                int left = Area.Left + Part(column, Across, Area.Width), right = Area.Left + Part(column + 1, Across, Area.Width);
                int top = Area.Top + Part(row, Down, Area.Height), bottom = Area.Top + Part(row + 1, Down, Area.Height);
                long b = 0, g = 0, r = 0, l = 0, l2 = 0;
                fixed (byte* first = shot.Pixels)
                    for (int y = top; y < bottom; y++)
                    {
                        byte* p = first + ((long)y * shot.Width + left) * 4;
                        for (int x = left; x < right; x++, p += 4)
                        {
                            b += p[0];
                            g += p[1];
                            r += p[2];
                            int lightness = (p[0] + 5 * p[1] + 2 * p[2]) >> 3;
                            l += lightness;
                            l2 += lightness * lightness;
                        }
                    }
                double count = Math.Max(1, (long)(right - left) * (bottom - top));
                pieces[i * 3] = b / count;
                pieces[i * 3 + 1] = g / count;
                pieces[i * 3 + 2] = r / count;
                light[i] = l;
                squares[i] = l2;
            });
            double all = Math.Max(1, (double)Area.Width * Area.Height), sum = 0, sum2 = 0;
            for (int i = 0; i < light.Length; i++)
            {
                sum += light[i];
                sum2 += squares[i];
            }
            spread = Math.Sqrt(Math.Max(0, sum2 / all - sum / all * (sum / all)));
            return pieces;
        }

        /// <summary>Where the piece with this number begins</summary>
        public static int Part(int index, int count, int length)
        {
            return (int)((long)index * length / count);
        }

        /// <summary>From piece to piece without a step</summary>
        double Between(double[] pieces, double x, double y, int k)
        {
            double fx = x - 0.5, fy = y - 0.5;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            fx -= x0;
            fy -= y0;
            Func<int, int, double> at = (c, r) => pieces[(Math.Max(0, Math.Min(Down - 1, r)) * Across + Math.Max(0, Math.Min(Across - 1, c))) * 3 + k];
            return (at(x0, y0) * (1 - fx) + at(x0 + 1, y0) * fx) * (1 - fy) + (at(x0, y0 + 1) * (1 - fx) + at(x0 + 1, y0 + 1) * fx) * fy;
        }

        // ------------------------------------------------------------------ Drawing

        /// <summary>Replaces the area in a picture of the same size as the one it was made of.</summary>
        public void Apply(byte[] pixels, int width)
        {
            Draw(pixels, width, Area.Left, Area.Top, Area.Width, Area.Height);
        }

        /// <summary>For the eye while the user is still working on it, in the size in which it is shown</summary>
        public BitmapSource Picture(int width, int height)
        {
            byte[] pixels = new byte[width * height * 4];
            Draw(pixels, width, 0, 0, width, height);
            return Pictures.FromPixels(pixels, width, height);
        }

        unsafe void Draw(byte[] pixels, int stride, int left, int top, int width, int height)
        {
            bool isSoft = Kind == MaskKind.Blur;
            Parallel.For(0, height, delegate(int y)
            {
                double[] row = new double[columns * 3];
                Mix(row, (y + 0.5) * rows / height, isSoft);
                double* weights = stackalloc double[4];
                fixed (byte* first = pixels)
                {
                    byte* p = first + ((long)(top + y) * stride + left) * 4;
                    for (int x = 0; x < width; x++, p += 4)
                    {
                        double at = (x + 0.5) * columns / width, b = 0, g = 0, r = 0;
                        if (!isSoft)
                        {
                            int c = Math.Min(columns - 1, (int)at) * 3;
                            b = row[c];
                            g = row[c + 1];
                            r = row[c + 2];
                        }
                        else
                        {
                            int c = Weights(at, weights);
                            for (int i = 0; i < 4; i++)
                            {
                                int from = Math.Max(0, Math.Min(columns - 1, c + i)) * 3;
                                b += row[from] * weights[i];
                                g += row[from + 1] * weights[i];
                                r += row[from + 2] * weights[i];
                            }
                        }
                        p[0] = (byte)(b + 0.5);
                        p[1] = (byte)(g + 0.5);
                        p[2] = (byte)(r + 0.5);
                        p[3] = 255;
                    }
                }
            });
        }

        /// <summary>The cells for one row of pixels, "at" cells below the upper edge</summary>
        unsafe void Mix(double[] row, double at, bool isSoft)
        {
            double* weights = stackalloc double[4];
            int first = isSoft ? Weights(at, weights) : Math.Min(rows - 1, (int)at);
            for (int i = 0; i < row.Length; i++)
            {
                if (!isSoft)
                {
                    row[i] = cells[first * row.Length + i];
                    continue;
                }
                double sum = 0;
                for (int k = 0; k < 4; k++) sum += cells[Math.Max(0, Math.Min(rows - 1, first + k)) * row.Length + i] * weights[k];
                row[i] = sum;
            }
        }

        /// <summary>A cubic B-spline, as the renderer of the videos has it: soft, without the grid.</summary>
        /// <returns>The first of the four cells that these weights are for</returns>
        static unsafe int Weights(double at, double* weights)
        {
            double first = Math.Floor(at - 0.5), f = at - 0.5 - first, g = 1 - f;
            weights[0] = g * g * g / 6;
            weights[1] = (4 - 3 * f * f * (2 - f)) / 6;
            weights[2] = (4 - 3 * g * g * (2 - g)) / 6;
            weights[3] = f * f * f / 6;
            return (int)first - 1;
        }
    }
}
