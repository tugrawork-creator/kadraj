using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Rendering;

namespace Kadraj.Models
{
    /// <summary>A word, or a pause that is long enough to be shown. They follow each other without a gap from the beginning of the recording to its end.</summary>
    struct SpokenItem
    {
        /// <summary>-1: a pause</summary>
        public int Word;
        /// <summary>SOURCE seconds. What goes when this is cut out.</summary>
        public double From, To;

        public bool IsPause { get { return Word < 0; } }
        public double Length { get { return To - From; } }
    }

    /// <summary>
    /// A transcript as the text that the video is edited by. Which words the video has is nowhere written down: it follows
    /// from the clips, so that cuts in the timeline, undo and everything else show in the text by themselves.
    /// The same rules as on the Mac (SpokenText.swift).
    /// </summary>
    sealed class SpokenText
    {
        /// <summary>
        /// Seconds. What is left beside a cut and shorter than this disappears too if it has nothing to say, and when
        /// something is put back, such a gap beside it is closed. Nobody could see either of them in the text.
        /// </summary>
        public const double Scrap = 1;
        const double Tiny = 1e-6;

        public readonly Transcript Transcript;
        public readonly SpokenWord[] Words;
        public readonly SpokenItem[] Items;
        /// <summary>Where each word is in Items.</summary>
        public readonly int[] Places;

        public SpokenText(Transcript transcript, double duration)
        {
            Transcript = transcript;
            Words = transcript.Words;
            Places = new int[Words.Length];
            List<SpokenItem> items = new List<SpokenItem>();
            double at = 0;
            for (int i = 0; i < Words.Length; i++)
            {
                SpokenWord w = Words[i];
                // Files of other programs may not say what goes with a word: then half of the gap.
                double from = w.From ?? (i == 0 ? 0 : (Words[i - 1].End + w.Start) / 2);
                double to = w.To ?? (i == Words.Length - 1 ? duration : (w.End + Words[i + 1].Start) / 2);
                from = Math.Max(at, Math.Min(from, w.Middle));
                if (from - at > Tiny) items.Add(new SpokenItem { Word = -1, From = at, To = from });
                to = Math.Max(from, Math.Min(Math.Max(to, w.Middle), i == Words.Length - 1 ? duration : Words[i + 1].Middle));
                Places[i] = items.Count;
                items.Add(new SpokenItem { Word = i, From = from, To = to });
                at = to;
            }
            if (duration - at > Tiny) items.Add(new SpokenItem { Word = -1, From = at, To = duration });
            Items = items.ToArray();
        }

        // ------------------------------------------------------------------ Finding things

        /// <summary>
        /// The first item of a sentence, or behind the last one for the number of sentences. A pause belongs to the sentence
        /// before it, the one at the beginning to the first.
        /// </summary>
        public int FirstItem(int sentence)
        {
            if (sentence <= 0) return 0;
            int word = Transcript.Firsts[sentence];
            return word < Places.Length ? Places[word] : Items.Length;
        }

        /// <summary>The sentence that an item is shown with.</summary>
        public int SentenceAt(int item)
        {
            while (item >= 0 && Items[item].IsPause) item--;
            return item < 0 ? 0 : Transcript.SentenceOf(Items[item].Word);
        }

