using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kadraj.App;

namespace Kadraj.Capture
{
    /// <summary>
    /// Everything that the computer plays, on whatever output: the usual one, and those that belong to it (OtherOutputs). The film
    /// gets them as one sound, a stream each by itself, because it cannot wait for the slowest.
    /// </summary>
    sealed class ComputerSound : IDisposable
    {
        /// <summary>For tests: files in place of outputs and programs</summary>
        internal static Func<string, SoundCapture.Receiver, SoundCapture> OpenDevice = SoundCapture.Output;
        internal static Func<uint, SoundCapture.Receiver, SoundCapture> OpenChat = SoundCapture.OfProgram;
        internal static Func<SoundCapture.Receiver, SoundCapture> OpenUsual = SoundCapture.Computer;
        internal static Func<SoundCapture, string> DeviceOf = c => c.Device;

        sealed class Ear
        {
            /// <summary>An output, or null: a chat</summary>
            public string Device;
            public uint Chat;
            public SoundCapture Capture;
            public long Opened;
            /// <summary>The usual one hears the same now.</summary>
            public bool IsDouble;
        }

        readonly SoundBlend blend;
        readonly Action<object, float[], int, long> others;
        readonly SoundCapture usual;
        readonly List<Ear> ears = new List<Ear>();
        /// <summary>What did not want to be opened, or not for long, is not asked again all the time: until when (100 ns units).</summary>
        const long Pause = 10 * RecordingClock.Second;
        readonly Dictionary<string, long> refused = new Dictionary<string, long>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;

