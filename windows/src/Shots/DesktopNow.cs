using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.Shots
{
    /// <summary>What lies on the displays at one moment.</summary>
    sealed class DesktopNow
    {
        public sealed class Window
        {
            public IntPtr Handle;
            public RectI Bounds;
            string program;

            /// <summary>The name of its program; may be empty. Has to be read from the disk.</summary>
            public string Program
            {
                get { return program ?? (program = CaptureSource.Window(Handle).Program); }
                set { program = value; }
            }
        }

        public List<CaptureSource> Displays = new List<CaptureSource>();
        /// <summary>From the front to the back</summary>
        public List<Window> Windows = new List<Window>();
        public Desktop.PointI Pointer;
        /// <summary>The window in front if it is something like a game, see ShotRules.IsFullScreen; otherwise null.</summary>
        public Window Game;
        /// <summary>The display it covers</summary>
        public CaptureSource GameDisplay;

        /// <summary>Takes a few milliseconds. Any thread.</summary>
        public static DesktopNow Look()
        {
            DesktopNow now = new DesktopNow { Displays = CaptureSource.Displays() };
            Desktop.GetCursorPos(out now.Pointer);
            IntPtr game = GameInFront();
            if (game != IntPtr.Zero)
            {
                IntPtr monitor = Desktop.MonitorFromWindow(game, 2);
                now.GameDisplay = now.Displays.Find(delegate(CaptureSource s) { return s.Handle == monitor; });
                if (now.GameDisplay != null) now.Game = new Window { Handle = game, Bounds = now.GameDisplay.Bounds };
            }
            Desktop.WindowCallback callback = delegate(IntPtr window, IntPtr data)
            {
                RectI bounds;
                if (CanBeMeant(window) && Desktop.VisibleBounds(window, out bounds)) now.Windows.Add(new Window { Handle = window, Bounds = bounds });
                return true;
            };
            Desktop.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            return now;
        }

        /// <summary>What one sees and can point at. Many programs lay invisible windows over the whole display.</summary>
        static bool CanBeMeant(IntPtr window)
        {
            if (!Desktop.IsWindowVisible(window) || Desktop.IsIconic(window) || Desktop.IsCloaked(window)) return false;
            string kind = Desktop.ClassName(window);
            if (kind == "Progman" || kind == "WorkerW") return false;       // the desktop itself
            const string menu = "#32768";
            long style = Desktop.GetWindowLongPtr(window, Desktop.ExStyle).ToInt64();
            if (kind == menu || kind == "Shell_TrayWnd" || kind == "Shell_SecondaryTrayWnd") return true;
            if ((style & Desktop.Transparent) != 0 || (style & Desktop.NoActivate) != 0 && (style & Desktop.AppWindow) == 0) return false;
            // Our own signs are on the display, but not in the picture.
            uint affinity;
            return !Desktop.GetWindowDisplayAffinity(window, out affinity) || affinity == 0;
        }

        /// <summary>For the automatic tests: a window that is taken for the game in front.</summary>
        public static IntPtr RobotGame;

        /// <summary>Quick enough to be asked now and then.</summary>
        public static IntPtr GameInFront()
        {
            if (RobotGame != IntPtr.Zero) return RobotGame;
            IntPtr front = Desktop.GetForegroundWindow();
            if (front == IntPtr.Zero || Desktop.IsIconic(front)) return IntPtr.Zero;
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            RectI bounds;
            if (!Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(front, 2), ref info) || !Desktop.GetWindowRect(front, out bounds)) return IntPtr.Zero;
            bool hasTitleBar = (Desktop.GetWindowLongPtr(front, Desktop.Style).ToInt64() & Desktop.Caption) == Desktop.Caption;
            if (!ShotRules.IsFullScreen(bounds, info.Bounds, hasTitleBar)) return IntPtr.Zero;
            return IsOfWindows(Desktop.ProgramOf(Desktop.ProcessOf(front))) ? IntPtr.Zero : front;
        }

        /// <summary>The desktop, the start menu and the like may cover a display, too. Games from the Store live in a frame of Windows.</summary>
        static bool IsOfWindows(string program)
        {
            if (program == null) return false;          // a game that keeps others out
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return program.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(program).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The program on most of this area, for the name of the picture; empty = several, or none.</summary>
        public string ProgramIn(RectI area)
        {
            Desktop.PointI middle = new Desktop.PointI((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
            Window top = Windows.FirstOrDefault(delegate(Window w)
            {
                return middle.X >= w.Bounds.Left && middle.X < w.Bounds.Right && middle.Y >= w.Bounds.Top && middle.Y < w.Bounds.Bottom;
            });
            if (top == null) return "";
            RectI part = ShotRules.Common(top.Bounds, area);
            bool isMost = (long)part.Width * part.Height * 10 >= (long)area.Width * area.Height * 6;
            return isMost ? top.Program : "";
        }
    }
}
