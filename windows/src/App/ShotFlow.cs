using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Shots;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>A display that does not exist, with a desktop that nobody has.</summary>
        static Shot Pretended(RectI bounds, Color from, Color to, params DesktopNow.Window[] windows)
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawRectangle(new LinearGradientBrush(from, to, 45), null, new Rect(0, 0, bounds.Width, bounds.Height));
                foreach (DesktopNow.Window w in windows.Reverse())
                {
                    RectI b = ShotRules.Common(w.Bounds, bounds);
                    if (b.Width == 0) continue;
                    Rect r = new Rect(b.Left - bounds.Left, b.Top - bounds.Top, b.Width, b.Height);
                    d.DrawRectangle(new SolidColorBrush(Color.FromRgb(246, 247, 251)), null, r);
                    d.DrawRectangle(new SolidColorBrush(Color.FromRgb(222, 226, 236)), null, new Rect(r.X, r.Y, r.Width, 40));
                    for (int i = 0; i < (r.Height - 100) / 34; i++)
                        d.DrawRectangle(new SolidColorBrush(Color.FromRgb(196, 202, 216)), null, new Rect(r.X + 32, r.Y + 72 + i * 34, (r.Width - 64) * (0.55 + 0.4 * ((i * 7) % 5) / 5.0), 12));
                }
            }
            RenderTargetBitmap b2 = new RenderTargetBitmap(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32);
            b2.Render(v);
            byte[] pixels = new byte[bounds.Width * bounds.Height * 4];
            b2.CopyPixels(pixels, bounds.Width * 4, 0);
            return new Shot { Pixels = pixels, Width = bounds.Width, Height = bounds.Height, Bounds = bounds, Source = new CaptureSource { Title = "Yapma", Device = "", Bounds = bounds } };
        }

        static string[] ShotFiles { get { return Directory.Exists(ShotStore.Folder) ? Directory.GetFiles(ShotStore.Folder) : new string[0]; } }

        /// <summary>
        /// "--ui-screenshot": screenshots from the shortcut to the file, on a made-up desktop with two displays. The desktop, the clipboard
        /// and the pictures of the user stay as they are.
        /// </summary>
        public static int ScreenshotFlow(string output)
        {
            Start(output);
            Dialog.Robot = (title, buttons) => 0;
            HotKeys.ShotName = "Ctrl+Alt+F";
            Check(ShotStore.Folder.StartsWith(folder, StringComparison.OrdinalIgnoreCase), "denemenin kendi klasörü");
            foreach (string f in ShotFiles) File.Delete(f);

            DesktopNow.Window front = new DesktopNow.Window { Bounds = new RectI(500, 240, 1500, 940), Program = "Not Defteri" },
                behind = new DesktopNow.Window { Bounds = new RectI(300, 120, 1700, 1000), Program = "Tarayıcı" },
                left = new DesktopNow.Window { Bounds = new RectI(-1200, 100, -200, 700), Program = "Sohbet" };
            RectI first = new RectI(0, 0, 1920, 1080), second = new RectI(-1280, 0, 0, 720);
            Shot one = Pretended(first, Color.FromRgb(38, 27, 92), Color.FromRgb(168, 58, 128), front, behind), two = Pretended(second, Color.FromRgb(14, 58, 92), Color.FromRgb(30, 140, 130), left);
            DesktopNow now = new DesktopNow
            {
                Displays = new List<CaptureSource> { one.Source, two.Source }, Windows = new List<DesktopNow.Window> { front, behind, left }, Pointer = new Desktop.PointI(1000, 600)
            };
            int looks = 0;
            ShotTaker.RobotLook = delegate { looks++; return now; };
            ShotTaker.RobotCamera = displays => new[] { one, two }.Where(s => displays.Contains(s.Source)).ToList();
            ShotTaker taker = ShotTaker.Shared;
            string saved = null, failed = null;
            taker.Saved += path => saved = path;
            taker.Failed += problem => failed = problem;

            Console.WriteLine("Seçmek");
            ShotPicker picker = OpenPicker(taker);
            if (picker == null) return Finish();
            Check(picker.Windows.Count() == 2 && Same(picker.Area, front.Bounds), "imlecin altındaki pencere aydınlık");
            Wait(200);
            Shoot(picker.Windows.First(), "shot-window");
            Shoot(picker.Windows.Last(), "shot-other-display");
            picker.Move(new Desktop.PointI(350, 200));
            Check(Same(picker.Area, behind.Bounds), "arkadaki pencere, göründüğü yerinden");
            picker.Move(new Desktop.PointI(1850, 1050));
            Check(Same(picker.Area, first), "boş masaüstünde bütün ekran");
            Wait(50);
            Shoot(picker.Windows.First(), "shot-display");
            picker.Move(new Desktop.PointI(-600, 300));
            Check(Same(picker.Area, left.Bounds), "öbür ekrandaki pencere");

            // An area: from right to left, and beyond the edge of its display.
            picker.Press(new Desktop.PointI(640, 420));
            picker.Move(new Desktop.PointI(641, 421));
            Check(Same(picker.Area, front.Bounds), "elin titremesi alan sayılmıyor");
            picker.Move(new Desktop.PointI(240, 180));
            Check(Same(picker.Area, new RectI(240, 180, 641, 421)), "ters yöne çekilen alan: " + picker.Area.Width + "x" + picker.Area.Height);
            Wait(50);
            Shoot(picker.Windows.First(), "shot-area");
            picker.Move(new Desktop.PointI(-400, 180));
            Check(Same(picker.Area, new RectI(0, 180, 641, 421)), "alan ekranın kenarında duruyor");
            Ui.Copied = null;
            picker.Release(new Desktop.PointI(240, 180));
            Check(WaitFor(() => saved != null, 10000), "kaydedildi");
            Check(!Application.Current.Windows.OfType<PickerWindow>().Any(), "seçme ekranı kapandı");
            Check(Ui.Copied == "401x241", "panoda: " + Ui.Copied);
            CheckPicture(saved, one, new RectI(240, 180, 641, 421));

            Console.WriteLine("Kart");
            ShotCardWindow card = Open<ShotCardWindow>();
            Check(card != null, "kart göründü");
            if (card == null) return Finish();
            Wait(300);
            Shoot(card, "shot-card", 2);
            Check(Says(card, Text.Get("Panoya kopyalandı")) && Has(card, "Klasörde Göster") && Has(card, "Düzenle"), "ne olduğu yazıyor");
            Press(Button(card, "Düzenle"));
            ShotWindow editor = Open<ShotWindow>();
            Check(editor != null && editor.IsVisible && editor.Title == Path.GetFileNameWithoutExtension(saved) && Open<ShotCardWindow>() == null, "Düzenle: penceresi açıldı, kart gitti");
            if (editor != null)
            {
                Check(editor.Model.Shot.Width == 401 && editor.Model.Shot.Height == 241, "içinde o resim var");
                editor.Close();
            }
            File.Delete(saved);
            saved = null;
            picker = OpenPicker(taker);
            picker.Press(new Desktop.PointI(1000, 600));
            picker.Release(new Desktop.PointI(1000, 600));
            card = WaitFor(() => saved != null && Open<ShotCardWindow>() != null, 10000) ? Open<ShotCardWindow>() : null;
            if (card == null) return Finish();
            Press(Button(card, "Geri Dönüşüm Kutusu'na taşı"));
            Check(!File.Exists(saved) && Open<ShotCardWindow>() == null, "silindi, kart kapandı");

            Console.WriteLine("Pencere, ekran, vazgeçmek");
            saved = null;
            picker = OpenPicker(taker);
            picker.Press(new Desktop.PointI(1000, 600));
            picker.Release(new Desktop.PointI(1001, 600));
            Check(WaitFor(() => saved != null, 10000) && Path.GetFileName(saved).StartsWith("Not Defteri 20"), "tıklanan pencere, programın adıyla: " + Path.GetFileName(saved));
            CheckPicture(saved, one, front.Bounds);
            string former = saved;
            saved = null;
            picker = OpenPicker(taker);
            picker.Move(new Desktop.PointI(-1250, 20));
            taker.Press();
            Check(WaitFor(() => saved != null, 10000) && saved != former, "kısayola ikinci kez basınca imlecin olduğu ekran: " + Path.GetFileName(saved));
            CheckPicture(saved, two, second);
            Check(Application.Current.Windows.OfType<ShotCardWindow>().Count() == 1, "tek kart duruyor");
            int files = ShotFiles.Length;
            Ui.Copied = saved = null;
            picker = OpenPicker(taker);
            picker.Press(new Desktop.PointI(100, 100));
            picker.Drop();
            Check(!picker.Choice.IsCompleted, "yarım kalan çizim bir şey seçmiyor");
            taker.Abandon();
            Check(picker.Choice.IsCompleted, "başka bir iş başlayınca kapanıyor");
            Wait(300);
            Check(saved == null && Ui.Copied == null && failed == null && ShotFiles.Length == files && !Application.Current.Windows.OfType<PickerWindow>().Any(), "vazgeçince geride bir şey kalmıyor");

            Console.WriteLine("Oyunda");
            now.Game = new DesktopNow.Window { Bounds = second, Program = "Yapma: Oyun?" };
            now.GameDisplay = two.Source;
            taker.Press();
            taker.Press();          // twice to be sure
            Check(WaitFor(() => saved != null, 10000) && !Application.Current.Windows.OfType<PickerWindow>().Any(), "sormadan alındı: " + Path.GetFileName(saved));
            Check(Path.GetFileName(saved).StartsWith("Yapma- Oyun- 20"), "adında oyun var");
            CheckPicture(saved, two, second);
            ShotSignWindow sign = Open<ShotSignWindow>();
            Check(sign != null && Says(sign, Text.Get("Görüntü panoda")) && !sign.IsHitTestVisible, "yalnızca küçük bir işaret");
            Wait(200);
            if (sign != null) Shoot(sign, "shot-sign", 2);
            Check(ShotFiles.Length == files + 1, "iki basış tek resim");
            Check(WaitFor(() => Open<ShotSignWindow>() == null, 4000), "işaret kendiliğinden gitti");

            Console.WriteLine("Kadraj'ın düğmesinden");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(300);
            Shoot(library, "shot-library");
            ContextMenu menu = library.BuildMenu(library);
            Shoot(Laid(menu), "shot-menu");
            Check(Item(menu, Text.Get("Ekran Görüntüsü Al")).InputGestureText == "Ctrl+Alt+F", "menüde kısayoluyla");
            saved = null;
            // In a narrow window, as a small display makes it, this button is not there.
            Sized(library, 1080, 720);
            Press(Button(library, "Ekran görüntüsü al"));
            Check(!library.IsVisible, "kütüphane yoldan çekildi");
            Check(WaitFor(() => Application.Current.Windows.OfType<PickerWindow>().Any(), 5000), "oyun açıkken de soruyor");
            // The picker does so itself, if it is in front. In a test it never is.
            taker.Picker.ComeBack();
            Check(library.IsVisible, "kütüphane geri geldi");
            taker.Press();
            Func<string> chosen = () => All<ShotTile>(library).Where(t => t.IsVisible && t.IsSelected).Select(t => t.File.Path).FirstOrDefault();
            Check(WaitFor(() => saved != null && chosen() == saved, 5000), "yeni görüntü kütüphanede seçili: " + (chosen() == null ? "yok" : Path.GetFileName(chosen())));
            Press(Button(library, "Kayıtlar"));
            Press(Button(library, "Ekran görüntüsü al"));
            Check(WaitFor(() => taker.Picker != null, 5000), "yeniden soruyor");
            taker.Picker.Cancel();
            Check(WaitFor(() => library.IsVisible, 5000), "vazgeçince de geri geldi");
            Wait(200);
            saved = null;
            taker.Press();
            Check(WaitFor(() => saved != null, 5000), "sonra kısayolla");
            Wait(500);
            Check(chosen() == null, "kısayolla alınan sayfayı çevirmiyor");

            Console.WriteLine("Bellek");
            now.Game = null;
            now.GameDisplay = null;
            Wait(3000);
            long before = OwnMemory, most = 0;
            for (int i = 0; i < 8; i++)
            {
                saved = null;
                taker.Press();
                WaitFor(() => taker.Picker != null, 5000);
                taker.Press();
                WaitFor(() => saved != null, 5000);
                most = Math.Max(most, OwnMemory);
            }
            Wait(3000);
            Console.WriteLine("         önce " + (before >> 20) + " MB, en çok " + (most >> 20) + " MB, 3 sn sonra " + (OwnMemory >> 20) + " MB");

            CheckShotWindow();
            CheckMoments(taker, now, new[] { one, two });
            ShotTaker.RobotCamera = displays => new[] { one, two }.Where(s => displays.Contains(s.Source)).ToList();

            Console.WriteLine("Olmayınca");
            now.Game = null;
            now.GameDisplay = null;
            // A file stands where the folder should be.
            string blocked = Path.Combine(folder, "engel");
            File.WriteAllText(blocked, "");
            string place = Environment.GetEnvironmentVariable("KADRAJ_SHOTS");
            Environment.SetEnvironmentVariable("KADRAJ_SHOTS", blocked);
            Ui.Copied = saved = null;
            picker = OpenPicker(taker);
            picker.TakeDisplay();
            Check(WaitFor(() => Ui.Copied != null, 10000), "kaydedilemese de panoda");
            Wait(300);
            card = Open<ShotCardWindow>();
            string lost = Text.Get("Ekran görüntüsü kaydedilemedi.");
            TextBlock why = card == null ? null : All<TextBlock>(card).FirstOrDefault(t => t.ToolTip is string && ((string)t.ToolTip).StartsWith(lost));
            Check(card != null && saved == null && Says(card, Text.Get("Kopyalandı, ama kaydedilemedi")) && Says(card, Text.Get("Ctrl+V ile yapıştır")) && !Has(card, "Klasörde Göster") && Has(card, "Düzenle"), "yarısının eksik olduğu ilk bakışta görülüyor");
            Check(why != null && why.Text.Length > 10 && !why.Text.StartsWith(lost) && !why.Text.Contains(":\\"), "nedeni yazıyor, uzun yol yalnızca ipucunda: " + (why == null ? "yok" : why.Text));
            Check(ShotCardWindow.Reason("x 'C:\\Users\\O'Brien\\a b\\c.png' y", "z") == "x 'c.png' y" && ShotCardWindow.Reason("'C:\\a\\b' > \"D:\\c\\d\"", "z") == "'b' > \"d\"" && ShotCardWindow.Reason("\\\\ev\\k\\r.png", "z") == "r.png"
                && ShotCardWindow.Reason("z 'C:\\a\\Kadraj\\0f8fad5bd9cb469fa16570867728950e.tmp' x", "z") == "'Kadraj' x" && ShotCardWindow.Reason("z", "z") == "z" && ShotCardWindow.Reason("z C:\\ dolu", "z") == "C:\\ dolu", "yoldan yalnızca ad kalıyor");
            if (card != null) Shoot(card, "shot-card-problem", 2);
            Environment.SetEnvironmentVariable("KADRAJ_SHOTS", place);
            ShotTaker.RobotCamera = delegate { throw new UserException("Yapma sorun"); };
            taker.Press();
            Check(WaitFor(() => failed != null, 5000) && failed == "Yapma sorun", "ekran alınamazsa söyleniyor");
            ShotTaker.RobotLook = null;
            ShotTaker.RobotCamera = null;
            library.Close();
            return Finish();
        }

        static long OwnMemory
        {
            get { using (System.Diagnostics.Process p = System.Diagnostics.Process.GetCurrentProcess()) return p.PrivateMemorySize64; }
        }

        static ShotPicker OpenPicker(ShotTaker taker)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            taker.Press();
            bool isThere = WaitFor(() => taker.Picker != null && taker.Picker.Windows.All(x => x.IsVisible), 10000);
            Check(isThere, "seçme ekranı açıldı, " + w.ElapsedMilliseconds + " ms");
            return taker.Picker;
        }

        static bool Same(RectI a, RectI b)
        {
            return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
        }

        /// <summary>The file shows exactly this part of the display, pixel for pixel.</summary>
        static void CheckPicture(string path, Shot display, RectI area)
        {
            if (path == null) return;
            BitmapSource b = Kadraj.Rendering.Pictures.Open(path, 10000);
            Shot part = display.Part(ShotRules.InPicture(area, display));
            bool isSame = b != null && b.PixelWidth == part.Width && b.PixelHeight == part.Height;
            if (isSame)
            {
                byte[] pixels = new byte[part.Pixels.Length];
                b.CopyPixels(pixels, part.Width * 4, 0);
                for (int i = 0; i < pixels.Length && isSame; i++) isSame = pixels[i] == part.Pixels[i];
            }
            Check(isSame, "dosyada tam o kısım var: " + (b == null ? "yok" : b.PixelWidth + "x" + b.PixelHeight));
        }
    }
}
