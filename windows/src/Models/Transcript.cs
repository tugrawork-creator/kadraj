using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kadraj.Rendering;

namespace Kadraj.Models
{
    /// <summary>One spoken word. Times are SOURCE seconds.</summary>
    sealed class SpokenWord : Model
    {
        [Required] public string Text = "";
        [Required] public double Start, End;
        /// <summary>What has to go with the word when it is cut out: up to the quietest moment beside it.</summary>
        public double? From, To;
        /// <summary>Only while a transcript is made: the number of its sentence</summary>
        [Transient] public int Sentence;

        public double Middle { get { return (Start + End) / 2; } }
    }

    sealed class SpokenSentence : Model
    {
        public List<SpokenWord> Words = new List<SpokenWord>();
    }

    /// <summary>A part of the recording, SOURCE seconds.</summary>
    sealed class Passage : Model
    {
        [Required] public double Start, End;

        public double Length { get { return End - Start; } }

        /// <summary>The parts of the recording that the video has. Clips that follow each other are one part.</summary>
        public static List<Passage> Of(List<Clip> clips)
        {
            List<Passage> parts = new List<Passage>();
            foreach (Clip c in clips) if (c.SourceEnd > c.SourceStart) parts.Add(new Passage { Start = c.SourceStart, End = c.SourceEnd });
            return Joined(parts);
        }

        /// <summary>Of all of them together</summary>
        public static double LengthOf(List<Passage> parts)
        {
            double length = 0;
            foreach (Passage p in parts) length += p.Length;
            return length;
        }

        /// <summary>In order, and as few as possible</summary>
        public static List<Passage> Joined(List<Passage> parts)
        {
            parts = new List<Passage>(parts);
            parts.Sort(delegate(Passage a, Passage b) { return a.Start.CompareTo(b.Start); });
            List<Passage> result = new List<Passage>();
            foreach (Passage p in parts)
            {
                Passage last = result.Count > 0 ? result[result.Count - 1] : null;
                if (last != null && p.Start <= last.End + 0.001) last.End = Math.Max(last.End, p.End);
                else result.Add(new Passage { Start = p.Start, End = p.End });
            }
            return result;
        }

        /// <summary>What the first ones have and the others do not.</summary>
        /// <param name="others">In order, not overlapping</param>
        public static List<Passage> Without(List<Passage> parts, List<Passage> others)
        {
            List<Passage> result = new List<Passage>();
            foreach (Passage p in parts)
            {
                double at = p.Start;
                foreach (Passage o in others)
                {
                    if (o.End <= at || o.Start >= p.End) continue;
                    if (o.Start > at) result.Add(new Passage { Start = at, End = o.Start });
                    at = o.End;
                }
                if (at < p.End) result.Add(new Passage { Start = at, End = p.End });
            }
            return result;
        }
    }

    /// <summary>
    /// What is said in a recording, as it was recognized (transcript.json). It is written once and never changed: the
    /// project says what was heard wrongly (Project.Corrections) and which parts the video has (Project.Clips).
    /// </summary>
    sealed class Transcript : Model
    {
        public int FormatVersion = 1;
        /// <summary>"tr", "en" ...; empty: nobody knows</summary>
        public string Language = "";
        /// <summary>Who wrote it down: "kadraj" (this computer), "wiro", "mac"</summary>
        public string Engine = "";
        /// <summary>What was listened to. Parts that had been cut out of the video may be missing.</summary>
        public List<Passage> Covered = new List<Passage>();
        public List<SpokenSentence> Sentences = new List<SpokenSentence>();

        /// <summary>All words in a row.</summary>
        [Transient] public SpokenWord[] Words = new SpokenWord[0];
        /// <summary>The number of the first word of each sentence, and at the end the number of words.</summary>
        [Transient] public int[] Firsts = { 0 };

