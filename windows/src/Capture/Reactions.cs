using System;
using Kadraj.App;
using Kadraj.Direction;

namespace Kadraj.Capture
{
    /// <summary>Somebody got loud, and it is over again.</summary>
    sealed class Reaction
    {
        /// <summary>Where it began, and where a clip of it ends: a little after it (100 ns units of the recording).</summary>
        public long From, Until;
        /// <summary>How much louder than usual (dB)</summary>
        public double Above;
    }

    /// <summary>How loud somebody speaks into their microphone (dB, 0 = as loud as possible).</summary>
    struct VoiceLevel
    {
        /// <summary>Half of what they say is louder than Usual, a fifth of it louder than Loud.</summary>
        public double Usual, Loud;
        /// <summary>For how long they were heard (seconds); 0 = nothing is known.</summary>
        public double Heard;

        public bool IsKnown { get { return Heard > 0; } }
    }

    /// <summary>
    /// Finds where somebody gets loud: much louder than they usually speak, and for longer than a bang on the desk takes.
    /// Knows only how loud it is, not what is said, and there is one rule for whatever is being played. Counts in steps.
    /// For one thread.
    /// </summary>
    sealed class ReactionRules
    {
        /// <summary>Seconds</summary>
        public const double Step = 0.05;

        /// <summary>How often each level was there. What is long ago counts less and less.</summary>
        internal sealed class Levels
        {
            const int Lowest = -90;
            readonly double[] counts = new double[131];
            readonly double growth;
            double next = 1, all;

            /// <param name="half">After so many others a level counts half as much.</param>
            public Levels(double half)
            {
                growth = Math.Pow(2, 1 / half);
            }

            public void Add(double level, double times = 1)
            {
                int i = Math.Max(0, Math.Min(counts.Length - 1, (int)Math.Round(level) - Lowest));
                counts[i] += next * times;
                all += next * times;
                next *= growth;
                if (next < 1e9) return;
                for (i = 0; i < counts.Length; i++) counts[i] /= next;
                all /= next;
                next = 1;
            }

            /// <summary>The level that this share of them does not reach (0 ... 1).</summary>
            public double At(double share)
            {
                double wanted = all * share;
                for (int i = 0; i < counts.Length; i++)
                {
                    if (counts[i] > 0 && counts[i] >= wanted) return Lowest + i - 0.5 + wanted / counts[i];
                    wanted -= counts[i];
                }
                return Lowest;
            }
        }

        const int Second = 20, Minute = 60 * Second;
        /// <summary>It is loud when so many of the last steps are: a word that is shouted, but no bang and no single loud syllable.</summary>
        const int Window = 16, Enough = 7;
        /// <summary>After so long without anything loud it is over, and a clip has shown what came of it.</summary>
        const int After = 3 * Second;
        /// <summary>
        /// Whoever is loud for so much of the last half minute does not shout. That is how loud they are now: somebody has
        /// turned up the microphone.
        /// </summary>
        const int Recent = 30 * Second, TooMuch = 5 * Second;
        /// <summary>What was heard before so much else counts half: how somebody speaks changes in the course of an evening.</summary>
        const int Memory = 2 * Minute;
        /// <summary>
        /// So much more than usual is loud (dB), and so much more than Loud. Between speaking and calling out loud lie about
        /// 15, between speaking and shouting 25.
        /// </summary>
        const double Louder = 11, LouderThanLoud = 7;
        /// <summary>
        /// Nothing gets louder than 0 dB. Whoever shouts into a microphone that is set too high comes close to that, and not
        /// much closer. But so much more than usual it has to be (dB), or it is always too loud.
        /// </summary>
        const double Highest = -8, Least = 8;

        readonly Levels all = new Levels(Minute), played = new Levels(Memory), echoes = new Levels(Memory);
        /// <summary>The voice, without what was loud.</summary>
        Levels speech = new Levels(Memory);
        /// <summary>The last half minute: the level of the voice (NaN = nobody spoke), and whether that was loud.</summary>
        readonly double[] voices = new double[Recent];
        readonly bool[] loud = new bool[Recent];
        int loudCount;
        readonly double[] powers = new double[Second / 2];
        /// <summary>How long a reaction may take before its clip is made anyway, and how far the ends of two clips are apart at least.</summary>
        readonly long longest, apart;
        long first = -1, last = -1, start, lastLoud, end = -1, notBefore, pressed = -1;
        /// <summary>For how many steps the voice was heard: before, and now.</summary>
        readonly double known;
        double heard;
        double echoed, top, raise;
        bool isLoud, isTaken;

