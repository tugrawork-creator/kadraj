using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Kadraj.Interop;

namespace Kadraj.Shield
{
    /// <summary>A window as one sees it on the desktop.</summary>
    struct SeenWindow
    {
        /// <summary>Pixels of the desktop</summary>
        public RectI Place;
        /// <summary>Whose it is (Programs.KeyOf); null: Windows does not tell.</summary>
        public string Program;
        /// <summary>It comes out of the taskbar or goes there at this moment, and is seen on its way.</summary>
        public bool Flies;
        /// <summary>One may see through it: what lies below counts, too.</summary>
        public bool IsClear;
        /// <summary>It has no title bar.</summary>
        public bool IsBare;
        /// <summary>It has moved since the look before, or right before that. Wherever it was meanwhile lies in Around, and it was all over Within.</summary>
        public bool Moves;
        public RectI Around, Within;
    }

    /// <summary>A part of the recorded area, and who is seen there.</summary>
    struct SeenPart
    {
        public RectI Place;
        /// <summary>null: unknown, or no window at all</summary>
        public string Program;
        /// <summary>The user had allowed it by then.</summary>
        public bool IsAllowed;

        public bool IsSame(SeenPart p)
        {
            return Place.Left == p.Place.Left && Place.Top == p.Place.Top && Place.Right == p.Place.Right && Place.Bottom == p.Place.Bottom && Program == p.Program && IsAllowed == p.IsAllowed;
        }
    }

    /// <summary>
    /// Whose windows are seen on the desktop, and where. Neither the picture nor a title is looked at: Windows knows who lies
    /// over whom, and that is exact. For one thread.
    /// </summary>
    sealed class WindowWatch
    {
        enum Look { Unseen, Away, Seen }

        sealed class Known
        {
            public uint Process;
            public string Program;
            public bool IsOrdinary;
            public Look Was;
            public RectI Place;
            /// <summary>Between the last two looks it has gone so far.</summary>
            public Desktop.PointI Step;
            public int Turn;
        }

        /// <summary>Nobody drags a window further than this between two looks (pixels). What is further has jumped.</summary>
        const int Farthest = 200;

        /// <summary>More windows than anybody has: then something is wrong, and what is missing counts as hidden.</summary>
        const int Most = 20000;
        const int InvalidWindow = 1400;
        readonly Dictionary<IntPtr, Known> known = new Dictionary<IntPtr, Known>();
        readonly List<IntPtr> handles = new List<IntPtr>();
        readonly HashSet<IntPtr> met = new HashSet<IntPtr>();
        int turn;

        /// <summary>
        /// Programs that draw over others and let clicks through, a counter of pictures for example. They count as a part of
        /// what lies below them: which of their pixels are more than glass only they know.
        /// </summary>
        public readonly HashSet<string> Glasses = new HashSet<string>();

