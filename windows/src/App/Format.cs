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

        /// <summary>How long something will still take: "birkaç saniye", "35 sn", "2 dk 10 sn", "1 sa 5 dk"</summary>
        public static string Roughly(double seconds)
        {
            if (!(seconds >= 5)) return Text.Get("birkaç saniye");
            int total = Whole(Math.Round(seconds)), h = total / 3600, m = total % 3600 / 60, s = total % 60;
            if (total < 60) return Text.Format("%lld sn", total);
            if (h > 0) return Text.Format("%lld sa %lld dk", h, m);
            return s == 0 ? Text.Format("%lld dk", m) : Text.Format("%lld dk %lld sn", m, s);
        }

        /// <summary>What is kept of a game: "Son 30 sn", "Son 2 dk"</summary>
        public static string Last(double seconds)
        {
            return Text.Format("Son %@", Roughly(seconds));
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

        // ------------------------------------------------------------------ In the editor

        static string Number(double value, string format)
        {
            return value.ToString(format, Text.Culture);
        }

        static string Comma { get { return Text.Culture.NumberFormat.NumberDecimalSeparator; } }

        /// <summary>Whole tenths of a second, rounded down like a clock.</summary>
        static int Tenths(double seconds)
        {
            return seconds >= 0 ? (int)Math.Min(seconds * 10 + 1e-6, 3599999) : 0;
        }

        /// <summary>Where the playhead is: "00:12,3", "1:02:45,0"</summary>
        public static string Timecode(double seconds)
        {
            int tenths = Tenths(seconds);
            return Clock(tenths / 10) + Comma + tenths % 10;
        }

        /// <summary>A length: "4,2 sn", "1:05,3"</summary>
        public static string Length(double seconds)
        {
            if (!(seconds >= 59.95)) return Seconds(seconds, 1);
            int tenths = Tenths(seconds), whole = tenths / 10;
            if (whole >= 3600) return Clock(whole);
            return whole / 60 + ":" + (whole % 60).ToString("00") + Comma + tenths % 10;
        }

        /// <summary>"4,2 sn"</summary>
        public static string Seconds(double seconds, int digits)
        {
            return Text.Format("%@ sn", Number(seconds > 0 ? seconds : 0, "0." + new string('0', digits)));
        }

        /// <summary>"1,5×"</summary>
        public static string Factor(double value)
        {
            return Number(value, "0.##") + "×";
        }

        /// <summary>"16 px"</summary>
        public static string Pixels(double value)
        {
            return Number(value, "0.#") + " px";
        }

        /// <summary>"0,03 $", "12,50 $"; what is less than a cent is said to be that. It is never torn apart at the end of a line.</summary>
        public static string Dollars(double value)
        {
            return (value > 0 && value < 0.00995 ? Text.Get("1 sentten az") : Text.Format("%@ $", Number(Math.Max(0, value), "0.00"))).Replace(' ', '\u00A0');
        }

        /// <summary>The size of a file, with three digits: "850 KB", "46,6 MB", "1,25 GB"</summary>
        public static string FileSize(double bytes)
        {
            string[] units = { "KB", "MB", "GB", "TB" };
            double value = Math.Max(0, bytes) / 1000;
            int unit = 0;
            while (value >= 999.5 && unit < units.Length - 1)
            {
                value /= 1000;
                unit++;
            }
            return Number(value, unit == 0 || value >= 99.95 ? "0" : value >= 9.995 ? "0.#" : "0.##") + " " + units[unit];
        }

        /// <summary>As one says it: "Bugün 14:32", "Dün 22:10", "18 Ara 21:00", "18 Ara 2025"</summary>
        public static string When(Timestamp t)
        {
            DateTime local = t.Local, today = DateTime.Today;
            string time = local.ToString("t", Text.Culture);
            if (local.Date == today) return Text.Format("Bugün %@", time);
            if (local.Date == today.AddDays(-1)) return Text.Format("Dün %@", time);
            if (local.Year == today.Year) return local.ToString(Text.IsTurkish ? "d MMM" : "MMM d", Text.Culture) + " " + time;
            return local.ToString(Text.IsTurkish ? "d MMM yyyy" : "MMM d, yyyy", Text.Culture);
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