        /// <summary>Somebody spoke in the last step.</summary>
        public bool IsSpeaking { get { return IsVoice(last); } }
        /// <summary>The first step of a shout that may still go on, and its last loud one so far; -1: there is none.</summary>
        public long LoudFrom { get { return isLoud ? start : -1; } }
        public long LoudUntil { get { return isLoud ? lastLoud : -1; } }

        /// <summary>For the tools: what it goes by at the moment (dB).</summary>
        public double Floor { get; private set; }
        public double Limit { get; private set; }
        /// <summary>How much of the sound of the computer comes back through the microphone (dB); null = not known.</summary>
        public double? Echo { get; private set; }

        /// <param name="kept">How long a clip is (seconds)</param>
        /// <param name="voice">What is known about the voice from earlier</param>
        public ReactionRules(double kept, VoiceLevel voice)
        {
            // Together not longer than a clip: then a reaction that has to wait for its clip is still in it.
            longest = (long)(Math.Min(12, kept * 0.6) * Second);
            apart = (long)(kept * 0.4 * Second);
            for (int i = 0; i < Recent; i++) voices[i] = double.NaN;
            if (!voice.IsKnown) return;
            // As if it had been heard for a while. What is heard from now on soon counts more.
            const int parts = 100;
            double spread = Math.Max(1, voice.Loud - voice.Usual);
            known = 20 * Second;
            for (int i = 0; i < parts; i++)
            {
                double share = (i + 0.5) / parts;
                speech.Add(voice.Usual + spread * (share < 0.5 ? (share - 0.5) * 4 : (share - 0.5) / 0.3), known / parts);
            }
        }

        /// <summary>What is known about the voice by now.</summary>
        public VoiceLevel Voice
        {
            get { return new VoiceLevel { Usual = speech.At(0.5), Loud = speech.At(0.8), Heard = heard / Second }; }
        }

        static double Decibels(double power)
        {
            return 10 * Math.Log10(power + 1e-9);
        }

        /// <summary>The user has made a clip themselves: what is loud right now is in it.</summary>
        public void Take(long at)
        {
            pressed = at;
            isTaken = isLoud;
            notBefore = at + apart;
        }

        void Keep(long at, double voice, bool isAbove)
        {
            long i = at % Recent;
            if (loud[i]) loudCount--;
            if (isAbove) loudCount++;
            loud[i] = isAbove;
            voices[i] = voice;
        }

        bool IsVoice(long at)
        {
            return at >= 0 && !double.IsNaN(voices[at % Recent]);
        }

        /// <summary>Forgets how loud the voice was, except for the last half minute.</summary>
        void LearnAnew(long at)
        {
            speech = new Levels(Memory);
            for (long i = Math.Max(0, at - Recent + 1); i <= at; i++) if (IsVoice(i)) speech.Add(voices[i % Recent]);
            Array.Clear(loud, 0, Recent);
            loudCount = 0;
        }

