using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Kadraj.Capture;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>
    /// How loud the chosen microphone and the computer are, so that one sees before a recording whether anything will be
    /// heard in it. As with the camera: only while somebody looks at the window. Nothing of the sound is kept.
    /// </summary>
    sealed class SoundLevels
    {
        /// <summary>Tests put their own in: a microphone, or null for the computer -> 0 ... 1; negative: it does not open. Without that they hear nothing.</summary>
        public static Func<string, float> Pretended;

        readonly Window window;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        /// <summary>Only the focus is gone, perhaps for a quick Alt+Tab: goes on for a moment.</summary>
        readonly DispatcherTimer grace = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.8) };
        string microphoneId = "";
        bool wantsComputer, isSuspended, isClosed;
        SoundCapture microphone, computer;
        string openId = "";

        /// <summary>The loudest samples of the microphone and of the computer since the last time, 0 ... 1; negative: does not listen.</summary>
        public event Action<float, float> Heard;
        /// <summary>Why the chosen microphone cannot be heard.</summary>
        public DeviceProblem Problem { get; private set; }

        public SoundLevels(Window window)
        {
            this.window = window;
            timer.Tick += delegate { Tell(); };
            grace.Tick += delegate
            {
                grace.Stop();
                // Otherwise it would seem as if the focus had only just gone, again and again, and the microphone stayed open.
                timer.Stop();
                Update();
            };
            window.IsVisibleChanged += delegate { Update(); };
            window.StateChanged += delegate { Update(); };
            EventHandler focus = delegate { Update(); };
            window.Activated += focus;
            window.Deactivated += focus;
            Application.Current.Activated += focus;
            Application.Current.Deactivated += focus;
            window.Closed += delegate
            {
                isClosed = true;
                Application.Current.Activated -= focus;
                Application.Current.Deactivated -= focus;
                Update();
            };
        }

        /// <param name="id">Of the chosen microphone; empty when it is off or not connected</param>
        /// <param name="computer">What the computer plays is recorded as well</param>
        public void Choose(string id, bool computer)
        {
            if (id != microphoneId) Problem = DeviceProblem.None;
            microphoneId = id;
            wantsComputer = computer;
            Update();
        }

        /// <summary>The recording has the devices now.</summary>
        public void Suspend()
        {
            isSuspended = true;
            Update();
        }

        public void Resume()
        {
            isSuspended = false;
            Update();
        }

        void Update()
        {
            bool possible = !isClosed && !isSuspended && window.IsVisible && window.WindowState != WindowState.Minimized;
            bool isActive = CameraWatch.IsLookedAt(window);
            if (isActive || !possible) grace.Stop();
            else if (timer.IsEnabled && !grace.IsEnabled)
            {
                grace.Start();
                return;
            }
            bool on = possible && (isActive || grace.IsEnabled);
            timer.IsEnabled = on && (microphoneId.Length > 0 || wantsComputer);
            if (!KadrajWindow.IsTest)
            {
                string id = on ? microphoneId : "";
                if (id != openId)
                {
                    openId = id;
                    Release(ref microphone);
                    if (id.Length > 0) microphone = SoundCapture.Microphone(id, 1, delegate { });
                }
                if ((on && wantsComputer) != (computer != null))
                {
                    if (computer != null) Release(ref computer);
                    else computer = SoundCapture.Computer(delegate { });
                }
            }
            if (!timer.IsEnabled) Tell();
        }

        /// <summary>Closing a device can take a moment.</summary>
        static void Release(ref SoundCapture capture)
        {
            SoundCapture old = capture;
            capture = null;
            if (old != null) Task.Run((Action)old.Dispose);
        }

        void Tell()
        {
            float heard = -1, played = -1;
            if (timer.IsEnabled)
            {
                Problem = DeviceProblem.None;
                if (Pretended != null)
                {
                    if (microphoneId.Length > 0) heard = Pretended(microphoneId);
                    if (microphoneId.Length > 0 && heard < 0) Problem = DeviceProblem.Busy;
                    if (wantsComputer) played = Pretended(null);
                }
                if (microphone != null)
                {
                    if (microphone.Failure == 0) heard = microphone.TakePeak();
                    else Problem = RecordingDevices.ProblemOf(microphone.Failure);
                }
                if (computer != null) played = computer.TakePeak();
            }
            if (Heard != null) Heard(heard, played);
        }
    }
}
