using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Brush = System.Windows.Media.Brush;
using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;
using Size = System.Drawing.Size;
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
        ContextMenu menu;
        /// <summary>Who was in front before the user went to the icon, the last one first</summary>
        readonly List<IntPtr> formers = new List<IntPtr>();
        readonly Desktop.WindowEvent watching;
        readonly IntPtr watch;

        static RecordingCoordinator Coordinator { get { return RecordingCoordinator.Shared; } }

        public TrayIcon()
        {
            helper = new HwndSource(new HwndSourceParameters("Kadraj") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)Desktop.ToolWindow, Width = 0, Height = 0 });
            watching = (hook, what, window, item, child, thread, time) => Remember(window);
            watch = Desktop.WatchForeground(watching);
            Trace("hook " + watch);
            Remember(Desktop.GetForegroundWindow());
            Size size = Forms.SystemInformation.SmallIconSize;
            idle = new Icon(Resources.Open("kadraj.ico"), size);
            recording = Dot(size.Width, Theme.Record);
            paused = Dot(size.Width, Theme.Warning);
            icon.MouseUp += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left || e.Button == Forms.MouseButtons.Right) OpenMenu();
            };
            icon.BalloonTipClicked += delegate
            {
                // No window opens into a recording. The menu says what is going on.
                if (Coordinator.IsBusy) OpenMenu();
                else clicked();
            };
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
            // Its lines are not true any more, and a recording that begins would show it.
            if (menu != null) menu.IsOpen = false;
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

        static void Trace(string what)
        {
            string file = System.Environment.GetEnvironmentVariable("KADRAJ_TRACE");
            if (!string.IsNullOrEmpty(file)) System.IO.File.AppendAllText(file, System.DateTime.Now.ToString("HH:mm:ss.fff") + "  " + what + "\r\n");
        }

        void OpenMenu()
        {
            Trace("menu opens, front " + Desktop.ClassName(Desktop.GetForegroundWindow()));
            ContextMenu now = menu = BuildMenu();
            now.Closed += delegate
            {
                if (menu == now) menu = null;
                GiveBackSoon();
            };
            Open(now, helper.Handle);
        }

        /// <summary>The way to the icon leads over windows of Windows that nobody wants to come back to.</summary>
        void Remember(IntPtr window)
        {
            Trace("seen " + window + " " + Desktop.ClassName(window) + (window == helper.Handle ? " (own)" : ""));
            if (window == helper.Handle)
            {
                // A question that was asked from the menu hands the keyboard back to where it was then: here.
                if (menu == null) GiveBackSoon();
                return;
            }
            if (window == IntPtr.Zero || OnTheWay.Contains(Desktop.ClassName(window))) return;
            formers.Remove(window);
            formers.Insert(0, window);
            if (formers.Count > 8) formers.RemoveAt(8);
        }

        /// <summary>The taskbar, the box of the hidden icons in Windows 10 and 11, what Windows puts in front for a moment, and the start menu and messages</summary>
        static readonly string[] OnTheWay = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow",
            "ForegroundStaging", "Windows.UI.Core.CoreWindow" };

        /// <summary>What was chosen in the menu comes first, and may bring a window to the front.</summary>
        void GiveBackSoon()
        {
            helper.Dispatcher.BeginInvoke((Action)GiveBack, DispatcherPriority.Background);
        }

        /// <summary>
        /// The keyboard does not stay with a window that nobody sees. If the last one is gone, or hidden because a recording begins,
        /// the one before it gets the keyboard.
        /// </summary>
        void GiveBack()
        {
            Trace("give back? menu " + (menu != null) + ", front " + Desktop.ClassName(Desktop.GetForegroundWindow()) + (Desktop.GetForegroundWindow() == helper.Handle ? " (own)" : ""));
            if (menu != null || helper.IsDisposed || Desktop.GetForegroundWindow() != helper.Handle) return;
            IntPtr next = formers.Find(w => Desktop.IsWindowVisible(w) && !Desktop.IsIconic(w) && !Desktop.IsCloaked(w));
            bool given = next != IntPtr.Zero && Desktop.SetForegroundWindow(next);
            Trace("give back to " + next + " " + Desktop.ClassName(next) + ": " + given + ", now " + Desktop.ClassName(Desktop.GetForegroundWindow()) + "; list " + string.Join(", ", formers.ConvertAll(w => w + " " + Desktop.ClassName(w) + " " + Desktop.IsWindowVisible(w) + Desktop.IsIconic(w) + Desktop.IsCloaked(w)).ToArray()));
        }

        /// <summary>The window of Kadraj from which the user has gone to the icon, as long as nothing else is in front; otherwise null.</summary>
        public Window Former
        {
            get
            {
                if (formers.Count == 0 || Desktop.GetForegroundWindow() != helper.Handle || !Desktop.IsWindowVisible(formers[0])) return null;
                HwndSource own = HwndSource.FromHwnd(formers[0]);
                return own == null ? null : own.RootVisual as KadrajWindow;
            }
        }

        /// <summary>
        /// Opens a menu that belongs to no window, with one of ours in front. That must not be the menu's own: when Windows gives the
        /// keyboard to that, WPF takes it away from the menu, and a menu without the keyboard closes at once.
        /// </summary>
        internal static void Open(ContextMenu menu, IntPtr front)
        {
            bool isHidden = Coordinator.IsBusy;
            if (isHidden && !Desktop.CanHideLayered) MakeSolid(menu);
            menu.Opened += delegate
            {
                HwndSource own = (HwndSource)PresentationSource.FromVisual(menu);
                if (own != null && isHidden) Desktop.HideFromCapture(own.Handle);
            };
            Desktop.SetForegroundWindow(front);
            menu.IsOpen = true;
        }

        /// <summary>
        /// Before Windows 11, Windows does not hide a window from recordings that lets something shine through. WPF opens every menu
        /// in such a one. Here it makes that one early, before there is a window, so that it can be told not to.
        /// </summary>
        static void MakeSolid(ContextMenu menu)
        {
            MethodInfo make = typeof(ContextMenu).GetMethod("HookupParentPopup", BindingFlags.Instance | BindingFlags.NonPublic);
            if (make == null) return;
            make.Invoke(menu, null);
            Popup popup = menu.Parent as Popup;
            if (popup == null) return;
            popup.AllowsTransparency = false;
            menu.ApplyTemplate();
            Border ground = VisualTreeHelper.GetChildrenCount(menu) == 0 ? null : VisualTreeHelper.GetChild(menu, 0) as Border;
            if (ground == null) return;
            // Nothing shines through beside round corners and below a shadow.
            ground.Margin = new Thickness();
            ground.CornerRadius = new CornerRadius();
            ground.Effect = null;
        }

        public void Dispose()
        {
            Desktop.UnhookWinEvent(watch);
            Coordinator.StatusChanged -= ShowTime;
            icon.Visible = false;
            icon.Dispose();
            helper.Dispose();
        }
    }
}