        /// <summary>The next step. Null, except where a reaction has come to its end; its times are steps.</summary>
        /// <param name="at">Which one it is. Some may be missing.</param>
        /// <param name="microphone">How loud the microphone is (mean square)</param>
        /// <param name="computer">The same for what the computer plays about that time</param>
        public Reaction Next(long at, double microphone, double computer)
        {
            if (first < 0) first = at;
            for (long i = Math.Max(last + 1, at - Recent + 1); i < at; i++) Keep(i, double.NaN, false);
            last = at;
            double level = Decibels(microphone), other = Decibels(computer);
            all.Add(level);
            Floor = all.At(0.15);

            // Loudspeakers: a loud game comes back through the microphone. By how much is seen where it is loud and nobody
            // speaks, so that is what the lower ones tell. With headphones on almost nothing comes back.
            if (other > -50)
            {
                played.Add(other);
                if (other >= played.At(0.9) - 12)
                {
                    echoes.Add(level - other);
                    echoed++;
                }
            }
            Echo = echoed >= 5 * Second ? (double?)echoes.At(0.25) : null;
            // Until that is known: better too careful.
            double echo = other + (Echo ?? -10);

            double usual = speech.At(0.5);
            raise = Math.Max(0, raise - 0.25 / Minute);
            Limit = Math.Max(usual + Least, Math.Min(Highest, Math.Max(usual + Louder, speech.At(0.8) + LouderThanLoud) + raise));
            bool isAbove = known + heard >= 3 * Second && at - first >= 10 * Second && level >= Limit && level >= echo + 8;
            Keep(at, level > Math.Max(Floor + 10, -65) && level > echo + 6 ? level : double.NaN, isAbove);
            int count = 0;
            for (long i = at - 9; i <= at; i++) if (IsVoice(i)) count++;
            // Whoever speaks says more than a syllable. Keys that are pressed click, and then there is nothing.
            if (count >= 8 && IsVoice(at) && !isAbove)
            {
                speech.Add(level);
                heard++;
            }

            count = 0;
            for (long i = Math.Max(end + 1, at - Window + 1); i <= at; i++)
                if (loud[i % Recent] && count++ == 0 && !isLoud) start = i;
            if (!isLoud && count >= Enough)
            {
                isLoud = true;
                isTaken = pressed >= start;
                lastLoud = at;
                top = 0;
            }
            if (loudCount > TooMuch)
            {
                LearnAnew(at);
                if (heard < 20 * Second && isLoud)
                {
                    // In the beginning, when nobody has said much yet: then it was no reaction.
                    isLoud = false;
                    end = at;
                }
            }
            powers[at % powers.Length] = microphone;
            if (!isLoud) return null;

            // A single loud syllable afterwards does not make it longer.
            if (isAbove && count >= Enough / 2) lastLoud = at;
            double sum = 0;
            foreach (double p in powers) sum += p;
            top = Math.Max(top, Decibels(sum / powers.Length) - usual);
            if (at - lastLoud < After && at - start < longest || at < notBefore && !isTaken) return null;

            isLoud = false;
            end = at;
            if (isTaken) return null;
            notBefore = at + apart;
            // The more often it happens, the louder it has to be: whoever shouts all the time only gets the best of it.
            raise = Math.Min(12, raise + 2);
            return new Reaction { From = start, Until = at, Above = top };
        }
    }

    /// <summary>
    /// Listens to a running recording for ReactionRules: to the microphone, and to the computer to know what of it only comes
    /// from the loudspeakers. Both are heard on threads of their own.
    /// </summary>
    sealed class ReactionListener
    {
        const int Rate = 48000;
        const long Length = (long)(RecordingClock.Second * ReactionRules.Step);
        /// <summary>A step is judged so many steps later, when the computer is sure to have been heard as well.</summary>
        const int Late = 4;
        const int Kept = 64;

        /// <summary>
        /// Measures how loud a sound is, step by step. Only where voices are: the hum of a fan and the blow on a desk are
        /// lower, the clicking of keys is higher.
        /// </summary>
        sealed class Meter
        {
            readonly double[] low, high;
            double lowX1, lowX2, lowY1, lowY2, highX1, highX2, highY1, highY2;
            readonly double[] powers = new double[Kept];
            readonly long[] steps = new long[Kept];
            double sum;
            int count;

            /// <summary>The step that is being measured.</summary>
            public long Current { get; private set; }

            public Meter()
            {
                high = Filter(200, true);
                low = Filter(4000, false);
                Current = -1;
                for (int i = 0; i < Kept; i++) steps[i] = -1;
            }

            /// <summary>A Butterworth filter of the second order.</summary>
            static double[] Filter(double frequency, bool isHighPass)
            {
                double w = 2 * Math.PI * frequency / Rate, cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
                double b = isHighPass ? 1 + cos : 1 - cos;
                return new[] { b / 2 / a0, (isHighPass ? -b : b) / a0, -2 * cos / a0, (1 - alpha) / a0 };
            }

