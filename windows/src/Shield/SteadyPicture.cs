using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kadraj.Shield
{
    /// <summary>
    /// The pictures of a film as the screen has shown them. Compressing moves every point a little, in each picture in another
    /// way: nothing stays the same, and nothing is found again after it was scrolled. Here a strip of points gets back those
    /// that it had when it was seen first, there or where it has been scrolled from, as long as nobody could read anything
    /// else in the new ones. For one thread, picture by picture.
    /// </summary>
    sealed unsafe class SteadyPicture
    {
        const int Side = TileMap.Side;
        /// <summary>By how much the brightness of a point may be off (of 219). Letters as soft as that cannot be read.</summary>
        const int Tolerance = 12;
        /// <summary>Points that differ by no more than this are plain ground.</summary>
        const int Even = 6;
        /// <summary>Fewer strips than this are a caret or a mouse. Nothing was scrolled.</summary>
        const int Fewest = 24;

        int width, height, columns;
        /// <summary>As they came: this one and the one before it</summary>
        byte[] raw, rawBefore;
        /// <summary>As they are given back</summary>
        byte[] now, before;
        /// <summary>For each strip: it is not the same as in the picture before.</summary>
        bool[] isOpen;
        bool hasBefore;
        TileMap map, mapBefore, spare;
        readonly TileMap.Index index = new TileMap.Index();

        /// <summary>For the brightness of the next picture, row by row</summary>
        public byte[] Room(int width, int height)
        {
            if (raw == null || width != this.width || height != this.height)
            {
                this.width = width;
                this.height = height;
                columns = (width + Side - 1) / Side;
                raw = new byte[width * height];
                rawBefore = new byte[width * height];
                now = new byte[width * height];
                before = new byte[width * height];
                isOpen = new bool[columns * height];
                hasBefore = false;
                map = mapBefore = spare = null;
            }
            return raw;
        }

        /// <summary>Takes what is in the room. The result stays the same until the next one.</summary>
        public byte[] Next()
        {
            int open = 0;
            const int band = 64;
            Parallel.For(0, (height + band - 1) / band, n => Interlocked.Add(ref open, Compare(n * band, Math.Min(height, (n + 1) * band))));
            if (hasBefore && open >= Fewest)
            {
                if (mapBefore == null) mapBefore = Of(rawBefore);
                map = Of(raw);
                index.Fill(mapBefore);
                int[] moves = map.Moves(mapBefore, null, index);
                if (moves.Length > 0) Parallel.For(0, (height + band - 1) / band, n => Follow(n * band, Math.Min(height, (n + 1) * band), moves));
            }
            else map = null;
            hasBefore = true;
            if (spare == null) spare = mapBefore;
            mapBefore = map;
            map = null;
            byte[] result = now;
            now = before;
            before = result;
            byte[] r = rawBefore;
            rawBefore = raw;
            raw = r;
            return result;
        }

        TileMap Of(byte[] light)
        {
            fixed (byte* p = light) return TileMap.Of(p, width, width, height, null, null, ref spare);
        }

        /// <summary>What is where it was. Returns how many strips are not, and have something in them.</summary>
        int Compare(int top, int bottom)
        {
            int open = 0;
            fixed (byte* news = raw, old = before, to = now)
                for (int y = top; y < bottom; y++)
                    for (int c = 0; c < columns; c++)
                    {
                        long at = (long)y * width + c * Side;
                        int count = Math.Min(Side, width - c * Side);
                        bool isSame = hasBefore && IsNear(news + at, old + at, count);
                        isOpen[y * columns + c] = !isSame;
                        if (isSame) Copy(old + at, to + at, count);
                        else if (IsEven(news + at, to + at, count)) isOpen[y * columns + c] = false;
                        else
                        {
                            Copy(news + at, to + at, count);
                            open++;
                        }
                    }
            return open;
        }

        /// <summary>What was somewhere else</summary>
        /// <param name="moves">See TileMap.Moves</param>
        void Follow(int top, int bottom, int[] moves)
        {
            fixed (byte* news = raw, old = before, to = now)
                for (int y = top; y < bottom; y++)
                    for (int c = 0; c < columns; c++)
                    {
                        if (!isOpen[y * columns + c]) continue;
                        long at = (long)y * width + c * Side;
                        int count = Math.Min(Side, width - c * Side);
                        foreach (int lower in moves)
                        {
                            if (y + lower < 0 || y + lower >= height) continue;
                            byte* from = old + at + (long)lower * width;
                            if (!IsNear(news + at, from, count)) continue;
                            Copy(from, to + at, count);
                            break;
                        }
                    }
        }

        static bool IsNear(byte* a, byte* b, int count)
        {
            // Four points at once, each with room for a sign: that is set if one is brighter than the other by more than the tolerance.
            const ulong low = 0x00FF00FF00FF00FF, sign = 0x8000800080008000, less = 0x0001000100010001 * (0x8000 - Tolerance - 1);
            int i = 0;
            for (; i + 8 <= count; i += 8)
            {
                ulong x = *(ulong*)(a + i), y = *(ulong*)(b + i);
                if (x == y) continue;
                ulong x0 = x & low, y0 = y & low, x1 = x >> 8 & low, y1 = y >> 8 & low;
                if (((x0 + less - y0 | y0 + less - x0 | x1 + less - y1 | y1 + less - x1) & sign) != 0) return false;
            }
            for (; i < count; i++) if (Math.Abs(a[i] - b[i]) > Tolerance) return false;
            return true;
        }

        /// <summary>Plain ground, and then it is written down as such.</summary>
        static bool IsEven(byte* p, byte* to, int count)
        {
            int least = 255, most = 0;
            for (int i = 0; i < count; i++)
            {
                int v = p[i];
                if (v < least) least = v;
                if (v > most) most = v;
                if (most - least > Even) return false;
            }
            byte middle = (byte)((least + most) / 2);
            for (int i = 0; i < count; i++) to[i] = middle;
            return true;
        }

        static void Copy(byte* from, byte* to, int count)
        {
            int i = 0;
            for (; i + 8 <= count; i += 8) *(ulong*)(to + i) = *(ulong*)(from + i);
            for (; i < count; i++) to[i] = from[i];
        }
    }
}
