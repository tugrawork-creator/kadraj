using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

/// <summary>
/// Uses the finished Kadraj.exe as somebody would who sits in front of it: with the real mouse and the real keyboard,
/// recording the whole screen. Installs it first, and removes it in the end. Knows nothing about the inside of the
/// program but the files it leaves behind. An older version shows whether it makes room for the new one.
///
/// It takes over mouse and keyboard, so it only runs on GitHub's machines, where nobody works.
///
///     tests\desktop-test.cmd <folder for pictures> <an older Kadraj.exe>
/// </summary>
static class DesktopTest
{
    const string Red = "Kırmızı", Green = "Yeşil", Blue = "Mavi";

    const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Kadraj";

    static readonly string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Kadraj\Kadraj.exe");
    static readonly string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Kadraj.lnk");

    static string exe, download, older, pictures, library, settings, screenshots;
    static int problems, pictureNumber;
    static Process kadraj;
    static readonly Stopwatch clock = Stopwatch.StartNew();

    static double Now { get { return clock.Elapsed.TotalSeconds; } }

    [STAThread]
    static int Main(string[] a)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true")
        {
            Console.WriteLine("This test takes over the mouse and the keyboard. It only runs on GitHub's machines (CI=true).");
            return 2;
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        exe = download = Path.GetFullPath(a[0]);
        pictures = Path.GetFullPath(a[1]);
        older = Path.GetFullPath(a[2]);
        Directory.CreateDirectory(pictures);
        string work = Path.Combine(Path.GetTempPath(), "kadraj-desktop-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        library = Path.Combine(work, "Kadraj");
        settings = Path.Combine(work, "settings.json");
        Directory.CreateDirectory(work);
        screenshots = Path.Combine(work, "Resimler");
        Environment.SetEnvironmentVariable("KADRAJ_SHOTS", screenshots);
        Environment.SetEnvironmentVariable("KADRAJ_LIBRARY", library);
        Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", settings);
        Environment.SetEnvironmentVariable("KADRAJ_LANGUAGE", "tr");
        try
        {
            Portable();
            Install();
            Everything(work);
            Update();
            CheckLog(work);
            Remove();
        }
        catch (Exception e)
        {
            problems++;
            Console.WriteLine(e);
            Shot("olmadi");
            Tree();
        }
        if (kadraj != null && !kadraj.HasExited) kadraj.Kill();
        CheckLog(work);
        Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
        return problems == 0 ? 0 : 1;
    }

    /// <summary>Kadraj notes unexpected errors there.</summary>
    static void CheckLog(string work)
    {
        string log = Path.Combine(work, "log.txt");
        if (!File.Exists(log)) return;
        problems++;
        Console.WriteLine("Hata kaydı:");
        Console.WriteLine(File.ReadAllText(log));
    }

    // ------------------------------------------------------------------ Setup

    static string VersionOf(string file)
    {
        return FileVersionInfo.GetVersionInfo(file).FileVersion;
    }

    /// <summary>The older one is used without being installed and waits beside the clock while the new file is opened.</summary>
    static void Portable()
    {
        Console.WriteLine("Ekran " + Screen.PrimaryScreen.Bounds.Width + "×" + Screen.PrimaryScreen.Bounds.Height);
        Console.WriteLine("Kurmadan kullanılan " + VersionOf(older) + " açıkken " + VersionOf(exe));
        Process old = kadraj = Process.Start(older);
        Answer("Kadraj kurulsun mu?", "Kurmadan Kullan", "kurmadan");
        AutomationElement window = Window("Kadraj", 20);
        Check(window != null, "eskisi açık");
        Focus(window);
        Keys(Alt, 0x73);        // Alt+F4
        Check(Until(delegate { return Window("Kadraj", 0) == null; }, 5) && !old.HasExited, "eskisi saatin yanında bekliyor");
        kadraj = Process.Start(exe);
        Check(old.WaitForExit(15000) && old.ExitCode == 0, "eskisi kapandı");
        Check(Window("Kadraj", 20) != null, "sormadan yenisi açıldı");
        Leave();
        File.Delete(settings);      // the next one shall ask again
    }

    static void Install()
    {
        Console.WriteLine("Kurulum");
        kadraj = Process.Start(exe);
        Answer("Kadraj kurulsun mu?", "Kur", "kurulum");
        Check(kadraj.WaitForExit(15000) && kadraj.ExitCode == 0, "indirilen dosyanın işi bitti");
        TakeInstalled();
        Check(Window("Kadraj", 20) != null, "kurulu olan açıldı");
        Check(File.Exists(shortcut), "başlat menüsünde");
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppsKey))
            Check(key != null && (string)key.GetValue("DisplayName") == "Kadraj", "uygulama listesinde, sürüm " + (key == null ? "?" : key.GetValue("DisplayVersion")));
        Leave();
        // From here on the installed one, which must not ask anything.
        exe = installed;
    }

    /// <summary>The older one is installed and open while the new file is opened.</summary>
    static void Update()
    {
        Console.WriteLine("Güncelleme");
        File.Copy(older, installed, true);
        Process old = kadraj = Process.Start(installed);
        Check(Window("Kadraj", 20) != null, "eskisi açık");
        kadraj = Process.Start(download);
        Answer("Kadraj güncellensin mi?", "Güncelle", "guncelleme-sorusu");
        Check(old.WaitForExit(15000) && old.ExitCode == 0, "eskisi kapandı");
        Check(kadraj.WaitForExit(15000) && kadraj.ExitCode == 0, "indirilen dosyanın işi bitti");
        Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(download)), "yenisi kuruldu");
        TakeInstalled();
        Check(Window("Kadraj", 20) != null, "yenisi açıldı");
        Thread.Sleep(800);
        Shot("guncellendi");
    }

    /// <summary>With the command that Windows' list of apps has, while Kadraj is open.</summary>
    static void Remove()
    {
        Console.WriteLine("Kaldırma");
        string command;
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppsKey)) command = (string)key.GetValue("UninstallString");
        Check(command == "\"" + installed + "\" --uninstall", "komut: " + command);
        Process old = kadraj;
        kadraj = Process.Start(installed, "--uninstall");
        Answer("Kadraj kaldırılsın mı?", "Kadraj'ı Kaldır", "kaldirma");
        Check(old.WaitForExit(15000) && old.ExitCode == 0, "açık olan kapandı");
        Check(kadraj.WaitForExit(15000) && kadraj.ExitCode == 0, "kaldırıldı");
        Check(!Directory.Exists(Path.GetDirectoryName(installed)) && !File.Exists(shortcut) && !File.Exists(settings), "program, kısayol ve ayarlar gitti");
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppsKey)) Check(key == null, "uygulama listesinden çıktı");
        Check(Recordings().Count > 0, "kayıtlar duruyor: " + Recordings().Count);
    }

    static void Answer(string question, string button, string picture)
    {
        AutomationElement dialog = Window(question, 20);
        Check(dialog != null, question);
        if (dialog == null) throw new InvalidOperationException("Soru gelmedi: " + question);
        Thread.Sleep(500);
        Shot(picture);
        Click(Find(dialog, button, 3));
    }

    /// <summary>The installed one that another has started.</summary>
    static void TakeInstalled()
    {
        Process found = null;
        Until(delegate
        {
            foreach (Process p in Process.GetProcessesByName("Kadraj"))
                try
                {
                    if (!p.HasExited && string.Equals(p.MainModule.FileName, installed, StringComparison.OrdinalIgnoreCase)) found = p;
                }
                catch (System.ComponentModel.Win32Exception) { }        // is just beginning or ending
                catch (InvalidOperationException) { }
            return found != null;
        }, 15);
        Check(found != null, "kurulu olan çalışıyor");
        if (found == null) throw new InvalidOperationException("Kurulu Kadraj başlamadı");
        kadraj = found;
        IntPtr handle = found.Handle;       // without it there is no exit code later
    }

    static void Leave()
    {
        Menu(Window("Kadraj", 5), "Kadraj'dan Çık");
        Check(kadraj.WaitForExit(8000) && kadraj.ExitCode == 0, "menüden çıkıldı");
    }

    // ------------------------------------------------------------------ Everyday use

    static void Everything(string work)
    {
        Document document = Document.Open();

        Console.WriteLine("Açılış");
        double before = Now;
        kadraj = Process.Start(exe);
        AutomationElement window = Window("Kadraj", 20);
        Console.WriteLine("  kütüphane " + (Now - before).ToString("0.0") + " sn sonra açıldı");
        Thread.Sleep(1500);
        Shot("kutuphane-bos");
        Process second = Process.Start(exe);
        Check(second.WaitForExit(8000) && second.ExitCode == 0, "ikinci kez başlatılınca yenisi açılmıyor");
        Check(!kadraj.HasExited, "ilki çalışmaya devam ediyor");

        Screenshots(document);
        document.Back();
        Focus(window);

        Console.WriteLine("Kısayolla kayıt paneli");
        Keys(Control, Alt, 'R');
        AutomationElement recorder = Window("Yeni Kayıt", 8);
        Thread.Sleep(1200);
        Shot("kayit-paneli");
        StandIn(recorder, work);
        Console.WriteLine("Kaydı başlatma");
        Click(Find(recorder, "Ayarlar", 3));
        Thread.Sleep(600);
        Click(Find(recorder, "Klavye kısayollarını kaydet", 3));
        Thread.Sleep(300);
        Click(Find(recorder, "Kaydı Başlat", 3));
        AutomationElement stop = FindAnywhere("Durdur", 15);
        Check(stop != null, "kayıt başladı");
        if (stop == null) return;
        Rectangle stopButton = Bounds(stop);

        Console.WriteLine("Kayıt: fare, tıklamalar, kısayollar, yazı, duraklatma");
        document.BringUp();
        Thread.Sleep(700);
        Point start = Cursor.Position;
        Move(document.Place(Red), 0.8);
        double red = Press();
        Thread.Sleep(500);
        Move(document.Place("yazı"), 0.5);
        double text = Press();
        Thread.Sleep(200);
        Type("gizli metin");
        Thread.Sleep(400);
        double shortcut = Now;
        Keys(Control, Shift, 'K');
        Thread.Sleep(700);
        double copy = Now;
        Keys(Control, 'C');
        Thread.Sleep(500);
        Shot("kayit-sirasinda");
        Check(!HasBorder(), "Windows ekranın çevresine sarı çerçeve çizmiyor");
        // A moment worth finding again
        double marked = Now;
        Keys(Control, Alt, 'M');
        Thread.Sleep(500);
        double paused = Now;
        Keys(Control, Alt, 'P');
        Thread.Sleep(600);
        Check(FindAnywhere("Devam Et", 2) != null, "kısayolla duraklatıldı");
        Move(document.Place(Green), 0.4);
        Press();
        Thread.Sleep(500);
        double resumed = Now;
        Keys(Control, Alt, 'P');
        Thread.Sleep(900);
        Check(FindAnywhere("Duraklat", 2) != null, "kısayolla sürdürüldü");
        Move(document.Place(Blue), 0.7);
        double blue = Press();
        Thread.Sleep(900);
        Keys(Control, Alt, 'R');

        Console.WriteLine("Düzenleyici");
        string recording = null;
        Check(Until(delegate { recording = Directory.Exists(library) ? Directory.GetDirectories(library).FirstOrDefault(d => File.Exists(Path.Combine(d, "project.json"))) : null; return recording != null; }, 10), "kayıt kütüphanede");
        if (recording == null) return;
        document.Back();
        Dictionary<string, object> project = Read(recording, "project.json");
        string name = (string)project["name"];
        Console.WriteLine("  " + name + ", " + project["duration"] + " sn");
        AutomationElement editor = Window(name, 12);
        Check(editor != null, "düzenleyici açıldı");
        if (editor == null) return;
        Thread.Sleep(3000);
        Shot("duzenleyici");

        Console.WriteLine("Kaydedilen fare ve klavye");
        Dictionary<string, object> events = Read(recording, "events.json");
        List<Dictionary<string, object>> clicks = List(events, "clicks"), keys = List(events, "keys"), cursor = List(events, "cursor");
        Check(clicks.Count == 3, clicks.Count + " tıklama (üçü beklenir; duraklatılmışkenki sayılmaz)");
        if (clicks.Count == 3)
        {
            double pause = resumed - paused, t0 = Number(clicks[0], "t");
            Near(Number(clicks[1], "t") - t0, text - red, 0.06, "ikinci tıklamanın anı");
            Near(Number(clicks[2], "t") - t0, blue - red - pause, 0.12, "duraklatmadan sonraki tıklamanın anı");
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            Point p = document.Place(Blue);
            Near(Number(clicks[2], "x") * screen.Width, p.X + 0.5, 1.5, "yatay yeri");
            Near(Number(clicks[2], "y") * screen.Height, p.Y + 0.5, 1.5, "dikey yeri");
            string noted = string.Join(" | ", keys.Select(k => string.Join("+", ((System.Collections.ArrayList)k["keys"]).Cast<string>())));
            Check(noted == "Ctrl+Shift+K | Ctrl+C", "kısayollar: " + noted);
            if (keys.Count == 2) Near(Number(keys[0], "t") - t0, shortcut - red, 0.06, "kısayolun anı");
            string everything = File.ReadAllText(Path.Combine(recording, "events.json"));
            Check(everything.IndexOf("gizli", StringComparison.OrdinalIgnoreCase) < 0 && !keys.Any(k => ((System.Collections.ArrayList)k["keys"]).Count < 2), "yazılan metinden iz yok");
            Check(cursor.Count > 60, cursor.Count + " fare konumu");
            object found;
            System.Collections.ArrayList marks = events.TryGetValue("marks", out found) ? found as System.Collections.ArrayList : null;
            Check(marks != null && marks.Count == 1, "kısayolla bir an işaretlendi" + (marks == null ? "" : ": " + marks.Count));
            if (marks != null && marks.Count == 1) Near(Convert.ToDouble(marks[0], System.Globalization.CultureInfo.InvariantCulture) - t0, marked - red, 0.15, "işaretin anı");
            Frames(recording, document, t0, Number(clicks[2], "t"), stopButton, Number(project, "duration"));
            Run("--frame", recording, (Number(keys.Count > 0 ? keys[0] : clicks[0], "t") + 0.4).ToString(System.Globalization.CultureInfo.InvariantCulture), Path.Combine(pictures, "kare-kisayol.png"));
        }

        Console.WriteLine("Düzenleyicide klavye");
        Focus(editor);
        Keys(0x24);             // Home
        Thread.Sleep(300);
        Keys(0x20);
        Check(Until(delegate { return Find(editor, "Duraklat (Boşluk)", 0) != null; }, 3), "boşluk oynatıyor");
        Thread.Sleep(1000);
        Keys(0x20);
        Check(Until(delegate { return Find(editor, "Oynat (Boşluk)", 0) != null; }, 3), "boşluk durduruyor");
        Keys('S');
        Thread.Sleep(300);
        Keys('M');
        Thread.Sleep(600);
        Shot("duzenleyici-maske");
        Keys(Control, 'Z');
        Thread.Sleep(300);
        Keys(Control, 'Y');
        Thread.Sleep(300);

        Console.WriteLine("Dışa aktarma");
        Keys(Control, 'E');
        AutomationElement export = null;
        Check(Until(delegate { export = Find(editor, "Dışa Aktar…", 0); return export != null; }, 4), "sayfa açıldı");
        Thread.Sleep(500);
        Shot("disa-aktar");
        string film = Path.Combine(work, "film.mp4");
        if (export != null)
        {
            Click(export);
            // The first one on a fresh machine takes its time; the field for the name has the keyboard when it is ready.
            Check(Until(delegate { return Focused() == "Edit"; }, 30), "dosya penceresi açıldı");
            Thread.Sleep(700);
            Shot("dosya-penceresi");
            Keys(Control, 'A');
            Type(film);
            Thread.Sleep(300);
            Keys(0x0D);
            AutomationElement done = null;
            Check(Until(delegate { done = Find(editor, "Dışa aktarma tamamlandı", 0); return done != null; }, 60), "dışa aktarma tamamlandı");
            Thread.Sleep(400);
            Shot("disa-aktarildi");
            Check(File.Exists(film) && new FileInfo(film).Length > 50000, "dosya: " + (File.Exists(film) ? new FileInfo(film).Length / 1000 + " KB" : "yok"));
            Click(Find(editor, "Klasörde Göster", 2));
            Thread.Sleep(3000);
            Shot("klasorde");
            CloseFolders();
            Focus(editor);
            Click(Find(editor, "Kapat", 2));
            Thread.Sleep(300);
        }
        Focus(editor);
        Keys(Alt, 0x73);        // Alt+F4
        Check(Until(delegate { return Window(name, 0) == null; }, 8), "düzenleyici kapandı");
        project = Read(recording, "project.json");
        Check(List(project, "clips").Count == 2, "bölme kaydedildi: " + List(project, "clips").Count + " klip");
        Check(List(project, "masks").Count == 1, "maske kaydedildi: " + List(project, "masks").Count);

        Console.WriteLine("Kütüphane");
        Process.Start(exe).WaitForExit(8000);
        window = Window("Kadraj", 8);
        Check(window != null, "ikinci başlatma kütüphaneyi öne getirdi");
        if (window == null) return;
        Focus(window);
        Thread.Sleep(1200);
        Shot("kutuphane");
        // The middle of the card is a button that opens the recording; a click on the name only selects it.
        AutomationElement card = Words(window, name, 3);
        Check(card != null, "kaydın kartı");
        if (card != null)
        {
            Click(card);
            Thread.Sleep(300);
            // What is typed before the field is there is lost.
            Strike(window, 0x71, delegate { return IsWriting("Kaydı Yeniden Adlandır"); });     // F2
            Thread.Sleep(700);
            Shot("yeniden-adlandir");
            Keys(Control, 'A');
            Type("Masaustu denemesi");
            Keys(0x0D);
            Check(Until(delegate { return (string)Read(recording, "project.json")["name"] == "Masaustu denemesi"; }, 4), "F2 ile adlandırıldı");
        }

        Console.WriteLine("Güncelleme denetimi");
        Menu(window, "Güncellemeleri Denetle…");
        Thread.Sleep(4000);
        Shot("guncelleme");
        bool answered = FindAnywhere("Kadraj güncel", 1) != null;
        Check(answered || FindAnywhere("Güncellemeler denetlenemedi", 1) != null, answered ? "Kadraj güncel" : "denetlenemedi (GitHub bu adrese yanıt vermedi)");
        Keys(0x0D);
        Thread.Sleep(500);

        Console.WriteLine("Kayıt sırasında öldürülen Kadraj");
        Keys(Control, Alt, 'R');
        stop = FindAnywhere("Durdur", 15);
        Check(stop != null, "son ayarlarla kayıt başladı");
        Thread.Sleep(3500);
        kadraj.Kill();
        kadraj.WaitForExit();
        kadraj = Process.Start(exe);
        window = Window("Kadraj", 20);
        AutomationElement recover = Find(window, "Kurtar", 15);
        Check(recover != null, "yarım kalan kayıt bulundu");
        Thread.Sleep(800);
        Shot("yarim-kalan");
        if (recover != null)
        {
            List<string> known = Recordings();
            Click(recover);
            Check(Until(delegate { return Recordings().Count == known.Count + 1; }, 20), "yarım kalan kayıt kurtarıldı");
            string rescued = Recordings().Except(known).FirstOrDefault();
            if (rescued != null)
            {
                project = Read(rescued, "project.json");
                Check(Number(project, "duration") > 2.3, "kurtarılan " + Number(project, "duration").ToString("0.00") + " sn (3,5 sn sonra öldürüldü)");
                AutomationElement recovered = Window((string)project["name"], 10);
                Check(recovered != null, "düzenleyicide açıldı");
                Thread.Sleep(2500);
                Shot("kurtarilan");
                if (recovered != null)
                {
                    Focus(recovered);
                    Keys(Alt, 0x73);
                    Check(Until(delegate { return Window((string)project["name"], 0) == null; }, 8), "düzenleyici kapandı");
                }
            }
        }

        Console.WriteLine("Silme ve çıkış");
        window = Window("Kadraj", 5);
        Focus(window);
        card = Words(window, "Masaustu denemesi", 3);
        if (card != null)
        {
            Click(card);
            Thread.Sleep(300);
            AutomationElement delete = null;
            Strike(window, 0x2E, delegate { return (delete = FindAnywhere("Sil", 0)) != null; });       // Delete
            Thread.Sleep(700);
            Shot("sil");
            if (delete != null) Click(delete);
            Check(Until(delegate { return !Directory.Exists(recording); }, 6), "kayıt Geri Dönüşüm Kutusu'nda");
        }
        Focus(window);
        Keys(Alt, 0x73);
        Check(Until(delegate { return Window("Kadraj", 0) == null; }, 5) && !kadraj.HasExited, "pencere kapanınca program arkada kalıyor");
        Thread.Sleep(1500);
        Shot("arkada");
        Process.Start(exe).WaitForExit(8000);
        window = Window("Kadraj", 8);
        Check(window != null, "yeniden açıldı");
        Leave();
        Check(File.Exists(settings), "ayarlar kaydedildi");
        document.End();
    }

    /// <summary>
    /// Somebody in place of the camera, which these machines do not have: chosen on a board above the window, and made of a picture.
    /// The board is there again when Windows has shown a window of its own, and the double click in that one does not close it.
    /// </summary>
    static void StandIn(AutomationElement recorder, string work)
    {
        Console.WriteLine("Kameranın yerine karakter");
        string drawings = Path.Combine(work, "cizimler");
        Directory.CreateDirectory(drawings);
        using (Bitmap b = new Bitmap(300, 320, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(b))
            using (SolidBrush body = new SolidBrush(Color.FromArgb(68, 136, 255)))
            {
                g.FillEllipse(body, 45, 25, 210, 210);
                g.FillRectangle(body, 60, 225, 180, 95);
                foreach (int x in new[] { 94, 170 }) g.FillEllipse(Brushes.White, x, 102, 36, 36);
            }
            b.Save(Path.Combine(drawings, "cizim.png"), ImageFormat.Png);
        }
        AutomationElement open = Find(recorder, "Karakter Seç", 5), cat = null, file = null;
        Check(open != null, "kamera yokken karakter öneriyor");
        if (open == null) return;
        Click(open);
        Check((cat = FindAnywhere("Kedi", 5)) != null, "pano açıldı");
        if (cat == null) return;
        Click(cat);
        Thread.Sleep(1200);
        Shot("karakter");
        Check(FindAnywhere("Renkli zemin", 0) != null, "birini seçince açık kalıyor");

        Click(FindAnywhere("Kendi Resmin", 2));
        Check(Until(delegate { return Focused() == "Edit"; }, 30), "dosya penceresi açıldı");
        Thread.Sleep(700);
        Check(FindAnywhere("Renkli zemin", 0) == null, "pano o sırada çekiliyor");
        Keys(Control, 'A');
        Type(drawings);
        Keys(0x0D);
        Until(delegate { return (file = FindAnywhere("cizim.png", 0) ?? FindAnywhere("cizim", 0)) != null; }, 6);
        Thread.Sleep(500);
        Shot("resim-sec");
        Check(file != null, "resim listede");
        if (file == null)
        {
            Keys(0x1B);
            return;
        }
        Rectangle at = Bounds(file);
        Move(new Point(at.Left + at.Width / 2, at.Top + at.Height / 2), 0.2);
        Press();
        Press();
        bool isBack = FindAnywhere("Susarken", 10) != null;
        Check(isBack, "çift tıklayınca pano resimleriyle geri geldi");
        // Without it the keys below would close the window.
        if (!isBack) return;
        Thread.Sleep(1200);
        Shot("kendi-resmin");
        Check(FindAnywhere("Susarken", 0) != null, "fare bırakılınca kapanmıyor");
        Keys(0x1B);
        Check(FindAnywhere("Zeminsiz", 2) != null && FindAnywhere("Susarken", 0) == null, "Esc bir sayfa geri gidiyor");
        Keys(0x1B);
        Thread.Sleep(500);
        Check(FindAnywhere("Zeminsiz", 0) == null && Window("Yeni Kayıt", 0) != null, "bir Esc daha yalnızca panoyu kapatıyor");
        Shot("karakter-secildi");
        // What comes now is about the whole screen: nobody may stand in front of it.
        Click(Find(recorder, "Karakteri göster", 2));
        Thread.Sleep(300);
    }

    // ------------------------------------------------------------------ Screenshots

    static List<string> Taken()
    {
        return Directory.Exists(screenshots) ? Directory.GetFiles(screenshots).OrderBy(File.GetCreationTimeUtc).ToList() : new List<string>();
    }

    /// <summary>With the shortcut: the desktop stands still, and the user can choose.</summary>
    static bool Freeze()
    {
        Keys(Control, Alt, 'F');
        bool isThere = Window("Ekran Görüntüsü", 8) != null;
        Check(isThere, "ekran dondu, seçilebiliyor");
        Thread.Sleep(400);
        return isThere;
    }

    static bool IsThawed()
    {
        return Until(delegate { return Window("Ekran Görüntüsü", 0) == null; }, 4);
    }

    /// <summary>What there is now in addition, in the folder and on the real clipboard. The caller disposes of it.</summary>
    static Bitmap Newest(int before, int width, int height, string what)
    {
        Check(Until(delegate { return Taken().Count(f => f.EndsWith(".png")) == before + 1; }, 10), what + ": kaydedildi");
        if (Taken().Count <= before) return new Bitmap(1, 1);
        string file = Taken().Last();
        Bitmap b;
        using (MemoryStream s = new MemoryStream(File.ReadAllBytes(file)))
        using (Bitmap read = new Bitmap(s)) b = new Bitmap(read);
        Check(Math.Abs(b.Width - width) <= 1 && Math.Abs(b.Height - height) <= 1, Path.GetFileName(file) + ": " + b.Width + "×" + b.Height + " (beklenen " + width + "×" + height + ")");
        bool isSame = false;
        Until(delegate
        {
            using (Image dib = Clipboard.GetImage())
            using (MemoryStream png = Clipboard.GetData("PNG") as MemoryStream)
            {
                if (dib == null || png == null) return false;
                using (Bitmap old = new Bitmap(dib))
                using (Bitmap modern = new Bitmap(png)) isSame = Same(b, old) && Same(b, modern);
            }
            return isSame;
        }, 3);
        Check(isSame, "panoda aynı resim var, iki biçimde de");
        return b;
    }

    static bool Same(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return false;
        for (int y = 0; y < a.Height; y += Math.Max(1, a.Height / 23))
            for (int x = 0; x < a.Width; x += Math.Max(1, a.Width / 31))
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) return false;
        return true;
    }

    static bool IsGrey(Color c, int grey)
    {
        return Math.Abs(c.R - grey) < 3 && Math.Abs(c.G - grey) < 3 && Math.Abs(c.B - grey) < 3;
    }

    static void Screenshots(Document document)
    {
        Console.WriteLine("Ekran görüntüsü");
        document.BringUp();
        Move(document.Place("yazı"), 0.3);
        Press();
        IntPtr front = document.Window;
        Check(GetForegroundWindow() == front && Taken().Count == 0, "belge önde, henüz resim yok");

        // The lamp is 200 pixels wide: its corner has to be 20 pixels away from that of the picture.
        Point lamp = document.Place("lamba");
        if (!Freeze()) return;
        Move(new Point(lamp.X - 120, lamp.Y - 120), 0.3);
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        Move(new Point(lamp.X + 49, lamp.Y + 29), 0.5);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
        using (Bitmap b = Newest(0, 170, 150, "alan"))
            if (b.Width == 170) Check(IsGrey(b.GetPixel(19, 19), 255) && IsGrey(b.GetPixel(20, 20), 90) && IsGrey(b.GetPixel(169, 149), 90), "tam çizilen yer: " + b.GetPixel(19, 19) + " " + b.GetPixel(20, 20));
        Check(IsThawed() && GetForegroundWindow() == front, "belge yine önde");

        Console.WriteLine("Köşedeki kart");
        AutomationElement edit = FindAnywhere("Düzenle", 5);
        Check(edit != null && GetForegroundWindow() == front, "kart göründü, öne geçmedi");
        if (edit != null)
        {
            // Its picture, just above the button, can be dragged into any program.
            Rectangle r = Bounds(edit);
            Move(new Point(r.Left + 60, r.Top - 50), 0.3);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            Move(new Point(r.Left + 40, r.Top - 90), 0.3);
            Move(lamp, 0.6);
            // Longer than the card stays without the pointer
            Thread.Sleep(2500);
            // An empty place of the document
            Move(new Point(lamp.X, lamp.Y + 220), 0.4);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            Check(Until(delegate { return document.Dropped != null; }, 3) && document.Dropped == Taken().Last(), "resim karttan belgeye sürüklendi: " + document.Dropped);
            AutomationElement delete = FindAnywhere("Geri Dönüşüm Kutusu'na taşı", 1);
            Check(delete != null, "kart hâlâ duruyor");
            if (delete != null)
            {
                Click(delete);
                Check(Until(delegate { return Taken().Count == 0; }, 5) && Until(delegate { return FindAnywhere("Düzenle", 0) == null; }, 3), "karttan silindi");
            }
        }
        EditTaken(document, lamp);

        Console.WriteLine("Vazgeçmek, pencere, bütün ekran");
        int count = Taken().Count;
        document.BringUp();
        if (!Freeze()) return;
        Keys(0x1B);
        Check(IsThawed() && GetForegroundWindow() == front && Taken().Count == count, "Esc ile vazgeçildi, belge yine önde");
        if (!Freeze()) return;
        Keys(Alt, 0x09);        // Alt+Tab
        Check(IsThawed() && Taken().Count == count, "başka pencereye geçince kapandı");
        Thread.Sleep(500);
        document.BringUp();
        Move(document.Place("yazı"), 0.3);
        Press();
        if (!Freeze()) return;
        Move(document.Place(Red), 0.4);
        Press();
        Rectangle seen = document.Seen;
        using (Bitmap b = Newest(count, seen.Width, seen.Height, "pencere"))
            if (b.Width > 200) Check(IsGrey(b.GetPixel(lamp.X - seen.X, lamp.Y - seen.Y), 90), "tıklama alttaki pencereye geçmedi");
        Rectangle screen = Screen.PrimaryScreen.Bounds;
        if (!Freeze()) return;
        Keys(Control, Alt, 'F');
        using (Bitmap b = Newest(count + 1, screen.Width, screen.Height, "kısayolla ikinci basış"))
            if (b.Width > 200) Check(IsGrey(b.GetPixel(lamp.X, lamp.Y), 90), "bütün ekran, belge yerinde");
        Check(IsThawed(), "seçme ekranı kapandı");

        Console.WriteLine("Oyunda");
        Game game = Game.Open();
        document.Back();
        try
        {
            Thread.Sleep(800);
            front = game.Window;
            SetForegroundWindow(front);
            for (int i = 0; i < 3; i++)
            {
                // The second time Kadraj has noticed the game and is ready.
                if (i > 0) Thread.Sleep(5000);
                count = Taken().Count;
                Cursor.Position = new Point(screen.Width / 2, screen.Height / 2);
                Key(Control, true);
                Key(Alt, true);
                Thread.Sleep(30);
                long pressed = game.Time;
                Key('F', true);
                Thread.Sleep(30);
                Key('F', false);
                Key(Alt, false);
                Key(Control, false);
                Check(FindAnywhere("Görüntü panoda", 4) != null, "köşede kısa bir işaret");
                Check(Window("Ekran Görüntüsü", 0) == null && GetForegroundWindow() == front, "oyun önde kaldı, bir şey sorulmadı");
                using (Bitmap b = Newest(count, screen.Width, screen.Height, "oyun"))
                {
                    if (b.Width < 200) continue;
                    long late = Game.Read(b) - (pressed & 0xFFFF);
                    Console.WriteLine("         resim basıştan " + late + " ms sonrası");
                    Check(late > -200 && late < 2000, "resim o ana ait");
                    if (late <= -200 || late >= 2000) b.Save(Path.Combine(pictures, "oyun-" + i + ".png"));
                }
            }
        }
        finally
        {
            game.End();
        }
        Shot("oyundan-sonra");
    }

    /// <summary>From the card into the window for editing: an arrow, a text, copied and saved.</summary>
    static void EditTaken(Document document, Point lamp)
    {
        Console.WriteLine("Ekran görüntüsünü düzenlemek");
        document.BringUp();
        int count = Taken().Count;
        if (!Freeze()) return;
        Move(new Point(lamp.X - 150, lamp.Y - 120), 0.3);
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        // Somebody in a hurry: the mouse is elsewhere before Kadraj hears of the button, at both corners.
        Cursor.Position = lamp;
        Move(new Point(lamp.X + 149, lamp.Y + 119), 0.5);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
        Cursor.Position = lamp;
        using (Bitmap plain = Newest(count, 300, 240, "düzenlenecek alan"))
        {
            if (plain.Width != 300) return;
            string file = Taken().Last(), name = Path.GetFileNameWithoutExtension(file);
            byte[] original = File.ReadAllBytes(file);
            // It stays above everything otherwise, also above the window that is about to open.
            document.Back();
            AutomationElement edit = FindAnywhere("Düzenle", 5);
            if (edit != null) Click(edit);
            AutomationElement window = edit == null ? null : Window(name, 8);
            Check(window != null && Until(delegate { return GetForegroundWindow() == new IntPtr(window.Current.NativeWindowHandle); }, 3), "karttan düzenleme penceresi açıldı, öne geldi");
            if (window == null) return;
            Thread.Sleep(500);
            // The picture is in the middle of what the panel on the right leaves.
            Rectangle r = Bounds(window);
            Point middle = new Point(r.Left + (r.Width - 310) / 2, r.Top + 48 + (r.Height - 118) / 2);
            Check(AutomationElement.FromPoint(new System.Windows.Point(middle.X, middle.Y)).Current.ProcessId == window.Current.ProcessId, "resmin üstünde başka bir pencere yok");
            Move(new Point(middle.X + 100, middle.Y + 60), 0.3);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            Move(new Point(middle.X - 60, middle.Y - 40), 0.5);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(200);
            Keys(Control, 'C');
            int arrow = 0;
            Until(delegate { return (arrow = Drawn(plain)) > 200; }, 5);
            Check(arrow > 200, "fareyle ok çizildi, Ctrl+C ile panoda: " + arrow + " piksel");
            Keys('3');
            Move(new Point(middle.X - 100, middle.Y + 70), 0.3);
            Press();
            Thread.Sleep(300);
            Type("gg");
            Thread.Sleep(200);
            Shot("goruntu-duzenleme");
            Keys(0x1B);
            Keys(Control, 'C');
            int both = 0;
            Until(delegate { return (both = Drawn(plain)) > arrow + 100; }, 5);
            Check(both > arrow + 100, "tıklanan yere yazı yazıldı: " + both + " piksel");
            Keys(Control, 'S');
            string edited = Path.Combine(screenshots, name + " (düzenlendi).png");
            Check(Until(delegate { return File.Exists(edited); }, 8), "Ctrl+S: yanına kaydedildi");
            Check(File.ReadAllBytes(file).SequenceEqual(original), "ekran görüntüsünün kendisi değişmedi");
            Thread.Sleep(500);
            Keys(Alt, 0x73);        // Alt+F4
            Check(Until(delegate { return Window(name, 0) == null; }, 4), "kaydedilmişken sormadan kapandı");
        }
        document.BringUp();
    }

    /// <summary>In how many pixels the picture on the clipboard differs from this one; 0 if it has another size</summary>
    static int Drawn(Bitmap plain)
    {
        using (MemoryStream png = Clipboard.GetData("PNG") as MemoryStream)
        {
            if (png == null) return 0;
            using (Bitmap now = new Bitmap(png))
            {
                if (now.Size != plain.Size) return 0;
                int count = 0;
                for (int y = 0; y < now.Height; y++)
                    for (int x = 0; x < now.Width; x++)
                        if (now.GetPixel(x, y).ToArgb() != plain.GetPixel(x, y).ToArgb()) count++;
                return count;
            }
        }
    }

    /// <summary>Covers the whole display without a frame and shows the milliseconds since its beginning as sixteen bars.</summary>
    sealed class Game : Form
    {
        const int Bars = 16;
        readonly Stopwatch running = Stopwatch.StartNew();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        public IntPtr Window;

        Game()
        {
            Text = "Deneme oyunu";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            timer.Tick += delegate { Invalidate(); };
            Shown += delegate { Window = Handle; timer.Start(); Activate(); };
        }

        public long Time { get { return running.ElapsedMilliseconds; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            long ms = Time;
            for (int b = 0; b < Bars; b++)
                e.Graphics.FillRectangle((ms >> b & 1) != 0 ? Brushes.White : Brushes.Black, Rectangle.FromLTRB(b * Width / Bars, 0, (b + 1) * Width / Bars, Height));
        }

        public static long Read(Bitmap b)
        {
            long ms = 0;
            // Low enough for the sign of an older picture not to cover them
            for (int i = 0; i < Bars; i++) if (b.GetPixel((2 * i + 1) * b.Width / (2 * Bars), b.Height * 2 / 3).G > 128) ms |= 1L << i;
            return ms;
        }

        public static Game Open()
        {
            Game g = null;
            ManualResetEvent shown = new ManualResetEvent(false);
            Thread t = new Thread(delegate()
            {
                g = new Game();
                g.Shown += delegate { shown.Set(); };
                Application.Run(g);
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            shown.WaitOne(10000);
            return g;
        }

        public void End()
        {
            Invoke((Action)Close);
        }
    }

    // ------------------------------------------------------------------ The recorded picture

    /// <summary>The plain recording at some moments: the lamp of the document tells which click had already happened.</summary>
    static void Frames(string recording, Document document, double red, double blue, Rectangle stopButton, double duration)
    {
        string plain = recording + "-sade";
        Directory.CreateDirectory(plain);
        foreach (string f in Directory.GetFiles(recording)) File.Copy(f, Path.Combine(plain, Path.GetFileName(f)), true);
        Dictionary<string, object> p = Read(plain, "project.json");
        Dictionary<string, object> style = (Dictionary<string, object>)p["style"];
        style["padding"] = style["cornerRadius"] = style["shadowOpacity"] = 0;
        ((Dictionary<string, object>)p["cursorStyle"])["visible"] = false;
        p["zooms"] = new object[0];
        File.WriteAllText(Path.Combine(plain, "project.json"), new JavaScriptSerializer().Serialize(p));
        Lamp(plain, document, red - 0.25, "önce", Color.FromArgb(90, 90, 90), stopButton);
        Lamp(plain, document, red + 0.35, "kırmızı", Color.FromArgb(220, 40, 40), stopButton);
        Lamp(plain, document, blue - 0.3, "yeşil", Color.FromArgb(40, 170, 70), stopButton);
        Lamp(plain, document, Math.Min(blue + 0.35, duration - 0.05), "mavi", Color.FromArgb(40, 80, 220), stopButton);
        Directory.Delete(plain, true);
    }

    static void Lamp(string folder, Document document, double time, string name, Color wanted, Rectangle stopButton)
    {
        string file = Path.Combine(pictures, "kare-" + name.Replace("ö", "o").Replace("ı", "i").Replace("ş", "s") + ".png");
        Run("--frame", folder, time.ToString(System.Globalization.CultureInfo.InvariantCulture), file);
        using (Bitmap b = new Bitmap(file))
        {
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            Point lamp = document.Place("lamba");
            Color c = b.GetPixel(lamp.X * b.Width / screen.Width, lamp.Y * b.Height / screen.Height);
            int away = Math.Max(Math.Abs(c.R - wanted.R), Math.Max(Math.Abs(c.G - wanted.G), Math.Abs(c.B - wanted.B)));
            Check(away < 30, time.ToString("0.00") + " sn: lamba " + name + " (" + c.R + "," + c.G + "," + c.B + ")");
            // The bar with the red button "Stop" must not be in the picture.
            Point at = new Point((stopButton.Left + 12) * b.Width / screen.Width, (stopButton.Top + stopButton.Height / 2) * b.Height / screen.Height);
            Color under = b.GetPixel(at.X, at.Y);
            Check(!(under.R > 220 && under.G < 110 && under.B < 120), "kontrol çubuğu videoda yok (" + under.R + "," + under.G + "," + under.B + ")");
        }
    }

    // ------------------------------------------------------------------ Windows and buttons

    static AutomationElement Window(string title, double seconds)
    {
        AutomationElement found = null;
        Until(delegate
        {
            foreach (AutomationElement w in Windows())
                try
                {
                    if (w.Current.Name == title && w.Current.BoundingRectangle.Width > 100) found = w;
                }
                catch (ElementNotAvailableException) { }
            return found != null;
        }, seconds);
        if (found == null && seconds > 0) Console.WriteLine("  (pencere yok: " + title + ")");
        return found;
    }

    static List<AutomationElement> Windows()
    {
        return AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, kadraj.Id)).Cast<AutomationElement>().ToList();
    }

    /// <summary>The visible element with this name; null after the time is up.</summary>
    static AutomationElement Find(AutomationElement root, string name, double seconds)
    {
        AutomationElement found = null;
        Until(delegate
        {
            try
            {
                foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)))
                    if (!e.Current.IsOffscreen && e.Current.BoundingRectangle.Width > 0)
                    {
                        found = e;
                        // The button rather than the text in it
                        if (e.Current.ControlType != ControlType.Text) break;
                    }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            return found != null;
        }, seconds);
        return found;
    }

    /// <summary>The words themselves, not the element that has them as its name.</summary>
    static AutomationElement Words(AutomationElement root, string words, double seconds)
    {
        AutomationElement found = null;
        Until(delegate
        {
            foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, words),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))))
                if (!e.Current.IsOffscreen) found = e;
            return found != null;
        }, seconds);
        return found;
    }

    /// <summary>The folders of the finished recordings.</summary>
    static List<string> Recordings()
    {
        return Directory.GetDirectories(library).Where(d => File.Exists(Path.Combine(d, "project.json"))).ToList();
    }

    static AutomationElement FindAnywhere(string name, double seconds)
    {
        AutomationElement found = null;
        Until(delegate
        {
            foreach (AutomationElement w in Windows())
            {
                found = Find(w, name, 0);
                if (found != null) return true;
            }
            return false;
        }, seconds);
        return found;
    }

    static void Menu(AutomationElement window, string item)
    {
        Focus(window);
        AutomationElement more = Find(window, "Diğer", 3);
        if (more == null) throw new InvalidOperationException("Menü düğmesi yok");
        Click(more);
        AutomationElement entry = FindAnywhere(item, 3);
        if (entry == null) throw new InvalidOperationException("Menüde yok: " + item);
        Shot("menu");
        Click(entry);
    }

    static Rectangle Bounds(AutomationElement e)
    {
        System.Windows.Rect r = e.Current.BoundingRectangle;
        return new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
    }

    static void Click(AutomationElement e)
    {
        if (e == null) throw new InvalidOperationException("Tıklanacak öğe yok");
        Rectangle r = Bounds(e);
        Move(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2), 0.2);
        Press();
    }

    static void Focus(AutomationElement window)
    {
        SetForegroundWindow(new IntPtr(window.Current.NativeWindowHandle));
        Thread.Sleep(300);
    }

    static void Tree()
    {
        if (kadraj == null || kadraj.HasExited) return;
        try
        {
            foreach (AutomationElement w in Windows())
            {
                Console.WriteLine("Pencere: " + w.Current.Name + " " + w.Current.BoundingRectangle);
                foreach (AutomationElement e in w.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Take(120))
                    if (e.Current.Name.Length > 0 && !e.Current.IsOffscreen) Console.WriteLine("    " + e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "") + ": " + e.Current.Name);
            }
        }
        catch (ElementNotAvailableException) { }        // it is closing
    }

    // ------------------------------------------------------------------ Mouse and keyboard

    const int Control = 0x11, Alt = 0x12, Shift = 0x10;

    [DllImport("user32.dll")]
    static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);

    [DllImport("user32.dll")]
    static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKey(uint code, uint kind);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string kind, string title);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [StructLayout(LayoutKind.Sequential)]
    struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Edges value, int size);

    static void Move(Point to, double seconds)
    {
        Point from = Cursor.Position;
        double begin = Now, t;
        while ((t = (Now - begin) / seconds) < 1)
        {
            double e = t * t * (3 - 2 * t);
            Cursor.Position = new Point((int)(from.X + (to.X - from.X) * e), (int)(from.Y + (to.Y - from.Y) * e));
            Thread.Sleep(8);
        }
        Cursor.Position = to;
        Thread.Sleep(60);
    }

    /// <summary>Clicks where the mouse is and tells when.</summary>
    static double Press()
    {
        double t = Now;
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(70);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        return t;
    }

    static void Key(int key, bool down)
    {
        bool extended = key >= 0x21 && key <= 0x2E;
        keybd_event((byte)key, (byte)MapVirtualKey((uint)key, 0), (down ? 0u : 2u) | (extended ? 1u : 0u), IntPtr.Zero);
    }

    /// <summary>All of them together, the last one last.</summary>
    static void Keys(params int[] keys)
    {
        foreach (int k in keys)
        {
            Key(k, true);
            Thread.Sleep(15);
        }
        Thread.Sleep(30);
        foreach (int k in keys.Reverse()) Key(k, false);
        Thread.Sleep(60);
    }

    /// <summary>
    /// Presses a key in this window and waits for what it brings. A key that Kadraj has got is not pressed again: if nothing comes
    /// then, that is a fault. But as long as another program is in front, the keys go there.
    /// </summary>
    static void Strike(AutomationElement window, int key, Func<bool> isThere)
    {
        IntPtr handle = new IntPtr(window.Current.NativeWindowHandle);
        Until(delegate { return GetForegroundWindow() == handle; }, 5);
        int front;
        GetWindowThreadProcessId(GetForegroundWindow(), out front);
        Keys(key);
        if (Until(isThere, 5) || front == kadraj.Id) return;
        Focus(window);
        Keys(key);
        Until(isThere, 5);
    }

    /// <summary>Whether the field for text with this name has the keyboard.</summary>
    static bool IsWriting(string field)
    {
        try
        {
            AutomationElement e = AutomationElement.FocusedElement;
            return e != null && e.Current.ControlType == ControlType.Edit && e.Current.Name == field;
        }
        // It is just closing, or its program does not answer yet.
        catch (ElementNotAvailableException) { }
        catch (COMException) { }
        catch (TimeoutException) { }
        return false;
    }

    /// <summary>The kind of control that has the keyboard.</summary>
    static string Focused()
    {
        try
        {
            return AutomationElement.FocusedElement.Current.ClassName;
        }
        catch (ElementNotAvailableException)
        {
            return "";
        }
    }

    static void Type(string text)
    {
        SendKeys.SendWait(string.Concat(text.Select(c => "+^%~(){}[]".IndexOf(c) >= 0 ? "{" + c + "}" : c.ToString())));
        Thread.Sleep(150);
    }

    // ------------------------------------------------------------------ Small things

    static void Check(bool fine, string what)
    {
        Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        if (fine) return;
        problems++;
        Shot("hata");
        Tree();
    }

    static void Near(double value, double wanted, double tolerance, string what)
    {
        Check(Math.Abs(value - wanted) <= tolerance, what + " " + value.ToString("0.000") + " (beklenen " + wanted.ToString("0.000") + ")");
    }

    /// <param name="seconds">
    /// Three and more are for something that will happen: there is three times as much, because now and then a machine of GitHub
    /// stands still for some seconds. Less than that is for a look whether something is there.
    /// </param>
    static bool Until(Func<bool> condition, double seconds)
    {
        double end = Now + (seconds < 3 ? seconds : 3 * seconds);
        while (true)
        {
            if (condition()) return true;
            if (Now >= end) return false;
            Thread.Sleep(80);
        }
    }

    /// <summary>The window of a folder, which may come late, shall not lie over what is clicked next.</summary>
    static void CloseFolders()
    {
        const string folders = "CabinetWClass";
        const uint close = 0x10;
        Until(delegate { return FindWindow(folders, null) != IntPtr.Zero; }, 5);
        IntPtr folder = FindWindow(folders, null);
        if (folder == IntPtr.Zero) return;
        PostMessage(folder, close, IntPtr.Zero, IntPtr.Zero);
        Until(delegate { return !IsWindowVisible(folder); }, 5);
    }

    static void Shot(string name)
    {
        Rectangle r = Screen.PrimaryScreen.Bounds;
        using (Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
        {
            try
            {
                using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                b.Save(Path.Combine(pictures, (++pictureNumber).ToString("00") + "-" + name + ".png"), ImageFormat.Png);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                Console.WriteLine("  (ekran görüntüsü alınamadı: " + e.Message + ")");
            }
        }
    }

    /// <summary>The yellow frame that Windows draws around a display that is being captured.</summary>
    static bool HasBorder()
    {
        Rectangle r = Screen.PrimaryScreen.Bounds;
        int yellow = 0;
        using (Bitmap b = new Bitmap(2, r.Height, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, b.Size);
            for (int y = 0; y < b.Height; y++)
            {
                Color c = b.GetPixel(1, y);
                if (c.R > 180 && c.G > 150 && c.B < 110) yellow++;
            }
        }
        return yellow > r.Height / 2;
    }

    static void Run(params string[] arguments)
    {
        ProcessStartInfo i = new ProcessStartInfo(exe, string.Join(" ", arguments.Select(x => "\"" + x + "\""))) { UseShellExecute = false };
        using (Process p = Process.Start(i)) p.WaitForExit(60000);
    }

    static Dictionary<string, object> Read(string folder, string file)
    {
        return (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject2(Written(Path.Combine(folder, file)));
    }

    /// <summary>Kadraj may be writing it at this very moment.</summary>
    static string Written(string path)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException)
            {
                if (i == 30) throw;
            }
            Thread.Sleep(50);
        }
    }

    static Dictionary<string, object> DeserializeObject2(this JavaScriptSerializer s, string text)
    {
        return s.Deserialize<Dictionary<string, object>>(text);
    }

    static List<Dictionary<string, object>> List(Dictionary<string, object> from, string key)
    {
        object list;
        if (!from.TryGetValue(key, out list) || !(list is System.Collections.ArrayList)) return new List<Dictionary<string, object>>();
        return ((System.Collections.ArrayList)list).Cast<Dictionary<string, object>>().ToList();
    }

    static double Number(Dictionary<string, object> from, string key)
    {
        return Convert.ToDouble(from[key], System.Globalization.CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ What is recorded

    /// <summary>A window with three buttons, a lamp that takes their colour, and a field for text. On a thread of its own.</summary>
    sealed class Document : Form
    {
        readonly Panel lamp = new Panel { Bounds = new Rectangle(30, 30, 200, 200), BackColor = Color.FromArgb(90, 90, 90) };
        readonly Dictionary<string, Control> parts = new Dictionary<string, Control>();

        Document()
        {
            Text = "Deneme belgesi";
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(110, 60, 780, 480);
            BackColor = Color.White;
            Font = new Font("Segoe UI", 14);
            Controls.Add(lamp);
            parts["lamba"] = lamp;
            Add(Red, 270, Color.FromArgb(220, 40, 40));
            Add(Green, 430, Color.FromArgb(40, 170, 70));
            Add(Blue, 590, Color.FromArgb(40, 80, 220));
            TextBox text = new TextBox { Bounds = new Rectangle(270, 170, 450, 40) };
            parts["yazı"] = text;
            Controls.Add(text);
            Controls.Add(new Label { Text = "Kadraj bu pencereyi bütün ekranla birlikte kaydediyor.", Bounds = new Rectangle(30, 270, 700, 40) });
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; };
            DragDrop += delegate(object sender, DragEventArgs e) { Dropped = ((string[])e.Data.GetData(DataFormats.FileDrop))[0]; };
        }

        /// <summary>The file that was dropped onto it last</summary>
        public volatile string Dropped;

        public IntPtr Window
        {
            get { return (IntPtr)Invoke((Func<IntPtr>)delegate { return Handle; }); }
        }

        /// <summary>Where one sees it: without the shadow, which Windows counts as a part of a window.</summary>
        public Rectangle Seen
        {
            get
            {
                Edges e;
                const uint extendedFrameBounds = 9;
                DwmGetWindowAttribute(Window, extendedFrameBounds, out e, Marshal.SizeOf(typeof(Edges)));
                return Rectangle.FromLTRB(e.Left, e.Top, e.Right, e.Bottom);
            }
        }

        void Add(string name, int x, Color color)
        {
            Button b = new Button { Text = name, Bounds = new Rectangle(x, 40, 130, 80) };
            b.MouseDown += delegate { lamp.BackColor = color; lamp.Refresh(); };
            parts[name] = b;
            Controls.Add(b);
        }

        public static Document Open()
        {
            Document d = null;
            ManualResetEvent shown = new ManualResetEvent(false);
            Thread t = new Thread(delegate()
            {
                d = new Document();
                d.Shown += delegate { shown.Set(); };
                Application.Run(d);
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            shown.WaitOne(10000);
            return d;
        }

        /// <summary>The middle of one of its parts on the screen</summary>
        public Point Place(string part)
        {
            return (Point)Invoke((Func<Point>)delegate
            {
                Control c = parts[part];
                return c.PointToScreen(new Point(c.Width / 2, c.Height / 2));
            });
        }

        public void BringUp()
        {
            Invoke((Action)delegate { TopMost = true; Activate(); });
        }

        public void Back()
        {
            Invoke((Action)delegate { TopMost = false; SendToBack(); });
        }

        public void End()
        {
            Invoke((Action)Close);
        }
    }
}