            double Pass(double x)
            {
                double y = high[0] * (x + highX2) + high[1] * highX1 - high[2] * highY1 - high[3] * highY2;
                highX2 = highX1;
                highX1 = x;
                highY2 = highY1;
                highY1 = Math.Abs(y) < 1e-12 ? 0 : y;       // numbers next to nothing are slow
                double z = low[0] * (y + lowX2) + low[1] * lowX1 - low[2] * lowY1 - low[3] * lowY2;
                lowX2 = lowX1;
                lowX1 = y;
                lowY2 = lowY1;
                lowY1 = Math.Abs(z) < 1e-12 ? 0 : z;
                return z;
            }

            public void Hear(float[] samples, int frames, int channels, long position)
            {
                for (int i = 0; i < frames; )
                {
                    long time = position + i * RecordingClock.Second / Rate;
                    if (time < 0)
                    {
                        i++;
                        continue;
                    }
                    long step = time / Length;
                    if (step != Current)
                    {
                        Complete();
                        Current = step;
                    }
                    int end = (int)Math.Min(frames, i + 1 + ((step + 1) * Length - 1 - time) * Rate / RecordingClock.Second);
                    for (; i < end; i++)
                    {
                        double x = 0;
                        for (int c = 0; c < channels; c++) x += samples[i * channels + c];
                        x = Pass(x / channels);
                        sum += x * x;
                        count++;
                    }
                }
            }

            void Complete()
            {
                // A few samples at the edge of a gap say nothing.
                if (Current >= 0 && count >= Rate * ReactionRules.Step / 4)
                {
                    steps[Current % Kept] = Current;
                    powers[Current % Kept] = sum / count;
                }
                sum = 0;
                count = 0;
            }

            /// <summary>The mean square of a step that is complete; null = nothing was heard then.</summary>
            public double? At(long step)
            {
                return step >= 0 && steps[step % Kept] == step ? (double?)powers[step % Kept] : null;
            }
        }

        readonly object sync = new object();
        readonly ReactionRules rules;
        readonly Meter microphone = new Meter(), computer = new Meter();
        /// <summary>The first step that has not been judged yet.</summary>
        long next;
        bool hasFailed;

        /// <summary>On a thread of the sound.</summary>
        public event Action<Reaction> Reacted;
        /// <summary>Every step that was heard, right after it was judged. On a thread of the sound, which waits: only for taking notes.</summary>
        public Action<HeardStep> Judged;

        public ReactionListener(double kept, VoiceLevel voice)
        {
            rules = new ReactionRules(kept, voice);
        }

        public VoiceLevel Voice { get { lock (sync) return rules.Voice; } }

        /// <summary>For the tools: what it goes by. Only while nobody else listens.</summary>
        internal ReactionRules Rules { get { return rules; } }

        /// <summary>The user has made a clip themselves, up to this position.</summary>
        public void Take(long position)
        {
            lock (sync) rules.Take(position / Length);
        }

        public void HearComputer(float[] samples, int frames, int channels, long position)
        {
            if (hasFailed) return;
            try
            {
                lock (sync) computer.Hear(samples, frames, channels, position);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        public void HearMicrophone(float[] samples, int frames, int channels, long position)
        {
            if (hasFailed) return;
            try
            {
                Reaction found = null;
                lock (sync)
                {
                    microphone.Hear(samples, frames, channels, position);
                    next = Math.Max(next, microphone.Current - Kept + 1);
                    for (; next < microphone.Current - Late; next++)
                    {
                        double? voice = microphone.At(next);
                        if (!voice.HasValue) continue;
                        double played = 0;
                        // Loudspeakers without a wire take their time, and a room echoes.
                        for (long i = next - 6; i <= next + 1; i++) played = Math.Max(played, computer.At(i) ?? 0);
                        found = rules.Next(next, voice.Value, played) ?? found;
                        if (Judged != null)
                            Judged(new HeardStep { At = next, Speaks = rules.IsSpeaking, LoudFrom = rules.LoudFrom, LoudUntil = rules.LoudUntil, Computer = computer.At(next) ?? 0 });
                    }
                }
                Action<Reaction> reacted = Reacted;
                if (found == null || reacted == null) return;
                found.From *= Length;
                found.Until = (found.Until + 1) * Length;
                reacted(found);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The recording matters more than what is heard in it: after a mistake nobody listens any more.</summary>
        void Fail(Exception e)
        {
            hasFailed = true;
            CrashLog.Write(e);
        }
    }
}
