using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Models;

namespace Kadraj.Attempts
{
    /// <summary>
    /// What the window for "A Thousand Tries" knows: where in the recording somebody began to try once more, which of the tries
    /// get into the film, and how fast it is. The recording itself stays as it is. The thread of the interface.
    /// </summary>
    sealed class AttemptModel
    {
        /// <summary>Two beginnings that are not further apart are the same one (seconds of the recording).</summary>
        const double Same = 0.6;
        /// <summary>How fast the film can be</summary>
        public static readonly double[] Speeds = { 1, 2, 4 };

        readonly List<Beginning> beginnings = new List<Beginning>();
        List<Attempt> attempts;
        Project recording;
        double speed = 1;

        /// <summary>Something about the film is different now.</summary>
        public event Action Changed;

        public AttemptModel(Project recording)
        {
            this.recording = recording;
        }

        void Say()
        {
            attempts = null;
            if (Changed != null) Changed();
        }

        /// <summary>It may have been changed in the editor meanwhile.</summary>
        public Project Recording
        {
            get { return recording; }
            set
            {
                recording = value;
                Say();
            }
        }

        public double Speed
        {
            get { return speed; }
            set
            {
                if (speed == value) return;
                speed = value;
                Say();
            }
        }

        /// <summary>In their order</summary>
        public IList<Beginning> Beginnings { get { return beginnings.AsReadOnly(); } }

        /// <summary>All that are not left out, also those for which the film has no room</summary>
        public List<Attempt> Attempts { get { return attempts ?? (attempts = Attempt.Of(recording, beginnings, speed)); } }

        /// <summary>Those that get into the film: the last ones, because with the very last it worked.</summary>
        public List<Attempt> InFilm { get { return Attempts.Skip(Attempts.Count - AttemptPlan.Most).ToList(); } }

        public bool CanMake { get { return Attempts.Count >= AttemptPlan.Fewest; } }

        /// <summary>How long the film is (seconds): as long as the last one of them</summary>
        public double Length { get { return Attempts.Count == 0 ? 0 : Attempts[Attempts.Count - 1].Length; } }

        /// <summary>
        /// The last one goes on much longer than all others. Most likely it is over long before the recording is, and the user has
        /// not said where.
        /// </summary>
        public bool HasLongEnd
        {
            get
            {
                if (Attempts.Count < AttemptPlan.Fewest || IndexOf(Attempts[Attempts.Count - 1]) != beginnings.Count - 1 || Attempt.EndOf(beginnings, beginnings.Count - 1).HasValue) return false;
                double others = Attempts.Take(Attempts.Count - 1).Max(a => a.Length);
                return Length > 20 && Length > 2 * others;
            }
        }

        /// <summary>The same as long as the film would be the same</summary>
        public string Key
        {
            get { return speed + " " + string.Join(" ", InFilm.Select(a => a.Number + ":" + string.Join(",", a.Parts.Select(c => c.SourceStart + "-" + c.SourceEnd + "x" + c.Speed)))); }
        }

        int IndexOf(Attempt a)
        {
            return beginnings.FindIndex(b => b.At == a.From);
        }

        /// <summary>The attempt that belongs to it; null = it does not get into the film.</summary>
        public Attempt Of(Beginning b)
        {
            return Attempts.Find(a => a.From == b.At);
        }

        public double UntilOf(Beginning b)
        {
            return Attempt.UntilOf(recording, beginnings, beginnings.IndexOf(b));
        }

        /// <summary>The one that is going on at this moment (seconds of the recording); null = none is.</summary>
        public Beginning At(double time)
        {
            // Times are rounded in many places.
            Beginning b = beginnings.LastOrDefault(x => x.At <= time + 0.02);
            return b != null && time < UntilOf(b) + 0.02 ? b : null;
        }

        // ------------------------------------------------------------------ What the user does

        /// <summary>These were found. What the user has decided about those that are known stays.</summary>
        /// <returns>How many of them are new</returns>
        public int Add(IEnumerable<Beginning> found)
        {
            int before = beginnings.Count;
            foreach (Beginning f in found.OrderBy(f => f.At))
            {
                Beginning known = beginnings.Find(b => Math.Abs(b.At - f.At) < Same);
                if (known == null) beginnings.Add(new Beginning { At = f.At, Waiting = f.Waiting });
                else known.Waiting = f.Waiting;
            }
            Sort();
            Say();
            return beginnings.Count - before;
        }

        /// <summary>One begins here. If one is known that begins nearly here, that one is meant.</summary>
        public Beginning Begin(double time)
        {
            Beginning b = beginnings.Where(x => Math.Abs(x.At - time) < Same).OrderBy(x => Math.Abs(x.At - time)).FirstOrDefault();
            if (b == null) beginnings.Add(b = new Beginning { At = time });
            // Where the one before was over it goes on already.
            foreach (Beginning x in beginnings) if (x.End > time && x.End <= b.At) x.End = null;
            if (b.End <= time) b.End = null;
            b.At = time;
            b.IsOut = false;
            Sort();
            Say();
            return b;
        }

        /// <summary>The one that is going on here is over by now. False: none is, or it has only just begun.</summary>
        public bool End(double time)
        {
            // Whoever wants more of it again points to a place behind its end.
            Beginning b = beginnings.LastOrDefault(x => x.At <= time);
            if (b == null || time - b.At < Attempt.Least) return false;
            foreach (Beginning x in beginnings) if (x.End > b.At) x.End = null;
            b.End = time;
            Say();
            return true;
        }

        public void Leave(Beginning b, bool isOut)
        {
            if (b.IsOut == isOut) return;
            b.IsOut = isOut;
            Say();
        }

        /// <summary>Nothing begins there: what comes then belongs to the one before.</summary>
        public void Remove(Beginning b)
        {
            int i = beginnings.IndexOf(b);
            if (i < 0) return;
            // What the user has said about it is true of that one now.
            if (i > 0 && b.End.HasValue && !Attempt.EndOf(beginnings, i - 1).HasValue) beginnings[i - 1].End = b.End;
            beginnings.RemoveAt(i);
            Say();
        }

        public void Clear()
        {
            if (beginnings.Count == 0) return;
            beginnings.Clear();
            Say();
        }

        void Sort()
        {
            beginnings.Sort((a, b) => a.At.CompareTo(b.At));
        }
    }
}
