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
            // Some games do not let anybody ask them. Their name is known nevertheless.
            try
            {
                using (Process p = Process.GetProcessById((int)process)) return KeyOf(p.ProcessName + ".exe");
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

        static readonly HashSet<string> browsers = new HashSet<string> { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "zen", "librewolf", "arc", "iexplore", "browser" };

        /// <summary>One that shows pages, also when it fills the whole display.</summary>
        public static bool IsBrowser(string key)
        {
            return key != null && browsers.Contains(Path.GetFileNameWithoutExtension(key.Replace('*', '_').Replace('|', '_')));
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
