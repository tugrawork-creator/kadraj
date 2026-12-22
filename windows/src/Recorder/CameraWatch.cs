using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Capture;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>Pictures that come one after the other on another thread, for the screen. However many views show them, there is one bitmap.</summary>
    class MovingPicture
    {
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly object sync = new object();
        byte[] next;
        int width, height;
        bool isWaiting;

        /// <summary>Null until the first picture is there.</summary>
        public WriteableBitmap Bitmap { get; private set; }
        /// <summary>There is another bitmap, or none any more. Not raised for what moves in it.</summary>
        public event Action Changed;

        /// <summary>The next one: rows of BGRA. Any thread; if several come before the screen is ready, the last one counts.</summary>
        public void Give(byte[] pixels, int w, int h)
        {
            lock (sync)
            {
                next = pixels;
                width = w;
                height = h;
                if (isWaiting) return;
                isWaiting = true;
            }
            dispatcher.BeginInvoke((Action)Take, DispatcherPriority.Render);
        }

        void Take()
        {
            byte[] pixels;
            int w, h;
            lock (sync)
            {
                isWaiting = false;
                pixels = next;
                next = null;
                w = width;
                h = height;
            }
            if (pixels == null) return;
            bool isNew = Bitmap == null || Bitmap.PixelWidth != w || Bitmap.PixelHeight != h;
            if (isNew) Bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
            Bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
            if (isNew && Changed != null) Changed();
        }

        /// <summary>Forgets the last picture. After Dispose, on the thread of the interface.</summary>
        public void Clear()
        {
            lock (sync) next = null;
            if (Bitmap == null) return;
            Bitmap = null;
            if (Changed != null) Changed();
        }
    }

    /// <summary>The moving picture of a camera.</summary>
    sealed class CameraPicture : MovingPicture, IDisposable
    {
        CameraPreview preview;
        volatile int rows;

        /// <summary>Begins to show the camera.</summary>
        /// <param name="pixels">How high the pictures have to be</param>
        public Task Show(CameraCapture camera, int pixels)
        {
            rows = pixels;
            return Task.Run(delegate
            {
                CameraPreview p = new CameraPreview(camera, pixels, Give);
                preview = p;
                p.Height = rows;
            });
        }

        /// <summary>How high the pictures have to be from now on.</summary>
        public int Rows
        {
            get { return rows; }
            set
            {
                rows = value;
                CameraPreview p = preview;
                if (p != null) p.Height = value;
            }
        }

        /// <summary>MTA threads, before the camera is closed.</summary>
        public void Dispose()
        {
            if (preview != null) preview.Dispose();
            preview = null;
        }
    }

    enum CameraState
    {
        /// <summary>None is chosen.</summary>
        Off,
        /// <summary>The chosen one is not in the list of cameras.</summary>
        Missing,
        NoPermission,
        NotConnected,
        /// <summary>It is there, but does not open. Mostly another program is using it.</summary>
        Busy,
        /// <summary>Nobody looks at the window.</summary>
        Paused,
        Opening,
        Showing
    }

    /// <summary>
    /// The chosen camera while the recorder window is open. The rule: it is on only while somebody can see its picture, so
    /// that its light never comes as a surprise.
    /// </summary>
    sealed class CameraWatch
    {
        readonly Window window;
        readonly DispatcherTimer grace = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.8) };

        string wanted = "", openId = "", target = "";
        bool isMissing, isSuspended, graceIsOver, isWorking;
        CameraCapture camera;
        DeviceProblem problem;
        TaskCompletionSource<bool> settled;

        public readonly CameraPicture Picture = new CameraPicture();
        public CameraState State { get; private set; }
        /// <summary>The state is another one, or the pictures have another size.</summary>
        public event Action Changed;

        public CameraWatch(Window window)
        {
            this.window = window;
            Picture.Rows = 480;
            Picture.Changed += delegate { Describe(); };
            window.IsVisibleChanged += delegate { Update(); };
            window.StateChanged += delegate { Update(); };
            EventHandler focus = delegate { Update(); };
            window.Activated += focus;
            window.Deactivated += focus;
            Application.Current.Activated += focus;
            Application.Current.Deactivated += focus;
            window.Closed += delegate
            {
                Application.Current.Activated -= focus;
                Application.Current.Deactivated -= focus;
                Choose("", false);
            };
            grace.Tick += delegate
            {
                grace.Stop();
                graceIsOver = true;
                Update();
            };
        }

        /// <param name="id">The chosen camera; empty when it is off or not connected</param>
        /// <param name="isMissing">One is chosen, but not connected</param>
        public void Choose(string id, bool isMissing)
        {
            this.isMissing = isMissing;
            if (wanted != id)
            {
                wanted = id;
                problem = DeviceProblem.None;
            }
            Update();
        }

        /// <summary>What the camera delivers, in its own pixels; 0 while it is not known.</summary>
        public int Width { get { return camera != null ? camera.Width : 0; } }
        public int Height { get { return camera != null ? camera.Height : 0; } }

        /// <summary>Hands the running camera over to a recording (null if there is none), and stays dark until Resume.</summary>
        public async Task<CameraCapture> Give()
        {
            isSuspended = true;
            if (isWorking)
            {
                if (settled == null) settled = new TaskCompletionSource<bool>();
                await settled.Task;
            }
            CameraCapture c = camera;
            camera = null;
            settled = null;
            openId = "";
            if (c != null) await Task.Run((Action)Picture.Dispose);
            Update();
            return c;
        }

        public void Resume()
        {
            if (!isSuspended) return;
            isSuspended = false;
            Update();
        }

        /// <summary>Turns the camera on or off as the circumstances demand. Called whenever one of them may have changed.</summary>
        public void Update()
        {
            bool possible = IsPossible, isActive = IsLookedAt(window);
            if (isActive || !possible)
            {
                grace.Stop();
                graceIsOver = false;
            }
            // Only the focus is gone, perhaps for a quick Alt+Tab: leave the camera as it is for a moment.
            else if (!graceIsOver && !grace.IsEnabled) grace.Start();
            Apply(possible && (isActive || !graceIsOver && openId == wanted) ? wanted : "");
            Describe();
        }

        bool IsPossible { get { return wanted.Length > 0 && window.IsVisible && window.WindowState != WindowState.Minimized && !isSuspended; } }

        /// <summary>
        /// Whether somebody has this window before them, or a question that it asks. Whoever works in another window of Kadraj
        /// does not look at this one.
        /// </summary>
        public static bool IsLookedAt(Window window)
        {
            if (KadrajWindow.IsTest) return KadrajWindow.PretendsFocus;
            foreach (Window w in Application.Current.Windows) if (w.IsActive && (w == window || w.Owner == window)) return true;
            return false;
        }

        /// <summary>Opening and closing can take seconds. One at a time, until it is as it should be.</summary>
        async void Apply(string id)
        {
            target = id;
            if (isWorking) return;
            isWorking = true;
            bool changed = false;
            while (openId != target && !(isSuspended && settled != null))
            {
                changed = true;
                CameraCapture old = camera;
                camera = null;
                if (old != null) await Task.Run(delegate
                {
                    Picture.Dispose();
                    old.Dispose();
                });
                string next = openId = target;
                if (next.Length == 0) continue;
                // Another camera is another picture: not the last one of the old camera until then.
                Picture.Clear();
                DeviceProblem found = DeviceProblem.None;
                CameraCapture opened = null;
                try
                {
                    opened = await Task.Run(delegate { return new CameraCapture(next, 30); });
                    await Picture.Show(opened, Picture.Rows);
                }
                catch (Exception e)
                {
                    found = RecordingDevices.ProblemOf(e.HResult);
                }
                camera = opened;
                problem = found;
                if (opened != null) WatchFor(opened);
            }
            isWorking = false;
            // Not forgotten here: until Give has taken the camera, nobody may close it.
            if (settled != null) settled.TrySetResult(true);
            if (changed) Update();
        }

        /// <summary>Notices when the camera stops.</summary>
        async void WatchFor(CameraCapture c)
        {
            while (camera == c)
            {
                await Task.Delay(100);
                if (camera != c || c.Failure == 0) continue;
                problem = RecordingDevices.ProblemOf(c.Failure);
                Update();
                return;
            }
        }

        CameraState Now()
        {
            if (wanted.Length == 0) return isMissing ? CameraState.Missing : CameraState.Off;
            switch (problem)
            {
                case DeviceProblem.NoPermission: return CameraState.NoPermission;
                case DeviceProblem.NotConnected: return CameraState.NotConnected;
                case DeviceProblem.Busy: return CameraState.Busy;
            }
            if (IsPossible && target.Length == 0) return CameraState.Paused;
            return camera != null && Picture.Bitmap != null ? CameraState.Showing : CameraState.Opening;
        }

        void Describe()
        {
            State = Now();
            if (Changed != null) Changed();
        }
    }
}
