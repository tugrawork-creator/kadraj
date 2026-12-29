using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Shots;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>Whether a button with this name can be seen. Button() insists on finding one; this only asks.</summary>
        static bool Has(DependencyObject root, string turkish)
        {
            string name = Text.Get(turkish);
            return All<ButtonBase>(root).Any(b => b.IsVisible && TextOf(b) == name);
        }

        /// <summary>
        /// "--ui-game": records a window of its own as a game is recorded, through the buttons and the shortcut. Nothing but a
        /// small sign may appear while it runs, and no window may come to the front afterwards.
        /// </summary>
        public static int GameFlow(string output, string video)
        {
            Start(output);
            Pretend(video);
            List<string> questions = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return 0;
            };
            TestWindow window = TestWindow.Open(0);
            RecorderWindow.WindowList = delegate { return new List<CaptureSource> { CaptureSource.Window(window.Window) }; };
            Settings.Shared.CameraId = "file:" + video;
            Settings.Shared.MicrophoneId = "";
            Settings.Shared.DidPickDefaults = true;
            Settings.Shared.Game = Settings.Shared.CameraOnly = false;
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count;

            Console.WriteLine("Oyun kaydı");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(400);
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            Press(Button(recorder, "Oyun"));
            Press(Button(recorder, "Ayarlar"));
            recorder.Refresh();
            Wait(900);
            ChooseGame(recorder);
            Check(Settings.Shared.Game && Has(recorder, "60 fps") && !Has(recorder, "3 saniye geri sayım") && !Has(recorder, "Klavye kısayollarını kaydet"), "tür seçildi; geri sayım ve kısayol seçenekleri gizlendi");
            Shoot(recorder, "game-recorder");
            Check(WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "kayıt başlatılabilir");
            Wait(1200);
            Press(Button(recorder, "Kaydı Başlat"));
            if (!Reaches(RecordingPhase.Recording)) return 1;
            Wait(1200);
            Check(Open<CountdownWindow>() == null && Open<ControlBarWindow>() == null && Open<CameraBubbleWindow>() == null, "geri sayım, kontrol çubuğu ve kamera balonu yok");
            RecordingSignWindow sign = Open<RecordingSignWindow>();
            Check(sign != null && !library.IsVisible, "yalnızca küçük kayıt işareti var");
            if (sign != null) Shoot(sign, "game-sign", 3);
            Check(Coordinator.Status.Camera == DeviceState.On, "kamera balonsuz kaydediliyor");
            Coordinator.TogglePause();
            Wait(400);
            if (sign != null) Shoot(sign, "game-sign-paused", 3);
            Coordinator.TogglePause();
            Wait(1500);
            Coordinator.Toggle();           // the shortcut
            Reaches(RecordingPhase.Idle);
            Wait(1200);
            Check(store.Projects.Count == before + 1, "kayıt kütüphanede");
            Check(Open<EditorWindow>() == null && questions.Count == 0, "düzenleyici kendiliğinden açılmadı, soru sorulmadı " + string.Join(", ", questions));
            Check(Open<RecordingSignWindow>() == null && Open<RecorderWindow>() == null && library.IsVisible && !library.IsActive, "işaret ve kayıt penceresi kapandı; kütüphane öne gelmeden geri döndü");
            if (store.Projects.Count == before) return Finish();
            Project p = store.Projects[0];
            Check(p.Screen.Game && !p.Screen.HasPointer && p.Screen.Kind == "window" && p.HasCameraVideo && p.Duration > 2, "oyun kaydı, kamerasıyla, " + p.Duration.ToString("0.00") + " sn");
            Check(p.Style.Padding == 0 && p.Style.Background.Kind == BackgroundKind.None && p.Zooms.Count == 0, "yalın görünüm, zoom yok");
            RecordingEvents events = store.EventsOf(p);
            Check(events.Cursor.Count == 0 && events.Clicks.Count == 0 && events.Keys.Count == 0 && events.CaptureWidth > 0, "imleç ve tuşlar izlenmedi");

            Console.WriteLine("Düzenleyici");
            KadrajApp.OpenEditor(p);
            EditorWindow editor = Open<EditorWindow>();
            Wait(1500);
            Check(editor != null && Has(editor, "Kamera") && !Has(editor, "İmleç") && Has(editor, "Zoom"), "Kamera sekmesi var, İmleç sekmesi yok");
            if (editor != null)
            {
                Shoot(editor, "game-editor");
                EditorModel m = editor.Model;
                m.AddZoom(1);
                Check(m.Project.Zooms.Count == 1 && m.Project.Zooms[0].Focus.Manual && Near(m.Project.Zooms[0].Focus.Y, 0.5, 0.001), "yeni zoom ortaya bakıyor");
                m.Undo();
                editor.Close();
                Wait(300);
            }

            Console.WriteLine("Kısayolla yeniden");
            Coordinator.Toggle();
            Reaches(RecordingPhase.Recording);
            Wait(300);
            Check(Open<CountdownWindow>() == null && Open<RecordingSignWindow>() != null, "geri sayımsız başladı, yalnızca işaret var");
            Wait(1500);
            Coordinator.Toggle();
            Reaches(RecordingPhase.Idle);
            Wait(1000);
            Check(store.Projects.Count == before + 2 && Open<EditorWindow>() == null && questions.Count == 0, "ikinci kayıt da kütüphanede, düzenleyici açılmadı");
            WithoutMicrophone(window, questions);
            LastSeconds(window, library, questions);
            library.Close();
            Settings.Shared.Game = Settings.Shared.Replay = false;
            Wait(300);
            return Finish();
        }

        /// <summary>The shortcut in the middle of a game, and the microphone is gone: no question comes in front of the game.</summary>
        static void WithoutMicrophone(TestWindow window, List<string> questions)
        {
            Console.WriteLine("Oyundayken mikrofon açılmıyor");
            int before = ProjectStore.Shared.Projects.Count;
            string leftOut = null;
            Action<string> heard = delegate(string what) { leftOut = what; };
            Coordinator.LeftOut += heard;
            Settings.Shared.MicrophoneId = "file:" + Path.Combine(folder, "yok.wav");
            DesktopNow.RobotGame = window.Window;
            Coordinator.Toggle();
            Reaches(RecordingPhase.Recording);
            Wait(300);
            ShotSignWindow sign = Open<ShotSignWindow>();
            Check(questions.Count == 0 && leftOut != null && sign != null && Says(sign, leftOut), "soru yok, kayıt onsuz başladı, küçük işaret söylüyor: " + leftOut);
            if (sign != null) Shoot(sign, "game-left-out", 3);
            Wait(1200);
            Coordinator.Toggle();
            Reaches(RecordingPhase.Idle);
            Wait(1000);
            Check(ProjectStore.Shared.Projects.Count == before + 1 && questions.Count == 0, "kayıt kütüphanede");

            // Nobody is playing. The question comes, and the shortcut takes it back.
            DesktopNow.RobotGame = IntPtr.Zero;
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = null;
            leftOut = null;
            bool isAsked = false;
            // A timer goes on while the question is open. Whatever waits below it does not.
            System.Windows.Threading.DispatcherTimer press = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            press.Tick += delegate
            {
                if (Open<Dialog>() == null) return;
                press.Stop();
                isAsked = true;
                Coordinator.Toggle();
            };
            press.Start();
            Coordinator.Toggle();
            Check(WaitFor(() => isAsked && !Coordinator.IsBusy, 12000) && Open<Dialog>() == null && leftOut == null && ProjectStore.Shared.Projects.Count == before + 1, "oyun yokken soruyor; kısayol soruyu ve kaydı geri alıyor");
            press.Stop();
            Dialog.Robot = usual;
            Coordinator.LeftOut -= heard;
            Settings.Shared.MicrophoneId = "";
            Wait(300);
        }

        /// <summary>The window among the sources above the viewfinder: the last of them.</summary>
        static void ChooseGame(RecorderWindow recorder)
        {
            System.Windows.Controls.ItemCollection sources = recorder.BuildSources().Items;
            ((System.Windows.Controls.MenuItem)sources[sources.Count - 1]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Wait(100);
        }

        /// <summary>Somebody plays with both hands and shouts: that alone makes a clip. The microphone is a file.</summary>
        static void Shouts(LibraryWindow library, List<string> questions)
        {
            Console.WriteLine("Bağırınca klip");
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count;
            string voice = Path.Combine(folder, "ses.wav"), microphone = "file:" + voice;
            double from, until;
            ReactionTest.WriteVoice(voice, out from, out until);
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = microphone, Name = "Mikrofon (USB Audio)" } }; };
            Settings.Shared.MicrophoneId = microphone;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            ChooseGame(recorder);
            Press(Button(recorder, "Bağırınca kendiliğinden klip al"));
            Shoot(recorder, "replay-shout");
            Check(IsInReach(recorder, "Son Anları Sakla"), "düğme ekranda, pencere " + recorder.ActualHeight.ToString("0") + " yüksekliğinde");
            Check(WaitFor(delegate { return Button(recorder, "Son Anları Sakla").IsEnabled; }, 5000), "saklama başlatılabilir");
            Press(Button(recorder, "Son Anları Sakla"));
            if (!Reaches(RecordingPhase.Recording)) return;
            Wait((int)((from - 3) * 1000));
            Check(Coordinator.Status.Clips == 0 && !Coordinator.Status.IsSaving && store.Projects.Count == before, "konuşurken klip yok");
            Check(WaitFor(delegate { return Coordinator.Status.Clips == 1; }, 20000), "bağırınca klip kaydedildi");
            Wait(2000);
            Coordinator.Toggle();
            Reaches(RecordingPhase.Idle);
            Wait(1000);
            Check(store.Projects.Count == before + 1 && questions.Count == 0 && library.IsVisible, "tek klip, soru yok");
            Settings.Shared.Reactions = false;
            Settings.Shared.MicrophoneId = "";
            if (store.Projects.Count == before) return;
            Project p = store.Projects[0];
            List<double> moments = store.EventsOf(p).Reactions;
            double most = ReplayTest.LongestClip(Path.Combine(store.FolderOf(p), RecordingFolder.ScreenFile), 16.5);
            Check(p.Name.StartsWith(Text.IsTurkish ? "Tepki " : "Reaction ") && p.HasMicAudio && p.Duration > 12 && p.Duration < most, p.Name + ", " + p.Duration.ToString("0.00") + " sn, en çok " + most.ToString("0.00"));
            Check(moments.Count == 1 && Near(p.Duration - moments[0], until - from + 3, 0.6), "bağırış klibin içinde işaretli: " + string.Join(" ", moments.Select(t => t.ToString("0.00"))));
            VoiceLevel known = Settings.Shared.VoiceIn(microphone);
            Check(known.IsKnown && Near(known.Usual, -33, 4), "ses bir dahaki sefere tanınıyor: " + known.Usual + " / " + known.Loud + " dB");
            KadrajApp.OpenEditor(p);
            EditorWindow editor = Open<EditorWindow>();
            Wait(1200);
            Check(editor != null && editor.Model.Marks.Count == 1, "düzenleyicide bayrağı var");
            if (editor != null) editor.Close();
            Wait(300);
        }

        /// <summary>"--ui-replay": what can be chosen for the last seconds of a game. Nothing is started, nothing can be seen.</summary>
        public static int ReplayShots(string output)
        {
            Start(output);
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "other", Name = "Mikrofon (USB Audio)" } }; };
            RecorderWindow.DisplayList = delegate { return PaintedSources.Displays().GetRange(1, 1); };
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(); };
            SourceViews.Painter = PaintedSources.Paint;
            Settings.Shared.DidPickDefaults = Settings.Shared.Game = Settings.Shared.Replay = true;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(1200);
            ButtonBase shout = Button(recorder, "Bağırınca kendiliğinden klip al"), microphone = Button(recorder, "Mikrofonu kaydet");
            string why = Text.Get("Önce mikrofonu aç");
            Check(!shout.IsEnabled && Says(recorder, why), "mikrofonsuz seçilemiyor, nedeni yazıyor");
            Shoot(recorder, "replay-silent");
            Press(microphone);
            Wait(200);
            Check(shout.IsEnabled && !Says(recorder, why), "mikrofon açılınca açılıyor");
            Press(shout);
            Wait(300);
            Check(Settings.Shared.Reactions, "seçildi");
            ButtonBase copies = Button(recorder, "Klibi panoya da koy");
            Press(copies);
            Check(Settings.Shared.CopyClips, "klip panoya da konacak");
            Wait(300);
            Shoot(recorder, "replay-shout");
            Press(copies);
            Check(!Settings.Shared.CopyClips, "ve vazgeçilebiliyor");
            Press(microphone);
            Wait(200);
            Check(!shout.IsEnabled && Says(recorder, why), "mikrofon kapanınca yine kapalı");
            Press(microphone);
            FoldCard card = (FoldCard)Field(recorder, "options");
            card.IsOpen = true;
            Wait(300);
            ButtonBase knock = Button(recorder, "Klip kaydedilince ses çal");
            List<bool> heard = new List<bool>();
            Media.Chime.Instead = heard.Add;
            Press(knock);
            Check(knock.IsVisible && Settings.Shared.ClipSound && heard.Count == 1 && heard[0], "seçince nasıl duyulduğu duyuluyor");
            Wait(300);
            Shoot(recorder, "replay-sound");
            Press(knock);
            Check(!Settings.Shared.ClipSound && heard.Count == 1, "kapatınca ses yok");
            Media.Chime.Instead = null;
            Press(Button(recorder, "Oyunun tamamı"));
            Wait(200);
            Check(!shout.IsVisible && !knock.IsVisible, "saniyeler saklanmayınca ikisi de görünmüyor");
            Shoot(recorder, "replay-whole");
            recorder.Close();
            return Finish();
        }

        /// <summary>Not the whole game, only its last seconds: clips while it goes on, then the window of the game closes.</summary>
        static void LastSeconds(TestWindow window, LibraryWindow library, List<string> questions)
        {
            Console.WriteLine("Yalnızca son saniyeler");
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count, made = -1;
            string failed = null, reason = "";
            Coordinator.ClipFailed += delegate(string problem) { failed = problem; };
            Coordinator.KeepingEnded += delegate(int clips, RecordingResult end)
            {
                made = clips;
                reason = end.Reason;
            };
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            ChooseGame(recorder);
            Press(Button(recorder, "Yalnızca son saniyeler"));
            Press(Button(recorder, Format.Roughly(15)));
            Check(Settings.Shared.Replay && Settings.Shared.ReplayLength == 15 && Has(recorder, "Son Anları Sakla") && !Has(recorder, "Kaydı Başlat"), "tür ve süre seçildi, düğme değişti");
            Check(IsInReach(recorder, "Son Anları Sakla"), "düğme ekranda, pencere " + recorder.ActualHeight.ToString("0") + " yüksekliğinde");
            Shoot(recorder, "replay-recorder");
            Check(WaitFor(delegate { return Button(recorder, "Son Anları Sakla").IsEnabled; }, 5000), "saklama başlatılabilir");
            Wait(1200);
            Press(Button(recorder, "Son Anları Sakla"));
            if (!Reaches(RecordingPhase.Recording)) return;
            Wait(600);
            int folders = Directory.GetDirectories(store.Root).Length;
            RecordingSignWindow sign = Open<RecordingSignWindow>();
            Check(Coordinator.IsKeeping && sign != null && Open<CountdownWindow>() == null && Open<ControlBarWindow>() == null && !library.IsVisible, "yalnızca küçük işaret var");
            if (sign != null) Shoot(sign, "replay-hint", 3);
            Wait(6500);
            Check(Directory.GetDirectories(store.Root).Length == folders && store.Projects.Count == before, "istenmeden diske bir şey yazılmadı");
            if (sign != null) Shoot(sign, "replay-sign", 3);
            Coordinator.Mark();             // the shortcut
            Coordinator.Mark();             // pressed twice in a hurry: still one clip
            Check(Coordinator.Status.IsSaving && Coordinator.Status.Growing > 4 && sign != null && Says(sign, Text.Format("Klip: %@", Format.Last(Coordinator.Status.Growing).ToLower(Text.Culture))), "işaret hemen yanıt veriyor: son " + Coordinator.Status.Growing.ToString("0.0") + " sn");
            if (sign != null) Shoot(sign, "replay-growing", 3);
            Check(WaitFor(delegate { return Coordinator.Status.Clips == 1; }, 10000), "ilk klip kaydedildi " + failed);
            Wait(300);
            if (sign != null) Shoot(sign, "replay-saved", 3);
            Check(Coordinator.IsKeeping && store.Projects.Count == before + 1, "kütüphanede bir klip var, saklama sürüyor");
            CheckRealPast(window);
            Check(Coordinator.IsKeeping && Coordinator.Status.Clips == 1 && failed == null, "saklama sürüyor, ekran görüntüsü klip sayılmıyor " + failed);
            Wait(2500);

            // The disk has to wake up first, and before it has done so there is something else worth keeping.
            RecordingSession.DiskDelay = 3000;
            double[] pressed = new double[2];
            pressed[0] = Timestamp.Now.Seconds;
            Coordinator.Mark();
            Wait(3200);                     // by now pressing again is another clip
            Check(Coordinator.Status.IsSaving && Coordinator.Status.Growing == 0 && sign != null && Says(sign, Text.Get("Klip kaydediliyor…")), "bekleme bitti, klip kaydediliyor");
            if (sign != null) Shoot(sign, "replay-saving", 3);
            pressed[1] = Timestamp.Now.Seconds;
            Coordinator.Mark();
            Check(Coordinator.Status.Clips == 1 && Coordinator.Status.IsSaving, "ilki kaydedilirken ikincisi istendi");
            Check(WaitFor(delegate { return Coordinator.Status.Clips == 3 && !Coordinator.Status.IsSaving; }, 30000), "ikisi de kaydedildi " + failed);
            RecordingSession.DiskDelay = 0;
            Coordinator.Mark();
            double reach = Coordinator.Status.Growing;
            Wait(700);
            Coordinator.Mark();             // the same clip once more: it reaches back twice as far
            Check(Near(reach, 15, 0.1) && Coordinator.Status.Growing > 18, "yine basınca aynı klip uzuyor: " + reach.ToString("0.0") + " sn, sonra " + Coordinator.Status.Growing.ToString("0.0") + " sn");
            Check(WaitFor(delegate { return Coordinator.Status.Clips == 4 && !Coordinator.Status.IsSaving; }, 30000) && store.Projects[0].Duration > 18 && store.Projects[0].Duration < 33, "uzayan klip: " + store.Projects[0].Duration.ToString("0.00") + " sn " + failed);
            Coordinator.Toggle();           // the shortcut
            Reaches(RecordingPhase.Idle);
            Wait(1000);
            Check(made == 4 && reason == null && store.Projects.Count == before + 4 && failed == null, "bitti: " + made + " klip, " + (store.Projects.Count - before) + " yeni kayıt " + reason);
            Check(Open<EditorWindow>() == null && Open<RecorderWindow>() == null && Open<RecordingSignWindow>() == null && library.IsVisible && !library.IsActive && questions.Count == 0, "hiçbir pencere öne gelmedi");
            for (int i = 0; i < 2; i++)
            {
                // The newest is the first.
                Project p = store.Projects[2 - i];
                double most = ReplayTest.LongestClip(Path.Combine(store.FolderOf(p), RecordingFolder.ScreenFile), 16.1);
                Check(p.Name.StartsWith(Text.IsTurkish ? "Klip " : "Clip ") && p.Screen.Game && p.HasCameraVideo && p.Duration > 8 && p.Duration <= most, p.Name + ", " + p.Duration.ToString("0.00") + " sn, en çok " + most.ToString("0.00"));
                Check(Near(p.CreatedAt.Seconds, pressed[i], 0.5), "basıldığı ana kadar, kaydedildiği ana kadar değil: " + (p.CreatedAt.Seconds - pressed[i]).ToString("0.00") + " sn");
                Check(Directory.GetFiles(store.FolderOf(p), "*.json").Length == 2, "kayıt günlüğü silindi");
            }

            Shouts(library, questions);

            Console.WriteLine("Saklarken oyun kapanıyor");
            Coordinator.Toggle();
            Reaches(RecordingPhase.Recording);
            Wait(2500);
            // First one that goes to the clipboard, too. Here and not above: making it can take longer than the pretended camera lasts.
            Settings.Shared.CopyClips = true;
            Ui.Copied = null;
            Coordinator.Mark();
            Check(WaitFor(delegate { return Ui.Copied != null; }, 60000) && File.Exists(Ui.Copied) && Ui.Copied.StartsWith(store.FolderOf(store.Projects[0]), StringComparison.OrdinalIgnoreCase), "klip oyun sürerken panoda: " + Ui.Copied);
            sign = Open<RecordingSignWindow>();
            Check(Coordinator.IsKeeping && sign != null && Says(sign, Text.Get("Klip panoda: Ctrl+V")), "saklama sürüyor, işaret söylüyor");
            Ui.Copied = null;
            Settings.Shared.CopyClips = false;
            Coordinator.Mark();
            window.End();                   // while the clip is being saved
            Reaches(RecordingPhase.Idle);
            Wait(1000);
            Check(made == 2 && reason == Text.Get("Kaydedilen pencere kapandı.") && store.Projects.Count == before + 7, "son klip tamamlandı, nedeni söylendi: " + made + ", " + reason + " " + failed);
        }
    }
}
