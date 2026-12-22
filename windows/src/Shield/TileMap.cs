using System;
using System.Collections.Generic;

namespace Kadraj.Shield
{
    /// <summary>
    /// What a picture looks like, tile by tile: a number for each that is another one as soon as one of its points is, and
    /// whether there may be something to read. The same for every row of points in it, so that what was scrolled up or down is
    /// found again. Tells what has changed between two moments without keeping the pictures.
    /// </summary>
    sealed unsafe class TileMap
    {
        /// <summary>Points of a tile in a row</summary>
        public const int Side = 32;
        /// <summary>So many ways at most things can have gone at the same time, and so many rows of points have to say so.</summary>
        const int MostMoves = 4, Enough = 8;
        const ulong Prime = 0x9E3779B97F4A7C15;
        static readonly int[] none = new int[0];

        public readonly int Width, Height, Columns, Rows;
        public readonly ulong[] Marks;
        /// <summary>Strokes on plain ground</summary>
        public readonly bool[] HasInk;
        /// <summary>For each row of points, and in it for each column of tiles. 0: all of these points are the same.</summary>
        public readonly uint[] Strips;
        volatile Index index;

        TileMap(int width, int height)
        {
            Width = width;
            Height = height;
            Columns = (width + Side - 1) / Side;
            Rows = (height + Side - 1) / Side;
            Marks = new ulong[Columns * Rows];
            HasInk = new bool[Columns * Rows];
            Strips = new uint[Columns * height];
        }

        /// <param name="light">The brightness, row by row</param>
        /// <param name="isLeftOut">Tiles that nobody looks at: they always count as the same. May be null</param>
        /// <param name="before">The one before: what has not changed is not judged again. May be null</param>
        /// <param name="spare">One that nobody uses, or null; it is used, or kept for the next time.</param>
        /// <returns>The one before if nothing has changed</returns>
        public static TileMap Of(byte* light, int pitch, int width, int height, bool[] isLeftOut, TileMap before, ref TileMap spare)
        {
            if (spare == null || spare.Width != width || spare.Height != height) spare = new TileMap(width, height);
            TileMap map = spare;
            int columns = map.Columns, full = width / Side;
            Array.Clear(map.Marks, 0, map.Marks.Length);
            fixed (ulong* marks = map.Marks)
            fixed (uint* strips = map.Strips)
                for (int y = 0; y < height; y++)
                {
                    byte* row = light + (long)y * pitch;
                    ulong* mark = marks + y / Side * columns;
                    uint* strip = strips + (long)y * columns;
                    for (int c = 0; c < columns; c++)
                    {
                        ulong* p = (ulong*)(row + c * Side);
                        ulong h;
                        if (c < full)
                        {
                            h = p[0];
                            if (h == p[1] && h == p[2] && h == p[3] && h == (h << 8 | h >> 56)) strip[c] = 0;
                            else
                            {
                                // Each step can be undone: two strips that differ in one of the four only never get the same number.
                                h *= Prime;
                                h = (h ^ h >> 29 ^ p[1]) * Prime;
                                h = (h ^ h >> 29 ^ p[2]) * Prime;
                                h = (h ^ h >> 29 ^ p[3]) * Prime;
                                h ^= h >> 32;
                                strip[c] = Math.Max(1, (uint)h);
                            }
                        }
                        else strip[c] = Narrow(row + c * Side, width - c * Side, out h);
                        h = (mark[c] ^ h) * Prime;
                        mark[c] = h ^ h >> 32;
                    }
                }
            bool isSame = before != null && before.IsAsLargeAs(map), isAll = isSame;
            for (int i = 0; i < map.Marks.Length; i++)
            {
                if (isLeftOut != null && isLeftOut[i])
                {
                    map.Marks[i] = 0;
                    for (int y = i / columns * Side, end = Math.Min(height, y + Side); y < end; y++) map.Strips[y * columns + i % columns] = 0;
                }
                if (isSame && before.Marks[i] == map.Marks[i]) map.HasInk[i] = before.HasInk[i];
                else
                {
                    isAll = false;
                    map.HasInk[i] = map.Marks[i] != 0 && LooksWritten(light, pitch, i % columns * Side, i / columns * Side, Math.Min(width, i % columns * Side + Side), Math.Min(height, i / columns * Side + Side));
                }
            }
            if (isAll) return before;
            spare = null;
            return map;
        }

