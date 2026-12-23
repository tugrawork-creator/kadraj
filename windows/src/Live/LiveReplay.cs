using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Live
{
    enum ReplayState
    {
        /// <summary>There is no stream, or not enough of it yet.</summary>
        None,
        Can,
        /// <summary>It is shown, or will be in a moment.</summary>
        Runs
    }

    /// <summary>
    /// One key, and viewers see the last seconds once more, slowly; then the stream goes on with what happens by then.
    ///
    /// It shows the pictures that were sent, as the encoder made them. So nothing has to be drawn or noted for it before the
    /// user wants one, and nobody gets to see anything that they had not seen already: what the shield has covered is covered
    /// in them. They stay in memory. After a pause, or when the user has taken back a permission, only what came later counts.
    ///
    /// The computer's sound comes with it, an octave lower; the microphone stays live, so that the user can talk about it.
    /// Times are those of the stream, 100 ns. Pictures and Step belong to the thread that draws, Mix to that of the sound.
    /// </summary>
    sealed class LiveReplay : IDisposable
    {
        const long Second = RecordingClock.Second;
        /// <summary>So much is shown, and so many times slower.</summary>
        public const double Length = 4, Slower = 2;
        /// <summary>Less is not worth it.</summary>
        const long Least = Second;
        /// <summary>The key is pressed when it has happened; what follows right after it belongs to it.</summary>
        const long After = Second / 5;
        const long Fade = Second / 4;
        const int Rate = AudioEncoder.Rate;
        /// <summary>Frames of sound that are kept: the replay lags more and more behind.</summary>
        const int Frames = Rate * 14;

        enum State { Idle, Waiting, Making, Showing }

        /// <summary>When it is shown, and from where on.</summary>
        sealed class Plan { public long Start, End, From; }

        sealed class Film : IDisposable
        {
            public VideoReader Reader;
            public long Key;
            /// <summary>Of its pictures, one after the other</summary>
            public long[] Times;
            public void Dispose() { Reader.Dispose(); }
        }

        readonly Gpu gpu;
        readonly int width, height;
        readonly long interval;
        readonly object gate = new object();
        readonly Backlog kept = new Backlog(14 * Second, 40 << 20, 1 << 20);
        byte[] configuration, ready;
        readonly float[] heard = new float[Frames * 2];
        State state;
        bool isCancelled;
        /// <summary>What came before that is not shown again.</summary>
        long clean;
        long from, until;
        volatile Plan plan;
        Task<Film> making;
        Film film;
        Resampler resampler;
        /// <summary>The picture of the moment and the next one: in between both are seen, which makes the movement smooth.</summary>
        Surface first, second, badge;
        /// <summary>Milliseconds that the last one took to make: until the sign was painted, the film written, opened, and its first picture there</summary>
        internal readonly double[] Took = new double[4];
        readonly Task painted;
        byte[] sign;
        int signWidth, signHeight;
        int shown;

        public LiveReplay(Gpu gpu, int width, int height, int fps)
        {
            this.gpu = gpu;
            this.width = width;
            this.height = height;
            interval = Second / fps;
            // The first letters that a program draws take a while, and the user does not want to wait when it matters.
            painted = Task.Run(delegate { sign = Paint(height, out signWidth, out signHeight); });
        }

        /// <summary>A replay is on its way or running. Any thread.</summary>
        public bool IsBusy { get { lock (gate) return state != State.Idle && !isCancelled; } }

        /// <summary>Whether there is enough to show. Any thread.</summary>
        public bool CanBegin(long now) { lock (gate) return state == State.Idle && configuration != null && now + After - clean >= Least; }

        /// <summary>The user wants to have one, or not any longer. Any thread.</summary>
        /// <param name="now">The time of the stream, however long it is until that is sent</param>
        /// <returns>False: there is nothing to show yet</returns>
        public bool Press(long now)
        {
            lock (gate)
            {
                if (state != State.Idle)
                {
                    isCancelled = true;
                    return true;
                }
                if (!CanBegin(now)) return false;
                until = now + After;
                from = Math.Max(until - (long)(Length * Second), clean);
                isCancelled = false;
                state = State.Waiting;
                return true;
            }
        }

        /// <summary>A picture that was sent. On the thread of the encoder.</summary>
        public void Keep(Packet p)
        {
            bool isKey;
            byte[] found;
            int size = Bitstream.ToLengthPrefixed(p, VideoCodec.H264, ref ready, out isKey, out found);
            if (configuration == null)
            {
                if (found == null || !isKey) return;
                lock (gate) configuration = found;
            }
            kept.Add(ready, size, p.Time, isKey);
        }

        /// <summary>Nothing of what was sent until now may be shown again, and what is just being shown ends at once.</summary>
        /// <param name="until">Later than now: up to there nothing will be sent either, it is known already.</param>
        public void Forget(long now, long until)
        {
            lock (gate)
            {
                clean = Math.Max(clean, Math.Max(now, until) + 1);
                if (state == State.Idle) return;
                if (state == State.Waiting && this.until - clean >= Least)
                {
                    // Pressed after it: what the user wants to show is still to come.
                    from = Math.Max(from, clean);
                    return;
                }
                isCancelled = true;
                Plan p = plan;
                if (state == State.Showing && p.End > now) plan = new Plan { Start = p.Start, From = p.From, End = now };
            }
        }

        /// <summary>Before every picture</summary>
        public void Step(long now)
        {
            try
            {
                Advance(now);
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                Leave(now);
            }
        }

        void Advance(long now)
        {
            State at;
            bool cancelled;
            lock (gate)
            {
                at = state;
                cancelled = isCancelled;
            }
            if (at == State.Waiting)
            {
                if (cancelled || now > until + 3 * Second) Leave(now);
                else if (now >= until && kept.Newest >= until - 2 * interval)
                {
                    long a, b = until;
                    lock (gate) a = from;
                    making = Task.Run(() => Make(a, b));
                    lock (gate) state = State.Making;
                }
            }
            else if (at == State.Making && making.IsCompleted)
            {
                Task<Film> made = making;
                making = null;
                film = made.Result;
                if (cancelled || film == null)
                {
                    Leave(now);
                    return;
                }
                if (first == null)
                {
                    resampler = new Resampler(gpu);
                    first = gpu.CreateCanvas(width, height);
                    second = gpu.CreateCanvas(width, height);
                    badge = gpu.CreatePicture(sign, signWidth, signHeight);
                }
                shown = -1;
                long begins = film.Times.First(t => t >= from), ends = film.Times[film.Times.Length - 1];
                plan = new Plan { Start = now, From = begins, End = now + (long)((ends - begins) * Slower) };
                lock (gate) state = State.Showing;
            }
            else if (at == State.Showing)
            {
                Plan p = plan;
                if (cancelled && p.End > now + Fade) plan = p = new Plan { Start = p.Start, From = p.From, End = now + Fade };
                if (now >= p.End) Leave(now);
            }
        }

        /// <summary>Nobody wants to see a replay of the replay.</summary>
        void Leave(long now)
        {
            if (film != null) film.Dispose();
            film = null;
            lock (gate)
            {
                Plan p = plan;
                if (p != null && p.End > now) plan = new Plan { Start = p.Start, From = p.From, End = now };
                if (state == State.Showing) clean = Math.Max(clean, now);
                state = State.Idle;
                isCancelled = false;
            }
        }

        /// <summary>How much of it is seen, 0 ... 1</summary>
        static double Part(Plan p, double time)
        {
            return p == null ? 0 : Math.Max(0, Math.Min(1, Math.Min(time - p.Start, p.End - time) / Fade));
        }

        /// <summary>Nothing of the live picture is seen: it need not be drawn.</summary>
        public bool Covers(long now)
        {
            return film != null && Part(plan, now) >= 1;
        }

        /// <summary>Draws over the live picture, if there is something.</summary>
        public void Draw(Surface canvas, long now)
        {
            if (film == null) return;
            double part = Part(plan, now);
            if (part <= 0) return;
            try
            {
                double at = plan.From + (now - plan.Start) / Slower;
                int i = Array.BinarySearch(film.Times, (long)at);
                if (i < 0) i = Math.Max(0, ~i - 1);
                int next = Math.Min(i + 1, film.Times.Length - 1);
                if (shown < 0 || i != shown)
                {
                    if (shown >= 0 && i == shown + 1)
                    {
                        Surface old = first;
                        first = second;
                        second = old;
                    }
                    else Load(i, first);
                    Load(next, second);
                    shown = i;
                }
                double over = next == i ? 0 : Math.Max(0, Math.Min(1, (at - film.Times[i]) / (film.Times[next] - film.Times[i])));
                lock (gpu.Sync)
                {
                    gpu.Begin(canvas.Target, width, height);
                    // One over the other: what is left of the first one is its part.
                    double top = part * over;
                    if (top < 1) Put(first, 0, 0, part * (1 - over) / (1 - top));
                    Put(second, 0, 0, top);
                    Put(badge, Math.Round(height * 0.035), Math.Round(height * 0.035), part);
                    gpu.End();
                }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                Leave(now);
            }
        }

        void Load(int i, Surface into)
        {
            // Half a millisecond: times in films are rounded.
            VideoPicture p = film.Reader.At((film.Times[i] - film.Key) / (double)Second + 0.0005);
            if (p == null) throw new InvalidOperationException("Replay");
            resampler.Draw(p, into);
        }

        void Put(Surface picture, double left, double top, double opacity)
        {
            if (opacity <= 0) return;
            Constants c = new Constants();
            c.SetCanvas(width, height);
            c.Quad = new Float4(left, top, left + picture.Width, top + picture.Height);
            c.A = new Float4(1.0 / picture.Width, 1.0 / picture.Height, -left / picture.Width, -top / picture.Height);
            c.B = new Float4(opacity, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, picture.View);
        }

        /// <summary>A film in memory of what was sent then; null: there is none any more.</summary>
        Film Make(long from, long until)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            painted.Wait();
            Took[0] = watch.Elapsed.TotalMilliseconds;
            long key = kept.KeyBefore(from);
            if (key < 0) return null;
            List<Backlog.Piece> pieces = kept.Take(key, until);
            try
            {
                if (pieces.Count == 0 || pieces.Count(p => p.Time >= from) < 2) return null;
                MemoryStream bytes = new MemoryStream();
                using (Mp4Writer w = Mp4Writer.InMemory(bytes))
                {
                    Mp4Writer.Track t = w.AddVideo(VideoCodec.H264, width, height, configuration);
                    byte[] piece = null;
                    foreach (Backlog.Piece p in pieces)
                    {
                        Memory.Grow(ref piece, p.Length);
                        p.CopyTo(piece);
                        w.WriteReady(t, piece, p.Length, p.Time - key, p.IsKey);
                    }
                    w.Finish((pieces[pieces.Count - 1].Time + interval - key) / (double)Second);
                }
                Took[1] = watch.Elapsed.TotalMilliseconds;
                Film f = new Film { Key = key, Times = pieces.Select(p => p.Time).ToArray(), Reader = new VideoReader(gpu, bytes.ToArray()) };
                try
                {
                    Took[2] = watch.Elapsed.TotalMilliseconds;
                    // What comes before the first one is decoded here, and not while the stream waits for it.
                    f.Reader.At((f.Times.First(t => t >= from) - key) / (double)Second + 0.0005);
                    Took[3] = watch.Elapsed.TotalMilliseconds;
                }
                catch
                {
                    f.Dispose();
                    throw;
                }
                return f;
            }
            finally
            {
                kept.Release(pieces);
            }
        }

        /// <summary>Puts together what is heard: the voice as it is, and the computer's sound, or that of the replay.</summary>
        /// <param name="mixed">Has the voice; gets everything. Two channels</param>
        /// <param name="at">The first frame, in frames of the stream</param>
        public void Mix(float[] mixed, float[] computer, int frames, long at)
        {
            Plan p = plan;
            for (int i = 0; i < frames; i++)
            {
                int slot = (int)((at + i) % Frames) * 2;
                heard[slot] = computer[2 * i];
                heard[slot + 1] = computer[2 * i + 1];
            }
            for (int i = 0; i < frames; i++)
            {
                double time = (at + i) * (double)Second / Rate;
                float part = (float)Part(p, time), left = computer[2 * i] * (1 - part), right = computer[2 * i + 1] * (1 - part);
                if (part > 0)
                {
                    double then = (p.From + (time - p.Start) / Slower) * Rate / Second;
                    long frame = (long)then;
                    float f = (float)(then - frame);
                    // Not from what is overwritten already, however late this comes
                    if (frame >= 0 && frame > at + frames - Frames)
                    {
                        int a = (int)(frame % Frames) * 2, b = (int)((frame + 1) % Frames) * 2;
                        left += (heard[a] + (heard[b] - heard[a]) * f) * part;
                        right += (heard[a + 1] + (heard[b + 1] - heard[a + 1]) * f) * part;
                    }
                }
                // Two loud sources must not wrap around.
                mixed[2 * i] = Math.Max(-1, Math.Min(1, mixed[2 * i] + left));
                mixed[2 * i + 1] = Math.Max(-1, Math.Min(1, mixed[2 * i + 1] + right));
            }
        }

        /// <summary>Tells viewers that this is not live. For a picture that is so high.</summary>
        internal static byte[] Paint(int height, out int width, out int high)
        {
            byte[] pixels = null;
            int w = 0, h = 0;
            Thread painter = new Thread(delegate()
            {
                double size = height * 0.03, tall = Math.Ceiling(height * 0.062);
                FormattedText sign = Letters(Glyph.History, new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontWeights.Normal, size), word = Letters(Text.Get("Tekrar"), new FontFamily("Segoe UI"), FontWeights.SemiBold, size);
                double wide = Math.Ceiling(tall * 0.8 + sign.Width + size * 0.45 + word.Width);
                DrawingVisual visual = new DrawingVisual();
                using (DrawingContext d = visual.RenderOpen())
                {
                    d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD9, 0x1B, 0x1B, 0x24)), null, new Rect(0, 0, wide, tall), tall / 2, tall / 2);
                    d.DrawText(sign, new Point(tall * 0.4, (tall - sign.Height) / 2));
                    d.DrawText(word, new Point(tall * 0.4 + sign.Width + size * 0.45, (tall - word.Height) / 2));
                }
                w = (int)wide;
                h = (int)tall;
                RenderTargetBitmap bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                pixels = new byte[w * h * 4];
                bitmap.CopyPixels(pixels, w * 4, 0);
            });
            painter.SetApartmentState(ApartmentState.STA);
            painter.IsBackground = true;
            painter.Start();
            painter.Join();
            width = w;
            high = h;
            return pixels;
        }

        static FormattedText Letters(string text, FontFamily family, FontWeight weight, double size)
        {
            return new FormattedText(text, Text.Culture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1);
        }

        /// <summary>When nobody draws any more</summary>
        public void Dispose()
        {
            if (making != null)
            {
                try
                {
                    film = making.Result;
                }
                catch (AggregateException) { }
                making = null;
            }
            if (film != null) film.Dispose();
            film = null;
            kept.Dispose();
            foreach (Surface s in new[] { first, second, badge }) if (s != null) s.Dispose();
            if (resampler != null) resampler.Dispose();
            first = second = badge = null;
            resampler = null;
        }
    }
}
