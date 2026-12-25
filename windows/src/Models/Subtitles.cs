using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Kadraj.Rendering;

namespace Kadraj.Models
{
    /// <summary>
    /// What is said in the edited video, as subtitles. Both versions of Kadraj have to come to the same result: in the
    /// picture and in the .srt file beside the video. The same as Subtitles.swift.
    /// </summary>
    sealed class Subtitles
    {
        /// <summary>Nobody understands more at this speed, and nobody could read it.</summary>
        const double FastestSpeed = 2.001;
        /// <summary>Longer lines are hard to read, however much room there is: normal ones and those of a few words.</summary>
        const int Longest = 42, LongestBrief = 20;

        public readonly SubtitleWord[] Words;
        public readonly Cue[] Cues;
        /// <summary>The most characters in a line</summary>
        public readonly int LineLength;
        /// <summary>Arabic, Hebrew, Urdu</summary>
        public readonly bool IsFromRight;
        /// <summary>"tr"; what the recognizer has said</summary>
        public readonly string Language = "";
        readonly bool isBrief;
        readonly TimeMap map;

        /// <summary>Nothing to show.</summary>
        public static readonly Subtitles None = new Subtitles();

        Subtitles()
        {
            Words = new SubtitleWord[0];
            Cues = new Cue[0];
        }

        /// <summary>As they are shown in the video.</summary>
        public Subtitles(Project project, SpokenText text) : this(project, text, project.Subtitles.Length, Characters(project)) { }

        Subtitles(Project project, SpokenText text, SubtitleLength length, int lineLength)
        {
            LineLength = lineLength;
            Language = text.Transcript.Language ?? "";
            IsFromRight = Letters.IsFromRight(text.Transcript.Language);
            map = project.TimeMap;
            isBrief = length == SubtitleLength.FewWords;
            List<SubtitleWord> words = CueMaker.Prepare(Spoken(project, text, map));
            Cues = CueMaker.Make(words, text.Transcript.Language, length, lineLength, Milliseconds(map.OutputDuration));
            Words = words.ToArray();
        }

        /// <summary>For a file of their own: players show them in their own way, so they do not depend on how they look in the video.</summary>
        public static Subtitles ForFile(Project project, SpokenText text)
        {
            return new Subtitles(project, text, SubtitleLength.TwoLines, Longest);
        }

        /// <summary>Whether both projects have the same subtitles, however they look.</summary>
        public static bool AreSame(Project a, Project b)
        {
            return a.Subtitles.Length == b.Subtitles.Length && Characters(a) == Characters(b) && Json.Same(a.Clips, b.Clips) && Json.Same(a.Corrections, b.Corrections);
        }

        static int Milliseconds(double seconds)
        {
            return (int)Math.Floor(seconds * 1000 + 0.5);
        }

        /// <summary>The words of the video and when they are said there.</summary>
        static List<SubtitleWord> Spoken(Project project, SpokenText text, TimeMap map)
        {
            int count = text.Words.Length, i = 0;
            bool[] isIn = new bool[count];
            int[] starts = new int[count], ends = new int[count];
            foreach (TimeMap.Entry e in map.Entries)
            {
                Clip c = e.Clip;
                while (i < count && text.Words[i].Middle < c.SourceStart) i++;
                for (; i < count && text.Words[i].Middle < c.SourceEnd; i++)
                {
                    isIn[i] = c.Speed <= FastestSpeed;
                    starts[i] = Milliseconds(e.OutputStart + (Math.Max(text.Words[i].Start, c.SourceStart) - c.SourceStart) / c.Speed);
                    ends[i] = Math.Max(starts[i], Milliseconds(e.OutputStart + (Math.Min(text.Words[i].End, c.SourceEnd) - c.SourceStart) / c.Speed));
                }
            }
            string[] shown = text.Shown(isIn, text.Texts(project.Corrections));
            List<SubtitleWord> words = new List<SubtitleWord>();
            for (i = 0; i < count; i++) if (shown[i].Length > 0) Add(words, shown[i], starts[i], ends[i], text.Transcript.SentenceOf(i));
            return words;
        }

        /// <summary>A correction may be several words: each gets its part of the time.</summary>
        static void Add(List<SubtitleWord> words, string text, int start, int end, int sentence)
        {
            long time = end - start;
            int place = 0;
            foreach (string part in text.Split(' '))
            {
                int next = place + part.Length + 1;
                words.Add(new SubtitleWord
                {
                    Text = part, Sentence = sentence,
                    Start = start + (int)(time * place / (text.Length + 1)), End = start + (int)(time * next / (text.Length + 1)),
                });
                place = next;
            }
        }

