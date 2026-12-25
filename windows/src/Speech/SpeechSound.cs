using System;
using System.Collections.Generic;
using System.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Speech
{
    /// <summary>
    /// The audible parts of a recording one after the other, as the recognition gets them. Where something was cut out of
    /// the video there is only a short silence: nobody needs to hear the rest, or to pay for it.
    /// Counts in steps of SpeechSound.Step.
    /// </summary>
    sealed class Tape
    {
        /// <summary>The longest silence between two parts (steps)</summary>
        const int Silence = 100;
        /// <summary>Words may be heard this much later than they were said (steps).</summary>
        const int Late = 20;

        /// <summary>Count steps of the recording from Start on, which are at the place At of the tape.</summary>
        public struct Piece
        {
            public int At, Start, Count;
        }

        public readonly List<Piece> Pieces = new List<Piece>();
        public int Length { get; private set; }

        /// <summary>What it has of the recording.</summary>
        public List<Passage> Parts { get { return Pieces.ConvertAll(p => new Passage { Start = p.Start * SpeechSound.Step, End = (p.Start + p.Count) * SpeechSound.Step }); } }

        Tape() { }

        /// <param name="parts">In order, not overlapping</param>
        /// <param name="steps">How many the recording has</param>
        public Tape(List<Passage> parts, int steps)
        {
            int last = 0;
            foreach (Passage p in parts)
            {
                int start = Math.Max(last, (int)Math.Floor(p.Start / SpeechSound.Step + 1e-6)), end = Math.Min(steps, (int)Math.Ceiling(p.End / SpeechSound.Step - 1e-6));
                if (end <= start) continue;
                if (Pieces.Count > 0) Length += Math.Min(Silence, start - last);
                Pieces.Add(new Piece { At = Length, Start = start, Count = end - start });
                Length += end - start;
                last = end;
            }
        }

        /// <summary>Several tapes, none of them longer than this; they end where it is quiet.</summary>
        /// <param name="power">Of every step of the recording</param>
        /// <param name="shortest">All but the last one are at least this long; 0 = nearly as long as they may be.</param>
        public List<Tape> Split(float[] power, int longest, int shortest = 0)
        {
            if (shortest == 0) shortest = longest / 6 * 5;
            List<Tape> tapes = new List<Tape>();
            int from = 0;
            while (Length - from > longest)
            {
                int to = Calmest(power, from + shortest, from + longest);
                tapes.Add(Part(from, to));
                from = to;
            }
            tapes.Add(from == 0 ? this : Part(from, Length));
            return tapes;
        }

        Tape Part(int from, int to)
        {
            Tape t = new Tape { Length = to - from };
            foreach (Piece p in Pieces)
            {
                int start = Math.Max(p.At, from), end = Math.Min(p.At + p.Count, to);
                if (end > start) t.Pieces.Add(new Piece { At = start - from, Start = p.Start + start - p.At, Count = end - start });
            }
            return t;
        }

        /// <summary>The middle of the quietest half second in this part of the tape.</summary>
        int Calmest(float[] power, int from, int to)
        {
            const int window = 100;
            double[] sums = new double[to - from + 1];      // silence is 0
            int piece = 0;
            for (int i = from; i < to; i++)
            {
                while (piece < Pieces.Count && Pieces[piece].At + Pieces[piece].Count <= i) piece++;
                bool isSound = piece < Pieces.Count && Pieces[piece].At <= i;
                sums[i - from + 1] = sums[i - from] + (isSound ? power[Pieces[piece].Start + i - Pieces[piece].At] : 0);
            }
            int best = from;
            double lowest = double.PositiveInfinity;
            for (int i = from; i + window <= to; i += window / 4)
            {
                double sum = sums[i + window - from] - sums[i - from];
                if (sum >= lowest) continue;
                lowest = sum;
                best = i;
            }
            return best + window / 2;
        }

        /// <summary>Moves a word from its place on the tape to the one in the recording.</summary>
        public void ToSource(SpokenWord word)
        {
            int n = 0;
            for (; n + 1 < Pieces.Count; n++)
            {
                int end = Pieces[n].At + Pieces[n].Count, gap = Pieces[n + 1].At - end;
                // Right behind a part it is still the last word of it, heard a little late; after that the next one, heard early.
                if (word.Start < (end + Math.Min(Late, gap / 2)) * SpeechSound.Step) break;
            }
            Piece p = Pieces[n];
            double first = p.Start * SpeechSound.Step, last = (p.Start + p.Count) * SpeechSound.Step, shift = (p.Start - p.At) * SpeechSound.Step;
            word.Start = Maths.Clamp(word.Start + shift, first, last);
            word.End = Maths.Clamp(word.End + shift, word.Start, last);
        }
    }

    /// <summary>
    /// The sound of the microphone, but only those parts of the recording that are meant to be heard; everything else is
    /// silent. For one MTA thread.
    /// </summary>
    sealed class SpeechSound : IDisposable
    {
        /// <summary>Seconds. The loudness is measured in steps of this length.</summary>
        public const double Step = 0.005;
        const int Frames = AudioReader.Rate / 200;

        readonly AudioReader reader;
        readonly List<Passage> parts;
        readonly float[] stereo = new float[Frames * 2], mono = new float[Frames];
        /// <summary>How many the recording has</summary>
        public readonly int Steps;

        /// <param name="parts">In order, not overlapping</param>
        public SpeechSound(string path, double duration, List<Passage> parts)
        {
            this.parts = parts;
            Steps = (int)Math.Max(1, Math.Ceiling(duration / Step - 1e-6));
            reader = AudioReader.Open(path);
            if (reader == null) throw new UserException(Text.Get("Kaydın sesi okunamadı."));
        }

        public void Dispose()
        {
            reader.Dispose();
        }

        /// <param name="part">Where to look for the part that this step belongs to; moves on by itself</param>
        void Read(int step, ref int part)
        {
            const double ramp = 1.0 / Frames;       // sound that begins suddenly clicks
            long position = (long)step * Frames;
            while (part < parts.Count && parts[part].End * AudioReader.Rate <= position) part++;
            Array.Clear(mono, 0, Frames);
            if (part >= parts.Count || parts[part].Start * AudioReader.Rate >= position + Frames) return;
            reader.Read(position, stereo, 0, Frames);
            for (int p = part; p < parts.Count; p++)
            {
                double start = parts[p].Start * AudioReader.Rate - position, end = parts[p].End * AudioReader.Rate - position;
                if (start >= Frames) break;
                for (int i = (int)Math.Max(0, Math.Ceiling(start)); i < Frames && i < end; i++)
                {
                    double gain = Math.Min(1, Math.Min(i - start, end - i) * ramp);
                    mono[i] = (float)((stereo[2 * i] + stereo[2 * i + 1]) / 2 * gain);
                }
            }
        }

        /// <summary>The mean square of every step.</summary>
        public float[] Listen(CancellationToken cancel, Action<double> progress)
        {
            float[] power = new float[Steps];
            int part = 0;
            for (int i = 0; i < Steps; i++)
            {
                Read(i, ref part);
                double sum = 0;
                foreach (float s in mono) sum += s * s;
                power[i] = (float)(sum / Frames);
                if (i % 2000 != 0) continue;
                cancel.ThrowIfCancellationRequested();
                progress((double)i / Steps);
            }
            return power;
        }

        /// <summary>Around a moment, so far (steps), nothing may be louder than it should be.</summary>
        const int Reach = 150;
        /// <summary>How much less and more than the rest of the recording a moment is made louder at most (dB)</summary>
        const double Less = 12, More = 18;

        /// <summary>
        /// How much louder every step is made for the ear. Quiet speech is understood badly, and whoever plays whispers at one
        /// moment and shouts at the next: made louder by the same, only the shouts would be understood.
        /// </summary>
        /// <param name="power">Of every step</param>
        /// <param name="speech">How loud the speech of the recording is</param>
        /// <param name="wanted">How loud it should be</param>
        /// <param name="most">How much louder it is made at most</param>
        public static float[] Even(float[] power, double speech, double wanted, double most)
        {
            const int window = 20;
            int n = power.Length;
            double usual = Math.Min(wanted - speech, most), sum = 0;
            // How loud it is for the fifth of a second around every step ...
            double[] loud = new double[n];
            for (int i = -window; i < n; i++)
            {
                if (i + window < n) sum += power[i + window];
                if (i - window - 1 >= 0) sum -= power[i - window - 1];
                if (i >= 0) loud[i] = Math.Max(0, sum) / (2 * window + 1);
            }
            // ... and the loudest of that nearby. The steps that may still become that, the loudest one first:
            int[] next = new int[n];
            int first = 0, count = 0;
            double[] gain = new double[n];
            for (int i = -Reach; i < n; i++)
            {
                int coming = i + Reach;
                if (coming < n)
                {
                    while (count > 0 && loud[next[first + count - 1]] <= loud[coming]) count--;
                    next[first + count++] = coming;
                }
                if (i < 0) continue;
                while (next[first] < i - Reach)
                {
                    first++;
                    count--;
                }
                gain[i] = Math.Min(most, Maths.Clamp(wanted - 10 * Math.Log10(loud[next[first]] + 1e-12), usual - Less, usual + More));
            }
            // It changes slowly.
            float[] result = new float[n];
            sum = 0;
            int half = Reach / 2, inside = 0;
            for (int i = -half; i < n; i++)
            {
                if (i + half < n)
                {
                    sum += gain[i + half];
                    inside++;
                }
                if (i - half - 1 >= 0)
                {
                    sum -= gain[i - half - 1];
                    inside--;
                }
                if (i >= 0) result[i] = (float)Math.Pow(10, sum / inside / 20);
            }
            return result;
        }

        /// <summary>What is on a tape as the ear wants it: 16 000 samples a second, with a little silence before and behind it.</summary>
        /// <param name="gains">Of every step of the recording</param>
        /// <param name="beside">So much silence (steps)</param>
        public float[] Samples(Tape tape, float[] gains, int beside)
        {
            float[] full = new float[(tape.Length + 2 * beside) * Frames];
            int part = 0;
            foreach (Tape.Piece p in tape.Pieces)
                for (int i = 0; i < p.Count; i++)
                {
                    Read(p.Start + i, ref part);
                    float gain = gains[p.Start + i];
                    int to = (beside + p.At + i) * Frames;
                    for (int k = 0; k < Frames; k++) full[to + k] = mono[k] * gain;
                }
            // Every third one is enough once what is too high for that has been taken out.
            float[] few = new float[full.Length / Third];
            uint noise = 1;
            for (int i = 0; i < few.Length; i++)
            {
                double sum = 0;
                for (int k = 0; k < Low.Length; k++)
                {
                    int at = i * Third + k - Low.Length / 2;
                    if (at >= 0 && at < full.Length) sum += full[at] * Low[k];
                }
                // No room is perfectly silent, and the ear has never heard one that is.
                noise = noise * 1664525 + 1013904223;
                few[i] = (float)(sum + ((double)noise / uint.MaxValue - 0.5) * Hiss);
            }
            return few;
        }

        const int Third = AudioReader.Rate / Ear.Rate;
        const double Hiss = 0.002;
        /// <summary>Lets through what is below 7.4 kHz.</summary>
        static readonly double[] Low = LowPass(7400.0 / AudioReader.Rate, 97);

        static double[] LowPass(double limit, int length)
        {
            double[] f = new double[length];
            double sum = 0;
            for (int i = 0; i < length; i++)
            {
                double x = i - length / 2, a = 2 * Math.PI * i / (length - 1);
                sum += f[i] = (x == 0 ? 2 * limit : Math.Sin(2 * Math.PI * limit * x) / (Math.PI * x)) * (0.42 - 0.5 * Math.Cos(a) + 0.08 * Math.Cos(2 * a));
            }
            for (int i = 0; i < length; i++) f[i] /= sum;
            return f;
        }
    }
}
