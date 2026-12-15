using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// The shortcuts that work in every program: Ctrl+Alt+R records and stops, Ctrl+Alt+P pauses, Ctrl+Alt+M marks a moment.
    /// The overlay of NVIDIA has that last one for its microphone, so another letter may take its place.
    /// </summary>
    sealed class HotKeys : IDisposable
    {
        const int Message = 0x312, Record = 1, Pause = 2, Mark = 3;
        const uint Alt = 1, Control = 2, NoRepeat = 0x4000;

        /// <summary>As keyboard shortcuts are noted in a recording.</summary>
        public static readonly string[] RecordKeys = { "Ctrl", "Alt", "R" }, PauseKeys = { "Ctrl", "Alt", "P" };
        public const string RecordName = "Ctrl+Alt+R", PauseName = "Ctrl+Alt+P";
        const string MarkLetters = "MKJ";
        static char mark = MarkLetters[0];
        static bool hasMark = true;

        /// <summary>The first of its letters that no other program has.</summary>
        public static string MarkName { get { return "Ctrl+Alt+" + mark; } }
        /// <summary>False when other programs have all of them.</summary>
        public static bool CanMark { get { return hasMark; } }

        /// <summary>Pausing and stopping the recording are no part of what it shows.</summary>
        public static bool IsOwn(List<string> keys)
        {
            return keys.SequenceEqual(RecordKeys) && IsAvailable || keys.SequenceEqual(PauseKeys) || keys.SequenceEqual(new[] { "Ctrl", "Alt", mark.ToString() });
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
            // Only to know its name: it is said before a recording begins.
            TakeMark();
            Desktop.UnregisterHotKey(window.Handle, Mark);
        }

        /// <summary>The other shortcuts are only taken while something is recorded.</summary>
        public void ListenWhileRecording(bool on)
        {
            Desktop.UnregisterHotKey(window.Handle, Pause);
            Desktop.UnregisterHotKey(window.Handle, Mark);
            if (!on) return;
            Desktop.RegisterHotKey(window.Handle, Pause, Control | Alt | NoRepeat, 'P');
            TakeMark();
        }

        void TakeMark()
        {
            hasMark = false;
            foreach (char letter in MarkLetters)
            {
                if (!Desktop.RegisterHotKey(window.Handle, Mark, Control | Alt | NoRepeat, letter)) continue;
                mark = letter;
                hasMark = true;
                return;
            }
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
