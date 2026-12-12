using System;
using System.Globalization;
using Kadraj.Models;

namespace Kadraj.App
{
    /// <summary>Times, sizes and dates as people read them.</summary>
    static class Format
    {
        /// <summary>"03:07" or "1:02:45"</summary>
        public static string Clock(double seconds)
        {
            int total = Whole(seconds), h = total / 3600, m = total % 3600 / 60, s = total % 60;
            return h > 0 ? h + ":" + m.ToString("00") + ":" + s.ToString("00") : m.ToString("00") + ":" + s.ToString("00");
        }

        /// <summary>"45 saniye", "12 dakika 31 saniye" or "1 saat 4 dakika"</summary>
        public static string Words(double seconds)
        {
            int total = Whole(seconds), h = total / 3600, m = total % 3600 / 60, s = total % 60;
            if (h > 0) return m > 0 ? Text.Format("%lld saat %lld dakika", h, m) : Text.Format("%lld saat", h);
            if (m > 0) return s > 0 ? Text.Format("%lld dakika %lld saniye", m, s) : Text.Format("%lld dakika", m);
            return Text.Format("%lld saniye", Math.Max(s, 1));
        }

        static int Whole(double seconds)
        {
            return seconds >= 0 ? (int)Math.Min(seconds, 359999) : 0;
        }

        /// <summary>"34 MB", "1,2 GB"</summary>
        public static string Bytes(long bytes)
        {
            string[] units = { "KB", "MB", "GB", "TB" };
            double value = bytes / 1000.0;
            int unit = 0;
            while (value >= 999.5 && unit < units.Length - 1)
            {
                value /= 1000;
                unit++;
            }
            return value.ToString(unit >= 2 && value < 99.95 ? "0.#" : "0", Text.Culture) + " " + units[unit];
        }

        /// <summary>"12 Ara 2026 19:46"</summary>
        public static string Date(Timestamp t)
        {
            CultureInfo c = Text.Culture;
            DateTime local = t.Local;
            return local.ToString(Text.IsTurkish ? "d MMM yyyy" : "MMM d, yyyy", c) + " " + local.ToString("t", c);
        }
    }
}