        /// <summary>The windows that are seen, the top one first.</summary>
        public List<SeenWindow> List()
        {
            List<SeenWindow> seen = new List<SeenWindow>();
            turn++;
            Glasses.Clear();
            Collect();
            foreach (IntPtr window in handles)
            {
                Known k;
                bool isNew = !known.TryGetValue(window, out k);
                if (!Desktop.IsWindowVisible(window))
                {
                    if (!isNew) k.Was = Look.Unseen;
                    if (!isNew) k.Turn = turn;
                    continue;
                }
                uint process = Desktop.ProcessOf(window);
                // Windows gives the number of a closed window to a new one.
                if (isNew || k.Process != process) known[window] = k = new Known { Process = process, IsOrdinary = IsOrdinary(window) };
                k.Turn = turn;
                Look was = k.Was;
                k.Was = Desktop.IsIconic(window) || Desktop.IsCloaked(window) ? Look.Away : Look.Seen;
                bool flies = k.IsOrdinary && (was == Look.Away && k.Was == Look.Seen || was == Look.Seen && k.Was == Look.Away);
                if (k.Was == Look.Seen)
                {
                    RectI place;
                    bool isGlass, isClear, isBare = (Desktop.GetWindowLongPtr(window, Desktop.Style).ToInt64() & Desktop.Caption) != Desktop.Caption;
                    if (IsNothing(window, out isGlass, out isClear)) continue;
                    if (!Desktop.VisibleBounds(window, out place) && !Desktop.GetWindowRect(window, out place) || place.Width <= 0 || place.Height <= 0) continue;
                    SeenWindow w = new SeenWindow { Place = place, IsClear = false, IsBare = isBare };
                    if (was == Look.Seen) k.Step = Move(ref w, k.Place, k.Step);
                    else k.Step = new Desktop.PointI(0, 0);
                    k.Place = place;
                    if (k.Program == null) k.Program = Programs.KeyOf(window, process);
                    if (isGlass)
                    {
                        if (k.Program != null) Glasses.Add(k.Program);
                        continue;
                    }
                    w.Program = k.Program;
                    w.Flies = flies;
                    w.IsClear = isClear;
                    seen.Add(w);
                    continue;
                }
                if (flies) seen.Add(new SeenWindow { Place = k.Place, Program = k.Program, Flies = true });
            }
            if (known.Count > 2 * handles.Count + 64 || turn % 256 == 0) Forget();
            return seen;
        }

        /// <summary>
        /// A window that is dragged is somewhere else in every picture, and between two looks there are some. It may even have
        /// turned back meanwhile: then it was as much further as it has gone from one look to the other.
        /// </summary>
        /// <param name="was">Where it was at the look before</param>
        /// <param name="step">How far it had come by then</param>
        /// <returns>How far it has come now</returns>
        internal static Desktop.PointI Move(ref SeenWindow w, RectI was, Desktop.PointI step)
        {
            RectI now = w.Place;
            Desktop.PointI way = new Desktop.PointI(Math.Min(Farthest, Math.Max(Math.Abs(now.Left - was.Left), Math.Abs(now.Right - was.Right))),
                Math.Min(Farthest, Math.Max(Math.Abs(now.Top - was.Top), Math.Abs(now.Bottom - was.Bottom))));
            int x = Math.Max(way.X, step.X), y = Math.Max(way.Y, step.Y);
            w.Moves = x > 0 || y > 0;
            w.Around = new RectI(Math.Min(now.Left, was.Left) - x, Math.Min(now.Top, was.Top) - y, Math.Max(now.Right, was.Right) + x, Math.Max(now.Bottom, was.Bottom) + y);
            w.Within = new RectI(Math.Max(now.Left, was.Left) + x, Math.Max(now.Top, was.Top) + y, Math.Min(now.Right, was.Right) - x, Math.Min(now.Bottom, was.Bottom) - y);
            return way;
        }

