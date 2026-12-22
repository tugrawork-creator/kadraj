using System;
using System.Collections.Generic;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Finds what looks like a line of text without reading it: small strokes close to each other on a plain ground. Text
    /// recognition leaves out words that it is not sure of and says nothing about them; this is how such holes are noticed.
    /// For one thread.
    /// </summary>
    sealed unsafe class InkFinder
    {
        /// <summary>Of 255: a step between two pixels beside each other that belongs to a letter</summary>
        const int Step = 36;
        /// <summary>Text is so many pixels high, and a run of it at least so wide.</summary>
        const int Lowest = 6, Highest = 44;
        /// <summary>An edge that goes on for more pixels than this is one of a box or a window, and ties all the lines in it together.</summary>
        const int Edge = 34;
        /// <summary>Steps in a row that are closer than this belong together: the space between two words of ordinary text.</summary>
        const int Reach = 11;
        /// <summary>The words of a line do not stand further apart than this, in heights of their letters: so wide are the spaces of a typewriter.</summary>
        public const double Space = 1.4;
        /// <summary>The last three for letters as large as they are on this display</summary>
        int highest, edge, reach;

        int width, height;
        byte[] steps = new byte[0];
        int[] heights = new int[0];

        /// <summary>Runs of ink, each about as high as its letters. Pixels.</summary>
        /// <param name="shortest">Shorter runs are not worth to be told</param>
        /// <param name="letters">So much larger than usual is everything (1.5 = 150 %).</param>
        public List<Area> Find(byte[] brightness, int width, int height, int shortest, double letters = 1)
        {
            letters = Math.Max(1, Math.Min(4, letters));
            highest = (int)(Highest * letters);
            edge = (int)(Edge * letters);
            reach = (int)Math.Round(Reach * letters);
            this.width = width;
            this.height = height;
            if (steps.Length < width * height) steps = new byte[width * height];
            Array.Clear(steps, 0, width * height);
            fixed (byte* p = brightness, s = steps)
            {
                Mark(p, s);
                return Runs(p, s, shortest);
            }
        }

        /// <summary>1 where the brightness changes from one pixel to the next one on its right. Letters have an upright stroke every few pixels.</summary>
        void Mark(byte* p, byte* s)
        {
            for (int y = 0; y < height; y++)
            {
                byte* row = p + (long)y * width, to = s + (long)y * width;
                for (int x = 0; x + 1 < width; x++)
                {
                    int d = row[x + 1] - row[x];
                    if (d > Step || d < -Step) to[x] = 1;
                }
            }
            if (heights.Length < width) heights = new int[width];
            Array.Clear(heights, 0, width);
            for (int y = 0; y <= height; y++)
            {
                byte* row = s + (long)y * width;
                for (int x = 0; x < width; x++)
                {
                    if (y < height && row[x] != 0) heights[x]++;
                    else if (heights[x] != 0)
                    {
                        if (heights[x] > edge) for (int k = 1; k <= heights[x]; k++) row[x - k * (long)width] = 0;
                        heights[x] = 0;
                    }
                }
            }
        }

        struct Run { public int Left, Right, Count, Label; }

        List<Area> Runs(byte* p, byte* s, int shortest)
        {
            List<Run> before = new List<Run>(), now = new List<Run>();
            List<int> parent = new List<int>();
            List<int> left = new List<int>(), top = new List<int>(), right = new List<int>(), bottom = new List<int>(), count = new List<int>();
            Func<int, int> root = null;
            root = delegate(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            };
            for (int y = 0; y < height; y++)
            {
                now.Clear();
                byte* row = s + (long)y * width;
                int from = -1, last = -1, n = 0;
                for (int x = 0; x <= width; x++)
                {
                    bool isStep = x < width && row[x] != 0;
                    if (isStep)
                    {
                        if (from < 0) { from = x; n = 0; }
                        last = x;
                        n++;
                    }
                    if (from >= 0 && (x == width || x - last > reach))
                    {
                        if (last - from >= 3) now.Add(new Run { Left = from, Right = last + 1, Count = n });
                        from = -1;
                    }
                }
                int b = 0;
                for (int i = 0; i < now.Count; i++)
                {
                    Run r = now[i];
                    r.Label = -1;
                    while (b < before.Count && before[b].Right < r.Left) b++;
                    for (int k = b; k < before.Count && before[k].Left <= r.Right; k++)
                    {
                        int other = root(before[k].Label);
                        if (r.Label < 0) r.Label = other;
                        else if (r.Label != other)
                        {
                            int a = Math.Min(r.Label, other), c = Math.Max(r.Label, other);
                            parent[c] = a;
                            left[a] = Math.Min(left[a], left[c]);
                            top[a] = Math.Min(top[a], top[c]);
                            right[a] = Math.Max(right[a], right[c]);
                            bottom[a] = Math.Max(bottom[a], bottom[c]);
                            count[a] += count[c];
                            r.Label = a;
                        }
                    }
                    if (r.Label < 0)
                    {
                        r.Label = parent.Count;
                        parent.Add(r.Label);
                        left.Add(r.Left);
                        top.Add(y);
                        right.Add(r.Right);
                        bottom.Add(y + 1);
                        count.Add(r.Count);
                    }
                    else
                    {
                        int a = r.Label;
                        left[a] = Math.Min(left[a], r.Left);
                        right[a] = Math.Max(right[a], r.Right);
                        bottom[a] = y + 1;
                        count[a] += r.Count;
                    }
                    now[i] = r;
                }
                List<Run> swap = before;
                before = now;
                now = swap;
            }
            List<Area> pieces = new List<Area>();
            for (int i = 0; i < parent.Count; i++)
            {
                if (parent[i] != i) continue;
                int w = right[i] - left[i], h = bottom[i] - top[i];
                if (h < Lowest || h > highest || w < h / 2) continue;
                // Letters have two to six steps for each stroke in a width of half their height; a picture has less, a pattern more.
                double density = count[i] / (double)(w * h);
                // The most have zeros with a stroke in them, one beside the other.
                if (density < 0.05 || density > 0.72) continue;
                if (!IsOnPlainGround(p, left[i], top[i], right[i], bottom[i])) continue;
                pieces.Add(new Area(left[i], top[i], right[i], bottom[i]));
            }
            return Lines(pieces, shortest);
        }

        /// <summary>The words of a line stand further apart the larger they are.</summary>
        static List<Area> Lines(List<Area> pieces, int shortest)
        {
            pieces.Sort((a, b) => a.Left.CompareTo(b.Left));
            List<Area> lines = new List<Area>();
            foreach (Area piece in pieces)
            {
                Area p = piece;
                for (int i = lines.Count - 1; i >= 0; i--)
                {
                    Area l = lines[i];
                    double low = Math.Min(l.Height, p.Height), high = Math.Max(l.Height, p.Height);
                    if (p.Left - l.Right > high * Space || p.Left < l.Right - high || Math.Min(l.Bottom, p.Bottom) - Math.Max(l.Top, p.Top) < low * 0.6 || high > low * 2.2) continue;
                    // Beside larger text two lines of smaller text may stand: neither of them goes on in it.
                    if (Math.Abs(l.Top - p.Top) > high * 0.35 || Math.Abs(l.Bottom - p.Bottom) > high * 0.35) continue;
                    p = new Area(l.Left, Math.Min(l.Top, p.Top), Math.Max(l.Right, p.Right), Math.Max(l.Bottom, p.Bottom));
                    lines.RemoveAt(i);
                    break;
                }
                lines.Add(p);
            }
            lines.RemoveAll(l => l.Width < shortest || l.Width < l.Height * 2);
            return lines;
        }

        /// <summary>Around text there is nothing: the rows above and below it have one colour nearly everywhere.</summary>
        bool IsOnPlainGround(byte* p, int left, int top, int right, int bottom)
        {
            const int near = 28;
            int plain = 0, all = 0;
            int* counts = stackalloc int[256 + near];
            for (int side = 0; side < 2; side++)
            {
                int y = side == 0 ? top - 2 : bottom + 1;
                if (y < 0 || y >= height) continue;
                byte* row = p + (long)y * width;
                for (int i = 0; i < 256 + near; i++) counts[i] = 0;
                for (int x = left; x < right; x += 2)
                {
                    all++;
                    counts[row[x]]++;
                }
                int now = 0, most = 0;
                for (int i = 0; i < 256 + near; i++)
                {
                    now += counts[i] - (i >= near ? counts[i - near] : 0);
                    if (now > most) most = now;
                }
                plain += most;
            }
            return all == 0 || plain * 10 >= all * 7;
        }
    }
}
