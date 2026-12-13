using System;
using System.Collections.Generic;

namespace Kadraj.Models
{
    /// <summary>A word of the subtitles. Times are milliseconds of the edited video.</summary>
    sealed class SubtitleWord
    {
        public string Text;
        public int Start, End;
        /// <summary>The number of its sentence in the transcript</summary>
        public int Sentence;
        /// <summary>What ends with it, see CueMaker</summary>
        public int Mark;
    }

    /// <summary>What can be read at one time: one line or two.</summary>
    sealed class Cue
    {
        /// <summary>The words First ... First + Count - 1 of the subtitles</summary>
        public int First, Count;
        /// <summary>How many of them are in the upper line; Count = there is only one line.</summary>
        public int Upper;
        /// <summary>Milliseconds of the edited video</summary>
        public int Start, End;
    }

    /// <summary>
    /// Divides words into subtitles as the guides of Netflix, the BBC and TED want it: what belongs together stays together,
    /// no line is longer than the eye likes it, and there is time to read. Every gap between two words has a price, nothing
    /// at the end of a sentence and a lot between "çok" and "güzel"; then the cheapest way through the whole text is taken.
    /// Only whole numbers, so that both versions of Kadraj divide in the same way (CueMaker.swift).
    /// </summary>
    sealed class CueMaker
    {
        public const int NoMark = 0, Comma = 1, Colon = 2, SentenceEnd = 3;

        /// <summary>Marks that may stand behind the one that counts.</summary>
        const string closing = "\"'”’»)]}」』】》）";
        const string commas = ",-–—،、，", colons = ";:؛；：", ends = "!?؟。！？।॥", dots = ".…";
        const int Impossible = 1000000000;

        // Milliseconds
        /// <summary>Between two subtitles nothing is shown for two frames, so that one sees that there is a new one.</summary>
        const int Gap = 80;
        /// <summary>What was said stays for a moment; and if the next one comes soon after that, until then.</summary>
        const int Tail = 500, Chain = 500;
        /// <summary>The same for a few words at a time, which follow each other without a gap.</summary>
        const int Hold = 250;

        readonly SubtitleWord[] words;
        readonly WordHabits habits;
        readonly bool isBrief;
        /// <summary>Characters in a line, and how many lines there may be.</summary>
        readonly int lineLength, lines;
        /// <summary>Milliseconds: nothing is shown longer or (if there is room) shorter than this, and a pause of this length always ends it.</summary>
        readonly int longest, shortest, silence;
        /// <summary>Characters that can be read in a second</summary>
        readonly int pace;
        /// <summary>Where each word begins if all of them were in one line; and one for the end.</summary>
        readonly int[] places;
        /// <summary>The silence behind each word, and what a break there costs.</summary>
        readonly int[] gaps, prices;
        readonly string[] plain;

        CueMaker(List<SubtitleWord> list, string language, SubtitleLength length, int lineLength)
        {
            words = list.ToArray();
            habits = WordHabits.Of(language);
            isBrief = length == SubtitleLength.FewWords;
            this.lineLength = lineLength;
            lines = length == SubtitleLength.TwoLines ? 2 : 1;
            longest = isBrief ? 1500 : 6500;
            shortest = isBrief ? 300 : 1000;
            silence = isBrief ? 400 : 1000;
            pace = habits.IsEnglish ? 20 : 17;
            int n = words.Length;
            places = new int[n + 1];
            gaps = new int[n];
            prices = new int[n];
            plain = new string[n];
            for (int i = 0; i < n; i++)
            {
                bool hasSpace = i + 1 < n && Letters.HasSpaceBetween(words[i].Text, words[i + 1].Text);
                places[i + 1] = places[i] + Letters.Width(words[i].Text) + (hasSpace ? 1 : 0);
                gaps[i] = i + 1 < n ? words[i + 1].Start - words[i].End : 1000000;
                plain[i] = Letters.Plain(words[i].Text, language);
            }
            for (int i = 0; i < n; i++) words[i].Mark = MarkOf(i);
            for (int i = 0; i < n; i++) prices[i] = Math.Max(0, Math.Min(300, Price(i)));
        }

        /// <param name="words">As Prepare returns them</param>
        /// <param name="lineLength">The most characters in a line</param>
        /// <param name="duration">Milliseconds: the end of the video</param>
        public static Cue[] Make(List<SubtitleWord> words, string language, SubtitleLength length, int lineLength, int duration)
        {
            CueMaker maker = new CueMaker(words, language, length, lineLength);
            List<Cue> cues = maker.Divide();
            maker.SetTimes(cues, duration);
            return cues.ToArray();
        }