        /// <summary>The item at a moment of the recording (seconds); -1: there is nothing at all.</summary>
        public int ItemAt(double source)
        {
            int low = 0, high = Items.Length - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Items[middle].To <= source) low = middle + 1;
                else high = middle;
            }
            return high;
        }

        // ------------------------------------------------------------------ What the video has

        /// <summary>For each item whether it is in the video: the middle of a word, half of a pause or a second of it.</summary>
        /// <param name="clips">In order, not overlapping</param>
        public bool[] Kept(List<Clip> clips)
        {
            bool[] kept = new bool[Items.Length];
            int c = 0;
            for (int i = 0; i < Items.Length; i++)
            {
                SpokenItem item = Items[i];
                while (c < clips.Count && clips[c].SourceEnd <= item.From) c++;
                if (item.IsPause)
                {
                    double played = 0;
                    for (int k = c; k < clips.Count && clips[k].SourceStart < item.To; k++)
                        played += Math.Max(0, Math.Min(clips[k].SourceEnd, item.To) - Math.Max(clips[k].SourceStart, item.From));
                    kept[i] = played >= Math.Min(item.Length / 2, 1) - Tiny;
                    continue;
                }
                double middle = Words[item.Word].Middle;
                for (int k = c; k < clips.Count && clips[k].SourceStart <= middle; k++)
                    if (middle < clips[k].SourceEnd) { kept[i] = true; break; }
            }
            return kept;
        }

        /// <summary>For each word whether it is in the video.</summary>
        /// <param name="kept">See Kept</param>
        public bool[] WordsIn(bool[] kept)
        {
            return Array.ConvertAll(Places, delegate(int item) { return kept[item]; });
        }

        /// <summary>The parts of the recording that belong to the chosen items.</summary>
        public List<Passage> Parts(bool[] chosen)
        {
            List<Passage> parts = new List<Passage>();
            for (int i = 0; i < Items.Length; i++)
            {
                if (!chosen[i]) continue;
                int last = i;
                while (last + 1 < Items.Length && chosen[last + 1]) last++;
                if (Items[last].To > Items[i].From) parts.Add(new Passage { Start = Items[i].From, End = Items[last].To });
                i = last;
            }
            return parts;
        }

        /// <summary>Whether this part of the recording has something to say: a word of the video, or a pause that counts as being in it.</summary>
        bool HasSomething(double start, double end, bool[] kept)
        {
            for (int i = First(Items.Length, n => Items[n].To > start); i < Items.Length; i++)
            {
                SpokenItem item = Items[i];
                if (item.From >= end) break;
                if (!kept[i]) continue;
                if (item.IsPause) return true;
                double middle = Words[item.Word].Middle;
                if (middle >= start && middle < end) return true;
            }
            return false;
        }

        /// <summary>The first of these for which it is true, or their number. For all behind it, it has to be true, too.</summary>
        static int First(int count, Func<int, bool> isTrue)
        {
            int low = 0, high = count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (isTrue(middle)) high = middle;
                else low = middle + 1;
            }
            return high;
        }

        /// <param name="parts">In order, not overlapping</param>
        static bool Touches(List<Passage> parts, double start, double end)
        {
            int left = First(parts.Count, n => parts[n].End - start > -Tiny);
            if (left < parts.Count && parts[left].End - start < Tiny) return true;
            int right = First(parts.Count, n => parts[n].Start - end > -Tiny);
            return right < parts.Count && parts[right].Start - end < Tiny;
        }

        /// <summary>The clips without the chosen items; empty if nothing is left.</summary>
        public List<Clip> Cut(List<Clip> clips, bool[] chosen)
        {
            List<Passage> parts = Parts(chosen);
            List<Clip> result = new List<Clip>();
            int next = 0;
            foreach (Clip c in clips)
            {
                double at = c.SourceStart;
                bool isFirst = true;
                while (next < parts.Count && parts[next].End <= at) next++;
                for (int i = next; i < parts.Count && parts[i].Start < c.SourceEnd; i++)
                {
                    if (parts[i].End <= at) continue;
                    if (parts[i].Start - at > Tiny) Add(result, c, at, parts[i].Start, ref isFirst);
                    at = parts[i].End;
                }
                if (c.SourceEnd - at > Tiny) Add(result, c, at, c.SourceEnd, ref isFirst);
            }
            bool[] kept = Kept(result);
            result.RemoveAll(delegate(Clip c)
            {
                return c.SourceDuration < Scrap && Touches(parts, c.SourceStart, c.SourceEnd) && !HasSomething(c.SourceStart, c.SourceEnd, kept);
            });
            return result;
        }

        static void Add(List<Clip> clips, Clip from, double start, double end, ref bool isFirst)
        {
            Clip c = Json.Copy(from);
            if (!isFirst) c.Id = Guid.NewGuid();
            isFirst = false;
            c.SourceStart = start;
            c.SourceEnd = end;
            clips.Add(c);
        }

        /// <summary>The clips with the chosen items in them again.</summary>
        public List<Clip> Restore(List<Clip> clips, bool[] chosen)
        {
            List<Passage> parts = Parts(chosen);
            List<Clip> result = new List<Clip>();
            foreach (Clip c in clips) result.Add(Json.Copy(c));
            foreach (Passage p in parts) Fill(result, p.Start, p.End);
            bool[] kept = Kept(result);
            for (int i = result.Count - 1; i > 0; i--)
            {
                double start = result[i - 1].SourceEnd, end = result[i].SourceStart;
                if (end - start <= Tiny || end - start >= Scrap || !Touches(parts, start, end)) continue;
                if (!HasCut(start, end, kept)) Fill(result, start, end);
            }
            return result;
        }

        /// <summary>Whether something in this gap between two clips is missing in the video.</summary>
        bool HasCut(double start, double end, bool[] kept)
        {
            for (int i = First(Items.Length, n => Items[n].To > start); i < Items.Length && Items[i].From < end; i++) if (!kept[i]) return true;
            return false;
        }

        /// <summary>Puts this part of the recording into the clips, as far as it is not there.</summary>
        static void Fill(List<Clip> clips, double start, double end)
        {
            // One gap after the other, also the ones before the first clip and behind the last.
            for (int i = 0; i <= clips.Count; i++)
            {
                Clip left = i > 0 ? clips[i - 1] : null, right = i < clips.Count ? clips[i] : null;
                double speed = left == null && right == null || left != null && right != null && left.Speed != right.Speed ? 1 : (left ?? right).Speed;
                double from = left == null ? start : Math.Max(start, left.SourceEnd), to = right == null ? end : Math.Min(end, right.SourceStart);
                if (to - from <= Tiny) continue;
                if (left != null && from - left.SourceEnd >= Tiny) left = null;
                if (right != null && right.SourceStart - to >= Tiny) right = null;
                if (left != null && right != null && left.Speed == right.Speed)
                {
                    left.SourceEnd = right.SourceEnd;
                    clips.RemoveAt(i--);
                }
                else if (left != null) left.SourceEnd = to;
                else if (right != null) right.SourceStart = from;
                else clips.Insert(i, new Clip { SourceStart = from, SourceEnd = to, Speed = speed });      // as fast as what is around it
            }
        }

        // ------------------------------------------------------------------ What was heard wrongly

        /// <summary>What is shown for each word: the recognized text, or another one. "" = not shown.</summary>
        public string[] Texts(List<Correction> corrections)
        {
            string[] texts = new string[Words.Length];
            for (int i = 0; i < texts.Length; i++) texts[i] = Words[i].Text;
            foreach (Correction c in corrections)
            {
                int i = WordAt(c.Start, c.Was, 0.0015);
                if (i >= 0) texts[i] = Transcript.Clean(c.Text);
            }
            return texts;
        }

        /// <summary>Marks that end a sentence, what may stand behind them, and what does not belong at an end.</summary>
        const string ends = ".…!?؟。！？।॥", closing = "\"'”’»)]}」』】》）", commas = ",;:،؛、，；：";

        /// <summary>
        /// What can be read of each word in the video, "" for those that are not in it. A sentence that has lost its beginning
        /// ("Iıı, bugün …") begins with a capital letter again, and one that has lost its end gets its mark back, except in
        /// words that somebody has written.
        /// </summary>
        /// <param name="isIn">For each word whether it is in the video</param>
        /// <param name="texts">See Texts</param>
        public string[] Shown(bool[] isIn, string[] texts)
        {
            string[] shown = new string[texts.Length];
            int before = -1;
            for (int i = 0; i < shown.Length; i++)
            {
                shown[i] = isIn[i] ? texts[i] : "";
                if (shown[i].Length == 0) continue;
                Mend(shown, texts, before, i);
                before = i;
            }
            Mend(shown, texts, before, -1);
            return shown;
        }

        /// <summary>Where one sentence meets another: the last word of the left one and the first word of the right one, -1 = none.</summary>
        void Mend(string[] shown, string[] texts, int left, int right)
        {
            int a = left < 0 ? -1 : Transcript.SentenceOf(left), b = right < 0 ? -1 : Transcript.SentenceOf(right);
            if (a == b) return;
            int end = left < 0 ? -1 : Transcript.Firsts[a + 1] - 1, start = right < 0 ? -1 : Transcript.Firsts[b];
            // The end of one and the beginning of the next one are gone: what is left has become one sentence.
            if (left != end && right != start) return;
            if (right != start && texts[right] == Words[right].Text && Letters.StartsWithCapital(Words[start].Text))
                shown[right] = Letters.Capitalized(shown[right], Transcript.Language);
            if (left != end && texts[left] == Words[left].Text) shown[left] = WithEnd(shown[left], Words[end].Text);
        }

        /// <summary>The word with the mark that another one ends with.</summary>
        static string WithEnd(string word, string other)
        {
            int last = other.Length - 1, length = word.Length;
            while (last >= 0 && closing.IndexOf(other[last]) >= 0) last--;
            if (last < 0 || ends.IndexOf(other[last]) < 0) return word;
            while (length > 1 && commas.IndexOf(word[length - 1]) >= 0) length--;
            return Letters.IsLetter(word[length - 1]) ? word.Substring(0, length) + other[last] : word;
        }

        /// <summary>The nearest word that was read like this and begins at about this time; -1 = none.</summary>
        /// <param name="isPlain">Other marks around it and other capitals do not matter.</param>
        int WordAt(double start, string text, double tolerance, bool isPlain = false)
        {
            if (isPlain) text = Letters.Plain(text, Transcript.Language);
            int low = 0, high = Words.Length, best = -1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Words[middle].Start < start - tolerance) low = middle + 1;
                else high = middle;
            }
            for (int i = low; i < Words.Length && Words[i].Start <= start + tolerance; i++)
                if ((isPlain ? Letters.Plain(Words[i].Text, Transcript.Language) : Words[i].Text) == text && (best < 0 || Math.Abs(Words[i].Start - start) < Math.Abs(Words[best].Start - start))) best = i;
            return best;
        }

        /// <summary>
        /// Corrections of an older transcript of this recording, as far as they still mean something. The same word may have
        /// another mark behind it now, or a capital: not everyone who listens writes them.
        /// </summary>
        public List<Correction> Adopt(List<Correction> corrections)
        {
            List<Correction> result = new List<Correction>();
            foreach (Correction c in corrections)
            {
                int i = WordAt(c.Start, c.Was, 0.2);
                if (i < 0) i = WordAt(c.Start, c.Was, 0.2, true);
                if (i < 0 || result.Exists(delegate(Correction r) { return r.Start == Words[i].Start; })) continue;
                Correction adopted = Json.Copy(c);
                adopted.Start = Words[i].Start;
                adopted.Was = Words[i].Text;
                adopted.Text = As(adopted.Was, c.Was, c.Text);
                if (adopted.Text != adopted.Was) result.Add(adopted);
            }
            return result;
        }

        /// <summary>What somebody has written for a word, now that the word has other marks around it or a capital.</summary>
        string As(string now, string was, string text)
        {
            string a = Letters.Core(now), b = Letters.Core(was), core = Letters.Core(text);
            if (now == was || a.Length == 0 || b.Length == 0 || core.Length == 0) return text;
            string before = was.Substring(0, was.IndexOf(b, StringComparison.Ordinal)), behind = was.Substring(before.Length + b.Length);
            // Whoever has written marks of their own has meant them.
            if (text == before + core + behind)
            {
                int start = now.IndexOf(a, StringComparison.Ordinal);
                text = now.Substring(0, start) + core + now.Substring(start + a.Length);
            }
            return Letters.StartsWithCapital(now) && !Letters.StartsWithCapital(was) ? Letters.Capitalized(text, Transcript.Language) : text;
        }

        /// <summary>
        /// Another text for some words in a row. Every new word gets the place of the old one it stands for, so that
        /// subtitles still light up at the right time; nothing about the clips changes.
        /// </summary>
        public List<Correction> Correct(List<Correction> corrections, int first, int last, string text)
        {
            text = Transcript.Clean(text);
            string[] texts = Array.ConvertAll(Range(first, last), delegate(SpokenWord w) { return w.Text; });
            if (text != string.Join(" ", texts)) texts = Align(Texts(corrections), first, last, text);
            List<Correction> result = new List<Correction>();
            foreach (Correction c in corrections)
            {
                int i = WordAt(c.Start, c.Was, 0.0015);
                if (i < first || i > last) result.Add(Json.Copy(c));
            }
            for (int i = first; i <= last; i++)
                if (texts[i - first] != Words[i].Text) result.Add(new Correction { Start = Words[i].Start, Was = Words[i].Text, Text = texts[i - first] });
            return result.OrderBy(c => c.Start).ToList();
        }

        SpokenWord[] Range(int first, int last)
        {
            SpokenWord[] range = new SpokenWord[last - first + 1];
            Array.Copy(Words, first, range, 0, range.Length);
            return range;
        }

        string[] Align(string[] shown, int first, int last, string text)
        {
            List<string> old = new List<string>();
            List<int> owners = new List<int>();
            for (int i = first; i <= last; i++)
                foreach (string t in Tokens(shown[i]))
                {
                    old.Add(t);
                    owners.Add(i - first);
                }
            string[] now = Tokens(text), result = new string[last - first + 1];
            int n = old.Count, m = now.Length;
            string[] a = old.ConvertAll(delegate(string t) { return Letters.Plain(t, Transcript.Language); }).ToArray();
            string[] b = Array.ConvertAll(now, delegate(string t) { return Letters.Plain(t, Transcript.Language); });
            // The longest row of words that both have.
            int[,] common = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int k = m - 1; k >= 0; k--)
                    common[i, k] = a[i] == b[k] ? common[i + 1, k + 1] + 1 : Math.Max(common[i + 1, k], common[i, k + 1]);
            int[] owner = new int[m];
            int x = 0, y = 0, x0 = 0, y0 = 0;
            while (true)
            {
                while (x < n && y < m && a[x] != b[y])
                {
                    if (common[x + 1, y] >= common[x, y + 1]) x++;
                    else y++;
                }
                bool found = x < n && y < m;
                if (!found) { x = n; y = m; }
                // Between two words that both have: x0 ... x were replaced by y0 ... y.
                List<int> replaced = new List<int>();
                for (int i = x0; i < x; i++) if (replaced.Count == 0 || replaced[replaced.Count - 1] != owners[i]) replaced.Add(owners[i]);
                if (replaced.Count == 0) replaced.Add(x0 > 0 ? owners[x0 - 1] : found ? owners[x] : 0);
                for (int k = y0; k < y; k++) owner[k] = replaced[(int)((long)(k - y0) * replaced.Count / (y - y0))];
                if (!found) break;
                owner[y] = owners[x];
                x0 = ++x;
                y0 = ++y;
            }
            for (int i = 0; i < result.Length; i++) result[i] = "";
            for (int k = 0; k < m; k++) result[owner[k]] += (result[owner[k]].Length > 0 && Letters.HasSpaceBetween(result[owner[k]], now[k]) ? " " : "") + now[k];
            return result;
        }

        static string[] Tokens(string text)
        {
            List<string> tokens = new List<string>();
            foreach (string word in text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int start = 0;
                for (int i = 1; i <= word.Length; i++)
                {
                    // Where no spaces are written every character stands for itself.
                    if (i < word.Length && Letters.HasSpaceBetween(word.Substring(i - 1, 1), word.Substring(i, 1))) continue;
                    tokens.Add(word.Substring(start, i - start));
                    start = i;
                }
            }
            return tokens.ToArray();
        }
    }
}
