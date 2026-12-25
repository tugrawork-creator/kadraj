using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.Shield
{
    /// <summary>Tells programs apart, in a way that survives their updates.</summary>
    static class Programs
    {
        /// <summary>Many programs live in a folder that is named after their version.</summary>
        static readonly Regex version = new Regex(@"\d+(\.\d+)+", RegexOptions.CultureInvariant);
        /// <summary>Where the programs that were met lie by now.</summary>
        static readonly Dictionary<string, string> paths = new Dictionary<string, string>();

        /// <summary>
        /// The desktop with its icons, and the taskbar. They belong to the same program as the folders one opens, but whoever
        /// wants to show a folder does not want to show all that lies on the desktop.
        /// </summary>
        public const string TheDesktop = "windows|desktop", TheTaskbar = "windows|taskbar";
        /// <summary>The one window that a stream was begun for: there is nothing else in the picture.</summary>
        public const string TheSource = "windows|source";
        /// <summary>What Windows shows for a moment: other windows while one switches between them, the volume ...</summary>
        const string Passing = "windows|passing";

        /// <summary>Whose window this is; null: Windows does not tell.</summary>
        public static string KeyOf(IntPtr window, uint process)
        {
            string path = CaptureSource.ProgramPath(window);
            if (path != null)
            {
                string key = KeyOf(path);
                if (key.EndsWith("\\explorer.exe", StringComparison.Ordinal))
                {
                    string kind = Desktop.ClassName(window);
                    if (kind == "Progman" || kind == "WorkerW") return TheDesktop;
                    if (kind == "Shell_TrayWnd" || kind == "Shell_SecondaryTrayWnd") return TheTaskbar;
                    // The windows of folders, and what belongs to them: menus, questions, the progress of copying
                    if (kind != "CabinetWClass" && kind != "#32770" && kind != "#32768" && kind != "OperationStatusWindow") return Passing;
                }
                lock (paths) paths[key] = path;
                return key;
            }
            // The frame of any app from the Store, which is not in it yet: which one it is nobody knows now. The shield asks again
            // at every look, and to ask for the name of a process takes Windows longer than two of them.
            if (Desktop.ClassName(window) == "ApplicationFrameWindow") return null;
            // Some games do not let anybody ask them. Their name is known nevertheless.
            try
            {
                using (Process p = Process.GetProcessById((int)process))
                {
                    string key = KeyOf(p.ProcessName + ".exe");
                    return key == "applicationframehost.exe" ? null : key;
                }
            }
            catch (ArgumentException) { }          // has ended
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            return null;
        }

        /// <param name="path">Of the program's file</param>
        public static string KeyOf(string path)
        {
            return version.Replace(path, "*").Replace('/', '\\').ToLowerInvariant();
        }

        /// <summary>The same for a program that is known by its file. Its name and its sign are found by the key from now on.</summary>
        public static string Meet(string path)
        {
            string key = KeyOf(path);
            lock (paths) paths[key] = path;
            return key;
        }

        static readonly string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant() + "\\";

        /// <summary>The desktop, the start menu, what one selects a part of the screen with: they may fill a display, but nobody plays them.</summary>
        public static bool IsOfWindows(string key)
        {
            return key != null && (key.StartsWith("windows|", StringComparison.Ordinal) || key.StartsWith(windows, StringComparison.Ordinal) || key.IndexOf("screenclippinghost", StringComparison.Ordinal) >= 0
                || key.IndexOf("snippingtool", StringComparison.Ordinal) >= 0);
        }

        /// <summary>What comes and goes with Windows itself. Nobody has to be asked about that, as one is about a folder or the editor.</summary>
        public static bool IsPartOfWindows(string key)
        {
            return key != null && (key.StartsWith("windows|", StringComparison.Ordinal) || key.StartsWith(windows + "systemapps\\", StringComparison.Ordinal) || key == windows + "system32\\lockapp.exe");
        }

        static readonly HashSet<string> browsers = new HashSet<string> { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "zen", "librewolf", "arc", "iexplore", "browser" };

        /// <summary>One that shows pages, also when it fills the whole display.</summary>
        public static bool IsBrowser(string key)
        {
            return key != null && browsers.Contains(Path.GetFileNameWithoutExtension(key.Replace('*', '_').Replace('|', '_')));
        }

        /// <summary>A program for the list of those that a stream may show.</summary>
        public sealed class Shown
        {
            public string Key = "", Name = "";
            /// <summary>It has a window now, perhaps in the taskbar.</summary>
            public bool IsOpen;
            /// <summary>Its sign; null: it has none, or nobody knows where it lies.</summary>
            public System.Windows.Media.Imaging.BitmapSource Sign;
        }

        /// <summary>For tests, which must not look at the desktop: what there is instead of the open programs.</summary>
        public static Func<List<Shown>> Open = AllOpen;

        /// <summary>Everybody who has a window that one can switch to, by name; the desktop and the taskbar at the end. Not on the thread of the interface: it takes a moment.</summary>
        static List<Shown> AllOpen()
        {
            uint own = (uint)Process.GetCurrentProcess().Id;
            Dictionary<string, Shown> all = new Dictionary<string, Shown>();
            Desktop.WindowCallback callback = delegate(IntPtr window, IntPtr data)
            {
                uint process = Desktop.ProcessOf(window);
                if (process == own || !CaptureSource.CanBeRecorded(window, true) || Desktop.WindowText(window).Length == 0) return true;
                string key = KeyOf(window, process);
                if (key != null && !IsPartOfWindows(key) && !all.ContainsKey(key)) all[key] = new Shown { Key = key, Name = NameOf(key), Sign = SignOf(key), IsOpen = true };
                return true;
            };
            Desktop.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            List<Shown> sorted = new List<Shown>(all.Values);
            sorted.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            foreach (string key in new[] { TheDesktop, TheTaskbar }) sorted.Add(new Shown { Key = key, Name = NameOf(key), IsOpen = true });
            return sorted;
        }

        /// <summary>For tests, whose programs lie nowhere.</summary>
        internal static Func<string, System.Windows.Media.Imaging.BitmapSource> Sign = SignOf;

        /// <summary>null: it has none, or nobody knows where the program lies. Not on the thread of the interface.</summary>
        static System.Windows.Media.Imaging.BitmapSource SignOf(string key)
        {
            string path;
            lock (paths) if (!paths.TryGetValue(key, out path)) return null;
            return Desktop.SignOf(path, 48);
        }

        /// <summary>A name for the user: the one the program gives itself.</summary>
        public static string NameOf(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            if (key == TheDesktop) return Text.Get("Masaüstü");
            if (key == TheTaskbar) return Text.Get("Görev çubuğu");
            if (key == Passing) return "Windows";
            string path;
            lock (paths) if (!paths.TryGetValue(key, out path)) path = key;
            string name = path.IndexOf('*') < 0 && File.Exists(path) ? CaptureSource.NameOfProgram(path) : "";
            return name.Length > 0 ? name : Path.GetFileNameWithoutExtension(path.Replace('*', '_'));
        }
    }
}
