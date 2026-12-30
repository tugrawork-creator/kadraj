using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>The card for the chat: only with a stream to Twitch, and with room for all four of them.</summary>
        static void ChatCardShots(RecorderWindow recorder, LiveCard live)
        {
            Settings all = Settings.Shared;
            ChatCard card = (ChatCard)Field(recorder, "chat");
            Check(card.Visibility == Visibility.Collapsed && card.Chosen() == null, "yayın yokken sohbet kartı yok");
            LiveServices.SaveKey(LiveServices.Twitch, "test_key_for_nobody_0000");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Press(Button(recorder, "YouTube"));
            Wait(200);
            Check(card.Visibility == Visibility.Collapsed, "yalnızca YouTube'a yayında Twitch sohbeti yok");
            StartButton start = (StartButton)Field(recorder, "start");
            Action<string> fits = delegate(string which)
            {
                Rect button = start.TransformToAncestor(recorder).TransformBounds(new Rect(start.RenderSize));
                FrameworkElement last = (FrameworkElement)Field(recorder, "options");
                double end = last.TransformToAncestor(recorder).TransformBounds(new Rect(last.RenderSize)).Bottom;
                Check(end <= button.Top, which + " açıkken düğmeye yer var: " + (int)end + " ≤ " + (int)button.Top);
            };
            FoldCard options = (FoldCard)Field(recorder, "options");
            options.IsOpen = true;
            Wait(400);
            Check(All<ToggleButton>(options).Count(b => b.IsVisible && !(b is RadioButton)) == 4, "ayarların dört anahtarı da var: öteki çıkışlar ve yayında yakınlaştırma da");
            fits("sohbetsiz yayında ayarlar kartı");
            Shoot(recorder, "recorder-live-options-open");
            // The services are in the other card, which has closed for this one.
            live.IsOpen = true;
            Wait(400);
            Check(!options.IsOpen, "yayın kartı açılınca ayarlar kapanıyor");
            Press(Button(recorder, "Twitch"));
            Wait(300);
            Check(card.Visibility == Visibility.Visible && !all.Chat && card.Chosen() == null, "Twitch'e yayında öneriliyor, kendiliğinden açılmıyor");
            live.IsOpen = true;
            Wait(400);
            fits("yayın kartı");
            Shoot(recorder, "recorder-chat-live-open");
            // The highest it gets: another service that is ready, and chosen
            all.LiveKick = "rtmps://ingest.example.org/app";
            LiveServices.SaveKey(LiveServices.Kick, "test_key_for_nobody_1111");
            all.LiveAlso.Add(LiveServices.Kick);
            Press(Button(recorder, "YouTube"));
            Press(Button(recorder, "Twitch"));
            Wait(300);
            fits("iki servisli yayın kartı");
            all.LiveAlso.Clear();
            LiveServices.ForgetKey(LiveServices.Kick);
            Press(Button(recorder, "YouTube"));
            Press(Button(recorder, "Twitch"));
            Press(Button(recorder, "Twitch sohbetini göster"));
            Wait(400);
            Check(card.IsOpen && !live.IsOpen && all.Chat, "sohbet açıldı, öteki kart kapandı");
            string title = null;
            Dialog.Robot = delegate(string t, string[] buttons)
            {
                title = t;
                return 0;
            };
            Check(!card.IsReady() && title == Text.Get("Kimin sohbeti görünsün?"), "kanal adı yokken soruyor");
            TextBox channel = (TextBox)Field(card, "channel");
            ButtonBase page = Button(recorder, "Sohbeti Twitch'te aç, uygunsuz mesajı orada bildir");
            channel.Text = "iki kelime";
            Check(!page.IsEnabled, "ad olmayan şeyle Twitch'teki sohbet açılamıyor");
            Check(!card.IsReady() && channel.Text == "iki kelime" && all.ChatChannel == "", "ad olmayan şey yerinde duruyor, ayarlara yazılmıyor");
            channel.Text = "https://www.twitch.tv/Ornek_Kanal";
            Check(card.IsReady() && channel.Text == "ornek_kanal" && all.ChatChannel == "ornek_kanal", "adresten kanal adı çıktı: " + channel.Text);
            Outside.Opened.Clear();
            Press(page);
            Check(Outside.Opened.Count == 1 && Outside.Opened[0] == "https://www.twitch.tv/popout/ornek_kanal/chat", "mesajların bildirilebildiği yer açılıyor: " + string.Join(" ", Outside.Opened));
            Press(Button(recorder, "Sağ üst"));
            ChatOptions chosen = card.Chosen();
            Check(chosen != null && chosen.Channel == "ornek_kanal" && chosen.Corner == 1 && chosen.Clips == ChatOptions.Trusted, "seçilenler kayda gidiyor");
            Wait(300);
            fits("sohbet kartı");
            Shoot(recorder, "recorder-chat-open");
            RingsAreWhole(recorder, recorder, "sohbet kartı");
            ((FoldCard)Field(recorder, "shield")).IsOpen = true;
            Wait(400);
            fits("kalkan kartı");
            Shoot(recorder, "recorder-chat-shield-open");
            ((FoldCard)Field(recorder, "options")).IsOpen = true;
            Wait(400);
            fits("ayarlar kartı");
            Shoot(recorder, "recorder-chat-options-open");
            ((FoldCard)Field(recorder, "options")).IsOpen = false;
            Wait(400);
            Shoot(recorder, "recorder-chat-closed");
            all.Chat = false;
            LiveServices.ForgetKey(LiveServices.Twitch);
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
        }

        static bool IsWritten(DependencyObject root, string text)
        {
            return All<TextBlock>(root).Any(t => t.IsVisible && new TextRange(t.ContentStart, t.ContentEnd).Text.Contains(text));
        }

        /// <summary>The chat over a game. The server is on this computer, and whoever writes is made up.</summary>
        static void ChatShots(CaptureSource display)
        {
            System.Net.Sockets.TcpListener listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port, clips = 0;
            TwitchChat.Server = () => new System.Net.Sockets.TcpClient("127.0.0.1", port).GetStream();
            try
            {
                ChatWindow window = new ChatWindow(new ChatOptions { Channel = "ornek_kanal" }, new TwitchChat("ornek_kanal"), delegate { clips++; return true; }, display);
                window.Show();
                using (System.Net.Sockets.TcpClient c = listener.AcceptTcpClient())
                using (StreamWriter server = new StreamWriter(c.GetStream(), new System.Text.UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
                {
                    int id = 0;
                    Action<string, string, string> says = delegate(string name, string tags, string text)
                    {
                        server.WriteLine("@display-name=" + name + ";id=m" + ++id + ";user-id=" + name.Length + ";" + tags + " :a!a@a PRIVMSG #ornek_kanal :" + text);
                    };
                    server.WriteLine("@room-id=1 :tmi.twitch.tv ROOMSTATE #ornek_kanal");
                    WaitFor(() => Says(window, "ornek_kanal"), 3000);
                    ShootFloating(window, "chat-begin");
                    says("Mavi_Baykuş", "color=#0000FF", "selam herkese, bugün hangi harita?");
                    says("deneme42", "color=", "buz haritası olsun");
                    says("AyIşığı", "color=#FF69B4;subscriber=1;badges=subscriber/6", "o son atış neydi öyle, ekranın karşısında bağırdım resmen, komşular uyandı, bunu bir daha yapabilirsen beş arkadaşımı daha getiriyorum buraya, söz veriyorum, hem de hemen bu akşam gelirler, hepsi seni izlemek istiyor");
                    says("TestYetkili", "color=#008000;mod=1;badges=moderator/1", "!klip");
                    says("kum_saati", "color=#8B4513", "\u0001ACTION alkışlıyor\u0001");
                    says("silinecek", "color=", "kötü bir söz");
                    WaitFor(() => IsWritten(window, "kötü bir söz"), 3000);
                    Check(clips == 1 && window.Room.Clipped != null && window.Room.Clipped.Name == "TestYetkili", "yetkilinin !klip'i klip oldu");
                    Check(!Says(window, Text.Format("%@ sohbeti burada görünecek", "ornek_kanal")), "mesaj gelince karşılama yazısı gidiyor");
                    server.WriteLine("@target-msg-id=m6 :tmi.twitch.tv CLEARMSG #ornek_kanal :kötü bir söz");
                    bool wasWritten = IsWritten(window, "kötü bir söz");
                    WaitFor(() => !IsWritten(window, "kötü bir söz"), 3000);
                    Check(wasWritten && !IsWritten(window, "kötü bir söz") && IsWritten(window, "alkışlıyor"), "silinen mesaj ekrandan da gidiyor");
                    ShootFloating(window, "chat");
                    for (int i = 0; i < 40; i++) says("sel" + i, "color=", "hızlı yazılan mesaj " + i);
                    WaitFor(() => IsWritten(window, "mesaj 39"), 3000);
                    Wait(100);
                    FrameworkElement plate = (FrameworkElement)window.Content;
                    Check(plate.ActualHeight <= window.Height && IsWritten(window, "mesaj 39") && !IsWritten(window, "mesaj 5"), "hızlı sohbette yalnızca sığanlar, en yenileri: " + (int)plate.ActualHeight);
                    ShootFloating(window, "chat-full");
                    server.WriteLine(":tmi.twitch.tv CLEARCHAT #ornek_kanal");
                    WaitFor(() => plate.Visibility != Visibility.Visible, 3000);
                    Check(plate.Visibility != Visibility.Visible, "boş sohbetten ekranda bir şey kalmıyor");
                }
                WaitFor(() => Says(window, Text.Get("Sohbete yeniden bağlanılıyor…")), 3000);
                Check(Says(window, Text.Get("Sohbete yeniden bağlanılıyor…")), "kopunca söyleniyor");
                window.Close();
            }
            finally
            {
                TwitchChat.Server = null;
                listener.Stop();
            }
        }

        /// <summary>One stream for several services: only those that are ready are offered, and only the chosen ones get it.</summary>
        static void SeveralServices(RecorderWindow recorder, LiveCard card)
        {
            Settings all = Settings.Shared;
            foreach (string s in LiveServices.All) LiveServices.ForgetKey(s);
            all.LiveAlso.Clear();
            LiveServices.SaveKey(LiveServices.Twitch, "test_key_for_nobody_0000");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Press(Button(recorder, "YouTube"));
            Press(Button(recorder, "Twitch"));
            Wait(200);
            WrapPanel others = (WrapPanel)Field(card, "others");
            Check(others.Children.Count == 0 && !IsShown(card, "othersRow"), "tek servis hazırken başka servis önerilmiyor");
            Check(Says(card, Text.Get("Windows'un kimlik kasasında saklı. Bir servis daha eklersen ikisine birden yayınlayabilirsin.")), "ikincisinin de eklenebileceği söyleniyor");
            Shoot(recorder, "recorder-live-one");
            LiveServices.SaveKey(LiveServices.Kick, "test_key_for_nobody_1111");
            all.LiveKick = "";
            Press(Button(recorder, "YouTube"));
            Press(Button(recorder, "Twitch"));
            Wait(200);
            Check(others.Children.Count == 0, "adresi eksik olan servis önerilmiyor");
            all.LiveKick = "rtmps://ingest.example.org/app";
            LiveServices.SaveKey(LiveServices.YouTube, "test-key-for-nobody-2222");
            Press(Button(recorder, "YouTube"));
            Press(Button(recorder, "Twitch"));
            Wait(200);
            ToggleButton[] chips = others.Children.Cast<ToggleButton>().ToArray();
            Check(chips.Length == 2 && chips.All(c => c.IsChecked == false) && card.Chosen().All.Length == 1, "hazır olanlar öneriliyor, kendiliğinden seçilmiyor: " + chips.Length);
            Press(chips[1]);
            Wait(100);
            LiveTarget target = card.Chosen();
            Check(target.Names == "Twitch + Kick" && target.All[1].Key == "test_key_for_nobody_1111" && target.All[1].Url == all.LiveKick, "seçilen servis de alıyor: " + target.Names);
            Check(((TextBlock)Field(card, "note")).Text.Contains((12.3).ToString("0.#", Text.Culture)) && ((TextBlock)Field(card, "note")).Text.Contains("Multistreaming"), "toplam hız ve Kick'in kuralı söyleniyor");
            Shoot(recorder, "recorder-live-several");
            card.IsOpen = false;
            Wait(400);
            Check(All<TextBlock>(card).Any(t => new TextRange(t.ContentStart, t.ContentEnd).Text.StartsWith("Twitch + Kick")), "kapalı kart ikisini de söylüyor");
            Shoot(recorder, "recorder-live-several-closed");
            card.IsOpen = true;
            Press(Button(recorder, "Kick"));
            Wait(200);
            target = card.Chosen();
            Check(target.Names == "Kick" && all.LiveAlso.Contains(LiveServices.Kick), "ana servis olarak seçilen iki kez gönderilmiyor: " + target.Names);
            Press(Button(recorder, "Twitch"));
            LiveServices.ForgetKey(LiveServices.Kick);
            Check(card.Chosen().Names == "Twitch", "anahtarı silinen servise gönderilmiyor");
            foreach (string s in LiveServices.All) LiveServices.ForgetKey(s);
            all.LiveAlso.Clear();
            Press(Button(recorder, "Kaydederken canlı yayın yap"));

            // While it runs: one of two services has trouble.
            RecordingStatus runs = new RecordingStatus { Live = LiveState.Live, LiveName = "Twitch + Kick" };
            Func<LiveState, string, RecordingStatus> with = delegate(LiveState state, string problem)
            {
                runs.LiveParts = new[] { new LivePart { Name = "Twitch", State = LiveState.Live }, new LivePart { Name = "Kick", State = state, Problem = problem } };
                return runs;
            };
            Check(with(LiveState.Live, null).Warning == null && with(LiveState.Connecting, null).Warning == null, "ikisi de iyiyken uyarı yok");
            Check(with(LiveState.Failed, "x").Warning == Text.Format("%@ yayını durdu, %@ sürüyor", "Kick", "Twitch") && runs.WarnsOfLive && !runs.WarnsOfLiveOnly, "biri durunca hangisi olduğu söyleniyor: " + runs.Warning);
            Check(with(LiveState.Reconnecting, null).Warning == Text.Format("%@ yayınına bağlanılamıyor, yeniden deneniyor", "Kick"), "kopan servis söyleniyor: " + runs.Warning);
        }

        /// <summary>
        /// "--ui-live": what can be seen of a stream: its card in the recorder and its sign in the control bar and on a game,
        /// and what becomes of a pasted address. With the settings of a test, keys stay in memory (LiveServices), never in
        /// Windows' store of passwords; nothing is started.
        /// </summary>
        public static int LiveShots(string output)
        {
            Start(output);
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "other", Name = "Mikrofon (USB Audio)" } }; };
            CaptureSource display = new CaptureSource { Device = "1", Title = "Dahili Ekran", Bounds = new RectI { Right = 2560, Bottom = 1600 }, IsPrimary = true };
            RecorderWindow.DisplayList = delegate { return new List<CaptureSource> { display }; };
            SourceViews.Painter = PaintedSources.Paint;
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(); };
            Settings.Shared.Live = true;
            Settings.Shared.LiveService = LiveServices.YouTube;

            // A computer with a second output: that is one more line among the settings.
            OtherOutputs.HasOthers = () => true;
            Settings.Shared.SystemAudio = true;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(1500);
            Shoot(recorder, "recorder-live-closed");
            LiveCard card = (LiveCard)Field(recorder, "live");
            Press(Button(recorder, "Canlı Yayın"));
            Wait(400);
            Check(card.IsOpen, "kart açıldı");
            Shoot(recorder, "recorder-live-youtube");
            List<string> told = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                told.Add(title);
                return 0;
            };
            Press(Button(recorder, "Kayda ve Yayına Başla"));
            Wait(300);
            Check(told.Count == 1 && told[0] == Text.Get("Yayın adresi eksik"), "adressiz YouTube başlamadı: " + string.Join(", ", told));
            Check(!RecordingCoordinator.Shared.IsBusy, "kayıt da başlamadı");

            // What is pasted reaches the settings only when the field is left: a key at its end goes to the store, and YouTube's
            // server without encryption becomes the one with it.
            TextBox address = (TextBox)Field(card, "address");
            Func<bool> isWarned = delegate { return Says(card, Text.Get("Şifresiz adres: anahtarın ağda görülebilir. Servis veriyorsa rtmps:// ile başlayanı kullan.")); };
            Action leave = delegate
            {
                address.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, address, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                Wait(100);
            };
            const string youTubeKey = "abcd-efgh-ijkl-mnop-qrst";
            address.Text = "rtmp://a.rtmp.youtube.com/live2/" + youTubeKey;
            Wait(100);
            Check(isWarned() && Settings.Shared.LiveYouTube.Length == 0, "yapıştırılan adres hemen ayarlara yazılmıyor, şifresiz olduğu söyleniyor");
            Shoot(recorder, "recorder-live-plain");
            leave();
            Check(address.Text == "rtmps://a.rtmps.youtube.com/live2" && Settings.Shared.LiveYouTube == address.Text, "anahtar adresten ayrıldı, adres şifreli oldu: " + address.Text);
            Check(LiveServices.Key(LiveServices.YouTube) == youTubeKey, "anahtar kasada");
            Check(!isWarned() && IsShown(card, "keptRow") && !IsShown(card, "key") && !IsShown(card, "page"), "uyarı gitti, anahtarın saklandığı görünüyor");
            Shoot(recorder, "recorder-live-key-taken");
            Settings.Shared.Save();
            string kept = File.ReadAllText(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS"));
            Check(!kept.Contains(youTubeKey) && kept.Contains("rtmps://a.rtmps.youtube.com/live2"), "ayar dosyasında anahtar yok");
            address.Text = "rtmp://b.rtmp.youtube.com/live2?backup=1";
            leave();
            Check(Settings.Shared.LiveYouTube == "rtmps://b.rtmps.youtube.com/live2?backup=1" && LiveServices.Key(LiveServices.YouTube) == youTubeKey,
                "yedek sunucu da şifreli, anahtar duruyor: " + Settings.Shared.LiveYouTube);

            // Another service: a server in the house is warned about, one on this computer is not; a short last part stays.
            Press(Button(recorder, "Özel"));
            Wait(200);
            address.Text = "rtmp://192.168.1.5/live";
            Wait(50);
            Check(isWarned(), "ağdaki şifresiz sunucu için uyarı var");
            address.Text = "rtmp://127.0.0.1/live";
            Wait(50);
            Check(!isWarned(), "bu bilgisayardaki sunucu için uyarı yok");
            address.Text = "rtmp://server.example/live/test";
            leave();
            Check(Settings.Shared.LiveOther == "rtmp://server.example/live/test" && LiveServices.Key(LiveServices.Other) == null, "kısa son parça adreste kaldı");
            address.Text = "rtmps://ingest.example.org/app/sk_abcdefghijklmnopqrstuvwxyz";
            address.RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, address.Text), false, DataFormats.UnicodeText));
            Wait(150);
            Check(address.Text == "rtmps://ingest.example.org/app" && LiveServices.Key(LiveServices.Other) == "sk_abcdefghijklmnopqrstuvwxyz", "yapıştırınca anahtar hemen ayrılıyor: " + address.Text);
            address.Text = "rtmps://other.example/app";
            Press(Button(recorder, "YouTube"));
            Wait(200);
            Check(Settings.Shared.LiveOther == "rtmps://other.example/app" && address.Text == Settings.Shared.LiveYouTube, "servis değişince yazılan adres kendi servisinde kaldı");

            string rest;
            Check(LiveServices.KeyAtEnd("rtmps://ingest.global-contribute.live-video.net/app/live_123456789_abcdefghijklmnopqrstuvwxyz1234", out rest) == "live_123456789_abcdefghijklmnopqrstuvwxyz1234"
                && rest == LiveServices.TwitchAddress, "Twitch anahtarı adresin sonundan ayrılıyor");
            Check(LiveServices.KeyAtEnd(LiveServices.TwitchAddress, out rest) == null && rest == LiveServices.TwitchAddress, "anahtarsız adres olduğu gibi");
            Check(LiveServices.Encrypted("rtmp://a.rtmp.youtube.com:1935/live2") == "rtmps://a.rtmps.youtube.com/live2"
                && LiveServices.Encrypted("rtmp://a.rtmp.youtube.com.example.org/live2") == "rtmp://a.rtmp.youtube.com.example.org/live2"
                && LiveServices.Encrypted("rtmp://live.twitch.tv/app") == "rtmp://live.twitch.tv/app", "yalnızca YouTube'un kendi sunucuları değişiyor");
            Check(LiveServices.IsPlain("RTMP://example.org/app") && !LiveServices.IsPlain("rtmps://example.org/app") && !LiveServices.IsPlain("rtmp://localhost/live"),
                "şifresiz adres tanınıyor");

            Press(Button(recorder, "Twitch"));
            Wait(300);
            Shoot(recorder, "recorder-live-twitch");
            RingsAreWhole(recorder, recorder, "kayıt penceresi");
            Check(Settings.Shared.LiveService == LiveServices.Twitch, "Twitch seçildi");
            told.Clear();
            if (LiveServices.Key(LiveServices.Twitch) == null)
            {
                Press(Button(recorder, "Kayda ve Yayına Başla"));
                Wait(300);
                Check(told.Count == 1 && told[0] == Text.Get("Yayın anahtarı eksik"), "anahtarsız Twitch başlamadı: " + string.Join(", ", told));
                Check(!RecordingCoordinator.Shared.IsBusy, "kayıt da başlamadı");
            }
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(200);
            Check(!Settings.Shared.Live && Button(recorder, "Kaydı Başlat") != null, "yayın kapandı, düğme yine kaydı söylüyor");
            Shoot(recorder, "recorder-live-off");
            SeveralServices(recorder, card);
            ChatCardShots(recorder, card);
            ChatShots(display);
            recorder.Close();
            Dialog.Robot = null;
            RecorderAnswers();
            StandInAnswers(display);

            // While a recording runs, a tooltip is in no recording, as the control bar is not.
            FieldInfo phase = typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
            Func<long> tipAffinity = delegate
            {
                ToolTip tip = new ToolTip { Content = "ipucu", Opacity = 0 };
                tip.IsOpen = true;
                Wait(300);
                HwndSource own = PresentationSource.FromVisual(tip) as HwndSource;
                uint affinity = 0;
                bool read = own != null && Desktop.GetWindowDisplayAffinity(own.Handle, out affinity);
                tip.IsOpen = false;
                Wait(100);
                return read ? (long)affinity : -1;
            };
            // What somebody causes who keeps the pointer on a button
            Func<bool> comes = delegate
            {
                ToolTipEventArgs e = (ToolTipEventArgs)Activator.CreateInstance(typeof(ToolTipEventArgs), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { true }, null);
                new Button().RaiseEvent(e);
                return !e.Handled;
            };
            long idle = tipAffinity();
            bool comesIdle = comes();
            phase.SetValue(RecordingCoordinator.Shared, RecordingPhase.Recording);
            long busy = tipAffinity();
            bool comesBusy = comes();
            phase.SetValue(RecordingCoordinator.Shared, RecordingPhase.Idle);
            Check(idle == 0 && busy == (Desktop.CanHideLayered ? 0x11 : 0), "ipucu yalnızca kayıt sürerken kayda girmiyor: " + idle + ", " + busy);
            Check(comesIdle && comesBusy == Desktop.CanHideLayered, "Windows gizleyemiyorsa kayıt sürerken ipucu hiç çıkmıyor: " + comesBusy);

            // The signs, with statuses as a running stream gives them.
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", BindingFlags.NonPublic | BindingFlags.Instance);
            ControlBarWindow bar = new ControlBarWindow(RecordingCoordinator.Shared, display);
            RecordingSignWindow sign = new RecordingSignWindow(RecordingCoordinator.Shared, display);
            string wrongKey = Text.Get("Servis yayını her seferinde hemen kapattı. Yayın anahtarı yanlış ya da eskimiş olabilir.");
            string unreachable = Text.Get("Yayın sunucusu bulunamadı. Adresi ve internet bağlantını kontrol et.");
            LiveState[] states = { LiveState.Connecting, LiveState.Connecting, LiveState.Live, LiveState.Reconnecting, LiveState.Failed };
            string[] problems = { null, unreachable, null, unreachable, wrongKey };
            string[] names = { "connecting", "unreachable", "live", "reconnecting", "failed" };
            FieldInfo warningRow = typeof(ControlBarWindow).GetField("warningRow", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < states.Length; i++)
            {
                RecordingStatus s = new RecordingStatus
                {
                    Elapsed = 754, Microphone = DeviceState.On, Peak = 0.3f, Live = states[i], LiveName = "Twitch", LiveRate = 5.8, LiveDropped = 3,
                    LiveProblem = problems[i]
                };
                set.Invoke(RecordingCoordinator.Shared, new object[] { s });
                ShootFloating(bar, "bar-" + names[i]);
                Shoot(Laid((FrameworkElement)sign.Content), "sign-" + names[i]);
                object tip = ((FrameworkElement)warningRow.GetValue(bar)).ToolTip;
                Console.WriteLine("  " + names[i] + ": " + (s.Warning ?? "uyarı yok") + (tip != null ? " | " + tip : ""));
                if (problems[i] != null)
                    Check(tip != null && tip.ToString().Contains(problems[i]), names[i] + ": uyarının üstüne gelince sebebi görünüyor");
            }
            Check(new RecordingStatus { Live = LiveState.Connecting, LiveProblem = unreachable }.Warning == Text.Get("Yayına bağlanılamıyor, yeniden deneniyor"),
                "bağlanamayan yayın uyarısı");

            // One of two services has given up.
            RecordingStatus two = new RecordingStatus
            {
                Elapsed = 754, Microphone = DeviceState.On, Peak = 0.3f, Live = LiveState.Live, LiveName = "Twitch + Kick", LiveRate = 6.1,
                LiveParts = new[] { new LivePart { Name = "Twitch", State = LiveState.Live, Dropped = 3 }, new LivePart { Name = "Kick", State = LiveState.Failed, Problem = wrongKey } }
            };
            set.Invoke(RecordingCoordinator.Shared, new object[] { two });
            ShootFloating(bar, "bar-several");
            Shoot(Laid((FrameworkElement)sign.Content), "sign-several");
            string bothTold = ((FrameworkElement)warningRow.GetValue(bar)).ToolTip as string ?? "";
            Check(bothTold.Contains("Twitch: ") && bothTold.Contains("Kick: ") && bothTold.Contains(wrongKey), "çubuktaki ipucu her servisi ayrı anlatıyor: " + bothTold.Replace("\n", " | "));

            // The internet has become too slow: the stream goes on, only less sharp.
            two.LiveParts = new LivePart[0];
            two.LiveName = "Twitch";
            two.LiveRate = 2.4;
            two.LiveIsLowered = true;
            set.Invoke(RecordingCoordinator.Shared, new object[] { two });
            ShootFloating(bar, "bar-lowered");
            Check(two.Warning == Text.Get("İnternet yavaş, yayın kalitesi düşürüldü"), "yavaş internet uyarısı");
            string whyLowered = ((FrameworkElement)warningRow.GetValue(bar)).ToolTip as string ?? "";
            Check(whyLowered.Contains(Text.Get("İnternetin hepsini taşıyamıyor. Yayın takılmasın diye görüntü şimdilik daha az ayrıntılı gidiyor, bağlantı düzelince kendiliğinden netleşir. Kaydın bundan etkilenmez.")), "uyarının üstüne gelince ne olduğu yazıyor");

            // The same bar without a stream, while it waits, and when it asks. And how all of it stands on a display.
            RecordingStatus plain = new RecordingStatus { Elapsed = 3725, Microphone = DeviceState.On, Camera = DeviceState.On, Peak = 0.1f, Marks = 2 };
            set.Invoke(RecordingCoordinator.Shared, new object[] { plain });
            ShootFloating(bar, "bar-plain");
            Shoot(Laid((FrameworkElement)sign.Content), "sign-plain");
            plain.Camera = DeviceState.Lost;
            plain.Microphone = DeviceState.Off;
            set.Invoke(RecordingCoordinator.Shared, new object[] { plain });
            ShootFloating(bar, "bar-camera-lost");
            plain.Camera = DeviceState.On;
            plain.IsPaused = true;
            plain.Live = LiveState.Failed;
            plain.LiveProblem = wrongKey;
            set.Invoke(RecordingCoordinator.Shared, new object[] { plain });
            ShootFloating(bar, "bar-paused");
            Shoot(Laid((FrameworkElement)sign.Content), "sign-paused");
            Check(((TextBlock)Field(bar, "warning")).Text == Text.Get("Yayın durdu, kayıt duraklatıldı"), "duraklatılmış kayıt için \"kayıt sürüyor\" demiyor");
            set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Camera = DeviceState.On, Peak = 0.1f, Marks = 2, Live = LiveState.Live, LiveName = "Twitch", LiveRate = 5.8 } });
            ShootScene(bar, "scene-recording", true, false);
            typeof(ControlBarWindow).GetMethod("Ask", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(bar, new object[] { true });
            ShootFloating(bar, "bar-question");
            CountdownWindow countdown = new CountdownWindow(3, display, false, true);
            ShootScene(countdown, "scene-countdown", true, true);
            countdown.Close();

            // What the user hears when the recording is over.
            string alertTitle, alertText;
            Project p = new Project { Duration = 60 };
            Check(RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = unreachable }, out alertTitle, out alertText) && alertTitle == Text.Get("Yayın başlamadı") &&
                alertText.StartsWith(unreachable), "başlamayan yayın kayıttan sonra söyleniyor: " + alertText);
            Check(RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = wrongKey, LiveBegan = true }, out alertTitle, out alertText) &&
                alertTitle == Text.Get("Yayın yarıda kaldı"), "yarıda kalan yayın kayıttan sonra söyleniyor");
            Check(!RecordingAlerts.Describe(new RecordingResult { Project = p }, out alertTitle, out alertText), "iyi giden yayından sonra uyarı yok");
            set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus() });
            sign.Close();
            SignAnswers(bar, display);
            bar.Close();
            return Finish();
        }

        /// <summary>What a window without a frame shows, with the room that its shadow takes.</summary>
        static void ShootFloating(OverlayWindow window, string name)
        {
            ShootScene(window, name, false, false);
        }

        /// <param name="isOnDisplay">With the desktop on which it floats</param>
        /// <param name="isFramed">With the corners around that</param>
        static void ShootScene(OverlayWindow window, string name, bool isOnDisplay, bool isFramed)
        {
            Grid scene = new Grid { Width = isOnDisplay ? 1280 : window.Width, Height = isOnDisplay ? 800 : window.Height, Background = Theme.Brush(0xFF5F6B73) };
            scene.Resources.MergedDictionaries.Add(Theme.Glass);
            TextElement.SetFontFamily(scene, Theme.Font);
            TextOptions.SetTextFormattingMode(scene, TextFormattingMode.Ideal);
            if (isOnDisplay) scene.Children.Add(new Image { Source = PaintedSources.Paint(PaintedSources.Displays()[0], 2560), Stretch = Stretch.Fill });
            for (int i = 0; isFramed && i < 4; i++)
                scene.Children.Add(new RecordingFrame.Mark
                {
                    Right = i % 2 == 1, Low = i >= 2, Width = RecordingFrame.Side, Height = RecordingFrame.Side,
                    HorizontalAlignment = i % 2 == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = i >= 2 ? VerticalAlignment.Bottom : VerticalAlignment.Top
                });
            object content = window.Content;
            window.Content = null;
            ContentControl all = new ContentControl { Content = content, Width = window.Width, Height = window.Height, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            if (window is ControlBarWindow) all.VerticalAlignment = VerticalAlignment.Bottom;
            scene.Children.Add(all);
            Shoot(Laid(scene), name, isOnDisplay ? 2 : 1);
            all.Content = null;
            window.Content = content;
        }

        static object Field(object o, string name)
        {
            return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
        }

        static bool IsShown(object o, string name)
        {
            return ((UIElement)Field(o, name)).Visibility == Visibility.Visible;
        }
    }
}