        /// <summary>The last column, if it is not as wide as the others</summary>
        static uint Narrow(byte* p, int count, out ulong h)
        {
            bool isPlain = true;
            h = p[0];
            for (int x = 1; x < count; x++)
            {
                if (p[x] != p[0]) isPlain = false;
                h = (h ^ h >> 29 ^ p[x]) * Prime;
            }
            h ^= h >> 32;
            return isPlain ? 0 : Math.Max(1, (uint)h);
        }

        /// <summary>Much of it has the same brightness, and some of it a wholly different one.</summary>
        static bool LooksWritten(byte* light, int pitch, int left, int top, int right, int bottom)
        {
            const int levels = 32;
            int* counts = stackalloc int[levels];
            for (int i = 0; i < levels; i++) counts[i] = 0;
            int all = 0;
            for (int y = top; y < bottom; y += 2)
            {
                byte* row = light + (long)y * pitch;
                for (int x = left; x < right; x += 2, all++) counts[row[x] >> 3]++;
            }
            int ground = 0, near = 0, ink = 0;
            for (int i = 1; i < levels; i++) if (counts[i] > counts[ground]) ground = i;
            for (int i = 0; i < levels; i++)
                if (Math.Abs(i - ground) <= 1) near += counts[i];
                else if (Math.Abs(i - ground) >= 5) ink += counts[i];
            return near * 10 >= all * 4 && ink >= 3;
        }

        public bool IsAsLargeAs(TileMap other)
        {
            return other != null && other.Width == Width && other.Height == Height;
        }

        // ------------------------------------------------------------------ What has moved

        /// <summary>Which strip of a column stands where in a picture. For one after the other.</summary>
        public sealed class Index
        {
            uint[] keys = new uint[0];
            /// <summary>The row + 1. -1: in several places, 0: nothing is kept here.</summary>
            int[] rows = new int[0];
            int size;

            public void Fill(TileMap map)
            {
                int count = 0;
                foreach (uint s in map.Strips) if (s != 0) count++;
                for (size = 1024; size < 2 * count;) size *= 2;
                if (rows.Length < size)
                {
                    keys = new uint[size];
                    rows = new int[size];
                }
                else Array.Clear(rows, 0, size);
                for (int y = 0, at = 0; y < map.Height; y++)
                    for (int c = 0; c < map.Columns; c++, at++)
                    {
                        if (map.Strips[at] == 0) continue;
                        uint key = Key(map.Strips[at], c);
                        int i = Slot(key, size);
                        while (rows[i] != 0 && keys[i] != key) i = i + 1 & size - 1;
                        rows[i] = rows[i] == 0 ? y + 1 : -1;
                        keys[i] = key;
                    }
            }

            /// <summary>The row in which this strip stands. Less than 0: in none, or in several.</summary>
            public int Find(uint strip, int column)
            {
                uint key = Key(strip, column);
                int i = Slot(key, size);
                while (rows[i] != 0 && keys[i] != key) i = i + 1 & size - 1;
                return rows[i] - 1;
            }

            static uint Key(uint strip, int column)
            {
                return strip ^ (uint)column * 0x9E3779B1;
            }

            static int Slot(uint key, int size)
            {
                return (int)(key * 0x85EBCA6B >> 8) & size - 1;
            }
        }

        /// <summary>From now on others can look for their strips in this one (Moves). Takes a moment.</summary>
        public void Prepare()
        {
            if (index != null) return;
            Index x = new Index();
            x.Fill(this);
            index = x;
        }

