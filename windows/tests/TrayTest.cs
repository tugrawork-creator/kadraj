using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;

/// <summary>
/// Clicks the icon beside the clock with the real mouse, as somebody does who works in another program: does the menu stay
/// open, do its lines do something, and who has the keyboard afterwards? The menu once closed as soon as it was open, and
/// nothing but a real click shows that.
///
/// It takes over mouse and keyboard, so it only runs on GitHub's machines, where nobody works.
///
///     tests\tray-test.cmd <folder for pictures>
/// </summary>
static class TrayTest
{
    delegate bool Each(IntPtr window, IntPtr data);
    struct Place { public int Left, Top, Right, Bottom; }
    struct Spot { public int X, Y; }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint how);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Place place);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Spot spot);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint what, int x, int y, uint data, IntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte code, uint what, IntPtr extra);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int what, out int value, int size);

    const byte Escape = 27, Enter = 13, Down = 40, Control = 17, Alt = 18;

    static string pictures;
    static int problems, pictureNumber;
    static Process kadraj;
    /// <summary>The windows of Kadraj before the menu was opened</summary>
    static List<IntPtr> before;

    [STAThread]
    static int Main(string[] a)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true")
        {
            Console.WriteLine("This test takes over the mouse and the keyboard. It only runs on GitHub's machines (CI=true).");
            return 2;
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        SetProcessDPIAware();
        pictures = Path.GetFullPath(a[1]);
        Directory.CreateDirectory(pictures);
        string work = Path.Combine(Path.GetTempPath(), "kadraj-tray-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(work);
        // The message of the first time would lie over the icon.
        File.WriteAllText(Path.Combine(work, "settings.json"), "{\"toldAboutTray\": true, \"automaticUpdates\": false}");
        Environment.SetEnvironmentVariable("KADRAJ_LANGUAGE", "tr");
        Environment.SetEnvironmentVariable("KADRAJ_LIBRARY", Path.Combine(work, "Kadraj"));
        Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(work, "settings.json"));
        Environment.SetEnvironmentVariable("KADRAJ_SHOTS", Path.Combine(work, "Resimler"));
        Environment.SetEnvironmentVariable("KADRAJ_TRACE", Path.Combine(work, "iz.txt"));
        Environment.SetEnvironmentVariable("KADRAJ_SETUP", Path.Combine(work, "Kurulum"));
        // Folders that the tests before this one have left open would lie over the other program.
        Each folder = delegate(IntPtr window, IntPtr data)
        {
            if (Kind(window) == "CabinetWClass") PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            return true;
        };
        EnumWindows(folder, IntPtr.Zero);
        Thread.Sleep(1000);
        Process other = Process.Start("notepad.exe");
        Stopwatch since = Stopwatch.StartNew();
        Thread spy = new Thread(delegate()
        {
            IntPtr last = new IntPtr(-5);
            while (true)
            {
                IntPtr now = GetForegroundWindow();
                if (now != last) Console.WriteLine("      " + DateTime.Now.ToString("HH:mm:ss.fff") + " önde " + now + " " + Kind(now));
                last = now;
                Thread.Sleep(5);
            }
        });
        spy.IsBackground = true;
        spy.Start();
        try
        {
            other.WaitForInputIdle(10000);
            Everything(Path.GetFullPath(a[0]));
        }
        catch (Exception e)
        {
            problems++;
            Console.WriteLine(e);
            Shot("olmadi");
        }
        if (kadraj != null && !kadraj.HasExited) kadraj.Kill();
        try { other.Kill(); } catch (InvalidOperationException) { }
        string trace = Path.Combine(work, "iz.txt");
        if (File.Exists(trace)) Console.WriteLine("İZ\r\n" + File.ReadAllText(trace));
        string log = Path.Combine(work, "log.txt");
        if (File.Exists(log))
        {
            problems++;
            Console.WriteLine("Hata kaydı:\r\n" + File.ReadAllText(log));
        }
        Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
        return problems == 0 ? 0 : 1;
    }

    static void Everything(string exe)
    {
        kadraj = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
        IntPtr notepad = IntPtr.Zero, library = IntPtr.Zero;
        Until(() => (notepad = FindWindow("Notepad", null)) != IntPtr.Zero, 10);
        // First it asks whether it shall be installed. Whoever closes that goes on without.
        Until(() => Windows().Count > 0, 20);
        Thread.Sleep(1500);
        if (!Windows().Any(IsLarge)) foreach (IntPtr w in Windows()) PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero);
        Check(Until(() => Windows().Any(IsLarge), 10), "kütüphane açıldı");
        Thread.Sleep(2000);
        CloseAll();
        Promote();

        Console.WriteLine("Menü");
        ToFront(notepad);
        for (int i = 1; i <= 3; i++)
        {
            if (!Open(i != 2)) return;
            Press(Escape);
            Check(Until(() => Menu() == IntPtr.Zero && GetForegroundWindow() == notepad, 3), "Esc kapatıyor, klavye geldiği yerde: " + Tell(GetForegroundWindow()));
        }
        Open(true);
        Press(Down);
        Press(Enter);
        Check(Until(() => Menu() == IntPtr.Zero && IsOurs(GetForegroundWindow()), 6), "ok tuşu ve Enter seçiyor, yeni pencere önde: " + Tell(GetForegroundWindow()));
        Thread.Sleep(1500);
        CloseAll();

        Console.WriteLine("Menüden ekran görüntüsü");
        ToFront(notepad);
        Open(true);
        Choose("Ekran Görüntüsü Al");
        Check(Until(() => IsOurs(GetForegroundWindow()), 6), "seçme ekranı önde");
        Thread.Sleep(600);
        Press(Escape);
        Check(Until(() => GetForegroundWindow() == notepad, 4), "vazgeçince klavye geldiği yerde: " + Tell(GetForegroundWindow()));
        Open(true);
        Choose("Kütüphane");
        Until(() => (library = Windows().FirstOrDefault()) != IntPtr.Zero && GetForegroundWindow() == library, 6);
        ShowWindow(library, 3);
        Thread.Sleep(800);
        Open(true);
        Choose("Ekran Görüntüsü Al");
        Check(Until(() => IsOurs(GetForegroundWindow()) && GetForegroundWindow() != library && !IsShown(library), 6), "ekranı dolduran kütüphane yer açtı");
        Thread.Sleep(600);
        Press(Escape);
        Check(Until(() => IsShown(library) && IsZoomed(library) && GetForegroundWindow() == library, 5), "sonra yine ekranı dolduruyor ve önde: " + Tell(GetForegroundWindow()));
        Thread.Sleep(500);
        CloseAll();

        Console.WriteLine("Kayıt sırasında");
        ToFront(notepad);
        Open(true);
        Choose("Yeni Kayıt");
        Until(() => IsOurs(GetForegroundWindow()), 6);
        Thread.Sleep(3000);
        Press(Control, Alt, (byte)'R');
        Thread.Sleep(8000);
        ToFront(notepad);
        if (!Open(true)) return;
        uint affinity;
        Check(GetWindowDisplayAffinity(Menu(), out affinity) && affinity == 17, "menü kayda girmiyor: " + affinity);
        Choose("Kaydı İptal Et ve Sil");
        Check(Until(() => IsOurs(GetForegroundWindow()), 5), "soru önde");
        Thread.Sleep(500);
        Press(Escape);
        Check(Until(() => GetForegroundWindow() == notepad, 4), "vazgeçince klavye geldiği yerde: " + Tell(GetForegroundWindow()));
        Open(true);
        Choose("Durdur");
        // The editor opens; Notepad lies behind it.
        Until(() => IsOurs(GetForegroundWindow()), 15);
        Thread.Sleep(2500);
        Open(true);
        Choose("Son Ayarlarla Hemen Kaydet");
        Check(Until(() => GetForegroundWindow() == notepad, 5), "menüden başlayan kayıt düzenleyiciyi gizliyor, klavye arkasındakinde: " + Tell(GetForegroundWindow()));
        Thread.Sleep(8000);
        Press(Control, Alt, (byte)'R');
        Until(() => IsOurs(GetForegroundWindow()), 15);
        Thread.Sleep(2500);
        CloseAll();
        ToFront(notepad);
        Open(true);
        Press(Control, Alt, (byte)'R');
        Check(Until(() => Menu() == IntPtr.Zero, 3), "kısayolla kayıt başlayınca açık menü kapanıyor");
        Thread.Sleep(7000);
        Press(Control, Alt, (byte)'R');
        Until(() => IsOurs(GetForegroundWindow()), 15);
        Thread.Sleep(2500);
        CloseAll();

        Console.WriteLine("Çıkış");
        ToFront(notepad);
        if (!Open(true)) return;
        Choose("Kadraj'dan Çık");
        Check(kadraj.WaitForExit(10000), "Kadraj kapandı");
    }

    // ------------------------------------------------------------------ The icon and its menu

    /// <summary>Windows 11 puts new icons into a box. One can have them beside the clock.</summary>
    static void Promote()
    {
        using (RegistryKey all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
        {
            if (all == null) return;
            foreach (string name in all.GetSubKeyNames())
                using (RegistryKey one = all.OpenSubKey(name, true))
                    if ((one.GetValue("ExecutablePath") as string ?? "").EndsWith(@"\Kadraj.exe", StringComparison.OrdinalIgnoreCase)) one.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
        }
        Thread.Sleep(2500);
    }

    static IntPtr Bar { get { return FindWindow("Shell_TrayWnd", null); } }

    static IntPtr Box
    {
        get
        {
            IntPtr box = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
            return box != IntPtr.Zero ? box : FindWindow("NotifyIconOverflowWindow", null);
        }
    }

    /// <summary>Not the button of an open window in the taskbar, which has the same name: only what is beside the clock.</summary>
    static AutomationElement Icon(IntPtr place)
    {
        AutomationElement icon = Find(place, e => e.Current.AutomationId == "NotifyItemIcon" && (e.Current.Name ?? "").StartsWith("Kadraj"));
        IntPtr corner = place == Bar ? FindWindowEx(place, IntPtr.Zero, "TrayNotifyWnd", null) : place;
        if (icon != null || corner == IntPtr.Zero) return icon;
        return Find(corner, e => (e.Current.Name ?? "").StartsWith("Kadraj") && e.Current.ClassName != "Taskbar.TaskListButtonAutomationPeer");
    }

    /// <summary>Where the icon is. If it lies in the box of the hidden ones, that is opened first.</summary>
    static AutomationElement ShownIcon()
    {
        AutomationElement icon = Icon(Bar);
        if (icon != null) return icon;
        string[] names = { "Show Hidden Icons", "Hidden icons", "Notification Chevron" };
        for (int i = 0; i < 3 && !IsShown(Box); i++)
        {
            AutomationElement arrow = Find(Bar, e => names.Any(n => (e.Current.Name ?? "").StartsWith(n, StringComparison.OrdinalIgnoreCase)));
            if (arrow == null) break;
            Click(arrow, false);
            Until(() => IsShown(Box), 2);
        }
        return Icon(Box);
    }

    /// <summary>Clicks the icon, and looks for a while whether the menu stays.</summary>
    static bool Open(bool isRight)
    {
        for (int i = 0; i < 4; i++)
        {
            AutomationElement icon = ShownIcon();
            if (icon == null) break;
            before = Windows();
            // A hint of Windows that lies over the icon would take the click. It goes when the pointer does.
            Spot spot = Middle(icon);
            SetCursorPos(spot.X, spot.Y);
            Thread.Sleep(150);
            string below = Kind(WindowFromPoint(spot));
            if (below == "Xaml_WindowedPopupClass" || below == "Windows.UI.Core.CoreWindow")
            {
                Console.WriteLine("  simgenin üstünde " + below);
                SetCursorPos(300, 300);
                Thread.Sleep(1500);
                continue;
            }
            Console.WriteLine("      simge " + spot.X + "," + spot.Y + " altta " + below + ", önde " + Kind(GetForegroundWindow()));
            Click(icon, isRight);
            bool isOpen = Until(() => Menu() != IntPtr.Zero, 3);
            if (isOpen) Thread.Sleep(900);
            isOpen = isOpen && Menu() != IntPtr.Zero;
            Check(isOpen, (isRight ? "sağ" : "sol") + " tık: menü açıldı ve açık kaldı" + (isOpen ? "" : ", önde " + Tell(GetForegroundWindow())));
            return isOpen;
        }
        Check(false, "simgeye tıklanamadı");
        return false;
    }

    static IntPtr Menu()
    {
        return before == null ? IntPtr.Zero : Windows().Except(before).FirstOrDefault(w => Find(w, e => e.Current.Name == "Kadraj'dan Çık") != null);
    }

    static void Choose(string name)
    {
        AutomationElement line = Find(Menu(), e => (e.Current.Name ?? "").StartsWith(name));
        Check(line != null, "satır: " + name);
        if (line != null) Click(line, false);
    }

    // ------------------------------------------------------------------ Windows

    static List<IntPtr> Windows()
    {
        List<IntPtr> all = new List<IntPtr>();
        Each each = delegate(IntPtr window, IntPtr data)
        {
            Place place;
            if (IsOurs(window) && IsShown(window) && GetWindowRect(window, out place) && place.Right - place.Left > 20) all.Add(window);
            return true;
        };
        EnumWindows(each, IntPtr.Zero);
        return all;
    }

    static bool IsOurs(IntPtr window)
    {
        uint process;
        GetWindowThreadProcessId(window, out process);
        return process == kadraj.Id;
    }

    static bool IsLarge(IntPtr window)
    {
        Place place;
        return GetWindowRect(window, out place) && place.Right - place.Left > 600;
    }

    static bool IsShown(IntPtr window)
    {
        int cloaked;
        DwmGetWindowAttribute(window, 14, out cloaked, 4);
        return IsWindowVisible(window) && cloaked == 0;
    }

    static string Kind(IntPtr window)
    {
        StringBuilder kind = new StringBuilder(200);
        GetClassName(window, kind, 200);
        return kind.ToString();
    }

    static string Tell(IntPtr window)
    {
        return window == IntPtr.Zero ? "hiçbiri" : IsOurs(window) ? "Kadraj" : Kind(window);
    }

    static void CloseAll()
    {
        for (int i = 0; i < 3; i++)
        {
            foreach (IntPtr w in Windows()) PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero);
            if (!Until(() => Windows().Count == 0, 3)) continue;
            Thread.Sleep(500);
            if (Windows().Count == 0) return;
        }
    }

    static void ToFront(IntPtr window)
    {
        // Above whatever else lies there, or the click goes to that: the console of the machine, folders of other tests.
        SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x13);
        Place place;
        GetWindowRect(window, out place);
        Console.WriteLine("      öne: " + window + " " + Kind(window) + " " + place.Left + "," + place.Top + " tıklanan " + Kind(WindowFromPoint(new Spot { X = (Math.Max(0, place.Left) + place.Right) / 2, Y = Math.Max(0, place.Top) + 14 })) + ", önde " + Kind(GetForegroundWindow()));
        Click((Math.Max(0, place.Left) + place.Right) / 2, Math.Max(0, place.Top) + 14, false);
        if (!Until(() => GetForegroundWindow() == window, 2)) Console.WriteLine("  öne gelmedi, önde " + Tell(GetForegroundWindow()));
        // Windows keeps what one points at in view for a while.
        SetCursorPos(300, 300);
        Thread.Sleep(300);
    }

    static AutomationElement Find(IntPtr window, Func<AutomationElement, bool> isMeant)
    {
        if (window == IntPtr.Zero) return null;
        try
        {
            foreach (AutomationElement e in AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Condition.TrueCondition))
                if (!e.Current.BoundingRectangle.IsEmpty && isMeant(e)) return e;
        }
        catch (ElementNotAvailableException) { }        // it closes just now
        return null;
    }

    // ------------------------------------------------------------------ Mouse and keyboard

    static Spot Middle(AutomationElement e)
    {
        System.Windows.Rect r = e.Current.BoundingRectangle;
        return new Spot { X = (int)(r.X + r.Width / 2), Y = (int)(r.Y + r.Height / 2) };
    }

    static void Click(AutomationElement e, bool isRight)
    {
        Spot spot = Middle(e);
        Click(spot.X, spot.Y, isRight);
    }

    static void Click(int x, int y, bool isRight)
    {
        SetCursorPos(x - 2, y - 1);
        Thread.Sleep(80);
        SetCursorPos(x, y);
        Thread.Sleep(150);
        mouse_event(isRight ? 8u : 2u, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        mouse_event(isRight ? 16u : 4u, 0, 0, 0, IntPtr.Zero);
    }

    static void Press(params byte[] keys)
    {
        foreach (byte k in keys) keybd_event(k, 0, 0, IntPtr.Zero);
        Thread.Sleep(50);
        foreach (byte k in keys.Reverse()) keybd_event(k, 0, 2, IntPtr.Zero);
        Thread.Sleep(200);
    }

    // ------------------------------------------------------------------ What is there

    static bool Until(Func<bool> condition, double seconds)
    {
        Stopwatch clock = Stopwatch.StartNew();
        // A slow computer takes its time.
        while (clock.Elapsed.TotalSeconds < 2 * seconds)
        {
            if (condition()) return true;
            Thread.Sleep(60);
        }
        return false;
    }

    static void Check(bool isGood, string what)
    {
        Console.WriteLine((isGood ? "  tamam  " : "  HATA   ") + what);
        if (isGood) return;
        problems++;
        Shot("hata");
    }

    static void Shot(string name)
    {
        try
        {
            Rectangle all = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            using (Bitmap picture = new Bitmap(all.Width, all.Height))
            {
                using (Graphics g = Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, all.Size);
                picture.Save(Path.Combine(pictures, (++pictureNumber).ToString("00") + "-" + name + ".png"));
            }
        }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
