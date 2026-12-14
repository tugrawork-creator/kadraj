using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;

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
            Press(Button(recorder, "Pencere"));
            recorder.Refresh();
            Wait(900);
            Press(Button(recorder, "Oyun kaydı"));
            Check(Settings.Shared.Game && !Has(recorder, "3 sn geri sayım") && !Has(recorder, "Klavye kısayollarını kaydet"), "anahtar açıldı; geri sayım ve kısayol seçenekleri gizlendi");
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
            window.End();
            library.Close();
            Settings.Shared.Game = false;
            Wait(300);
            return Finish();
        }
    }
}
