using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Kadraj.App;
using Kadraj.Interop;

namespace Kadraj.Capture
{
    /// <summary>A display or a window that can be recorded.</summary>
    sealed class CaptureSource
    {
        public bool IsWindow;
        /// <summary>HMONITOR or HWND</summary>
        public IntPtr Handle;
        /// <summary>The name of the display or the title of the window.</summary>
        public string Title = "";
        /// <summary>The program a window belongs to; may be empty.</summary>
        public string Program = "";
        /// <summary>Finds the display again after a restart ("\\.\DISPLAY1").</summary>
        public string Device = "";
        /// <summary>
        /// What Windows calls the monitor at its connector: still the same after it was away, and never that of another one, also
        /// if both are of the same model. Empty if Windows does not tell.
        /// </summary>
        public string Identity = "";
        /// <summary>The title is the name of the monitor, and not only its place in the list ("Ekran 2").</summary>
        public bool IsNamed;
        /// <summary>The identities of the displays that were there besides this one.</summary>
        string[] others = new string[0];
        double lastScale = 1;
        /// <summary>Where it was on the desktop when the list was made, in pixels.</summary>
        public RectI Bounds;
        public bool IsPrimary;

        /// <summary>1 = 96 dpi</summary>
        public double Scale
        {
            get
            {
                uint x, y;
                if (IsWindow) return Math.Max(96, Desktop.GetDpiForWindow(Handle)) / 96.0;
                // While a display is away it is as large as it was.
                if (Desktop.GetDpiForMonitor(Handle, 0, out x, out y) >= 0) lastScale = x / 96.0;
                return lastScale;
            }
        }

        /// <summary>The whole display, also for a window on it.</summary>
        public RectI Display
        {
            get
            {
                Desktop.MonitorInfo info = new Desktop.MonitorInfo();
                info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
                return Desktop.GetMonitorInfo(Monitor, ref info) ? info.Bounds : new RectI();
            }
        }

        /// <summary>
        /// Where it is now: windows are moved, displays change their resolution or their place beside the others. Leaves the
        /// given rectangle alone if that cannot be told, for example of a minimized window.
        /// </summary>
        public void Locate(ref RectI place)
        {
            RectI now;
            if (!IsWindow) now = Display;
            else if (!Desktop.VisibleBounds(Handle, out now) || Desktop.IsIconic(Handle)) return;
            if (now.Width > 0 && now.Height > 0) place = now;
        }

        /// <summary>False once the window has been closed or the display unplugged.</summary>
        public bool Exists
        {
            get
            {
                if (IsWindow) return Desktop.IsWindow(Handle);
                Desktop.MonitorInfo info = new Desktop.MonitorInfo();
                info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
                return Desktop.GetMonitorInfo(Handle, ref info);
            }
        }

        /// <summary>What stands in the list.</summary>
        public string Name
        {
            get
            {
                if (!IsWindow) return Title;
                return Program.Length == 0 || Program == Title ? Title : Program + " — " + Title;
            }
        }

        // ------------------------------------------------------------------ Displays

        /// <summary>The main display first, then from left to right.</summary>
        public static List<CaptureSource> Displays()
        {
            Dictionary<string, DisplayDetails> details = DisplayDetails.All();
            List<CaptureSource> all = new List<CaptureSource>();
            Desktop.MonitorCallback callback = delegate(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data)
            {
                Desktop.MonitorInfo info = new Desktop.MonitorInfo();
                info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
                if (!Desktop.GetMonitorInfo(monitor, ref info)) return true;
                CaptureSource s = new CaptureSource { Handle = monitor, Device = info.Device, Bounds = info.Bounds, IsPrimary = (info.Flags & 1) != 0 };
                DisplayDetails d;
                if (details.TryGetValue(info.Device, out d))
                {
                    s.Title = d.IsInternal ? Text.Get("Yerleşik Ekran") : d.Name;
                    s.IsNamed = s.Title.Length > 0;
                    s.Identity = d.Path;
                }
                all.Add(s);
                return true;
            };
            Desktop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            all.Sort(delegate(CaptureSource a, CaptureSource b)
            {
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                int c = a.Bounds.Left.CompareTo(b.Bounds.Left);
                return c != 0 ? c : a.Bounds.Top.CompareTo(b.Bounds.Top);
            });
            for (int i = 0; i < all.Count; i++) if (all[i].Title.Length == 0) all[i].Title = Text.Format("Ekran %lld", i + 1);
            Introduce(all);
            return all;
        }

        /// <summary>Tells every display which others are there.</summary>
        public static void Introduce(List<CaptureSource> all)
        {
            foreach (CaptureSource s in all) s.others = all.FindAll(o => o != s).ConvertAll(o => o.Identity).ToArray();
        }

