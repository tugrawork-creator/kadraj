using System;
using System.Collections.Generic;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Speech
{
    /// <summary>
    /// Brings recognized words and the sound together. Recognizers know only roughly when a word begins, and hardly ever
    /// when it ends; whoever cuts at such times swallows syllables. So the pauses are looked for in the sound itself, and
    /// between any two words there is one place for a cut: the quietest moment, near the middle of the pause.
    /// The same rules as on the Mac (WordTimes.swift).
    /// </summary>
    sealed class WordTimes
    {
        /// <summary>Seconds. A longer pause stands for itself: something may be happening on the screen, so it stays when its neighbours go.</summary>
        public const double LongPause = 1;
        /// <summary>So much of a long pause goes with the word beside it, at most.</summary>
        const double Reach = 0.4;
        /// <summary>A word fades away slowly and begins suddenly.</summary>
        const double AfterWord = 0.04, BeforeWord = 0.02;
        /// <summary>Where there is no pause between two words, the border may be off by this much.</summary>
        const double Touching = 0.05;
        /// <summary>How far the recognized beginning of a word may be behind the real one, and how far ahead of it.</summary>
        const double Late = 0.2, Early = 0.25;
        /// <summary>Words that follow each other this closely touch: where the first one ends is only a guess then.</summary>
        const double Close = 0.05;
        /// <summary>If the first word begins this early, or the last one ends this late, nothing is left before or behind it.</summary>
        const double Edge = 1.2;
        /// <summary>A word may have been heard this far beside the place where it was said.</summary>
        const double Near = 0.3;
        const double ShortestWord = 0.06;
        /// <summary>Shorter ones are inside of words: "t", "k" and "p" begin with one.</summary>
        const double ShortestSilence = 0.11;
        /// <summary>At the ends of a range the sound has to be this much quieter than in its middle to be preferred (dB).</summary>
        const double Centre = 8;
        const double Step = SpeechSound.Step, Nothing = -100;

        /// <summary>dB</summary>
        readonly double[] level;
        /// <summary>Below this nobody is speaking (dB).</summary>
        readonly double limit;
        readonly double duration;
        readonly List<Passage> silences = new List<Passage>();

        /// <summary>How loud speech is in this recording (dB), as far as one can tell.</summary>
        public double Speech { get; private set; }
        /// <summary>A microphone that was switched off, or nothing at all: there cannot be a word.</summary>
        public bool IsSilent { get { return Speech < -75; } }

        /// <param name="power">The mean square of every step</param>
        public WordTimes(float[] power, double duration)
        {
            this.duration = duration;
            level = new double[power.Length];
            for (int i = 0; i < power.Length; i++)
            {
                double sum = (double)power[i] + power[Math.Max(0, i - 1)] + power[Math.Min(power.Length - 1, i + 1)];
                level[i] = Decibels(sum / 3);
            }
            limit = Limit(power);
            for (int i = 0; i < level.Length; i++)
            {
                if (level[i] >= limit) continue;
                int end = i;
                while (end < level.Length && level[end] < limit) end++;
                if ((end - i) * Step >= ShortestSilence - 1e-9) silences.Add(new Passage { Start = i * Step, End = end * Step });
                i = end;
            }
        }

        /// <summary>
        /// The pauses of a speaker that are at least this long (seconds), without what stays of each: words fade away slowly
        /// and begin suddenly, so more of a pause stays behind a word than before the next one. The same on the Mac.
        /// </summary>
        public List<Passage> Pauses(double shortest)
        {
            double before = PauseBefore(shortest), after = 2 * before;
            List<Passage> found = new List<Passage>();
            foreach (Passage s in silences)
            {
                if (s.Length < shortest - 1e-9) continue;
                // At the very beginning and at the very end there is no word to protect.
                double start = s.Start <= 1e-9 ? 0 : s.Start + after, end = s.End >= duration - Step ? duration : s.End - before;
                if (end - start > 1e-9) found.Add(new Passage { Start = start, End = end });
            }
            return found;
        }

        /// <summary>These parts without the times when nobody says anything for long: there is nothing to listen to.</summary>
        public List<Passage> Spoken(List<Passage> parts)
        {
            const double longest = 2, beside = 0.4;
            return Passage.Without(parts, silences.FindAll(s => s.Length > longest).ConvertAll(s => new Passage { Start = s.Start <= 1e-9 ? 0 : s.Start + beside, End = s.End >= duration - Step ? duration : s.End - beside }));
        }

        /// <summary>So much of a pause stays before the word that follows it; twice as much behind the one before it.</summary>
        public static double PauseBefore(double shortest)
        {
            return 0.02 + shortest / 10;
        }

        static double Decibels(double power)
        {
            return Math.Max(Nothing, 10 * Math.Log10(power + 1e-12));
        }

        /// <summary>Every room has a noise of its own, and speech is clearly louder. If it is not, only silence itself counts as silence.</summary>
        double Limit(float[] power)
        {
            const int window = 40;
            List<double> all = new List<double>();
            for (int i = 0; i + window <= power.Length; i += window / 2)
            {
                double sum = 0;
                for (int k = i; k < i + window; k++) sum += power[k];
                double v = Decibels(sum / window);
                if (v > -95) all.Add(v);        // the rest was never meant to be heard
            }
            Speech = Nothing;
            if (all.Count == 0) return -90;
            all.Sort();
            double noise = all[all.Count / 20];
            Speech = all[all.Count - 1 - all.Count / 20];
            return Speech - noise < 12 ? -90 : noise + Maths.Clamp((Speech - noise) / 2, 6, 15);
        }

        double Loudest(double from, double to)
        {
            double loudest = Nothing;
            for (int i = Math.Max(0, (int)(from / Step)); i < level.Length && i * Step <= to; i++) loudest = Math.Max(loudest, level[i]);
            return loudest;
        }

        /// <summary>The best moment for a cut between these times.</summary>
        double Quietest(double from, double to)
        {
            double centre = (from + to) / 2, half = (to - from) / 2, best = centre, lowest = double.PositiveInfinity;
            if (half <= Step) return centre;
            for (int i = Math.Max(0, (int)Math.Ceiling(from / Step)); i < level.Length && (i + 1) * Step <= to; i++)
            {
                double t = (i + 0.5) * Step, v = level[i] + Centre * Math.Abs(t - centre) / half;
                if (v >= lowest) continue;
                lowest = v;
                best = t;
            }
            return best;
        }

        /// <summary>The pause right before a word that was recognized at this time; null = it follows without one.</summary>
        Passage PauseBefore(double word, double earliest)
        {
            Passage last = null;
            foreach (Passage s in silences)
            {
                if (s.Start > word + 0.02) break;
                if (s.End > earliest) last = s;
            }
            return last != null && last.End >= word - Late ? last : null;
        }

        /// <summary>The first pause that is not over yet at this time.</summary>
        Passage PauseAfter(double time, double latest)
        {
            foreach (Passage s in silences)
            {
                if (s.Start >= latest) break;
                if (s.End > time) return s;
            }
            return null;
        }

        /// <summary>
        /// Finds out where the words really begin and end and what has to go with each when it is cut out. Recognizers hear
        /// words where there is nothing, "yes" and "thank you" most of all: those are dropped.
        /// </summary>
        /// <param name="heard">In order</param>
        public List<SpokenWord> Arrange(List<SpokenWord> heard)
        {
            List<SpokenWord> words = new List<SpokenWord>();
            foreach (SpokenWord w in heard)
                if (w.Start < duration && Loudest(w.Start - Near, w.End + Near) >= limit) words.Add(new SpokenWord { Text = w.Text, Start = w.Start, End = Math.Min(w.End, duration), Sentence = w.Sentence });

            for (int i = 0; i < words.Count; i++)
            {
                SpokenWord w = words[i], before = i > 0 ? words[i - 1] : null;
                // Not into the word before: somebody who says "dikkat" is silent in the middle of it.
                Passage pause = PauseBefore(w.Start, before == null ? 0 : before.Start + Math.Min(0.1, (w.Start - before.Start) / 2));
                bool touches = before != null && w.Start - before.End <= Close;
                if (before != null)
                {
                    Passage first = touches ? pause : PauseAfter(before.End, w.Start);
                    if (first != null) before.End = Math.Max(first.Start, before.Start + ShortestWord);
                }
                if (pause != null) w.Start = Math.Min(pause.End, Math.Min(w.Start + Early, Math.Max(w.Start, w.End - ShortestWord)));
                if (before != null) before.End = Math.Min(before.End, w.Start);
                w.End = Math.Max(w.End, w.Start);
            }
            if (words.Count > 0)
            {
                SpokenWord last = words[words.Count - 1];
                Passage pause = PauseAfter(last.End, duration);
                if (pause != null && pause.Start < last.End + 0.5) last.End = Math.Max(pause.Start, last.Start + ShortestWord);
                last.End = Math.Min(last.End, duration);
            }

            for (int i = 0; i < words.Count; i++)
            {
                SpokenWord w = words[i];
                if (i == 0) w.From = w.Start <= Edge ? 0 : Quietest(w.Start - Reach, w.Start - BeforeWord);
                if (i == words.Count - 1)
                {
                    w.To = duration - w.End <= Edge ? duration : Quietest(w.End + AfterWord, w.End + Reach);
                    break;
                }
                SpokenWord next = words[i + 1];
                double gap = next.Start - w.End;
                if (gap >= LongPause)
                {
                    w.To = Quietest(w.End + AfterWord, w.End + Reach);
                    next.From = Quietest(next.Start - Reach, next.Start - BeforeWord);
                }
                else if (gap > 0) w.To = next.From = Quietest(w.End + Math.Min(AfterWord, 0.3 * gap), next.Start - Math.Min(BeforeWord, 0.2 * gap));
                else w.To = next.From = Quietest(Math.Max(next.Start - Touching, w.Middle), Math.Min(next.Start + Touching, next.Middle));
            }
            foreach (SpokenWord w in words)
            {
                w.Start = Math.Round(w.Start, 3);
                w.End = Math.Round(w.End, 3);
                w.From = Math.Round(w.From.Value, 3);
                w.To = Math.Round(w.To.Value, 3);
            }
            return words;
        }
    }
}