        // ------------------------------------------------------------------ Size

        /// <summary>Height of the letters, reference pixels</summary>
        public static double FontSize(SubtitleStyle style)
        {
            return (style.Length == SubtitleLength.FewWords ? 76 : 50) * Maths.Sane(style.Size, 0.5, 2, 1);
        }

        /// <summary>Upright videos are watched on telephones, where buttons and a description lie over them.</summary>
        public static bool IsUpright(double aspect)
        {
            return aspect < 0.7;
        }

        /// <summary>How wide a line may be, reference pixels</summary>
        public static double Room(double aspect)
        {
            return 1080 * Math.Max(1, aspect) * (IsUpright(aspect) ? 0.66 : 0.84);
        }

        static int Characters(Project project)
        {
            int most = project.Subtitles.Length == SubtitleLength.FewWords ? LongestBrief : Longest;
            return (int)Maths.Clamp(Math.Floor(Room(Scene.Aspect(project)) / (FontSize(project.Subtitles) * 0.5)), 8, most);
        }

        /// <summary>Where their upper edge is, on a canvas of this height. The lowest part belongs to the controls of players.</summary>
        public static double Top(SubtitlePosition position, double aspect, double canvas, double height)
        {
            bool isUpright = IsUpright(aspect);
            switch (position)
            {
                case SubtitlePosition.Top: return canvas * (isUpright ? 0.15 : 0.07);
                case SubtitlePosition.Middle: return (canvas - height) / 2;
                default: return canvas * (isUpright ? 0.76 : 0.93) - height;
            }
        }

        // ------------------------------------------------------------------ Showing

        /// <summary>When a moment of the recording is in the edited video.</summary>
        public double VideoTime(double source)
        {
            return map.NearestOutputTime(source);
        }

        /// <summary>The cue at a moment of the edited video (seconds); null = none</summary>
        public Cue At(double time)
        {
            int t = Milliseconds(time), low = 0, high = Cues.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Cues[middle].End <= t) low = middle + 1;
                else high = middle;
            }
            return low < Cues.Length && Cues[low].Start <= t ? Cues[low] : null;
        }

        /// <summary>The word of the cue that is being said: 0 ... Count - 1</summary>
        public int SpokenAt(Cue cue, double time)
        {
            int t = Milliseconds(time), i = 0;
            while (i + 1 < cue.Count && Words[cue.First + i + 1].Start <= t) i++;
            return i;
        }

        /// <param name="line">0 or 1</param>
        /// <param name="places">Where each of its words begins, and the end</param>
        public string Line(Cue cue, int line, out int[] places)
        {
            int first = cue.First + (line == 0 ? 0 : cue.Upper), end = cue.First + (line == 0 ? cue.Upper : cue.Count);
            StringBuilder b = new StringBuilder();
            places = new int[end - first + 1];
            for (int i = first; i < end; i++)
            {
                if (i > first && Letters.HasSpaceBetween(Words[i - 1].Text, Words[i].Text)) b.Append(' ');
                places[i - first] = b.Length;
                b.Append(isBrief && i == cue.First + cue.Count - 1 ? CueMaker.WithoutEnding(Words[i]) : Words[i].Text);
            }
            places[end - first] = b.Length;
            return b.ToString();
        }

        /// <summary>
        /// The file that YouTube and players take. Nowhere is written down how it has to look, so this is what all of them
        /// understand: no two subtitles at once, no styles, none of the characters that some take for one.
        /// </summary>
        public string ToSrt()
        {
            StringBuilder b = new StringBuilder();
            int before = -1;
            for (int i = 0; i < Cues.Length; i++)
            {
                Cue c = Cues[i];
                int start = Math.Max(c.Start, before + 1), end = before = Math.Max(c.End, start + 1);
                b.Append(i + 1).Append("\r\n").Append(Clock(start)).Append(" --> ").Append(Clock(end)).Append("\r\n");
                for (int line = 0; line < (c.Upper < c.Count ? 2 : 1); line++)
                {
                    int[] places;
                    b.Append(Line(c, line, out places).Replace('<', '‹').Replace('>', '›').Replace("{\\", "{ \\")).Append("\r\n");
                }
                b.Append("\r\n");
            }
            return b.ToString();
        }

        static string Clock(int t)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", t / 3600000, t / 60000 % 60, t / 1000 % 60, t % 1000);
        }
    }
}