        /// <summary>
        /// By how many rows of points things stand lower in another picture than in this one (above: less than 0), what most of
        /// it says first. What stayed where it was does not count.
        /// </summary>
        /// <param name="then">Has to be prepared, unless "by" is given.</param>
        /// <param name="isFilm">Tiles that are not asked; may be null</param>
        /// <param name="by">Filled with the other picture</param>
        /// <param name="share">What has fewer votes than this part of the first one has does not count.</param>
        public int[] Moves(TileMap then, bool[] isFilm, Index by = null, double share = 0)
        {
            if (then == null || then == this || !IsAsLargeAs(then)) return none;
            if (by == null) by = then.index;
            if (by == null) return none;
            int[] votes = null;
            for (int i = 0; i < Marks.Length; i++)
            {
                if (Marks[i] == then.Marks[i] || !HasInk[i] || isFilm != null && isFilm[i]) continue;
                int c = i % Columns;
                for (int y = i / Columns * Side, end = Math.Min(Height, y + Side); y < end; y++)
                {
                    uint v = Strips[y * Columns + c];
                    if (v == 0) continue;
                    int other = by.Find(v, c);
                    if (other < 0 || other == y) continue;
                    if (votes == null) votes = new int[2 * Height];
                    votes[other - y + Height]++;
                }
            }
            if (votes == null) return none;
            List<int> best = new List<int>();
            double least = Enough;
            while (best.Count < MostMoves)
            {
                int most = 0;
                for (int i = 1; i < votes.Length; i++) if (votes[i] > votes[most]) most = i;
                if (votes[most] < least) break;
                if (best.Count == 0) least = Math.Max(least, votes[most] * share);
                best.Add(most - Height);
                votes[most] = 0;
            }
            return best.Count == 0 ? none : best.ToArray();
        }

        /// <summary>So many tiles with something written in them, at least, are other ones than in another picture.</summary>
        public bool DiffersIn(int count, TileMap then)
        {
            for (int i = 0; i < Marks.Length && count > 0; i++) if (HasInk[i] && Marks[i] != then.Marks[i]) count--;
            return count <= 0;
        }

        /// <summary>So many rows of a tile may be other ones without that anything can be read there: a line, a caret.</summary>
        const int Few = 3;

        /// <summary>How many rows of a tile are neither in this other picture nor empty. "isIn" gets those that are, one bit for each.</summary>
        public void FindIn(TileMap then, int[] moves, int tile, ref uint isIn)
        {
            int c = tile % Columns, top = tile / Columns * Side;
            for (int n = 0; n < Side && top + n < Height; n++)
            {
                if ((isIn & 1u << n) != 0) continue;
                int y = top + n;
                uint v = Strips[y * Columns + c];
                bool isThere = v == 0 || then.Strips[y * Columns + c] == v;
                for (int m = 0; m < moves.Length && !isThere; m++)
                {
                    int at = y + moves[m];
                    isThere = at >= 0 && at < Height && then.Strips[at * Columns + c] == v;
                }
                if (isThere) isIn |= 1u << n;
            }
        }

        /// <summary>Whether that is all of the tile, but for a few rows.</summary>
        public bool IsAll(int tile, uint isIn)
        {
            int rows = Math.Min(Side, Height - tile / Columns * Side), others = 0;
            for (int n = 0; n < rows; n++) if ((isIn & 1u << n) == 0) others++;
            return others <= Few;
        }

        /// <summary>In how many columns of tiles something of another picture is seen in this one, and in how many it could be.</summary>
        /// <param name="left">Where it stands in the other one: points</param>
        /// <param name="lower">So much lower than here (Moves)</param>
        public void Find(TileMap then, int left, int top, int right, int bottom, int lower, out int seen, out int all)
        {
            seen = all = 0;
            for (int c = left / Side; c * Side < right; c++)
            {
                int same = 0, any = 0;
                for (int y = top; y < bottom; y++)
                {
                    uint v = then.Strips[y * Columns + c];
                    if (v == 0) continue;
                    any++;
                    int here = y - lower;
                    if (here >= 0 && here < Height && Strips[here * Columns + c] == v) same++;
                }
                if (any == 0) continue;
                all++;
                if (same >= Math.Min(any, Few)) seen++;
            }
        }
    }
}
