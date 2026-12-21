using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Recorder;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>
        /// "--ui-live": what can be seen of a stream: its card in the recorder and its sign in the control bar and on a game.
        /// No key is written into the store of passwords, and nothing is started; with a key kept there the card shows that
        /// instead of the field.
        /// </summary>
        public static int LiveShots(string output)
        {
            Start(output);
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "other", Name = "Mikrofon (USB Audio)" } }; };
            CaptureSource display = new CaptureSource { Device = "1", Title = "Dahili Ekran", Bounds = new RectI { Right = 2560, Bottom = 1600 }, IsPrimary = true };
            RecorderWindow.DisplayList = delegate { return new List<CaptureSource> { display }; };
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(); };
            Settings.Shared.Live = true;
            Settings.Shared.LiveService = LiveServices.YouTube;

            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(1500);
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

            Press(Button(recorder, "Twitch"));
            Wait(300);
            Shoot(recorder, "recorder-live-twitch");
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
            recorder.Close();
            Dialog.Robot = null;

            // The signs, with statuses as a running stream gives them.
            MethodInfo set = typeof(RecordingCoordinator).GetMethod("SetStatus", BindingFlags.NonPublic | BindingFlags.Instance);
            ControlBarWindow bar = new ControlBarWindow(RecordingCoordinator.Shared, display);
            RecordingSignWindow sign = new RecordingSignWindow(RecordingCoordinator.Shared, display);
            foreach (LiveState state in new[] { LiveState.Connecting, LiveState.Live, LiveState.Reconnecting, LiveState.Failed })
            {
                RecordingStatus s = new RecordingStatus
                {
                    Elapsed = 754, Microphone = DeviceState.On, Peak = 0.3f, Live = state, LiveName = "Twitch", LiveRate = 5.8, LiveDropped = 3,
                    LiveProblem = state == LiveState.Failed ? Text.Get("Servis yayını her seferinde hemen kapattı. Yayın anahtarı yanlış ya da eskimiş olabilir.") : null
                };
                set.Invoke(RecordingCoordinator.Shared, new object[] { s });
                string name = state.ToString().ToLowerInvariant();
                Shoot(Laid((FrameworkElement)bar.Content), "bar-" + name);
                Shoot(Laid((FrameworkElement)sign.Content), "sign-" + name);
                Console.WriteLine("  " + name + ": " + (s.Warning ?? "uyarı yok"));
            }
            set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus() });
            bar.Close();
            sign.Close();
            return Finish();
        }
    }
}