        /// <param name="film">All of it</param>
        /// <param name="usual">What is played on the usual output, at once</param>
        /// <param name="others">What another one plays, at once: always the same object for the same one, samples of two channels, frames, time</param>
        public ComputerSound(SoundCapture.Receiver film, SoundCapture.Receiver usual, Action<object, float[], int, long> others)
        {
            this.others = others;
            blend = new SoundBlend(film);
            this.usual = OpenUsual(delegate(float[] samples, int frames, long time, bool jumped)
            {
                usual(samples, frames, time, jumped);
                blend.Usual(samples, frames, time, jumped);
            });
            thread = new Thread(Run) { IsBackground = true, Name = "Other outputs" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        void Run()
        {
            try
            {
                string before = null;
                bool isWaiting = false;
                for (int i = 0; ; i++)
                {
                    // Follow at once when the user takes another output: until then something is heard twice, or not at all.
                    string device = DeviceOf(usual);
                    bool hasMoved = device != null && before != null && device != before;
                    if (device != null) before = device;
                    if (hasMoved) OtherOutputs.Forget();
                    if (hasMoved || isWaiting || i % 4 == 0) isWaiting = Tend();
                    if (stop.WaitOne(250)) return;
                    blend.Tend();
                }
            }
            catch (Exception e)
            {
                // The usual output goes on.
                CrashLog.Write(e);
            }
        }

        /// <returns>Whether it should look again soon, see OtherOutputs.Choice.</returns>
        bool Tend()
        {
            // An old answer still names the output that has just gone.
            if (ears.Exists(e => e.Capture.Failure != 0)) OtherOutputs.Forget();
            OtherOutputs.Choice now = OtherOutputs.Look();
            long time = RecordingClock.Now;
            for (int i = ears.Count - 1; i >= 0; i--)
            {
                Ear e = ears[i];
                if (e.Capture.Failure == 0 && (e.Device != null ? now.Devices.Contains(e.Device) : now.Chats.Contains(e.Chat))) continue;
                // One that has run was only away for a moment: other headphones, another format.
                if (e.Capture.Failure != 0 && time - e.Opened < Pause) refused[e.Device ?? e.Chat.ToString()] = time + Pause;
                ears.RemoveAt(i);
                e.Capture.Dispose();
                blend.Leave(e);
            }
            // Whatever went away in between is opened at once when it comes back.
            foreach (string gone in refused.Keys.Where(k => !now.Devices.Contains(k) && !now.Chats.Exists(c => c.ToString() == k)).ToList()) refused.Remove(gone);
            foreach (string device in now.Devices) if (!ears.Exists(e => e.Device == device)) Open(new Ear { Device = device }, time);
            foreach (uint chat in now.Chats) if (!ears.Exists(e => e.Device == null && e.Chat == chat)) Open(new Ear { Chat = chat }, time);
            return now.IsWaiting;
        }

        void Open(Ear e, long now)
        {
            long until;
            if (refused.TryGetValue(e.Device ?? e.Chat.ToString(), out until) && now < until) return;
            e.Opened = now;
            SoundCapture.Receiver receiver = delegate(float[] samples, int frames, long time, bool jumped)
            {
                bool wasDouble = e.IsDouble;
                e.IsDouble = e.Device != null && e.Device == DeviceOf(usual);
                if (e.IsDouble)
                {
                    if (!wasDouble) blend.Leave(e);
                    return;
                }
                others(e, samples, frames, time);
                blend.Other(e, samples, frames, time, jumped);
            };
            e.Capture = e.Device != null ? OpenDevice(e.Device, receiver) : OpenChat(e.Chat, receiver);
            ears.Add(e);
        }

        /// <summary>
        /// So long nothing may come although something is played (100 ns units): the film gets it when all of them have said what
        /// they play, and only the next Tend may notice that nobody says anything any more.
        /// </summary>
        public long Delay { get { return blend.IsBlending ? 3 * RecordingClock.Second / 2 : 0; } }

        /// <summary>What was still on its way comes before this returns.</summary>
        public void Dispose()
        {
            stop.Set();
            if (Thread.CurrentThread != thread) thread.Join(5000);
            foreach (Ear e in ears) e.Capture.Dispose();
            ears.Clear();
            usual.Dispose();
            blend.Finish();
        }
    }

    /// <summary>
    /// Makes one sound of several that begin and end when they like (48 kHz, two channels). As long as there is only the usual one,
    /// it goes through untouched and at once. With another one beside it each piece waits until all of them have said what they
    /// play at that time, but not longer than Patience: a busy computer hands the pieces over late. Any thread.
    /// </summary>
    sealed class SoundBlend
    {
        const int Rate = 48000, Length = Rate * 3;
        /// <summary>Samples: nobody is waited for longer. Whoever has sent nothing for so long plays nothing.</summary>
        const int Patience = Rate;
        /// <summary>Samples: a hole from this size on stays one. Smaller ones come from devices that count a bit faster or slower, see MovieFile.</summary>
        const int Jump = Rate * 40 / 1000, Drift = Rate / 1000;
        /// <summary>Samples: somebody who begins to play has so much time to say so.</summary>
        const int Grace = Rate * 30 / 1000;
        /// <summary>Samples: so long after the last piece of another one the usual one goes through again.</summary>
        const int Alone = Rate * 2;
        /// <summary>After something that was too loud, each piece may be so much louder than the one before. See Surround.</summary>
        const float Recovery = 1.003f;

        sealed class Source
        {
            /// <summary>Where its next sample goes; -1: nobody knows</summary>
            public long At = -1;
            /// <summary>When its last piece came</summary>
            public long Came;
            public double Off;
        }

        readonly SoundCapture.Receiver receiver;
        readonly object gate = new object();
        readonly Source usual = new Source();
        readonly Dictionary<object, Source> others = new Dictionary<object, Source>();
        readonly float[] ring = new float[Length * 2];
        float[] piece = new float[0];
        /// <summary>The next sample that goes out, and the end of what has gone in, in samples of the computer's clock.</summary>
        long read, top;
        long lastOther;
        bool isBlending, isOver;
        float gain = 1;

        /// <summary>Whether one has to wait for the others.</summary>
        public bool IsBlending { get { lock (gate) return isBlending; } }

        /// <summary>For tests, in which time passes as they like</summary>
        internal Func<long> Now = () => RecordingClock.Now;

        public SoundBlend(SoundCapture.Receiver receiver)
        {
            this.receiver = receiver;
        }

        /// <summary>100 ns in samples</summary>
        static long Samples(long time) { return time * 3 / 625; }

        public void Usual(float[] samples, int frames, long time, bool jumped)
        {
            lock (gate)
            {
                if (isOver) return;
                if (!isBlending)
                {
                    read = usual.At = Samples(time) + frames;
                    usual.Came = Samples(Now());
                    receiver(samples, frames, time, jumped);
                    return;
                }
                Put(usual, samples, frames, time, jumped);
                Give(false);
            }
        }

        /// <param name="who">Always the same one for the same source</param>
        public void Other(object who, float[] samples, int frames, long time, bool jumped)
        {
            lock (gate)
            {
                if (isOver) return;
                lastOther = Samples(Now());
                if (!isBlending)
                {
                    isBlending = true;
                    usual.Off = 0;
                    // What the film has already stays as it is. The next piece of the usual one may still be on its way.
                    if (usual.At < 0 || lastOther - usual.Came >= Patience)
                    {
                        usual.At = -1;
                        read = Samples(time);
                    }
                    top = read;
                    others.Clear();
                    gain = 1;
                }
                Source s;
                if (!others.TryGetValue(who, out s)) others.Add(who, s = new Source());
                Put(s, samples, frames, time, jumped);
                Give(false);
            }
        }

        /// <summary>It is not heard any more.</summary>
        public void Leave(object who)
        {
            lock (gate) others.Remove(who);
        }

        /// <summary>Call regularly: when everybody is silent, nobody else hands on what is left.</summary>
        public void Tend()
        {
            lock (gate)
            {
                if (!isBlending || isOver) return;
                bool isAlone = Samples(Now()) - lastOther > Alone;
                Give(isAlone);
                if (isAlone) isBlending = false;
            }
        }

        /// <summary>Everything that is left. Nothing comes afterwards.</summary>
        public void Finish()
        {
            lock (gate)
            {
                if (isBlending) Give(true);
                isOver = true;
            }
        }

        void Put(Source s, float[] samples, int frames, long time, bool jumped)
        {
            s.Came = Samples(Now());
            long wanted = Samples(time);
            double late = wanted - s.At;
            if (s.At < 0 || late > Jump || jumped && late > Drift * 5)
            {
                s.At = wanted;
                s.Off = 0;
            }
            // That was there already.
            else if (late < -Jump) return;
            else s.Off += (late - s.Off) * 0.02;
            // One sample more or less now and then keeps devices in step that count differently, inaudibly.
            int step = frames < 100 ? 0 : s.Off > Drift ? 1 : s.Off < -Drift ? -1 : 0, count = frames + step;
            s.Off -= step;
            // More than fits waits when the computer had no time for a while.
            if (s.At + count > read + Length) Give(s.At + count - Length);
            for (int i = 0; i < count; i++, s.At++)
            {
                if (s.At < read || s.At >= read + Length) continue;
                int to = (int)(s.At % Length) * 2;
                if (step == 0)
                {
                    ring[to] += samples[i * 2];
                    ring[to + 1] += samples[i * 2 + 1];
                    continue;
                }
                double x = i * (frames - 1.0) / (count - 1);
                int a = Math.Min((int)x, frames - 2) * 2;
                float f = (float)(x - a / 2);
                ring[to] += samples[a] * (1 - f) + samples[a + 2] * f;
                ring[to + 1] += samples[a + 1] * (1 - f) + samples[a + 3] * f;
            }
            top = Math.Max(top, s.At);
        }

        /// <param name="all">Nobody is waited for.</param>
        void Give(bool all)
        {
            if (all)
            {
                Give(top);
                return;
            }
            long now = Samples(Now()), until = now - Grace;
            foreach (Source s in others.Values.Concat(new[] { usual }))
                if (s.At >= 0 && now - s.Came < Patience) until = Math.Min(until, s.At);
            // Where everybody is silent the time goes on nevertheless, but a piece may still be on its way.
            if (until > top) until = Math.Max(top, now - Patience);
            Give(Math.Max(until, now - Patience));
        }

        void Give(long until)
        {
            while (read < until)
            {
                int frames = (int)Math.Min(Rate / 100, until - read), at = (int)(read % Length);
                frames = Math.Min(frames, Length - at);
                if (piece.Length < frames * 2) piece = new float[Rate / 100 * 2];
                Array.Copy(ring, at * 2, piece, 0, frames * 2);
                Array.Clear(ring, at * 2, frames * 2);
                Soften(frames);
                long time = (read * 625 + 2) / 3;
                read += frames;
                receiver(piece, frames, time, false);
            }
        }

        /// <summary>Two sounds together can be louder than the film can take.</summary>
        void Soften(int frames)
        {
            float loudest = 0;
            for (int i = 0; i < frames * 2; i++) loudest = Math.Max(loudest, Math.Abs(piece[i]));
            if (loudest <= 1 && gain == 1) return;
            float from = gain, to = Math.Min(Math.Min(1, gain * Recovery), loudest > 1 ? 1 / loudest : 1);
            int way = to < from ? Math.Min(frames, 48) : frames;
            for (int i = 0; i < frames; i++)
            {
                float g = i < way ? from + (to - from) * (i + 1) / way : to;
                piece[i * 2] = Math.Max(-1, Math.Min(1, piece[i * 2] * g));
                piece[i * 2 + 1] = Math.Max(-1, Math.Min(1, piece[i * 2 + 1] * g));
            }
            gain = to;
        }
    }
}
