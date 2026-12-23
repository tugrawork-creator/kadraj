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
        /// <summary>Or it jumps once where it goes on calmly right before and after: so many times further than the pictures around it (so many on each side), and than the two next to it.</summary>
        const double JumpAround = 3, JumpBeside = 1.5;
        const int Around = 6;
        /// <summary>Less than this moves on a screen that only waits, from one Step to the next.</summary>
        const double Still = 0.2;
        /// <summary>It is there for so many steps at least, and in between one goes over into the other in so many at most.</summary>
        const int LeastStill = 3, MostMoving = 7;
        /// <summary>If no earlier attempt is known, nobody has waited longer than this for this one (seconds).</summary>
        const double LongestWait = 60;
        /// <summary>How much of the time is over when it has looked through the film, and when all beginnings are known</summary>
        internal const double Looked = 0.3, Known = 0.85;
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
        /// <summary>Which moments of the film were looked at, and how far each picture is from the one before it</summary>
        readonly List<double> moments = new List<double>(), moved = new List<double>();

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
        /// Where attempts begin that look like the one that begins here, this one among them, and since when there was something to
        /// wait for before them; in the order of the film. MTA threads. Takes a minute or two for half an hour.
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
            /// <summary>What is known of the time before it: pictures that are one Step apart, that of the beginning first</summary>
            public List<byte[]> Earlier;

            /// <param name="pictures">One Picture apart, in the order of the film; the last one is that of the beginning</param>
            public Found(double at, bool isJump, IEnumerable<byte[]> pictures)
            {
                At = at;
                IsJump = isJump;
                Earlier = pictures.Reverse().Where((p, i) => i % PicturesPerStep == 0).ToList();
            }
        }

        /// <summary>What it looks like around the known beginning, at Offset (seconds) from it</summary>
        struct Look
        {
            public byte[] Picture;
            public double Offset;
        }

        List<Beginning> Find(double example, Action<double> progress, CancellationToken cancel)
        {
            // At the very end nothing begins any more.
            example = Math.Max(0, Math.Min(example, duration - Step));
            double begin = LastJump(example) ?? example;
            List<Look> looks = new List<Look>();
            for (int i = -StepsBefore; i < Steps; i++)
                if (begin + i * Step >= 0 && begin + i * Step < duration) looks.Add(new Look { Picture = At(begin + i * Step), Offset = i * Step });
            List<byte[]> after = looks.Where(l => l.Offset >= 0).Select(l => l.Picture).ToList();
            looks.AddRange(Mixed(looks));

            moments.AddRange(Moments(path, duration));
            List<double> distances = new List<double>(), nearest = new List<double>(), candidates = new List<double>();
            byte[] previous = null;
            for (int i = 0; i < moments.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                byte[] picture = At(moments[i]);
                moved.Add(previous == null ? double.MaxValue : Distance(picture, previous));
                previous = picture;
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
            bool isGoingOn = false, isTaken = false;
            Found given = new Found(begin, false, Between(begin - Before, begin + Picture / 2)), exact;
            List<Found> found = new List<Found> { given };
            for (int i = 0; i < moments.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress(Looked + (Known - Looked) * (i + 1) / moments.Count);
                bool wasGoingOn = isGoingOn;
                isGoingOn = nearest[i] <= limit;
                double candidate = candidates[i];
                if (!isGoingOn || candidate > moments[i]) continue;
                // Nobody moves: what was true of the last moment is true of this one.
                if (wasGoingOn && moved[i] < Still)
                {
                    if (isTaken) last = Math.Max(last, candidate);
                    continue;
                }
                // While nothing happens yet, one picture after the other looks like the beginning. Then only a jump would be another
                // one, and what was looked at for the last one is not looked at again.
                bool isSame = wasGoingOn && candidate - last < Apart, isKnown = found.Any(f => Math.Abs(f.At - candidate) < Near);
                double from = isSame ? Math.Max(candidate - Before, Math.Min(last + After, candidate) - 2 * Picture) : candidate - Before;
                exact = isKnown ? null : BeginningNear(from, candidate + After, after, limit, isSame);
                isTaken = exact != null || isKnown || isSame;
                if (!isTaken) continue;
                last = Math.Max(last, candidate);
                if (exact != null && Math.Abs(exact.At - begin) >= Apart / 2) found.Add(exact);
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
                all.Add(new Beginning { At = found[i].At, Waiting = WaitingBefore(found[i], i > 0 ? found[i - 1].At : (double?)null, cancel) });
                progress(Known + (1 - Known) * (i + 1) / found.Count);
            }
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
            bool[] jumps;
            return Between(Math.Max(0, from), until, out jumps);
        }

        /// <summary>The pictures from one time to another, one after the other, and which of them are a jump away from the one before.</summary>
        List<byte[]> Between(double from, double until, out bool[] jumps)
        {
            List<byte[]> pictures = new List<byte[]>();
            for (int i = 0; from + i * Picture < until; i++) pictures.Add(At(from + i * Picture));
            double[] changes = new double[pictures.Count];
            for (int i = 1; i < pictures.Count; i++) changes[i] = Distance(pictures[i - 1], pictures[i]);
            double[] sorted = changes.OrderBy(c => c).ToArray();
            double far = sorted.Length < 4 ? double.MaxValue : Math.Max(LeastJump, Jump * sorted[sorted.Length * 3 / 4]);
            jumps = changes.Select((c, i) => c >= far || IsAlone(changes, i)).ToArray();
            return pictures;
        }

        /// <summary>
        /// After a busy second the jump to a calm beginning is not far compared with all of that second, but it is compared with what
        /// is right beside it. (The first of the changes is none.)
        /// </summary>
        internal static bool IsAlone(double[] changes, int i)
        {
            if (i < 1 || changes[i] < LeastJump) return false;
            if (i > 1 && changes[i] < JumpBeside * changes[i - 1] || i + 1 < changes.Length && changes[i] < JumpBeside * changes[i + 1]) return false;
            double[] around = changes.Where((c, k) => k > 0 && k != i && Math.Abs(k - i) <= Around).OrderBy(c => c).ToArray();
            return around.Length >= Around / 2 && changes[i] >= JumpAround * around[around.Length / 2];
        }

        /// <summary>
        /// The user points to an attempt a little after it has begun: there was the last jump of the picture. Null: it did not jump.
        /// </summary>
        double? LastJump(double time)
        {
            bool[] jumps;
            double from = Math.Max(0, time - Before);
            Between(from, Math.Min(duration, time + 2 * Picture), out jumps);
            int last = Array.LastIndexOf(jumps, true);
            return last < 0 ? (double?)null : from + last * Picture;
        }

        /// <summary>
        /// Where between two times it goes on like after the known beginning. Null: nowhere, one picture was like it by chance.
        /// </summary>
        /// <param name="onlyJump">Only where the picture jumps</param>
        Found BeginningNear(double from, double until, List<byte[]> look, double limit, bool onlyJump = false)
        {
            bool[] jumps;
            from = Math.Max(0, from);
            if (onlyJump)
            {
                Between(from, Math.Min(duration, until), out jumps);
                if (!jumps.Contains(true)) return null;
            }
            List<byte[]> pictures = Between(from, Math.Min(duration, until + Compared[Compared.Length - 1] * Step), out jumps);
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
            for (int i = 0; i < scores.Count; i++) if (jumps[i] && scores[i] <= least + LeastAlike / 2) jump = i;
            if (jump >= 0) best = jump;
            else if (onlyJump) return null;
            return new Found(from + best * Picture, jump >= 0, pictures.Take(best + 1));
        }

        /// <summary>
        /// Before somebody can try again there is often something to wait for: that it is over, that it loads, a menu. On such a
        /// screen next to nothing moves. Where the first one begins of those that lie right before an attempt; null = there are
        /// none.
        /// </summary>
        /// <param name="before">Where the attempt before it begins: earlier than that there may be another screen like this one. Null: none is known.</param>
        double? WaitingBefore(Found f, double? before, CancellationToken cancel)
        {
            double earliest = before ?? Math.Max(0, f.At - LongestWait);
            // So many pictures lie in between, one Step apart.
            int all = (int)Math.Floor((f.At - earliest) / Step + 1e-6) + 1;
            List<byte[]> pictures = f.Earlier.Take(all).ToList();
            List<double> changes = new List<double>();
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                for (int i = changes.Count + 1; i < pictures.Count; i++) changes.Add(Distance(pictures[i - 1], pictures[i]));
                int over = FirstStill(changes);
                if (pictures.Count < all && pictures.Count - Math.Max(over, 0) <= MostMoving + LeastStill)
                {
                    Earlier(pictures, f.At, all);
                    continue;
                }
                // It has been there since nobody knows when.
                if (over < 0 || !before.HasValue && over == changes.Count) return null;
                // The last picture before it: the one after it may show the screen already.
                return Math.Max(earliest, f.At - (over + 1) * Step + Picture);
            }
        }

        /// <summary>Adds those of the second before, or of all the time in which nothing has moved.</summary>
        /// <param name="all">There are no more than so many.</param>
        void Earlier(List<byte[]> pictures, double begin, int all)
        {
            int count = pictures.Count, until = Math.Min(count + (int)Math.Round(1 / Step), all);
            byte[] last = pictures[count - 1];
            // A screen that looks the same a second before was there all the time.
            int still = moments.FindLastIndex(m => m <= begin - count * Step);
            if (still >= 0 && Distance(At(moments[still]), last) < Still)
            {
                while (still > 0 && moved[still] < Still) still--;
                int same = Math.Min(all, (int)Math.Floor((begin - moments[still]) / Step + 1e-6) + 1);
                for (int i = count; i < same; i++) pictures.Add(last);
                if (same > count) return;
            }
            byte[] first = At(begin - (until - 1) * Step);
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