        /// <summary>Puts marks that were heard as words of their own behind the word before them, and the times in order.</summary>
        public static List<SubtitleWord> Prepare(List<SubtitleWord> list)
        {
            List<SubtitleWord> words = new List<SubtitleWord>();
            foreach (SubtitleWord w in list)
            {
                if (words.Count > 0 && Letters.Core(w.Text).Length == 0)
                {
                    SubtitleWord last = words[words.Count - 1];
                    bool isTight = true;
                    foreach (char c in w.Text) isTight &= (closing + ends + dots + ",;:%،؛、，；：").IndexOf(c) >= 0;
                    last.Text += (isTight ? "" : " ") + w.Text;
                    last.End = Math.Max(last.End, w.End);
                }
                else words.Add(w);
            }
            for (int i = 0; i < words.Count; i++)
            {
                SubtitleWord w = words[i];
                if (i > 0) w.Start = Math.Max(w.Start, words[i - 1].Start);
                int digits = 0;
                foreach (char c in w.Text) if (c >= '0' && c <= '9') digits++;
                // Nobody needs longer for it. Some recognizers say that a word lasts until the next one, and hide the pause.
                w.End = Math.Max(w.Start, Math.Min(w.End, w.Start + 300 + 100 * w.Text.Length + 250 * digits));
                if (i > 0) words[i - 1].End = Math.Min(words[i - 1].End, w.Start);
            }
            return words;
        }

        // ------------------------------------------------------------------ What ends with a word

        /// <summary>Where the marks begin that only close something.</summary>
        static int EndOf(string text)
        {
            int end = text.Length;
            while (end > 0 && closing.IndexOf(text[end - 1]) >= 0) end--;
            return end;
        }

        int MarkOf(int i)
        {
            string text = words[i].Text;
            int end = EndOf(text);
            bool isLast = i == words.Length - 1;
            char c = end == 0 ? ' ' : text[end - 1];
            if (ends.IndexOf(c) >= 0) return SentenceEnd;
            if (c == '…' || c == '.' && end > 1 && text[end - 2] == '.')
                return isLast || gaps[i] >= 300 || Letters.StartsWithCapital(words[i + 1].Text) ? SentenceEnd : Comma;
            if (c == '.')
            {
                string core = Letters.Core(text);
                if (habits.Titles.Contains(plain[i])) return isLast ? SentenceEnd : NoMark;
                // "5. bölüm", "II. Murat", "A. Kaya"
                bool isShort = habits.Abbreviations.Contains(plain[i]) || core.Length == 1 || !habits.IsEnglish && (IsNumber(core) || IsRoman(core));
                return !isShort || isLast || gaps[i] >= 500 && Letters.StartsWithCapital(words[i + 1].Text) ? SentenceEnd : NoMark;
            }
            if (colons.IndexOf(c) >= 0) return Colon;
            if (commas.IndexOf(c) >= 0) return Comma;
            // Not every recognizer writes full stops.
            return !isLast && words[i].Sentence != words[i + 1].Sentence ? Colon : NoMark;
        }

        static bool IsNumber(string core)
        {
            if (core.Length == 0 || core[0] < '0' || core[0] > '9') return false;
            foreach (char c in core) if ((c < '0' || c > '9') && ".,:/-".IndexOf(c) < 0) return false;
            return true;
        }

        static bool IsRoman(string core)
        {
            foreach (char c in core) if ("IVXLC".IndexOf(c) < 0) return false;
            return core.Length > 0;
        }

        // ------------------------------------------------------------------ What a break costs

        static bool EndsWith(string text, string[] endings)
        {
            foreach (string e in endings) if (text.EndsWith(e, StringComparison.Ordinal)) return true;
            return false;
        }

        static bool StartsWith(string text, string[] beginnings)
        {
            foreach (string b in beginnings) if (text.StartsWith(b, StringComparison.Ordinal)) return true;
            return false;
        }

