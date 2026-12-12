using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Kadraj.Media
{
    /// <summary>
    /// Writes animated GIFs that loop forever. Every frame gets the 255 colours that suit it best; what did not change
    /// since the frame before is left transparent, which makes screen recordings a lot smaller.
    /// </summary>
    sealed class GifWriter : IDisposable
    {
        const int Transparent = 255, Colors = 255;
        /// <summary>Colours are counted in cells of 5 bits for each of red, green and blue.</summary>
        const int Cells = 1 << 15;

        readonly Stream output;
        readonly int width, height;
        /// <summary>The colours from which every visible pixel was made (BGRA).</summary>
        readonly byte[] shown;
        readonly byte[] indices;
        readonly byte[] palette = new byte[Colors * 3];
        readonly int[] count = new int[Cells], red = new int[Cells], green = new int[Cells], blue = new int[Cells];
        readonly short[] nearest = new short[Cells * 8];
        int frames;

        public GifWriter(string path, int width, int height)
        {
            this.width = width;
            this.height = height;
            shown = new byte[width * height * 4];
            indices = new byte[width * height];
            output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            Text("GIF89a");
            Short(width);
            Short(height);
            output.Write(new byte[] { 0x70, 0, 0 }, 0, 3);   // no common palette
            output.Write(new byte[] { 0x21, 0xFF, 0x0B }, 0, 3);
            Text("NETSCAPE2.0");
            output.Write(new byte[] { 3, 1, 0, 0, 0 }, 0, 5);
        }

        /// <param name="bgra">Rows without gaps</param>
        /// <param name="delay">Hundredths of a second</param>
        public void Write(byte[] bgra, int delay)
        {
            // Only the rectangle that changed goes into the file.
            int top = 0, bottom = height - 1, left = width, right = -1;
            if (frames > 0)
            {
                while (top <= bottom && SameRow(bgra, top)) top++;
                while (bottom > top && SameRow(bgra, bottom)) bottom--;
                for (int y = top; y <= bottom; y++)
                {
                    int row = y * width;
                    for (int x = 0; x < left; x++) if (Differs(bgra, row + x)) { left = x; break; }
                    for (int x = width - 1; x > right; x--) if (Differs(bgra, row + x)) { right = x; break; }
                }
                if (right < left) left = right = top = bottom = 0;   // nothing new: one transparent pixel carries the time
            }
            else
            {
                left = 0;
                right = width - 1;
            }
            MakePalette(bgra, left, top, right, bottom);
            Paint(bgra, left, top, right, bottom);
            int w = right - left + 1, h = bottom - top + 1;
            output.Write(new byte[] { 0x21, 0xF9, 4, 4 | 1, (byte)delay, (byte)(delay >> 8), Transparent, 0 }, 0, 8);   // stays; next one draws over it
            output.WriteByte(0x2C);
            Short(left);
            Short(top);
            Short(w);
            Short(h);
            output.WriteByte(0x87);
            output.Write(palette, 0, palette.Length);
            output.Write(new byte[3], 0, 3);
            Compress(left, top, w, h);
            frames++;
        }

        public void Finish()
        {
            output.WriteByte(0x3B);
            output.Flush();
            output.Dispose();
        }

        public void Dispose()
        {
            output.Dispose();
        }

        void Text(string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            output.Write(b, 0, b.Length);
        }

        void Short(int v)
        {
            output.WriteByte((byte)v);
            output.WriteByte((byte)(v >> 8));
        }

        // ------------------------------------------------------------------ What changed

        /// <summary>Differences that nobody sees do not count: they come from the compression of the recording.</summary>
        bool Differs(byte[] p, int pixel)
        {
            int i = pixel * 4;
            int b = p[i] - shown[i], g = p[i + 1] - shown[i + 1], r = p[i + 2] - shown[i + 2];
            return 2 * r * r + 4 * g * g + b * b > 60;
        }

        bool SameRow(byte[] p, int y)
        {
            for (int i = y * width, end = i + width; i < end; i++) if (Differs(p, i)) return false;
            return true;
        }

        // ------------------------------------------------------------------ Palette (median cut)

        struct Cube
        {
            public int From, To;
            public long Count;
            public double Spread;
            public int Axis;
        }

        void MakePalette(byte[] p, int left, int top, int right, int bottom)
        {
            Array.Clear(count, 0, Cells);
            Array.Clear(red, 0, Cells);
            Array.Clear(green, 0, Cells);
            Array.Clear(blue, 0, Cells);
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    if (frames > 0 && !Differs(p, y * width + x)) continue;
                    int i = (y * width + x) * 4, cell = (p[i + 2] >> 3) << 10 | (p[i + 1] >> 3) << 5 | p[i] >> 3;
                    count[cell]++;
                    red[cell] += p[i + 2];
                    green[cell] += p[i + 1];
                    blue[cell] += p[i];
                }
            }
            int used = 0;
            int[] cells = new int[Cells];
            for (int c = 0; c < Cells; c++) if (count[c] > 0) cells[used++] = c;

            Cube[] cubes = new Cube[Colors];
            int cubeCount = 0;
            if (used > 0)
            {
                cubes[0] = Measure(cells, 0, used);
                cubeCount = 1;
            }
            while (cubeCount < Colors)
            {
                int widest = -1;
                for (int i = 0; i < cubeCount; i++) if (cubes[i].Spread > 0 && (widest < 0 || cubes[i].Spread > cubes[widest].Spread)) widest = i;
                if (widest < 0) break;
                Cube c = cubes[widest];
                int[] values = red, counts = count;
                if (c.Axis == 1) values = green;
                if (c.Axis == 2) values = blue;
                double[] keys = new double[c.To - c.From];
                for (int i = 0; i < keys.Length; i++) keys[i] = (double)values[cells[c.From + i]] / counts[cells[c.From + i]];
                SortRange(keys, cells, c.From);
                // Where the spread on both sides together is smallest: keeps rare but very different colours.
                int cut = BestCut(keys, cells, c.From);
                cubes[widest] = Measure(cells, c.From, c.From + cut);
                cubes[cubeCount++] = Measure(cells, c.From + cut, c.To);
            }
            Array.Clear(palette, 0, palette.Length);
            for (int i = 0; i < cubeCount; i++)
            {
                long n = 0, r = 0, g = 0, b = 0;
                for (int k = cubes[i].From; k < cubes[i].To; k++)
                {
                    n += count[cells[k]];
                    r += red[cells[k]];
                    g += green[cells[k]];
                    b += blue[cells[k]];
                }
                palette[i * 3] = (byte)((r + n / 2) / n);
                palette[i * 3 + 1] = (byte)((g + n / 2) / n);
                palette[i * 3 + 2] = (byte)((b + n / 2) / n);
            }
            paletteSize = Math.Max(1, cubeCount);
            for (int i = 0; i < nearest.Length; i++) nearest[i] = -1;
        }

        int paletteSize;

        static void SortRange(double[] keys, int[] cells, int from)
        {
            int[] part = new int[keys.Length];
            Array.Copy(cells, from, part, 0, part.Length);
            Array.Sort(keys, part);
            Array.Copy(part, 0, cells, from, part.Length);
        }

        int BestCut(double[] keys, int[] cells, int from)
        {
            double total = 0, sum = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                total += count[cells[from + i]];
                sum += keys[i] * count[cells[from + i]];
            }
            double n = 0, s = 0, best = double.NegativeInfinity;
            int cut = 1;
            for (int i = 0; i + 1 < keys.Length; i++)
            {
                n += count[cells[from + i]];
                s += keys[i] * count[cells[from + i]];
                double rest = total - n, gain = s * s / n + (sum - s) * (sum - s) / rest;
                if (gain <= best) continue;
                best = gain;
                cut = i + 1;
            }
            return cut;
        }

        Cube Measure(int[] cells, int from, int to)
        {
            Cube c = new Cube();
            c.From = from;
            c.To = to;
            double n = 0, r = 0, g = 0, b = 0, rr = 0, gg = 0, bb = 0;
            for (int i = from; i < to; i++)
            {
                int cell = cells[i];
                double k = count[cell], x = red[cell] / k, y = green[cell] / k, z = blue[cell] / k;
                n += k;
                r += k * x;
                g += k * y;
                b += k * z;
                rr += k * x * x;
                gg += k * y * y;
                bb += k * z * z;
            }
            c.Count = (long)n;
            if (to - from < 2) return c;
            // The eye sees green best and blue worst.
            double vr = 2 * (rr - r * r / n), vg = 4 * (gg - g * g / n), vb = bb - b * b / n;
            c.Axis = vr >= vg && vr >= vb ? 0 : vg >= vb ? 1 : 2;
            c.Spread = Math.Max(1e-9, Math.Max(vr, Math.Max(vg, vb)));
            return c;
        }

        // ------------------------------------------------------------------ Picture

        static readonly int[] Bayer =
        {
            0, 32, 8, 40, 2, 34, 10, 42, 48, 16, 56, 24, 50, 18, 58, 26, 12, 44, 4, 36, 14, 46, 6, 38, 60, 28, 52, 20, 62, 30, 54, 22,
            3, 35, 11, 43, 1, 33, 9, 41, 51, 19, 59, 27, 49, 17, 57, 25, 15, 47, 7, 39, 13, 45, 5, 37, 63, 31, 55, 23, 61, 29, 53, 21
        };

        /// <summary>
        /// Chooses a palette colour for every pixel. A fixed dither pattern hides the steps; unlike scattered errors it
        /// stands still while the picture does not change.
        /// </summary>
        void Paint(byte[] p, int left, int top, int right, int bottom)
        {
            bool all = frames == 0;
            Parallel.For(top, bottom + 1, delegate(int y)
            {
                for (int x = left; x <= right; x++)
                {
                    int pixel = y * width + x, i = pixel * 4;
                    if (!all && !Differs(p, pixel))
                    {
                        indices[pixel] = Transparent;
                        continue;
                    }
                    int d = Bayer[(y & 7) << 3 | x & 7] * 10 / 64 - 5;
                    int r = Clamp(p[i + 2] + d), g = Clamp(p[i + 1] + d), b = Clamp(p[i] + d);
                    indices[pixel] = (byte)Nearest(r, g, b);
                    shown[i] = p[i];
                    shown[i + 1] = p[i + 1];
                    shown[i + 2] = p[i + 2];
                }
            });
        }

        static int Clamp(int v)
        {
            return v < 0 ? 0 : v > 255 ? 255 : v;
        }

        /// <summary>6 bits of each channel are enough to tell which palette colour is nearest; found ones are kept.</summary>
        int Nearest(int r, int g, int b)
        {
            int key = (r >> 2) << 12 | (g >> 2) << 6 | b >> 2;
            short known = nearest[key];
            if (known >= 0) return known;
            int best = 0, distance = int.MaxValue;
            r = r & ~3 | 2;
            g = g & ~3 | 2;
            b = b & ~3 | 2;
            for (int i = 0; i < paletteSize; i++)
            {
                int dr = palette[i * 3] - r, dg = palette[i * 3 + 1] - g, db = palette[i * 3 + 2] - b, d = 2 * dr * dr + 4 * dg * dg + db * db;
                if (d >= distance) continue;
                distance = d;
                best = i;
            }
            nearest[key] = (short)best;
            return best;
        }

        // ------------------------------------------------------------------ LZW

        readonly uint[] table = new uint[1 << 14];
        readonly byte[] packet = new byte[256];
        int packetLength, bits, bitCount;

        void Compress(int left, int top, int w, int h)
        {
            const int clear = 256, end = 257;
            output.WriteByte(8);
            packetLength = bits = bitCount = 0;
            int size = 9, next = 258, prefix = -1;
            Array.Clear(table, 0, table.Length);
            Code(clear, size);
            for (int y = top; y < top + h; y++)
            {
                for (int x = left; x < left + w; x++)
                {
                    int value = indices[y * width + x];
                    if (prefix < 0)
                    {
                        prefix = value;
                        continue;
                    }
                    // Entry: key (prefix, value) in the upper 20 bits, code in the lower 12.
                    uint key = (uint)(prefix << 8 | value), slot = (key * 40503 >> 4 ^ key) & (uint)table.Length - 1, entry;
                    while ((entry = table[slot]) != 0 && entry >> 12 != key) slot = slot + 1 & (uint)table.Length - 1;
                    if (entry != 0)
                    {
                        prefix = (int)(entry & 0xFFF);
                        continue;
                    }
                    Code(prefix, size);
                    prefix = value;
                    if (next < 4096)
                    {
                        table[slot] = key << 12 | (uint)next;
                        if (next == 1 << size && size < 12) size++;
                        next++;
                        continue;
                    }
                    Code(clear, size);
                    Array.Clear(table, 0, table.Length);
                    size = 9;
                    next = 258;
                }
            }
            Code(prefix, size);
            if (next == 1 << size && size < 12) size++;
            Code(end, size);
            if (bitCount > 0) Byte((byte)bits);
            Flush();
            output.WriteByte(0);
        }

        void Code(int code, int size)
        {
            bits |= code << bitCount;
            bitCount += size;
            while (bitCount >= 8)
            {
                Byte((byte)bits);
                bits >>= 8;
                bitCount -= 8;
            }
        }

        void Byte(byte b)
        {
            packet[packetLength++] = b;
            if (packetLength == 255) Flush();
        }

        void Flush()
        {
            if (packetLength == 0) return;
            output.WriteByte((byte)packetLength);
            output.Write(packet, 0, packetLength);
            packetLength = 0;
        }
    }
}
