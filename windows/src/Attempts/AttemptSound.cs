using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>
    /// All attempts are heard at once, each from where it is seen, and there are fewer and fewer of them. However many there
    /// are, it does not get louder.
    /// </summary>
    sealed class AttemptSound : IDisposable
    {
        const int Rate = AudioReader.Rate, Block = 480;
        /// <summary>So far to the sides at most (0 ... 1), so loud a moment may get, and so quickly it comes back afterwards (seconds).</summary>
        const double Side = 0.6, Loudest = 0.95, Recovery = 0.35;
        /// <summary>One that goes out does so within this (seconds).</summary>
        const double Fade = 0.02;

        readonly AttemptPlan plan;
        readonly AudioReader[] voices;
        readonly double[] left, right;
        /// <summary>What was mixed ahead: how loud it is decides how the moment before it gets quieter.</summary>
        float[] next = new float[Block * 2], now = new float[Block * 2];
        readonly float[] piece = new float[Block * 2];
        long mixed;
        double crowd = 1, level = 1;
        int taken = Block;

        /// <param name="files">The films of the attempts</param>
        public AttemptSound(AttemptPlan plan, IEnumerable<string> files)
        {
            this.plan = plan;
            left = new double[plan.Count];
            right = new double[plan.Count];
            voices = new AudioReader[plan.Count];
            try
            {
                int i = 0;
                foreach (string f in files) voices[i++] = AudioReader.Open(f);
            }
            catch
            {
                Dispose();
                throw;
            }
            for (int i = 0; i < plan.Count; i++) Place(i, 0, out left[i], out right[i]);
            MixNext();
        }

        public void Dispose()
        {
            for (int i = 0; i < voices.Length; i++)
            {
                if (voices[i] != null) voices[i].Dispose();
                voices[i] = null;
            }
        }

        public bool HasSound { get { return voices.Any(v => v != null); } }

        /// <summary>How loud an attempt is on both sides at a moment of the film</summary>
        void Place(int i, double t, out double l, out double r)
        {
            // Those who are not seen are not heard: at first there is only the first one, in the end only the last one.
            double shrunk = plan.Shrunk(t), grew = plan.Grew(t), loud = 1, near = 0;
            if (i == 0) near = 1 - shrunk;
            else loud = shrunk;
            if (i == plan.Last) near = grew;
            else loud *= 1 - grew;
            if (i != plan.Last) loud *= Maths.Clamp((plan.Lengths[i] - t) / Fade, 0, 1);
            Area tile = plan.Tile(i);
            double x = (tile.CenterX / plan.Width * 2 - 1) * Side * (1 - near);
            l = loud * Math.Min(1, 1 - x);
            r = loud * Math.Min(1, 1 + x);
        }

        void MixNext()
        {
            float[] block = now;
            now = next;
            next = block;
            Array.Clear(next, 0, next.Length);
            double t = (mixed + Block) / (double)Rate, power = 0;
            double before = crowd;
            double[] l = new double[plan.Count], r = new double[plan.Count];
            for (int i = 0; i < plan.Count; i++)
            {
                Place(i, t, out l[i], out r[i]);
                power += (l[i] * l[i] + r[i] * r[i]) / 2;
            }
            // Many different sounds together are as loud as one if each gets quieter with the root of how many there are.
            double wanted = 1 / Math.Sqrt(Math.Max(1, power));
            crowd += (wanted - crowd) * 0.1;
            for (int i = 0; i < plan.Count; i++)
            {
                if (voices[i] != null && (left[i] > 0 || l[i] > 0 || right[i] > 0 || r[i] > 0))
                {
                    voices[i].Read(mixed, piece, 0, Block);
                    for (int k = 0; k < Block; k++)
                    {
                        double q = (k + 1) / (double)Block, gain = before + (crowd - before) * q;
                        next[k * 2] += (float)(piece[k * 2] * gain * (left[i] + (l[i] - left[i]) * q));
                        next[k * 2 + 1] += (float)(piece[k * 2 + 1] * gain * (right[i] + (r[i] - right[i]) * q));
                    }
                }
                left[i] = l[i];
                right[i] = r[i];
            }
            mixed += Block;
        }

        static double Peak(float[] block)
        {
            float most = 0;
            foreach (float s in block) most = Math.Max(most, Math.Abs(s));
            return most;
        }

        /// <summary>The next samples of the film</summary>
        public void Read(float[] buffer, int frames)
        {
            for (int done = 0; done < frames; )
            {
                if (taken == Block)
                {
                    MixNext();
                    // The same music from many attempts at once does add up. It is quiet enough before the loud moment begins.
                    double most = Math.Max(Peak(now), Peak(next)), room = most > Loudest ? Loudest / most : 1, before = level;
                    level = Math.Min(room, level + (1 - level) * Block / (Recovery * Rate));
                    for (int k = 0; k < Block; k++)
                    {
                        float g = (float)(before + (level - before) * (k + 1) / Block);
                        now[k * 2] *= g;
                        now[k * 2 + 1] *= g;
                    }
                    taken = 0;
                }
                int count = Math.Min(Block - taken, frames - done);
                for (int k = 0; k < count * 2; k++) buffer[done * 2 + k] = AudioMix.Limit(now[taken * 2 + k]);
                taken += count;
                done += count;
            }
        }
    }
}
