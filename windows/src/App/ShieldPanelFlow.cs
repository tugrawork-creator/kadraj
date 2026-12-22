using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Recorder;
using Kadraj.Shield;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>Instead of what the user has open. In every test of windows.</summary>
        static List<Programs.Shown> MadeUpPrograms()
        {
            string[] names = { "Çizim Defteri", "Gökyüzü", "Lonca Sohbet", "Müzik Kutusu", "Notlarım", "Ork Vadisi", "Tarayıcı" };
            List<Programs.Shown> all = new List<Programs.Shown>();
            for (int i = 0; i < names.Length; i++) all.Add(new Programs.Shown { Key = "made-up-" + i, Name = names[i], IsOpen = true, Sign = i == 4 ? null : MadeUpSign(i) });
            foreach (string key in new[] { Programs.TheDesktop, Programs.TheTaskbar }) all.Add(new Programs.Shown { Key = key, Name = Programs.NameOf(key), IsOpen = true });
            return all;
        }

        static BitmapSource MadeUpSign(int n)
        {
            uint[] colours = { 0xFFE8743B, 0xFF4C8DF6, 0xFF7A5AF8, 0xFFE0457B, 0, 0xFF2FA36B, 0xFFF2B53A };
            const int side = 48;
            uint[] pixels = new uint[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    double dx = Math.Max(0, Math.Abs(x - 23.5) - 13), dy = Math.Max(0, Math.Abs(y - 23.5) - 13);
                    if (dx * dx + dy * dy > 100) continue;
                    pixels[y * side + x] = (x - 23.5) * (x - 23.5) + (y - 23.5) * (y - 23.5) < 90 ? 0xFFFFFFFF : colours[n];
                }
            BitmapSource b = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
            b.Freeze();
            return b;
        }

        /// <summary>
        /// "--ui-shield-panel": how the user chooses what a stream shows: the card in the recorder, the words that are never seen,
        /// the bar while it streams, its question and the list. The programs are made up; nothing is recorded or streamed.
        /// </summary>
        public static int ShieldPanel(string output)
        {
            Start(output);
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "other", Name = "Mikrofon (USB Audio)" } }; };
            CaptureSource display = new CaptureSource { Device = "1", Title = "Dahili Ekran", Bounds = new RectI { Right = 2560, Bottom = 1600 }, IsPrimary = true };
            RecorderWindow.DisplayList = delegate { return new List<CaptureSource> { display }; };
            RecorderWindow.WindowList = delegate { return PaintedSources.Windows(3); };
            SourceViews.Painter = PaintedSources.Paint;
            Settings.Shared.LiveService = LiveServices.Twitch;
            ChooseShown();
            AskWhileStreaming(display);
            Dialog.Robot = null;
            return Finish();
        }

        /// <summary>Of windows that are built but not shown nothing counts as visible: the ones that nobody has put away.</summary>
        static IEnumerable<T> Unseen<T>(DependencyObject root) where T : UIElement
        {
            return All<T>(root).Where(delegate(T e)
            {
                for (DependencyObject d = e; d != null && d != root; d = VisualTreeHelper.GetParent(d))
                    if (d is UIElement && ((UIElement)d).Visibility != Visibility.Visible) return false;
                return true;
            });
        }

        static bool SaysUnseen(DependencyObject root, string text)
        {
            return Unseen<TextBlock>(root).Any(t => t.Text == text);
        }

        static ButtonBase UnseenButton(Window window, string turkish)
        {
            return Unseen<ButtonBase>((DependencyObject)window.Content).First(b => TextOf(b) == Text.Get(turkish));
        }

        static void ChooseShown()
        {
            Console.WriteLine("Kayıt penceresindeki kart");
            Settings all = Settings.Shared;
            all.Live = false;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(1200);
            ShieldCard card = (ShieldCard)Field(recorder, "shield");
            Check(card.Visibility != Visibility.Visible && card.Rules() == null, "yayın kapalıyken kart yok");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(300);
            Check(card.Visibility == Visibility.Visible && !card.IsOpen && !all.Shield && card.Rules() == null, "yayınla birlikte geliyor, kendiliğinden açık değil");
            Shoot(recorder, "shield-card-off");
            Press((ToggleButton)Field(card, "power"));
            Wait(400);
            Check(card.IsOpen && all.Shield && !((LiveCard)Field(recorder, "live")).IsOpen, "açılınca seçenekleri görünüyor, öteki kartlar kapanıyor");
            ShieldRules rules = card.Rules();
            Check(rules != null && !rules.AllowsAll && rules.Allowed.Length == 0 && rules.ReadsTexts && !rules.LetsGameIn, "hiçbir şey seçilmeden hiçbir program görünmüyor");
            Shoot(recorder, "shield-card-empty");
            RingsAreWhole(recorder, recorder, "kayıt penceresi, kalkan");

            List<string> told = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                told.Add(title);
                return 0;
            };
            LiveServices.SaveKey(LiveServices.Twitch, "test_key_for_nobody_0000");
            Press(Button(recorder, "Kayda ve Yayına Başla"));
            Wait(300);
            Check(told.Count == 1 && told[0] == Text.Get("Yayında ne görünsün?") && !RecordingCoordinator.Shared.IsBusy, "hiçbir şey görünmeyecekken başlamadan söylüyor: " + string.Join(", ", told));

            ShieldList list = (ShieldList)Field(card, "list");
            WaitFor(() => list.All != null, 3000);
            Popup popup = (Popup)Field(card, "popup");
            Shoot(Laid((FrameworkElement)popup.Child), "shield-card-list");
            ToggleButton[] switches = All<ToggleButton>(list).ToArray();
            Check(switches.Length == 9, "listede açık programlar, masaüstü ve görev çubuğu var: " + switches.Length);
            Press(switches[2]);
            Press(switches[5]);
            Wait(100);
            Check(card.Rules().Allowed.OrderBy(k => k).SequenceEqual(new[] { "made-up-2", "made-up-5" }) && all.ShieldPrograms.Select(p => p.Name).SequenceEqual(new[] { "Lonca Sohbet", "Ork Vadisi" }), "seçilenler görünüyor");
            Shoot(recorder, "shield-card-chosen");
            Press(switches[2]);
            Check(card.Rules().Allowed.SequenceEqual(new[] { "made-up-5" }), "geri alınan görünmüyor");
            Press(switches[2]);
            all.LetStreamsShow("gone.exe", "Eski Oyun", true);
            list.Load();
            Wait(300);
            Shoot(Laid((FrameworkElement)popup.Child), "shield-card-list-chosen");
            Check(SaysUnseen(list, "Eski Oyun") && SaysUnseen(list, Text.Get("Şu an açık değil")), "seçilip kapatılan program da listede");
            all.LetStreamsShow("gone.exe", "Eski Oyun", false);
            all.Save();
            string kept = File.ReadAllText(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS"));
            Settings again = Models.Json.To<Settings>(Models.Json.Parse(kept));
            Check(again.Shield && again.ShieldTexts && !again.ShieldShowsAll && again.ShieldPrograms.Count == 2 && again.ShieldPrograms.Exists(p => p.Key == "made-up-5" && p.Name == "Ork Vadisi"), "seçilenler ayarlarda kalıyor");

            Console.WriteLine("Asla görünmesin");
            Button words = (Button)Field(card, "words");
            string[] before = NeverShown.Words;
            Dialog.RobotText = " Deneme Sokağı,  ab , Örnek Kişi,örnek kişi,";
            told.Clear();
            Press(words);
            Check(told.Count == 1 && NeverShown.Words.SequenceEqual(new[] { "Deneme Sokağı", "Örnek Kişi" }) && !ReferenceEquals(before, NeverShown.Words), "sözler ayrıldı, çok kısa ve yinelenen atıldı: " + string.Join(" | ", NeverShown.Words));
            Check(ReferenceEquals(NeverShown.Words, card.Rules().Never) && Says(card, Text.Format("Asla görünmesin: %lld söz", 2)), "yayın kuralında ve kartta");
            all.Save();
            Check(!File.ReadAllText(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")).Contains("Deneme Sokağı"), "ayar dosyasında yok");
            Dialog.RobotText = string.Join(",", Enumerable.Range(0, 200).Select(i => "uzun söz " + i));
            told.Clear();
            Press(words);
            Check(told.Count == 2 && NeverShown.Words.Length == 2, "çok uzun liste alınmıyor, eskisi kalıyor");
            Dialog.RobotText = "";
            Press(words);
            Check(NeverShown.Words.Length == 0, "boş bırakınca siliniyor");
            Dialog.RobotText = null;

            Console.WriteLine("Neyin kaydedildiğine göre");
            Press((ButtonBase)Button(card, "Her şey"));
            Wait(200);
            Check(card.Rules().AllowsAll && card.Rules().ReadsTexts && !IsShown(card, "chosen") && !IsShown(card, "texts"), "“Her şey”: yalnızca özel yazılar kapanıyor");
            Shoot(recorder, "shield-card-all");
            Press((ButtonBase)Button(card, "Seçtiklerim"));
            Press((ToggleButton)Field(card, "texts"));
            Check(!card.Rules().ReadsTexts && !card.Rules().AllowsAll, "yazılar istenirse açık kalıyor");
            Press((ToggleButton)Field(card, "texts"));
            card.Show(RecordingKind.Game, true);
            Wait(100);
            Check(card.Rules().LetsGameIn && !card.Rules().AllowsAll, "oyunda oyun kendiliğinden görünüyor");
            Shoot(recorder, "shield-card-game");
            all.ShieldPrograms.Clear();
            told.Clear();
            Check(card.IsReady() && told.Count == 0, "oyunda program seçmeden de başlanıyor");
            // The highest it can be. On a small display the window gets smaller as a whole.
            FrameworkElement start = (FrameworkElement)Field(recorder, "start");
            double free = start.TranslatePoint(new Point(), recorder).Y - ((FrameworkElement)Field(recorder, "options")).TranslatePoint(new Point(0, ((FrameworkElement)Field(recorder, "options")).ActualHeight), recorder).Y;
            Check(free >= 0, "kart düğmenin üstüne binmiyor: " + Say(free));
            card.Show(RecordingKind.Window, true);
            Wait(100);
            Check(card.Rules().AllowsAll && card.Rules().ReadsTexts && card.IsReady() && !IsShown(card, "mode") && !IsShown(card, "chosen"), "tek pencerede yalnızca yazılar soruluyor");
            Shoot(recorder, "shield-card-window");
            recorder.Close();
            Wait(200);
        }

        static void AskWhileStreaming(CaptureSource display)
        {
            Console.WriteLine("Yayın sürerken");
            RecordingCoordinator c = RecordingCoordinator.Shared;
            Settings.Shared.ShieldPrograms.Clear();
            ShieldRules rules = new ShieldRules(new[] { "made-up-5" });
            typeof(RecordingCoordinator).GetField("shield", Inner).SetValue(c, rules);
            Check(c.Shield == null, "kayıt yokken kalkan da yok");
            typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", Inner).SetValue(c, RecordingPhase.Recording);
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", Inner);
            Action<ShieldStatus> tell = delegate(ShieldStatus s)
            {
                set.Invoke(c, new object[] { new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Peak = 0.1f, Live = LiveState.Live, LiveName = "Twitch", LiveRate = 5.8, Shield = s } });
            };
            ControlBarWindow bar = new ControlBarWindow(c, display);
            RecordingSignWindow sign = new RecordingSignWindow(c, display);
            Button tile = (Button)Field(bar, "shieldButton");
            tell(null);
            Check(tile.Visibility != Visibility.Visible, "kalkansız yayında düğmesi yok");
            tell(new ShieldStatus());
            Check(tile.Visibility == Visibility.Visible && !IsShown(bar, "shieldRow"), "kalkanlı yayında var, soru yok");
            ShootFloating(bar, "bar-shield");

            // A folder came up in front of what may be seen.
            ShieldStatus over = new ShieldStatus { Hidden = new[] { "c:\\programs\\made-up\\mail.exe", null }, Front = "c:\\programs\\made-up\\mail.exe" };
            tell(over);
            Check(!IsShown(bar, "shieldRow"), "hemen sormuyor");
            Wait(500);
            tell(new ShieldStatus());
            Wait(700);
            tell(over);
            Check(!IsShown(bar, "shieldRow"), "gelip geçen pencereyi sormuyor");
            Wait(1100);
            tell(over);
            string name = Programs.NameOf(over.Front);
            Check(IsShown(bar, "shieldRow") && SaysUnseen((DependencyObject)bar.Content, Text.Format("%@ yayında gizli", name)), "kalan pencereyi soruyor: " + name);
            Check(((TextBlock)Field(sign, "clock")).Text == Text.Format("Yayında gizli: %@", name), "oyunun üstündeki işaret de söylüyor");
            Check(tile.ToolTip.ToString().Contains(name), "ipucunda adı var: " + tile.ToolTip);
            ShootFloating(bar, "bar-shield-question");
            Shoot(Laid((FrameworkElement)sign.Content), "sign-shield");
            Press(UnseenButton(bar, "Gizli Kalsın"));
            Wait(1100);
            tell(over);
            Check(!IsShown(bar, "shieldRow") && !rules.Allows(over.Front), "“Gizli Kalsın”: gizli, bir daha sormuyor");

            ShieldStatus away = new ShieldStatus { Hidden = new[] { "made-up-6" }, Front = "made-up-6", IsAway = true };
            tell(away);
            Wait(1100);
            tell(away);
            Check(IsShown(bar, "shieldRow") && SaysUnseen((DependencyObject)bar.Content, Text.Get("Gizlisin")), "izleyici yalnızca kartı görürken çubuk söylüyor");
            ShootFloating(bar, "bar-shield-away");
            Press(UnseenButton(bar, "Göster"));
            Check(rules.Allows("made-up-6") && Settings.Shared.ShieldPrograms.Exists(p => p.Key == "made-up-6") && !IsShown(bar, "shieldRow"), "“Göster”: hemen görünüyor, sonraki yayında da");
            tell(new ShieldStatus());
            Check(SaysUnseen((DependencyObject)bar.Content, Text.Get("Kalkan")), "sonra yine kalkan");
            tell(new ShieldStatus { CannotRead = true });
            Check(c.Status.Warning == Text.Get("Özel yazılar kapatılamıyor: Windows yazıları okuyamıyor"), "okuyamayan Windows'ta uyarı var");
            ShootFloating(bar, "bar-shield-cannot-read");

            Console.WriteLine("Yayındaki liste");
            tell(new ShieldStatus { Texts = 3, Glasses = new[] { "c:\\programs\\made-up\\overlay.exe" } });
            Desktop.PointI above = new Desktop.PointI(1280, 1400);
            ShieldPanelWindow panel = new ShieldPanelWindow(c, display, above);
            ShieldList list = (ShieldList)Field(panel, "list");
            WaitFor(() => list.All != null, 3000);
            Wait(100);
            Shoot(Laid((FrameworkElement)panel.Content), "panel-shield-first");
            Wait(300);
            ShootFloating(panel, "panel-shield");
            ToggleButton[] switches = All<ToggleButton>(list).ToArray();
            Check(switches.Length == 9 && switches[0].IsChecked == true && switches[1].IsChecked == true && switches.Count(b => b.IsChecked == true) == 2, "liste yayının gösterdiğini gösteriyor, onlar başta");
            Press(switches[4]);
            Check(rules.Allows("made-up-2"), "buradan açılan hemen görünüyor");
            switches = All<ToggleButton>(list).ToArray();
            int withdrawn = rules.Withdrawn;
            Press(switches[0]);
            Check(!rules.Allows("made-up-5") && rules.Withdrawn == withdrawn + 1, "kapatılan hemen gizleniyor");
            Check(((TextBlock)Field(panel, "news")).Text.Split('\n')[0] == Text.Format("Şu an %lld özel yazı kapalı.", 3), "kaç yazının kapalı olduğu yazıyor");
            object place = typeof(ShieldPanelWindow).GetMethod("Position", Inner).Invoke(panel, new object[] { 400, 500 });
            Desktop.PointI at = (Desktop.PointI)place;
            Check(at.X == 1080 && at.Y > 850 && at.Y + 500 < 1440, "düğmenin üstünde duruyor: " + at.X + ", " + at.Y);
            panel.Close();
            ContextMenu menu = TrayIcon.BuildMenu(RecordingPhase.Recording, false, c.Status);
            Check(menu.Items.OfType<MenuItem>().Any(i => Text.Get("Yayında Görünenler…").Equals(i.Header)), "saatin yanındaki menüde de var");
            ShootMenu(menu, "menu-shield");

            ShieldRules everything = new ShieldRules(null);
            typeof(RecordingCoordinator).GetField("shield", Inner).SetValue(c, everything);
            panel = new ShieldPanelWindow(c, display, above);
            Wait(200);
            ShootFloating(panel, "panel-shield-all");
            Check(!All<ToggleButton>((DependencyObject)panel.Content).Any(), "“Her şey” seçiliyken seçilecek program yok");
            panel.Close();
            typeof(RecordingCoordinator).GetField("shield", Inner).SetValue(c, null);
            typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", Inner).SetValue(c, RecordingPhase.Idle);
            set.Invoke(c, new object[] { new RecordingStatus() });
            bar.Close();
            sign.Close();
        }
    }
}
