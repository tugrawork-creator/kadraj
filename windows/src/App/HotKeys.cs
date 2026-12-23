using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// The shortcuts that work in every program: Ctrl+Alt+R records and stops, Ctrl+Alt+P pauses, Ctrl+Alt+M marks a moment or
    /// saves the last seconds. The overlay of NVIDIA has that last one for its microphone, so another letter may take its place.
    /// Ctrl+Alt+F takes a screenshot, or another key that the user prefers. During a stream Ctrl+Alt+T, or a letter near it, shows
    /// the last seconds once more.
    /// </summary>
    sealed class HotKeys : IDisposable
    {
        const int Message = 0x312, Record = 1, Pause = 2, Mark = 3, Shot = 4, Replay = 5;
        const uint Alt = 1, Control = 2, NoRepeat = 0x4000;

        /// <summary>As keyboard shortcuts are noted in a recording.</summary>
        public static readonly string[] RecordKeys = { "Ctrl", "Alt", "R" }, PauseKeys = { "Ctrl", "Alt", "P" };
        public const string RecordName = "Ctrl+Alt+R", PauseName = "Ctrl+Alt+P";
        const string MarkLetters = "MKJ";
        static char mark = MarkLetters[0];
        static bool hasMark = true, canPause = true;

        /// <summary>The first of its letters that no other program has.</summary>
        public static string MarkName { get { return "Ctrl+Alt+" + mark; } }
        /// <summary>False when other programs have all of them.</summary>
        public static bool CanMark { get { return hasMark; } }

        /// <summary>False when another program had that shortcut as the last recording began.</summary>
        public static bool CanPause { get { return canPause; } }

        const string ReplayLetters = "TYBN";
        /// <summary>To show viewers the last seconds once more; null: nothing is streamed, or other programs have them all.</summary>
        public static string ReplayName { get; private set; }

        const string ShotLetters = "FSGH", CtrlPrint = "Ctrl+PrtSc";
        public const string Print = "PrtSc", NoShotKey = "none";
        /// <summary>What the user can have for screenshots; "" = the first letter that is free.</summary>
        public static readonly string[] ShotChoices = { "", CtrlPrint, Print, NoShotKey };

        /// <summary>For screenshots; null: there is none, because the user does not want one or other programs have them all.</summary>
        public static string ShotName { get; set; }

        /// <summary>Pausing and stopping the recording are no part of what it shows.</summary>
        public static bool IsOwn(List<string> keys)
        {
            return ShotName != null && string.Join("+", keys) == ShotName || ReplayName != null && string.Join("+", keys) == ReplayName || keys.SequenceEqual(RecordKeys) && IsAvailable || keys.SequenceEqual(PauseKeys) && canPause
                || keys.SequenceEqual(new[] { "Ctrl", "Alt", mark.ToString() }) && hasMark;
        }

        readonly HwndSource window;

        /// <summary>False when another program has taken the shortcut for recording.</summary>
        public static bool IsAvailable { get; set; }

        public event Action RecordPressed, PausePressed, MarkPressed, ShotPressed, ReplayPressed;

        public HotKeys()
        {
            window = new HwndSource(new HwndSourceParameters("Kadraj") { ParentWindow = Desktop.MessageOnly, WindowStyle = 0 });
            window.AddHook(Procedure);
            IsAvailable = Desktop.RegisterHotKey(window.Handle, Record, Control | Alt | NoRepeat, 'R');
            LookForMark();
            TakeShotKey(Settings.Shared.ShotKey);
        }

        /// <summary>This one works as long as Kadraj runs.</summary>
        /// <param name="wish">One of ShotChoices</param>
        /// <returns>False if another program or Windows has what the user wants. Then it is one of the letters.</returns>
        public bool TakeShotKey(string wish)
        {
            const uint print = 0x2C;
            Desktop.UnregisterHotKey(window.Handle, Shot);
            ShotName = null;
            if (wish == NoShotKey) return true;
            if ((wish == CtrlPrint || wish == Print) && Desktop.RegisterHotKey(window.Handle, Shot, (wish == CtrlPrint ? Control : 0) | NoRepeat, print))
            {
                ShotName = wish;
                return true;
            }
            foreach (char letter in ShotLetters)
            {
                if (WritesSomething(letter) || !Desktop.RegisterHotKey(window.Handle, Shot, Control | Alt | NoRepeat, letter)) continue;
                ShotName = "Ctrl+Alt+" + letter;
                break;
            }
            return wish != CtrlPrint && wish != Print;
        }

        /// <summary>
        /// AltGr is Ctrl+Alt: with it, F is a bracket in Czech and Hungarian and S a letter in Polish. Nobody could write them any
        /// more while Kadraj runs.
        /// </summary>
        static bool WritesSomething(char letter)
        {
            return Desktop.KeyboardLayouts.Any(delegate(IntPtr layout) { return Desktop.WrittenWithAltGr(letter, layout).Length > 0; });
        }

        /// <summary>Only to know its name, which is said before a recording begins. Not while one is running.</summary>
        public void LookForMark()
        {
            TakeMark();
            Desktop.UnregisterHotKey(window.Handle, Mark);
        }

        /// <summary>The other shortcuts are only taken while something is recorded.</summary>
        /// <param name="pausing">Whether this recording can wait</param>
        /// <param name="streaming">Whether there are viewers</param>
        public void ListenWhileRecording(bool on, bool pausing = true, bool streaming = false)
        {
            Desktop.UnregisterHotKey(window.Handle, Replay);
            ReplayName = null;
            Desktop.UnregisterHotKey(window.Handle, Pause);
            Desktop.UnregisterHotKey(window.Handle, Mark);
            if (!on) return;
            if (pausing) canPause = Desktop.RegisterHotKey(window.Handle, Pause, Control | Alt | NoRepeat, 'P');
            TakeMark();
            if (!streaming) return;
            foreach (char letter in ReplayLetters)
            {
                if (WritesSomething(letter) || !Desktop.RegisterHotKey(window.Handle, Replay, Control | Alt | NoRepeat, letter)) continue;
                ReplayName = "Ctrl+Alt+" + letter;
                return;
            }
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
            Action pressed = w.ToInt32() == Record ? RecordPressed : w.ToInt32() == Pause ? PausePressed : w.ToInt32() == Mark ? MarkPressed : w.ToInt32() == Shot ? ShotPressed : w.ToInt32() == Replay ? ReplayPressed : null;
            if (pressed != null) pressed();
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            Desktop.UnregisterHotKey(window.Handle, Record);
            Desktop.UnregisterHotKey(window.Handle, Pause);
            Desktop.UnregisterHotKey(window.Handle, Mark);
            Desktop.UnregisterHotKey(window.Handle, Shot);
            Desktop.UnregisterHotKey(window.Handle, Replay);
            window.Dispose();
        }
    }
}