        static bool Contains(string text, string[] parts)
        {
            foreach (string p in parts) if (text.IndexOf(p, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static bool IsOneOf(string text, params string[] words)
        {
            return Array.IndexOf(words, text) >= 0;
        }

        static readonly string[] from = { "dan", "den", "tan", "ten" }, to = { "a", "e" };

        bool IsEnd(int i)
        {
            return words[i].Mark == SentenceEnd;
        }

        int Price(int i)
        {
            int mark = words[i].Mark, gap = gaps[i];
            if (mark == SentenceEnd || i == words.Length - 1) return 0;
            int price = (mark == NoMark ? 60 : mark == Comma ? 20 : 15) - (gap >= 500 ? 40 : gap >= 250 ? 25 : gap >= 120 ? 10 : 0);
            if (mark != NoMark) return price;

            string a = plain[i], b = plain[i + 1];
            bool isTurkish = habits.IsTurkish, isEnglish = habits.IsEnglish;
            bool isAttached = isTurkish && WordHabits.Attached.Contains(b);
            bool toLeft = isAttached || habits.Left.Contains(b) || isTurkish && (WordHabits.Helpers.Contains(b) || StartsWith(b, WordHabits.HelperBeginnings));
            bool opens = habits.Opening.Contains(b);
            if (isTurkish && IsOneOf(b, "sonra", "önce"))
            {
                // "bundan sonra", "iki gün önce"; otherwise it begins something: "sonra kaydediyoruz"
                toLeft = EndsWith(a, from) || WordHabits.Times.Contains(a);
                opens = !toLeft;
            }
            if (isTurkish && IsOneOf(b, "doğru", "karşı")) toLeft = EndsWith(a, to);

            bool isTitle = habits.Titles.Contains(a) && words[i].Text.EndsWith(".", StringComparison.Ordinal);
            bool toRight = habits.Right.Contains(a) || isTitle;
            // "ya da", "hem de", "ne kadar"
            if (isTurkish && i > 0 && (IsOneOf(a, "da", "de") && IsOneOf(plain[i - 1], "ya", "hem", "ne") || a == "kadar" && IsOneOf(plain[i - 1], "bu", "şu", "o", "ne"))) toRight = true;
            if (toRight && opens && (isTurkish ? !habits.Opening.Contains(a) : WordHabits.Alone.Contains(a))) toRight = false;

            if (toLeft) price += isAttached ? 200 : isTurkish ? 100 : 80;
            else if (isEnglish && IsOneOf(b, "it", "you")) price += 30;
            if (toRight) price += habits.StrongRight.Contains(a) ? 130 : 80;
            else if (!opens && a.Length >= 5 && EndsWith(a, habits.Adjectives)) price += 40;

            string core = Letters.Core(words[i].Text);
            if (IsNumber(a) || habits.Numbers.Contains(a) || !isEnglish && IsRoman(core) && words[i].Text.EndsWith(".", StringComparison.Ordinal)) price += 120;
            if (a == b || habits.Pairs.Contains(a + " " + b)) price += 100;
            // First name and last name
            if (Letters.StartsWithCapital(words[i].Text) && Letters.StartsWithCapital(words[i + 1].Text) && !(isEnglish && (b == "i" || b.StartsWith("i'", StringComparison.Ordinal))))
                price += i == 0 || IsEnd(i - 1) ? 30 : 60;

            bool isLong = isTurkish && a.Length >= 5, isParticiple = isLong && Contains(a, WordHabits.Participles), hasCase = isParticiple && EndsWith(a, WordHabits.Cases);
            if (isTurkish && b.Length >= 5 && EndsWith(b, WordHabits.Owned)) price += 20;
            if (isLong && EndsWith(a, WordHabits.Owners) || isParticiple && !hasCase) price += 25;
            // "a, b ve c" stays together.
            if (WordHabits.And.Contains(b) && i > 0 && words[i - 1].Mark == Comma) price += 40;
            else if (opens && !toLeft) price -= 25;
            if (!toRight && (habits.Closing.Contains(a) || isLong && EndsWith(a, WordHabits.VerbEndings) || hasCase)) price -= 15;
            return price;
        }

        // ------------------------------------------------------------------ Dividing

        /// <summary>Characters from one word to another, both included</summary>
        int Width(int first, int last)
        {
            int width = places[last + 1] - places[first];
            return last + 1 < words.Length && Letters.HasSpaceBetween(words[last].Text, words[last + 1].Text) ? width - 1 : width;
        }

        /// <summary>What it costs to write these words into one line or two.</summary>
        /// <param name="upper">How many words the upper line has</param>
        int Lines(int first, int last, out int upper)
        {
            upper = last - first + 1;
            if (first == last || Width(first, last) <= lineLength) return 0;
            int best = Impossible;
            if (lines < 2) return best;
            for (int i = first; i < last; i++)
            {
                int above = Width(first, i), below = Width(i + 1, last);
                if (above > lineLength || below > lineLength) continue;
                int cost = (prices[i] <= 60 ? prices[i] / 2 : prices[i] - 30) + (above > below ? above - below + 5 : below - above) / 2 + (i == first || i + 1 == last ? 15 : 0);
                if (cost >= best) continue;
                best = cost;
                upper = i - first + 1;
            }
            return best;
        }

        /// <summary>When these words disappear again.</summary>
        int EndOfCue(int first, int last)
        {
            int start = words[first].Start, end = words[last].End;
            if (isBrief) return last + 1 < words.Length && gaps[last] < silence ? words[last + 1].Start : end + Hold;
            end = Math.Max(end + Tail, start + Math.Max(shortest, Width(first, last) * 1000 / pace));
            end = Math.Min(end, start + longest);
            if (last + 1 < words.Length) end = Math.Min(end, words[last + 1].Start - Gap);
            return Math.Max(end, start + 1);
        }

        bool IsWhole(int first, int last)
        {
            return IsEnd(last) && (first == 0 || IsEnd(first - 1));
        }

        int Cost(int first, int last)
        {
            int upper, cost = Lines(first, last, out upper);
            if (cost >= Impossible) return Impossible;
            int width = Width(first, last), inner = 0, shown = EndOfCue(first, last) - words[first].Start;
            cost += 40 + (width > lineLength ? 10 : 0);
            for (int i = first; i < last; i++)
            {
                if (IsEnd(i)) inner++;
                else cost += gaps[i] >= 500 ? 60 : gaps[i] >= 300 ? 30 : 0;
            }
            if (inner > 0) cost += 30 * inner + (IsEnd(last) ? 0 : 70) + (first == 0 || IsEnd(first - 1) ? 0 : 30);
            if (shown < shortest) cost += (shortest - shown) / 5;
            cost += Math.Max(0, Math.Min(150, width * 10000 / shown - pace * 10));
            if (!IsWhole(first, last)) cost += first == last ? 60 : width < 15 ? 30 : 0;
            return cost + 2 * prices[last];
        }

        /// <summary>For a few words at a time: one to three, which are said in about a second.</summary>
        int BriefCost(int first, int last)
        {
            int width = Width(first, last), cost = 40, shown = EndOfCue(first, last) - words[first].Start, liked = lineLength * 4 / 5;
            for (int i = first; i < last; i++) cost += 2 * Math.Max(0, 50 - prices[i]);
            if (shown < shortest) cost += (shortest - shown) / 3;
            if (first == last && width < 8 && !IsWhole(first, last)) cost += words[last].Mark == NoMark ? 40 : 15;
            if (first < last && width > liked) cost += 10 * (width - liked);
            return cost + prices[last];
        }

        /// <summary>Whether a subtitle cannot begin this early any more if it ends with the last word.</summary>
        bool IsTooMuch(int first, int last)
        {
            if (gaps[first] >= silence) return true;
            int time = words[last].End - words[first].Start;
            if (!isBrief) return Width(first, last) > lineLength * lines + lines - 1 || time > longest;
            if (IsEnd(first)) return true;
            if (first + 1 == last && habits.IsTurkish && WordHabits.Attached.Contains(plain[last])) return false;
            int size = 0;
            for (int i = first; i <= last; i++) size += Letters.Core(words[i].Text).Length <= 3 ? 1 : 2;
            return size > 6 || Width(first, last) > lineLength || time > longest;
        }

        List<Cue> Divide()
        {
            int n = words.Length;
            int[] best = new int[n + 1], begin = new int[n + 1];
            for (int end = 1; end <= n; end++)
            {
                best[end] = Impossible;
                for (int i = end - 1; i >= 0 && (i == end - 1 || !IsTooMuch(i, end - 1)); i--)
                {
                    int cost = isBrief ? BriefCost(i, end - 1) : Cost(i, end - 1);
                    if (cost >= Impossible || best[i] + cost >= best[end]) continue;
                    best[end] = best[i] + cost;
                    begin[end] = i;
                }
            }
            List<Cue> cues = new List<Cue>();
            for (int end = n; end > 0; end = begin[end])
            {
                Cue c = new Cue { First = begin[end], Count = end - begin[end] };
                Lines(c.First, end - 1, out c.Upper);
                cues.Add(c);
            }
            cues.Reverse();
            return cues;
        }

        void SetTimes(List<Cue> cues, int duration)
        {
            int before = 0;
            foreach (Cue c in cues)
            {
                int last = c.First + c.Count - 1;
                c.Start = Math.Max(words[c.First].Start, before);
                c.End = EndOfCue(c.First, last);
                if (last + 1 < words.Length)
                {
                    int next = words[last + 1].Start - Gap;
                    if (!isBrief && next > c.End && next - c.End < Chain) c.End = next;
                }
                else c.End = Math.Min(c.End, Math.Max(duration, words[last].End));
                before = c.End = Math.Max(c.End, c.Start + 1);
            }
        }

        /// <summary>The last word of a few: nobody wants to see commas and full stops there.</summary>
        public static string WithoutEnding(SubtitleWord word)
        {
            string text = word.Text;
            int end = EndOf(text);
            if (end < 2) return text;
            char c = text[end - 1];
            bool goes = colons.IndexOf(c) >= 0 || ",،、，。".IndexOf(c) >= 0 || c == '.' && text[end - 2] != '.' && word.Mark == SentenceEnd;
            return goes ? text.Remove(end - 1, 1) : text;
        }
    }
}
