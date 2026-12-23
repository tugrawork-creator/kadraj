using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Highlights;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>
    /// Whoever tries something again and again begins at the same place every time. Given one of these beginnings, this finds
    /// the others: moments that look like it. There is one rule for every game, and nothing leaves the computer.
    /// </summary>
    sealed class AttemptFinder : IDisposable
    {
        /// <summary>The pictures are compared in this size: the same place is the same here as well, and numbers in a corner hardly count.</summary>
        const int Wide = 64, High = 36;
        /// <summary>
        /// What the beginning looks like is known in steps of this (seconds), for a little longer than it takes until the next
        /// picture that can be opened without others. So one of these falls into every beginning.
        /// </summary>
        const double Step = 0.1;
        const int Steps = 13;
        /// <summary>And for so many steps before it</summary>
        const int StepsBefore = 3;
        /// <summary>Between two pictures that are looked at (seconds).</summary>
        const double Spacing = 0.9;
        /// <summary>
        /// How different two pictures of the same place may be (0 ... 255, on average over the picture): a part of what is
        /// usual between any two pictures of this film, within bounds.
        /// </summary>
        const double Alike = 0.3, LeastAlike = 4, MostAlike = 14;
        /// <summary>One pixel that is quite another one says no more than this.</summary>
        const int MostOfPixel = 90;
        /// <summary>Beginnings that are closer together are the same one (seconds).</summary>
        const double Apart = 2;
        /// <summary>A beginning is looked for so far before and after the moment that looked like it (seconds), picture by picture.</summary>
        const double Before = 1.3, After = 0.4, Picture = 1 / 30.0;
        /// <summary>Mostly the picture jumps where an attempt begins: so many times further than it usually moves on, and at least so far.</summary>
        const double Jump = 4, LeastJump = 5;
        /// <summary>Less than this moves on a screen that only waits, from one Step to the next.</summary>
        const double Still = 0.2;
        /// <summary>It is there for so many steps at least, and in between one goes over into the other in so many at most.</summary>
        const int LeastStill = 3, MostMoving = 7;
        /// <summary>How much of the time is over when it has looked through the film</summary>
        internal const double Looked = 0.3;
        /// <summary>A moment that looks like a beginning so near to one that is known already means that one (seconds).</summary>
        const double Near = 0.35;
        /// <summary>In these pictures after the beginning the two are compared; they are as many of Step as of Picture apart.</summary>
        static readonly int[] Compared = { 0, 2, 4, 6, 9 };
        const int PicturesPerStep = 3;

        readonly Gpu gpu = new Gpu();
        readonly VideoReader film;
        readonly Resampler small;
        readonly Surface canvas;
        readonly IntPtr staging;
        readonly string path;
        readonly double duration;

        AttemptFinder(string path, double duration)
        {
            this.path = path;
            try
            {
                film = new VideoReader(gpu, path);
                small = new Resampler(gpu);
                canvas = gpu.CreateCanvas(Wide, High);
                staging = gpu.CreateStaging(Wide, High);
                this.duration = Math.Min(duration, film.Duration);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (staging != IntPtr.Zero) Marshal.Release(staging);
            if (canvas != null) canvas.Dispose();
            if (small != null) small.Dispose();
            if (film != null) film.Dispose();
            gpu.Dispose();
        }

        /// <summary>
        /// Where attempts begin that look like the one that begins here, this one among them, and where they are over if something
        /// else comes before the next one; in the order of the film. MTA threads. Takes some seconds for half an hour.
        /// </summary>
        /// <param name="path">The film of the screen</param>
        /// <param name="example">About where one of them begins (seconds)</param>
        public static List<Beginning> Find(string path, double duration, double example, Action<double> progress, CancellationToken cancel)
        {
            using (AttemptFinder f = new AttemptFinder(path, duration)) return f.Find(example, progress, cancel);
        }

        sealed class Found
        {
            public double At;
            /// <summary>It begins where the picture jumps.</summary>
            public bool IsJump;
            /// <summary>Somewhere before it something to wait for has begun, see WaitingBefore.</summary>
            public double? Waiting;
        }

        /// <summary>What it looks like around the known beginning, at Offset (seconds) from it</summary>
        struct Look
        {
            public byte[] Picture;
            public double Offset;
        }

        List<Beginning> Find(double example, Action<double> progress, CancellationToken cancel)
        {
            double begin = LastJump(example) ?? example;
            List<Look> looks = new List<Look>();
            for (int i = -StepsBefore; i < Steps; i++)
                if (begin + i * Step >= 0 && begin + i * Step < duration) looks.Add(new Look { Picture = At(begin + i * Step), Offset = i * Step });
            List<byte[]> after = looks.Where(l => l.Offset >= 0).Select(l => l.Picture).ToList();
            looks.AddRange(Mixed(looks));

            List<double> moments = Moments(path, duration), distances = new List<double>(), nearest = new List<double>(), candidates = new List<double>();
            for (int i = 0; i < moments.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                byte[] picture = At(moments[i]);
                distances.Add(after.Min(k => Distance(picture, k)));
                Look best = new Look();
                double least = double.MaxValue;
                foreach (Look l in looks)
                {
                    double d = Distance(picture, l.Picture);
                    if (d >= least) continue;
                    least = d;
                    best = l;
                }
                nearest.Add(least);
                candidates.Add(moments[i] - best.Offset);
                progress(Looked * (i + 1) / moments.Count);
            }

            double limit = Limit(distances), last = double.NegativeInfinity;
            bool isGoingOn = false;
            Found given = new Found { At = begin }, exact;
            given.Waiting = WaitingBefore(begin, Between(begin - Before, begin + Picture / 2).AsEnumerable().Reverse().ToList());
            List<Found> found = new List<Found> { given };
            for (int i = 0; i < moments.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress(Looked + (1 - Looked) * (i + 1) / moments.Count);
                bool wasGoingOn = isGoingOn;
                isGoingOn = nearest[i] <= limit;
                if (!isGoingOn || candidates[i] > moments[i]) continue;
                if (found.Any(f => Math.Abs(f.At - candidates[i]) < Near)) exact = null;
                else if ((exact = BeginningNear(candidates[i] - Before, candidates[i] + After, after, limit)) == null) continue;
                // While nothing happens yet, one picture after the other looks like the beginning.
                bool isSame = exact == null || !exact.IsJump && wasGoingOn && candidates[i] - last < Apart;
                last = candidates[i];
                if (!isSame && Math.Abs(exact.At - begin) >= Apart / 2) found.Add(exact);
            }
            // Where it looks like just before a beginning, and at the next moment no more: there may be one in between.
            for (int i = 0; i < moments.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                double next = i + 1 < moments.Count ? moments[i + 1] : duration;
                if (nearest[i] > limit || candidates[i] <= moments[i] || i + 1 < moments.Count && nearest[i + 1] <= limit && candidates[i + 1] > next) continue;
                if (found.Any(f => f.At > moments[i] - Picture && f.At < next + Apart / 2)) continue;
                exact = BeginningNear(moments[i], next, after, limit);
                if (exact != null && !found.Any(f => Math.Abs(f.At - exact.At) < (exact.IsJump ? Apart / 2 : Apart))) found.Add(exact);
            }
            found.Sort((a, b) => a.At.CompareTo(b.At));
            for (int i = found.Count - 1; i > 0; i--) if (found[i].At - found[i - 1].At < Apart / 2) found.RemoveAt(found[i] == given ? i - 1 : i);

            List<Beginning> all = new List<Beginning>();
            for (int i = 0; i < found.Count; i++)
            {
                double? end = i + 1 < found.Count ? found[i + 1].Waiting : null;
                all.Add(new Beginning { At = found[i].At, End = end - found[i].At > Attempt.Least ? end : null });
            }
            progress(1);
            return all;
        }

        /// <summary>
        /// At least one in every second or so, because so far the beginning of an attempt is known. Where there are pictures that
        /// need no other one it is one of those: they are much quicker to have.
        /// </summary>
        static List<double> Moments(string path, double duration)
        {
            // Not before it begins: times are rounded in many places.
            const double later = 0.002, most = 1.1;
            List<double> moments = new List<double> { later };
            double last = 0;
            foreach (double key in Mp4Info.Read(path, RecordingPulse.Step).Keys.Where(k => k < duration).Concat(new[] { duration }))
            {
                if (key - last < Spacing) continue;
                int pieces = (int)Math.Ceiling((key - last) / most);
                for (int i = 1; i < pieces; i++) moments.Add(last + (key - last) * i / pieces);
                if (key < duration) moments.Add(key + later);
                last = key;
            }
            return moments;
        }

        internal static double Limit(IEnumerable<double> distances)
        {
            double[] sorted = distances.OrderBy(d => d).ToArray();
            double usual = sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
            return Maths.Clamp(Alike * usual, LeastAlike, MostAlike);
        }

        /// <summary>
        /// Between two of them that are far apart: many games come slowly out of the dark, and that is the one laid over the other.
        /// </summary>
        static List<Look> Mixed(List<Look> looks)
        {
            const int parts = 4;
            List<Look> mixed = new List<Look>();
            for (int i = 1; i < looks.Count; i++)
            {
                byte[] a = looks[i - 1].Picture, b = looks[i].Picture;
                if (Distance(a, b) < LeastAlike) continue;
                for (int n = 1; n < parts; n++)
                {
                    byte[] both = new byte[a.Length];
                    for (int k = 0; k < both.Length; k++) both[k] = (byte)((a[k] * (parts - n) + b[k] * n) / parts);
                    mixed.Add(new Look { Picture = both, Offset = looks[i - 1].Offset + (looks[i].Offset - looks[i - 1].Offset) * n / parts });
                }
            }
            return mixed;
        }

        List<byte[]> Between(double from, double until)
        {
            double[] changes;
            double far;
            return Between(Math.Max(0, from), until, out changes, out far);
        }

        /// <summary>The pictures from one time to another, one after the other, and how far each is from the one before.</summary>
        List<byte[]> Between(double from, double until, out double[] changes, out double far)
        {
            List<byte[]> pictures = new List<byte[]>();
            for (int i = 0; from + i * Picture < until; i++) pictures.Add(At(from + i * Picture));
            changes = new double[pictures.Count];
            for (int i = 1; i < pictures.Count; i++) changes[i] = Distance(pictures[i - 1], pictures[i]);
            double[] sorted = changes.OrderBy(c => c).ToArray();
            far = sorted.Length < 4 ? double.MaxValue : Math.Max(LeastJump, Jump * sorted[sorted.Length * 3 / 4]);
            return pictures;
        }

        /// <summary>
        /// The user points to an attempt a little after it has begun: there was the last jump of the picture. Null: it did not jump.
        /// </summary>
        double? LastJump(double time)
        {
            double[] changes;
            double far, from = Math.Max(0, time - Before);
            Between(from, Math.Min(duration, time + 2 * Picture), out changes, out far);
            int last = Array.FindLastIndex(changes, c => c >= far);
            return last < 0 ? (double?)null : from + last * Picture;
        }

        /// <summary>
        /// Where between two times it goes on like after the known beginning. Null: nowhere, one picture was like it by chance.
        /// </summary>
        Found BeginningNear(double from, double until, List<byte[]> look, double limit)
        {
            double[] changes;
            double far;
            from = Math.Max(0, from);
            List<byte[]> pictures = Between(from, Math.Min(duration, until + Compared[Compared.Length - 1] * Step), out changes, out far);
            List<double> scores = new List<double>();
            for (int i = 0; i < pictures.Count && from + i * Picture <= until; i++)
            {
                // The middle one: what somebody does differently at once, and an early end, do not count.
                double[] each = Compared.Where(k => k < look.Count && i + k * PicturesPerStep < pictures.Count).Select(k => Distance(pictures[i + k * PicturesPerStep], look[k])).OrderBy(d => d).ToArray();
                scores.Add(each.Length == 0 ? double.MaxValue : each[each.Length / 2]);
            }
            double least = scores.Count == 0 ? double.MaxValue : scores.Min();
            if (least > limit) return null;
            // As long as nothing moves yet, many are equally good. The one right after a jump is meant.
            int best = scores.FindIndex(s => s == least), jump = -1;
            for (int i = 0; i < scores.Count; i++) if (changes[i] >= far && scores[i] <= least + LeastAlike / 2) jump = i;
            if (jump >= 0) best = jump;
            return new Found { At = from + best * Picture, IsJump = jump >= 0, Waiting = WaitingBefore(from + best * Picture, pictures.Take(best + 1).Reverse().ToList()) };
        }

        /// <summary>
        /// Before somebody can try again there is often something to wait for: that it is over, that it loads, a menu. On such a
        /// screen next to nothing moves. Where the first one begins of those that lie right before an attempt; null = there are
        /// none.
        /// </summary>
        /// <param name="known">The pictures before it as far as they are known, the last one first, one Picture apart</param>
        double? WaitingBefore(double begin, List<byte[]> known)
        {
            // Longer than this nobody waits.
            const double most = 60;
            // One Step apart, the last one first
            List<byte[]> pictures = known.Where((p, i) => i % PicturesPerStep == 0).ToList();
            while (true)
            {
                int over = pictures.Count < 2 ? -1 : FirstStill(Enumerable.Range(1, pictures.Count - 1).Select(i => Distance(pictures[i - 1], pictures[i])).ToList());
                double earliest = begin - (pictures.Count - 1) * Step;
                bool isEnough = pictures.Count - Math.Max(over, 0) > MostMoving + LeastStill || earliest < Step || begin - earliest > most;
                // The last picture before it: the one after it may show the screen already.
                if (isEnough) return over < 0 ? (double?)null : Math.Max(0, begin - (over + 1) * Step + Picture);
                Earlier(pictures, begin);
            }
        }

        /// <summary>Adds those of the second before.</summary>
        void Earlier(List<byte[]> pictures, double begin)
        {
            int count = pictures.Count, until = (int)Math.Min(count + 1 / Step, Math.Floor(begin / Step + 1e-6) + 1);
            byte[] last = pictures[count - 1], first = At(begin - (until - 1) * Step);
            // A screen that looks the same a second before was there all the time.
            if (Distance(first, last) < Still)
            {
                for (int i = count; i < until; i++) pictures.Add(first);
                return;
            }
            // In the order of the film: going back takes a hundred times as long.
            List<byte[]> earlier = new List<byte[]> { first };
            for (int i = until - 2; i >= count; i--) earlier.Add(At(begin - i * Step));
            earlier.Reverse();
            pictures.AddRange(earlier);
        }

        /// <param name="changes">How far one picture is from the one after it, the last one first</param>
        /// <returns>How many pictures from the end the first still one is; -1 = none is still</returns>
        internal static int FirstStill(List<double> changes)
        {
            int first = -1, moving = 0;
            for (int i = 0; i < changes.Count && moving <= MostMoving; i++)
            {
                int still = i;
                while (still < changes.Count && changes[still] < Still) still++;
                if (still - i < LeastStill)
                {
                    moving++;
                    continue;
                }
                first = still;
                moving = 0;
                i = still - 1;
            }
            return first;
        }

        /// <summary>BGRA. Copies, as everything that is read from the graphics card.</summary>
        byte[] At(double seconds)
        {
            VideoPicture picture = film.At(Math.Max(0, Math.Min(seconds, duration)));
            if (picture == null) throw new InvalidOperationException("no picture");
            small.Draw(picture, canvas);
            return gpu.ReadPixels(canvas, staging);
        }

        internal static double Distance(byte[] a, byte[] b)
        {
            long sum = 0;
            for (int i = 0; i < a.Length; i += 4)
                for (int k = 0; k < 3; k++) sum += Math.Min(MostOfPixel, Math.Abs(a[i + k] - b[i + k]));
            return sum / (a.Length * 0.75);
        }
    }
}
