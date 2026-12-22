using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Forms = System.Windows.Forms;

namespace Kadraj.App
{
    /// <summary>The icon beside the clock: shows that something is being recorded, and opens a menu.</summary>
    sealed class TrayIcon : IDisposable
    {
        readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
        readonly Icon idle, recording, paused;
        /// <summary>Holds the focus for the menu; without it the menu would not notice a click beside it.</summary>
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
            recording = Dot(size.Width, Color.FromArgb(255, 69, 79));
            paused = Dot(size.Width, Color.FromArgb(255, 210, 87));
            icon.MouseUp += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left || e.Button == Forms.MouseButtons.Right) OpenMenu();
            };
            icon.BalloonTipClicked += delegate { clicked(); };
            Coordinator.StatusChanged += ShowTime;
            Update();
            icon.Visible = true;
        }

        static Icon Dot(int size, Color color)
        {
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

        public static ContextMenu BuildMenu()
        {
            ContextMenu menu = new ContextMenu { Placement = PlacementMode.MousePoint };
            switch (Coordinator.Phase)
            {
                case RecordingPhase.Recording:
                    if (Coordinator.IsKeeping)
                    {
                        menu.Items.Add(Ui.MenuItem(Text.Get("Klip Kaydet"), Coordinator.Mark, Glyph.Save, HotKeys.CanMark ? HotKeys.MarkName : null));
                        menu.Items.Add(KadrajApp.ShotItem());
                        menu.Items.Add(Ui.MenuItem(Text.Get("Saklamayı Bitir"), delegate { Task t = Coordinator.Stop(); }, Glyph.Stop, HotKeys.IsAvailable ? HotKeys.RecordName : null));
                        break;
                    }
                    menu.Items.Add(Ui.MenuItem(Text.Get("Kaydı Durdur"), delegate { Task t = Coordinator.Stop(); }, Glyph.Stop, HotKeys.IsAvailable ? HotKeys.RecordName : null));
                    menu.Items.Add(Ui.MenuItem(Coordinator.IsPaused ? Text.Get("Devam et") : Text.Get("Duraklat"), Coordinator.TogglePause,
                        Coordinator.IsPaused ? Glyph.Play : Glyph.Pause, HotKeys.PauseName));
                    menu.Items.Add(KadrajApp.ShotItem());
                    MenuItem discard = Ui.MenuItem(Text.Get("Kaydı İptal Et ve Sil…"), KadrajApp.AskToDiscard, Glyph.Delete);
                    // Red, as deleting is in the library's menus.
                    Look.SetIsDangerous(discard, true);
                    menu.Items.Add(discard);
                    break;
                case RecordingPhase.Preparing:
                case RecordingPhase.Countdown:
                    menu.Items.Add(Ui.MenuItem(Text.Get("Kaydı İptal Et"), delegate { Task t = Coordinator.Cancel(); }, Glyph.Close));
                    break;
                case RecordingPhase.Finishing:
                    menu.Items.Add(new MenuItem { Header = Text.Get("Kayıt kaydediliyor…"), IsEnabled = false });
                    break;
                default:
                    menu.Items.Add(Ui.MenuItem(Text.Get("Yeni Kayıt…"), KadrajApp.OpenRecorder, Glyph.Record));
                    if (Coordinator.LastOptions != null)
                        menu.Items.Add(Ui.MenuItem(Text.Get("Son Ayarlarla Hemen Kaydet"), Coordinator.Toggle, Glyph.Lightning, HotKeys.IsAvailable ? HotKeys.RecordName : null));
                    menu.Items.Add(KadrajApp.ShotItem());
                    menu.Items.Add(new Separator());
                    menu.Items.Add(Ui.MenuItem(Text.Get("Kütüphane"), KadrajApp.OpenLibrary, Glyph.Library));
                    string version = UpdateChecker.Shared.AvailableVersion;
                    if (version != null) menu.Items.Add(Ui.MenuItem(Text.Format("Yeni Sürümü İndir (%@)…", version), UpdateChecker.OpenDownloadPage, Glyph.Download));
                    menu.Items.Add(new Separator());
                    KadrajApp.AddUpdateItems(menu);
                    break;
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Kadraj'dan Çık"), KadrajApp.Quit, Glyph.Exit));
            return menu;
        }

        void OpenMenu()
        {
            ContextMenu menu = BuildMenu();
            menu.Opened += delegate
            {
                HwndSource own = (HwndSource)System.Windows.PresentationSource.FromVisual(menu);
                if (own == null) return;
                if (Coordinator.IsBusy) Desktop.HideFromCapture(own.Handle);
                Desktop.SetForegroundWindow(own.Handle);
            };
            Desktop.SetForegroundWindow(helper.Handle);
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