        /// <summary>This display in a list that was made later; null = it is not there, or nobody can tell which one it is.</summary>
        public CaptureSource Among(List<CaptureSource> all)
        {
            if (Identity.Length == 0) return all.Find(s => s.Device == Device && s.Title == Title);
            CaptureSource same = all.Find(s => s.Identity == Identity);
            if (same != null || !IsNamed) return same;
            // At another connector it has got another identity. One of the same model that was there before is not the one.
            List<CaptureSource> moved = all.FindAll(s => s.IsNamed && s.Title == Title && s.Identity.Length > 0 && Array.IndexOf(others, s.Identity) < 0);
            return moved.Count == 1 ? moved[0] : null;
        }

        /// <summary>The display on which most of the window is; or the source itself.</summary>
        public IntPtr Monitor
        {
            get { return IsWindow ? Desktop.MonitorFromWindow(Handle, 2) : Handle; }
        }

        /// <summary>
        /// The same display as it is now; null = it is not there any more. Windows gives displays other handles when one of
        /// them goes off or on, and that they do by themselves whenever nobody has been there for a while. A window keeps its
        /// handle: whether it is still open is another question.
        /// </summary>
        public CaptureSource Again()
        {
            if (IsWindow || Exists) return this;
            // By now the name of the device could stand for another display, and nobody has chosen to show that one.
            List<CaptureSource> all = Displays();
            CaptureSource same = Among(all);
            if (same != null || Identity.Length > 0) return same;
            List<CaptureSource> named = all.FindAll(delegate(CaptureSource s) { return s.Title == Title; });
            return named.Count == 1 ? named[0] : null;
        }

        /// <summary>
        /// False: it is not there. A display that was away for a moment has got another handle; whoever has this source finds
        /// it under that one from now on. Only for who records it, see ScreenRecorder.IsThere.
        /// </summary>
        public bool Renew()
        {
            if (Exists) return true;
            CaptureSource now = IsWindow ? null : Among(Displays());
            if (now == null) return false;
            List<string> known = new List<string>(others);
            known.AddRange(now.others);
            known.RemoveAll(o => o == now.Identity);
            others = known.ToArray();
            Identity = now.Identity;
            Device = now.Device;
            Handle = now.Handle;
            return true;
        }

        // ------------------------------------------------------------------ Windows

