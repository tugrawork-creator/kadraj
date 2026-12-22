using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// What was found in a recording, as highlights.json beside it, so that nobody has to look for it a second time. It says when
    /// and why, and nothing of what was said or written there.
    /// </summary>
    sealed class HighlightNotes : Model
    {
        public const string FileName = "highlights.json";
        /// <summary>Another number: another Kadraj has looked, which has other rules.</summary>
        const int CurrentRules = 1;
        /// <summary>Nobody sets so many marks. The file may come from anywhere.</summary>
        const int Most = 1000;
        /// <summary>So many marks do not need a quarter of it (bytes). More is not even read.</summary>
        const long Largest = 1 << 20;

        [Required] public int Rules;
        /// <summary>Length of the recording that it is about (seconds)</summary>
        [Required] public double Duration;
        /// <summary>The best one comes first.</summary>
        [Required] public List<Moment> Moments = new List<Moment>();
        /// <summary>See HighlightReport.Curve; per cent</summary>
        public List<int> Curve = new List<int>();

        public sealed class Moment : Model
        {
            [Required] public double From, Until, Best;
            public double Score;
            public List<HighlightReason> Reasons = new List<HighlightReason>();
        }

        static readonly HighlightReason[] All = (HighlightReason[])Enum.GetValues(typeof(HighlightReason));

        /// <summary>Null: nobody has looked yet, or it is not to be used.</summary>
        public static HighlightReport Load(string folder, Project p)
        {
            try
            {
                FileInfo file = new FileInfo(Path.Combine(folder, FileName));
                if (!file.Exists || file.Length > Largest) return null;
                HighlightNotes notes = Json.To<HighlightNotes>(Json.Parse(File.ReadAllText(file.FullName)));
                if (notes == null || notes.Rules != CurrentRules || Math.Abs(notes.Duration - p.Duration) > 0.5 || notes.Moments.Count > Most) return null;
                HighlightReport report = new HighlightReport();
                foreach (Moment m in notes.Moments)
                {
                    if (!(m.From >= 0 && m.Best >= m.From && m.Until >= m.Best && m.Until > m.From && m.Until <= p.Duration + 0.5)) return null;
                    report.Moments.Add(new Highlight { From = m.From, Until = Math.Min(m.Until, p.Duration), Best = Math.Min(m.Best, p.Duration), Score = m.Score, Reasons = m.Reasons.Aggregate((HighlightReason)0, (all, r) => all | r) });
                }
                if (notes.Curve.Count > 0 && notes.Curve.Count <= HighlightFinder.MostOfCurve) report.Curve = notes.Curve.Select(c => (float)Maths.Clamp(c / 100.0, 0, 1)).ToArray();
                return report;
            }
            catch (FormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>If it cannot be written, somebody has to look again the next time.</summary>
        public static void Save(string folder, Project p, HighlightReport report)
        {
            HighlightNotes notes = new HighlightNotes { Rules = CurrentRules, Duration = p.Duration };
            if (report.Curve != null) notes.Curve = report.Curve.Select(c => (int)Math.Round(c * 100)).ToList();
            foreach (Highlight h in report.Moments.Take(Most))
                notes.Moments.Add(new Moment
                {
                    From = Rounded(h.From), Until = Rounded(h.Until), Best = Maths.Clamp(Rounded(h.Best), Rounded(h.From), Rounded(h.Until)), Score = Rounded(h.Score),
                    Reasons = All.Where(r => (h.Reasons & r) != 0).ToList()
                });
            try
            {
                // Not where the recording was deleted in the meantime
                if (Directory.Exists(folder)) Files.WriteSafely(Path.Combine(folder, FileName), Json.Write(Json.From(notes)));
            }
            catch (IOException e)
            {
                CrashLog.Write(e);
            }
            catch (UnauthorizedAccessException e)
            {
                CrashLog.Write(e);
            }
        }

        static double Rounded(double value)
        {
            return Math.Round(value, 3);
        }
    }
}
