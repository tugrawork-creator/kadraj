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
        /// <summary>For each row of points, and in it for each column of tiles. Up to Plain: all of these points are the same, this one tells which. 0: nobody looks at it.</summary>
        public readonly uint[] Strips;
        const uint Plain = 256;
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
                            if (h == p[1] && h == p[2] && h == p[3] && h == (h << 8 | h >> 56)) strip[c] = 1 + (uint)(h & 255);
                            else
                            {
                                // Each step can be undone: two strips that differ in one of the four only never get the same number.
                                h *= Prime;
                                h = (h ^ h >> 29 ^ p[1]) * Prime;
                                h = (h ^ h >> 29 ^ p[2]) * Prime;
                                h = (h ^ h >> 29 ^ p[3]) * Prime;
                                h ^= h >> 32;
                                strip[c] = Math.Max(Plain + 1, (uint)h);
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
            return isPlain ? 1 + (uint)p[0] : Math.Max(Plain + 1, (uint)h);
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
                foreach (uint s in map.Strips) if (s > Plain) count++;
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
                        if (map.Strips[at] <= Plain) continue;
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
                    if (v <= Plain) continue;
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

        /// <summary>A word is at least so high, so many times one row of it is not like the one above it, and it lies in so many columns.</summary>
        const int Lowest = 8, Bends = 3;
        public const int Across = 3;

        /// <summary>For each strip whether it belongs to a word that stands exactly where it stood in another picture.</summary>
        public bool[] Resting(TileMap then)
        {
            bool[] lines = new bool[Strips.Length], words = new bool[Strips.Length];
            for (int c = 0; c < Columns; c++)
                for (int y = 0; y < Height; y++)
                {
                    int first = y, bends = 0;
                    for (; y < Height && Strips[y * Columns + c] > Plain && Strips[y * Columns + c] == then.Strips[y * Columns + c]; y++)
                        if (y > first && Strips[y * Columns + c] != Strips[(y - 1) * Columns + c]) bends++;
                    // The edge of a window is the same in each row.
                    if (y - first >= Lowest && bends >= Bends) for (int i = first; i < y; i++) lines[i * Columns + c] = true;
                }
            for (int y = 0; y < Height; y++)
                for (int c = 0; c < Columns; c++)
                {
                    int first = c;
                    while (c < Columns && lines[y * Columns + c]) c++;
                    if (c - first >= Across) for (int i = first; i < c; i++) words[y * Columns + i] = true;
                }
            return words;
        }

        /// <summary>What is not higher than so many rows is no text: a line.</summary>
        const int Few = 3;

        /// <summary>
        /// Whether everything that is written in a tile was in one of two other pictures, there or where it was before it was
        /// scrolled. Each line of it has to be in one of them from top to bottom, also what of it lies in the tiles above and
        /// below: where only a part of it could be seen, at the edge of a page, perhaps nobody was able to read it. Nor where it
        /// touched that edge.
        /// </summary>
        /// <param name="then">May be null, like the other one</param>
        public bool IsIn(int tile, TileMap then, int[] moves, TileMap orThen = null, int[] orMoves = null)
        {
            int c = tile % Columns, top = tile / Columns * Side, end = Math.Min(Height, top + Side);
            for (int y = top; y < end;)
            {
                if (Strips[y * Columns + c] <= Plain)
                {
                    y++;
                    continue;
                }
                int first = y, after = y + 1;
                while (first > Math.Max(0, top - Side) && Strips[(first - 1) * Columns + c] > Plain) first--;
                while (after < Math.Min(Height, end + Side) && Strips[after * Columns + c] > Plain) after++;
                if (after - first > Few && !IsIn(then, moves, c, first, after) && !IsIn(orThen, orMoves, c, first, after)) return false;
                y = after;
            }
            return true;
        }

        /// <summary>What is written in a tile goes on in the one below it.</summary>
        public bool GoesOnBelow(int tile)
        {
            int y = (tile / Columns + 1) * Side, c = tile % Columns;
            return y < Height && Strips[(y - 1) * Columns + c] > Plain && Strips[y * Columns + c] > Plain;
        }

        bool IsIn(TileMap then, int[] moves, int column, int top, int bottom)
        {
            if (then == null) return false;
            for (int m = -1; m < moves.Length; m++)
            {
                int lower = m < 0 ? 0 : moves[m], y = top;
                for (; y < bottom; y++)
                {
                    uint v = Strips[y * Columns + column];
                    // What it lies under has perhaps stayed where it was.
                    if (then.Strips[y * Columns + column] == v) continue;
                    int at = y + lower;
                    if (at < 0 || at >= Height || then.Strips[at * Columns + column] != v) break;
                }
                if (y == bottom && (lower == 0 || !TouchesEdge(then, lower, column, top, bottom))) return true;
            }
            return false;
        }

        /// <summary>Whether a line has less room above or below in another picture than in this one: there lies something over it, or the picture ends.</summary>
        bool TouchesEdge(TileMap then, int lower, int column, int top, int bottom)
        {
            uint above = top > 0 ? Strips[(top - 1) * Columns + column] : 0, below = bottom < Height ? Strips[bottom * Columns + column] : 0;
            for (int n = 0, room = Math.Max(Few, (bottom - top) / 3); n < 2 * room; n++)
            {
                int y = n < room ? top - 1 - n : bottom + n - room, at = y + lower;
                if (y < 0 || y >= Height) continue;
                uint v = Strips[y * Columns + column], other = n < room ? below : above;
                // In this one it is at an edge itself, or there is another line.
                if (v == 0 || v > Plain || other > 0 && other <= Plain && v != other) continue;
                if (at < 0 || at >= Height || then.Strips[at * Columns + column] != v) return true;
            }
            return false;
        }

        /// <summary>Something is in it, but nothing written: a photo, a game.</summary>
        public bool IsPicture(int tile)
        {
            if (HasInk[tile]) return false;
            for (int y = tile / Columns * Side, end = Math.Min(Height, y + Side); y < end; y++) if (Strips[y * Columns + tile % Columns] > Plain) return true;
            return false;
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
                    if (v <= Plain) continue;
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
