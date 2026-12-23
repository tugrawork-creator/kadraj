using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.Design;
using Kadraj.Live;
using Kadraj.Recorder;

namespace Kadraj.App
{
    sealed partial class TrayIcon
    {
        /// <summary>How the recording is: for how long already, and whether it waits. The first line of the menu; there is nothing to choose in it.</summary>
        sealed class StatusLine
        {
            public readonly MenuItem Item = new MenuItem { Focusable = false, IsHitTestVisible = false, Height = 46 };
            readonly bool isKeeping;
            readonly TextBlock time = Ui.Text("", 20, FontWeights.ExtraBold), word = Ui.Text("", 14, null, Theme.Text2);
            readonly Ellipse dot = Theme.Paint(new Ellipse { Width = 12, Height = 12 }, Shape.FillProperty, Theme.Record);
            readonly TextBlock waits = Ui.Icon(Glyph.Pause, 14, Theme.Warning);

            public StatusLine(bool isKeeping)
            {
                this.isKeeping = isKeeping;
                Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
                // Both stand on one line.
                word.Margin = new Thickness(0, 4, 0, 0);
                Grid sign = new Grid { Width = 15 };
                sign.Children.Add(dot);
                sign.Children.Add(waits);
                Item.Icon = sign;
                Item.Header = Ui.Row(10, time, word);
            }

            public void Show(RecordingStatus s)
            {
                time.Text = isKeeping ? Format.Last(s.Kept) : Format.Clock(s.Elapsed);
                word.Text = isKeeping ? Text.Get("saklanıyor") : s.IsPaused ? Text.Get("Duraklatıldı") : Text.Get("Kaydediliyor");
                Ui.Show(dot, !s.IsPaused);
                Ui.Show(waits, s.IsPaused);
                AutomationProperties.SetName(Item, time.Text + " " + word.Text);
            }
        }

        public static ContextMenu BuildMenu()
        {
            return BuildMenu(Coordinator.Phase, Coordinator.IsKeeping, Coordinator.Status);
        }

        public static ContextMenu BuildMenu(RecordingPhase phase, bool isKeeping, RecordingStatus status)
        {
            // The menu belongs to no window that would look what Windows is set to.
            Theme.Follow();
            ContextMenu menu = new ContextMenu { Placement = PlacementMode.MousePoint, FontFamily = Theme.Font };
            TextOptions.SetTextFormattingMode(menu, TextFormattingMode.Ideal);
            string recordKeys = HotKeys.IsAvailable ? HotKeys.RecordName : null;
            switch (phase)
            {
                case RecordingPhase.Recording:
                    StatusLine line = new StatusLine(isKeeping);
                    line.Show(status);
                    // The time goes on while one looks at it.
                    Action changed = delegate { line.Show(Coordinator.Status); };
                    menu.Opened += delegate { Coordinator.StatusChanged += changed; };
                    menu.Closed += delegate { Coordinator.StatusChanged -= changed; };
                    menu.Items.Add(line.Item);
                    menu.Items.Add(new Separator());
                    if (isKeeping) menu.Items.Add(Ui.MenuItem(Text.Get("Klip Kaydet"), Coordinator.Mark, Glyph.Save, HotKeys.CanMark ? HotKeys.MarkName : null));
                    menu.Items.Add(Ui.MenuItem(isKeeping ? Coordinator.HasDesk ? Text.Get("Yayını ve Saklamayı Bitir") : Text.Get("Saklamayı Bitir") : Text.Get("Durdur"), delegate { Task t = Coordinator.Stop(); }, Glyph.Stop, recordKeys));
                    if (!isKeeping) menu.Items.Add(Ui.MenuItem(status.IsPaused ? Text.Get("Devam Et") : Text.Get("Duraklat"), Coordinator.TogglePause, status.IsPaused ? Glyph.Play : Glyph.Pause, HotKeys.CanPause ? HotKeys.PauseName : null));
                    if (Coordinator.HasDesk && status.Replay != ReplayState.None)
                        menu.Items.Add(Ui.MenuItem(Text.Get(status.Replay == ReplayState.Runs ? "Canlıya Dön" : "Tekrar Göster"), Coordinator.ToggleReplay, Glyph.History, HotKeys.ReplayName));
                    if (Coordinator.HasDesk) menu.Items.Add(Ui.MenuItem(Text.Get("Yayın Masası…"), delegate { Coordinator.ToggleDesk(); }, Glyph.Live));
                    menu.Items.Add(KadrajApp.ShotItem());
                    if (isKeeping) break;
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
                    menu.Items.Add(new MenuItem { Header = Text.Get("Kayıt kaydediliyor…"), Icon = Ui.Icon(Glyph.Save, 13, Theme.Text2), IsEnabled = false });
                    break;
                default:
                    // The shortcut opens the recorder window as long as there is nothing to record once more. While that is open, it
                    // begins what is chosen there, and is told there.
                    bool isFirst = Coordinator.LastOptions == null;
                    if (KadrajApp.IsRecorderOpen) recordKeys = null;
                    menu.Items.Add(Ui.MenuItem(Text.Get("Yeni Kayıt…"), KadrajApp.OpenRecorder, Glyph.Record, isFirst ? recordKeys : null));
                    if (!isFirst) menu.Items.Add(Ui.MenuItem(Text.Get("Son Ayarlarla Hemen Kaydet"), KadrajApp.RecordAgain, Glyph.Lightning, recordKeys));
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
    }
}
