using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Capture;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Goes after what is private in a film: from the picture in which it was read back to where it came from, and on to where it
    /// goes, for as long as it can be seen. For that nobody has to be able to read it: it is known by where light and dark lie in
    /// it, also when it was compressed a lot while it was scrolled. Up and down only. For one thread, picture by picture.
    /// </summary>
    sealed unsafe class FilmTracks
    {
        /// <summary>So many points of a row are one number: about a letter.</summary>
        const int Side = 8;
        /// <summary>How much alike (1: the same but for brightness and contrast) it has to be where one expects it, and anywhere.</summary>
        const double Sure = 0.85, Least = 0.6;
        /// <summary>It fades: so much of the contrast has to be left (squared).</summary>
        const double Faintest = 0.02;
        /// <summary>From so many of its rows it can be told, at the edge of the picture.</summary>
        const int Fewest = 5;
        /// <summary>So far around the place where it is expected it is looked for first.</summary>
        const int Around = 3;
        /// <summary>What was read again is the same if no edge is further off than this (points).</summary>
        const int Same = 6;

        /// <summary>One picture, and what has to be covered in it</summary>
        public sealed class Shot
        {
            public long Time, Since, First;
            public byte[] Light;
            public readonly List<NamedPlace> Places = new List<NamedPlace>();
            /// <summary>By how much things stood lower in the shot before (fractions of the height)</summary>
            public readonly HashSet<double> Lower = new HashSet<double>();
        }

        sealed class Track
        {
            public int Name;
            /// <summary>Points; Top and Bottom may lie outside of the picture.</summary>
            public int Left, Top, Right, Bottom;
            /// <summary>What it looks like, each row without its average</summary>
            public int[] Look;
            public int First, Columns;
            public double Strength;
            /// <summary>By how much it has come down since the shot before (up: less than 0)</summary>
            public int Step;

            public Track Copy()
            {
                return (Track)MemberwiseClone();
            }
        }

        readonly int width, height, columns;
        readonly long memory;
        readonly List<Shot> shots = new List<Shot>();
        readonly Stack<byte[]> spare = new Stack<byte[]>();
        List<Track> tracks = new List<Track>();
        long scrolledAt = long.MinValue / 2;
        int names;

        /// <param name="memory">So far it is gone back (RecordingClock)</param>
        public FilmTracks(int width, int height, long memory)
        {
            this.width = width;
            this.height = height;
            this.memory = memory;
            columns = width / Side;
        }

        /// <summary>The next picture, and in it what is known by now</summary>
        /// <param name="picture">Its brightness, row by row</param>
        public void Add(byte[] picture, long time, long since, long first)
        {
            Shot shot = new Shot { Time = time, Since = since, First = first, Light = spare.Count > 0 ? spare.Pop() : new byte[columns * height] };
            Shrink(picture, shot.Light);
            if (shots.Count > 0 && IsScrolled(shots[shots.Count - 1], shot)) scrolledAt = time;
            shots.Add(shot);
            List<Track> left = new List<Track>();
            foreach (Track t in tracks)
                if (Follow(t, shot, shot)) left.Add(t);
            tracks = left;
        }

        /// <summary>A page is being scrolled in the newest picture, or was just before.</summary>
        public bool Scrolls
        {
            get { return shots.Count > 0 && shots[shots.Count - 1].Time - scrolledAt < 3 * RecordingClock.Second / 10; }
        }

        /// <summary>Three parts of the picture have gone up or down by the same way. In a game that turns they do not look the same any more.</summary>
        bool IsScrolled(Shot before, Shot now)
        {
            const int high = 40, across = 3, down = 4, furthest = 200;
            List<int> ways = new List<int>();
            for (int i = 0; i < across * down; i++)
            {
                int left = width * (i % across) / across, top = (height - high) * (2 * (i / across) + 1) / (2 * down);
                if (top < 0) return false;
                Track part = new Track { Left = left, Right = left + width / across, Top = top, Bottom = top + high };
                Take(part, before);
                double here = 0;
                int way = 0;
                Compare(part, now, 0, ref here, ref way);
                // Nothing is in it, or it stands still.
                if (part.Strength < 40 * high * part.Columns || here > 0.95) continue;
                double best = 0;
                for (int w = -furthest; w <= furthest; w += 2) Compare(part, now, w, ref best, ref way);
                int middle = way;
                for (int w = middle - 1; w <= middle + 1; w += 2) Compare(part, now, w, ref best, ref way);
                if (best < Sure || way == 0) continue;
                if (ways.Count(w => Math.Abs(w - way) <= 1) >= 2) return true;
                ways.Add(way);
            }
            return false;
        }

        /// <summary>This is private in the newest picture.</summary>
        public void Found(List<PrivatePlace> places)
        {
            Shot now = shots[shots.Count - 1];
            foreach (PrivatePlace p in places)
            {
                Track found = new Track
                {
                    Left = Math.Max(0, (int)(p.Place.Left * width)), Right = Math.Min(width, (int)Math.Ceiling(p.Place.Right * width)),
                    Top = Math.Max(0, (int)(p.Place.Top * height)), Bottom = Math.Min(height, (int)Math.Ceiling(p.Place.Bottom * height))
                };
                if (found.Right <= found.Left || found.Bottom <= found.Top) continue;
                Take(found, now);
                Track known = tracks.Find(t => t.Left <= found.Left + Same && t.Right >= found.Right - Same && t.Top <= found.Top + Same && t.Bottom >= found.Bottom - Same);
                if (known != null)
                {
                    // As it can be seen by now
                    if (known.Bottom - known.Top <= found.Bottom - found.Top + 2 * Same) Take(known, now);
                    continue;
                }
                // More of it than before is still the same text.
                Track smaller = tracks.Find(t => t.Left >= found.Left - Same && t.Right <= found.Right + Same && t.Top >= found.Top - Same && t.Bottom <= found.Bottom + Same);
                found.Name = smaller != null ? smaller.Name : names++;
                if (smaller != null) tracks.Remove(smaller);
                tracks.Add(found);
                Cover(now, found);
                Track back = found.Copy();
                for (int i = shots.Count - 2; i >= 0 && Follow(back, shots[i], shots[i + 1]); i--) { }
            }
        }

        /// <summary>Shots of which nothing new becomes known any more, in order</summary>
        /// <param name="all">Nothing more comes.</param>
        public List<Shot> Done(bool all)
        {
            int count = 0;
            while (count < shots.Count && (all || shots[count].Time < shots[shots.Count - 1].Time - memory)) count++;
            List<Shot> done = shots.GetRange(0, count);
            shots.RemoveRange(0, count);
            foreach (Shot s in done)
            {
                spare.Push(s.Light);
                s.Light = null;
            }
            return done;
        }

        /// <summary>Finds it in the shot beside the one where it was last.</summary>
        /// <param name="later">Which of the two comes later</param>
        /// <returns>False: it is not there.</returns>
        bool Follow(Track t, Shot shot, Shot later)
        {
            int way;
            bool isThere = Find(t, shot, out way);
            if (!isThere)
            {
                // It has gone on, and perhaps one can see a corner of it.
                if (t.Step == 0) return false;
                way = t.Step;
            }
            t.Top += way;
            t.Bottom += way;
            t.Step = way;
            if (way != 0) later.Lower.Add((shot == later ? -way : way) / (double)height);
            Cover(shot, t);
            return isThere;
        }

        void Cover(Shot shot, Track t)
        {
            Area p = new Area(t.Left / (double)width, t.Top / (double)height, t.Right / (double)width, t.Bottom / (double)height);
            if (p.Bottom <= 0 || p.Top >= 1) return;
            // Two ways may lead to the same place.
            int at = shot.Places.FindIndex(o => o.Name == t.Name);
            if (at < 0) shot.Places.Add(new NamedPlace { Place = p, Name = t.Name });
            else shot.Places[at] = new NamedPlace { Place = ShieldNotes.Both(shot.Places[at].Place, p), Name = t.Name };
        }

        // ------------------------------------------------------------------ What it looks like

        /// <summary>Keeps in mind what it looks like in this shot.</summary>
        void Take(Track t, Shot shot)
        {
            t.First = Math.Max(0, t.Left / Side - 1);
            t.Columns = Math.Min(columns, (t.Right + Side - 1) / Side + 1) - t.First;
            int rows = t.Bottom - t.Top;
            t.Look = new int[rows * t.Columns];
            t.Strength = 0;
            for (int y = 0; y < rows; y++)
            {
                if (t.Top + y < 0 || t.Top + y >= height) continue;
                int at = (t.Top + y) * columns + t.First, sum = 0;
                for (int x = 0; x < t.Columns; x++) sum += shot.Light[at + x];
                for (int x = 0; x < t.Columns; x++)
                {
                    int v = shot.Light[at + x] * t.Columns - sum;
                    t.Look[y * t.Columns + x] = v;
                    t.Strength += (double)v * v;
                }
            }
            t.Strength /= (double)t.Columns * t.Columns;
        }

        /// <summary>By how much it has come down.</summary>
        bool Find(Track t, Shot shot, out int way)
        {
            way = 0;
            double best = 0;
            foreach (int middle in t.Step == 0 ? new[] { 0 } : new[] { t.Step, 0 })
                for (int w = middle - Around; w <= middle + Around; w++) Compare(t, shot, w, ref best, ref way);
            if (best >= Sure) return true;
            // It has just begun to move, or goes faster by now. Every second row is enough to find where to look.
            double rough = 0;
            int there = 0;
            for (int w = -t.Bottom + Fewest; w <= height - t.Top - Fewest; w += 2) Compare(t, shot, w, ref rough, ref there);
            for (int w = there - 1; w <= there + 1; w++) Compare(t, shot, w, ref best, ref way);
            return best >= Least;
        }

        void Compare(Track t, Shot shot, int way, ref double best, ref int bestWay)
        {
            int first = Math.Max(0, -(t.Top + way)), end = Math.Min(t.Bottom - t.Top, height - t.Top - way);
            if (end - first < Fewest) return;
            long both = 0;
            double strength = 0, own = 0;
            fixed (int* look = t.Look)
            fixed (byte* light = shot.Light)
                for (int y = first; y < end; y++)
                {
                    int* a = look + y * t.Columns;
                    byte* b = light + (long)(t.Top + way + y) * columns + t.First;
                    int sum = 0, squares = 0;
                    long product = 0, mine = 0;
                    for (int x = 0; x < t.Columns; x++)
                    {
                        int v = b[x];
                        sum += v;
                        squares += v * v;
                        product += (long)a[x] * v;
                        mine += (long)a[x] * a[x];
                    }
                    both += product;
                    own += mine;
                    strength += squares - sum * (double)sum / t.Columns;
                }
            own /= (double)t.Columns * t.Columns;
            if (own < 0.3 * t.Strength || strength < Faintest * own || own <= 0) return;
            double alike = both / (double)t.Columns / Math.Sqrt(own * strength);
            if (alike <= best) return;
            best = alike;
            bestWay = way;
        }

        void Shrink(byte[] picture, byte[] to)
        {
            const ulong low = 0x00FF00FF00FF00FF;
            fixed (byte* from = picture, t = to)
                for (int y = 0; y < height; y++)
                {
                    byte* row = from + (long)y * width, o = t + (long)y * columns;
                    for (int c = 0; c < columns; c++)
                    {
                        ulong x = *(ulong*)(row + c * Side);
                        x = (x & low) + (x >> 8 & low);
                        o[c] = (byte)(x * 0x0001000100010001 >> 51);
                    }
                }
        }
    }
}
