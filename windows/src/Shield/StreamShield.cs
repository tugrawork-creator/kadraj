using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.Shield
{
    /// <summary>What the user lets a stream show. Can change at any time, on any thread.</summary>
    sealed class ShieldRules
    {
        readonly object gate = new object();
        volatile HashSet<string> programs;
        volatile int withdrawn;
        volatile string[] never = new string[0];
        volatile bool readsTexts, letsGameIn;

        /// <param name="programs">Whose windows may be seen (Programs.KeyOf); null: everything may, only texts are looked at.</param>
        public ShieldRules(IEnumerable<string> programs)
        {
            this.programs = programs == null ? null : new HashSet<string>(programs);
        }

        public bool AllowsAll { get { return programs == null; } }

        public bool Allows(string program)
        {
            HashSet<string> all = programs;
            return all == null || program == Programs.TheSource || program != null && all.Contains(program);
        }

        /// <summary>In the windows that may be seen, mail addresses, telephone numbers, cards, keys and the like are covered nevertheless (TextWatch).</summary>
        public bool ReadsTexts
        {
            get { return readsTexts; }
            set { readsTexts = value; }
        }

        /// <summary>
        /// Who records a game wants to show it: the first program that fills the display for a while may be seen, without having
        /// been chosen. Only that one: later something else could lie over all of it, a picture of the whole desktop for example.
        /// </summary>
        public bool LetsGameIn
        {
            get { return letsGameIn; }
            set { letsGameIn = value; }
        }

        /// <summary>The game that was let in by itself; null: none so far.</summary>
        public string Game { get; private set; }

        internal void LetIn(string game)
        {
            letsGameIn = false;
            Game = game;
            Set(game, true);
        }

        /// <summary>Words that the user never wants to be seen; for ReadsTexts. Another array each time: nobody changes one.</summary>
        public string[] Never
        {
            get { return never; }
            set { never = value ?? new string[0]; }
        }

        public string[] Allowed
        {
            get
            {
                HashSet<string> all = programs;
                return all == null ? new string[0] : all.ToArray();
            }
        }

        public void Set(string program, bool isAllowed)
        {
            if (program == null) return;
            lock (gate)
            {
                if (programs == null) return;
                HashSet<string> all = new HashSet<string>(programs);
                if (isAllowed) all.Add(program);
                else all.Remove(program);
                programs = all;
                if (!isAllowed) withdrawn++;
            }
        }

        /// <summary>Another number each time the user has taken back a permission</summary>
        public int Withdrawn { get { return withdrawn; } }
    }

    /// <summary>What the shield does at this moment, for the user.</summary>
    sealed class ShieldStatus
    {
        /// <summary>Whose windows are covered now, the one that takes most of the picture first; null among them: nobody knows whose.</summary>
        public string[] Hidden = new string[0];
        /// <summary>Nothing of what may be seen is there: the viewers see a card.</summary>
        public bool IsAway;
        /// <summary>The program that the user is probably looking at, although the viewers cannot see it; null: there is none.</summary>
        public string Front;
        /// <summary>They draw over others and cannot be covered alone.</summary>
        public string[] Glasses = new string[0];
        /// <summary>So many private texts are covered in what may be seen.</summary>
        public int Texts;
        /// <summary>This Windows cannot read: private texts are not covered, although the user wants it.</summary>
        public bool CannotRead;
    }

    /// <summary>
    /// Between the screen and a stream: only windows of programs that the user has allowed get through, everything else is
    /// covered. The desktop, the taskbar, menus and notifications of Windows are windows of programs as well.
    ///
    /// The stream is a second behind the screen. So it is known what came right after a picture, and a window is covered before
    /// it has come up. What is unclear is covered: when Windows was not asked for a moment, when somebody changes their mind.
    /// </summary>
    sealed class StreamShield : IDisposable
    {
        const long Second = RecordingClock.Second;
        /// <summary>A window that closes fades away for a while, and one that opens is in the picture before one hears of it.</summary>
        const long Fading = Second / 2, Coming = Second / 5;
        /// <summary>A game that is somehow else on the display and fills it again within this time has only changed its mode.</summary>
        const long Flicker = Second / 2;
        /// <summary>So often Windows is asked, and so long nobody may ask before that counts as not knowing.</summary>
        const int Often = 40;
        /// <summary>After something went wrong, before it is tried again (milliseconds)</summary>
        const int Patience = 1000;
        const long Gap = 3 * Second / 10;
        const long Memory = 8 * Second;
        /// <summary>With less than this part of the picture left there is nothing to see.</summary>
        const double Nothing = 0.03;
        /// <summary>So many pixels more are covered in the recording. The stream has a margin of its own (ShieldPainter).</summary>
        const int Edge = 2;
        /// <summary>So much of the picture a window takes that is worth a question.</summary>
        const double Notable = 0.08;
        /// <summary>A game fills the display for longer than something that only passes.</summary>
        const long Staying = 3 * Second / 2;

        /// <summary>What was seen from one moment to another.</summary>
        sealed class View
        {
            public long From, Until;
            /// <summary>Of the desktop, and where that lies in the picture</summary>
            public RectI Area;
            public Area Content;
            public List<SeenPart> Parts;
            /// <summary>Who fills the whole display like a game: nobody reads that, a game needs the computer for itself. null: nobody does.</summary>
            public string Game;
            /// <summary>What of the picture it does not show, in few pieces</summary>
            public List<Area> Closed;

            public bool IsSame(RectI area, Area content, List<SeenPart> parts, string game)
            {
                if (Game != game) return false;
                if (Area.Left != area.Left || Area.Top != area.Top || Area.Right != area.Right || Area.Bottom != area.Bottom || Parts.Count != parts.Count) return false;
                if (Content.Left != content.Left || Content.Top != content.Top || Content.Right != content.Right || Content.Bottom != content.Bottom) return false;
                for (int i = 0; i < parts.Count; i++) if (!Parts[i].IsSame(parts[i])) return false;
                return true;
            }

            /// <summary>A place on the desktop as fractions of the picture</summary>
            public Area In(RectI place)
            {
                double w = Content.Width / Area.Width, h = Content.Height / Area.Height;
                return new Area(Content.Left + (place.Left - Area.Left) * w, Content.Top + (place.Top - Area.Top) * h,
                    Content.Left + (place.Right - Area.Left) * w, Content.Top + (place.Bottom - Area.Top) * h);
            }
        }

        /// <summary>A stream with a shield has to be so far behind (seconds): what comes right after a picture has to be known. And reading takes a while.</summary>
        public const double Behind = 1, BehindWithTexts = 1.5;
        public double Delay { get { return rules.ReadsTexts ? BehindWithTexts : Behind; } }

        readonly ShieldRules rules;
        readonly Func<RectI> area;
        readonly Func<Area> content;
        readonly Func<List<SeenWindow>> windows;
        readonly WindowWatch watch = new WindowWatch();
        readonly double scale;
        readonly ShieldPainter painter;
        readonly Gpu gpu;
        /// <summary>null: nobody has wanted it so far, or this Windows cannot read.</summary>
        volatile TextWatch texts;
        bool cannotRead;
        /// <summary>There is nothing to read any more.</summary>
        volatile bool isRead;
        volatile int covered;
        readonly List<View> views = new List<View>();
        /// <summary>By which view it was decided what is read in the pictures that wait, each with its time. For the thread of the pictures.</summary>
        readonly Queue<KeyValuePair<long, View>> decided = new Queue<KeyValuePair<long, View>>();
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        volatile ShieldStatus status = new ShieldStatus();
        readonly ShieldNotes notes = new ShieldNotes();
        /// <summary>The newest picture whose texts are noted</summary>
        long noted = long.MinValue;
        int withdrawn;
        /// <summary>What might be the game, and since when it fills the display</summary>
        string candidate;
        long candidateSince;

        /// <summary>What was hidden, for the recording. It outlives the stream.</summary>
        public ShieldNotes Notes { get { return notes; } }
        public ShieldRules Rules { get { return rules; } }
        public ShieldStatus Status { get { return status; } }

        /// <param name="area">What is recorded of the desktop, by now</param>
        /// <param name="content">Where that lies in the picture (ScreenRecorder.Content)</param>
        /// <param name="windows">For tests: instead of the windows there are. The top one first.</param>
        /// <param name="scale">Of the display (1.5 = 150 %): so much larger are the letters on it.</param>
        public StreamShield(Gpu gpu, Func<RectI> area, Func<Area> content, ShieldRules rules, Func<List<SeenWindow>> windows = null, double scale = 1)
        {
            this.scale = scale;
            this.area = area;
            this.content = content;
            this.rules = rules;
            this.windows = windows ?? watch.List;
            this.gpu = gpu;
            painter = new ShieldPainter(gpu);
            // Before the first picture is taken
            Look();
            thread = new Thread(Watch) { IsBackground = true, Name = "Shield", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public void Dispose()
        {
            stop.Set();
            thread.Join(2000);
            try
            {
                EndReading();
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
            if (texts != null) texts.Dispose();
            painter.Dispose();
        }

        /// <summary>
        /// No picture comes any more: the stream is over, or the service does not want it. The windows are looked after all the
        /// same, for the recording. On the thread of the pictures, or after it.
        /// </summary>
        public void EndReading()
        {
            TextWatch t = texts;
            if (isRead) return;
            isRead = true;
            // The recording has what the stream did not send any more.
            if (t != null)
            {
                t.Finish();
                Note(t, long.MaxValue);
            }
            notes.AreTextsRead = false;
        }

        // ------------------------------------------------------------------ Its own thread

        void Watch()
        {
            bool isBlind = false, isTold = false;
            while (!stop.WaitOne(isBlind ? Patience : Often))
                try
                {
                    Look();
                    isBlind = false;
                }
                catch (Exception e)
                {
                    // Nobody knows now what is seen. Everything is covered until a look succeeds again.
                    if (!isTold) CrashLog.Write(e);
                    isBlind = isTold = true;
                }
        }

        void Look()
        {
            long from = RecordingClock.Now;
            int asked = rules.Withdrawn;
            RectI place = area();
            Area lies = content();
            List<SeenWindow> seen = windows();
            List<SeenPart> parts = WindowWatch.Divide(place, seen, rules.Allows);
            if (rules.AllowsAll)
                for (int i = 0; i < parts.Count; i++)
                {
                    SeenPart p = parts[i];
                    p.IsAllowed = true;
                    parts[i] = p;
                }
            string game = null, front = null;
            foreach (SeenWindow w in seen)
                if (w.IsBare && !w.Flies && w.Program != null && ShotRules.IsFullScreen(w.Place, place, false) && !Programs.IsBrowser(w.Program) && !Programs.IsOfWindows(w.Program))
                {
                    game = w.Program;
                    break;
                }
            if (rules.ReadsTexts && texts == null && !cannotRead && !isRead)
            {
                TextWatch t = TextWatch.Create(gpu, () => rules.Never);
                cannotRead = t == null;
                if (t != null) t.Letters = scale;
                texts = t;
            }
            notes.AreTextsRead = rules.ReadsTexts && texts != null && !isRead;
            long until = RecordingClock.Now;
            lock (views)
            {
                View last = views.Count > 0 ? views[views.Count - 1] : null;
                if (last != null && from - last.Until <= Gap && last.IsSame(place, lies, parts, game)) last.Until = until;
                else
                {
                    // In between everything was hidden.
                    if (last != null && from - last.Until > Gap) notes.AddWindows(from, from - last.Until, 0, everything);
                    views.Add(last = new View { From = from, Until = until, Area = place, Content = lies, Parts = parts, Game = game });
                    last.Closed = Closed(last);
                }
                views.RemoveAll(v => v.Until < until - Memory);
                // Taken back, a permission counts for what waits to be sent, too.
                long before = asked == withdrawn ? Coming : (long)((Delay + 0.1) * Second);
                withdrawn = asked;
                notes.AddWindows(until, until - from + before, Fading, last.Closed);
            }
            Dictionary<string, double> hidden = new Dictionary<string, double>();
            double whole = Math.Max(1, place.Width * (double)place.Height), open = 0;
            foreach (SeenPart p in parts)
            {
                double size = p.Place.Width * (double)p.Place.Height / whole, before;
                if (p.IsAllowed)
                {
                    open += size;
                    continue;
                }
                string who = p.Program ?? "";
                hidden.TryGetValue(who, out before);
                hidden[who] = before + size;
            }
            // The top one of those that take some room
            foreach (SeenWindow w in seen)
            {
                double size;
                if (w.Flies || w.Program == null || rules.Allows(w.Program)) continue;
                if (Programs.IsPartOfWindows(w.Program) || !hidden.TryGetValue(w.Program, out size) || size < Notable) continue;
                front = w.Program;
                break;
            }
            // Also one that was chosen before counts as the game: nobody else is let in then.
            if (game != null && parts.Where(p => p.Program == game).Sum(p => p.Place.Width * (double)p.Place.Height) < whole / 2) game = null;
            if (game != candidate)
            {
                candidate = game;
                candidateSince = until;
            }
            else if (game != null && rules.LetsGameIn && until - candidateSince >= Staying) rules.LetIn(game);
            // It is not worth a question yet.
            if (rules.LetsGameIn && front != null && front == game) front = null;
            status = new ShieldStatus
            {
                Front = front, Hidden = hidden.OrderByDescending(h => h.Value).Select(h => h.Key.Length == 0 ? null : h.Key).ToArray(),
                IsAway = open < Nothing, Glasses = watch.Glasses.ToArray(), Texts = rules.ReadsTexts ? covered : 0, CannotRead = rules.ReadsTexts && cannotRead
            };
        }

        static readonly List<Area> everything = new List<Area> { Area.Unit }, nothing = new List<Area>();

        static List<Area> Closed(View v)
        {
            List<Area> closed = new List<Area>();
            double whole = v.Area.Width * (double)v.Area.Height, open = 0;
            if (whole <= 0) return everything;
            foreach (SeenPart p in v.Parts)
                if (p.IsAllowed) open += p.Place.Width * (double)p.Place.Height / whole;
                else closed.Add(v.In(p.Place));
            // A little more all around: at an edge the video mixes both sides of it.
            double x = Edge * v.Content.Width / v.Area.Width, y = Edge * v.Content.Height / v.Area.Height;
            return open < Nothing ? everything : ShieldNotes.Tidy(closed).ConvertAll(a => new Area(a.Left - x, a.Top - y, a.Right + x, a.Bottom + y).Intersect(Kadraj.Rendering.Area.Unit));
        }

        // ------------------------------------------------------------------ For a picture

        /// <summary>Before the next Look: takes in what the last one has asked the graphics card for. Not while somebody waits for the card.</summary>
        public void TakeIn()
        {
            TextWatch t = texts;
            if (t != null) t.TakeIn();
        }

        /// <summary>Every picture as it comes: what stands in it is read before it is sent.</summary>
        /// <param name="screen">As it was recorded</param>
        /// <param name="picture">As the stream keeps it</param>
        /// <param name="time">When it was taken (RecordingClock.Now)</param>
        /// <param name="times">When this one and the ones before it came to the screen; null: nobody knows</param>
        public void Look(Surface screen, VideoPicture picture, long time, PictureTimes times)
        {
            TextWatch t = texts;
            if (t == null || !rules.ReadsTexts || isRead) return;
            View v;
            lock (views) v = views.Count > 0 ? views[views.Count - 1] : null;
            // Which one it was cannot be told from the times later: a view has begun a while before anybody knows it.
            decided.Enqueue(new KeyValuePair<long, View>(time, v));
            while (decided.Peek().Key < time - Memory) decided.Dequeue();
            t.Look(screen, picture, time, times, v == null ? null : NotToRead(v));
        }

        /// <summary>The next picture is the last one: waits until nothing keeps it from being looked at.</summary>
        public void Settle()
        {
            TextWatch t = texts;
            if (t != null && !isRead) t.Settle();
        }

        /// <summary>What is covered anyway, and games. null: that is everything.</summary>
        static List<Area> NotToRead(View v)
        {
            List<Area> all = new List<Area>();
            bool isAll = true;
            foreach (SeenPart p in v.Parts)
                if (IsToRead(v, p)) isAll = false;
                else all.Add(v.In(p.Place));
            return isAll ? null : all;
        }

        static bool IsToRead(View v, SeenPart p)
        {
            return p.IsAllowed && (v.Game == null || p.Program != v.Game);
        }

        /// <summary>
        /// Where a picture was taken for the game, which nobody reads, although another window is seen there a moment later or was
        /// right before. That one may still be in the picture, or be there before one hears of it, and nobody has read this
        /// picture: the whole place has to be blurred.
        /// </summary>
        List<Area> Overlooked(long time)
        {
            List<Area> all = new List<Area>();
            View then = decided.LastOrDefault(d => d.Key == time).Value;
            if (then == null || then.Game == null) return all;
            lock (views)
                for (int i = 0; i < views.Count; i++)
                {
                    View v = views[i];
                    if (v.Until < time - Fading) continue;
                    // Between two looks it was one or the other, however long that took.
                    if (v.From > time + Coming && (i == 0 || views[i - 1].Until >= time)) break;
                    foreach (SeenPart p in v.Parts)
                    {
                        if (!IsToRead(v, p) || p.Program == then.Game && FillsAgain(then.Game, i)) continue;
                        foreach (SeenPart g in then.Parts)
                        {
                            Area both = v.In(p.Place).Intersect(then.In(g.Place));
                            if (g.Program == then.Game && !both.IsEmpty) all.Add(both);
                        }
                    }
                }
            return all;
        }

        /// <summary>Whether a game that does not fill the display in one of the views does so again right after it. If not, it is a window like others from then on, and is read.</summary>
        bool FillsAgain(string game, int view)
        {
            for (int i = view + 1; i < views.Count && views[i].From - views[view].From <= Flicker; i++) if (views[i].Game == game) return true;
            return false;
        }

        /// <summary>What must not be seen in a picture of this moment, in fractions of it. False: that is everything, or nearly.</summary>
        internal bool Hidden(long time, List<Area> places)
        {
            lock (views)
            {
                bool isKnown = false;
                // What came right after it is not known yet, or nobody looks any more.
                if (views.Count == 0 || views[views.Count - 1].Until < time + Coming) return false;
                for (int i = 0; i < views.Count; i++)
                {
                    View v = views[i];
                    // Between two looks it was one or the other. Longer than a moment nobody knows.
                    if (v.From <= time && time <= v.Until || i > 0 && time < v.From && time > views[i - 1].Until && v.From - views[i - 1].Until <= Gap) isKnown = true;
                    if (v.Until < time - Fading || v.From > time + Coming) continue;
                    double whole = v.Area.Width * (double)v.Area.Height, open = 0;
                    if (v.Area.Width <= 0 || v.Area.Height <= 0) return false;
                    foreach (SeenPart p in v.Parts)
                    {
                        // What was allowed only later was not meant, and what is forbidden by now is not shown any more.
                        if (p.IsAllowed && rules.Allows(p.Program)) open += p.Place.Width * (double)p.Place.Height / whole;
                        else places.Add(v.In(p.Place));
                    }
                    if (open < Nothing) return false;
                }
                return isKnown;
            }
        }

        /// <summary>Paints over what must not be seen in a picture. False: nothing of it may be seen, and it was left alone.</summary>
        /// <param name="time">When it was taken (RecordingClock.Now)</param>
        public bool Cover(VideoPicture picture, long time)
        {
            List<Area> places = new List<Area>();
            if (!Hidden(time, places)) return false;
            TextWatch t = rules.ReadsTexts ? texts : null;
            Fog fog = t == null ? null : Texts(t, time, places);
            // Only for the stream: what the recording has to cover was noted before.
            if (t != null)
                foreach (Area a in Overlooked(time))
                {
                    if (fog == null) fog = new Fog(picture.Width, picture.Height);
                    fog.Fill(a);
                }
            covered = t == null ? 0 : t.Newest().Count(p => p.Kind != PrivateKind.Unread);
            bool isCovered = places.Count > 0 && painter.Cover(picture, places);
            if (fog != null) painter.Blur(picture, fog, isCovered);
            return true;
        }

        /// <summary>A picture that is never sent, because the user has paused right after it. The recording has it.</summary>
        public void Pass(long time)
        {
            TextWatch t = rules.ReadsTexts ? texts : null;
            if (t != null) Texts(t, time);
        }

        /// <summary>What is private in a picture, and what nobody has read (null: nothing). Notes both for the recording.</summary>
        Fog Texts(TextWatch t, long time, List<Area> places = null)
        {
            Note(t, time);
            Unseen u = t.Hidden(time);
            Note(time, u);
            if (places != null) places.AddRange(u.Places.Select(p => p.Place));
            return u.Fog;
        }

        /// <summary>Notes what somebody saw in pictures that were not sent before this one.</summary>
        void Note(TextWatch t, long before)
        {
            foreach (long time in t.Looks(noted, before)) Note(time, t.Hidden(time));
        }

        void Note(long time, Unseen u)
        {
            // If nobody has looked at it, the looks before and after it tell more: they know the way between them, too.
            if (u.IsLook) notes.AddTexts(time, u.Since, u.First, u.Places, u.Fog == null ? nothing : u.Fog.Places(), u.Lower, u.Drift);
            noted = Math.Max(noted, time);
        }

        /// <summary>Whether a point of the picture (fractions) lay on something that is covered.</summary>
        public bool IsHidden(double x, double y, long time)
        {
            lock (views)
            {
                View v = views.LastOrDefault(w => w.From <= time);
                return v == null || !v.Parts.Any(p => p.IsAllowed && rules.Allows(p.Program) && v.In(p.Place).Contains(x, y));
            }
        }
    }
}
