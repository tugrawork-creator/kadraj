using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Reads what stands in the windows that a stream may show, and tells what is private in it: a help for the moments in
    /// which nobody thinks of it, no promise.
    ///
    /// The stream is a moment behind the screen, so a page has been read before its first picture is sent. While it is scrolled
    /// every picture is another one, and not each can be read. But what looks the same as in a reading is known, wherever it was
    /// scrolled to, and a cover goes along with what it lies on. What nobody has read is blurred: what stood still, what was
    /// scrolled, and what is where something private was before or is afterwards.
    /// Looking belongs to the thread of the pictures; the reading has threads of its own.
    /// </summary>
    sealed class TextWatch : IDisposable
    {
        const long Second = RecordingClock.Second;
        /// <summary>A page is read in so many pieces at the same time. One of them is at least so high, and looks so far beyond its edges.</summary>
        const int Readers = 3, Lowest = 192, Beyond = 40;
        /// <summary>What has changed is read when it stands still for a moment; and now and then while it does not.</summary>
        const long Still = Second / 10, Meanwhile = 4 * Second / 10, Often = Second / 10;
        /// <summary>Where fewer tiles than this have changed, nothing was scrolled. And what is scrolled as well as something else has this part of its rows.</summary>
        const int Fewest = 4;
        const double Share = 0.25;
        /// <summary>What never stands still for so long, and was not scrolled either, is a film.</summary>
        const long Film = 5 * Second / 2, FilmPause = Second / 5;
        /// <summary>Longer than any stream is behind</summary>
        const long Memory = 4 * Second;

        /// <summary>A picture that was looked at.</summary>
        sealed class Seen
        {
            public long Time;
            /// <summary>Since when the screen has looked like that; and when the first picture came after the one that was looked at before: the same if nobody has missed any.</summary>
            public long Since, First;
            /// <summary>null: this one does not have to be read.</summary>
            public TileMap Tiles;
            /// <summary>Tiles that nobody reads because they never stand still; null: none</summary>
            public bool[] IsFilm;
        }

        sealed class Reading
        {
            /// <summary>There was nothing else to read all the time.</summary>
            public long From, Until;
            public TileMap Tiles;
            /// <summary>What the user never wanted to be seen by then</summary>
            public string[] Never;
            /// <summary>What is private, in fractions of the picture; null: is still being read.</summary>
            public volatile List<PrivatePlace> Places;
            /// <summary>A number for each of them. The same text keeps it from one reading to the next.</summary>
            public int[] Names;
            /// <summary>Tiles that had something new in them and were not read, because they did not stand still; null: none</summary>
            public bool[] NotRead;
        }

        static readonly int[] nowhere = new int[0];

        /// <summary>So much larger than usual is everything on the display (1.5 = 150 %).</summary>
        public double Letters = 1;
        /// <summary>For a film: whoever looks waits for what is being read (Wait), so nothing is left out because there was no time.</summary>
        public bool IsPatient;
        /// <summary>Only for a film: somebody else has seen that a page is being scrolled. What was compressed a lot is not the same any more a little further up.</summary>
        public bool Scrolls;
        /// <summary>See PrivatePlaces.</summary>
        public bool HidesUnread = true;

        readonly PlaneReader light;
        readonly PrivatePlaces[] finders;
        readonly Func<string[]> never;
        readonly Thread thread;
        readonly AutoResetEvent begin = new AutoResetEvent(false);
        volatile bool isReading, stopping;

        // The picture that the graphics card was asked for
        bool isAsked;
        long askedTime, askedSince, askedFirst;
        double askedLetters;
        bool[] askedLeftOut;
        List<Area> askedHidden;

        // What has been seen and read; on the thread of the pictures, but for what Places says
        readonly List<Seen> seen = new List<Seen>();
        readonly List<Reading> readings = new List<Reading>();
        TileMap last, spare;
        bool[] lastFilm;
        /// <summary>For each tile: when it was another one for the last time, and since when it is so again and again.</summary>
        long[] changed = new long[0], restless = new long[0];
        long begunAll = long.MinValue / 2;
        long begun = long.MinValue / 2;
        /// <summary>Nothing comes after it: it is read at once.</summary>
        bool isLast;
        /// <summary>The last look that somebody was told about, and whether anything was hidden then</summary>
        Seen told;
        bool wasHidden;
        readonly TileMap.Index index = new TileMap.Index();

        // What is being read: belongs to the thread that reads while isReading is set
        byte[] page = new byte[0];
        Reading reading, before;
        /// <summary>Rows of tiles (first, end) that are read; and how the page was scrolled since the reading before.</summary>
        List<int[]> parts;
        int[] scrolled;
        double letters;
        long took, ended = long.MinValue / 2;
        int nameless;

        /// <summary>How long the last reading took (ms), and how many there were.</summary>
        public double Took { get { return Interlocked.Read(ref took) / 10000.0; } }
        public int Count { get; private set; }

        TextWatch(Gpu gpu, PrivatePlaces[] finders, Func<string[]> never)
        {
            this.finders = finders;
            this.never = never;
            light = new PlaneReader(gpu);
            thread = new Thread(ReadPages) { IsBackground = true, Name = "Shield text" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Null: this Windows cannot read.</summary>
        /// <param name="gpu">null for one that gets its pictures row by row</param>
        /// <param name="never">What the user never wants to be seen, by now; another array each time it has changed</param>
        /// <param name="readers">So many pieces of a page are read at the same time.</param>
        public static TextWatch Create(Gpu gpu, Func<string[]> never, int readers = Readers)
        {
            PrivatePlaces[] finders = new PrivatePlaces[readers];
            for (int i = 0; i < finders.Length; i++)
            {
                finders[i] = PrivatePlaces.Create();
                if (finders[i] == null) return null;
            }
            return new TextWatch(gpu, finders, never);
        }

        public void Dispose()
        {
            stopping = true;
            begin.Set();
            thread.Join(3000);
            light.Dispose();
        }

        // ------------------------------------------------------------------ Looking

        /// <summary>Takes in the picture that Look has asked the graphics card for. Before the next Look, and not while somebody waits for the card.</summary>
        public void TakeIn()
        {
            if (isAsked && light.Look(Take)) isAsked = false;
        }

        /// <summary>Every picture as it comes. Only asks the graphics card for it.</summary>
        /// <param name="screen">As large as the screen itself: small letters are read better, and what is scrolled stays the same to the point.</param>
        /// <param name="picture">The same as the stream keeps it, before anything of it is covered</param>
        /// <param name="times">When this one and the ones before it came to the screen; null: nobody knows</param>
        /// <param name="hidden">What is not to be read, in fractions of the picture; null: nothing of it is.</param>
        public void Look(Surface screen, VideoPicture picture, long time, PictureTimes times, List<Area> hidden)
        {
            // The card has more to do than it can: Hidden asks the pictures before and after this one.
            if (isAsked) return;
            long before = seen.Count > 0 ? seen[seen.Count - 1].Since : 0;
            askedSince = times == null ? time : Math.Min(time, times.Newest);
            askedFirst = Math.Min(askedSince, times == null ? Math.Max(before, time - Second) : times.After(before));
            if (hidden == null)
            {
                Add(new Seen { Time = time, Since = askedSince, First = askedFirst });
                return;
            }
            askedTime = time;
            askedHidden = hidden;
            if (screen.Width - picture.Width > 1 && screen.Width * (long)screen.Height <= Largest) light.Ask(screen);
            else light.Ask(picture);
            askedLetters = Letters * light.Width / screen.Width;
            askedLeftOut = LeftOut(hidden, light.Width, light.Height);
            isAsked = true;
        }

        /// <summary>The picture of a film.</summary>
        /// <param name="picture">Its brightness (16 ... 235), row by row. Nobody needs it any more when this returns.</param>
        /// <param name="since">When it began to be seen</param>
        /// <param name="first">When the first one was seen after the one that was looked at before</param>
        public unsafe void Look(byte[] picture, int width, int height, long time, long since, long first)
        {
            askedTime = time;
            askedSince = since;
            askedFirst = Math.Min(first, since);
            askedHidden = nothing;
            askedLetters = Letters;
            askedLeftOut = null;
            fixed (byte* rows = picture) Take(rows, width, width, height);
        }

        static readonly List<Area> nothing = new List<Area>();

        /// <summary>Until everything has been read that was there to be read. False: it was stopped.</summary>
        public bool Wait(Func<bool> stops)
        {
            while (isReading)
            {
                if (stops()) return false;
                Thread.Sleep(1);
            }
            return true;
        }

        /// <summary>Of a screen with more points than this, what the stream keeps has to do.</summary>
        const long Largest = 3840 * 2160;

        void Add(Seen s)
        {
            // Whoever looks at a film goes after the places without this (FilmTracks).
            long memory = IsPatient ? 0 : Memory;
            seen.Add(s);
            seen.RemoveAll(o => o.Time < s.Time - memory);
            // The last one that was read counts, however old it is.
            while (readings.Count > 1 && readings[1].From < s.Time - memory && readings[1].Places != null) readings.RemoveAt(0);
        }

        /// <summary>The tiles that lie wholly in one of these places; null: none</summary>
        static bool[] LeftOut(List<Area> hidden, int width, int height)
        {
            if (hidden.Count == 0) return null;
            const int side = TileMap.Side;
            int columns = (width + side - 1) / side, rows = (height + side - 1) / side;
            bool[] all = new bool[columns * rows];
            foreach (Area a in hidden)
                for (int y = Math.Max(0, (int)Math.Ceiling(a.Top * height / side)); y < rows && Math.Min(height, (y + 1) * side) <= a.Bottom * height + 0.5; y++)
                    for (int x = Math.Max(0, (int)Math.Ceiling(a.Left * width / side)); x < columns && Math.Min(width, (x + 1) * side) <= a.Right * width + 0.5; x++)
                        all[y * columns + x] = true;
            return all;
        }

        unsafe void Take(IntPtr data, int pitch)
        {
            Take((byte*)data, pitch, light.Width, light.Height);
        }

        unsafe void Take(byte* rows, int pitch, int width, int height)
        {
            TileMap map = TileMap.Of(rows, pitch, width, height, askedLeftOut, last, ref spare);
            string[] words = never();
            Reading newest = readings.Count > 0 ? readings[readings.Count - 1] : null;
            if (newest != null && (!newest.Tiles.IsAsLargeAs(map) || newest.Never != words)) newest = null;
            bool[] film = null;
            int[] moves = newest == null ? nowhere : map.Moves(newest.Tiles, map.IsAsLargeAs(last) ? lastFilm : null);
            bool[] known = newest == null ? null : Known(map, newest, moves);
            if (!map.IsAsLargeAs(last))
            {
                changed = new long[map.Marks.Length];
                restless = new long[map.Marks.Length];
                for (int i = 0; i < changed.Length; i++) changed[i] = restless[i] = askedTime - Second;
            }
            else
            {
                for (int i = 0; i < changed.Length; i++)
                    if (map.Marks[i] != last.Marks[i])
                    {
                        if (askedTime - changed[i] > FilmPause || known != null && map.HasInk[i] && known[i]) restless[i] = askedTime;
                        changed[i] = askedTime;
                    }
                film = Films(map.Columns);
            }
            last = map;
            lastFilm = film;
            Add(new Seen { Time = askedTime, Since = askedSince, First = askedFirst, Tiles = map, IsFilm = film });

            bool isStill;
            List<int[]> differs = Different(map, known, film, false, out isStill);
            if (differs.Count == 0)
            {
                if (newest != null) newest.Until = askedTime;
                return;
            }
            if (isReading) return;
            // Reading must not take more than half of the time, or it would be felt.
            long lasted = Interlocked.Read(ref took);
            bool[] notRead = null;
            if (IsPatient)
            {
                // Everything on a page that is scrolled; of a game only what stands still, and now and then the rest of it.
                if (askedTime - begunAll >= (Scrolls || moves.Length > 0 && IsScrolled(map, newest.Tiles, known) ? Often : Meanwhile)) begunAll = askedTime;
                else if (!isStill) return;
                else
                {
                    differs = Different(map, known, film, true, out isStill);
                    notRead = Without(map, known, differs);
                }
            }
            else if (!isLast && (askedTime - Interlocked.Read(ref ended) < Math.Min(lasted, Second / 2) || !isStill && askedTime - begun < Math.Max(Meanwhile, 2 * lasted))) return;
            before = newest;
            parts = differs;
            scrolled = moves;
            letters = askedLetters;
            Copy(rows, pitch, map.Width, map.Height);
            begun = askedTime;
            reading = new Reading { From = askedTime, Until = askedTime, Tiles = map, Never = words, NotRead = notRead };
            readings.Add(reading);
            isReading = true;
            begin.Set();
        }

        /// <summary>Tiles that never stand still, and those among them that do so now and then.</summary>
        bool[] Films(int columns)
        {
            bool[] moves = null;
            for (int i = 0; i < changed.Length; i++)
                if (askedTime - changed[i] <= FilmPause && askedTime - restless[i] > Film)
                {
                    if (moves == null) moves = new bool[changed.Length];
                    moves[i] = true;
                }
            if (moves == null) return null;
            bool[] film = (bool[])moves.Clone();
            for (int i = 0; i < film.Length; i++)
            {
                if (film[i]) continue;
                int around = 0, column = i % columns;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        int k = i + y * columns + x;
                        if (column + x >= 0 && column + x < columns && k >= 0 && k < moves.Length && moves[k]) around++;
                    }
                film[i] = around >= 4;
            }
            return film;
        }

        /// <summary>For each tile whether a reading knows what stands in it, there or where it was before it was scrolled.</summary>
        static bool[] Known(TileMap map, Reading by, int[] moves)
        {
            bool[] known = new bool[map.Marks.Length];
            for (int i = 0; i < known.Length; i++)
            {
                known[i] = !map.HasInk[i] || by.Tiles.Marks[i] == map.Marks[i] && (by.NotRead == null || !by.NotRead[i]);
                // Where it was before may be one of the places that nobody has read.
                if (!known[i] && by.NotRead == null) known[i] = map.IsIn(i, by.Tiles, moves);
            }
            return known;
        }

        /// <summary>Rows of tiles (first, end) with something to read that the last reading does not know, and the ones beside them: a line may lie in both.</summary>
        /// <param name="known">null: everything has to be read.</param>
        /// <param name="onlyStill">Rows in which something has come to rest</param>
        /// <param name="isStill">Some of it has come to rest.</param>
        List<int[]> Different(TileMap map, bool[] known, bool[] film, bool onlyStill, out bool isStill)
        {
            List<int[]> all = new List<int[]>();
            isStill = false;
            for (int r = 0; r < map.Rows; r++)
            {
                bool differs = false;
                for (int i = r * map.Columns; i < (r + 1) * map.Columns; i++)
                {
                    if (!map.HasInk[i] || known != null && known[i] || film != null && film[i]) continue;
                    bool rests = askedTime - changed[i] >= Still;
                    differs |= rests || !onlyStill;
                    isStill |= rests;
                }
                if (!differs) continue;
                int first = Math.Max(0, r - 1), end = Math.Min(map.Rows, r + 2);
                if (all.Count > 0 && first <= all[all.Count - 1][1] + 1) all[all.Count - 1][1] = end;
                else all.Add(new[] { first, end });
            }
            return all;
        }

        /// <summary>A good part of what has changed is only somewhere else. In a game two rows of points are alike by chance.</summary>
        static bool IsScrolled(TileMap map, TileMap before, bool[] known)
        {
            int moved = 0, others = 0;
            for (int i = 0; i < map.Marks.Length; i++)
            {
                if (!map.HasInk[i] || map.Marks[i] == before.Marks[i]) continue;
                if (known[i]) moved++;
                else others++;
            }
            return moved * 10 >= others;
        }

        /// <summary>What nobody knows and nobody reads now either</summary>
        static bool[] Without(TileMap map, bool[] known, List<int[]> parts)
        {
            bool[] all = null;
            for (int i = 0; i < map.Marks.Length; i++)
            {
                int row = i / map.Columns;
                if (!map.HasInk[i] || known != null && known[i] || parts.Exists(p => row >= p[0] && row < p[1])) continue;
                if (all == null) all = new bool[map.Marks.Length];
                all[i] = true;
            }
            return all;
        }

        /// <summary>The rows that are read, black to white instead of 16 to 235, without what is not to be read.</summary>
        unsafe void Copy(byte* rows, int pitch, int width, int height)
        {
            if (page.Length != width * height) page = new byte[width * height];
            byte* full = stackalloc byte[256];
            for (int i = 0; i < 256; i++) full[i] = (byte)Math.Max(0, Math.Min(255, (i - 16) * 255 / 219));
            fixed (byte* to = page)
                foreach (int[] part in parts)
                {
                    int top = Top(part), bottom = Bottom(part, height);
                    for (int y = top; y < bottom; y++)
                    {
                        byte* f = rows + (long)y * pitch, t = to + (long)y * width;
                        for (int x = 0; x < width; x++) t[x] = full[f[x]];
                    }
                    foreach (Area a in askedHidden)
                    {
                        int left = Math.Max(0, (int)(a.Left * width)), right = Math.Min(width, (int)Math.Ceiling(a.Right * width));
                        for (int y = Math.Max(top, (int)(a.Top * height)), end = Math.Min(bottom, (int)Math.Ceiling(a.Bottom * height)); y < end; y++)
                            for (int x = left; x < right; x++) to[(long)y * width + x] = 128;
                    }
                }
        }

        static int Top(int[] part)
        {
            return Math.Max(0, part[0] * TileMap.Side - Beyond);
        }

        static int Bottom(int[] part, int height)
        {
            return Math.Min(height, part[1] * TileMap.Side + Beyond);
        }

        // ------------------------------------------------------------------ Reading

        void ReadPages()
        {
            while (true)
            {
                begin.WaitOne();
                if (stopping) return;
                long from = RecordingClock.Now;
                List<PrivatePlace> places;
                try
                {
                    places = Read();
                }
                catch (Exception e)
                {
                    // What was known stays; nothing new is found any more.
                    CrashLog.Write(e);
                    places = before != null ? before.Places : new List<PrivatePlace>();
                }
                reading.Names = NamesOf(places);
                reading.Places = places;
                long now = RecordingClock.Now;
                Interlocked.Exchange(ref took, now - from);
                Interlocked.Exchange(ref ended, now);
                Count++;
                isReading = false;
            }
        }

        List<PrivatePlace> Read()
        {
            int width = reading.Tiles.Width, height = reading.Tiles.Height;
            // What comes now is compared with it already.
            reading.Tiles.Prepare();
            // Pieces: the rows in them are theirs, and they see a little of the ones beside them.
            int all = parts.Sum(p => p[1] - p[0]) * TileMap.Side, most = Math.Max(Lowest, (all + finders.Length - 1) / finders.Length);
            ConcurrentQueue<int[]> pieces = new ConcurrentQueue<int[]>();
            foreach (int[] part in parts)
                for (int top = part[0] * TileMap.Side, bottom = Math.Min(height, part[1] * TileMap.Side); top < bottom;)
                {
                    int end = bottom - top <= most + Lowest / 2 ? bottom : top + most;
                    pieces.Enqueue(new[] { top, end });
                    top = end;
                }
            List<PrivatePlace> found = new List<PrivatePlace>();
            Exception problem = null;
            Thread[] helpers = new Thread[Math.Min(finders.Length, pieces.Count)];
            for (int n = 0; n < helpers.Length; n++)
            {
                PrivatePlaces finder = finders[n];
                finder.Own = reading.Never;
                finder.Letters = letters;
                finder.HidesUnread = HidesUnread;
                helpers[n] = new Thread(delegate()
                {
                    try
                    {
                        int[] piece;
                        while (!stopping && pieces.TryDequeue(out piece))
                        {
                            int top = Math.Max(0, piece[0] - Beyond), bottom = Math.Min(height, piece[1] + Beyond);
                            byte[] rows = new byte[width * (bottom - top)];
                            Buffer.BlockCopy(page, top * width, rows, 0, rows.Length);
                            foreach (PrivatePlace p in finder.Find(rows, width, bottom - top))
                            {
                                if (!IsOf(piece, p.Place.Top + top, p.Place.Bottom + top, top, bottom)) continue;
                                lock (found) AddOnce(found, new PrivatePlace { Kind = p.Kind, Place = Part(p.Place.Left, p.Place.Top + top, p.Place.Right, p.Place.Bottom + top, width, height) });
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        problem = e;
                    }
                }) { IsBackground = true, Name = "Shield text " + n, Priority = IsPatient ? ThreadPriority.BelowNormal : ThreadPriority.Normal };
                helpers[n].SetApartmentState(ApartmentState.MTA);
                helpers[n].Start();
            }
            foreach (Thread t in helpers) t.Join();
            if (problem != null) throw problem;
            if (before != null) TakeOver(found);
            return found;
        }

        /// <summary>
        /// Whether a place belongs to a piece. One on the border belongs to both: each sees it a fraction of a point higher or
        /// lower than the other, and if only its middle counted, each could take it for one of the other.
        /// </summary>
        /// <param name="first">What the piece has seen: from this row on, up to the row before end</param>
        public static bool IsOf(int[] piece, double top, double bottom, int first, int end)
        {
            double middle = (top + bottom) / 2;
            if (middle >= piece[0] && middle < piece[1]) return true;
            // Of a line at the edge of what it has seen a part may be missing.
            const int room = 3;
            return bottom > piece[0] && top < piece[1] && top >= first + room && bottom <= end - room;
        }

        /// <summary>What two pieces have found is one place, as large as both say.</summary>
        static void AddOnce(List<PrivatePlace> found, PrivatePlace p)
        {
            for (int i = 0; i < found.Count; i++)
            {
                Area a = found[i].Place, both = a.Intersect(p.Place);
                if (both.IsEmpty || both.Width * both.Height < 0.6 * Math.Max(a.Width * a.Height, p.Place.Width * p.Place.Height)) continue;
                // What is private matters more than that something could not be read.
                if (found[i].Kind != PrivateKind.Unread) p.Kind = found[i].Kind;
                p.Place = ShieldNotes.Both(a, p.Place);
                found[i] = p;
                return;
            }
            found.Add(p);
        }

        /// <summary>What was private in the last reading is so where it stands now, however it is read there. In the other rows nobody has read again.</summary>
        void TakeOver(List<PrivatePlace> found)
        {
            TileMap map = reading.Tiles;
            foreach (PrivatePlace p in before.Places)
                for (int n = -1; n < scrolled.Length; n++)
                {
                    int lower = n < 0 ? 0 : scrolled[n], seen, all;
                    Find(map, before.Tiles, p.Place, lower, out seen, out all);
                    if (seen == 0 || seen * 2 < all) continue;
                    Area place = Moved(p.Place, lower, map.Height);
                    int row = (int)((place.Top + place.Bottom) / 2 * map.Height / TileMap.Side);
                    // Somebody has just tried to read it, and perhaps all of it is there by now.
                    if (p.Kind == PrivateKind.Unread && parts.Any(r => row >= r[0] && row < r[1])) continue;
                    if (!found.Any(f => f.Place.Left <= place.Left && f.Place.Right >= place.Right && f.Place.Top <= place.Top && f.Place.Bottom >= place.Bottom)) found.Add(new PrivatePlace { Kind = p.Kind, Place = place });
                }
        }

        /// <summary>What lies where something private has moved to since the last reading is the same.</summary>
        int[] NamesOf(List<PrivatePlace> places)
        {
            int[] names = new int[places.Count];
            HashSet<int> taken = new HashSet<int>();
            for (int i = 0; i < names.Length; i++)
            {
                Area p = places[i].Place;
                double most = 0.3;
                names[i] = -1;
                for (int k = 0; before != null && k < before.Places.Count; k++)
                    for (int n = -1; n < scrolled.Length; n++)
                    {
                        Area was = Moved(before.Places[k].Place, n < 0 ? 0 : scrolled[n], reading.Tiles.Height), both = was.Intersect(p);
                        double share = both.IsEmpty ? 0 : both.Width * both.Height / Math.Max(was.Width * was.Height, p.Width * p.Height);
                        if (share <= most || taken.Contains(before.Names[k])) continue;
                        most = share;
                        names[i] = before.Names[k];
                    }
                if (names[i] < 0) names[i] = nameless++;
                taken.Add(names[i]);
            }
            return names;
        }

        /// <summary>In how many columns of tiles something of a place in another picture is seen in this one, and in how many it could be.</summary>
        static void Find(TileMap map, TileMap then, Area place, int lower, out int seen, out int all)
        {
            int left = Math.Max(0, (int)(place.Left * map.Width)), right = Math.Min(map.Width, (int)Math.Ceiling(place.Right * map.Width));
            int top = Math.Max(0, (int)(place.Top * map.Height)), bottom = Math.Min(map.Height, (int)Math.Ceiling(place.Bottom * map.Height));
            map.Find(then, left, top, right, bottom, lower, out seen, out all);
        }

        static Area Moved(Area place, int lower, int height)
        {
            double by = lower / (double)height;
            return new Area(place.Left, place.Top - by, place.Right, place.Bottom - by);
        }

        static Area Part(double left, double top, double right, double bottom, int width, int height)
        {
            return new Area(left / width, top / height, right / width, bottom / height);
        }

        // ------------------------------------------------------------------ For a picture that is sent

        /// <summary>What must not be seen in a picture (its time). Each picture is asked for once, one after the other.</summary>
        public Unseen Hidden(long time)
        {
            seen.RemoveAll(o => o.Time < time - Second);
            int at = -1, after = -1;
            for (int i = seen.Count - 1; i >= 0 && at < 0; i--)
            {
                if (seen[i].Time >= time) after = i;
                if (seen[i].Time <= time) at = i;
            }
            Unseen all = new Unseen();
            if (at >= 0) Judge(at, all.Places, ref all.Fog);
            if (at >= 0 && at == after)
            {
                Seen s = seen[at];
                bool isHidden = all.Places.Count > 0 || all.Fog != null;
                all.IsLook = true;
                all.Since = s.Since;
                all.First = s.First;
                if ((isHidden || wasHidden) && told != null && s.First < s.Since) all.Lower = Lower(s, told, out all.Drift);
                told = s;
                wasHidden = isHidden;
            }
            else if (after >= 0)
            {
                // The card had not brought this picture in time. It looked like the one before it, like the one after it, or was on the way between them.
                Unseen next = new Unseen();
                Judge(after, next.Places, ref next.Fog);
                if (at >= 0 && (next.Places.Count > 0 || next.Fog != null || all.Places.Count > 0 || all.Fog != null))
                {
                    Drift drift;
                    double[] lower = Lower(seen[after], seen[at], out drift);
                    all.Stretch(lower, -1, drift);
                    next.Stretch(lower, 1, drift);
                }
                all.Add(next);
            }
            return all;
        }

        /// <summary>By how much things stood lower in an earlier picture (fractions of its height), what most of it says first.</summary>
        /// <param name="drift">Where that does not explain what is seen; null: nowhere</param>
        double[] Lower(Seen s, Seen before, out Drift drift)
        {
            drift = null;
            if (s.Tiles == null || before.Tiles == null || s.Tiles == before.Tiles || !s.Tiles.IsAsLargeAs(before.Tiles) || !s.Tiles.DiffersIn(Fewest, before.Tiles)) return Unseen.Resting;
            index.Fill(before.Tiles);
            int[] moves = s.Tiles.Moves(before.Tiles, s.IsFilm, index, Share);
            // In lists the same words come again and again: after a long way another line may stand where one is looked for.
            drift = Drift.Between(s.Tiles, before.Tiles, moves, s.Time - before.Time <= Second / 10, s.IsFilm);
            return Array.ConvertAll(moves, rows => rows / (double)s.Tiles.Height);
        }

        /// <summary>The pictures between these moments that were looked at (their times).</summary>
        public List<long> Looks(long after, long before = long.MaxValue)
        {
            List<long> all = null;
            foreach (Seen s in seen)
            {
                if (s.Time <= after || s.Time >= before) continue;
                if (all == null) all = new List<long>();
                all.Add(s.Time);
            }
            return all ?? noLooks;
        }

        static readonly List<long> noLooks = new List<long>();

        /// <summary>Waits for the picture that is on its way from the graphics card, and for what is being read: the next look comes in for sure.</summary>
        public void Settle()
        {
            if (isAsked && light.Look(Take, true)) isAsked = false;
            for (int i = 0; i < 300 && isReading; i++) Thread.Sleep(10);
        }

        /// <summary>Nothing more comes: reads the last picture. On the thread of the pictures, or after it.</summary>
        public void Finish()
        {
            isLast = true;
            Settle();
        }

        void Judge(int index, List<NamedPlace> places, ref Fog fog)
        {
            Seen s = seen[index];
            TileMap map = s.Tiles;
            if (map == null) return;
            // What was read last before it, and what was read first after it
            Reading old = null, next = null;
            foreach (Reading r in readings)
            {
                if (r.Places == null || !r.Tiles.IsAsLargeAs(map)) continue;
                if (r.From <= s.Time) old = r;
                else
                {
                    next = r;
                    break;
                }
            }
            if (old != null && s.Time <= old.Until) next = old;
            int[] sinceOld = old == null ? nowhere : map.Moves(old.Tiles, s.IsFilm), untilNext = next == null || next == old ? nowhere : map.Moves(next.Tiles, s.IsFilm);
            AddPlaces(old, sinceOld, s, places);
            if (next != old) AddPlaces(next, untilNext, s, places);
            // What the user has forbidden only since then is forbidden in what still waits, too.
            Reading newest = readings.FindLast(r => r.Places != null && r.Tiles.IsAsLargeAs(map));
            if (newest != null && newest != next && next != null && newest.Never != next.Never) AddPlaces(newest, map.Moves(newest.Tiles, s.IsFilm), s, places);

            bool isScrolled = sinceOld.Length > 0 || untilNext.Length > 0;
            bool[] columns = null;
            for (int i = 0; i < map.Marks.Length; i++)
            {
                if (!map.HasInk[i] || old != null && old.Tiles.Marks[i] == map.Marks[i] || next != null && next.Tiles.Marks[i] == map.Marks[i] || s.IsFilm != null && s.IsFilm[i]) continue;
                if (map.IsIn(i, old == null ? null : old.Tiles, sinceOld, next == null || next == old ? null : next.Tiles, untilNext)) continue;
                // Nobody has read it. If it only flashes up, and nothing private is near, it may be seen: a film, a letter that is being typed.
                if (next != null && !isScrolled)
                {
                    if (columns == null) columns = Columns(map, old, next);
                    if (!columns[i % map.Columns] && !HasRested(index, i)) continue;
                }
                if (fog == null) fog = new Fog(map);
                if (fog.Tiles.Length == map.Marks.Length) fog.Tiles[i] = true;
            }
            if (fog != null && isScrolled) fog.FillLines(map);
        }

        /// <summary>Whether a tile stood still around a picture for so long that somebody could read it.</summary>
        bool HasRested(int index, int tile)
        {
            TileMap map = seen[index].Tiles;
            int first = index, end = index;
            while (first > 0 && IsSame(map, seen[first - 1].Tiles, tile)) first--;
            while (end + 1 < seen.Count && seen[end].Time - seen[first].Time < Still && IsSame(map, seen[end + 1].Tiles, tile)) end++;
            return seen[end].Time - seen[first].Time >= Still;
        }

        static bool IsSame(TileMap map, TileMap other, int tile)
        {
            return map.IsAsLargeAs(other) && map.Marks[tile] == other.Marks[tile];
        }

        /// <summary>What was private in a reading, where it is in this picture.</summary>
        static void AddPlaces(Reading r, int[] moves, Seen s, List<NamedPlace> places)
        {
            if (r == null) return;
            TileMap map = s.Tiles;
            for (int i = 0; i < r.Places.Count; i++)
                for (int n = -1; n < moves.Length; n++)
                {
                    Area p = r.Places[i].Place;
                    int lower = n < 0 ? 0 : moves[n], found, all;
                    Find(map, r.Tiles, p, lower, out found, out all);
                    if (found == 0 && (n >= 0 || s.IsFilm == null || !IsIn(map, s.IsFilm, p))) continue;
                    places.Add(new NamedPlace { Place = Moved(p, lower, map.Height), Name = r.Names[i] });
                }
        }

        static bool IsIn(TileMap map, bool[] tiles, Area place)
        {
            int left = Math.Max(0, (int)(place.Left * map.Width / TileMap.Side)), right = Math.Min(map.Columns - 1, (int)((place.Right * map.Width - 1) / TileMap.Side));
            int top = Math.Max(0, (int)(place.Top * map.Height / TileMap.Side)), bottom = Math.Min(map.Rows - 1, (int)((place.Bottom * map.Height - 1) / TileMap.Side));
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    if (tiles[y * map.Columns + x]) return true;
            return false;
        }

        /// <summary>The columns of tiles that something private passes through on its way from one reading to the next</summary>
        static bool[] Columns(TileMap map, Reading old, Reading next)
        {
            bool[] columns = new bool[map.Columns];
            foreach (Reading r in new[] { old, next })
            {
                if (r == null || r == old && old == next) continue;
                foreach (PrivatePlace p in r.Places)
                {
                    double left = p.Place.Left, right = p.Place.Right;
                    // Where the same stands in the other one
                    double nearest = double.MaxValue;
                    if (r == old && next != null)
                        foreach (PrivatePlace q in next.Places)
                        {
                            double away = Math.Abs(q.Place.Left - p.Place.Left) + Math.Abs(q.Place.Top - p.Place.Top);
                            if (q.Kind != p.Kind || away >= nearest) continue;
                            nearest = away;
                            left = Math.Min(p.Place.Left, q.Place.Left);
                            right = Math.Max(p.Place.Right, q.Place.Right);
                        }
                    for (int c = Math.Max(0, (int)(left * map.Width / TileMap.Side) - 1), end = Math.Min(map.Columns - 1, (int)(right * map.Width / TileMap.Side) + 1); c <= end; c++) columns[c] = true;
                }
            }
            return columns;
        }

        /// <summary>What is private on the screen by now, for the user.</summary>
        public List<PrivatePlace> Newest()
        {
            for (int i = readings.Count - 1; i >= 0; i--) if (readings[i].Places != null) return readings[i].Places;
            return new List<PrivatePlace>();
        }
    }

    /// <summary>What must not be seen in a picture.</summary>
    sealed class Unseen
    {
        public static readonly double[] Resting = new double[0];

        /// <summary>What is private, in fractions of the picture</summary>
        public readonly List<NamedPlace> Places = new List<NamedPlace>();
        /// <summary>What has to be blurred; null: nothing</summary>
        public Fog Fog;
        /// <summary>Somebody has looked at this very picture. Otherwise it is told from the ones before and after it.</summary>
        public bool IsLook;
        /// <summary>Since when the screen has looked like that; and since when it had not looked any more as in the look before. In between came pictures that nobody has looked at, unless both are the same.</summary>
        public long Since, First;
        /// <summary>If there are such: by how much things stood lower in the look before (fractions of the height; above: less than 0), where something was scrolled</summary>
        public double[] Lower = Resting;
        /// <summary>And where nobody knows by how much; null: nowhere</summary>
        public Drift Drift;

        /// <summary>Also the ways that go up or down from it.</summary>
        /// <param name="direction">1: to where it was before, -1: to where it is afterwards</param>
        /// <param name="drift">See Drift</param>
        public void Stretch(double[] lower, int direction, Drift drift)
        {
            for (int i = 0; i < Places.Count; i++)
            {
                NamedPlace p = Places[i];
                Area from = p.Place;
                foreach (double l in lower) p.Place = ShieldNotes.Both(p.Place, from.Offset(0, l * direction));
                if (drift != null) p.Place = ShieldNotes.Both(p.Place, drift.Way(from));
                Places[i] = p;
            }
            if (Fog != null) Fog.Stretch(lower, direction, drift);
        }

        public void Add(Unseen other)
        {
            Places.AddRange(other.Places);
            if (Fog == null) Fog = other.Fog;
            else if (other.Fog != null) Fog.Add(other.Fog);
        }
    }

    /// <summary>
    /// The parts of a screen in which a page was scrolled between two pictures, and nobody can tell how far. Whatever stood in
    /// one of them, or stands there now, may have been anywhere in it in between.
    /// </summary>
    sealed class Drift
    {
        /// <summary>So many tiles above each other, at least, are a page; and this part of what is written there is another one (Many / All).</summary>
        const int Fewest = 2, Many = 3, All = 4;

        readonly int columns, rows;
        readonly double width, height;
        /// <summary>Tiles that look different</summary>
        readonly bool[] differs;
        /// <summary>For each column of tiles: the first row, and the one after the last. The same: nothing there was scrolled.</summary>
        readonly int[] first, end;
        readonly TileMap map, before;
        /// <summary>Words that have not moved (TileMap.Resting); null: something was scrolled for sure, and that they look the same is chance.</summary>
        bool[] resting;

        Drift(TileMap map, TileMap before)
        {
            this.map = map;
            this.before = before;
            columns = map.Columns;
            rows = map.Rows;
            width = TileMap.Side / (double)map.Width;
            height = TileMap.Side / (double)map.Height;
            differs = new bool[columns * rows];
            first = new int[columns];
            end = new int[columns];
        }

        /// <param name="moves">What is known about the way (TileMap.Moves)</param>
        /// <param name="isSure">It can be trusted: the other picture was right before this one.</param>
        /// <param name="isFilm">Tiles that are not asked; may be null</param>
        public static Drift Between(TileMap map, TileMap before, int[] moves, bool isSure, bool[] isFilm)
        {
            Drift drift = new Drift(map, before);
            bool isAnywhere = false;
            bool[] isNew = new bool[drift.differs.Length], isAlone = new bool[drift.columns];
            for (int i = 0; i < isNew.Length; i++)
            {
                if (map.Marks[i] == before.Marks[i] || isFilm != null && isFilm[i]) continue;
                drift.differs[i] = true;
                isNew[i] = isSure ? map.HasInk[i] && !map.IsIn(i, before, moves) : map.HasInk[i] || before.HasInk[i];
            }
            for (int c = 0; c < drift.columns; c++)
            {
                int first = -1, last = -1, count = 0, written = 0, pictures = 0;
                for (int r = 0; r < drift.rows; r++)
                {
                    if (!isNew[r * drift.columns + c]) continue;
                    if (first < 0) first = r;
                    last = r;
                    count++;
                }
                isAlone[c] = count > 0 && count < Fewest;
                if (count < Fewest) continue;
                for (int i = first * drift.columns + c; i <= last * drift.columns + c; i += drift.columns)
                    if (map.HasInk[i] || before.HasInk[i]) written++;
                    else if (map.IsPicture(i)) pictures++;
                // In a game everything is another one all the time, and next to nothing of it is text.
                if (count * All < written * Many || pictures > written) continue;
                drift.first[c] = first;
                drift.end[c] = last + 1;
                isAnywhere = true;
            }
            // The end of a line that is longer than the others went the way of what is beside it.
            for (int c = 1; c < drift.columns; c++) drift.GoWith(c, c - 1, isAlone);
            for (int c = drift.columns - 2; c >= 0; c--) drift.GoWith(c, c + 1, isAlone);
            drift.Square();
            if (!isAnywhere) return null;
            if (moves.Length == 0) drift.resting = map.Resting(before);
            return drift;
        }

        /// <summary>What is scrolled is a rectangle: columns beside each other go as far up and down as the ones with the most in them.</summary>
        void Square()
        {
            for (int c = 0, next; c < columns; c = next)
            {
                next = c + 1;
                if (end[c] == first[c]) continue;
                int top = first[c], bottom = end[c];
                for (; next < columns && end[next] > first[next]; next++)
                {
                    top = Math.Min(top, first[next]);
                    bottom = Math.Max(bottom, end[next]);
                }
                for (int i = c; i < next; i++)
                {
                    first[i] = top;
                    end[i] = bottom;
                }
            }
        }

        void GoWith(int column, int other, bool[] isAlone)
        {
            if (!isAlone[column] || end[column] > first[column]) return;
            first[column] = first[other];
            end[column] = end[other];
        }

        /// <summary>
        /// All of the way that something may have gone, with the place itself (fractions of the picture). If nothing tells that a
        /// page was scrolled, and a word above or below it has not moved, only something else stands there now: it did not go
        /// past that word.
        /// </summary>
        public Area Way(Area place)
        {
            int top = Math.Max(0, (int)(place.Top / height)), bottom = Math.Min(rows - 1, (int)(place.Bottom / height));
            int left = Math.Max(0, (int)(place.Left / width)), right = Math.Min(columns - 1, (int)(place.Right / width));
            int from = int.MaxValue, until = 0;
            for (int c = left; c <= right; c++)
            {
                if (end[c] == first[c]) continue;
                for (int r = top; r <= bottom; r++)
                    if (differs[r * columns + c])
                    {
                        from = Math.Min(from, first[c] * TileMap.Side);
                        until = Math.Max(until, Math.Min(map.Height, end[c] * TileMap.Side));
                        break;
                    }
            }
            if (until == 0) return place;
            if (resting != null)
            {
                int middle = Math.Max(0, Math.Min(map.Height - 1, (int)((place.Top + place.Bottom) / 2 * map.Height)));
                for (int y = middle; y >= from; y--) if (Rests(y, left, right)) from = y + 1;
                for (int y = middle; y < until; y++) if (Rests(y, left, right)) until = y;
            }
            return ShieldNotes.Both(place, new Area(place.Left, from / (double)map.Height, place.Right, until / (double)map.Height));
        }

        bool Rests(int y, int left, int right)
        {
            int count = 0;
            for (int c = left; c <= right; c++) if (resting[y * columns + c]) count++;
            return count >= Math.Min(TileMap.Across, right - left + 1);
        }

        /// <summary>The same for tiles</summary>
        public void Stretch(bool[] tiles)
        {
            for (int c = 0; c < columns; c++)
            {
                bool isIn = false;
                for (int r = 0; r < rows && end[c] > first[c]; r++)
                {
                    if (!tiles[r * columns + c] || !differs[r * columns + c]) continue;
                    if (resting == null) isIn = true;
                    else if (r >= first[c] && r < end[c]) reached.Add(r);
                }
                for (int r = first[c]; isIn && r < end[c]; r++) tiles[r * columns + c] = true;
                foreach (int r in reached) Stretch(tiles, c, r);
                reached.Clear();
            }
        }

        readonly List<int> reached = new List<int>();

        /// <summary>From one tile up and down, up to the next word that has not moved.</summary>
        void Stretch(bool[] tiles, int column, int row)
        {
            const int little = 8;
            int top = row * TileMap.Side, bottom = Math.Min(map.Height, top + TileMap.Side), last = bottom - 1;
            while (top < last && IsSame(top, column)) top++;
            while (last > top && IsSame(last, column)) last--;
            for (int y = top, free = 0; y >= first[column] * TileMap.Side && !resting[y * columns + column]; y--)
            {
                free = y % TileMap.Side == TileMap.Side - 1 ? 1 : free + 1;
                if (free >= little) tiles[y / TileMap.Side * columns + column] = true;
            }
            for (int y = last, free = 0; y < Math.Min(map.Height, end[column] * TileMap.Side) && !resting[y * columns + column]; y++)
            {
                free = y % TileMap.Side == 0 ? 1 : free + 1;
                if (free >= little) tiles[y / TileMap.Side * columns + column] = true;
            }
        }

        bool IsSame(int y, int column)
        {
            return map.Strips[y * columns + column] == before.Strips[y * columns + column];
        }
    }

    /// <summary>What of a picture nobody has read, tile by tile: it has to be blurred.</summary>
    sealed class Fog
    {
        public readonly int Columns, Rows;
        /// <summary>Of a tile, in fractions of the picture</summary>
        public readonly double Width, Height;
        public readonly bool[] Tiles;

        public Fog(TileMap map)
        {
            Columns = map.Columns;
            Rows = map.Rows;
            Width = TileMap.Side / (double)map.Width;
            Height = TileMap.Side / (double)map.Height;
            Tiles = new bool[Columns * Rows];
        }

        public void Add(Fog other)
        {
            if (other.Tiles.Length == Tiles.Length) for (int i = 0; i < Tiles.Length; i++) Tiles[i] |= other.Tiles[i];
        }

        /// <summary>A line is read as a whole: where nobody has read a part of it, small letters beside it do not count as read either.</summary>
        public void FillLines(TileMap map)
        {
            bool[] hasInk = map.HasInk;
            if (hasInk.Length != Tiles.Length) return;
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Columns;)
                {
                    int first = y * Columns + x, end = first, last = (y + 1) * Columns;
                    bool isFoggy = false;
                    // Between two words may be a tile with nothing in it.
                    while (end < last && (hasInk[end] || end > first && end + 1 < last && hasInk[end + 1])) isFoggy |= Tiles[end++];
                    for (int i = first; isFoggy && i < end; i++) Tiles[i] = true;
                    x = Math.Max(end, first + 1) - y * Columns;
                }
            // A few of its rows may reach into the tiles above and below.
            bool[] from = (bool[])Tiles.Clone();
            for (int i = 0; i < from.Length; i++)
            {
                if (!from[i]) continue;
                if (i >= Columns && map.GoesOnBelow(i - Columns)) Tiles[i - Columns] = true;
                if (i + Columns < from.Length && map.GoesOnBelow(i)) Tiles[i + Columns] = true;
            }
        }

        /// <summary>Also the tiles on the ways that go up or down from it (Unseen.Stretch).</summary>
        public void Stretch(double[] lower, int direction, Drift drift)
        {
            bool[] from = (bool[])Tiles.Clone();
            if (drift != null) drift.Stretch(Tiles);
            foreach (double l in lower)
            {
                double way = l * direction / Height;
                int step = way < 0 ? -1 : 1, count = (int)Math.Ceiling(Math.Abs(way));
                for (int i = 0; i < from.Length; i++)
                    for (int n = 1, k = i + step * Columns; from[i] && n <= count && k >= 0 && k < Tiles.Length; n++, k += step * Columns) Tiles[k] = true;
            }
        }

        /// <summary>Its tiles as places, row by row</summary>
        public List<Area> Places()
        {
            List<Area> places = new List<Area>();
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Columns; x++)
                {
                    if (!Tiles[y * Columns + x]) continue;
                    int end = x + 1;
                    while (end < Columns && Tiles[y * Columns + end]) end++;
                    places.Add(new Area(x * Width, y * Height, end * Width, (y + 1) * Height));
                    x = end;
                }
            return places;
        }
    }
}
