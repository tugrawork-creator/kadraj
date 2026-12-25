using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.App
{
    /// <summary>
    /// Writes down everything that both versions of Kadraj have to find out in the same way from a text: what a cut leaves,
    /// how subtitles are divided, where words begin ... scripts/compat_text.py makes up the cases and compares the two.
    /// The same lines as TextTools.swift.
    /// </summary>
    static class TextTools
    {
        sealed class Cases : Model
        {
            public List<Case> All = new List<Case>();
        }

        sealed class Case : Model
        {
            public string Name = "";
            public Project Project;
            public Transcript Transcript, Older;
            public List<Step> Steps = new List<Step>();
            /// <summary>What a language model may answer</summary>
            public string Answer = "";
            public Sound Sound;
        }

        sealed class Step : Model
        {
            public string Do = "", Text = "";
            public int First, Last;
        }

        /// <summary>A made-up recording: how loud it is for how many steps, and what a recognition has heard.</summary>
        sealed class Sound : Model
        {
            public double Duration;
            public List<double> Levels = new List<double>(), Noise = new List<double>();
            public List<int> Counts = new List<int>();
            public List<Passage> Parts = new List<Passage>();
            public int Longest;
            public List<string> Answers = new List<string>();
        }

        static StringBuilder o;

        public static int Run(string cases, string output)
        {
            o = new StringBuilder();
            List<Case> all = Json.To<Cases>(Json.Parse(File.ReadAllText(cases))).All;
            foreach (Case c in all) Write(c);
            File.WriteAllText(output, o.ToString());
            Console.WriteLine(all.Count + " örnek");
            return 0;
        }

        /// <summary>Has a whole sound or film written down by this computer, and tells how long that took.</summary>
        public static int Transcribe(string language, string file, string output)
        {
            SpeechModel model = SpeechModel.For(language);
            if (model == null) throw new UserException("Bu dil bu bilgisayarda yazıya dökülemiyor: " + language);
            double duration;
            using (AudioReader r = AudioReader.Open(file)) duration = r.Duration;
            Stopwatch clock = Stopwatch.StartNew(), work = null;
            int last = -1;
            Transcript t = Recognizer.Run(new SpeechOrder { File = file, Duration = duration, Parts = new List<Passage> { new Passage { End = duration } }, Model = model }, CancellationToken.None, delegate(int stage, double done)
            {
                if (stage != last) Console.WriteLine("  " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s: " + stage);
                if (stage != Recognizer.Fetching && work == null) work = Stopwatch.StartNew();
                last = stage;
            }).Transcript;
            Console.WriteLine(duration.ToString("0") + " s ses, " + work.Elapsed.TotalSeconds.ToString("0.0") + " s sürdü; " + t.Words.Length + " söz, " + t.Sentences.Count + " cümle");
            o = new StringBuilder();
            foreach (SpokenSentence s in t.Sentences) Line(s.Words[0].Start.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), string.Join(" ", s.Words.Select(w => w.Text)));
            foreach (SpokenWord w in t.Words) Line("word", Show(w));
            File.WriteAllText(output, o.ToString());
            return 0;
        }

        static void Line(string title, params object[] values)
        {
            o.Append(title).Append(':');
            foreach (object v in values) o.Append(' ').Append(v);
            o.Append('\n');
        }

        /// <summary>Millionths of a second</summary>
        static long Micro(double seconds)
        {
            return (long)Math.Floor(seconds * 1000000 + 0.5);
        }

        static string Bits(IEnumerable<bool> values)
        {
            return string.Concat(values.Select(v => v ? "1" : "0"));
        }

        static string Show(Passage p)
        {
            return Micro(p.Start) + "-" + Micro(p.End);
        }

        static string Show(SpokenWord w)
        {
            return "[" + w.Text + "] " + Micro(w.Start) + " " + Micro(w.End) + " " + (w.From.HasValue ? Micro(w.From.Value).ToString() : "-") + " " + (w.To.HasValue ? Micro(w.To.Value).ToString() : "-");
        }

        static void Write(Transcript t)
        {
            Line("language", t.Language);
            foreach (Passage p in t.Covered) Line("covered", Show(p));
            Line("sentences", string.Join(" ", t.Firsts));
            foreach (SpokenWord w in t.Words) Line("word", Show(w));
        }

        static void Write(SpokenText s, Project p)
        {
            bool[] kept = s.Kept(p.Clips);
            foreach (Clip c in p.Clips) Line("clip", Micro(c.SourceStart), Micro(c.SourceEnd), Micro(c.Speed));
            Line("kept", Bits(kept));
            foreach (Correction c in p.Corrections) Line("correction", Micro(c.Start), "[" + c.Was + "]", "[" + c.Text + "]");
            string[] texts = s.Texts(p.Corrections);
            Line("texts", string.Join("|", texts));
            Line("shown", string.Join("|", s.Shown(s.WordsIn(kept), texts)));
            foreach (Filler f in Fillers.Find(texts, s.Transcript.Language, s.WordsIn(kept))) Line("filler", "[" + f.Name + "]", f.IsSound ? "sound" : "word", f.Length, string.Join(",", f.Places));
            Subtitles look = new Subtitles(p, s);
            Line("subtitles", look.LineLength, look.IsFromRight ? "right" : "left", look.Words.Length);
            foreach (Cue c in look.Cues)
            {
                int[] places, others = { 0 };
                string upper = look.Line(c, 0, out places), lower = c.Upper < c.Count ? look.Line(c, 1, out others) : "";
                Line("cue", c.Start, c.End, c.First, c.Count, c.Upper, upper + " / " + lower, string.Join(",", places), string.Join(",", others));
            }
            TimeMap map = p.TimeMap;
            for (int i = 0; i <= 12; i++)
            {
                double time = map.OutputDuration * i / 12;
                Cue c = look.At(time);
                Line("moment", Micro(time), c == null ? "-" : c.First + " " + look.SpokenAt(c, time));
            }
            Line("srt", Subtitles.ForFile(p, s).ToSrt().Replace("\r\n", "¶"));
        }

        static void Write(Case c)
        {
            o.Append("== ").Append(c.Name).Append('\n');
            if (c.Sound != null) Write(c.Sound);
            if (c.Transcript == null || c.Project == null) return;
            string language = c.Transcript.Language;
            Write(c.Transcript);
            foreach (SpokenWord w in c.Transcript.Words)
            {
                string t = w.Text;
                Line("letters", "[" + Letters.Core(t) + "]", "[" + Letters.Plain(t, language) + "]", "[" + Letters.Capitalized(t, language) + "]", Letters.Width(t), Letters.StartsWithCapital(t) ? "A" : "a");
            }
            Project p = c.Project;
            SpokenText s = new SpokenText(c.Transcript, p.Duration);
            foreach (SpokenItem i in s.Items) Line("item", i.Word, Micro(i.From), Micro(i.To));
            for (int i = 0; i <= c.Transcript.Sentences.Count; i++) Line("first", s.FirstItem(i));
            for (int i = 0; i <= 20; i++)
            {
                int item = s.ItemAt(p.Duration * i / 20);
                Line("at", item, item < 0 ? -1 : s.SentenceAt(item));
            }
            Write(s, p);
            Write(c, s, p);
            List<Passage> inside = Passage.Of(p.Clips);
            foreach (Passage x in inside) Line("part", Show(x));
            foreach (Passage x in Passage.Without(inside, c.Transcript.Covered)) Line("missing", Show(x));
            foreach (Step step in c.Steps)
            {
                int first = step.First, last = Math.Min(step.Last, (step.Do == "correct" ? s.Words.Length : s.Items.Length) - 1);
                if (first > last) continue;
                bool[] chosen = new bool[s.Items.Length];
                for (int i = 0; i < chosen.Length; i++) chosen[i] = i >= first && i <= last;
                Line("step", step.Do, first, last, "[" + step.Text + "]");
                if (step.Do == "correct") p.Corrections = s.Correct(p.Corrections, first, last, step.Text);
                else
                {
                    List<Clip> clips = step.Do == "cut" ? s.Cut(p.Clips, chosen) : s.Restore(p.Clips, chosen);
                    if (clips.Count == 0) Line("nothing left");
                    else p.Clips = clips;
                }
                Write(s, p);
            }
            if (c.Older == null) return;
            Transcript t2 = Json.Copy(c.Transcript);
            t2.WasRead();
            t2.Complete(c.Older);
            Write(t2);
            s = new SpokenText(t2, p.Duration);
            p.Corrections = s.Adopt(p.Corrections);
            Write(s, p);
        }

        static void Write(Case c, SpokenText s, Project p)
        {
            List<Suggestions.Line> lines = Suggestions.LinesOf(p, s);
            Line("prompt", Suggestions.Prompt(lines, p.TimeMap.OutputDuration).Replace("\n", "¶"));
            Line("cost", Micro(Suggestions.CostOf(lines)));
            VideoTexts texts = Suggestions.Read(c.Answer, lines);
            if (texts == null)
            {
                Line("no suggestions");
                return;
            }
            foreach (string t in texts.Titles) Line("title", "[" + t + "]");
            foreach (Chapter x in texts.Chapters) Line("chapter", Micro(x.Start), "[" + x.Title + "]");
            Line("description", texts.FullDescription(p.TimeMap).Replace("\n", "¶"));
        }

        static void Write(Sound s)
        {
            List<float> power = new List<float>();
            for (int i = 0; i < s.Counts.Count; i++)
                for (int k = 0; k < s.Counts[i]; k++) power.Add((float)(s.Levels[i] * s.Noise[power.Count % s.Noise.Count]));
            float[] all = power.ToArray();
            foreach (Tape t in new Tape(s.Parts, all.Length).Split(all, s.Longest)) Line("tape", t.Length, string.Join(" ", t.Pieces.Select(x => x.At + "," + x.Start + "," + x.Count)));
            WordTimes times = new WordTimes(all, s.Duration);
            Line("speech", (long)Math.Floor(times.Speech * 1000 + 0.5), times.IsSilent ? "silent" : "");
            Line("tape costs", Micro(Recognizer.CostOf(s.Parts)));
            Write(Recognizer.Rehearse(all, s.Duration, s.Parts, s.Longest, s.Answers));
        }
    }
}
