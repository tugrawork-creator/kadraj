using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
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
                Shoot(Laid((FrameworkElement)bar.Content), "bar-" + names[i]);
                Shoot(Laid((FrameworkElement)sign.Content), "sign-" + names[i]);
                object tip = ((FrameworkElement)warningRow.GetValue(bar)).ToolTip;
                Console.WriteLine("  " + names[i] + ": " + (s.Warning ?? "uyarı yok") + (tip != null ? " | " + tip : ""));
                if (problems[i] != null)
                    Check(tip != null && tip.ToString().Contains(problems[i]), names[i] + ": uyarının üstüne gelince sebebi görünüyor");
            }
            Check(new RecordingStatus { Live = LiveState.Connecting, LiveProblem = unreachable }.Warning == Text.Get("Yayına bağlanılamıyor, yeniden deneniyor"),
                "bağlanamayan yayın uyarısı");

            // What the user hears when the recording is over.
            string alertTitle, alertText;
            Project p = new Project { Duration = 60 };
            Check(RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = unreachable }, out alertTitle, out alertText) && alertTitle == Text.Get("Yayın başlamadı") &&
                alertText.StartsWith(unreachable), "başlamayan yayın kayıttan sonra söyleniyor: " + alertText);
            Check(RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = wrongKey, LiveBegan = true }, out alertTitle, out alertText) &&
                alertTitle == Text.Get("Yayın yarıda kaldı"), "yarıda kalan yayın kayıttan sonra söyleniyor");
            Check(!RecordingAlerts.Describe(new RecordingResult { Project = p }, out alertTitle, out alertText), "iyi giden yayından sonra uyarı yok");
            set.Invoke(RecordingCoordinator.Shared, new object[] { new RecordingStatus() });
            bar.Close();
            sign.Close();
            return Finish();
        }
    }
}
