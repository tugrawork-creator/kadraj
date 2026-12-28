using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Keys = System.Windows.Input.Key;

namespace Kadraj.App
{
    static partial class UiTest
    {
        const BindingFlags Inner = BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>
        /// What the recorder says about devices that do not work, which window it takes, and what the keys do in it. A part of
        /// "--ui-live". Nothing is started here: the display of a test may be called like the real one.
        /// </summary>
        static void RecorderAnswers()
        {
            Console.WriteLine("Kayıt penceresi: aygıtlar");
            Settings settings = Settings.Shared;
            // Two of the same kind, and a camera that does not open.
            CaptureDevice first = new CaptureDevice { Id = "mic-a", Name = "Mikrofon (USB Audio)" }, second = new CaptureDevice { Id = "mic-b", Name = "Mikrofon (USB Audio)" };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { first, second }; };
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "file:yok.mp4", Name = "Web kamerası" } }; };
            RecorderWindow.Denies = delegate { return false; };
            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : 0.2f; };
            settings.Live = settings.CameraOnly = settings.Game = settings.Countdown = false;
            settings.SystemAudio = true;
            settings.MicrophoneId = second.Id;
            settings.MicrophoneName = second.Name;
            settings.CameraId = "file:yok.mp4";
            settings.CameraName = "Web kamerası";
            settings.LiveService = LiveServices.Other;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            DeviceCard microphone = (DeviceCard)Field(recorder, "microphoneCard"), camera = (DeviceCard)Field(recorder, "cameraCard");
            // What will be recorded, and what comes after that.
            Func<string[]> said = delegate { return ((TextBlock)Field(recorder, "sentence")).Text.Split(new[] { '.' }, 2); };
            Func<string, bool> isRecorded = delegate(string part) { return said()[0].Contains(Text.Get(part)); };
            Check((Says(camera, Text.Get("Açılamadı")) || Says(camera, Text.Get("Bağlı değil"))) && !isRecorded("kamera") && isRecorded("mikrofon") && isRecorded("bilgisayar sesi"),
                "açılamayan kamera kaydedilecekler arasında sayılmıyor: " + string.Join(".", said()));

            RecorderWindow.Denies = delegate { return true; };
            recorder.Refresh();
            Wait(300);
            Check(Says(microphone, Text.Get("İzin kapalı")) && Says(camera, Text.Get("İzin kapalı")), "Windows'un izin vermediği söyleniyor");
            Check(!isRecorded("mikrofon") && !isRecorded("kamera") && said()[1].Contains(Text.Get("Mikrofon izni yok")), "izin yoksa kapalı demiyor: " + string.Join(".", said()));
            List<string> near = new List<string>();
            foreach (DeviceCard card in new[] { camera, microphone, (DeviceCard)Field(recorder, "computerCard") })
            {
                // The switch as one sees it, and some air beside it.
                Rect power = new Rect(card.ActualWidth - 14 - 46 - 7, 14, 46 + 7, 28);
                foreach (TextBlock t in All<TextBlock>(card))
                    if (t.IsVisible && !t.IsDescendantOf(card.Power) && new Rect(t.TranslatePoint(new Point(), card), t.RenderSize).IntersectsWith(power)) near.Add(t.Text);
            }
            Check(near.Count == 0, "yazılar düğmelere değmiyor " + string.Join(", ", near));
            foreach (DeviceCard card in new[] { camera, microphone })
            {
                ButtonBase open = Button(card, "Windows Ayarları");
                Point end = open.TranslatePoint(new Point(open.ActualWidth, open.ActualHeight), card);
                Check(end.X <= card.ActualWidth - 10 && end.Y <= card.ActualHeight - 6 && open.ActualWidth >= open.DesiredSize.Width - 0.5 && IsShown(card, "alarm"),
                    "\"Windows Ayarları\" karta sığıyor: " + end.X.ToString("0") + " / " + card.ActualWidth.ToString("0") + ", " + end.Y.ToString("0") + " / " + card.ActualHeight.ToString("0"));
            }
            Shoot(recorder, "recorder-forbidden");
            RecorderWindow.Denies = delegate { return false; };
            recorder.Refresh();
            Wait(300);
            Check(((UIElement)Field(microphone, "picker")).IsVisible && !Says(microphone, Text.Get("İzin kapalı")), "izin verilince mikrofonun adı geri geliyor");

            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : -1; };
            Wait(300);
            Check(Says(microphone, Text.Get("Açılamadı")) && !isRecorded("mikrofon") && said()[1].Contains(Text.Get("Mikrofon açılamadı")), "açılamayan mikrofon sessiz geçilmiyor: " + string.Join(".", said()));
            Shoot(recorder, "recorder-microphone-fails");
            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : 0.2f; };
            Wait(300);
            Check(microphone.Levels.IsVisible && isRecorded("mikrofon"), "düzelince yine ses düzeyi görünüyor");

            Press(Button(recorder, "Mikrofonu kaydet"));
            Check(settings.MicrophoneId.Length == 0 && said()[1].Contains(Text.Get("Mikrofon kapalı.").TrimEnd('.')), "mikrofon kapandı");
            Press(Button(recorder, "Mikrofonu kaydet"));
            Check(settings.MicrophoneId == second.Id, "aynı adlı iki mikrofondan yine seçilmiş olanı açılıyor");

            // The rule for the microphone: only while somebody looks at the window.
            SoundLevels levels = (SoundLevels)Field(recorder, "levels");
            DispatcherTimer listens = (DispatcherTimer)Field(levels, "timer");
            Action update = delegate { typeof(SoundLevels).GetMethod("Update", Inner).Invoke(levels, null); };
            KadrajWindow.PretendsFocus = false;
            update();
            Wait(300);
            bool goesOn = listens.IsEnabled;
            Wait(1000);
            Check(goesOn && !listens.IsEnabled && (int)Field(microphone.Levels, "lit") == 0, "başka programa geçince mikrofon bir an sonra bırakılıyor");
            Wait(1000);
            Check(!listens.IsEnabled, "kendiliğinden yeniden dinlemiyor");
            // The first sound of a microphone takes a moment.
            Action longAgo = delegate { typeof(RecorderWindow).GetField("lastHeard", Inner).SetValue(recorder, DateTime.UtcNow.AddSeconds(-60)); };
            SoundLevels.Pretended = delegate(string id) { return 0; };
            longAgo();
            KadrajWindow.PretendsFocus = true;
            update();
            Wait(200);
            Check(listens.IsEnabled && !Says(microphone, Text.Get("Hiç ses gelmiyor")), "dönünce yine dinliyor, hemen \"ses gelmiyor\" demiyor");
            longAgo();
            Wait(200);
            Check(Says(microphone, Text.Get("Hiç ses gelmiyor")), "uzun süre ses gelmezse söylüyor");
            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : 0.2f; };
            Wait(200);
            Check(microphone.Levels.IsVisible, "ses gelince uyarı gidiyor");

            Console.WriteLine("Kayıt penceresi: hangi pencere");
            List<CaptureSource> windows = PaintedSources.Windows(4);
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(windows); };
            recorder.Refresh();
            Wait(300);
            windows.RemoveAt(0);
            recorder.Refresh();
            Wait(300);
            Press(Button(recorder, "Pencere"));
            Func<CaptureSource> chosen = delegate { return (CaptureSource)typeof(RecorderWindow).GetProperty("Chosen", Inner).GetValue(recorder, null); };
            CaptureSource seen = windows[0];
            Check(chosen() == seen, "seçilmemişken en öndeki pencere");
            windows.Reverse();
            recorder.Refresh();
            Wait(300);
            Check(chosen() == seen, "öne başkası gelse de görülen pencere kalıyor");
            CaptureSource picked = windows[1];
            ((Action<CaptureSource>)Field(Field(recorder, "finder"), "Picked"))(picked);
            windows.Reverse();
            recorder.Refresh();
            Wait(300);
            Check(chosen() == picked, "kullanıcının seçtiği yerinde kalıyor");

            // The shortcut begins what the window shows.
            Func<bool, RecordingOptions> wanted = delegate(bool byShortcut) { return (RecordingOptions)typeof(RecorderWindow).GetMethod("Wanted", Inner).Invoke(recorder, new object[] { chosen(), null, byShortcut }); };
            RecordingOptions o = wanted(true);
            Check(o.Source == picked && o.MicrophoneId == second.Id && o.SystemAudio && !o.CameraOnly && !o.Game && o.Live == null && o.Countdown, "kısayol pencerede seçili olanı kaydeder, geri sayım kapalıyken de sayar");
            Check(!wanted(false).Countdown, "düğme geri sayımın kapalı olduğunu biliyor");
            windows.Remove(picked);
            recorder.Refresh();
            Wait(300);
            Check(chosen() == null && Says(recorder, Text.Get("Önce bir pencere seç")), "seçilen kapanınca yerine başkası konmuyor");
            // A list takes its time, and meanwhile the next change comes.
            Func<List<CaptureSource>> list = RecorderWindow.WindowList;
            int lists = 0;
            RecorderWindow.WindowList = delegate
            {
                List<CaptureSource> now = list();
                Interlocked.Increment(ref lists);
                Thread.Sleep(200);
                return now;
            };
            Func<string, bool> flag = delegate(string name) { return (bool)Field(recorder, name); };
            WaitFor(delegate { return !flag("isRefreshing"); }, 5000);
            recorder.Refresh();
            typeof(Window).GetMethod("OnActivated", Inner).Invoke(recorder, new object[] { EventArgs.Empty });
            Check(flag("isRefreshing") && !flag("isOutdated"), "öne gelince baştan listelemiyor");
            WaitFor(delegate { return lists > 0; }, 5000);
            windows.Clear();
            recorder.Refresh();
            recorder.Refresh();
            Check(WaitFor(delegate { return Says(recorder, Text.Get("Önce bir pencere aç")); }, 5000) && chosen() == null, "hiç pencere yokken seç demiyor, liste yapılırken kapanan da gidiyor");
            RecorderWindow.WindowList = list;
            System.Reflection.FieldInfo game = typeof(RecorderWindow).GetField("gameWindow", Inner);
            Press(Button(recorder, "Oyun"));
            game.SetValue(recorder, new IntPtr(1));
            recorder.Refresh();
            Wait(300);
            Check(chosen() == null && Says(recorder, Text.Get("Önce bir kaynak seç")), "kapanan oyunun yerine ekran da seçilebilir");
            game.SetValue(recorder, IntPtr.Zero);
            Press(Button(recorder, "Pencere"));

            // The corners stand around the picture of the chosen one, however many there are.
            Viewfinder finder = (Viewfinder)Field(recorder, "finder");
            WindowGallery gallery = (WindowGallery)Field(finder, "gallery");
            List<string> off = new List<string>();
            for (int count = 1; count <= 8; count++)
            {
                windows.Clear();
                windows.AddRange(PaintedSources.Windows(count));
                recorder.Refresh();
                Wait(150);
                ((Action<CaptureSource>)Field(finder, "Picked"))(windows[count - 1]);
                RadioButton tile = null;
                // Windows stands still for a second or two while a display goes off or on.
                for (int i = 0; i < 100 && tile == null; i++)
                {
                    Wait(50);
                    tile = All<RadioButton>(gallery).FirstOrDefault(t => t.IsChecked == true);
                }
                if (tile == null)
                {
                    off.Add(count + ": none");
                    continue;
                }
                FrameworkElement picture = (FrameworkElement)Field(tile, "picture");
                Point there = picture.TranslatePoint(new Point(), finder);
                if (Math.Abs(there.X - finder.Place.X) > 0.6 || Math.Abs(there.Y - finder.Place.Y) > 0.6) off.Add(count + ": " + there + " / " + finder.Place.TopLeft);
                if (count == 3) Shoot(recorder, "recorder-three-windows");
            }
            Check(off.Count == 0, "köşeler seçilen pencerenin çevresinde: " + string.Join("; ", off));

            Console.WriteLine("Kayıt penceresi: tuşlar");
            Check(Hit(recorder, Button(recorder, "Ekran"), System.Windows.Input.Key.Enter) && ((KindRow)Field(recorder, "kinds")).Selected == RecordingKind.Screen, "Enter seçiyor, kaydı başlatmıyor");
            TextBlock hint = (TextBlock)Field(recorder, "hint");
            Check(hint.Text == Text.Format("%@ başlatır ve durdurur", HotKeys.RecordName), "ne yaptığı yazıyor: " + hint.Text);
            Func<string, string> keysOf = delegate(string turkish)
            {
                foreach (MenuItem item in TrayIcon.BuildMenu().Items.OfType<MenuItem>()) if (Text.Get(turkish).Equals(item.Header)) return item.InputGestureText;
                return null;
            };
            Check(keysOf("Yeni Kayıt…") == "", "pencere açıkken kısayol simgenin menüsünde yazmıyor");

            // Two of the same model. When one of them was away, Windows may deal out their names anew.
            Func<List<CaptureSource>> usual = RecorderWindow.DisplayList;
            Func<string, string, CaptureSource> twin = delegate(string identity, string device)
            {
                return new CaptureSource { Identities = new List<string> { identity }, Title = "LG", Device = device, Bounds = new RectI { Right = 2560, Bottom = 1440 } };
            };
            List<CaptureSource> plugged = null;
            RecorderWindow.DisplayList = delegate { return plugged; };
            Func<CaptureSource[], string> after = delegate(CaptureSource[] now)
            {
                plugged = new List<CaptureSource>(now);
                recorder.Refresh();
                WaitFor(delegate { return plugged.Contains(chosen()); }, 5000);
                return chosen().Identities[0];
            };
            string order = after(new[] { twin("A", "1"), twin("B", "2") });
            ((MenuItem)recorder.BuildSources().Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            order += chosen().Identities[0] + after(new[] { twin("B", "1") }) + after(new[] { twin("B", "1"), twin("A", "2") }) + after(new[] { twin("A", "1") }) + after(new[] { twin("A", "1"), twin("B", "2") });
            Check(order == "ABBBAB", "seçilen ekran, adı öbürüne geçse de seçili kalıyor: " + order);
            RecorderWindow.DisplayList = usual;
            recorder.Refresh();
            WaitFor(delegate { return !plugged.Contains(chosen()); }, 5000);

            LiveServices.ForgetKey(LiveServices.Other);
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(300);
            LiveCard live = (LiveCard)Field(recorder, "live");
            Check(live.IsOn && live.IsOpen && hint.Text == Text.Format("Durdurmak için %@", HotKeys.RecordName), "yayında kısayol yalnızca durdurur: " + hint.Text);
            int told = 0;
            Dialog.Robot = delegate { told++; return 0; };
            if (live.IsOn) recorder.StartByShortcut();
            Wait(200);
            Check(!RecordingCoordinator.Shared.IsBusy && told == 0, "kısayol yayına başlamıyor, soru da sormuyor");
            Dialog.Robot = null;

            TextBox address = (TextBox)Field(live, "address");
            PasswordBox key = All<PasswordBox>(live).First();
            address.Focus();
            address.Text = "rtmps://ingest.example.org/app";
            Check(Hit(recorder, address, System.Windows.Input.Key.Enter) && Keyboard.FocusedElement == key && settings.LiveOther == address.Text, "Enter adresten anahtara geçiyor");
            key.Password = "yapistirilan-anahtar-1234";
            key.RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, key.Password), false, DataFormats.UnicodeText));
            Wait(150);
            Check(LiveServices.Key(LiveServices.Other) == "yapistirilan-anahtar-1234" && key.Password.Length == 0 && IsShown(live, "keptRow"), "yapıştırılan anahtar hemen saklanıyor");
            Shoot(recorder, "recorder-live-kept");
            Press(Button(live, "Değiştir"));
            Check(IsShown(live, "key") && Keyboard.FocusedElement == key, "\"Değiştir\" yeni anahtarın yerine götürüyor");
            LiveServices.ForgetKey(LiveServices.Other);
            Check(Hit(recorder, Button(live, "Twitch"), System.Windows.Input.Key.Enter) && settings.LiveService == LiveServices.Twitch, "Enter servisi seçiyor");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));

            Strike(recorder, recorder, System.Windows.Input.Key.Escape);
            Check(recorder.IsVisible, "Esc önce açık listeye soruluyor");
            Hit(recorder, recorder, System.Windows.Input.Key.Escape);
            Check(Open<RecorderWindow>() == null, "sonra pencereyi kapatıyor");
            Check(keysOf("Yeni Kayıt…") == HotKeys.RecordName, "pencere kapalıyken kısayol menüde: onu açar");
            settings.CameraId = settings.MicrophoneId = "";
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
        }

        /// <summary>
        /// Who stands in for the camera is chosen where the cameras are, and then no camera is touched. A part of "--ui-live".
        /// Nobody listens here either: the level of the voice is made up.
        /// </summary>
        static void StandInAnswers(CaptureSource display)
        {
            Console.WriteLine("Kayıt penceresi: kameranın yerine geçen");
            Settings settings = Settings.Shared;
            CaptureDevice web = new CaptureDevice { Id = "file:yok.mp4", Name = "Web kamerası" }, headset = new CaptureDevice { Id = "mic-a", Name = "Kulaklık" };
            List<CaptureDevice> cameras = new List<CaptureDevice> { web };
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(cameras); };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { headset }; };
            RecorderWindow.Denies = delegate { return false; };
            float voice = 0.5f;
            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : voice; };
            settings.Live = settings.CameraOnly = settings.Game = false;
            settings.SystemAudio = true;
            settings.MicrophoneId = headset.Id;
            settings.MicrophoneName = headset.Name;
            settings.CameraId = web.Id;
            settings.CameraName = web.Name;
            settings.Character = settings.LastCharacter = "";
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            DeviceCard card = (DeviceCard)Field(recorder, "cameraCard");
            CameraPicker picker = (CameraPicker)Field(card, "picker");
            picker.Board.Opacity = 0;       // see ShootUnseen
            CameraWatch camera = (CameraWatch)Field(recorder, "camera");
            Viewfinder finder = (Viewfinder)Field(recorder, "finder");
            CharacterView small = All<CharacterView>(card).First(), large = All<CharacterView>(finder).First();
            TextBlock sentence = (TextBlock)Field(recorder, "sentence");
            // What can be chosen there: the cameras, whoever stands in for them, and the colours of the chosen one
            Func<ButtonBase, string> nameOf = b => b is Tile ? AutomationProperties.GetName(b) : (string)b.Content;
            Func<string[]> lines = delegate { return All<ButtonBase>(picker.Board).Where(b => b.IsVisible && (b is Tile || b is RadioButton)).Select(nameOf).ToArray(); };
            Func<string> chosen = delegate
            {
                return string.Join(", ", All<ButtonBase>(picker.Board).Where(b => b.IsVisible && (b is Tile && ((Tile)b).IsChosen || b is RadioButton && ((RadioButton)b).IsChecked == true)).Select(nameOf));
            };
            Action<string> pick = delegate(string name)
            {
                if (!picker.IsOpen) OpenUnseen(picker);
                Press(All<ButtonBase>(picker.Board).First(b => b.IsVisible && (b is Tile || b is RadioButton) && nameOf(b) == name));
                Wait(100);
            };
            Func<RecordingOptions> wanted = delegate
            {
                CaptureSource source = (CaptureSource)typeof(RecorderWindow).GetProperty("Chosen", Inner).GetValue(recorder, null);
                return (RecordingOptions)typeof(RecorderWindow).GetMethod("Wanted", Inner).Invoke(recorder, new object[] { source, null, false });
            };
            string cat = Text.Get("Kedi"), ginger = Text.Get("Sarman"), fox = Text.Get("Tilki");
            string stands = Text.Format("Kameranın yerini %@ alacak.", cat.ToLower(Text.Culture)), about = Text.Get("Birini seçersen kameran kapalı kalır, ağzı senin sesinle oynar.");
            string[] everybody = Cast.All.Select(Cast.NameOf).Concat(new[] { Text.Get("Kendi Resmin") }).ToArray();
            // In a pop-up nothing may be cut off either.
            Func<string> narrow = delegate { return string.Join(", ", All<TextBlock>(picker.Board).Where(t => t.IsVisible && IsCut(t)).Select(t => t.Text)); };
            Press(picker);
            WaitFor(() => All<CharacterView>(picker.Board).All(v => !v.IsVisible || v.HasPicture), 15000);
            Check(picker.IsOpen && lines().SequenceEqual(new[] { web.Name }.Concat(everybody)) && chosen() == web.Name, "tıklayınca kameralar ve yerine geçebilecek herkes: " + string.Join(", ", lines()));
            Check(Says(picker.Board, about) && !Has(picker.Board, "Renkli zemin") && narrow() == "" && small.Character == null && !small.HasPicture, "neye yaradığı yazıyor, kart da kamerayı gösteriyor " + narrow());
            ShootUnseen(picker.Board, "people");

            pick(cat);
            Check(picker.IsOpen && settings.Character == "cat" && chosen() == cat + ", " + Text.Get("Gri") && !Says(picker.Board, about), "seçince açık kalıyor, renkleri çıkıyor: " + chosen());
            pick(ginger);
            Check(picker.IsOpen && settings.Character == "cat 2" && chosen() == cat + ", " + ginger && Says(picker.Board, ginger), "rengi de seçiliyor: " + chosen());
            pick(fox);
            Check(settings.Character == "fox" && lines().Length == 1 + everybody.Length + Cast.Of(CharacterKind.Fox).Looks.Length, "başkası denenebiliyor: " + chosen());
            pick(cat);
            Check(settings.Character == "cat 2" && chosen() == cat + ", " + ginger, "geri dönünce rengi duruyor");
            WaitFor(() => All<CharacterView>(picker.Board).All(v => !v.IsVisible || v.HasPicture), 15000);
            Check(narrow() == "", "orada hiçbir yazı kesilmiyor " + narrow());
            ShootUnseen(picker.Board, "people-chosen");

            // Without its card it stands on the lower edge of what is recorded, and so does whoever comes next.
            FrameworkElement bubbleThere = (FrameworkElement)Field(finder, "bubble");
            Func<double> above = delegate { return finder.Place.Bottom - bubbleThere.Margin.Top - bubbleThere.Height; };
            ToggleButton plate = (ToggleButton)Button(picker.Board, "Renkli zemin");
            Check(plate.IsChecked == true && above() > 5 && IsShown(finder, "ring"), "kartı var, kenardan uzakta");
            Press(plate);
            Wait(100);
            Check(picker.IsOpen && settings.Character == "cat 2 cutout" && plate.IsChecked == false && chosen() == cat + ", " + ginger, "kartı gitti: " + settings.Character);
            Check(IsNear(above(), 0) && large.Ground == 0 && !IsShown(finder, "ring") && !IsShown(finder, "shade") && small.Character.HasCard, "vizörde alt kenarda duruyor, kamera kartında yine yuvarlak");
            pick(fox);
            Check(settings.Character == "fox cutout" && All<CharacterView>(picker.Board).All(v => !v.IsVisible || v.Character.HasCard), "sonraki de kartsız, seçerken hepsinin kartı var: " + settings.Character);
            pick(cat);
            WaitFor(() => large.HasPicture && All<CharacterView>(picker.Board).All(v => !v.IsVisible || v.HasPicture), 15000);
            Check(settings.Character == "cat 2 cutout" && wanted().Character != null && !wanted().Character.HasCard, "kayıt da öyle istiyor");
            ShootUnseen(picker.Board, "people-free");
            Shoot(recorder, "recorder-character-free");
            Press(Button(recorder, "Pencere"));
            Wait(300);
            Shoot(recorder, "recorder-character-free-window");
            Press(Button(recorder, "Ekran"));
            Wait(100);
            if (!picker.IsOpen) OpenUnseen(picker);
            Press(plate);
            Check(settings.Character == "cat 2" && plate.IsChecked == true && above() > 5 && IsShown(finder, "ring"), "kartı geri geldi: " + settings.Character);
            recorder.Hide();
            Wait(100);
            Check(!picker.IsOpen, "pencere gizlenince o da kapanıyor");
            recorder.Show();
            Wait(300);
            Check(settings.CameraId == web.Id && camera.State == CameraState.Off, "kamera kapandı, hangisi olduğu unutulmuyor: " + camera.State);
            RecordingOptions o = wanted();
            Check(o.Character != null && Cast.Write(o.Character) == "cat 2" && o.CameraId == null && o.MicrophoneId == headset.Id, "kayıt kamerayı değil karakteri istiyor");
            Check(sentence.Text.EndsWith(stands) && !sentence.Text.Split('.')[0].Contains(Text.Get("kamera")), "düğmenin üstünde yazıyor: " + sentence.Text);
            Check(card.Power.IsChecked == true && Says(card, Text.Get("Karakter")) && !Says(card, Text.Get("Kamera")) && Says(card, Text.Get("Sesinle konuşuyor")) && Says(card, cat) && TextOf(card.Power) == Text.Get("Karakteri göster"),
                "kartın başlığı artık kamera değil; kimin geçtiğini ve sesi söylüyor");
            Check(WaitFor(() => small.HasPicture && large.HasPicture, 15000) && large.IsVisible, "kartta ve vizörde görünüyor");
            Check(WaitFor(() => small.Pose.Open > 0.2 && large.Pose.Open > 0.2, 4000), "ağzı mikrofonun sesiyle oynuyor: " + Math.Round(large.Pose.Open, 2));
            Shoot(recorder, "recorder-character");
            // The card has no room for all that can be said, and none of the words may be cut off.
            Func<string> cut = delegate { return string.Join(", ", All<TextBlock>(card).Where(t => t.IsVisible && IsCut(t)).Select(t => t.Text)); };
            Check(Says(picker, cat) && cut() == "" && AutomationProperties.GetName(picker).Contains(ginger), "kartta adı kısa ve sığıyor, okuyana hepsi söyleniyor: " + AutomationProperties.GetName(picker) + " " + cut());
            // The ears look out over the round card, and nothing cuts them off.
            Point top = small.TranslatePoint(new Point(0, -0.26 * small.ActualHeight), card), bottom = small.TranslatePoint(new Point(0, 1.12 * small.ActualHeight), card);
            Check(top.Y >= 0 && bottom.Y <= card.ActualHeight, "kulakları ve patileri karta sığıyor: " + top.Y.ToString("0.0") + ", " + bottom.Y.ToString("0.0"));
            voice = 0;
            Check(WaitFor(() => large.Pose.Open < 0.05, 4000), "susunca kapanıyor");

            Press(Button(recorder, "Mikrofonu kaydet"));
            Check(Says(card, Text.Get("Sesini duymuyor")) && IsShown(card, "warning") && cut() == "", "mikrofon kapalıyken söylüyor " + cut());
            Shoot(recorder, "recorder-character-silent");
            Press(Button(recorder, "Mikrofonu kaydet"));
            Check(Says(card, Text.Get("Sesinle konuşuyor")), "açılınca yine konuşuyor");
            typeof(RecorderWindow).GetField("lastHeard", Inner).SetValue(recorder, DateTime.UtcNow.AddSeconds(-60));
            Wait(300);
            Check(Says(card, Text.Get("Sesini duymuyor")), "mikrofondan hiç ses gelmeyince de söylüyor");
            voice = 0.5f;
            Wait(300);
            Check(Says(card, Text.Get("Sesinle konuşuyor")), "ses gelince geçiyor");

            Press(Button(recorder, "Oyun"));
            Wait(200);
            string beside = Text.Get("Karakterin oyununu örtmez, yalnızca videoda görünür. Bastığın tuşlar izlenmez.");
            Check(!large.IsVisible && small.IsVisible && wanted().Character != null && Says(finder, beside) && Says(card, Text.Get("Oyunu örtmez")), "oyunun üstünü örtmüyor, kayda yine giriyor, nerede olduğu yazıyor");
            Shoot(recorder, "recorder-character-game");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(200);
            Check(Says(finder, Text.Get("Karakterin oyununu örtmez, videoda ve yayında görünür. Bastığın tuşlar izlenmez.")), "yayın açılınca orada da göründüğü yazıyor");
            Shoot(recorder, "recorder-character-game-live");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(100);
            Check(Says(finder, beside), "yayın kapanınca yalnızca videoda");
            Press(Button(recorder, "Yalnızca Kamera"));
            Wait(200);
            o = wanted();
            OpenUnseen(picker);
            Check(o.Character == null && o.CameraId == web.Id && small.Character == null && !picker.IsOpen, "yalnızca kamerada gerçek kamera var, tek kameraysa seçecek bir şey yok");
            Press(Button(recorder, "Pencere"));
            Wait(200);
            Check(small.Character != null && wanted().CameraId == null && settings.Character == "cat 2", "sonra karakter yine yerinde");
            Press(Button(recorder, "Ekran"));

            Press(card.Power);
            o = wanted();
            Check(o.Character == null && o.CameraId == null && !sentence.Text.Contains(stands) && small.Character == null && !large.IsVisible && Says(card, Text.Get("Kamera")), "kapatınca ne kamera var ne karakter");
            Shoot(recorder, "recorder-character-off");
            Press(Button(card, "Karakter Seç"));
            Wait(200);
            Check(Says(card, Text.Get("Kapalı")) && picker.IsOpen && chosen() == "" && lines().Contains(fox) && cut() == "", "kapalıyken karttaki düğme de açıyor " + cut());
            ShootUnseen(picker.Board, "people-off");
            picker.Close();
            Press(card.Power);
            Check(settings.Character == "cat 2" && wanted().Character != null, "açınca en son görünen geri geliyor");
            pick(web.Name);
            Check(!picker.IsOpen && settings.Character == "" && wanted().CameraId == web.Id && camera.State != CameraState.Off && small.Character == null, "kamera seçilince karakter gidiyor, liste kapanıyor");
            Press(card.Power);
            Press(card.Power);
            Check(settings.Character == "" && settings.CameraId == web.Id, "bu kez kamera geri geliyor");

            // Whoever has no camera at all
            Press(card.Power);
            settings.LastCamera = settings.CameraName = "";
            cameras.Clear();
            recorder.Refresh();
            Wait(300);
            Check(Says(card, Text.Get("Bulunamadı")) && Button(card, "Karakter Seç").IsVisible && !IsShown(card, "dot") && !IsShown(card, "warning") && cut() == "", "kamera yoksa bir yolu olduğunu söylüyor " + cut());
            Shoot(recorder, "recorder-no-camera");
            pick(fox);
            Check(settings.Character == "fox" && settings.CameraId == "" && wanted().Character != null && card.Power.IsEnabled && lines()[0] == cat, "kamerasız da seçiliyor");
            ShootUnseen(picker.Board, "people-no-camera");
            picker.Close();
            Press(card.Power);
            Check(card.Power.IsEnabled && settings.Character == "", "kapanıyor");
            Press(card.Power);
            Check(settings.Character == "fox", "açılıyor");
            settings.Character = "nobody 2";
            recorder.Refresh();
            Wait(300);
            Check(wanted().Character == null && wanted().CameraId == null && small.Character == null, "bu sürümün tanımadığı biri kimse sayılıyor");

            StandInAnswersKeys(recorder, card, picker, cameras);
            settings.Character = "cat 2";
            recorder.Refresh();
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(600);
            Shoot(recorder, "recorder-character-live");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            cameras.Clear();
            cameras.Add(web);
            Shortcuts(recorder);
            DrawnStandsIn(recorder, card, picker, level => voice = level);
            settings.Character = settings.LastCharacter = settings.CameraId = settings.MicrophoneId = "";

            // On the desktop while the recording runs, with statuses as a recording gives them. No window of Kadraj has the focus
            // then, and most of them are hidden.
            KadrajWindow.PretendsFocus = false;
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", Inner);
            CameraBubbleWindow bubble = new CameraBubbleWindow(new CharacterStyle { Look = 1 }, RecordingCoordinator.Shared, display);
            bubble.Show();
            CharacterView own = All<CharacterView>(bubble).First();
            Func<float, bool, double> hears = delegate(float peak, bool isPaused)
            {
                for (int i = 0; i < 12; i++)
                {
                    set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus { Microphone = DeviceState.On, Peak = peak, IsPaused = isPaused } });
                    Wait(100);
                }
                return own.Pose.Open;
            };
            Check(WaitFor(() => own.HasPicture, 15000), "masaüstündeki balonda da o var");
            double speaking = hears(0.5f, false);
            ShootFloating(bubble, "bubble-character");
            double waiting = hears(0.5f, true), silent = hears(0, false);
            Check(speaking > 0.2 && waiting < 0.05 && silent < 0.05, "orada da sesle konuşuyor, duraklatınca susuyor: " + Math.Round(speaking, 2) + ", " + Math.Round(waiting, 2) + ", " + Math.Round(silent, 2));
            Rect place = own.TransformToAncestor(bubble).TransformBounds(new Rect(0, -0.26 * own.ActualHeight, own.ActualWidth, 1.38 * own.ActualHeight));
            Check(new Rect(0, 0, bubble.ActualWidth, bubble.ActualHeight).Contains(place), "kulakları ve patileri pencereye sığıyor: " + place);
            bubble.Close();
            StandsOnTheDesktop(display);
            set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus() });
            KadrajWindow.PretendsFocus = true;
        }

        /// <summary>The same with nothing but the keys</summary>
        /// <param name="cameras">Those that are connected</param>
        static void StandInAnswersKeys(RecorderWindow recorder, DeviceCard card, CameraPicker picker, List<CaptureDevice> cameras)
        {
            Settings settings = Settings.Shared;
            // No key may start a recording here, whatever goes wrong.
            Button start = (Button)Field(recorder, "start");
            Check(start.IsDefault, "Enter kaydı başlatan düğmeye gidiyor");
            start.IsDefault = false;
            Func<string> focused = delegate
            {
                DependencyObject now = Keyboard.FocusedElement as DependencyObject;
                return now == picker ? "seçici" : now == picker.Board ? "pano" : now is RecorderWindow ? "pencere" : now == null ? "hiçbiri" : now is RadioButton ? (string)((RadioButton)now).Content : TextOf(now);
            };
            CaptureDevice first = new CaptureDevice { Id = "file:yok.mp4", Name = "Web kamerası" }, second = new CaptureDevice { Id = "file:yok2.mp4", Name = "İkinci kamera" }, third = new CaptureDevice { Id = "file:yok3.mp4", Name = "Üçüncü kamera" };
            cameras.Clear();
            cameras.AddRange(new[] { first, second });
            settings.Character = "";
            settings.CameraId = first.Id;
            settings.CameraName = first.Name;
            recorder.Refresh();
            Wait(300);
            picker.Board.Opacity = 0;
            picker.Focus();
            List<string> way = new List<string>();
            foreach (Keys key in new[] { Keys.Enter, Keys.Down, Keys.Down, Keys.Right, Keys.Down, Keys.Up, Keys.Up })
            {
                Type(key);
                way.Add(focused());
            }
            string cat = Text.Get("Kedi"), fox = Text.Get("Tilki"), skull = Text.Get("Kuru Kafa");
            Check(way.SequenceEqual(new[] { first.Name, second.Name, cat, fox, skull, fox, second.Name }), "oklar kameralardan yüzlere ve geri gidiyor: " + string.Join(", ", way));
            ShootUnseen(picker.Board, "people-keys");
            Type(Keys.Enter);
            Check(!picker.IsOpen && settings.CameraId == second.Id && focused() == "seçici", "Enter seçiyor, oradan devam ediliyor: " + focused());
            // One press does one thing, however long it takes: it opens the list, or chooses somebody there.
            string held = "";
            foreach (Keys key in new[] { Keys.Enter, Keys.Space })
            {
                Type(key, 4);
                held += (picker.IsOpen ? "açık " : "kapalı ") + focused() + ", ";
                Type(Keys.Up);
                Type(key, 4);
                held += (picker.IsOpen ? "açık " : "kapalı ") + focused() + (settings.CameraId == first.Id ? "" : " " + settings.CameraName) + "; ";
                Type(Keys.Enter);
                Type(Keys.Down);
                Type(Keys.Enter);
            }
            string once = "açık " + second.Name + ", kapalı seçici; ";
            Check(held == once + once && settings.CameraId == second.Id, "basılı tutulan tuş listeyi yalnızca açıyor ya da yalnızca seçiyor: " + held);

            Type(Keys.Enter);
            cameras.Add(third);
            recorder.Refresh();
            Wait(300);
            Check(picker.IsOpen && focused() == second.Name && All<RadioButton>(picker.Board).Count(r => r.IsVisible) == 3, "o sırada kamera takılınca tuşlar panoda kalıyor: " + focused());
            Type(Keys.Down);
            string there = focused();
            cameras.Remove(first);
            recorder.Refresh();
            Wait(300);
            Check(there == third.Name && focused() == there && All<RadioButton>(picker.Board).Count(r => r.IsVisible) == 2, "başka bir kamera çıkarılınca halka yerinden oynamıyor: " + focused());
            cameras.Remove(third);
            recorder.Refresh();
            Wait(300);
            Check(focused() == second.Name, "üstünde durduğu çıkarılınca seçili olana dönüyor: " + focused());
            // Held down it repeats itself, and would go on with whatever has the keyboard then.
            Type(Keys.Escape, 3);
            Check(recorder.IsVisible && !picker.IsOpen && focused() == "seçici", "Esc yalnızca panoyu kapatıyor, basılı tutulunca da: " + focused());

            KnowsHeldKeys(recorder);
            TipsStopNoTimers();

            Press(card.Power);
            Button(card, "Karakter Seç").Focus();
            Type(Keys.Enter);
            Check(picker.IsOpen && focused() == cat, "\"Karakter Seç\" yüzlere götürüyor: " + focused());
            Type(Keys.Right);
            Type(Keys.Enter);
            Check(picker.IsOpen && settings.Character.StartsWith("fox") && focused() == fox, "Enter birini seçiyor, pano açık kalıyor: " + settings.Character);
            Type(Keys.Left);
            Type(Keys.Space, 3);
            Check(picker.IsOpen && settings.Character.StartsWith("cat") && focused() == cat, "Boşluk da, basılı tutulunca da: " + settings.Character);
            Type(Keys.Right);
            Type(Keys.Space);
            for (int i = 0; i < 2; i++) Type(Keys.Down);
            Check(focused() == Cast.Of(CharacterKind.Fox).Looks[0].Name || focused() == Cast.Of(CharacterKind.Fox).Looks[1].Name, "aşağıda renkleri var: " + focused());
            Type(Keys.Down);
            bool hadCard = Cast.Read(settings.Character).HasCard;
            Type(Keys.Space);
            Check(picker.IsOpen && focused() == Text.Get("Renkli zemin") && Cast.Read(settings.Character).HasCard != hadCard, "en altta zemini, pano yine açık: " + settings.Character);
            Type(Keys.Escape);
            Check(recorder.IsVisible && !picker.IsOpen, "Esc yine yalnızca panoyu kapatıyor");

            // Whoever comes with the mouse sees no ring, and goes on with the window.
            Use(Mouse.PrimaryDevice);
            Press(picker);
            Wait(200);
            string begins = focused();
            RadioButton line = All<RadioButton>(picker.Board).First(r => r.IsVisible);
            line.Focus();
            Press(line);
            Wait(400);
            Check(begins == "pano" && !picker.IsOpen && focused() != "seçici", "fareyle seçenin tuşları seçicide kalmıyor: " + begins + ", " + focused());
            start.IsDefault = true;
        }

        /// <summary>A timer for what explains a control begins while another one is late. See Theme.</summary>
        static void TipsStopNoTimers()
        {
            int ticks = 0;
            DispatcherTimer often = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) }, tip = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ToolTipService.GetShowDuration(Ui.Button("", delegate { }))) };
            often.Tick += delegate { ticks++; };
            often.Start();
            System.Threading.Thread.Sleep(60);
            tip.Start();
            DispatcherFrame frame = new DispatcherFrame();
            // This one does not need the timers of the window.
            using (new System.Threading.Timer(delegate { frame.Continue = false; }, null, 500, -1)) Dispatcher.PushFrame(frame);
            often.Stop();
            tip.Stop();
            Check(ticks > 5, "bir ipucu açılınca pencerenin zamanlayıcıları durmuyor: " + ticks);
        }

        /// <summary>A key goes down twice, and what Windows says about the second time is whether somebody has let go of it meanwhile.</summary>
        static void KnowsHeldKeys(Window w)
        {
            const int down = 0x100, wasDown = 1 << 30;
            PropertyInfo message = typeof(ComponentDispatcher).GetProperty("UnsecureCurrentKeyboardMessage", BindingFlags.Static | BindingFlags.NonPublic);
            string held = "";
            KeyEventHandler asks = delegate(object sender, KeyEventArgs e) { held += (e.IsRepeat ? "r" : "-") + (KadrajWindow.IsHeld(e) ? "h " : "- "); };
            w.PreviewKeyDown += asks;
            foreach (int bits in new[] { wasDown, 0 })
            {
                message.SetValue(null, new MSG { message = down, lParam = new IntPtr(bits) }, null);
                Type(Keys.F13, 2);
            }
            message.SetValue(null, new MSG(), null);
            w.PreviewKeyDown -= asks;
            Check(held == "-- rh -- r- ", "tuşu başka bir program bırakılırken görmüşse yeni basış basılı tutulan sayılmıyor: " + held);
        }

        /// <summary>
        /// Windows that fill the screen come back after a recording, too. WPF throws when one of them shall be shown without the
        /// front, and then it was gone until Kadraj was started again.
        /// </summary>
        static void FillingWindows()
        {
            KadrajWindow w = new KadrajWindow("Deneme", ResizeMode.CanResize) { Width = 500, Height = 400, ShowActivated = true };
            w.Show();
            w.WindowState = WindowState.Maximized;
            Wait(100);
            string way = "";
            Action<string, Action> does = delegate(string name, Action act)
            {
                try { act(); }
                catch (InvalidOperationException) { name += " HATA"; }
                Wait(100);
                way += name + " " + (w.IsVisible ? w.WindowState.ToString() : "yok") + (w.IsFilling ? "+" : "") + ", ";
            };
            does("önce", delegate { });
            foreach (bool isInFront in new[] { false, true, false })
            {
                does("gizli", w.Hide);
                does(isInFront ? "önde" : "arkada", delegate { KadrajWindow.ShowAgain(w, isInFront); });
            }
            does("gizli", w.Hide);
            does("açılıyor", w.Reveal);
            w.Hide();
            w.ShowActivated = false;
            does("yine", w.Reveal);
            w.WindowState = WindowState.Normal;
            Wait(100);
            w.Hide();
            does("küçük", delegate { KadrajWindow.ShowAgain(w, false); });
            w.Close();
            Check(way == "önce Maximized+, gizli yok+, arkada Minimized+, gizli yok+, önde Minimized+, gizli yok+, arkada Minimized+, gizli yok+, açılıyor Maximized+, yine Maximized+, küçük Normal, ",
                "ekranı kaplayan pencere kayıttan sonra da geri geliyor: " + way);
        }

        /// <summary>What the shortcut and the tray do before they record like the last time. A recording is not made here.</summary>
        static void Shortcuts(RecorderWindow recorder)
        {
            // Who is seen and heard is as it was chosen last, whatever that recording had.
            Func<string, string> chosen = delegate(string text)
            {
                // Is the camera alone, and which camera and character it had; then what is in the settings: camera, character, microphone, sound
                string[] parts = text.Split(' ').Select(t => t == "-" ? "" : t).ToArray();
                Func<string, string> orNull = t => t == "" ? null : t;
                RecordingOptions o = new RecordingOptions { CameraOnly = parts[0] == "yalnız", CameraId = orNull(parts[1]), CameraName = parts[1], Character = Cast.Read(parts[2]), MicrophoneId = "eski", SystemAudio = true };
                RecordingCoordinator.TakeDevices(o, new Settings { CameraId = parts[3], CameraName = parts[3], Character = parts[4], MicrophoneId = parts[5], SystemAudio = parts[6] == "ses" });
                return (o.CameraId ?? "-") + " " + (o.Character == null ? "-" : Cast.Write(o.Character)) + " " + (o.MicrophoneId ?? "-") + " " + (o.SystemAudio ? "ses" : "-") + " " + o.CameraName;
            };
            string[,] cases =
            {
                { "ekran k1 - k1 - m1 ses", "k1 - m1 ses k1" }, { "ekran k1 - k1 cat m1 ses", "- cat m1 ses k1" }, { "ekran - cat k1 - m1 ses", "k1 - m1 ses k1" }, { "ekran k1 - k2 - - -", "k2 - - - k2" },
                { "ekran k1 - - - m1 ses", "- - m1 ses k1" }, { "ekran - fox k1 nobody m1 ses", "- - m1 ses k1" }, { "yalnız k1 - - - - -", "k1 - - ses k1" }, { "yalnız k1 - k2 cat m2 ses", "k2 - m2 ses k2" }
            };
            string wrong = "";
            for (int i = 0; i < cases.GetLength(0); i++) if (chosen(cases[i, 0]) != cases[i, 1]) wrong += cases[i, 0] + " → " + chosen(cases[i, 0]) + "; ";
            Check(wrong == "", "kısayol en son seçilenlerle kaydediyor: " + cases.GetLength(0) + " durum " + wrong);
            Func<bool, int, bool, string> listens = delegate(bool isGame, int kept, bool isOn)
            {
                RecordingOptions o = new RecordingOptions { Game = isGame, Replay = kept, Reactions = !isOn, Shortcuts = !isOn };
                RecordingCoordinator.TakeDevices(o, new Settings { Reactions = isOn, Shortcuts = isOn });
                return (o.Reactions ? "bağırış " : "- ") + (o.Shortcuts ? "tuşlar" : "-");
            };
            string all = string.Join(", ", new[] { listens(true, 30, true), listens(true, 30, false), listens(true, 0, true), listens(false, 0, true), listens(false, 0, false) });
            Check(all == "bağırış -, - -, - -, - tuşlar, - -", "bağırınca klip ve tuşlar da en son seçildiği gibi: " + all);
            // What 2.7 wrote knows nothing of several services.
            Func<bool, bool, bool, string> old = (isLive, isGame, isKept) => "{" + string.Join(",", new[] { "live", "game", "replay" }.Zip(new[] { isLive, isGame, isKept }, (key, on) => "\"" + key + "\":" + (on ? "true" : "false"))) + ",\"liveService\":\"kick\"}";
            Settings past = Settings.Read(old(true, true, true));
            Check(!past.Live && past.Game && past.Replay && past.LiveService == "kick" && !Settings.Read(old(false, true, true)).Live, "2.7'de açık kalan yayın, son anlar saklanırken kendiliğinden başlamıyor");
            Check(Settings.Read(old(true, true, false)).Live && Settings.Read(old(true, false, true)).Live, "2.7'de gerçekten yayınlanan ise açık kalıyor");
            past.Live = true;
            Check(Settings.Read(Json.Write(Json.From(past))).Live, "yeniden açılınca açık kalıyor");
            FillingWindows();

            // A question that is still open would stay on the desktop. It goes, and that is no yes.
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = null;
            Func<int> open = () => Application.Current.Windows.OfType<Dialog>().Count();
            int seen = 0, inner = -1;
            Action begin = delegate
            {
                seen = open();
                KadrajApp.CloseQuestions(new Window[] { recorder });
            };
            Action another = delegate
            {
                recorder.Dispatcher.BeginInvoke(DispatcherPriority.Background, begin);
                inner = Dialog.Ask(Open<Dialog>(), "Sorunun sorusu", "", new[] { "Evet", "Vazgeç" }, 1, 0);
            };
            recorder.Dispatcher.BeginInvoke(DispatcherPriority.Background, another);
            int outer = Dialog.Ask(recorder, "Soru", "", new[] { "Evet", "Vazgeç" }, 1, 0);
            Dialog.Robot = usual;
            Check(seen == 2 && outer == 1 && inner == 1 && open() == 0 && Desktop.IsWindowEnabled(recorder.Handle), "kayıt başlayınca açık kalan sorular kapanıyor, evet sayılmıyor: " + seen + ", " + outer + ", " + inner);
            KadrajApp.CloseQuestions(new Window[] { recorder });
            Wait(100);
            Check(recorder.IsVisible, "soru yokken pencereye dokunmuyor");
            // After a question Windows gives the keyboard back to the window that somebody works in. Nobody works in this one, and
            // without the keyboard no pop-up above it gets any key.
            recorder.Focus();
            Check(Keyboard.FocusedElement == recorder, "tuşlar yine pencerede");
        }

        /// <summary>What was used last. Only a real one sets that itself.</summary>
        static void Use(InputDevice device)
        {
            typeof(InputManager).GetProperty("MostRecentInputDevice").SetValue(InputManager.Current, device, null);
        }

        /// <summary>A key as Windows sends it: whoever has the focus gets it, and what nobody wants may move the focus.</summary>
        /// <param name="times">It goes down so often before it goes up: somebody holds it.</param>
        static void Type(Keys key, int times = 1)
        {
            Use(Keyboard.PrimaryDevice);
            foreach (RoutedEvent way in Enumerable.Repeat(Keyboard.PreviewKeyDownEvent, times).Concat(new[] { Keyboard.PreviewKeyUpEvent }))
            {
                Visual at = (Visual)Keyboard.FocusedElement;
                InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(at), Environment.TickCount, key) { RoutedEvent = way });
                Wait(120);
            }
        }

        /// <summary>Whether something is drawn in one of these columns or rows of a picture.</summary>
        static bool Reaches(BitmapSource picture, Func<int, int, bool> there)
        {
            byte[] pixels = PixelsOf(picture);
            for (int y = 0; y < picture.PixelHeight; y++)
                for (int x = 0; x < picture.PixelWidth; x++)
                    if (there(x, y) && pixels[(y * picture.PixelWidth + x) * 4 + 3] > 8) return true;
            return false;
        }

        /// <summary>
        /// Drags the window (far beside the display) to the taskbar, above it, below it and back; and then a program covers the
        /// taskbar for a while. So far above their edge they are then (units), and that is their ground.
        /// </summary>
        static void FindsTheEdge(CameraBubbleWindow bubble, CharacterView view)
        {
            const uint noSize = 1, noOrder = 4, noActivate = 0x10;
            IntPtr handle = new WindowInteropHelper(bubble).Handle;
            Desktop.MonitorInfo there = new Desktop.MonitorInfo();
            there.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(handle, 2), ref there);
            double scale = VisualTreeHelper.GetDpi(bubble).DpiScaleY;
            bubble.UpdateLayout();
            int feet = (int)Math.Round(view.TranslatePoint(new Point(0, view.ActualHeight), bubble).Y * scale), edge = there.WorkArea.Bottom;
            FieldInfo isHeld = typeof(CameraBubbleWindow).GetField("isHeld", Inner);
            MethodInfo stand = typeof(CameraBubbleWindow).GetMethod("Stand", Inner);
            Func<string> now = delegate
            {
                RectI window;
                Desktop.GetWindowRect(handle, out window);
                return Math.Round((edge - window.Top - feet) / scale).ToString(CultureInfo.InvariantCulture) + ":" + Math.Round(view.Ground).ToString(CultureInfo.InvariantCulture);
            };
            Func<double, string> put = delegate(double above)
            {
                Desktop.SetWindowPos(handle, IntPtr.Zero, KadrajWindow.Beyond, edge - feet - (int)Math.Round(above * scale), 0, 0, noSize | noOrder | noActivate);
                Wait(30);
                return now();
            };
            string dragged = string.Join(" ", new[] { 0.0, 10, 300, 0 }.Select(put));
            Check(dragged == "0:0 10:10 300:NaN 0:0", "kartsız, nerede durduğunu buluyor: " + dragged);

            isHeld.SetValue(bubble, true);
            string held = put(-10) + " " + put(-60);
            isHeld.SetValue(bubble, false);
            stand.Invoke(bubble, null);
            Check(held == "-10:0 -60:NaN" && now() == "0:0", "görev çubuğunun altına çekilip bırakılınca yine üstünde duruyor: " + held + " " + now());

            Func<RectI, Desktop.PointI, bool> before = CameraBubbleWindow.IsCovered;
            Desktop.PointI asked = new Desktop.PointI();
            RectI whole = there.Bounds;
            CameraBubbleWindow.IsCovered = delegate(RectI display, Desktop.PointI at)
            {
                asked = at;
                return display.Bottom == whole.Bottom;
            };
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", Inner);
            Action measure = delegate { set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus { Microphone = DeviceState.On } }); };
            measure();
            edge = whole.Bottom;
            string covered = now();
            // Whoever is somewhere else stays there.
            string above300 = put(300);
            measure();
            string still = now();
            put(0);
            CameraBubbleWindow.IsCovered = before;
            measure();
            edge = there.WorkArea.Bottom;
            Check(covered == "0:0" && above300 == "300:NaN" && still == above300 && now() == "0:0", "bir program ekranı kaplayınca en alta iniyor, sonra geri çıkıyor: " + covered + " " + still + " " + now());
            RectI last;
            Desktop.GetWindowRect(handle, out last);
            Check(edge == whole.Bottom || asked.Y > edge && asked.Y < whole.Bottom && (asked.X < last.Left || asked.X > last.Right), "görev çubuğuna kendi yanından bakıyor");
        }

        /// <summary>Somebody without a card on the desktop: on the edge they are cut off there, and nowhere else at all.</summary>
        static void StandsOnTheDesktop(CaptureSource display)
        {
            foreach (CharacterKind kind in Cast.All)
            {
                CameraBubbleWindow bubble = new CameraBubbleWindow(new CharacterStyle { Kind = kind, HasCard = false }, RecordingCoordinator.Shared, display);
                bubble.Show();
                CharacterView view = All<CharacterView>(bubble).First();
                MethodInfo standOn = typeof(CameraBubbleWindow).GetMethod("StandOn", Inner);
                Func<string> cut = delegate
                {
                    BitmapSource p = view.Picture;
                    return (Reaches(p, (x, y) => x == 0) ? " sol" : "") + (Reaches(p, (x, y) => x == p.PixelWidth - 1) ? " sağ" : "") + (Reaches(p, (x, y) => y == 0) ? " üst" : "") + (Reaches(p, (x, y) => y == p.PixelHeight - 1) ? " alt" : "");
                };
                WaitFor(() => view.HasPicture, 15000);
                if (kind == CharacterKind.Cat) FindsTheEdge(bubble, view);
                string inTheAir = "", onTheEdge = "";
                foreach (bool isOnEdge in new[] { false, true })
                {
                    standOn.Invoke(bubble, new object[] { isOnEdge ? 0.0 : 400.0 });
                    int drawn = view.Drawn;
                    WaitFor(() => view.Drawn > drawn + 2 && view.HasPicture, 5000);
                    // It moves meanwhile, and speaks.
                    for (int i = 0; i < 12; i++)
                    {
                        view.Hear(0.7);
                        Wait(60);
                        string now = cut();
                        if (isOnEdge && now.Length > onTheEdge.Length) onTheEdge = now;
                        if (!isOnEdge && now.Length > inTheAir.Length) inTheAir = now;
                    }
                    ShootFloating(bubble, "bubble-free-" + kind.ToString().ToLowerInvariant() + (isOnEdge ? "-edge" : ""));
                }
                Check(inTheAir == "" && onTheEdge == " alt", Cast.NameOf(kind) + " kartsız: havada hiçbir yerinden kesilmiyor" + inTheAir + ", kenarda yalnızca" + onTheEdge);
                bubble.Close();
            }
        }

        /// <summary>Its end is missing, and there are three dots in its place.</summary>
        static bool IsCut(TextBlock t)
        {
            if (t.TextTrimming == TextTrimming.None || t.TextWrapping != TextWrapping.NoWrap) return false;
            TextBlock whole = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
            whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return whole.DesiredSize.Width > t.ActualWidth + 1;
        }

        /// <summary>The key goes down to the element and up again, as when it is pressed. Whether somebody wanted it: if not, a window's main button gets it.</summary>
        static bool Hit(Window w, UIElement at, Key key)
        {
            PresentationSource source = PresentationSource.FromVisual(w);
            foreach (RoutedEvent way in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                KeyEventArgs e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = way };
                at.RaiseEvent(e);
                Wait(30);
                if (e.Handled) return true;
            }
            return false;
        }

        /// <summary>The sign over a game and the question in the bar, with statuses as a recording gives them. A part of "--ui-live".</summary>
        static void SignAnswers(ControlBarWindow bar, CaptureSource display)
        {
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", Inner);
            Action<RecordingStatus> tell = delegate(RecordingStatus s) { set.Invoke(RecordingCoordinator.Shared, new object[] { s }); };

            Console.WriteLine("Silme sorusu");
            RecordingStatus streams = new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Live = LiveState.Live, LiveName = "Twitch", LiveRate = 5.8 };
            tell(streams);
            MethodInfo ask = typeof(ControlBarWindow).GetMethod("Ask", Inner);
            TextBlock title = (TextBlock)Field(bar, "questionTitle");
            ask.Invoke(bar, new object[] { true });
            Check(title.Text == Text.Get("Kayıt silinsin mi? Yayın da biter."), "yayının da biteceği söyleniyor");
            string[] answers = ((Panel)Field(bar, "question")).Children.OfType<Button>().Select(b => TextOf(b)).ToArray();
            Check(answers.SequenceEqual(new[] { Text.Get("Sil"), Text.Get("Vazgeç") }), "aynı yere ikinci kez tıklayan vazgeçiyor: " + string.Join(", ", answers));
            ShootFloating(bar, "bar-question-live");
            tell(streams);
            Check(IsShown(bar, "question"), "soru yanıt bekliyor");
            typeof(ControlBarWindow).GetField("asksUntil", Inner).SetValue(bar, 0L);
            tell(streams);
            Check(!IsShown(bar, "question") && IsShown(bar, "normal"), "yanıtlanmayan soru kendiliğinden gidiyor");
            streams.Live = null;
            tell(streams);
            ask.Invoke(bar, new object[] { true });
            Check(title.Text == Text.Get("Kayıt silinsin mi?"), "yayın yokken yalnızca kayıt soruluyor");
            ask.Invoke(bar, new object[] { false });

            Console.WriteLine("Oyunun üstündeki işaret");
            RecordingSignWindow sign = new RecordingSignWindow(RecordingCoordinator.Shared, display);
            FieldInfo until = typeof(RecordingSignWindow).GetField("newsUntil", Inner);
            TextBlock clock = (TextBlock)Field(sign, "clock");
            RecordingStatus runs = new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Camera = DeviceState.On, Peak = 0.1f };
            Action again = delegate
            {
                until.SetValue(sign, 0L);
                tell(runs);
            };
            again();
            Check(clock.Text == "12:34", "süre: " + clock.Text);
            runs.Microphone = DeviceState.Lost;
            tell(runs);
            Check(clock.Text == runs.Warning && runs.Warning != null, "giden mikrofon yazıyla söyleniyor: " + clock.Text);
            Shoot(Laid((FrameworkElement)sign.Content), "sign-microphone-lost");
            again();
            Check(clock.Text == "12:34", "sonra yine süre");
            runs.Microphone = DeviceState.On;
            runs.Live = LiveState.Reconnecting;
            tell(runs);
            Check(clock.Text == "12:34" && runs.WarnsOfLive, "yayının derdini kendi işareti anlatıyor");
            runs.Microphone = DeviceState.Lost;
            Check(!runs.WarnsOfLive && runs.Warning == Text.Get("Mikrofondan ses gelmiyor"), "mikrofon yayından önce söyleniyor");
            runs.Live = null;
            runs.Microphone = DeviceState.On;
            runs.IsPaused = true;
            again();
            Check(clock.Text.StartsWith(Text.Get("Duraklatıldı")) && clock.Text.EndsWith("12:34"), "duraklatıldığı yazıyor: " + clock.Text);
            Shoot(Laid((FrameworkElement)sign.Content), "sign-waits");
            runs.IsPaused = false;
            CheckHealth(sign, clock, runs, tell, again);
            sign.Close();
        }

        /// <summary>What the sign says about a clip that has just been saved, and what is heard of it.</summary>
        static void CheckHealth(RecordingSignWindow sign, TextBlock clock, RecordingStatus runs, Action<RecordingStatus> tell, Action again)
        {
            List<bool> knocks = new List<bool>();
            Chime.Instead = knocks.Add;
            bool before = Settings.Shared.ClipSound;
            Func<string> heard = delegate
            {
                string all = string.Concat(knocks.Select(k => k ? "+" : "-"));
                knocks.Clear();
                return all;
            };
            try
            {
                foreach (bool wanted in new[] { false, true })
                {
                    Settings.Shared.ClipSound = wanted;
                    foreach (ClipHealth h in Enum.GetValues(typeof(ClipHealth)))
                    {
                        again();
                        runs.Clips++;
                        runs.Health = h;
                        tell(runs);
                        tell(runs);
                        string sound = heard();
                        Check(clock.Text == ClipGuard.Describe(h) && sound == (h != ClipHealth.Fine ? "-" : wanted ? "+" : ""), "klip " + h + ": " + clock.Text + " " + sound);
                        if (!wanted) Shoot(Laid((FrameworkElement)sign.Content), "sign-clip-" + h.ToString().ToLowerInvariant());
                    }
                }
                runs.Health = ClipHealth.Fine;
                again();
                heard();
                runs.IsMuted = true;
                tell(runs);
                tell(runs);
                Check(clock.Text == Text.Get("Mikrofonun Windows'ta kapalı") && heard() == "-", "baştan beri kapalı mikrofon bir kez sesle de söyleniyor");
                Shoot(Laid((FrameworkElement)sign.Content), "sign-muted");
                runs.IsMuted = false;
                again();
                runs.WasHeard = runs.IsMuted = true;
                tell(runs);
                Check(clock.Text == Text.Get("Mikrofonun Windows'ta kapalı") && heard() == "", "konuşurken kapatana yalnızca yazıyla");
                runs.WasHeard = runs.IsMuted = false;
                again();
                runs.IsSilent = true;
                tell(runs);
                Check(clock.Text == Text.Get("Mikrofonundan henüz hiç ses gelmedi") && heard() == "", "hiç ses gelmeyen mikrofon da yalnızca yazıyla");
                Shoot(Laid((FrameworkElement)sign.Content), "sign-silent");
                runs.IsSilent = false;
                again();
                runs.ClipFailed = true;
                tell(runs);
                tell(runs);
                Check(clock.Text == Text.Get("Klip kaydedilemedi") && heard() == "-", "kaydedilemeyen klip de iki kez tıklıyor");
                runs.ClipFailed = false;
                again();
                Check(heard() == "" && clock.Text != Text.Get("Klip kaydedilemedi"), "düzelince ses yok");
            }
            finally
            {
                Chime.Instead = null;
                Settings.Shared.ClipSound = before;
            }
        }
    }
}
