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
        Thread thread;
        public Size Wanted;
        public IntPtr Window;

        TestWindow(int display, bool isFramed)
        {
            FormBorderStyle = isFramed ? FormBorderStyle.Sizable : FormBorderStyle.None;
            // Windows 11 24H2 and Windows Server 2025 refuse windows that cannot be switched to.
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            RectI area = CaptureSource.Displays()[display].Bounds;
            ClientSize = Wanted = new Size(640, 360);
            // Windows 10 does not show what lies beyond the edge of the display. Up to 700 pixels are needed.
            Location = new Point(area.Right - 720, area.Bottom - 440);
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
                return p;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            long ms = (RecordingClock.Now - Origin) / 10000;
            int w = ClientSize.Width, h = ClientSize.Height;
            for (int b = 0; b < Bars; b++)
                e.Graphics.FillRectangle((ms >> b & 1) != 0 ? Brushes.White : Brushes.Black, Rectangle.FromLTRB(b * w / Bars, 0, (b + 1) * w / Bars, h / 2));
            e.Graphics.FillRectangle(Brushes.Orange, 0, h / 2, w / 2, h - h / 2);
            e.Graphics.FillRectangle(Brushes.SteelBlue, w / 2, h / 2, w - w / 2, h - h / 2);
            e.Graphics.FillRectangle(Brushes.White, (int)(ms / 4 % w), h * 3 / 4, 24, h / 8);
        }

        /// <summary>On a thread of its own.</summary>
        /// <param name="display">0 = the main one</param>
        /// <param name="isFramed">With a title and edges, like most windows</param>
        public static TestWindow Open(int display, bool isFramed = false)
        {
            TestWindow window = null;
            ManualResetEvent made = new ManualResetEvent(false);
            Thread thread = new Thread(delegate()
            {
                window = new TestWindow(display, isFramed);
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