        /// <summary>
        /// Every window there is, the top one first. Not with EnumWindows: that leaves out what Windows itself shows over all
        /// others, above all notifications, and does not promise the order.
        /// </summary>
        void Collect()
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                handles.Clear();
                met.Clear();
                IntPtr window = IntPtr.Zero;
                bool isWhole = true;
                while (true)
                {
                    window = Desktop.FindWindowEx(IntPtr.Zero, window, null, null);
                    if (window == IntPtr.Zero)
                    {
                        // The last one that was found has been closed meanwhile: what comes after it is not known.
                        if (Marshal.GetLastWin32Error() == InvalidWindow) isWhole = false;
                        break;
                    }
                    // Somebody changed the order meanwhile.
                    if (!met.Add(window))
                    {
                        isWhole = false;
                        break;
                    }
                    handles.Add(window);
                    if (handles.Count >= Most) break;
                }
                if (isWhole) return;
            }
        }

        /// <summary>Whether nothing of a window gets into the picture, although it is there.</summary>
        /// <param name="isGlass">It lies over others, lets clicks through, and only it knows what of it can be seen.</param>
        /// <param name="isClear">Something may be seen through it.</param>
        static bool IsNothing(IntPtr window, out bool isGlass, out bool isClear)
        {
            const uint byAlpha = 2, notInPictures = 0x11;
            uint key, flags, affinity;
            byte alpha;
            long style = Desktop.GetWindowLongPtr(window, Desktop.ExStyle).ToInt64();
            bool isLayered = (style & Desktop.Layered) != 0;
            isGlass = isLayered && (style & Desktop.Transparent) != 0;
            isClear = false;
            if (isLayered)
            {
                // Windows tells it only if the whole window has one opacity. Otherwise each of its points has its own.
                bool isEven = Desktop.GetLayeredWindowAttributes(window, out key, out alpha, out flags);
                // Some programs keep a window over the whole display all the time and make it wholly transparent until they need it.
                if (isEven && (flags & byAlpha) != 0 && alpha == 0) return true;
                isClear = !isEven || flags != byAlpha || alpha != 255;
            }
            return Desktop.GetWindowDisplayAffinity(window, out affinity) && affinity == notInPictures;
        }

        /// <summary>One that lies in the taskbar when it is not needed. What belongs to Windows itself slides in and out within its place.</summary>
        static bool IsOrdinary(IntPtr window)
        {
            string kind = Desktop.ClassName(window);
            return !kind.StartsWith("Windows.UI.Core", StringComparison.Ordinal) && !kind.StartsWith("Xaml", StringComparison.Ordinal) && !kind.StartsWith("Shell_", StringComparison.Ordinal);
        }

        void Forget()
        {
            List<IntPtr> gone = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, Known> k in known) if (k.Value.Turn != turn) gone.Add(k.Key);
            foreach (IntPtr window in gone) known.Remove(window);
        }

        // ------------------------------------------------------------------ Who is seen where

        /// <summary>More pieces than any desktop has: the rest counts as hidden.</summary>
        const int MostPieces = 500;

        /// <summary>
        /// Divides an area among the windows that are seen there. Together the parts are the whole area, and no two of them
        /// meet; only somebody on their way hides it all.
        /// </summary>
        /// <param name="windows">The top one first</param>
        public static List<SeenPart> Divide(RectI area, IEnumerable<SeenWindow> windows, Func<string, bool> allows)
        {
            List<SeenPart> parts = new List<SeenPart>();
            List<RectI> free = new List<RectI>(), next = new List<RectI>();
            if (area.Width <= 0 || area.Height <= 0) return parts;
            free.Add(area);
            foreach (SeenWindow w in windows)
            {
                bool isAllowed = w.Program != null && allows(w.Program);
                RectI meets, place = !w.Moves ? w.Place : isAllowed ? w.Within : w.Around;
                // Nobody tells which way it takes.
                if (w.Flies && !isAllowed && Meet(w.Place, area, out meets)) parts.Add(new SeenPart { Place = area, Program = w.Program });
                // One that may be seen opens nothing as long as something can be seen through it.
                if (w.Flies || isAllowed && w.IsClear || free.Count == 0) continue;
                next.Clear();
                foreach (RectI f in free)
                {
                    RectI part;
                    if (!Meet(place, f, out part))
                    {
                        next.Add(f);
                        continue;
                    }
                    parts.Add(new SeenPart { Place = part, Program = w.Program, IsAllowed = isAllowed });
                    if (part.Top > f.Top) next.Add(new RectI(f.Left, f.Top, f.Right, part.Top));
                    if (part.Bottom < f.Bottom) next.Add(new RectI(f.Left, part.Bottom, f.Right, f.Bottom));
                    if (part.Left > f.Left) next.Add(new RectI(f.Left, part.Top, part.Left, part.Bottom));
                    if (part.Right < f.Right) next.Add(new RectI(part.Right, part.Top, f.Right, part.Bottom));
                }
                List<RectI> old = free;
                free = next;
                next = old;
                if (free.Count > MostPieces) break;
            }
            foreach (RectI f in free) parts.Add(new SeenPart { Place = f });
            return parts;
        }

        static bool Meet(RectI a, RectI b, out RectI both)
        {
            both = new RectI(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));
            return both.Width > 0 && both.Height > 0;
        }
    }
}
