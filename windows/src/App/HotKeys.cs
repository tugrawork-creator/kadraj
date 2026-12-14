using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// The shortcuts that work in every program: Ctrl+Alt+R records and stops, Ctrl+Alt+P pauses, Ctrl+Alt+M marks a moment.
    /// </summary>
    sealed class HotKeys : IDisposable
    {
        const int Message = 0x312, Record = 1, Pause = 2, Mark = 3;
        const uint Alt = 1, Control = 2, NoRepeat = 0x4000;

        /// <summary>As keyboard shortcuts are noted in a recording.</summary>
        public static readonly string[] RecordKeys = { "Ctrl", "Alt", "R" }, PauseKeys = { "Ctrl", "Alt", "P" }, MarkKeys = { "Ctrl", "Alt", "M" };
        public const string RecordName = "Ctrl+Alt+R", PauseName = "Ctrl+Alt+P", MarkName = "Ctrl+Alt+M";

        /// <summary>Pausing and stopping the recording are no part of what it shows.</summary>
        public static bool IsOwn(List<string> keys)
        {
            return keys.SequenceEqual(RecordKeys) && IsAvailable || keys.SequenceEqual(PauseKeys) || keys.SequenceEqual(MarkKeys);
        }

        readonly HwndSource window;

        /// <summary>False when another program has taken the shortcut for recording.</summary>
        public static bool IsAvailable { get; set; }

        public event Action RecordPressed, PausePressed, MarkPressed;

        public HotKeys()
        {
            window = new HwndSource(new HwndSourceParameters("Kadraj") { ParentWindow = Desktop.MessageOnly, WindowStyle = 0 });
            window.AddHook(Procedure);
            IsAvailable = Desktop.RegisterHotKey(window.Handle, Record, Control | Alt | NoRepeat, 'R');
        }

        /// <summary>The other shortcuts are only taken while something is recorded.</summary>
        public void ListenWhileRecording(bool on)
        {
            if (on)
            {
                Desktop.RegisterHotKey(window.Handle, Pause, Control | Alt | NoRepeat, 'P');
                Desktop.RegisterHotKey(window.Handle, Mark, Control | Alt | NoRepeat, 'M');
                return;
            }
            Desktop.UnregisterHotKey(window.Handle, Pause);
            Desktop.UnregisterHotKey(window.Handle, Mark);
        }

        IntPtr Procedure(IntPtr handle, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != Message) return IntPtr.Zero;
            Action pressed = w.ToInt32() == Record ? RecordPressed : w.ToInt32() == Pause ? PausePressed : w.ToInt32() == Mark ? MarkPressed : null;
            if (pressed != null) pressed();
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            Desktop.UnregisterHotKey(window.Handle, Record);
            Desktop.UnregisterHotKey(window.Handle, Pause);
            Desktop.UnregisterHotKey(window.Handle, Mark);
            window.Dispose();
        }
    }
}
