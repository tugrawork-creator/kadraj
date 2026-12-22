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
        volatile string[] never = new string[0];
        volatile bool readsTexts;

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
            }
        }
    }

    /// <summary>What the shield does at this moment, for the user.</summary>
    sealed class ShieldStatus
    {
        /// <summary>Whose windows are covered now, the one that takes most of the picture first; null among them: nobody knows whose.</summary>
        public string[] Hidden = new string[0];
        /// <summary>Nothing of what may be seen is there: the viewers see a card.</summary>
        public bool IsAway;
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
        /// <summary>So often Windows is asked, and so long nobody may ask before that counts as not knowing.</summary>
        const int Often = 40;
        const long Gap = 3 * Second / 10;
        const long Memory = 8 * Second;
        /// <summary>With less than this part of the picture left there is nothing to see.</summary>
        const double Nothing = 0.03;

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
        volatile int covered;
        readonly List<View> views = new List<View>();
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        volatile ShieldStatus status = new ShieldStatus();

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
            if (texts != null) texts.Dispose();
            painter.Dispose();
        }

        // ------------------------------------------------------------------ Its own thread

        void Watch()
        {
            while (!stop.WaitOne(Often))
                try
                {
                    Look();
                }
                catch (Exception e)
                {
                    // Nobody knows any more what is seen: from now on everything is covered.
                    CrashLog.Write(e);
                    return;
                }
        }

        void Look()
        {
            long from = RecordingClock.Now;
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
            string game = null;
            foreach (SeenWindow w in seen)
                if (w.IsBare && !w.Flies && w.Program != null && ShotRules.IsFullScreen(w.Place, place, false) && !Programs.IsBrowser(w.Program))
                {
                    game = w.Program;
                    break;
                }
            if (rules.ReadsTexts && texts == null && !cannotRead)
            {
                TextWatch t = TextWatch.Create(gpu, () => rules.Never);
                cannotRead = t == null;
                if (t != null) t.Letters = scale;
                texts = t;
            }
            long until = RecordingClock.Now;
            lock (views)
            {
                View last = views.Count > 0 ? views[views.Count - 1] : null;
                if (last != null && from - last.Until <= Gap && last.IsSame(place, lies, parts, game)) last.Until = until;
                else views.Add(new View { From = from, Until = until, Area = place, Content = lies, Parts = parts, Game = game });
                views.RemoveAll(v => v.Until < until - Memory);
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
            status = new ShieldStatus
            {
                Hidden = hidden.OrderByDescending(h => h.Value).Select(h => h.Key.Length == 0 ? null : h.Key).ToArray(),
                IsAway = open < Nothing, Glasses = watch.Glasses.ToArray(), Texts = rules.ReadsTexts ? covered : 0, CannotRead = rules.ReadsTexts && cannotRead
            };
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
        public void Look(Surface screen, VideoPicture picture, long time)
        {
            TextWatch t = texts;
            if (t == null || !rules.ReadsTexts) return;
            View v;
            lock (views) v = views.Count > 0 ? views[views.Count - 1] : null;
            t.Look(screen, picture, time, v == null ? null : NotToRead(v));
        }

        /// <summary>What is covered anyway, and games. null: that is everything.</summary>
        static List<Area> NotToRead(View v)
        {
            List<Area> all = new List<Area>();
            bool isAll = true;
            foreach (SeenPart p in v.Parts)
                if (p.IsAllowed && (v.Game == null || p.Program != v.Game)) isAll = false;
                else all.Add(v.In(p.Place));
            return isAll ? null : all;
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
            Fog fog = t == null ? null : t.Hidden(time, places);
            covered = t == null ? 0 : t.Newest().Count(p => p.Kind != PrivateKind.Unread);
            bool isCovered = places.Count > 0 && painter.Cover(picture, places);
            if (fog != null) painter.Blur(picture, fog, isCovered);
            return true;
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
