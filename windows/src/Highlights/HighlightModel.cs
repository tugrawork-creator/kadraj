using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// What the window of the best moments is about: which ones there are, which one is looked at, which ones are to become one
    /// video, and in which shape. Whatever is looked at is what will be made.
    /// </summary>
    sealed class HighlightModel
    {
        /// <summary>Several moments that Kadraj puts together by itself are not longer than this, nor is a clip shorter than that (seconds).</summary>
        public const double Minute = 60, Shortest = 1;
        /// <summary>If less than this is left of a moment after what the user has cut out, there is nothing to show (seconds).</summary>
        const double Least = 2;
        /// <summary>More only if the user has set more marks.</summary>
        const int Most = 12;

        /// <summary>
        /// All that was found, also what the user has cut out; the best one comes first. Of a moment that was found once more there
        /// are several versions, and what the user already had of it comes before that.
        /// </summary>
        readonly List<List<Highlight>> known = new List<List<Highlight>>();
        /// <summary>Those of them that are shown</summary>
        readonly List<Highlight> moments = new List<Highlight>();
        readonly List<Highlight> ticked = new List<Highlight>();
        /// <summary>Those that the user has made longer or shorter, and where each of them is at its best: an end may be pulled over that place and back.</summary>
        readonly Dictionary<Highlight, double> stretched = new Dictionary<Highlight, double>();
        Project recording;
        /// <summary>What it looks like, see HighlightClips.PrintOf</summary>
        string print;
        DateTime spokenAt;
        ClipShape shape;
        Crop foundFace;
        bool showsFace = true;
        /// <summary>The user has begun to choose. Before that, another list may show another moment.</summary>
        bool wasUsed;

        /// <summary>Another list, another choice or another shape</summary>
        public event Action Changed;

        public HighlightModel(Project recording)
        {
            this.recording = recording;
            print = HighlightClips.PrintOf(recording);
        }

        // ------------------------------------------------------------------ The moments

        /// <summary>The best one comes first.</summary>
        public IList<Highlight> Moments { get { return moments.AsReadOnly(); } }

        /// <summary>The one that is looked at, unless several are looked at together; null = there is none.</summary>
        public Highlight Selected { get; private set; }
        /// <summary>The ticked ones are looked at, as one video.</summary>
        public bool IsJoined { get; private set; }

        public int TickedCount { get { return ticked.Count; } }
        public double TickedLength { get { return HighlightClips.Length(recording, ticked); } }

        public bool IsTicked(Highlight h)
        {
            return ticked.Contains(h);
        }

        /// <summary>The user has pointed to it. Kadraj has found nothing special there.</summary>
        public static bool IsOwn(Highlight h)
        {
            return h.Reasons == 0;
        }

        /// <summary>Its place among the best; 0 = the user has pointed to it.</summary>
        public int NumberOf(Highlight h)
        {
            return IsOwn(h) ? 0 : moments.IndexOf(h) + 1;
        }

        /// <summary>What is looked at</summary>
        public IList<Highlight> Shown
        {
            get { return IsJoined ? ticked.OrderBy(h => h.From).ToList() : Selected != null ? new List<Highlight> { Selected } : new List<Highlight>(); }
        }

        /// <summary>
        /// The list, or a better one that has taken longer. What the user is looking at, what they have ticked and what they have
        /// made longer or shorter stays, and stays as it is.
        /// </summary>
        public void Take(IEnumerable<Highlight> found)
        {
            // Also what is cut out just now: the user may take the cut back.
            List<List<Highlight>> stay = known.Select(versions => versions.Where(IsUsed).ToList()).Where(versions => versions.Count > 0).ToList();
            known.Clear();
            known.AddRange(found.Select(h => new List<Highlight> { h }));
            foreach (List<Highlight> mine in stay)
            {
                int same = -1;
                double nearest = double.MaxValue;
                for (int i = 0; i < known.Count; i++)
                {
                    if (stay.Contains(known[i])) continue;
                    Highlight h = known[i][0];
                    foreach (Highlight old in mine)
                    {
                        // One that was made longer may reach over its neighbour. It is still the one that it was.
                        double best;
                        if (!stretched.TryGetValue(old, out best)) best = old.Best;
                        if (Math.Abs(h.Best - best) >= nearest || !(h.Best >= old.From && h.Best <= old.Until || old.Best >= h.From && old.Best <= h.Until)) continue;
                        nearest = Math.Abs(h.Best - best);
                        same = i;
                    }
                }
                if (same < 0)
                {
                    known.Add(mine);
                    continue;
                }
                Highlight again = known[same][0];
                foreach (Highlight old in mine)
                {
                    old.Score = again.Score;
                    old.Reasons = again.Reasons;
                }
                if (!mine.Contains(again)) mine.Add(again);
                known[same] = mine;
            }
            Sift();
        }

        /// <summary>The user has ticked it, or made it longer or shorter.</summary>
        bool IsSet(Highlight h)
        {
            return ticked.Contains(h) || stretched.ContainsKey(h);
        }

        /// <summary>... or is looking at it.</summary>
        bool IsUsed(Highlight h)
        {
            return wasUsed && h == Selected || IsSet(h);
        }

        /// <summary>
        /// Of all that is known, what is still a part of the recording, and not more than anybody wants to look at. Of each moment
        /// there is the first version of which something is left, and another one only if the user has worked on that, too.
        /// </summary>
        void Sift()
        {
            List<Highlight> left = known.SelectMany(versions => versions.Where(IsLeft).Where((h, i) => i == 0 || IsSet(h))).ToList();
            int most = Math.Max(Most, left.Count(h => (h.Reasons & HighlightReason.Mark) != 0));
            moments.Clear();
            moments.AddRange(left.Where((h, i) => i < most || IsOwn(h) || IsUsed(h)));
            ticked.RemoveAll(h => !moments.Contains(h));
            IsJoined &= ticked.Count > 1;
            // Whoever is looking at a moment goes on with the version of it that there is now.
            if (!moments.Contains(Selected)) Selected = known.Where(versions => versions.Contains(Selected)).SelectMany(versions => versions).FirstOrDefault(moments.Contains);
            if (!wasUsed || Selected == null) Selected = moments.FirstOrDefault();
            Renew();
        }

        /// <summary>
        /// The user has not cut out (nearly) all of it. One that they have made very short themself is still one. Whatever was made
        /// faster counts as long as it was, and whatever was made slower as long as it is.
        /// </summary>
        bool IsLeft(Highlight h)
        {
            double left = Math.Max(HighlightClips.Left(recording, h), HighlightClips.Length(recording, new[] { h }));
            return left >= Math.Min(Math.Min(Least, 0.9 * (h.Until - h.From)), recording.Clips.Sum(c => c.SourceDuration));
        }

        /// <summary>
        /// What the user has cut out in the editor between these two moments (seconds of the recording). It is no part of a clip
        /// either. With the same moment twice: whether that one is cut out.
        /// </summary>
        public IList<Highlight> CutBetween(double from, double until)
        {
            const double nothing = 0.05;
            List<Highlight> cuts = new List<Highlight>();
            if (from == until)
            {
                if (!recording.Clips.Any(c => from >= c.SourceStart - nothing && from <= c.SourceEnd + nothing)) cuts.Add(new Highlight { From = from, Until = until, Best = from });
                return cuts;
            }
            double last = from;
            foreach (Clip c in recording.Clips.Where(c => c.SourceEnd > from && c.SourceStart < until).OrderBy(c => c.SourceStart))
            {
                if (c.SourceStart - last > nothing) cuts.Add(new Highlight { From = last, Until = c.SourceStart, Best = last });
                last = Math.Max(last, c.SourceEnd);
            }
            if (until - last > nothing) cuts.Add(new Highlight { From = last, Until = until, Best = last });
            return cuts;
        }

        /// <summary>Somebody is watching what is looked at: another list must not put something else there.</summary>
        public void Hold()
        {
            wasUsed |= Selected != null;
        }

        public void Select(Highlight h)
        {
            if (!moments.Contains(h)) return;
            wasUsed = true;
            Selected = h;
            IsJoined = false;
            Renew();
        }

        /// <summary>
        /// The user wants to see what was going on there (seconds of the recording). Kadraj may have missed something. False: that
        /// is cut out.
        /// </summary>
        public bool Point(double at)
        {
            Highlight own = new Highlight { Best = at, From = Math.Max(0, at - HighlightFinder.Before), Until = Math.Min(recording.Duration, at + HighlightFinder.After) };
            if (CutBetween(at, at).Count > 0 || !IsLeft(own)) return false;
            // One is enough for looking around. Those that are ticked, longer or shorter stay.
            known.RemoveAll(versions => versions.All(h => IsOwn(h) && !IsSet(h)));
            known.Add(new List<Highlight> { own });
            wasUsed = true;
            Selected = own;
            IsJoined = false;
            Sift();
            return true;
        }

        /// <summary>The next one in the list, or the one before</summary>
        public void Step(int by)
        {
            if (moments.Count > 0) Select(moments[Math.Max(0, Math.Min(moments.Count - 1, moments.IndexOf(Selected) + by))]);
        }

        /// <summary>It becomes a part of the video of several moments, or not any more. That is looked at from now on.</summary>
        public void Tick(Highlight h, bool isTicked)
        {
            if (!moments.Contains(h) || isTicked == ticked.Contains(h)) return;
            wasUsed = true;
            if (isTicked) ticked.Add(h);
            else ticked.Remove(h);
            if (ticked.Count == 1) Selected = ticked[0];
            IsJoined = ticked.Count > 1;
            Renew();
        }

        /// <summary>Those that are ticked, once more after another one was looked at</summary>
        public void Join()
        {
            if (ticked.Count < 2) return;
            IsJoined = true;
            Renew();
        }

        public void TickNone()
        {
            if (ticked.Count == 0) return;
            ticked.Clear();
            IsJoined = false;
            Renew();
        }

        /// <summary>As many of the best moments as have room in a minute</summary>
        List<Highlight> InAMinute()
        {
            List<Highlight> best = new List<Highlight>();
            foreach (Highlight h in moments) if (!IsOwn(h) && HighlightClips.Length(recording, best.Concat(new[] { h })) <= Minute) best.Add(h);
            return best;
        }

        /// <summary>There is more than one of them.</summary>
        public bool CanSummarize { get { return InAMinute().Count > 1; } }

        /// <summary>A minute has room for everything that was found: nothing is left out.</summary>
        public bool HasRoomForAll { get { return InAMinute().Count == moments.Count(h => !IsOwn(h)); } }

        /// <summary>The best moments of the game in a minute</summary>
        public void Summarize()
        {
            List<Highlight> best = InAMinute();
            if (best.Count < 2) return;
            wasUsed = true;
            ticked.Clear();
            ticked.AddRange(best);
            IsJoined = true;
            Renew();
        }

        /// <summary>The user wants it to begin or to end somewhere else (seconds of the recording).</summary>
        public void Stretch(Highlight h, double from, double until)
        {
            if (!moments.Contains(h)) return;
            wasUsed = true;
            double best;
            if (!stretched.TryGetValue(h, out best)) stretched[h] = best = h.Best;
            h.From = Math.Max(0, Math.Min(from, recording.Duration - Shortest));
            h.Until = Math.Min(recording.Duration, Math.Max(until, h.From + Shortest));
            h.Best = Math.Max(h.From, Math.Min(h.Until, best));
            Renew();
        }

        // ------------------------------------------------------------------ The recording and its shape

        /// <summary>The user may change it in the editor while this window is open.</summary>
        public Project Recording
        {
            get { return recording; }
            set
            {
                recording = value;
                print = HighlightClips.PrintOf(value);
                Sift();
            }
        }

        /// <summary>When what is said in it was written down. The recording itself does not say that there is another text now.</summary>
        public DateTime SpokenAt
        {
            get { return spokenAt; }
            set
            {
                if (spokenAt == value) return;
                spokenAt = value;
                Renew();
            }
        }

        /// <summary>It is wide, so there is something to be turned.</summary>
        public bool CanTurn { get { return Arrangement.IsWide(recording); } }

        public ClipShape Shape
        {
            get { return CanTurn ? shape : ClipShape.Same; }
            set
            {
                Hold();
                shape = value;
                Renew();
            }
        }

        /// <summary>A film that shows a game and perhaps a face, too, but nobody has looked where yet</summary>
        public bool MayHaveFace { get { return recording.Screen.IsFilm && !recording.HasCameraVideo && foundFace == null; } }

        /// <summary>Where the face is in such a film</summary>
        public Crop FoundFace
        {
            get { return foundFace; }
            set
            {
                foundFace = value;
                Renew();
            }
        }

        /// <summary>There is a face that could be above the game.</summary>
        public bool HasFace { get { return HighlightClips.ShowsFace(recording) || foundFace != null && !recording.HasCameraVideo; } }

        /// <summary>It is there, if there is one.</summary>
        public bool ShowsFace
        {
            get { return showsFace; }
            set
            {
                Hold();
                showsFace = value;
                Renew();
            }
        }

        // ------------------------------------------------------------------ The clip

        /// <summary>What is looked at, as it will be made: a copy of the recording that only has these moments. Null: nothing is looked at.</summary>
        public Project Clip { get; private set; }

        /// <summary>The same text for the same clip, also if it is looked at again later. The clip itself is another object then.</summary>
        public string Key { get; private set; }

        /// <summary>What it is called in the library</summary>
        public string Name { get { return HighlightClips.NameOf(recording, IsJoined ? 0 : moments.IndexOf(Selected) + 1, Shape != ClipShape.Same); } }

        /// <summary>The moment that its picture in the library shows (seconds of the recording)</summary>
        public double Best
        {
            get
            {
                Highlight h = IsJoined ? moments.First(ticked.Contains) : Selected;
                return Kept(h, h.Best);
            }
        }

        /// <summary>
        /// This second of a moment, or the nearest one that is still a part of the recording: no picture of a moment may show what
        /// the user has cut out.
        /// </summary>
        public double Kept(Highlight h, double at)
        {
            return Kept(h.From, h.Until, at);
        }

        /// <summary>The same for something else than a moment, between these two seconds</summary>
        public double Kept(double first, double last, double at)
        {
            // The picture at the very end of a piece is the first one that is gone.
            const double before = 0.05;
            double nearest = at, distance = double.PositiveInfinity;
            foreach (Clip c in recording.Clips)
            {
                double from = Math.Max(c.SourceStart, first), until = Math.Min(c.SourceEnd, last);
                if (until <= from) continue;
                double there = at < from ? from : at > until - before ? Math.Max(from, until - before) : at;
                if (Math.Abs(there - at) >= distance) continue;
                distance = Math.Abs(there - at);
                nearest = there;
            }
            return nearest;
        }

        void Renew()
        {
            IList<Highlight> shown = Shown;
            string key = shown.Count == 0 ? null : string.Join(" ", shown.Select(h => Say(h.From, h.Until))) + "\n" + Shape + "\n"
                + (Shape != ClipShape.Upright ? "" : showsFace + (foundFace == null ? "" : " " + Say(foundFace.X, foundFace.Y, foundFace.Width, foundFace.Height))) + "\n" + spokenAt.Ticks + "\n" + print;
            // The same one stays the same: it may just be playing.
            if (key != Key)
            {
                Key = key;
                Clip = key == null ? null : HighlightClips.Of(recording, shown, Shape, foundFace, showsFace);
                if (Clip != null && !(Clip.OutputDuration > 0)) Clip = null;
            }
            if (Changed != null) Changed();
        }

        static string Say(params double[] values)
        {
            return string.Join("-", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
        }
    }
}
