using System;
using System.Collections.Generic;
using Kadraj.Interop;

namespace Kadraj.Shots
{
    /// <summary>What somebody means who points at the desktop. Pixels of the desktop everywhere.</summary>
    static class ShotRules
    {
        /// <summary>So far the mouse may slip during a click (at 96 dpi).</summary>
        const double Slip = 4;

        public static bool IsClick(Desktop.PointI from, Desktop.PointI to, double scale)
        {
            return Math.Abs(to.X - from.X) < Slip * scale && Math.Abs(to.Y - from.Y) < Slip * scale;
        }

        /// <summary>From one corner to the opposite one, both included; only what is on this display.</summary>
        public static RectI Between(Desktop.PointI a, Desktop.PointI b, RectI display)
        {
            return Common(new RectI(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1), display);
        }

        /// <summary>The window under a point, as far as it is on this display; the display itself where there is none.</summary>
        /// <param name="windows">From the front to the back</param>
        public static RectI Under(Desktop.PointI p, List<RectI> windows, RectI display)
        {
            foreach (RectI w in windows)
            {
                if (p.X < w.Left || p.X >= w.Right || p.Y < w.Top || p.Y >= w.Bottom) continue;
                RectI seen = Common(w, display);
                if (seen.Width > 0 && seen.Height > 0) return seen;
            }
            return display;
        }

        /// <summary>
        /// Something like a game: it covers its display and has no title bar. A maximized window on a display without a taskbar
        /// covers it as well, but nobody would call that a full screen.
        /// </summary>
        public static bool IsFullScreen(RectI window, RectI display, bool hasTitleBar)
        {
            return !hasTitleBar && display.Width > 0 && window.Left <= display.Left && window.Top <= display.Top && window.Right >= display.Right && window.Bottom >= display.Bottom;
        }

        /// <summary>Empty if they have nothing in common.</summary>
        public static RectI Common(RectI a, RectI b)
        {
            RectI r = new RectI(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));
            return r.Width > 0 && r.Height > 0 ? r : new RectI();
        }

        /// <summary>The part of a picture that shows this area, in pixels of the picture. Displays are shot in their own size, so that is mostly the same.</summary>
        public static RectI InPicture(RectI area, Shot shot)
        {
            double x = shot.Width / (double)Math.Max(shot.Bounds.Width, 1), y = shot.Height / (double)Math.Max(shot.Bounds.Height, 1);
            RectI whole = new RectI(0, 0, shot.Width, shot.Height);
            return Common(new RectI((int)Math.Round((area.Left - shot.Bounds.Left) * x), (int)Math.Round((area.Top - shot.Bounds.Top) * y),
                (int)Math.Round((area.Right - shot.Bounds.Left) * x), (int)Math.Round((area.Bottom - shot.Bounds.Top) * y)), whole);
        }
    }
}
