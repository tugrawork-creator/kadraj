using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Capture;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.Highlights
{
    /// <summary>What a moment stands out by</summary>
    [Flags]
    enum HighlightReason
    {
        /// <summary>The user has set a mark.</summary>
        Mark = 1,
        /// <summary>They got loud.</summary>
        Voice = 2,
        /// <summary>A lot was written on the screen all at once.</summary>
        News = 4,
        /// <summary>The game got louder.</summary>
        Game = 8,
        /// <summary>A lot more was written in the chat of the stream than around that time.</summary>
        Chat = 16
    }

    /// <summary>A moment worth showing. Seconds of the recording.</summary>
    sealed class Highlight
    {
        /// <summary>What a clip of it shows, and the moment itself</summary>
        public double From, Until, Best;
        public double Score;
        public HighlightReason Reasons;
    }

    /// <summary>What there is to say about a recording</summary>
    sealed class HighlightReport
    {
        /// <summary>The best one comes first.</summary>
        public List<Highlight> Moments = new List<Highlight>();
        /// <summary>How much is going on from beginning to end (0 ... 1), to be looked at. Null: nobody knows.</summary>
        public float[] Curve;
    }

    /// <summary>
    /// Finds the best moments of a recording: where the user has set a mark, where they got loud, where more happens on the
    /// screen than around that time, and where the game gets louder. There is one rule for whatever is being played.
    /// </summary>
    static class HighlightFinder
    {
        /// <summary>A clip begins so long before the moment and ends so long after it (seconds). A mark is set when it is over.</summary>
        public const double Before = 8, After = 4, BeforeMark = 12, AfterMark = 2;
        /// <summary>Two moments are at least so far apart (seconds).</summary>
        const double Apart = 15;
        /// <summary>The longest that belongs to a moment where a lot is written, before and after it (seconds)</summary>
        const double LongBefore = 18, LongAfter = 8;
        /// <summary>What such a clip shows before the first word and after the last one (seconds)</summary>
        const double LeadIn = 2, LeadOut = 3;
        /// <summary>Moments that belong together do not become longer than this, and no clip is shorter than this (seconds).</summary>
        const double Longest = 45, Shortest = 10;
        /// <summary>
        /// More only if the user has set more marks. Nobody sees so many of them: the user may have cut out the best ones, and then
        /// there are others.
        /// </summary>
        const int Most = 40;
        /// <summary>Less than this is nothing to speak of.</summary>
        const double Least = 0.1;

        const double Step = RecordingPulse.Step;
        /// <summary>From here on the game is louder than around that time, and from here on it cannot be more so (dB).</summary>
        const double Louder = 4, Loudest = 14;
        /// <summary>The same for the new words in a second</summary>
        const double Livelier = 1, Liveliest = 6;

        public static HighlightReport Report(RecordingPulse pulse)
        {
            return new HighlightReport { Moments = Find(pulse), Curve = Curve(pulse) };
        }

        /// <summary>The best one comes first.</summary>
        public static List<Highlight> Find(RecordingPulse pulse)
        {
            int count = pulse.Steps;
            bool[] plays = Plays(pulse, count);
            // A bang is compared with what is usual around it, a fight with the calm before and after it: it may last for minutes.
            double[] game = Rises(Smooth(pulse.Game, count), plays, 60, 0.5, Louder, Loudest);
            double[] news = News(pulse, plays, count);

            List<Highlight> all = new List<Highlight>();
            foreach (double mark in pulse.Marks) all.Add(new Highlight { Best = mark, From = mark - BeforeMark, Until = mark + AfterMark, Score = 3, Reasons = HighlightReason.Mark });
            foreach (Reaction r in pulse.Reactions)
            {
                double from = r.From / (double)RecordingClock.Second, until = r.Until / (double)RecordingClock.Second;
                all.Add(new Highlight { Best = from, From = from - Before, Until = until, Score = 1 + Math.Min(r.Above, 20) / 20, Reasons = HighlightReason.Voice });
            }
            // The game alone never counts as much as somebody who got loud about it.
            foreach (int i in Peaks(news))
            {
                int first = i, last = i;
                while (first > 0 && (i - first) * Step < LongBefore && news[first - 1] > news[i] / 3) first--;
                while (last < count - 1 && (last - i) * Step < LongAfter && news[last + 1] > news[i] / 3) last++;
                all.Add(new Highlight { Best = (i + 0.5) * Step, From = first * Step - LeadIn, Until = last * Step + LeadOut, Score = 0.4 + 0.6 * news[i], Reasons = HighlightReason.News });
            }
            foreach (int i in Peaks(game))
            {
                double at = (i + 0.5) * Step;
                all.Add(new Highlight { Best = at, From = at - Before, Until = at + After, Score = 0.4 * game[i], Reasons = HighlightReason.Game });
            }
            all.AddRange(Chats(pulse));
            List<Highlight> best = Choose(all, pulse.Duration);
            foreach (Highlight h in best) Fit(h, pulse);
            return best;
        }

        /// <summary>
        /// Where the chat gets excited. What it is about has happened before: viewers see a stream some seconds later, how many
        /// depends on the service and on them, and then they have to write. So such a clip is long, and where something else says
        /// more exactly when it was, that counts.
        /// </summary>
        static IEnumerable<Highlight> Chats(RecordingPulse pulse)
        {
            // Seconds: what is written within so long belongs together; from the moment to the first messages; what is usual is looked for so far around
            const double together = 8, later = 9, around = 240, step = RecordingEvents.ChatStep;
            // So many messages at least, and so many times what is usual; from the second number on it cannot count more.
            const double few = 6, more = 2.5, most = 8;
            int[] chat = pulse.Chat;
            if (chat == null) yield break;
            int wide = (int)(together / step), far = (int)(around / step);
            double[] all = new double[chat.Length], rises = new double[chat.Length];
            for (int i = 0; i < all.Length; i++) for (int k = i; k < Math.Min(chat.Length, i + wide); k++) all[i] += chat[k];
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] < few) continue;
                List<double> near = new List<double>();
                for (int k = Math.Max(0, i - far); k <= Math.Min(all.Length - 1, i + far); k++) near.Add(all[k]);
                near.Sort();
                // In a quiet chat a few messages are not many times nothing.
                double usual = Math.Max(near[near.Count / 2], few / more);
                rises[i] = Math.Max(0, Math.Min(1, (all[i] / usual - more) / (most - more) + 0.1));
                if (all[i] / usual < more) rises[i] = 0;
            }
            foreach (int i in Peaks(rises))
            {
                int first = i;
                while (first > 0 && rises[first - 1] > rises[i] / 3) first--;
                // What was counted together begins before it: it is there where half as much is written as in the middle of it.
                while (first < i + wide - 1 && first < chat.Length - 1 && chat[first] < all[i] / wide / 2) first++;
                double at = Math.Max(0, first * step - later);
                yield return new Highlight { Best = at, From = at - Before, Until = first * step, Score = 0.45 + 0.5 * rises[i], Reasons = HighlightReason.Chat };
            }
        }

        static double[] News(RecordingPulse pulse, bool[] plays, int count)
        {
            return Rises(Smooth(Fighting(pulse, count), count, 6), plays, 300, 0.3, Livelier, Liveliest);
        }

        /// <summary>
        /// How lively picture, game and voice are, each compared with the rest of this recording, and where a lot is written. It
        /// decides nothing: that way one sees at a glance where something was going on.
        /// </summary>
        static float[] Curve(RecordingPulse pulse)
        {
            // Sound that is so much quieter than the loud parts lies at the bottom (dB).
            const double deep = 30;
            int count = pulse.Steps, kinds = 0;
            if (count == 0) return new float[0];
            double[] sum = new double[count];
            foreach (float[] values in new[] { Smooth(pulse.Pace, count, 2), Smooth(pulse.Game, count, 2), Smooth(pulse.Voice, count, 2) })
            {
                if (values == null) continue;
                bool isSound = kinds > 0 || pulse.Pace == null;
                kinds++;
                double high = At(values, 0.98), low = isSound ? Math.Max(At(values, 0.1), high - deep) : 0;
                if (high - low > 1e-3) for (int i = 0; i < count; i++) sum[i] += Math.Max(0, Math.Min(1, (values[i] - low) / (high - low)));
            }
            double[] news = News(pulse, Plays(pulse, count), count);
            int length = Math.Min(count, MostOfCurve);
            float[] curve = new float[length];
            for (int n = 0; n < length; n++)
            {
                int first = (int)((long)n * count / length), next = Math.Max(first + 1, (int)((long)(n + 1) * count / length));
                double highest = 0, all = 0;
                for (int i = first; i < next; i++)
                {
                    double v = 0.6 * sum[i] / Math.Max(1, kinds) + 0.4 * news[i];
                    all += v;
                    highest = Math.Max(highest, v);
                }
                // A short bang is still seen in a long game.
                curve[n] = (float)((all / (next - first) + highest) / 2);
            }
            return curve;
        }

        /// <summary>More values than anybody could see next to each other are not needed.</summary>
        public const int MostOfCurve = 400;

        /// <summary>Steps that are higher than all within three seconds</summary>
        static IEnumerable<int> Peaks(double[] rises)
        {
            const int near = 6;
            for (int i = 0; i < rises.Length; i++)
            {
                if (rises[i] <= 0) continue;
                bool isPeak = true;
                for (int k = Math.Max(0, i - near); k <= Math.Min(rises.Length - 1, i + near) && isPeak; k++) isPeak = k < i ? rises[k] < rises[i] : rises[k] <= rises[i];
                if (isPeak) yield return i;
            }
        }

        /// <summary>What belongs to the same moment becomes one that counts more. Of all that is left the best ones.</summary>
        static List<Highlight> Choose(List<Highlight> all, double duration)
        {
            List<Highlight> chosen = new List<Highlight>();
            foreach (Highlight h in all.OrderByDescending(h => h.Score).ThenBy(h => h.Best))
            {
                bool isMark = (h.Reasons & HighlightReason.Mark) != 0;
                Highlight near = chosen.FirstOrDefault(c => h.Best > c.From - 1 && h.Best < c.Until + 1 || c.Best > h.From - 1 && c.Best < h.Until + 1);
                if (near == null)
                {
                    if (isMark || chosen.All(c => Math.Abs(c.Best - h.Best) >= Apart)) chosen.Add(h);
                    continue;
                }
                double from = Math.Min(near.From, h.From), until = Math.Max(near.Until, h.Until);
                bool isShort = until - from <= Longest;
                if (isMark && !isShort)
                {
                    // Whoever keeps pressing the key gets a clip for each.
                    chosen.Add(h);
                    continue;
                }
                // Each kind of reason counts once: a long fight has many peaks. They do not make a clip of it longer either, and
                // where a game that is loud anyway begins to be loud says nothing.
                bool isNews = (near.Reasons & h.Reasons & HighlightReason.News) == 0 && h.Reasons != HighlightReason.Game && h.Reasons != HighlightReason.Chat;
                if (near.Reasons == HighlightReason.Chat)
                {
                    // The chat only knows that there was something.
                    near.Best = h.Best;
                    near.From = h.From;
                    near.Until = h.Until;
                    isNews = false;
                }
                if ((near.Reasons & h.Reasons) == 0) near.Score += h.Score / 2;
                near.Reasons |= h.Reasons;
                if (!isNews || !isShort) continue;
                near.From = from;
                near.Until = until;
            }
            foreach (Highlight h in chosen)
            {
                h.From = Math.Max(0, h.From);
                h.Until = Math.Min(duration, h.Until);
            }
            chosen = chosen.Where(h => h.Score >= Least && h.Until - h.From >= 3).OrderByDescending(h => h.Score).ThenBy(h => h.Best).ToList();
            return chosen.Take(Math.Max(Most, chosen.Count(h => (h.Reasons & HighlightReason.Mark) != 0))).ToList();
        }

        // ------------------------------------------------------------------ Where the clip begins and ends

        /// <summary>Long enough to understand what happens, and no word is cut in two.</summary>
        static void Fit(Highlight h, RecordingPulse pulse)
        {
            // What led to it says more than what comes after it.
            double missing = Shortest - (h.Until - h.From);
            if (missing > 0)
            {
                h.Until = Math.Min(pulse.Duration, h.Until + missing / 3);
                h.From = Math.Max(0, h.Until - Shortest);
                h.Until = Math.Min(pulse.Duration, h.From + Shortest);
            }
            const double far = 2, near = 1;
            double from = BesideWords(pulse.Speech, h.From, far, near), until = BesideWords(pulse.Speech, h.Until, near, far);
            // The moment itself stays in it.
            if (from <= h.Best) h.From = from;
            if (until >= h.Best) h.Until = Math.Min(pulse.Duration, until);
        }

        /// <summary>The nearest pause of the voice; the same moment if there is none nearby, or nobody is speaking.</summary>
        /// <param name="before">It may be so much earlier or later (seconds).</param>
        static double BesideWords(float[] speech, double at, double before, double after)
        {
            // Between words the voice is so much quieter than it was just now (dB). What is below the second one is none.
            const double quieter = 18, silent = -50;
            const double step = RecordingPulse.SpeechStep;
            int middle = (int)Math.Round(at / step), first = Math.Max(1, middle - (int)(before / step)), last = speech == null ? 0 : Math.Min(speech.Length - 1, middle + (int)(after / step));
            if (speech == null || at <= 0 || middle < first || middle > last) return at;
            double loudest = RecordingPulse.Silence;
            for (int i = first - 1; i <= last; i++) loudest = Math.Max(loudest, speech[i]);
            double quiet = Math.Max(silent, loudest - quieter);
            for (int away = 0; away <= Math.Max(middle - first, last - middle); away++)
                foreach (int i in new[] { middle - away, middle + away })
                    // The cut lies between two steps.
                    if (i >= first && i <= last && speech[i - 1] <= quiet && speech[i] <= quiet) return away == 0 ? at : i * step;
            return at;
        }

        // ------------------------------------------------------------------ What stands out

        /// <summary>
        /// Where something is being played: a lot is new in the picture then. In a menu or on the desktop nearly nothing moves,
        /// and the first sound after a while of silence is no moment.
        /// </summary>
        internal static bool[] Plays(RecordingPulse pulse, int count)
        {
            bool[] plays = new bool[count];
            float[] pace = Smooth(pulse.Pace, count, 6), sound = Smooth(pulse.Game, count, 6);
            // Somebody may play with the volume turned down, or without any sound.
            double lively = pace == null ? 0 : At(pace, 0.9) * 0.2, usual = sound == null ? RecordingPulse.Silence : At(sound, 0.9), silent = usual < -90 ? double.MinValue : usual - 30;
            for (int i = 0; i < count; i++) plays[i] = (pace == null || pace[i] >= lively) && (sound == null || sound[i] > silent);
            // Not right after it began
            bool[] settled = new bool[count];
            int since = 0;
            for (int i = 0; i < count; i++)
            {
                since = plays[i] ? since + 1 : 0;
                settled[i] = since > 8 / Step;
            }
            return settled;
        }

        /// <summary>
        /// The new words as far as they belong to a game that goes on. In a menu, on a map or in a conversation a lot is written
        /// too, but the picture rests, and the screen is full of words that stay.
        /// </summary>
        static float[] Fighting(RecordingPulse pulse, int count)
        {
            if (pulse.News == null) return null;
            // As shares of what the liveliest tenth of the pictures has, and as words on the screen
            const double rests = 0.15, moves = 0.5, few = 35, full = 80;
            float[] news = new float[count], pace = Smooth(pulse.Pace, count, 3), words = Smooth(pulse.Words, count, 3);
            double lively = pace == null ? 0 : At(pace, 0.9);
            for (int i = 0; i < count; i++)
            {
                double moving = lively <= 0 ? 1 : Math.Max(0, Math.Min(1, (pace[i] / lively - rests) / (moves - rests)));
                double free = words == null ? 1 : Math.Max(0, Math.Min(1, (full - words[i]) / (full - few)));
                news[i] = (float)(pulse.News[Math.Min(i, pulse.News.Length - 1)] * moving * free);
            }
            return news;
        }

        /// <summary>How far each step rises above what is usual around it (0 ... 1), only where something is being played.</summary>
        /// <param name="around">So many seconds before and after it</param>
        /// <param name="share">This share of what is around it is lower than what is usual.</param>
        /// <param name="least">From so much above it on it counts, and from "most" on it cannot count more.</param>
        static double[] Rises(float[] values, bool[] plays, double around, double share, double least, double most)
        {
            // What is usual does not change from one step to the next.
            const int often = 10;
            double[] rises = new double[plays.Length];
            if (values == null) return rises;
            int wide = (int)(around / Step);
            double usual = 0;
            List<float> near = new List<float>();
            for (int i = 0; i < rises.Length; i++)
            {
                if (i % often == 0)
                {
                    near.Clear();
                    for (int k = Math.Max(0, i - wide); k < Math.Min(rises.Length, i + often + wide); k++) if (plays[k]) near.Add(values[k]);
                    near.Sort();
                    usual = near.Count == 0 ? 0 : near[(int)((near.Count - 1) * share)];
                }
                if (plays[i]) rises[i] = Math.Max(0, Math.Min(1, (values[i] - usual - least) / (most - least)));
            }
            return rises;
        }

        /// <summary>Each step with its neighbours. What is missing at the end is as the last one.</summary>
        static float[] Smooth(float[] values, int count, int wide = 1)
        {
            if (values == null || values.Length == 0) return null;
            float[] smooth = new float[count];
            for (int i = 0; i < count; i++)
            {
                double sum = 0;
                for (int k = i - wide; k <= i + wide; k++) sum += values[Math.Max(0, Math.Min(values.Length - 1, k))];
                smooth[i] = (float)(sum / (2 * wide + 1));
            }
            return smooth;
        }

        static double At(float[] values, double share)
        {
            float[] sorted = (float[])values.Clone();
            Array.Sort(sorted);
            return sorted[(int)((sorted.Length - 1) * share)];
        }
    }
}
