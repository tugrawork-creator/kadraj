using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>What is private in films that are there already (FilmSearch). Everything in them is made up.</summary>
    static partial class ShieldTest
    {
        /// <param name="folder">Where the film stays; null: nowhere. Others that lie there are judged as well: the same one, compressed by somebody else.</param>
        static void CheckFilm(string folder = null)
        {
            Console.WriteLine("Hazır bir videoda özel bilgiler");
            string place = folder ?? Path.Combine(Path.GetTempPath(), "kadraj-film-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(place);
            try
            {
                string path = Path.Combine(place, "film.mp4");
                ReadingStream film = MakeFilm(path);
                foreach (string each in Directory.GetFiles(place, "*.mp4"))
                {
                    if (each != path) Console.WriteLine("  " + Path.GetFileName(each));
                    JudgeFilm(film, each, FilmLength);
                }
            }
            finally
            {
                if (folder == null) Directory.Delete(place, true);
            }
        }

        const double FilmLength = 12;

        /// <summary>Pages with made-up private texts: they rest, are scrolled, come and go. MTA thread</summary>
        static ReadingStream MakeFilm(string path)
        {
            Page long1 = new Page(Lines(144, 4, "E-posta:|deniz.kaya@example.com", 13, "Telefon:|0591 555 01 47", 22, "Akşam|Gölgeköy|meydanında buluşuyoruz", 40, "IBAN:|TR33 0006 1005 1978 6457 8413 26", 47, "Giriş yapan:|mehmet_oz41@gmail.com",
                58, "Stream key:|" + Made("live_384920175_", 30), 71, "WhatsApp|+90 592 555 01 83", 90, "Kart:|5555 5555 5555 4444", 103, "Kimden:|elif.novak@example.org", 118, "IP adresi:|203.0.113.77:25565"), 2600, Color.FromRgb(0x20, 0x21, 0x24), Colors.White);
            Page dark = new Page(Lines(36, 6, "Hesap|zeynep.demir@example.org", 17, "Tel|0593 555 01 12", 25, "IBAN|DE89 3704 0044 0532 0130 00"), 656, Color.FromRgb(0xDB, 0xDE, 0xE1), Color.FromRgb(0x31, 0x33, 0x38));
            const double scrolls = 1.6, stops = 2.4, turns = 3.4, back = 4.6;
            ReadingStream film = new ReadingStream { Never = "Gölgeköy", NeverFrom = -1 };
            using (Gpu gpu = new Gpu())
                film.Write(gpu, path, FilmLength, delegate(double t)
                {
                    if (t >= turns && t < back) return new Screen { Page = dark };
                    double way = Math.Max(0, Math.Min(1, (t - scrolls) / (stops - scrolls)));
                    if (t >= back) return new Screen { Page = long1, Offset = 180, HasFilm = true };
                    return new Screen { Page = long1, Offset = (int)(900 * way * way * (3 - 2 * way)) };
                });
            return film;
        }

        /// <summary>For the tests of the windows: the film, and how often something private could be read in it.</summary>
        internal static Func<List<HiddenPlace>, int> WriteFilm(string path)
        {
            ReadingStream film = MakeFilm(path);
            return delegate(List<HiddenPlace> hidden)
            {
                film.Hidden = hidden;
                int all, harmless, closed;
                List<string> open = new List<string>();
                film.JudgeRecording(out all, out harmless, out closed, open);
                // The name of the village is only private for those who have said so.
                return open.Count(o => o.IndexOf(film.Never, StringComparison.Ordinal) < 0);
            };
        }

        static void JudgeFilm(ReadingStream film, string path, double length)
        {
            Stopwatch time = Stopwatch.StartNew();
            double told = 0;
            bool wentBack = false;
            film.Hidden = FilmSearch.Find(path, length, 1, new[] { film.Never }, delegate(double share)
            {
                if (share < told) wentBack = true;
                told = share;
            }, () => false);
            double took = time.Elapsed.TotalSeconds;
            int all, harmless, closed;
            List<string> open = new List<string>();
            film.JudgeRecording(out all, out harmless, out closed, open);
            foreach (string o in open.Take(12)) Console.WriteLine("      açık: " + o);
            Check(all > 1000 && open.Count == 0, Say("özel yazılar {0} kez geçti, {1} kez açık; {2} kapak ({3} tanesi okunamayan yer)", all, open.Count, film.Hidden.Count, film.Hidden.Count(h => h.Kind == HiddenKind.Unread)));
            Check(closed <= 0.05 * harmless, Say("dururken zararsız yazıların %{0:0.0} kadarı kapalı", 100.0 * closed / Math.Max(1, harmless)));
            Check(!wentBack && told == 1, Say("{0:0} saniyelik video {1:0.0} saniyede arandı", length, took));
        }
    }
}
