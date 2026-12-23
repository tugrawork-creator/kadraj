using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>
    /// The film of many attempts: when what is seen, and where. All of them begin in the same moment, each on its own tile.
    /// First there is only the first one, large. Then it turns out that it is one of many. One after the other they go out,
    /// and the last one, with which it worked, becomes the whole picture. So a moment of the film is the same moment in every
    /// attempt, and nobody has to know where in a game somebody dies: that is where the next attempt begins.
    /// </summary>
    sealed class AttemptPlan
    {
        public const int Fewest = 2, Most = 64;
        /// <summary>Seconds: the first one becomes a tile, the last one the picture, and one goes out.</summary>
        public const double Fading = 0.45;
        const double Shrinking = 0.7, Growing = 0.6;
        /// <summary>The first one is alone for so long, if they are not very short (seconds).</summary>
        const double Alone = 1.5, LeastAlone = 0.4;
        /// <summary>As soon as nobody else is left; and so much of the last one is seen large in any case (seconds).</summary>
        const double Pause = 0.35, Finish = 4;

        /// <summary>Of the film, in pixels</summary>
        public readonly int Width, Height;
        public readonly int Columns, Rows, TileWidth, TileHeight;
        /// <summary>Seconds in the film</summary>
        public readonly double[] Lengths;
        /// <summary>What they are called. Some may be missing: more than Most were tried, or one was too short.</summary>
        public readonly int[] Numbers;
        /// <summary>When the first one begins to become a tile and when it is one, when the last one begins to become the picture, and when it is over (seconds)</summary>
        public readonly double Reveal, Tiled, Grow, End;

        public int Count { get { return Lengths.Length; } }
        /// <summary>With it, it worked.</summary>
        public int Last { get { return Lengths.Length - 1; } }
        /// <summary>From here on there is nothing but the last one.</summary>
        public double Grown { get { return Math.Min(Grow + Growing, (Grow + End) / 2); } }

        public AttemptPlan(IEnumerable<double> lengths, int width, int height, IEnumerable<int> numbers = null)
        {
            Lengths = lengths.ToArray();
            if (Lengths.Length < Fewest || Lengths.Length > Most) throw new ArgumentOutOfRangeException("lengths");
            Width = width;
            Height = height;
            Numbers = (numbers ?? Enumerable.Range(1, Count)).ToArray();
            if (Numbers.Length != Count) throw new ArgumentException("numbers");
            Columns = (int)Math.Ceiling(Math.Sqrt(Count));
            Rows = (Count + Columns - 1) / Columns;
            // Films have an even number of pixels.
            TileWidth = Math.Max(2, width / Columns / 2 * 2);
            TileHeight = Math.Max(2, Math.Min(height / Rows / 2 * 2, (int)Math.Round(height * (double)TileWidth / width / 2) * 2));
            End = Lengths[Last];
            double[] sorted = Lengths.OrderBy(l => l).ToArray();
            double others = Lengths.Take(Last).Max(), usual = sorted[Count / 2];
            Reveal = Math.Min(Math.Max(LeastAlone, Math.Min(Alone, 0.3 * usual)), End / 4);
            // There is room for only one that is large.
            Tiled = Math.Min(Reveal + Shrinking, End / 2);
            Grow = Math.Max(Tiled, Math.Min(others + Pause, End - Math.Min(Finish, End / 2)));
        }

        /// <summary>The place of an attempt among the others, whole pixels. What is left over in the last row is on both sides.</summary>
        public Area Tile(int i)
        {
            int row = i / Columns, inRow = row < Rows - 1 ? Columns : Count - row * Columns;
            double left = Math.Floor((Width - inRow * TileWidth) / 2.0) + i % Columns * TileWidth, top = Math.Floor((Height - Rows * TileHeight) / 2.0) + row * TileHeight;
            return new Area(left, top, left + TileWidth, top + TileHeight);
        }

        /// <summary>Dark between the tiles, on each side (pixels)</summary>
        public double Gap { get { return Math.Max(1, Math.Round(Math.Min(Width, Height) / 540.0)); } }

        public Area Whole { get { return new Area(0, 0, Width, Height); } }

        /// <summary>How long ago an attempt has ended (seconds); less than 0: it has not yet. The last one never does.</summary>
        public double Over(int i, double t)
        {
            return i == Last ? -1 : t - Lengths[i];
        }

        /// <summary>How many are still trying</summary>
        public int Left(double t)
        {
            int n = 0;
            for (int i = 0; i < Count; i++) if (Over(i, t) < 0) n++;
            return n;
        }

        /// <summary>How long ago the last of those that are over by now went out (seconds); very long if there is none.</summary>
        public double SinceLoss(double t)
        {
            double since = 1e9;
            for (int i = 0; i < Count; i++) if (Over(i, t) >= 0) since = Math.Min(since, Over(i, t));
            return since;
        }

        /// <summary>0 = the first one is still the whole picture, 1 = it is one of the tiles</summary>
        public double Shrunk(double t)
        {
            return Ease((t - Reveal) / (Tiled - Reveal));
        }

        /// <summary>0 = the last one is a tile, 1 = it is the whole picture</summary>
        public double Grew(double t)
        {
            return Ease((t - Grow) / Math.Max(0.001, Grown - Grow));
        }

        public static double Ease(double k)
        {
            k = Maths.Clamp(k, 0, 1);
            return k * k * (3 - 2 * k);
        }
    }
}
