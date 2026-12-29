using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Kadraj.Interop
{
    /// <summary>Displays, windows, mouse and keyboard.</summary>
    static class Desktop
    {
        public delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        public delegate bool WindowCallback(IntPtr window, IntPtr data);
        public delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr w, IntPtr l);

        // ------------------------------------------------------------------ Displays

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MonitorInfo
        {
            public int Size;
            public RectI Bounds, WorkArea;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr MonitorFromPoint(PointI point, uint flags);

        [DllImport("shcore.dll", ExactSpelling = true)]
        public static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out, MarshalAs(UnmanagedType.LPArray)] DisplayPath[] path,
            ref uint modes, [Out, MarshalAs(UnmanagedType.LPArray)] DisplayMode[] mode, IntPtr topology);

        /// <summary>The buffer begins with type, size, adapter and id, see DISPLAYCONFIG_DEVICE_INFO_HEADER.</summary>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int DisplayConfigGetDeviceInfo([In, Out, MarshalAs(UnmanagedType.LPArray)] byte[] info);

        [StructLayout(LayoutKind.Sequential)]
        public struct DisplayPath
        {
            public long SourceAdapter;
            public uint SourceId, SourceMode, SourceStatus;
            public uint TargetAdapterLow, TargetAdapterHigh, TargetId, TargetMode, Technology, Rotation, Scaling, RateNumerator,
                RateDenominator, ScanLine, Available, TargetStatus, Flags;

            public long TargetAdapter { get { return (long)TargetAdapterHigh << 32 | TargetAdapterLow; } }
        }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        public struct DisplayMode
        {
            public uint Kind;
        }

        // ------------------------------------------------------------------ Windows

        public const int Style = -16, ExStyle = -20;
        /// <summary>Of Style: the window has a title bar.</summary>
        public const long Caption = 0xC00000;
        public const long ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000, Layered = 0x80000, Transparent = 0x20, AlwaysOnTop = 0x8;

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool EnumWindows(WindowCallback callback, IntPtr data);

        /// <summary>The next window below this one (or below all, or the top one for zero), of all there are; the kind and the title may be null. GetLastWin32Error tells why there is none.</summary>
        [DllImport("user32.dll", EntryPoint = "FindWindowExW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr data);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool IsWindow(IntPtr window);

        /// <summary>False: another window of the program waits for an answer first.</summary>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool IsWindowEnabled(IntPtr window);

        /// <summary>The one of the windows above it that was used last; if there is none, it is the same one.</summary>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetLastActivePopup(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
        static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

        /// <summary>As with the button in its corner. It may take its time, or say no.</summary>
        public static void AskToClose(IntPtr window)
        {
            const uint close = 0x10;
            PostMessage(window, close, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true)]
        public static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true)]
        public static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll", EntryPoint = "GetWindowTextW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr window, StringBuilder text, int size);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr window, StringBuilder text, int size);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool GetWindowRect(IntPtr window, out RectI rect);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetForegroundWindow();

        /// <summary>Gives another process the right to come to the front, as long as the user does nothing else.</summary>
        /// <param name="process">-1 = whoever wants to</param>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool AllowSetForegroundWindow(int process);

        public delegate void WindowEvent(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEvent callback, uint process, uint thread, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool UnhookWinEvent(IntPtr hook);

        /// <summary>Tells the calling thread, which has to take care of its messages, whenever another window comes to the front.</summary>
        /// <param name="callback">Has to be kept alive until UnhookWinEvent.</param>
        public static IntPtr WatchForeground(WindowEvent callback)
        {
            const uint foreground = 3, outOfContext = 0;
            return SetWinEventHook(foreground, foreground, IntPtr.Zero, callback, 0, 0, outOfContext);
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr WindowFromPoint(PointI point);

        /// <param name="kind">2 = the window itself, without the parts it is made of; 3 = the one that all of them belong to, with its questions</param>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetAncestor(IntPtr window, uint kind);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

        /// <summary>LOAD_LIBRARY_SEARCH_SYSTEM32: DLLs that are named without a folder come from System32 only.</summary>
        public const uint SearchSystem32 = 0x800;

        [DllImport("kernel32.dll", ExactSpelling = true)]
        public static extern bool SetDefaultDllDirectories(uint flags);

        /// <summary>The window stays visible on the display, but is in no recording. False: Windows refuses that.</summary>
        public static bool HideFromCapture(IntPtr window)
        {
            return SetWindowDisplayAffinity(window, 0x11);
        }

        static readonly Lazy<bool> canHideLayered = new Lazy<bool>(delegate
        {
            if (Environment.GetEnvironmentVariable("KADRAJ_GLASS") == "1") return false;
            // Never shown. Windows gives the same answer as for one that is.
            const uint layered = 0x80000, toolWindow = 0x80, popup = 0x80000000;
            IntPtr window = CreateWindowExW(layered | toolWindow, "Static", "", popup, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero) return true;
            bool can = HideFromCapture(window);
            DestroyWindow(window);
            return can;
        });

        /// <summary>
        /// Whether that is also possible with windows that WPF makes transparent (AllowsTransparency), tooltips and menus among
        /// them. Windows Server 2022 refuses it, and being that close to it Windows 10 probably does as well.
        /// </summary>
        public static bool CanHideLayered { get { return canHideLayered.Value; } }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr CreateWindowExW(uint exStyle, string kind, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        struct BlurBehind
        {
            public uint Flags;
            public int Enable;
            public IntPtr Region;
            public int OnMaximized;
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmEnableBlurBehindWindow(IntPtr window, ref BlurBehind blur);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool DeleteObject(IntPtr item);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);

        /// <summary>What is below shines through where the window draws nothing, though it is not a layered one.</summary>
        public static void MakeGlass(IntPtr window)
        {
            // Asked to blur what lies behind no part of the window, Windows blurs nothing, but respects its transparency.
            const uint enable = 1, blurRegion = 2;
            IntPtr nothing = CreateRectRgn(0, 0, -1, -1);
            BlurBehind b = new BlurBehind { Flags = enable | blurRegion, Enable = 1, Region = nothing };
            DwmEnableBlurBehindWindow(window, ref b);
            DeleteObject(nothing);
        }

        /// <summary>The window is only there, or nowhere; everywhere else clicks go to what is below. In pixels of the window.</summary>
        public static void CutTo(IntPtr window, RectI area, int corner)
        {
            // The right and lower edge of a round one do not belong to it. Windows keeps the region.
            bool isNowhere = area.Width <= 0 || area.Height <= 0;
            SetWindowRgn(window, isNowhere ? CreateRectRgn(0, 0, 0, 0) : CreateRoundRectRgn(area.Left, area.Top, area.Right + 1, area.Bottom + 1, 2 * corner, 2 * corner), true);
        }

        /// <summary>From now on it is in recordings and screenshots again.</summary>
        public static void ShowToCapture(IntPtr window)
        {
            SetWindowDisplayAffinity(window, 0);
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        public static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, uint size);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        public static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out RectI value, uint size);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        public static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, uint size);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

        public static string WindowText(IntPtr window)
        {
            StringBuilder b = new StringBuilder(512);
            GetWindowText(window, b, b.Capacity);
            return b.ToString();
        }

        public static string ClassName(IntPtr window)
        {
            StringBuilder b = new StringBuilder(256);
            GetClassName(window, b, b.Capacity);
            return b.ToString();
        }

        public static uint ProcessOf(IntPtr window)
        {
            uint id;
            GetWindowThreadProcessId(window, out id);
            return id;
        }

        public struct ProcessEntry
        {
            public uint Parent;
            /// <summary>Of its file, in small letters</summary>
            public string Name;
        }

        /// <summary>Whether a process was started by the other one, or by one that this has started.</summary>
        public static bool IsBelow(Dictionary<uint, ProcessEntry> running, uint process, uint above)
        {
            for (int i = 0; i < 32; i++)
            {
                ProcessEntry e;
                if (!running.TryGetValue(process, out e) || e.Parent == process) return false;
                if (e.Parent == above) return true;
                process = e.Parent;
            }
            return false;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry32
        {
            public uint Size, Usage, Process;
            public IntPtr Heap;
            public uint Module, Threads, Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);
        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

        /// <summary>
        /// All processes there are now, and who has started them. That one may be gone, and its number belong to another by now.
        /// Windows needs a while for it, with hundreds of them more than a tenth of a second of a processor.
        /// </summary>
        public static Dictionary<uint, ProcessEntry> Processes()
        {
            const uint processes = 2;
            Dictionary<uint, ProcessEntry> all = new Dictionary<uint, ProcessEntry>();
            IntPtr snapshot = CreateToolhelp32Snapshot(processes, 0);
            if (snapshot == new IntPtr(-1)) return all;
            ProcessEntry32 e = new ProcessEntry32();
            e.Size = (uint)Marshal.SizeOf(typeof(ProcessEntry32));
            for (bool any = Process32First(snapshot, ref e); any; any = Process32Next(snapshot, ref e))
                all[e.Process] = new ProcessEntry { Parent = e.Parent, Name = (e.File ?? "").ToLowerInvariant() };
            CloseHandle(snapshot);
            return all;
        }

        /// <summary>Whether a process has ended. No as well if Windows does not tell.</summary>
        public static bool IsGone(uint process)
        {
            const uint synchronize = 0x100000;
            const int noSuchProcess = 87;
            IntPtr handle = OpenProcess(synchronize, false, process);
            if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == noSuchProcess;
            bool isGone = WaitForSingleObject(handle, 0) == 0;
            CloseHandle(handle);
            return isGone;
        }

        /// <summary>The program file of a process; null if Windows does not tell.</summary>
        public static string ProgramOf(uint process)
        {
            const uint queryLimited = 0x1000;
            IntPtr handle = OpenProcess(queryLimited, false, process);
            if (handle == IntPtr.Zero) return null;
            StringBuilder b = new StringBuilder(1024);
            uint size = (uint)b.Capacity;
            bool ok = QueryFullProcessImageName(handle, 0, b, ref size);
            CloseHandle(handle);
            return ok ? b.ToString() : null;
        }

        /// <summary>What one sees of a window, without its invisible frame and shadow. Pixels of the desktop.</summary>
        public static bool VisibleBounds(IntPtr window, out RectI bounds)
        {
            const uint extendedFrameBounds = 9;
            return DwmGetWindowAttribute(window, extendedFrameBounds, out bounds, 16) >= 0 && bounds.Width > 0 && bounds.Height > 0;
        }

        /// <summary>Hidden by Windows although it counts as visible: on another virtual desktop, a sleeping app ...</summary>
        public static bool IsCloaked(IntPtr window)
        {
            const uint cloaked = 14;
            int value;
            return DwmGetWindowAttribute(window, cloaked, out value, 4) >= 0 && value != 0;
        }

        // ------------------------------------------------------------------ Mouse and keyboard

        [StructLayout(LayoutKind.Sequential)]
        public struct PointI
        {
            public int X, Y;

            public PointI(int x, int y)
            {
                X = x;
                Y = y;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RawInputDevice
        {
            public ushort UsagePage, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        /// <summary>RAWINPUT for 64 bit programs: the header and, over each other, the mouse and the keyboard.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public struct RawInput
        {
            [FieldOffset(0)] public uint Kind;
            [FieldOffset(4)] public uint Size;
            [FieldOffset(28)] public ushort MouseButtons;
            [FieldOffset(24)] public ushort ScanCode;
            [FieldOffset(26)] public ushort KeyFlags;
            [FieldOffset(30)] public ushort VirtualKey;
        }

        public const uint InputMessage = 0xFF, RawMouse = 0, RawKeyboard = 1;
        public const uint InputSink = 0x100, RemoveDevice = 1;

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool RegisterRawInputDevices([In, MarshalAs(UnmanagedType.LPArray)] RawInputDevice[] devices, uint count, uint size);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int GetRawInputData(IntPtr input, uint command, out RawInput data, ref uint size, uint headerSize);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool GetCursorPos(out PointI point);

        [DllImport("user32.dll")]
        static extern int GetMessagePos();

        /// <summary>
        /// Where the pointer was when that happened which this thread is just being told about. It may be somewhere else by now.
        /// </summary>
        public static PointI PointerOfMessage
        {
            get
            {
                int p = GetMessagePos();
                return new PointI((short)(p & 0xFFFF), (short)(p >> 16));
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool SetCursorPos(int x, int y);

        [StructLayout(LayoutKind.Sequential)]
        struct PointerInfo
        {
            public int Size, Flags;
            public IntPtr Cursor;
            public PointI Position;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool GetCursorInfo(ref PointerInfo info);

        [StructLayout(LayoutKind.Sequential)]
        struct MouseKeys
        {
            public int Size, Flags, MaxSpeed, TimeToMaxSpeed, CtrlSpeed, Reserved1, Reserved2;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
        static extern bool MouseKeysInfo(int action, int size, ref MouseKeys value, int change);

        /// <summary>
        /// A desktop without a mouse draws no pointer, unless the number pad may move it ("mouse keys"). Only a test
        /// wants that. Returns whether it was on before, so that it can be put back.
        /// </summary>
        public static bool MovePointerByKeys(bool on)
        {
            MouseKeys keys = new MouseKeys();
            keys.Size = Marshal.SizeOf(typeof(MouseKeys));
            if (!MouseKeysInfo(0x36, keys.Size, ref keys, 0)) return on;
            bool was = (keys.Flags & 1) != 0;
            keys.Flags = on ? keys.Flags | 3 : keys.Flags & ~1;
            MouseKeysInfo(0x37, keys.Size, ref keys, 0);
            return was;
        }

        /// <summary>Whether Windows draws a pointer at the moment. A desktop without a mouse has none.</summary>
        public static bool IsPointerShown()
        {
            PointerInfo info = new PointerInfo();
            info.Size = Marshal.SizeOf(typeof(PointerInfo));
            return GetCursorInfo(ref info) && (info.Flags & 1) != 0;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW", ExactSpelling = true)]
        public static extern uint MapVirtualKey(uint code, uint kind);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern int GetKeyboardLayoutList(int size, [Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[] layouts);

        /// <summary>The keyboard layouts between which the user can switch.</summary>
        public static IntPtr[] KeyboardLayouts
        {
            get
            {
                IntPtr[] all = new IntPtr[Math.Max(1, GetKeyboardLayoutList(0, null))];
                int count = GetKeyboardLayoutList(all.Length, all);
                Array.Resize(ref all, Math.Min(count, all.Length));
                return all;
            }
        }

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW", ExactSpelling = true)]
        static extern uint MapVirtualKeyEx(uint code, uint kind, IntPtr layout);

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int ToUnicodeEx(uint key, uint scanCode, [In, MarshalAs(UnmanagedType.LPArray)] byte[] keys, StringBuilder text, int size, uint flags, IntPtr layout);

        /// <summary>
        /// What Ctrl+Alt (AltGr) and this key write in a layout: "@" for Q in Turkish; "" = nothing. As a shortcut it would take
        /// that sign away from all programs.
        /// </summary>
        public static string WrittenWithAltGr(char key, IntPtr layout)
        {
            const uint keepState = 4;           // or half an accent would remain for the next key
            byte[] keys = new byte[256];
            const byte down = 0x80;
            keys[0x11] = keys[0x12] = keys[0xA2] = keys[0xA5] = down;       // Ctrl, Alt, the left Ctrl and the right Alt
            StringBuilder text = new StringBuilder(8);
            int count = ToUnicodeEx(key, MapVirtualKeyEx(key, 0, layout), keys, text, text.Capacity, keepState, layout);
            if (count == 0) return "";
            string written = text.ToString();
            return written.Length > 0 && written[0] < ' ' ? "" : written;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool UnregisterHotKey(IntPtr window, int id);

        // ------------------------------------------------------------------ A thread with messages of its own

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WindowClass
        {
            public uint Style;
            public IntPtr Procedure;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background;
            public string Menu, Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Message
        {
            public IntPtr Window;
            public uint Id;
            public IntPtr W, L;
            public uint Time;
            public PointI Point;
        }

        public static readonly IntPtr MessageOnly = new IntPtr(-3);

        [DllImport("user32.dll", EntryPoint = "RegisterClassW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern ushort RegisterClass(ref WindowClass c);

        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW", ExactSpelling = true)]
        public static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);

        [DllImport("user32.dll", EntryPoint = "PeekMessageW", ExactSpelling = true)]
        public static extern bool PeekMessage(out Message message, IntPtr window, uint first, uint last, uint remove);

        [DllImport("user32.dll", EntryPoint = "DispatchMessageW", ExactSpelling = true)]
        public static extern IntPtr DispatchMessage(ref Message message);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern uint MsgWaitForMultipleObjectsEx(uint count, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] handles, uint milliseconds, uint wakeMask, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWaitableTimerEx(IntPtr security, string name, uint flags, uint access);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);

        /// <summary>A timer that is exact to about half a millisecond; ordinary waiting is only exact to 15.</summary>
        public static IntPtr CreateExactTimer()
        {
            const uint highResolution = 2, all = 0x1F0003;
            IntPtr timer = CreateWaitableTimerEx(IntPtr.Zero, null, highResolution, all);
            return timer != IntPtr.Zero ? timer : CreateWaitableTimerEx(IntPtr.Zero, null, 0, all);
        }

        /// <param name="delay">100 ns units</param>
        public static void SetTimer(IntPtr timer, long delay)
        {
            long due = -Math.Max(1, delay);
            SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
        }

        // ------------------------------------------------------------------ Power, files

        /// <summary>Keeps the computer and its display on as long as the calling thread lives; false = no longer.</summary>
        public static void KeepAwake(bool on, bool display = true)
        {
            const uint continuous = 0x80000000, system = 1, screen = 2;
            SetThreadExecutionState(on ? continuous | system | (display ? screen : 0) : continuous);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FlashInfo
        {
            public int Size;
            public IntPtr Window;
            public uint Flags, Count, Interval;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool FlashWindowEx(ref FlashInfo info);

        /// <summary>The button in the taskbar asks for attention until the window is in front.</summary>
        public static void Flash(IntPtr window)
        {
            const uint taskbar = 2, untilInFront = 12;
            FlashInfo info = new FlashInfo { Window = window, Flags = taskbar | untilInFront, Count = 3 };
            info.Size = Marshal.SizeOf(typeof(FlashInfo));
            FlashWindowEx(ref info);
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern uint SetThreadExecutionState(uint flags);

        [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool GetDiskFreeSpaceEx(string folder, out ulong available, out ulong total, out ulong free);

        /// <summary>Bytes the user may still write into this folder; -1 = unknown.</summary>
        public static long FreeSpace(string folder)
        {
            ulong available, total, free;
            return GetDiskFreeSpaceEx(folder, out available, out total, out free) ? (long)Math.Min(available, long.MaxValue) : -1;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryInfo
        {
            public uint Size, Load;
            public ulong Total, Available, TotalPages, AvailablePages, TotalSpace, AvailableSpace, AvailableMore;
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool GlobalMemoryStatusEx(ref MemoryInfo info);

        /// <summary>The memory of this computer in bytes, used or not; -1 = unknown.</summary>
        public static long Memory
        {
            get
            {
                MemoryInfo info = new MemoryInfo { Size = (uint)Marshal.SizeOf(typeof(MemoryInfo)) };
                return GlobalMemoryStatusEx(ref info) ? (long)info.Total : -1;
            }
        }

        /// <summary>So many bytes the programs of this computer may still ask for; -1 = unknown.</summary>
        public static long FreeMemory
        {
            get
            {
                MemoryInfo info = new MemoryInfo { Size = (uint)Marshal.SizeOf(typeof(MemoryInfo)) };
                return GlobalMemoryStatusEx(ref info) ? (long)Math.Min(info.Available, info.AvailablePages) : -1;
            }
        }

        /// <summary>OneDrive or another cloud keeps this file or folder in step.</summary>
        public static bool IsInCloud(string path)
        {
            const int basic = 0;
            try
            {
                long id;
                uint length;
                return CfGetSyncRootInfoByPath(path, basic, out id, sizeof(long), out length) >= 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        [DllImport("cldapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int CfGetSyncRootInfoByPath(string path, int what, out long info, uint size, out uint length);

        /// <summary>All bytes of a drive, used or not; -1 = unknown.</summary>
        public static long DriveSize(string folder)
        {
            ulong available, total, free;
            return GetDiskFreeSpaceEx(folder, out available, out total, out free) ? (long)Math.Min(total, long.MaxValue) : -1;
        }

        // ------------------------------------------------------------------ Signs of programs

        [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int width, int height, out IntPtr icon, out uint id, uint count, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool DestroyIcon(IntPtr icon);

        /// <summary>The first picture in the file of a program; null: it has none. Any thread.</summary>
        public static System.Windows.Media.Imaging.BitmapSource SignOf(string file, int side)
        {
            IntPtr icon;
            uint id, found = PrivateExtractIcons(file, 0, side, side, out icon, out id, 1, 0);
            if (found == 0 || found == uint.MaxValue || icon == IntPtr.Zero) return null;
            try
            {
                System.Windows.Media.Imaging.BitmapSource b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty, null);
                b.Freeze();
                return b;
            }
            catch (COMException)
            {
                return null;
            }
            finally
            {
                DestroyIcon(icon);
            }
        }
    }
}
