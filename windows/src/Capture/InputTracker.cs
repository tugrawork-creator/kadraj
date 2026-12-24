using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Capture
{
    /// <summary>
    /// Notes where the mouse is (60 times a second), its clicks and, only if that is wanted, keyboard shortcuts. Typed
    /// text is never noted.
    /// </summary>
    sealed class InputTracker : IDisposable
    {
        const long Interval = RecordingClock.Second / 60;

        readonly CaptureSource source;
        readonly RecordingClock clock;
        readonly Func<Area> content;
        readonly bool withKeys;
        /// <summary>The size of the source at the beginning, without its scale.</summary>
        public readonly double Width, Height;
        readonly uint ownProcess = (uint)Process.GetCurrentProcess().Id, sourceProcess;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;

        readonly object sync = new object();
        readonly List<CursorSample> cursor = new List<CursorSample>();
        readonly List<ClickEvent> clicks = new List<ClickEvent>();
        readonly List<KeyPress> keys = new List<KeyPress>();
        CursorSample skipped;
        bool hasSkipped;
        RectI bounds;
        readonly long[] keyDown = new long[256];

        /// <summary>Counts clicks on windows of Kadraj itself (only for tests; a click on "Stop" is no part of the recording).</summary>
        public static bool CountsOwnWindows;

        /// <param name="content">Where the source lies in the picture, see <see cref="ScreenRecorder.Content"/></param>
        public InputTracker(CaptureSource source, Func<Area> content, bool withKeys, RecordingClock clock)
        {
            this.source = source;
            this.content = content;
            this.withKeys = withKeys;
            this.clock = clock;
            bounds = source.Bounds;
            source.Locate(ref bounds);
            sourceProcess = source.IsWindow ? Desktop.ProcessOf(source.Handle) : 0;
            double scale = source.Scale;
            Width = bounds.Width / scale;
            Height = bounds.Height / scale;
            thread = new Thread(Run);
            thread.Name = "Mouse";
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        /// <summary>Everything so far. Any thread.</summary>
        /// <summary>
        /// What happened from this second of the recording on, and where the pointer was just before: what a stream draws,
        /// without copying hours of samples many times a second.
        /// </summary>
        public RecordingEvents SnapshotSince(double from)
        {
            RecordingEvents e = new RecordingEvents { CaptureWidth = Width, CaptureHeight = Height };
            lock (sync)
            {
                int i = cursor.Count;
                while (i > 0 && cursor[i - 1].T >= from) i--;
                for (i = Math.Max(0, i - 1); i < cursor.Count; i++) e.Cursor.Add(cursor[i]);
                if (hasSkipped) e.Cursor.Add(skipped);
                for (i = clicks.Count; i > 0 && clicks[i - 1].T >= from; i--) { }
                for (; i < clicks.Count; i++) e.Clicks.Add(clicks[i]);
                for (i = keys.Count; i > 0 && keys[i - 1].T >= from; i--) { }
                for (; i < keys.Count; i++) e.Keys.Add(keys[i]);
            }
            return e;
        }

        public RecordingEvents Snapshot()
        {
            RecordingEvents e = new RecordingEvents { CaptureWidth = Width, CaptureHeight = Height };
            lock (sync)
            {
                e.Cursor.AddRange(cursor);
                if (hasSkipped) e.Cursor.Add(skipped);
                e.Clicks.AddRange(clicks);
                e.Keys.AddRange(keys);
            }
            return e;
        }

        public void Dispose()
        {
            stop.Set();
            if (Thread.CurrentThread != thread) thread.Join(2000);
        }

        // ------------------------------------------------------------------ The thread

        void Run()
        {
            // A window that is never shown, only there to receive messages.
            IntPtr window = Desktop.CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, Desktop.MessageOnly, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Listen(window, true);
            Desktop.KeepAwake(true);
            IntPtr timer = Desktop.CreateExactTimer();
            IntPtr[] signals = { timer, stop.SafeWaitHandle.DangerousGetHandle() };
            const uint allInput = 0x4FF, inputAvailable = 4;
            long next = RecordingClock.Now;
            try
            {
                while (true)
                {
                    long now = RecordingClock.Now;
                    next = now - next > RecordingClock.Second / 4 ? now : next + Interval;
                    Desktop.SetTimer(timer, next - now);
                    uint signal;
                    while ((signal = Desktop.MsgWaitForMultipleObjectsEx(2, signals, 1000, allInput, inputAvailable)) == 2) ReadMessages();
                    if (signal == 1) return;
                    Sample();
                }
            }
            finally
            {
                Listen(window, false);
                Desktop.DestroyWindow(window);
                Desktop.CloseHandle(timer);
            }
        }

        void Listen(IntPtr window, bool on)
        {
            Desktop.RawInputDevice[] devices = new Desktop.RawInputDevice[withKeys ? 2 : 1];
            for (int i = 0; i < devices.Length; i++)
            {
                devices[i].UsagePage = 1;
                devices[i].Usage = (ushort)(i == 0 ? 2 : 6);   // mouse, keyboard
                devices[i].Flags = on ? Desktop.InputSink : Desktop.RemoveDevice;
                devices[i].Target = on ? window : IntPtr.Zero;
            }
            Desktop.RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(Desktop.RawInputDevice)));
        }

        void ReadMessages()
        {
            Desktop.Message m;
            while (Desktop.PeekMessage(out m, IntPtr.Zero, 0, 0, 1))
            {
                if (m.Id == Desktop.InputMessage)
                {
                    Desktop.RawInput input;
                    uint size = (uint)Marshal.SizeOf(typeof(Desktop.RawInput));
                    if (Desktop.GetRawInputData(m.L, 0x10000003, out input, ref size, 24) > 0)
                    {
                        if (input.Kind == Desktop.RawMouse) OnMouse(input.MouseButtons);
                        else if (input.Kind == Desktop.RawKeyboard) OnKey(input);
                    }
                }
                Desktop.DispatchMessage(ref m);
            }
        }

        // ------------------------------------------------------------------ Mouse

        void Sample()
        {
            Desktop.PointI p;
            bool running;
            long now = RecordingClock.Now, position = clock.Position(now, out running);
            if (!running || IsAway || !Desktop.GetCursorPos(out p)) return;
            CursorSample s = new CursorSample { T = Seconds(position) };
            Vec at = Place(p);
            s.X = at.X;
            s.Y = at.Y;
            lock (sync)
            {
                if (cursor.Count > 0)
                {
                    CursorSample before = cursor[cursor.Count - 1];
                    if (s.T <= before.T || hasSkipped && s.T <= skipped.T) return;
                    if (before.X == s.X && before.Y == s.Y && s.T - before.T < 1)
                    {
                        // It stands still: the last of these moments is enough, see below.
                        skipped = s;
                        hasSkipped = true;
                        return;
                    }
                    if (hasSkipped) cursor.Add(skipped);
                    hasSkipped = false;
                }
                cursor.Add(s);
            }
        }

        /// <summary>The recorded display. Windows puts another one where it was, and what the user does there is no part of the recording.</summary>
        bool IsAway { get { return !source.IsWindow && !source.Exists; } }

        /// <summary>From pixels of the desktop to fractions of the recorded picture.</summary>
        internal Vec Place(Desktop.PointI p)
        {
            source.Locate(ref bounds);
            double x = (p.X + 0.5 - bounds.Left) / bounds.Width, y = (p.Y + 0.5 - bounds.Top) / bounds.Height;
            Area c = content();
            return new Vec(Round(c.Left + x * c.Width), Round(c.Top + y * c.Height));
        }

        static double Round(double v)
        {
            return Math.Round(v * 100000) / 100000;
        }

        static double Seconds(long position)
        {
            return Math.Round(position / 1000.0) / 10000;
        }

        void OnMouse(int buttons)
        {
            const int leftDown = 1, rightDown = 4, middleDown = 0x10, sideDown = 0x40, swapped = 23;
            int button = (buttons & leftDown) != 0 ? 0 : (buttons & rightDown) != 0 ? 1 : (buttons & (middleDown | sideDown)) != 0 ? 2 : -1;
            if (button < 0) return;
            if (button < 2 && Desktop.GetSystemMetrics(swapped) != 0) button = 1 - button;
            bool running;
            long position = clock.Position(RecordingClock.Now, out running);
            Desktop.PointI p;
            if (!running || IsAway || !Desktop.GetCursorPos(out p)) return;
            IntPtr window = Desktop.GetAncestor(Desktop.WindowFromPoint(p), 2);
            uint process = Desktop.ProcessOf(window);
            if (process == ownProcess && !CountsOwnWindows) return;
            // Another window may lie over the recorded one; it is not in the picture.
            if (source.IsWindow && window != source.Handle && process != sourceProcess) return;
            Vec at = Place(p);
            if (at.X < 0 || at.X > 1 || at.Y < 0 || at.Y > 1) return;
            lock (sync) clicks.Add(new ClickEvent { T = Seconds(position), X = at.X, Y = at.Y, Button = button });
        }

        // ------------------------------------------------------------------ Keyboard

        void OnKey(Desktop.RawInput input)
        {
            int key = input.VirtualKey;
            bool released = (input.KeyFlags & 1) != 0;
            if (key <= 0 || key >= 255) return;
            long now = RecordingClock.Now, before = keyDown[key];
            keyDown[key] = released ? 0 : now;
            // Held keys repeat themselves.
            if (released || before != 0 && now - before < RecordingClock.Second) return;
            List<string> names = Shortcut(key, (input.KeyFlags & 2) != 0, IsDown(0x11), IsDown(0xA4), IsDown(0xA5), IsDown(0x10), IsDown(0x5B) || IsDown(0x5C));
            if (names == null || HotKeys.IsOwn(names)) return;
            bool running;
            long position = clock.Position(now, out running);
            if (!running) return;
            lock (sync) keys.Add(new KeyPress { T = Seconds(position), Keys = names });
        }

        static bool IsDown(int key)
        {
            return Desktop.GetAsyncKeyState(key) < 0;
        }

        /// <summary>The names of the keys of a shortcut; null for everything that could be typed text.</summary>
        public static List<string> Shortcut(int key, bool extended, bool control, bool alt, bool altGr, bool shift, bool windows)
        {
            // Modifiers alone are no shortcut, and with AltGr one types characters such as @.
            if (key >= 0x10 && key <= 0x12 || key >= 0xA0 && key <= 0xA5 || key == 0x5B || key == 0x5C || altGr) return null;
            bool function = key >= 0x70 && key <= 0x87;
            if (!control && !alt && !windows && !function) return null;
            // With Alt and the digits of the number pad one types characters, too: 6 and 4 are @. Without Num Lock they have other names.
            bool isOnPad = key >= 0x60 && key <= 0x69 || !extended && (key >= 0x21 && key <= 0x28 || key == 0x2D || key == 0x0C);
            if (alt && !control && !windows && isOnPad) return null;
            string name = KeyName(key, extended);
            if (name == null) return null;
            List<string> names = new List<string>();
            if (windows) names.Add("Win");
            if (control) names.Add("Ctrl");
            if (alt) names.Add("Alt");
            if (shift) names.Add("Shift");
            names.Add(name);
            return names;
        }

        static string KeyName(int key, bool extended)
        {
            if (key >= 'A' && key <= 'Z' || key >= '0' && key <= '9') return ((char)key).ToString();
            if (key >= 0x70 && key <= 0x87) return "F" + (key - 0x6F);
            if (key >= 0x60 && key <= 0x69) return (key - 0x60).ToString();
            switch (key)
            {
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x13: return "Pause";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "←";
                case 0x26: return "↑";
                case 0x27: return "→";
                case 0x28: return "↓";
                case 0x2C: return "PrtSc";
                case 0x2D: return "Ins";
                case 0x2E: return "Del";
                case 0x6A: return "*";
                case 0x6B: return "+";
                case 0x6D: return "-";
                case 0x6F: return "/";
            }
            char c = (char)(Desktop.MapVirtualKey((uint)key, 2) & 0x7FFF);
            return c > ' ' ? char.ToUpper(c).ToString() : null;
        }
    }
}
