using System;
using System.Collections.Generic;
using System.Text;

namespace Kadraj.Models
{
    /// <summary>Where a new topic begins in the video.</summary>
    sealed class Chapter : Model
    {
        /// <summary>SOURCE seconds, so that it stays with what is said there when something before it is cut out.</summary>
        [Required] public double Start;
        [Required] public string Title = "";
    }

    /// <summary>What YouTube asks for when a video is uploaded: suggestions made from the text of the recording.</summary>
    sealed class VideoTexts : Model
    {
        /// <summary>Seconds and number. YouTube shows either all chapters or none.</summary>
        const double ShortestChapter = 10;
        const int FewestChapters = 3;

        public List<string> Titles = new List<string>();
        public string Description = "";
        public List<Chapter> Chapters = new List<Chapter>();

        /// <summary>
        /// The chapters at their times in the edited video (whole seconds), as YouTube takes them: the first one at the
        /// beginning, none too short, at least three. Nothing if there are not enough of them.
        /// </summary>
        public List<Chapter> ChaptersIn(TimeMap map)
        {
            List<Chapter> all = new List<Chapter>();
            foreach (Chapter c in Chapters) all.Add(new Chapter { Start = Math.Floor(map.NearestOutputTime(c.Start)), Title = c.Title });
            // Equal ones have to stay in their order, which List.Sort does not promise.
            for (int i = 1; i < all.Count; i++)
                for (int k = i; k > 0 && all[k - 1].Start > all[k].Start; k--)
                {
                    Chapter c = all[k];
                    all[k] = all[k - 1];
                    all[k - 1] = c;
                }
            double end = Math.Floor(map.OutputDuration);
            // What was cut out of the video altogether
            for (int i = all.Count - 1; i >= 0; i--) if (Length(all, i, end) <= 0) all.RemoveAt(i);
            if (all.Count > 0) all[0].Start = 0;
            for (int i = 0; i < all.Count; )
            {
                if (Length(all, i, end) >= ShortestChapter) i++;
                // Short ones in a row become one.
                else if (i + 1 < all.Count && Length(all, i + 1, end) < ShortestChapter) all.RemoveAt(i + 1);
                else
                {
                    // The time of a single one goes to the one before it, at the beginning to the next one.
                    if (i == 0 && all.Count > 1) all[1].Start = 0;
                    all.RemoveAt(i);
                }
            }
            return all.Count >= FewestChapters ? all : new List<Chapter>();
        }

        static double Length(List<Chapter> all, int i, double end)
        {
            return (i + 1 < all.Count ? all[i + 1].Start : end) - all[i].Start;
        }

        /// <summary>For the field "Description": the text, and the chapters below it.</summary>
        public string FullDescription(TimeMap map)
        {
            StringBuilder b = new StringBuilder(Description);
            List<Chapter> chapters = ChaptersIn(map);
            if (chapters.Count > 0 && b.Length > 0) b.Append("\n\n");
            for (int i = 0; i < chapters.Count; i++) b.Append(i > 0 ? "\n" : "").Append(Clock((int)chapters[i].Start)).Append(' ').Append(chapters[i].Title);
            return b.ToString();
        }

        static string Clock(int t)
        {
            return t >= 3600 ? string.Format("{0}:{1:00}:{2:00}", t / 3600, t / 60 % 60, t % 60) : string.Format("{0:00}:{1:00}", t / 60, t % 60);
        }
    }
}
