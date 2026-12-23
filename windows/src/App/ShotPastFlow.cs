using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shots;
using Keys = System.Windows.Input.Key;

namespace Kadraj.App
{
    static partial class UiTest
    {
        const int GameWidth = 1280, GameHeight = 720, GameFps = 30, GameFrames = 156;

        /// <summary>A picture of a game that nobody has: somebody jumps over a wall, and for one second it says that the round is won.</summary>
        static byte[] GamePicture(int n)
        {
            double t = n / (double)GameFps, x = 90 + t * 210, jump = Math.Max(0, 1 - Math.Pow((t - 3.2) / 0.9, 2));
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(26, 22, 64), Color.FromRgb(214, 92, 98), 90), null, new Rect(0, 0, GameWidth, GameHeight));
                d.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 206, 128)), null, new Point(980 - t * 12, 250), 74, 74);
                for (int i = 0; i < 9; i++)
                {
                    double hill = i * 210 - t * 60 % 210 - 100;
                    d.DrawGeometry(new SolidColorBrush(Color.FromRgb(58, 38, 84)), null, Geometry.Parse(string.Format(System.Globalization.CultureInfo.InvariantCulture, "M {0:0.0},560 l 130,-190 130,190 z", hill)));
                }
                d.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 16, 34)), null, new Rect(0, 560, GameWidth, 160));
                d.DrawRectangle(new SolidColorBrush(Color.FromRgb(120, 86, 200)), null, new Rect(742, 470, 44, 90));
                d.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(120, 230, 190)), null, new Rect(x - 24, 482 - jump * 190, 48, 78), 14, 14);
                d.DrawEllipse(Brushes.White, null, new Point(x + 9, 508 - jump * 190), 7, 7);
                FormattedText score = Write((1200 + n * 25).ToString(), 34);
                d.DrawText(score, new Point(GameWidth - 36 - score.Width, 26));
                if (t >= 3.6 && t < 4.6)
                {
                    FormattedText won = Write("KAZANDIN!", 112);
                    d.DrawText(won, new Point((GameWidth - won.Width) / 2, 150));
                }
            }
            RenderTargetBitmap b = new RenderTargetBitmap(GameWidth, GameHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            byte[] pixels = new byte[GameWidth * GameHeight * 4];
            b.CopyPixels(pixels, GameWidth * 4, 0);
            return pixels;
        }

        static FormattedText Write(string text, double size)
        {
            return new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
                size, Brushes.White, null, TextFormattingMode.Ideal, 1);
        }

        static Shot GameShot(int n, RectI bounds)
        {
            return new Shot { Pixels = GamePicture(n), Width = GameWidth, Height = GameHeight, Bounds = bounds, Source = new CaptureSource { Title = "Yapma", Device = "", Bounds = bounds } };
        }

        /// <summary>Which picture of the game this is, of those around the expected one: whichever it differs from least</summary>
        /// <param name="left">Where it lies in the picture of the game</param>
        static int GamePictureIn(Shot shown, int expected, int left = 0, int top = 0)
        {
            int best = -1;
            long least = long.MaxValue;
            for (int n = Math.Max(0, expected - 3); n <= Math.Min(GameFrames, expected + 3); n++)
            {
                byte[] game = GamePicture(n);
                long all = 0;
                for (int y = 0; y < shown.Height; y += 2)
                    for (int x = 0; x < shown.Width; x += 2)
                    {
                        int i = (y * shown.Width + x) * 4, k = ((y + top) * GameWidth + x + left) * 4;
                        int d = Math.Abs(shown.Pixels[i] - game[k]) + Math.Abs(shown.Pixels[i + 1] - game[k + 1]) + Math.Abs(shown.Pixels[i + 2] - game[k + 2]);
                        if (d > 24) all += d;       // what the film made of it is less
                    }
                if (all >= least) continue;
                least = all;
                best = n;
            }
            return best;
        }

        static string[] PastFiles { get { return Directory.Exists(ShotPast.Folder) ? Directory.GetFiles(ShotPast.Folder).Select(Path.GetFileName).OrderBy(f => f).ToArray() : new string[0]; } }

        /// <summary>Pressed too late: the seconds before a screenshot, from the shortcut to the picture that was meant.</summary>
        static void CheckMoments(ShotTaker taker, DesktopNow now, Shot[] displays)
        {
            Console.WriteLine("Geç basınca");
            foreach (string f in ShotFiles) File.Delete(f);
            RectI place = displays[1].Bounds;
            Shot last = GameShot(GameFrames, place);
            string film = Path.Combine(folder, "oyun.mp4");
            System.Diagnostics.Stopwatch writing = System.Diagnostics.Stopwatch.StartNew();
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu()) SampleTools.WriteFilm(gpu, film, GameWidth, GameHeight, GameFrames / (double)GameFps, GamePicture, t => 0);
            }).Wait();
            Console.WriteLine("         yapma film " + writing.ElapsedMilliseconds + " ms");
            Shot[] seen = { displays[0], last };
            last.Source = displays[1].Source;
            ShotTaker.RobotCamera = wanted => seen.Where(s => wanted.Contains(s.Source)).ToList();
            ShotPast.Robot = moment => Task.Run(delegate
            {
                string own = Path.Combine(ShotPast.Folder, Guid.NewGuid().ToString("N") + ".tmp");
                Directory.CreateDirectory(ShotPast.Folder);
                File.Copy(film, own);
                return new PastFilm { Path = own, Length = GameFrames / (double)GameFps, Width = GameWidth, Height = GameHeight, Bounds = place, Content = Area.Unit };
            });
            string saved = null;
            Action<string> note = path => saved = path;
            taker.Saved += note;
            try
            {
                // On the desktop: the film goes if nothing is chosen, or something that is not on it.
                OpenPicker(taker);
                taker.Abandon();
                Check(WaitFor(() => PastFiles.Length == 0 && taker.Picker == null, 5000), "vazgeçince filmi de gidiyor");
                ShotPicker picker = OpenPicker(taker);
                picker.Move(new Desktop.PointI(1850, 1050));
                picker.TakeDisplay();
                Check(WaitFor(() => saved != null && PastFiles.Length == 0, 5000), "başka ekranın görüntüsüne oyunun filmi eklenmiyor");

                // In a game, and later from the library
                now.Game = new DesktopNow.Window { Bounds = place, Program = "Yapma Oyun" };
                now.GameDisplay = displays[1].Source;
                saved = null;
                taker.Press();
                Check(WaitFor(() => saved != null && PastFiles.Length == 2 && !PastFiles.Any(f => f.EndsWith(".tmp")), 5000), "oyunda: görüntünün yanında filmi: " + string.Join(", ", PastFiles));
                KadrajApp.OpenShot(saved);
                WaitFor(() => Open<ShotWindow>() != null, 10000);
                CheckStrip(Open<ShotWindow>(), last);

                // A part of the desktop, from the card
                now.Game = null;
                now.GameDisplay = null;
                saved = null;
                picker = OpenPicker(taker);
                picker.Press(new Desktop.PointI(place.Left + 300, place.Top + 100));
                picker.Move(new Desktop.PointI(place.Left + 1100, place.Top + 600));
                picker.Release(new Desktop.PointI(place.Left + 1100, place.Top + 600));
                WaitFor(() => saved != null && Open<ShotCardWindow>() != null, 10000);
                Press(Button(Open<ShotCardWindow>(), "Düzenle"));
                Check(WaitFor(() => Open<ShotWindow>() != null, 5000) && Open<ShotWindow>().Moments != null, "karttan açılınca da şerit orada");
                CheckPartOfPast(Open<ShotWindow>());
                int films = PastFiles.Length;
                saved = null;
                picker = OpenPicker(taker);
                picker.Move(new Desktop.PointI(place.Left + 20, place.Top + 20));
                picker.TakeDisplay();
                Check(WaitFor(() => saved != null && PastFiles.Length == films + 2, 5000), "yeni bir film daha");
                Press(Button(Open<ShotCardWindow>(), "Geri Dönüşüm Kutusu'na taşı"));
                Check(PastFiles.Length == films, "görüntü silinince filmi de gidiyor");
            }
            finally
            {
                ShotPast.Robot = null;
                taker.Saved -= note;
            }
        }

        /// <summary>
        /// The same without anything made up: the last seconds of a window that shows the time are being kept, and somebody takes
        /// its screenshot. This looks at the real desktop, so it is only done on GitHub's machines.
        /// </summary>
        static void CheckRealPast(TestWindow window)
        {
            Console.WriteLine("Saklarken ekran görüntüsü");
            if (!ShotTest.IsOnGitHub)
            {
                Console.WriteLine("         yalnızca GitHub'da");
                return;
            }
            RectI place;
            Desktop.VisibleBounds(window.Window, out place);
            Desktop.PointI middle = new Desktop.PointI((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2);
            ShotTaker taker = ShotTaker.Shared;
            string saved = null;
            Action<string> note = path => saved = path;
            taker.Saved += note;
            ShotTaker.RobotLook = delegate
            {
                DesktopNow now = DesktopNow.Look();
                now.Game = null;
                now.GameDisplay = null;
                return now;
            };
            ShotWindow drawing = null;
            try
            {
                long pressed = RecordingClock.Now;
                ShotPicker picker = OpenPicker(taker);
                if (picker == null) return;
                picker.Move(middle);
                Check(Same(picker.Area, place), "saklanan pencere seçili: " + picker.Area.Width + "x" + picker.Area.Height);
                picker.Press(middle);
                picker.Release(middle);
                Check(WaitFor(() => saved != null && Open<ShotCardWindow>() != null, 10000), "alındı");
                if (saved == null) return;
                Press(Button(Open<ShotCardWindow>(), "Düzenle"));
                WaitFor(() => Open<ShotWindow>() != null, 10000);
                drawing = Open<ShotWindow>();
                Check(drawing != null && drawing.IsVisible, "saklarken üstüne çizilebiliyor");
                Check(drawing != null && drawing.Moments != null, "saklanan saniyeler de yanında");
                if (drawing == null || drawing.Moments == null) return;
                ShotModel model = drawing.Model;
                Check(WaitFor(() => model.Before.Stops != null, 20000) && model.Before.Length > ShotPast.Wanted - 0.05, model.Before.Length.ToString("0.00") + " sn");
                List<int> late = new List<int>();
                foreach (double back in new[] { 0.3, 1, 2.2, 4.5 })
                {
                    model.GoBack(back);
                    WaitFor(() => model.ShownBack == back, 5000);
                    late.Add(ShotTest.Lateness(model.Shot, window, pressed - (long)(back * RecordingClock.Second)));
                }
                Check(late.All(l => ShotTest.IsThen(l)), "her biri o anın karesi, sapması (ms) " + string.Join(" ", late) + "; görüntünün kendisi basıştan " + ShotTest.Lateness(model.Taken, window, pressed) + " ms sonrası");
                Wait(300);
                Shoot(drawing, "shot-real-past");
            }
            finally
            {
                if (drawing != null)
                {
                    drawing.Model.Keep(drawing.Model.Edit);
                    drawing.Close();
                }
                ShotTaker.RobotLook = null;
                taker.Saved -= note;
            }
        }

        static void CheckStrip(ShotWindow window, Shot last)
        {
            ShotModel model = window.Model;
            ShotStage stage = window.Stage;
            Check(window.Moments != null && model.Edit.Back == 0 && Says(window, Text.Get("Geç mi bastın?")), "altında film şeridi var, ne işe yaradığı yazıyor");
            if (window.Moments == null) return;
            ShotMoments.Strip strip = window.Moments.Film;
            Check(WaitFor(() => strip.Count == ShotMoments.Strip.Slots && model.Before.Stops != null, 20000) && model.Before.Stops.Length == GameFrames + 1, "şerit doldu: " + strip.Count + " küçük resim, " + (model.Before.Stops.Length - 1) + " kare");
            Wait(200);
            Shoot(window, "shot-past-taken");
            Check(Differing(model.Shot, OpenShotFile(ShotFiles.First(f => Path.GetFileNameWithoutExtension(f) == window.Title))) == 0 && !model.HasNews, "ekran görüntüsünün kendisi, değişiklik yok");

            // An arrow is there already. Then back to the moment that was meant.
            Drag(stage, 300, 420, 520, 260);
            ShotMark arrow = model.Selected;
            strip.Press(strip.PlaceOf(0.3));
            strip.Move(strip.PlaceOf(0.8));
            strip.Move(strip.PlaceOf(1.1));
            strip.Release();
            Check(IsNear(model.Edit.Back, 1.1, 0.02) && WaitFor(() => model.ShownBack == model.Edit.Back, 5000), "sürükleyince geri gidiyor: " + model.Edit.Back.ToString("0.000") + " sn önce");
            int wanted = GameFrames - (int)Math.Round(model.Edit.Back * GameFps);
            Check(GamePictureIn(model.Shot, wanted) == wanted, "o anın karesi: " + GamePictureIn(model.Shot, wanted) + ", beklenen " + wanted);
            Check(model.Edit.Marks.Count == 1 && model.Edit.Marks[0].Id == arrow.Id && Says(window, Text.Format("%@ sn önce", model.Edit.Back.ToString("0.00", Text.Culture))), "ok yerinde duruyor, şeritte ne kadar önce olduğu yazıyor");
            Wait(100);
            Shoot(window, "shot-past-back");
            Sized(window, 1000, 560);
            Shoot(window, "shot-past-back-small");
            Check(Button(window, "Önceki kare (←)").IsVisible && window.Moments.Film.ActualWidth >= 200, "küçük pencerede de şerit " + window.Moments.Film.ActualWidth.ToString("0") + " genişliğinde");
            Sized(window, 1720, 1000);
            Shoot(window, "shot-past-back-large");
            Sized(window, 1240, 800);
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.Back == 0 && model.Edit.Marks.Count == 1 && WaitFor(() => model.ShownBack == 0, 5000) && Differing(model.Shot, last) == 0, "bütün sürükleyiş tek adım: geri alınca çekildiği an");
            window.React(Keys.Y, ModifierKeys.Control);
            Check(IsNear(model.Edit.Back, 1.1, 0.02), "ve yineleniyor");

            // From picture to picture. While something is selected the arrows move that.
            double at = model.Edit.Back;
            window.React(Keys.Escape, ModifierKeys.None);
            Check(model.Selected == null, "seçim bırakıldı");
            window.React(Keys.Left, ModifierKeys.None);
            Check(IsNear(model.Edit.Back, at + 1.0 / GameFps, 0.002), "← bir kare önce");
            window.React(Keys.Right, ModifierKeys.Shift);
            Check(IsNear(model.Edit.Back, at - 9.0 / GameFps, 0.002), "Shift+→ on kare sonra");
            Check(!window.React(Keys.Up, ModifierKeys.None), "↑ bir şey yapmıyor");
            window.React(Keys.Home, ModifierKeys.None);
            Check(IsNear(model.Edit.Back, model.Before.Length, 0.001) && WaitFor(() => model.ShownBack == model.Edit.Back, 5000) && GamePictureIn(model.Shot, 0) == 0, "Home: en baştaki kare");
            Check(!Button(window, "Önceki kare (←)").IsEnabled && Button(window, "Sonraki kare (→)").IsEnabled, "daha öncesi yok");
            window.React(Keys.End, ModifierKeys.None);
            Check(model.Edit.Back == 0 && !Button(window, "Sonraki kare (→)").IsEnabled && Says(window, Text.Get("Çekildiği an")), "End: çekildiği an");
            Press(Button(window, "Önceki kare (←)"));
            Check(IsNear(model.Edit.Back, 1.0 / GameFps, 0.002), "düğmesi de bir kare");
            strip.Press(strip.ActualWidth - 4);
            strip.Release();
            Check(model.Edit.Back == 0, "şeridin sonuna tıklayınca çekildiği an");

            // What is copied and saved is the picture of that moment, at once as well.
            strip.Press(strip.PlaceOf(1.1));
            strip.Release();
            window.Save();
            WaitFor(() => !window.IsWorking, 10000);
            Shot file = OpenShotFile(window.File);
            Shot plain = Task.Run(() => stage.Under(model.Edit.Back)).Result;
            int other = Differing(file, plain);
            Check(GamePictureIn(plain, wanted) == wanted && other > 500 && other < 20000, "hemen kaydedilen de o anın karesi, üstünde yalnızca ok: " + other + " piksel başka");
            Ui.Copied = null;
            window.Copy();
            Check(WaitFor(() => Ui.Copied != null, 10000) && Ui.Copied == GameWidth + "x" + GameHeight, "panoya da: " + Ui.Copied);

            // Its own picture as the background follows
            Press(Button(window.Beside, "Bulanık"));
            Check(WaitFor(() => stage.IsPainted, 5000), "arka plan o andan");
            strip.Press(strip.PlaceOf(2.4));
            strip.Release();
            WaitFor(() => model.ShownBack == model.Edit.Back, 5000);
            Wait(700);
            Shoot(window, "shot-past-background");
            Shot finished = Task.Run(() => stage.Painter.Finish(model.Shot, model.Edit)).Result;
            window.Save();
            WaitFor(() => !window.IsWorking, 10000);
            other = Differing(OpenShotFile(window.File), finished);
            Check(other > 100 && other < 30000, "başka bir ana geçince arka plan da onunla değişiyor: " + other + " piksel (ok) başka");
            Press(Button(window.Beside, "Yok"));

            // Cropped, and then another moment: the same part of it
            window.React(Keys.D5, ModifierKeys.None);
            Drag(stage, 200, 100, 1000, 600);
            window.React(Keys.Enter, ModifierKeys.None);
            strip.Press(strip.PlaceOf(1.1));
            strip.Release();
            window.Save();
            WaitFor(() => !window.IsWorking, 10000);
            file = OpenShotFile(window.File);
            RectI part = model.Edit.PartOf(GameWidth, GameHeight);
            Check(file.Width == part.Width && file.Height == part.Height && file.Width == 800 && GamePictureIn(file, wanted, part.Left, part.Top) == wanted, "kırpılan parça, o andan: " + file.Width + "x" + file.Height);
            window.React(Keys.Z, ModifierKeys.Control);
            window.React(Keys.Z, ModifierKeys.Control);

            // How much memory going back and forth takes, and how fast it follows
            long before = OwnMemory, most = 0;
            System.Diagnostics.Stopwatch going = System.Diagnostics.Stopwatch.StartNew();
            int shown = 0;
            Shot former = model.Shot;
            Action count = delegate
            {
                if (model.Shot == former) return;
                former = model.Shot;
                shown++;
            };
            model.Changed += count;
            strip.Press(strip.PlaceOf(0));
            for (int i = 0; i < 120; i++)
            {
                strip.Move(strip.PlaceOf(i / 119.0 * 5));
                Wait(16);
                if (i % 20 == 19) most = Math.Max(most, OwnMemory);     // takes much longer than what is measured
            }
            strip.Release();
            WaitFor(() => model.ShownBack == model.Edit.Back, 5000);
            model.Changed -= count;
            Check(shown > 20, "çekerken " + shown + " kare göründü, " + going.ElapsedMilliseconds + " ms içinde");
            Wait(3000);
            Console.WriteLine("         bellek: önce " + (before >> 20) + " MB, en çok " + (most >> 20) + " MB, 3 sn sonra " + (OwnMemory >> 20) + " MB");

            // It is not locked any more once the window is closed.
            model.Keep(model.Edit);
            window.Close();
            Wait(3000);
            Console.WriteLine("         bellek: kapandıktan 3 sn sonra " + (OwnMemory >> 20) + " MB");
            string its = Path.Combine(ShotPast.Folder, window.Title + ".mp4");
            Check(WaitFor(() => IsFree(its), 5000), "pencere kapanınca film serbest");

            // A film that is broken: it is said once, and the screenshot is there.
            byte[] whole = File.ReadAllBytes(its);
            File.WriteAllBytes(its, whole.Take(whole.Length / 40).ToArray());
            List<string> asked = new List<string>();
            Func<string, string[], int> robot = Dialog.Robot;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title);
                return 0;
            };
            KadrajApp.OpenShot(ShotFiles.First(f => Path.GetFileNameWithoutExtension(f) == window.Title));
            WaitFor(() => Open<ShotWindow>() != null, 10000);
            window = Open<ShotWindow>();
            Wait(500);
            Check(window.Moments != null && asked.Count == 0, "filmi bozuk: açılırken soru yok");
            window.Moments.Film.Press(window.Moments.Film.PlaceOf(2));
            window.Moments.Film.Release();
            Check(WaitFor(() => asked.Count > 0, 5000) && asked[0] == Text.Get("Geçmişteki kare açılamadı") && WaitFor(() => window.Model.Edit.Back == 0 && window.Model.ShownBack == 0, 5000), "istenince söyleniyor, ekran görüntüsü duruyor");
            Wait(300);
            Check(asked.Count == 1, "bir kez");
            Dialog.Robot = robot;
            window.Model.Keep(window.Model.Edit);
            window.Close();
            Check(WaitFor(() => Open<ShotWindow>() == null && IsFree(its), 5000), "bozuk film de serbest");
            File.WriteAllBytes(its, whole);
        }

        /// <summary>Nobody has the file open.</summary>
        static bool IsFree(string path)
        {
            try
            {
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        static void CheckPartOfPast(ShotWindow window)
        {
            ShotModel model = window.Model;
            ShotMoments.Strip strip = window.Moments.Film;
            WaitFor(() => model.Before.Stops != null, 20000);
            strip.Press(strip.PlaceOf(1.1));
            strip.Release();
            WaitFor(() => model.ShownBack == model.Edit.Back, 5000);
            int wanted = GameFrames - (int)Math.Round(model.Edit.Back * GameFps);
            Check(model.Shot.Width == 801 && model.Shot.Height == 501 && GamePictureIn(model.Shot, wanted, 300, 100) == wanted, "seçilen alanın o andaki hâli: " + model.Shot.Width + "x" + model.Shot.Height);
            Wait(300);
            Shoot(window, "shot-past-part");
            model.Keep(model.Edit);
            window.Close();
            WaitFor(() => Open<ShotWindow>() == null, 5000);
        }
    }
}
