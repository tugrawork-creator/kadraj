using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>
    /// The round picture of the chosen camera in the recorder window. The rule: the camera is on only while somebody can
    /// see its picture, so that its light never comes as a surprise.
    /// </summary>
    sealed class CameraPreviewCircle : Grid
    {
        const double Side = 108;

        readonly Window window;
        readonly CameraView view = new CameraView();
        readonly Stack note;
        readonly TextBlock noteSign = Ui.Icon("", 18, Theme.Text2), noteText = Ui.Text("", 11, null, Theme.Text2);
        /// <summary>Through the camera that is off; the fonts of Windows have no such sign.</summary>
        readonly Line slash = new Line { X2 = 19, Y2 = 19, Stroke = Theme.Text2, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Spinner spinner = Ui.Centered(new Spinner(20));
        readonly DispatcherTimer grace = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.8) };

        string wanted = "";
        bool isSuspended, graceIsOver, isWorking;
        CameraCapture camera;
        string openId = "";
        TaskCompletionSource<bool> settled;

        /// <summary>Why the chosen camera shows nothing.</summary>
        public DeviceProblem Problem { get; private set; }
        public event Action ProblemChanged;

        public CameraPreviewCircle(Window window)
        {
            this.window = window;
            Width = Height = Side;
            Grid signs = new Grid();
            signs.Children.Add(noteSign);
            signs.Children.Add(slash);
            note = Ui.Centered(Ui.Column(5, signs, noteText));
            noteText.TextWrapping = TextWrapping.Wrap;
            noteText.TextAlignment = TextAlignment.Center;
            noteText.MaxWidth = 84;
            Children.Add(new Ellipse { Fill = Theme.Brush(0xE0000000) });
            Children.Add(view);
            Children.Add(note);
            Children.Add(spinner);
            Children.Add(new Ellipse { Stroke = Theme.Brush(0xE6FFFFFF), StrokeThickness = 2 });
            ToolTip = Text.Get("Kamera önizlemesi");

            window.IsVisibleChanged += delegate { Update(); };
            window.StateChanged += delegate { Update(); };
            EventHandler focus = delegate { Update(); };
            Application.Current.Activated += focus;
            Application.Current.Deactivated += focus;
            window.Closed += delegate
            {
                Application.Current.Activated -= focus;
                Application.Current.Deactivated -= focus;
            };
            grace.Tick += delegate
            {
                grace.Stop();
                graceIsOver = true;
                Update();
            };
            Update();
        }

        /// <summary>The chosen camera; empty when it is off or not connected.</summary>
        public string CameraId
        {
            get { return wanted; }
            set
            {
                if (wanted == value) return;
                wanted = value;
                SetProblem(DeviceProblem.None);
                Update();
            }
        }

        /// <summary>The chosen camera is not connected.</summary>
        public bool IsMissing;

        /// <summary>Hands the running camera over to a recording (null if there is none), and stays dark until Resume.</summary>
        public async Task<CameraCapture> Give()
        {
            isSuspended = true;
            if (isWorking)
            {
                settled = new TaskCompletionSource<bool>();
                await settled.Task;
            }
            CameraCapture c = camera;
            camera = null;
            openId = "";
            if (c != null) await Task.Run(delegate { view.Dispose(); });
            Update();
            return c;
        }

        public void Resume()
        {
            if (!isSuspended) return;
            isSuspended = false;
            Update();
        }

        void SetProblem(DeviceProblem problem)
        {
            if (Problem == problem) return;
            Problem = problem;
            Action changed = ProblemChanged;
            if (changed != null) changed();
        }

        /// <summary>Turns the camera on or off as the circumstances demand. Called whenever one of them may have changed.</summary>
        public void Update()
        {
            bool possible = wanted.Length > 0 && window.IsVisible && window.WindowState != WindowState.Minimized && !isSuspended;
            bool isActive = window.IsActive || IsAnyWindowActive();
            if (isActive || !possible)
            {
                grace.Stop();
                graceIsOver = false;
            }
            // Only the focus is gone, perhaps for a quick Alt+Tab: leave the camera as it is for a moment.
            else if (!graceIsOver && !grace.IsEnabled) grace.Start();
            bool on = possible && (isActive || !graceIsOver && openId == wanted);
            Apply(on ? wanted : "");
            Describe(on, possible);
        }

        static bool IsAnyWindowActive()
        {
            if (KadrajWindow.IsTest) return true;
            foreach (Window w in Application.Current.Windows) if (w.IsActive) return true;
            return false;
        }

        string target = "";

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
                    view.Dispose();
                    old.Dispose();
                });
                string next = openId = target;
                if (next.Length == 0) continue;
                DeviceProblem problem = DeviceProblem.None;
                CameraCapture opened = null;
                try
                {
                    opened = await Task.Run(delegate { return new CameraCapture(next, 30); });
                    double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
                    await view.Show(opened, (int)(Side * scale * 1.5));
                }
                catch (COMException e)
                {
                    problem = RecordingDevices.ProblemOf(e.ErrorCode);
                }
                camera = opened;
                SetProblem(problem);
                if (opened != null) WatchFor(opened);
            }
            isWorking = false;
            if (settled != null)
            {
                TaskCompletionSource<bool> s = settled;
                settled = null;
                s.SetResult(true);
            }
            if (changed) Update();
        }

        /// <summary>Notices when the first picture arrives, and when the camera stops.</summary>
        async void WatchFor(CameraCapture c)
        {
            while (camera == c || isWorking)
            {
                await Task.Delay(100);
                if (camera != c) return;
                if (c.Failure != 0 && Problem == DeviceProblem.None)
                {
                    SetProblem(RecordingDevices.ProblemOf(c.Failure));
                    Update();
                    return;
                }
                if (view.HasPicture && spinner.Visibility == Visibility.Visible) Update();
            }
        }

        void Describe(bool on, bool possible)
        {
            string sign = null, text = null;
            if (wanted.Length == 0)
            {
                sign = Glyph.VideoOff;
                if (IsMissing) text = Text.Get("Bağlı değil");
            }
            else if (Problem == DeviceProblem.NoPermission) { sign = Glyph.Lock; text = Text.Get("İzin yok"); }
            else if (Problem == DeviceProblem.NotConnected) { sign = Glyph.VideoOff; text = Text.Get("Bağlı değil"); }
            else if (Problem == DeviceProblem.Busy) { sign = Glyph.VideoOff; text = Text.Get("Açılamadı"); }
            else if (possible && !on) { sign = Glyph.Pause; text = Text.Get("Kamera duraklatıldı"); }
            Ui.Show(note, sign != null);
            if (sign != null) noteSign.Text = sign;
            Ui.Show(slash, sign == Glyph.VideoOff);
            noteText.Text = text ?? "";
            Ui.Show(noteText, text != null);
            bool shows = on && camera != null && view.HasPicture;
            Ui.Show(view, shows);
            Ui.Show(spinner, sign == null && !shows);
        }
    }
}
