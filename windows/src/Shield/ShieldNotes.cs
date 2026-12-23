using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>Something private in a picture, wherever it was scrolled to.</summary>
    struct NamedPlace
    {
        public Area Place;
        /// <summary>The same one has the same number in the next picture, if that is known.</summary>
        public int Name;
    }

    /// <summary>
    /// Keeps in mind what a stream did not show, for the recording: there the same places stay covered until the user decides
    /// otherwise.
    ///
    /// What moves would need another cover in every picture. It is noted in steps of a quarter of a second instead, and each of
    /// them is as large as the way that was gone in it: rather too much is covered than a corner of something too little. The
    /// recording has pictures that nobody has looked at: where there are such, the ways between two looks count as well, but only
    /// for as long as the recording shows these pictures. Such a way can be as long as the screen is high.
    /// Times are those of RecordingClock, places are fractions of the picture. For any thread.
    /// </summary>
    sealed class ShieldNotes
    {
        const long Second = RecordingClock.Second;
        /// <summary>More covers than this of one kind nobody can handle. Then the steps become longer.</summary>
        const int Most = 1200;
        /// <summary>More places than this in one picture are noted as a single one.</summary>
        const int MostAtOnce = 60;
        /// <summary>Of what nobody has read, so many places at the same time are exact enough.</summary>
        const int MostUnread = 8;
        /// <summary>Longer steps would hide the whole screen where something moves all the time. Then rather fewer places at once.</summary>
        const long Longest = 64 * Second;
        /// <summary>A place that is off by so little is still the same one: it was read again.</summary>
        const double Near = 0.004;
        /// <summary>What changes back and forth within this time is one step.</summary>
        const long Short = Second / 10;
        /// <summary>What was noted for a picture is true so long before and after it.</summary>
        const long Around = Second / 20;
        /// <summary>The recording shows a picture until the next one is due: so long, at most, in seconds of the recording. The clock may stand still in between.</summary>
        const double Lasts = Around / (double)Second;
        /// <summary>When nobody has looked for so long, nobody knows any more what was seen.</summary>
        const long Gap = Second / 2;
        /// <summary>So late, at most, a picture of the screen is looked at after it has been taken for the recording.</summary>
        const long Late = Second / 4;

        /// <summary>What was hidden for a while</summary>
        sealed class Step
        {
            public long Began, From, Until;
            /// <summary>When it was seen the last time</summary>
            public long Seen;
            public List<Area> Places;
            /// <summary>Which one is which, for as long as it is known; null: only the region counts.</summary>
            public List<int> Names;

            public Step Copy()
            {
                return new Step { Began = Began, From = From, Until = Until, Seen = Seen, Places = new List<Area>(Places), Names = Names == null ? null : new List<int>(Names) };
            }
        }

        sealed class Track
        {
            public readonly HiddenKind Kind;
            public List<Step> Steps = new List<Step>();
            /// <summary>As they were given last, and when</summary>
            public List<Area> Given;
            public List<int> GivenNames;
            public long GivenAt = long.MinValue;
            /// <summary>What comes next goes on from there.</summary>
            public bool IsOpen;
            /// <summary>Of a step in which something moves</summary>
            public long Length = Second / 4;
            /// <summary>Only the ways between two looks: mostly there is nothing from one step to the next.</summary>
            public readonly bool AreWays;

            public Track(HiddenKind kind, bool areWays = false)
            {
                Kind = kind;
                AreWays = areWays;
            }

            /// <summary>Without what only the next picture needs</summary>
            public Track Copy()
            {
                return new Track(Kind, AreWays) { Steps = Steps.ConvertAll(s => s.Copy()), GivenAt = GivenAt, Length = Length };
            }
        }

        readonly object gate = new object();
        readonly Track windows = new Track(HiddenKind.Window), texts = new Track(HiddenKind.Text), unread = new Track(HiddenKind.Unread);
        readonly Track textWays = new Track(HiddenKind.Text, true), unreadWays = new Track(HiddenKind.Unread, true);

        /// <summary>What was longer ago is forgotten, where only the last moments are kept.</summary>
        public long Memory = long.MaxValue;
        /// <summary>From when until when nobody has looked at any picture, where that was not short</summary>
        readonly List<long[]> missed = new List<long[]>();

        /// <summary>A picture that the recording has from a pause</summary>
        sealed class Stray
        {
            public long Time;
            /// <summary>Where the recording begins to show it, and where the next one comes; long.MaxValue: it is the last one so far.</summary>
            public long From, Until = long.MaxValue;
        }

        /// <summary>Those that nobody has looked at</summary>
        readonly List<Stray> strays = new List<Stray>();
        volatile bool areTextsRead;

        /// <summary>Somebody looks for private texts in what is streamed.</summary>
        public bool AreTextsRead
        {
            get { return areTextsRead; }
            set
            {
                if (areTextsRead == value) return;
                areTextsRead = value;
                // The user does not want it any more, or the stream is over. What is there from now on is not hidden.
                if (!value) lock (gate) texts.IsOpen = unread.IsOpen = false;
            }
        }

        /// <summary>Since when the screen has looked as it did when somebody looked for texts the last time</summary>
        long appeared = long.MinValue;

        /// <summary>Whose windows these are must not be seen, at this moment and for a while before and after it. One call follows the other in time.</summary>
        public void AddWindows(long time, long before, long after, List<Area> places)
        {
            lock (gate) Add(windows, time, windows.IsOpen && time - windows.GivenAt <= Second ? Math.Min(time - before, windows.GivenAt) : time - before, after, places, null);
        }

        /// <summary>
        /// Every picture that goes into the recording. When that goes on after a pause, the first one may still be one of the pause.
        /// Usually it is what the screen shows by then, and somebody looks at it. If not, nobody knows what was in it, and it is
        /// hidden for as long as the recording shows it: on a slow computer the next one comes late.
        /// </summary>
        /// <param name="time">When it came to the screen</param>
        /// <param name="at">Where the recording has it</param>
        /// <param name="isStray">It came while the recording stood still.</param>
        public void AddPicture(long time, long at, bool isStray)
        {
            lock (gate)
            {
                if (strays.Count > 0 && strays[strays.Count - 1].Until == long.MaxValue) strays[strays.Count - 1].Until = at;
                if (isStray && areTextsRead) strays.Add(new Stray { Time = time, From = at });
            }
        }

        /// <summary>What was private on the screen when somebody looked, and what nobody had read by the time that was sent.</summary>
        /// <param name="since">When the screen began to look like that. The recording has it from then on, which can be a while before somebody looks.</param>
        /// <param name="first">Since when it had not looked any more as in the look before (Unseen.First)</param>
        /// <param name="lower">By how much things stood lower then (Unseen.Lower)</param>
        /// <param name="drift">Where nobody knows by how much; null: nowhere</param>
        public void AddTexts(long time, long since, long first, List<NamedPlace> places, List<Area> notRead, double[] lower, Drift drift = null)
        {
            if (places.Count > MostAtOnce) places = new List<NamedPlace> { new NamedPlace { Place = places.Select(p => p.Place).Aggregate(Both), Name = -1 } };
            lock (gate)
            {
                // What somebody looked at was this very picture.
                strays.RemoveAll(s => since == s.Time);
                if (!texts.IsOpen && texts.Steps.Count > 0 || first >= since)
                {
                    first = since;
                    lower = null;
                    drift = null;
                }
                else if (since - first > Short)
                {
                    missed.Add(new[] { first, since });
                    if (Memory != long.MaxValue) missed.RemoveAll(m => m[1] < time - Memory);
                }
                List<int> names = places.ConvertAll(p => p.Name);
                AddWays(textWays, texts, time, since, first, places.ConvertAll(p => p.Place), names, lower, drift);
                AddWays(unreadWays, unread, time, since, first, notRead, null, lower, drift);
                Add(texts, time, first - Around, Around, places.ConvertAll(p => p.Place), names);
                Add(unread, time, first - Around, Around, notRead, null);
                appeared = since;
            }
        }

        /// <summary>Where something may have been in the pictures between the last look and this one. To be called before Add.</summary>
        /// <param name="t">Where the ways are kept</param>
        /// <param name="of">What moves</param>
        /// <param name="time">When somebody looked. The recording had that picture by then, and none of those before it goes on in it. On a slow computer they come late and are in it later than they were on the screen.</param>
        /// <param name="first">When the first of these pictures came to the screen; when "since" did, they were over.</param>
        /// <param name="lower">By how much things stood lower the last time; null: the recording has no other pictures between that and now.</param>
        void AddWays(Track t, Track of, long time, long since, long first, List<Area> places, List<int> names, double[] lower, Drift drift)
        {
            if (lower == null || !of.IsOpen || of.Steps.Count == 0) return;
            List<Area> ways = new List<Area>();
            List<int> whose = names == null ? null : new List<int>();
            bool[] rests = new bool[of.Given.Count];
            for (int i = 0; i < places.Count; i++)
            {
                Area p = places[i].Intersect(Area.Unit), way = places[i];
                if (p.IsEmpty) continue;
                // The same one can be there twice: two readings have a say.
                bool isAt = false;
                for (int k = 0; k < rests.Length; k++)
                {
                    if (names != null ? names[i] != of.GivenNames[k] || !IsNear(way, of.Given[k], Near) : !IsNear(way, of.Given[k], 0)) continue;
                    rests[k] = isAt = true;
                }
                if (isAt) continue;
                int was = names != null ? Partner(of.Given, of.GivenNames, p, names[i]) : -1;
                // It has another name: where something was scrolled that may be another one, which stands now where the first one stood.
                if (was >= 0 && lower.Length == 0 && drift == null && IsNear(way, of.Given[was], Near))
                {
                    rests[was] = true;
                    continue;
                }
                if (was >= 0) way = Both(way, of.Given[was]);
                ways.Add(Way(way, places[i], lower, 1, drift).Intersect(Area.Unit));
                if (names != null) whose.Add(names[i]);
            }
            // What has gone went the same way, perhaps under something else, where nobody finds it any more.
            for (int i = 0; i < rests.Length; i++)
            {
                Area way = Way(of.Given[i], of.Given[i], lower, -1, drift).Intersect(Area.Unit);
                if (rests[i] || way.IsEmpty) continue;
                ways.Add(way);
                if (names != null) whose.Add(of.GivenNames[i]);
            }
            if (ways.Count == 0) return;
            Step s = t.Steps.Count > 0 ? t.Steps[t.Steps.Count - 1] : null;
            long until = Math.Max(since + Around, time);
            if (s != null && first - Around <= s.Until && since - s.Began < t.Length)
            {
                Unite(s, ways, whose);
                s.Seen = since;
                s.Until = Math.Max(s.Until, until);
            }
            else Append(t, new Step { Began = first, From = first - Around, Until = until, Seen = since, Places = ways, Names = whose }, time);
        }

        void Append(Track t, Step s, long time)
        {
            t.Steps.Add(s);
            if (Memory != long.MaxValue) t.Steps.RemoveAll(o => o.Until < time - Memory);
            if (t.Steps.Count > 4 * Most) Coarsen(t);
        }

        void Add(Track t, long time, long from, long after, List<Area> places, List<int> names)
        {
            Step s = t.Steps.Count > 0 ? t.Steps[t.Steps.Count - 1] : null;
            // What is not known to have changed has stayed as it was.
            bool goesOn = s != null && t.IsOpen;
            if (s == null) from = long.MinValue;
            List<Area> now = new List<Area>();
            List<int> who = names == null ? null : new List<int>();
            for (int i = 0; i < places.Count; i++)
            {
                Area p = places[i].Intersect(Area.Unit);
                if (p.IsEmpty) continue;
                now.Add(p);
                if (names != null) who.Add(names[i]);
            }
            if (goesOn) s.Until = Math.Max(s.Until, time);

            if (goesOn && Rests(s, now, who))
            {
                s.Seen = time;
                s.Until = Math.Max(s.Until, time + after);
                t.Given = places;
                t.GivenNames = names;
                t.GivenAt = time;
                return;
            }
            if (goesOn && from >= s.From && time - s.Began < t.Length && (time - s.Began < Short || BringsMore(s, now, who)))
            {
                Unite(s, now, who);
                s.Seen = time;
                s.Until = Math.Max(s.Until, time + after);
            }
            else Append(t, new Step { Began = time, From = from, Until = time + after, Seen = time, Places = now, Names = who }, time);
            t.Given = places;
            t.GivenNames = names;
            t.GivenAt = time;
            t.IsOpen = true;
        }

        /// <summary>This and all of the way to where something was the last time (1), or to where it has gone since then (-1).</summary>
        static Area Way(Area all, Area from, double[] lower, int direction, Drift drift)
        {
            if (drift != null) all = Both(all, drift.Way(from));
            foreach (double l in lower) all = Both(all, from.Offset(0, l * direction));
            return all;
        }

        /// <summary>Whether everything is where the step has it, and nothing is missing. Takes in what is off by a hair.</summary>
        static bool Rests(Step s, List<Area> now, List<int> names)
        {
            int[] partners = new int[now.Count];
            bool[] isThere = new bool[s.Places.Count];
            for (int i = 0; i < now.Count; i++)
            {
                partners[i] = names == null ? s.Places.FindIndex(a => IsNear(a, now[i], 0)) : Partner(s.Places, s.Names, now[i], names[i]);
                if (partners[i] < 0 || names != null && !IsNear(s.Places[partners[i]], now[i], Near)) return false;
                isThere[partners[i]] = true;
            }
            // Something has gone: from now on it is not hidden any more.
            if (Array.IndexOf(isThere, false) >= 0) return false;
            for (int i = 0; i < now.Count; i++) s.Places[partners[i]] = Both(s.Places[partners[i]], now[i]);
            return true;
        }

        /// <summary>Whether something is hidden that the step does not hide. Otherwise something has only gone away, and is not hidden any longer than it was there.</summary>
        static bool BringsMore(Step s, List<Area> now, List<int> names)
        {
            if (names == null) return now.Count > 0 && Size(Tidy(s.Places.Concat(now).ToList())) > Size(Tidy(s.Places)) + 1e-6;
            for (int i = 0; i < now.Count; i++)
            {
                int was = Partner(s.Places, s.Names, now[i], names[i]);
                if (was < 0 || !Contains(s.Places[was].Inset(-Near), now[i])) return true;
            }
            return false;
        }

        static void Unite(Step s, List<Area> now, List<int> names)
        {
            int old = s.Places.Count;
            for (int i = 0; i < now.Count; i++)
            {
                Area p = now[i];
                if (names == null)
                {
                    if (s.Places.Exists(a => Contains(a, p))) continue;
                    s.Places.RemoveAll(a => Contains(p, a));
                    s.Places.Add(p);
                    if (s.Places.Count > 2 * MostAtOnce) s.Places = Tidy(s.Places);
                    continue;
                }
                int was = Partner(s.Places, s.Names, p, names[i]);
                if (was >= 0 && was < old)
                {
                    s.Places[was] = Both(s.Places[was], p);
                    s.Names[was] = names[i];
                }
                else
                {
                    s.Places.Add(p);
                    s.Names.Add(names[i]);
                }
            }
        }

        /// <summary>Which of them this one was: the nearest of its name, or of its size if nobody has that name. -1: none</summary>
        static int Partner(List<Area> places, List<int> names, Area p, int name)
        {
            int best = -1;
            double nearest = double.MaxValue;
            bool isNamed = false;
            for (int i = 0; i < places.Count; i++)
            {
                Area a = places[i];
                bool hasName = names[i] == name;
                if (isNamed && !hasName) continue;
                if (!hasName && (Math.Abs(a.Width - p.Width) > 3 * Near || a.Right < p.Left || a.Left > p.Right)) continue;
                double away = Math.Abs(a.CenterX - p.CenterX) + Math.Abs(a.CenterY - p.CenterY);
                if (hasName && !isNamed) nearest = double.MaxValue;
                isNamed |= hasName;
                if (away >= nearest) continue;
                nearest = away;
                best = i;
            }
            return best;
        }

        static bool IsNear(Area a, Area b, double by)
        {
            return Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by;
        }

        static bool Contains(Area a, Area b)
        {
            return a.Left <= b.Left && a.Top <= b.Top && a.Right >= b.Right && a.Bottom >= b.Bottom;
        }

        public static Area Both(Area a, Area b)
        {
            return new Area(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
        }

        static double Size(List<Area> places)
        {
            return places.Sum(p => p.Width * p.Height);
        }

        /// <summary>Steps of twice the length. What has rested longer than that stays as exact as it is.</summary>
        static void Coarsen(Track t)
        {
            t.Length *= 2;
            List<Step> all = new List<Step>();
            foreach (Step s in t.Steps)
            {
                Step before = all.Count > 0 ? all[all.Count - 1] : null;
                if (before == null || (t.AreWays ? s.Until - before.Began > t.Length : s.From > before.Until || s.Until - before.Began > t.Length + Second))
                {
                    all.Add(s);
                    continue;
                }
                Unite(before, s.Places, s.Names);
                before.From = Math.Min(before.From, s.From);
                before.Until = Math.Max(before.Until, s.Until);
                before.Seen = Math.Max(before.Seen, s.Seen);
            }
            t.Steps = all;
        }

        // ------------------------------------------------------------------ For the recording

        /// <summary>Waits until it is known what had to be hidden at a moment of the recording: texts are read a little later. Not for long, though.</summary>
        /// <param name="position">See Of</param>
        public void WaitFor(long moment, Func<long, long> position)
        {
            for (int i = 0; i < 300; i++)
            {
                long looked, read;
                lock (gate)
                {
                    looked = windows.GivenAt;
                    read = AreTextsRead ? texts.GivenAt : looked;
                }
                // Who has not said anything for so long will not say anything any more.
                if (new[] { looked, read }.All(at => RecordingClock.Now - Math.Max(at, 0) > 3 * Second || position(at) >= moment + Late)) return;
                Thread.Sleep(10);
            }
        }

        public List<HiddenPlace> Of(Func<long, long> position)
        {
            double until;
            return Of(position, out until);
        }

        /// <summary>What has to be covered in a recording, in order.</summary>
        /// <param name="position">When a moment is in the recording (RecordingClock.Position)</param>
        /// <param name="until">Seconds: after that something may still be missing.</param>
        /// <param name="from">Where in the recording a clip of it begins: all times are counted from there.</param>
        public List<HiddenPlace> Of(Func<long, long> position, out double until, long from = 0)
        {
            Func<long, long> whole = position;
            position = t => whole(t) - from;
            Track[] kept = { windows, texts, unread, textWays, unreadWays }, tracks;
            long[][] unknown, unseen;
            long looked;
            // Whoever streams must not wait for what comes now.
            lock (gate)
            {
                tracks = Array.ConvertAll(kept, t => t.Copy());
                unknown = missed.ToArray();
                unseen = strays.Where(s => s.Until > from).Select(s => new[] { Math.Max(0, s.From - from), s.Until == long.MaxValue ? s.Until : s.Until - from }).ToArray();
                // What came to the screen after that nobody has seen yet.
                looked = texts.GivenAt == long.MinValue ? long.MinValue : Math.Max(appeared, texts.GivenAt - Late);
            }
            List<HiddenPlace> all = new List<HiddenPlace>();
            foreach (Track t in tracks)
            {
                int most = MostAtOnce;
                List<HiddenPlace> places = Of(t, position, most);
                while (places.Count > Most && (t.Length < Longest || most > 1))
                {
                    for (int more = places.Count / Most; more > 0; more /= 2)
                        if (t.Length < Longest) Coarsen(t);
                        else most = Math.Max(1, most / 2);
                    places = Of(t, position, most);
                }
                all.AddRange(places);
            }
            // The next time it need not be found out again how long the steps have to be.
            lock (gate)
                for (int i = 0; i < kept.Length; i++)
                    while (kept[i].Length < tracks[i].Length) Coarsen(kept[i]);
            double end = At(RecordingClock.Now, position), known = At(tracks[0].GivenAt, position);
            if (tracks[0].Steps.Count > 0 && end - known > Gap / (double)Second) all.Add(new HiddenPlace { Start = known, End = HiddenPlace.Forever, Width = 1, Height = 1 });
            foreach (long[] m in unknown)
            {
                double start = At(m[0], position), over = At(m[1], position);
                // The recording has less of it than the clock if the user has paused in between. People do that when something comes up
                // that is not meant for others. If nobody has seen what it was, it is hidden, however short it was there.
                bool wasPaused = At(m[0] + Second / 1000, position) > start && over - start < (m[1] - m[0]) / (double)Second - 0.01;
                if (wasPaused || over - start > Gap / (double)Second) all.Add(new HiddenPlace { Kind = HiddenKind.Unread, Start = start, End = over + Lasts, Width = 1, Height = 1 });
            }
            foreach (long[] u in unseen)
                all.Add(new HiddenPlace { Kind = HiddenKind.Unread, Start = u[0] / (double)Second, End = u[1] == long.MaxValue ? HiddenPlace.Forever : u[1] / (double)Second + Lasts, Width = 1, Height = 1 });
            until = AreTextsRead ? Math.Min(known, At(looked, position)) : known;
            return all.OrderBy(h => h.Start).ToList();
        }

        static double At(long time, Func<long, long> position)
        {
            return time == long.MinValue ? 0 : Math.Max(0, position(time) / (double)Second);
        }

        static List<HiddenPlace> Of(Track t, Func<long, long> position, int most)
        {
            List<HiddenPlace> all = new List<HiddenPlace>();
            // Those of the step before: what is still there goes on, instead of beginning again. As they were at first, or they would creep.
            List<int> open = new List<int>();
            List<Area> first = new List<Area>();
            bool areTexts = t.Kind == HiddenKind.Text;
            foreach (Step s in t.Steps)
            {
                // It was over before the clip has begun.
                if (position(s.Until) <= 0 && position(s.Seen) + Around <= 0) continue;
                double start = At(s.From, position), end = Math.Max(At(s.Until, position), At(s.Seen, position) + Lasts);
                if (end <= start) continue;
                List<int> now = new List<int>();
                foreach (Area p in Fewer(areTexts ? Single(s.Places) : Tidy(s.Places), t.Kind == HiddenKind.Unread ? Math.Min(most, MostUnread) : most))
                {
                    int same = open.FindIndex(i => all[i].End >= start - 0.001 && IsNear(first[i], p, areTexts ? Near : 0) && !now.Contains(i));
                    if (same >= 0) same = open[same];
                    if (same >= 0)
                    {
                        HiddenPlace h = all[same];
                        Area both = Both(new Area(h.X, h.Y, h.X + h.Width, h.Y + h.Height), p);
                        h.End = Math.Max(h.End, end);
                        h.X = both.Left;
                        h.Y = both.Top;
                        h.Width = both.Width;
                        h.Height = both.Height;
                        all[same] = h;
                        now.Add(same);
                        continue;
                    }
                    all.Add(new HiddenPlace { Kind = t.Kind, Start = start, End = end, X = p.Left, Y = p.Top, Width = p.Width, Height = p.Height });
                    first.Add(p);
                    now.Add(all.Count - 1);
                }
                open = now;
            }
            return all;
        }

        /// <summary>Somebody has read the same twice, a little differently.</summary>
        static List<Area> Single(List<Area> places)
        {
            List<Area> all = new List<Area>();
            foreach (Area p in places)
            {
                int same = all.FindIndex(a => IsNear(a, p, 2 * Near) || Contains(a, p) || Contains(p, a));
                if (same < 0) all.Add(p);
                else all[same] = Both(all[same], p);
            }
            return all;
        }

        /// <summary>At most so many places: those become one that need the least more for it.</summary>
        static List<Area> Fewer(List<Area> places, int most)
        {
            if (places.Count <= most) return places;
            // Too many for looking at all pairs: one after the other in rows
            const int many = 200;
            List<Area> all = new List<Area>(places.Count <= many ? places : places.Select((p, i) => new { p, group = i * many / places.Count }).GroupBy(x => x.group, x => x.p).Select(g => g.Aggregate(Both)));
            while (all.Count > most)
            {
                int a = 0, b = 1;
                double least = double.MaxValue;
                for (int i = 0; i < all.Count; i++)
                    for (int k = i + 1; k < all.Count; k++)
                    {
                        Area both = Both(all[i], all[k]);
                        double more = both.Width * both.Height - all[i].Width * all[i].Height - all[k].Width * all[k].Height;
                        if (more >= least) continue;
                        least = more;
                        a = i;
                        b = k;
                    }
                all[a] = Both(all[a], all[b]);
                all.RemoveAt(b);
            }
            return all;
        }

        /// <summary>The same region in a few pieces that do not lie on each other.</summary>
        public static List<Area> Tidy(List<Area> places)
        {
            if (places.Count < 2) return places;
            const int many = 40, coarse = 64;
            if (places.Count > many) places = places.ConvertAll(p => new Area(Math.Floor(p.Left * coarse) / coarse, Math.Floor(p.Top * coarse) / coarse, Math.Ceiling(p.Right * coarse) / coarse, Math.Ceiling(p.Bottom * coarse) / coarse));
            double[] xs = Edges(places, false), ys = Edges(places, true);
            int columns = xs.Length - 1, rows = ys.Length - 1;
            bool[] isIn = new bool[columns * rows];
            foreach (Area p in places)
            {
                int left = Array.BinarySearch(xs, p.Left), right = Array.BinarySearch(xs, p.Right);
                for (int y = Array.BinarySearch(ys, p.Top), bottom = Array.BinarySearch(ys, p.Bottom); y < bottom; y++)
                    for (int i = y * columns + left, end = y * columns + right; i < end; i++) isIn[i] = true;
            }
            List<Area> all = new List<Area>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                {
                    if (!isIn[y * columns + x]) continue;
                    int right = x + 1, bottom = y + 1;
                    while (right < columns && isIn[y * columns + right]) right++;
                    while (bottom < rows && AreIn(isIn, bottom * columns + x, bottom * columns + right)) bottom++;
                    for (int r = y; r < bottom; r++) Array.Clear(isIn, r * columns + x, right - x);
                    all.Add(new Area(xs[x], ys[y], xs[right], ys[bottom]));
                }
            return all;
        }

        /// <summary>Where the places begin and end, each only once</summary>
        static double[] Edges(List<Area> places, bool upright)
        {
            double[] all = new double[2 * places.Count];
            for (int i = 0; i < places.Count; i++)
            {
                all[2 * i] = upright ? places[i].Top : places[i].Left;
                all[2 * i + 1] = upright ? places[i].Bottom : places[i].Right;
            }
            Array.Sort(all);
            int count = 1;
            for (int i = 1; i < all.Length; i++) if (all[i] != all[count - 1]) all[count++] = all[i];
            Array.Resize(ref all, count);
            return all;
        }

        static bool AreIn(bool[] isIn, int from, int end)
        {
            for (int i = from; i < end; i++) if (!isIn[i]) return false;
            return true;
        }
    }
}
