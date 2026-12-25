using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Forms = System.Windows.Forms;

namespace Kadraj.App
{
    /// <summary>The icon beside the clock: shows that something is being recorded, and opens a menu (TrayMenu.cs).</summary>
    sealed partial class TrayIcon : IDisposable
    {
        readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
        readonly Icon idle, recording, paused;
        /// <summary>Has the keyboard for the menu; without it the menu would not notice a click beside it.</summary>
        readonly HwndSource helper;
        string shownText;
        /// <summary>What a click on the last message does</summary>
        Action clicked;

        static RecordingCoordinator Coordinator { get { return RecordingCoordinator.Shared; } }

        public TrayIcon()
        {
            helper = new HwndSource(new HwndSourceParameters("Kadraj") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)Desktop.ToolWindow, Width = 0, Height = 0 });
            Size size = Forms.SystemInformation.SmallIconSize;
            idle = new Icon(Resources.Open("kadraj.ico"), size);
            recording = Dot(size.Width, Theme.Record);
            paused = Dot(size.Width, Theme.Warning);
            icon.MouseUp += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left || e.Button == Forms.MouseButtons.Right) Open(BuildMenu(), helper.Handle);
            };
            icon.BalloonTipClicked += delegate { clicked(); };
            Coordinator.StatusChanged += ShowTime;
            Update();
            icon.Visible = true;
        }

        /// <param name="paint">One of the colours of the theme, as it is for the dark</param>
        static Icon Dot(int size, System.Windows.Media.Brush paint)
        {
            System.Windows.Media.Color c = ((System.Windows.Media.SolidColorBrush)paint).Color;
            Color color = Color.FromArgb(c.R, c.G, c.B);
            using (Bitmap b = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (SolidBrush brush = new SolidBrush(color))
                using (Pen pen = new Pen(color, size / 10f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float inset = size * 0.26f, line = size / 10f / 2 + 0.5f;
                    g.DrawEllipse(pen, line, line, size - 2 * line - 1, size - 2 * line - 1);
                    g.FillEllipse(brush, inset, inset, size - 2 * inset - 0.5f, size - 2 * inset - 0.5f);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        public void Update()
        {
            icon.Icon = Coordinator.Phase != RecordingPhase.Recording ? idle : Coordinator.IsPaused ? paused : recording;
            shownText = null;
            ShowTime();
        }

        void ShowTime()
        {
            string text = "Kadraj";
            if (Coordinator.Phase == RecordingPhase.Recording)
            {
                text = "Kadraj – " + (Coordinator.IsKeeping ? Format.Last(Coordinator.Status.Kept) : Format.Clock(Coordinator.Status.Elapsed))
                    + (Coordinator.IsPaused ? " (" + Text.Get("duraklatıldı") + ")" : "");
                Icon now = Coordinator.IsPaused ? paused : recording;
                if (icon.Icon != now) icon.Icon = now;
            }
            if (text == shownText) return;
            shownText = text;
            icon.Text = text;
        }

        /// <param name="onClick">Otherwise a click opens the library.</param>
        public void Tell(string title, string text, Action onClick = null)
        {
            clicked = onClick ?? KadrajApp.OpenLibrary;
            icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.None);
        }

        /// <summary>
        /// Opens a menu that belongs to no window, with one of ours in front. That must not be the menu's own: when Windows gives the
        /// keyboard to that, WPF takes it away from the menu, and a menu without the keyboard closes at once.
        /// </summary>
        internal static void Open(ContextMenu menu, IntPtr front)
        {
            menu.Opened += delegate
            {
                HwndSource own = (HwndSource)System.Windows.PresentationSource.FromVisual(menu);
                if (own != null && Coordinator.IsBusy) Desktop.HideFromCapture(own.Handle);
            };
            Desktop.SetForegroundWindow(front);
            menu.IsOpen = true;
        }

        public void Dispose()
        {
            Coordinator.StatusChanged -= ShowTime;
            icon.Visible = false;
            icon.Dispose();
            helper.Dispose();
        }
    }
}