        /// <summary>Puts everything in order: no empty words, nothing that ends before it begins or begins before the one ahead of it.</summary>
        public override void WasRead()
        {
            List<SpokenWord> all = new List<SpokenWord>();
            List<int> firsts = new List<int>();
            double last = 0;
            foreach (SpokenSentence s in Sentences)
            {
                s.Words.RemoveAll(delegate(SpokenWord w) { return !Maths.IsFinite(w.Start + w.End) || (w.Text = Clean(w.Text)).Length == 0; });
                foreach (SpokenWord w in s.Words)
                {
                    w.Start = Math.Max(w.Start, last);
                    w.End = Math.Max(w.End, w.Start);
                    last = w.Start;
                }
            }
            Sentences.RemoveAll(delegate(SpokenSentence s) { return s.Words.Count == 0; });
            foreach (SpokenSentence s in Sentences)
            {
                firsts.Add(all.Count);
                all.AddRange(s.Words);
            }
            firsts.Add(all.Count);
            Words = all.ToArray();
            Firsts = firsts.ToArray();
        }

        /// <summary>
        /// Takes over what an older transcript has in parts that nobody listened to this time: what was cut out of the video
        /// before can still be put back word by word.
        /// </summary>
        public void Complete(Transcript old)
        {
            if (Language.Length == 0) Language = old.Language;
            if (old.Language != Language && old.Language.Length > 0) return;
            List<SpokenSentence> all = new List<SpokenSentence>(Sentences);
            foreach (SpokenSentence s in old.Sentences)
            {
                SpokenSentence rest = null;
                foreach (SpokenWord word in s.Words)
                {
                    if (Covered.Exists(delegate(Passage p) { return word.Middle >= p.Start && word.Middle < p.End; }))
                    {
                        rest = null;
                        continue;
                    }
                    SpokenWord w = Json.Copy(word);
                    SpokenSentence around = Sentences.Find(delegate(SpokenSentence n) { return n.Words[0].Start <= w.Start && w.Start < n.Words[n.Words.Count - 1].Start; });
                    if (around != null)
                    {
                        around.Words.Insert(around.Words.FindIndex(delegate(SpokenWord n) { return n.Start > w.Start; }), w);
                        rest = null;
                        continue;
                    }
                    // A sentence that was heard across a cut ends where the new text begins.
                    if (rest != null && Sentences.Exists(delegate(SpokenSentence n) { return n.Words[0].Start > rest.Words[rest.Words.Count - 1].Start && n.Words[0].Start <= w.Start; })) rest = null;
                    if (rest == null) all.Add(rest = new SpokenSentence());
                    rest.Words.Add(w);
                }
            }
            Sentences = all.OrderBy(s => s.Words[0].Start).ToList();
            Covered.AddRange(old.Covered);
            Covered = Passage.Joined(Covered);
            WasRead();
        }

        /// <summary>One line, one space between words, letters with their marks as one character.</summary>
        public static string Clean(string text)
        {
            StringBuilder b = new StringBuilder();
            bool gap = false;
            foreach (char c in Normal(text))
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    gap = b.Length > 0;
                    continue;
                }
                if (gap) b.Append(' ');
                gap = false;
                b.Append(c);
            }
            return b.ToString();
        }

        static string Normal(string text)
        {
            try
            {
                return text.IsNormalized() ? text : text.Normalize();
            }
            catch (ArgumentException)       // half a character
            {
                return "";
            }
        }

        /// <summary>The sentence that the word belongs to.</summary>
        public int SentenceOf(int word)
        {
            int i = Array.BinarySearch(Firsts, word);
            return i >= 0 ? i : ~i - 1;
        }

        /// <summary>Null: the recording has not been written down yet, or the file is damaged.</summary>
        /// <param name="isBusy">There is one, but it cannot be opened right now: another program has it.</param>
        public static Transcript Load(string path, out bool isBusy)
        {
            isBusy = false;
            try
            {
                if (File.Exists(path)) return Json.To<Transcript>(Json.Parse(File.ReadAllText(path)));
            }
            catch (FormatException) { }
            catch (IOException)
            {
                isBusy = File.Exists(path);
            }
            catch (UnauthorizedAccessException)
            {
                isBusy = File.Exists(path);
            }
            return null;
        }

        public void Save(string path)
        {
            Files.WriteSafely(path, Json.Write(Json.From(this), false));
        }
    }
}