        static readonly Dictionary<string, string> programNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Windows that one would want to record, sorted by program and title. Not our own.</summary>
        public static List<CaptureSource> Windows()
        {
            uint own = (uint)Process.GetCurrentProcess().Id;
            List<CaptureSource> all = new List<CaptureSource>();
            Desktop.WindowCallback callback = delegate(IntPtr window, IntPtr data)
            {
                if (!CanBeRecorded(window) || Desktop.ProcessOf(window) == own) return true;
                RectI bounds;
                string title = Desktop.WindowText(window).Trim();
                if (title.Length == 0 || !Desktop.VisibleBounds(window, out bounds) || bounds.Width < 100 || bounds.Height < 100) return true;
                all.Add(new CaptureSource { IsWindow = true, Handle = window, Title = title, Program = ProgramName(window), Bounds = bounds });
                return true;
            };
            Desktop.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            all.Sort(delegate(CaptureSource a, CaptureSource b)
            {
                int c = string.Compare(a.Program, b.Program, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
            });
            return all;
        }

        public static CaptureSource Window(IntPtr handle)
        {
            CaptureSource s = new CaptureSource { IsWindow = true, Handle = handle, Title = Desktop.WindowText(handle).Trim(), Program = ProgramName(handle) };
            Desktop.VisibleBounds(handle, out s.Bounds);
            return s;
        }

        /// <param name="isAway">Also one that waits in the taskbar</param>
        public static bool CanBeRecorded(IntPtr window, bool isAway = false)
        {
            const uint owner = 4;
            if (!Desktop.IsWindowVisible(window) || !isAway && Desktop.IsIconic(window) || Desktop.IsCloaked(window)) return false;
            long style = Desktop.GetWindowLongPtr(window, Desktop.ExStyle).ToInt64();
            if ((style & Desktop.ToolWindow) != 0) return false;
            // Those that one cannot switch to: some versions of Windows do not let them be recorded.
            if ((Desktop.GetWindow(window, owner) != IntPtr.Zero || (style & Desktop.NoActivate) != 0) && (style & Desktop.AppWindow) == 0) return false;
            uint affinity;
            if (Desktop.GetWindowDisplayAffinity(window, out affinity) && affinity != 0) return false;
            string kind = Desktop.ClassName(window);
            return kind != "Progman" && kind != "WorkerW" && kind != "Shell_TrayWnd";
        }

        /// <summary>The name a program gives itself.</summary>
        static string ProgramName(IntPtr window)
        {
            string path = ProgramPath(window);
            return path == null ? "" : NameOfProgram(path);
        }

        /// <summary>The file of the program that a window belongs to; null if Windows does not tell.</summary>
        public static string ProgramPath(IntPtr window)
        {
            uint process = Desktop.ProcessOf(window);
            string path = Desktop.ProgramOf(process);
            if (path != null && Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Apps from the Store live in a window of Windows; their own is inside it.
                uint inner = 0;
                Desktop.WindowCallback find = delegate(IntPtr child, IntPtr data)
                {
                    uint p = Desktop.ProcessOf(child);
                    if (p == process) return true;
                    inner = p;
                    return false;
                };
                Desktop.EnumChildWindows(window, find, IntPtr.Zero);
                GC.KeepAlive(find);
                path = inner != 0 ? Desktop.ProgramOf(inner) : null;
            }
            return path;
        }

        /// <summary>The name that stands in the file of a program, or the one of the file.</summary>
        public static string NameOfProgram(string path)
        {
            lock (programNames)
            {
                string name;
                if (programNames.TryGetValue(path, out name)) return name;
                name = "";
                try
                {
                    name = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
                programNames[path] = name;
                return name;
            }
        }
    }

    /// <summary>What Windows knows about a display beyond its place.</summary>
    sealed class DisplayDetails
    {
        public string Name = "";
        /// <summary>See CaptureSource.Identity</summary>
        public string Path = "";
        public bool IsInternal;
        /// <summary>The display shows more than ordinary colours (HDR or a wide gamut).</summary>
        public bool IsAdvanced;
        /// <summary>How bright ordinary white is there, as a multiple of 80 nits.</summary>
        public double White = 1;

        /// <summary>By device name ("\\.\DISPLAY1"). Empty if Windows does not answer.</summary>
        public static Dictionary<string, DisplayDetails> All()
        {
            const uint activePaths = 2;
            Dictionary<string, DisplayDetails> all = new Dictionary<string, DisplayDetails>();
            uint pathCount, modeCount;
            if (Desktop.GetDisplayConfigBufferSizes(activePaths, out pathCount, out modeCount) != 0) return all;
            Desktop.DisplayPath[] paths = new Desktop.DisplayPath[pathCount];
            Desktop.DisplayMode[] modes = new Desktop.DisplayMode[modeCount];
            if (Desktop.QueryDisplayConfig(activePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0) return all;
            for (int i = 0; i < pathCount; i++)
            {
                Desktop.DisplayPath p = paths[i];
                byte[] source = Ask(1, 84, p.SourceAdapter, p.SourceId), target = Ask(2, 420, p.TargetAdapter, p.TargetId);
                if (source == null) continue;
                DisplayDetails d = new DisplayDetails();
                if (target != null)
                {
                    uint technology = BitConverter.ToUInt32(target, 24);
                    d.IsInternal = technology == 0x80000000 || technology == 6 || technology == 11 || technology == 13;
                    d.Name = TextAt(target, 36, 128);
                    d.Path = TextAt(target, 164, 256);
                }
                byte[] color = Ask(9, 32, p.TargetAdapter, p.TargetId);
                d.IsAdvanced = color != null && (BitConverter.ToUInt32(color, 20) & 2) != 0;
                byte[] white = Ask(11, 24, p.TargetAdapter, p.TargetId);
                if (white != null) d.White = Math.Max(1, BitConverter.ToUInt32(white, 20) / 1000.0);
                string device = TextAt(source, 20, 64);
                if (!all.ContainsKey(device)) all.Add(device, d);
            }
            return all;
        }

        public static DisplayDetails Of(IntPtr monitor)
        {
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            DisplayDetails d;
            if (Desktop.GetMonitorInfo(monitor, ref info) && All().TryGetValue(info.Device, out d)) return d;
            return new DisplayDetails();
        }

        static byte[] Ask(uint question, int size, long adapter, uint id)
        {
            byte[] b = new byte[size];
            BitConverter.GetBytes(question).CopyTo(b, 0);
            BitConverter.GetBytes(size).CopyTo(b, 4);
            BitConverter.GetBytes(adapter).CopyTo(b, 8);
            BitConverter.GetBytes(id).CopyTo(b, 16);
            return Desktop.DisplayConfigGetDeviceInfo(b) == 0 ? b : null;
        }

        static string TextAt(byte[] b, int offset, int length)
        {
            string s = Encoding.Unicode.GetString(b, offset, length);
            int end = s.IndexOf('\0');
            return (end >= 0 ? s.Substring(0, end) : s).Trim();
        }
    }
}
