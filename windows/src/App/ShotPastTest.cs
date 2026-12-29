using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>The seconds before a screenshot: where it lies in them, which picture belongs to which moment, and when they go.</summary>
    static partial class ShotTest
    {
        static void CheckPast()
        {
            CheckPlaces();
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-past-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("KADRAJ_SHOTS", folder);
            try
            {
                CheckTidying(folder);
                // Once, on one of GitHub's machines, nothing moved on the screen any more for seven seconds.
                int round = 1;
                while (!CheckFilm(folder) && round++ < 3) Console.WriteLine("  yeniden");
                Check(round <= 3, "pencere film boyunca yürüdü");
                CheckBroken(folder);
            }
            finally
            {
                Environment.SetEnvironmentVariable("KADRAJ_SHOTS", null);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static bool Is(Area a, double left, double top, double right, double bottom)
        {
            return Math.Abs(a.Left - left) < 1e-9 && Math.Abs(a.Top - top) < 1e-9 && Math.Abs(a.Right - right) < 1e-9 && Math.Abs(a.Bottom - bottom) < 1e-9;
        }

        static void CheckPlaces()
        {
            Console.WriteLine("Filmdeki yeri");
            PastFilm film = new PastFilm { Width = 1920, Height = 1080, Bounds = new RectI(-1920, 0, 0, 1080), Content = Area.Unit };
            Check(Is(film.PlaceOf(new RectI(-1920, 0, 0, 1080)), 0, 0, 1, 1) && Is(film.PlaceOf(new RectI(-960, 540, 0, 1080)), 0.5, 0.5, 1, 1), "bütün ekran ve bir köşesi");
            Check(film.PlaceOf(new RectI(-100, 100, 50, 300)).IsEmpty && film.PlaceOf(new RectI(0, 0, 1920, 1080)).IsEmpty && film.PlaceOf(new RectI()).IsEmpty, "ekrandan taşanın ya da başka ekranın filmi olmaz");
            film.Width = 1280;
            film.Height = 720;
            Check(Is(film.PlaceOf(new RectI(-960, 540, 0, 1080)), 0.5, 0.5, 1, 1), "küçültülerek kaydedilen ekran");
            film = new PastFilm { Width = 640, Height = 360, Bounds = new RectI(100, 100, 301, 301), Content = new Area(0.21875, 0, 0.78125, 1) };
            Check(Is(film.PlaceOf(film.Bounds), 0.21875, 0, 0.78125, 1), "kayıt sürerken biçimi değişen pencere");
            film.Bounds = new RectI(100, 100, 501, 301);
            Check(film.PlaceOf(film.Bounds).IsEmpty, "biçimi o anda değişmiş olan pencerenin filmi olmaz");
        }

        // ------------------------------------------------------------------ What goes, and when

        static void Pretend(string folder, string name, double days, int size, bool hasShot = true)
        {
            string film = Path.Combine(ShotPast.Folder, name + ".mp4");
            Directory.CreateDirectory(ShotPast.Folder);
            File.WriteAllBytes(film, new byte[size]);
            File.SetLastWriteTimeUtc(film, DateTime.UtcNow.AddDays(-days));
            File.WriteAllText(Path.ChangeExtension(film, ".json"), "{}");
            if (hasShot) File.WriteAllBytes(Path.Combine(folder, name + ".png"), new byte[1]);
        }

        static string Films
        {
            get { return string.Join(" ", Directory.GetFiles(ShotPast.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)); }
        }

        static void CheckTidying(string folder)
        {
            Console.WriteLine("Filmler ne zaman gidiyor");
            Check(ShotPast.Folder.StartsWith(folder, StringComparison.Ordinal), "denemenin kendi klasörü");
            ShotPast.Tidy(true);
            Check(!Directory.Exists(ShotPast.Folder), "hiç film yoksa klasörü de yok");
            Directory.CreateDirectory(folder);
            Pretend(folder, "a", 0, 100);
            Pretend(folder, "b", 6.9, 100);
            Pretend(folder, "c", 7.1, 100);
            Pretend(folder, "d", 1, 100, false);
            File.WriteAllText(Path.Combine(ShotPast.Folder, "e.json"), "{}");
            File.WriteAllText(Path.Combine(ShotPast.Folder, "f.tmp"), "");
            ShotPast.Tidy();
            Check(Films == "a.json a.mp4 b.json b.mp4 f.tmp", "bir haftadan eski olan ve resmi silinen gidiyor: " + Films);
            ShotPast.Tidy(true);
            Check(Films == "a.json a.mp4 b.json b.mp4", "yarım kalan, Kadraj açılınca gidiyor: " + Films);
            Pretend(folder, "g", 2, 100);
            ShotPast.Tidy(false, 250);
            Check(Films == "a.json a.mp4 g.json g.mp4", "yer dolunca en eskisi gidiyor: " + Films);
            using (File.Open(Path.Combine(ShotPast.Folder, "g.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ShotPast.Tidy(false, 150);
                Check(File.Exists(Path.Combine(ShotPast.Folder, "g.mp4")), "açık olan silinemiyor, sorun da çıkmıyor");
            }
            ShotPast.Tidy(false, 150);
            Check(Films == "a.json a.mp4", "sonraki seferde gidiyor: " + Films);
            File.Delete(Path.Combine(folder, "a.png"));
            ShotPast.Forget(Path.Combine(folder, "a.png"));
            Check(Films == "", "resmi Kadraj'da silinenin filmi hemen gidiyor");
        }

        // ------------------------------------------------------------------ The film

        /// <summary>How much later than a moment a picture of the window was drawn, in milliseconds; negative: before it.</summary>
        internal static int Lateness(Shot shot, TestWindow window, long moment)
        {
            return (short)(Bars(shot) - (int)((moment - window.Origin) / 10000) & 0xFFFF);
        }

        /// <summary>Whether that is what was seen at the moment. GitHub's machines draw everything themselves, sometimes only five pictures in a second.</summary>
        /// <param name="widest">The longest time between two pictures of the film, in seconds: the nearest picture may be half of it too late.</param>
        internal static bool IsThen(int lateness, double widest = 0)
        {
            return lateness > (IsOnGitHub ? -300 : -130) && lateness < Math.Max(60, widest * 500 + 30);
        }

        /// <summary>A window that shows the time is recorded as a game is, only its last seconds. A screenshot later each moment is looked for.</summary>
        /// <returns>false = the window itself stood still, which says nothing about Kadraj</returns>
        static bool CheckFilm(string folder)
        {
            Console.WriteLine("Geçmişteki kareler");
            Directory.CreateDirectory(folder);
            TestWindow window = TestWindow.Open(0, false, !IsOnGitHub);
            RecordingSession session = null;
            try
            {
                CaptureSource source = CaptureSource.Window(window.Window);
                session = new RecordingSession(Guid.NewGuid(), new RecordingOptions { Source = source, SystemAudio = false, Game = true, Replay = 15 }, null, null);
                Check(session.SavePast(Path.Combine(ShotPast.Folder, "x.tmp"), ShotPast.Wanted, 0) == null, "daha başlamadan geçmiş yok");
                session.Begin();
                window.LongestPause();
                Thread.Sleep(1700);
                if (!Look(session, window, source, folder, "kısa", new RectI())) return false;
                Thread.Sleep(5200);
                if (!Look(session, window, source, folder, "uzun", new RectI())) return false;
                // A part of it, as somebody chooses one on the desktop
                Look(session, window, source, folder, "alan", new RectI(160, 90, 480, 270));
                CheckHurriedClip(session, Path.Combine(folder, "clip"));
            }
            finally
            {
                RecordingSession.DiskDelay = 0;
                if (session != null) session.Discard();
                window.End();
            }
            Check(session.SavePast(Path.Combine(ShotPast.Folder, "x.tmp"), ShotPast.Wanted, 0) == null && !File.Exists(Path.Combine(ShotPast.Folder, "x.tmp")), "bitince de yok");
            return true;
        }

        /// <summary>Windows shuts down while a clip waits for the disk: it is completed first, and is found again the next time.</summary>
        static void CheckHurriedClip(RecordingSession session, string folder)
        {
            Directory.CreateDirectory(folder);
            RecordingSession.DiskDelay = 800;
            session.Hold();
            long until = session.Clock.Position(RecordingClock.Now);
            Task<RecordingClip> saving = Task.Run(delegate { return session.SaveLast(Guid.NewGuid(), folder, until, Timestamp.Now); });
            Thread.Sleep(300);
            session.Discard();
            string problem = "";
            RecordingClip clip = null;
            try
            {
                clip = saving.Result;
            }
            catch (AggregateException e)
            {
                problem = e.InnerException.Message;
            }
            Check(clip != null && new FileInfo(Path.Combine(folder, RecordingFolder.ScreenFile)).Length > 10000 && clip.Project.Duration > 3, "bilgisayar kapanırken kaydedilen klip tamamlanıyor: "
                + (clip != null ? clip.Project.Duration.ToString("0.0") + " sn" : problem));
            if (clip != null) clip.Close(true);
        }

        /// <summary>
        /// The film shows other moments than it should. Whose fault is it? Another capture, which has nothing to do with the recording,
        /// looks at the window: if that sees an old picture as well, or the window has not drawn anything, it was not the recording.
        /// </summary>
        static bool StoodStill(TestWindow window, CaptureSource source, string name)
        {
            long pause = window.LongestPause();
            List<int> late = new List<int>();
            for (int i = 0; i < 2; i++)
                using (ShotCamera camera = new ShotCamera())
                {
                    long now = RecordingClock.Now;
                    late.Add(Lateness(camera.Take(new List<CaptureSource> { source })[0], window, now));
                    Thread.Sleep(100);
                }
            bool stood = IsOnGitHub && (pause > 1000 || late.All(l => l < -1000));
            Console.WriteLine("         " + name + ": pencerenin en uzun duraklaması " + pause + " ms, ayrı bir yakalamanın gördüğü (ms) " + string.Join(" ", late) + (stood ? ": pencere durmuş" : ": pencere yürüyordu"));
            return stood;
        }

        /// <summary>Whatever happens to the file: there is a picture, or words for the user.</summary>
        static void CheckBroken(string folder)
        {
            Console.WriteLine("Bozuk filmler");
            byte[] film = File.ReadAllBytes(Path.Combine(ShotPast.Folder, "uzun.mp4"));
            string note = File.ReadAllText(Path.Combine(ShotPast.Folder, "uzun.json"));
            Random random = new Random(4);
            Break(folder, note, "boş", new byte[0]);
            Break(folder, note, "yazı", System.Text.Encoding.UTF8.GetBytes(note));
            Break(folder, note, "yalnızca başı", film.Take(film.Length / 40).ToArray());
            Break(folder, note, "yarısı", film.Take(film.Length / 2).ToArray());
            Break(folder, note, "sonu yok", film.Take(film.Length - 300).ToArray());
            byte[] zeros = (byte[])film.Clone(), noise = (byte[])film.Clone();
            Array.Clear(zeros, 0, 64);
            Break(folder, note, "başı silinmiş", zeros);
            for (int i = film.Length / 3; i < film.Length * 2 / 3; i++) noise[i] = (byte)random.Next(256);
            Break(folder, note, "ortası karışmış", noise);
        }

        static void Break(string folder, string note, string name, byte[] film)
        {
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), new byte[1]);
            File.WriteAllText(Path.Combine(ShotPast.Folder, name + ".json"), note);
            File.WriteAllBytes(Path.Combine(ShotPast.Folder, name + ".mp4"), film);
            Shot shot = new Shot { Width = 640, Height = 360, Pixels = new byte[640 * 360 * 4] };
            using (ShotPast past = ShotPast.Of(name, shot))
            {
                int slots = 0;
                List<string> all = new List<string>(), wrong = new List<string>();
                Action[] ways = { delegate { past.At(0.9); }, delegate { past.Scan(12, 64, 36, delegate { slots++; }); }, delegate { past.At(0.1); }, delegate { past.At(3); } };
                foreach (Action way in ways)
                    try
                    {
                        way();
                        all.Add("var");
                    }
                    catch (UserException)
                    {
                        all.Add("yok");
                    }
                    catch (Exception e)
                    {
                        wrong.Add(e.GetType().Name + " 0x" + e.HResult.ToString("X8") + " " + e.Message.Trim());
                    }
                Check(wrong.Count == 0, name + ": resim " + string.Join(" ", all) + ", " + slots + " küçük resim " + string.Join("; ", wrong));
            }
        }

        /// <param name="part">Of the window; empty = all of it</param>
        /// <returns>false = the window stood still</returns>
        static bool Look(RecordingSession session, TestWindow window, CaptureSource source, string folder, string name, RectI part)
        {
            long pressed = RecordingClock.Now, until = session.Clock.Position(pressed);
            Stopwatch saving = Stopwatch.StartNew();
            session.Hold();
            PastFilm film = session.SavePast(Path.Combine(ShotPast.Folder, name + ".tmp"), ShotPast.Wanted, until);
            session.LetGo();
            saving.Stop();
            Shot whole = new Shot { Width = 640, Height = 360, Pixels = new byte[640 * 360 * 4], Source = source, Bounds = film.Bounds }, shot = part.Width > 0 ? whole.Part(part) : whole;
            string path = Path.Combine(folder, name + ".png");
            File.WriteAllBytes(path, new byte[1]);
            double length = until / (double)RecordingClock.Second;
            Check(film.Length <= length + 0.01 && film.Length > Math.Min(ShotPast.Wanted, length) - 0.05,
                name + ": " + film.Length.ToString("0.00") + " sn, " + new FileInfo(film.Path).Length / 1000 + " KB, " + saving.ElapsedMilliseconds + " ms");
            ShotPast.Settle(Task.FromResult(film), shot, path).Wait();
            Check(ShotPast.Of(name, new Shot { Width = shot.Width + 1, Height = shot.Height }) == null, name + ": başka boydaki bir resme uymuyor");
            using (ShotPast past = ShotPast.Of(name, shot))
            {
                if (past == null)
                {
                    Check(false, name + ": film bulunamadı");
                    return true;
                }
                int slots = 0;
                bool isRight = true;
                Stopwatch scanning = Stopwatch.StartNew();
                past.Scan(12, 64, 36, delegate(int i, BitmapSource b)
                {
                    slots++;
                    isRight &= b.PixelWidth == 64 && b.PixelHeight == 36 && b.IsFrozen;
                });
                scanning.Stop();
                double[] stops = past.Stops;
                double widest = Enumerable.Range(1, stops.Length - 1).Max(i => stops[i - 1] - stops[i]);
                Check(slots == 12 && isRight && stops[stops.Length - 1] == 0 && Math.Abs(stops[0] - film.Length) < 0.001 && Enumerable.Range(1, stops.Length - 1).All(i => stops[i] < stops[i - 1]),
                    name + ": " + (stops.Length - 1) + " kare, en geniş ara " + (widest * 1000).ToString("0") + " ms, gözden geçirmesi " + scanning.ElapsedMilliseconds + " ms");
                double most = ReplayTest.LongestClip(stops.Select(b => film.Length - b), ShotPast.Wanted + 1.05);
                Check(film.Length < most, name + ": gereğinden uzun değil, " + film.Length.ToString("0.00") + " sn, en çok " + most.ToString("0.00"));
                Check(past.IndexOf(film.Length + 1) == 0 && past.IndexOf(0) == stops.Length - 1 && past.IndexOf(stops[3] + 0.0001) == 3, name + ": en yakın kare");

                // There and back, and each of them twice: the same moment is the same picture.
                List<int> late = new List<int>();
                double[] backs = { stops[stops.Length - 2], 0.4, 1.3, stops[0], 0.9, stops[stops.Length / 2] };
                Stopwatch going = Stopwatch.StartNew();
                List<bool> right = new List<bool>();
                foreach (double back in backs.Where(b => b <= film.Length))
                {
                    Shot then = past.At(back);
                    if (then.Width != shot.Width || then.Height != shot.Height) isRight = false;
                    if (part.Width == 0)
                    {
                        late.Add(Lateness(then, window, pressed - (long)(back * RecordingClock.Second)));
                        // Before the first one there is no other that could be nearer.
                        right.Add(IsThen(late.Last(), back == stops[0] ? 2 * widest : widest));
                    }
                    isRight &= Different(past.At(back), 0, 0, then, new RectI(0, 0, then.Width, then.Height)) == 0;
                }
                long each = going.ElapsedMilliseconds / (2 * late.Count + 1);
                if (!right.All(r => r) && StoodStill(window, source, name))
                {
                    Console.WriteLine("         " + name + ": o andaki resim, sapması (ms) " + string.Join(" ", late));
                    return false;
                }
                if (part.Width == 0) Check(isRight && right.All(r => r), name + ": o andaki resim, sapması (ms) " + string.Join(" ", late) + "; biri " + each + " ms");
                else
                {
                    // The same film as if all of it had been taken
                    File.WriteAllBytes(Path.Combine(folder, "hepsi.png"), new byte[1]);
                    File.Copy(Path.Combine(ShotPast.Folder, name + ".mp4"), film.Path);
                    ShotPast.Settle(Task.FromResult(film), whole, Path.Combine(folder, "hepsi.png")).Wait();
                    using (ShotPast all = ShotPast.Of("hepsi", whole))
                    {
                        Shot then = past.At(1.3), wholeThen = all.At(1.3);
                        int wrong = Different(wholeThen, part.Left, part.Top, then, new RectI(0, 0, then.Width, then.Height));
                        Check(isRight && wrong == 0 && then.Bounds.Left == film.Bounds.Left + part.Left, name + ": seçilen alan, bütün resimdeki yeriyle piksel piksel aynı, farklı " + wrong);
                    }
                }
                window.LongestPause();
                return true;
            }
        }
    }
}
