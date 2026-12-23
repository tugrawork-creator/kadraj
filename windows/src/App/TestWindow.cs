using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.App
{
    // Only for the automatic tests, see CaptureTest and SessionTest.

    /// <summary>Shows the milliseconds since it was opened as black and white bars.</summary>
    sealed class TestWindow : Form
    {
        public const int Bars = 16;

        public readonly long Origin = RecordingClock.Now;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        volatile bool closing;
        /// <summary>The picture does not change any more.</summary>
        public volatile bool IsStill;
        /// <summary>Lines that stand in the lower right quarter, dark on white; null: none</summary>
        public volatile string[] Says;
        Thread thread;
        public Size Wanted;
        /// <summary>How often it was drawn</summary>
        public volatile int Painted;
        public IntPtr Window;
        long painted, pause;
        readonly System.Collections.Generic.List<long> paints = new System.Collections.Generic.List<long>();

        /// <summary>When it was drawn for the first time after this moment; long.MaxValue: never. A machine with much to do leaves it alone for a while.</summary>
        public long PaintedAfter(long time)
        {
            lock (paints)
            {
                int at = paints.BinarySearch(time + 1);
                if (at < 0) at = ~at;
                return at < paints.Count ? paints[at] : long.MaxValue;
            }
        }

        /// <summary>The longest time between two of its pictures since this was last asked, in milliseconds. It counts up to now.</summary>
        public long LongestPause()
        {
            long now = RecordingClock.Now;
            return Math.Max(Interlocked.Exchange(ref pause, 0), now - Interlocked.Read(ref painted)) / 10000;
        }

        /// <summary>
        /// Nobody sees it: almost fully transparent, clicks go through it, and no button in the taskbar. Windows draws
        /// nothing of a window beyond the edge of all displays, so it stays in its corner.
        /// </summary>
        readonly bool hidden;

        [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("56FDF342-FD6D-11d0-958A-006097C9A090"),
         System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr window);
            void DeleteTab(IntPtr window);
            void ActivateTab(IntPtr window);
            void SetActiveAlt(IntPtr window);
        }

        [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
        class TaskbarList { }

        TestWindow(int display, bool isFramed, bool hidden, Size? size)
        {
            this.hidden = hidden;
            FormBorderStyle = isFramed ? FormBorderStyle.Sizable : FormBorderStyle.None;
            // Windows 11 24H2 and Windows Server 2025 refuse windows that cannot be switched to.
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            RectI area = CaptureSource.Displays()[display].Bounds;
            ClientSize = Wanted = new Size(640, 360);
            // Windows 10 does not show what lies beyond the edge of the display. Up to 700 pixels are needed.
            Location = new Point(area.Right - 720, area.Bottom - 440);
            if (size.HasValue)
            {
                ClientSize = Wanted = size.Value;
                Location = new Point(area.Left, area.Top);
            }
            if (hidden) Opacity = 1 / 255.0;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = "Kadraj deneme penceresi";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= (int)Desktop.NoActivate;
                if (hidden) p.ExStyle |= 0x20;     // WS_EX_TRANSPARENT: clicks go to what lies below
                return p;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Painted++;
            long now = RecordingClock.Now, ms = (now - Origin) / 10000, before = Interlocked.Exchange(ref painted, now);
            lock (paints) paints.Add(now);
            if (before != 0) Interlocked.Exchange(ref pause, Math.Max(Interlocked.Read(ref pause), now - before));
            int w = ClientSize.Width, h = ClientSize.Height;
            for (int b = 0; b < Bars; b++)
                e.Graphics.FillRectangle((ms >> b & 1) != 0 ? Brushes.White : Brushes.Black, Rectangle.FromLTRB(b * w / Bars, 0, (b + 1) * w / Bars, h / 2));
            e.Graphics.FillRectangle(Brushes.Orange, 0, h / 2, w / 2, h - h / 2);
            e.Graphics.FillRectangle(Brushes.SteelBlue, w / 2, h / 2, w - w / 2, h - h / 2);
            e.Graphics.FillRectangle(Brushes.White, (int)(ms / 4 % w), h * 3 / 4, 24, h / 8);
            string[] says = Says;
            if (says == null) return;
            e.Graphics.FillRectangle(Brushes.White, w / 2, h / 2, w - w / 2, h - h / 2);
            using (Font font = new Font("Segoe UI", 15, GraphicsUnit.Pixel))
                for (int i = 0; i < says.Length; i++) TextRenderer.DrawText(e.Graphics, says[i], font, new Point(w / 2 + 12, h / 2 + 14 + i * 30), Color.Black, Color.White);
        }

        /// <summary>On a thread of its own.</summary>
        /// <param name="display">0 = the main one</param>
        /// <param name="isFramed">With a title and edges, like most windows</param>
        /// <param name="size">In the upper left corner; null: a small one at the lower right</param>
        public static TestWindow Open(int display, bool isFramed = false, bool hidden = false, Size? size = null)
        {
            TestWindow window = null;
            ManualResetEvent made = new ManualResetEvent(false);
            Thread thread = new Thread(delegate()
            {
                window = new TestWindow(display, isFramed, hidden, size);
                made.Set();
                window.Loop();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            made.WaitOne();
            window.thread = thread;
            window.ready.WaitOne(5000);
            return window;
        }

        public void End()
        {
            closing = true;
            thread.Join(3000);
        }

        void Loop()
        {
            Show();
            Window = Handle;
            if (hidden)
            {
                ITaskbarList taskbar = (ITaskbarList)new TaskbarList();
                taskbar.HrInit();
                taskbar.DeleteTab(Handle);
            }
            Refresh();
            ready.Set();
            IntPtr timer = Desktop.CreateExactTimer();
            IntPtr[] signals = { timer };
            while (!closing)
            {
                Application.DoEvents();
                if (ClientSize != Wanted) ClientSize = Wanted;
                if (!IsStill) Refresh();
                Desktop.SetTimer(timer, RecordingClock.Second / 60);
                Desktop.MsgWaitForMultipleObjectsEx(1, signals, 100, 0, 0);
            }
            Desktop.CloseHandle(timer);
            Close();
        }
    }
}
