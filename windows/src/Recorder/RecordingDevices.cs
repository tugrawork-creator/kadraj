using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.Recorder
{
    /// <summary>Why a chosen device cannot be recorded.</summary>
    enum DeviceProblem
    {
        None,
        NoPermission,
        NotConnected,
        /// <summary>It is there, but does not open. Mostly another program is using it.</summary>
        Busy
    }

    /// <summary>
    /// Opens the chosen camera and tries the chosen microphone before a recording: Kadraj asks before it leaves one out.
    /// </summary>
    sealed class RecordingDevices
    {
        public CameraCapture Camera;
        public DeviceProblem CameraProblem, MicrophoneProblem;

        /// <param name="running">The camera of the preview, if it runs; it is used further or closed.</param>
        public static Task<RecordingDevices> Open(RecordingOptions o, CameraCapture running)
        {
            return Task.Run(delegate
            {
                RecordingDevices d = new RecordingDevices();
                if (running != null && (running.Id != o.CameraId || Math.Abs(running.Fps - CameraFps(o)) > 6 || running.Failure != 0))
                {
                    running.Dispose();
                    running = null;
                }
                d.Camera = running;
                if (o.CameraId != null && running == null)
                {
                    try
                    {
                        d.Camera = new CameraCapture(o.CameraId, CameraFps(o));
                        // Some cameras only say with the first picture that they cannot.
                        if (!d.Camera.WaitForPicture(4000) && d.Camera.Failure != 0) throw new COMException("", d.Camera.Failure);
                    }
                    catch (COMException e)
                    {
                        if (d.Camera != null) d.Camera.Dispose();
                        d.Camera = null;
                        d.CameraProblem = ProblemOf(e.ErrorCode);
                    }
                }
                if (o.MicrophoneId != null)
                {
                    int channels = SoundCapture.ChannelsOf(o.MicrophoneId);
                    using (SoundCapture s = SoundCapture.Microphone(o.MicrophoneId, Math.Max(1, channels), delegate { }))
                    {
                        s.WaitUntilOpen(2000);
                        if (s.Failure != 0) d.MicrophoneProblem = ProblemOf(s.Failure);
                    }
                }
                return d;
            });
        }

        /// <summary>Faces do not need more, and most cameras deliver sharper pictures with 30.</summary>
        public static int CameraFps(RecordingOptions o)
        {
            return Math.Min(30, o.Fps);
        }

        public static DeviceProblem ProblemOf(int hresult)
        {
            switch (unchecked((uint)hresult))
            {
                case 0x80070005: return DeviceProblem.NoPermission;             // E_ACCESSDENIED
                case 0xC00D3EA2:                                                // MF_E_VIDEO_RECORDING_DEVICE_INVALIDATED
                case 0x88890004:                                                // AUDCLNT_E_DEVICE_INVALIDATED
                case 0x80070490:                                                // element not found
                case 0x80070002: return DeviceProblem.NotConnected;
                default: return DeviceProblem.Busy;
            }
        }

        public static void OpenSettings(bool microphone)
        {
            try
            {
                Process.Start(microphone ? "ms-settings:privacy-microphone" : "ms-settings:privacy-webcam");
            }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // ------------------------------------------------------------------ The question

        public string Title
        {
            get
            {
                DeviceProblem c = CameraProblem, m = MicrophoneProblem;
                const DeviceProblem none = DeviceProblem.None, denied = DeviceProblem.NoPermission, away = DeviceProblem.NotConnected;
                if (m == none) return c == denied ? Text.Get("Kamera izni yok") : c == away ? Text.Get("Kamera bağlı değil") : Text.Get("Kamera açılamadı");
                if (c == none) return m == denied ? Text.Get("Mikrofon izni yok") : m == away ? Text.Get("Mikrofon bağlı değil") : Text.Get("Mikrofon açılamadı");
                if (c == denied && m == denied) return Text.Get("Kamera ve mikrofon izni yok");
                if (c == away && m == away) return Text.Get("Kamera ve mikrofon bağlı değil");
                if (c == denied && m == away) return Text.Get("Kamera izni yok, mikrofon bağlı değil");
                if (c == away && m == denied) return Text.Get("Kamera bağlı değil, mikrofon izni yok");
                return Text.Get("Kamera ve mikrofon açılamadı");
            }
        }

        public bool HasProblem { get { return CameraProblem != DeviceProblem.None || MicrophoneProblem != DeviceProblem.None; } }
        bool IsDenied { get { return CameraProblem == DeviceProblem.NoPermission || MicrophoneProblem == DeviceProblem.NoPermission; } }

        public enum Answer { RecordWithout, OpenSettings, Cancel }

        /// <param name="ask">Title, text, buttons -> index</param>
        public Answer Ask(Func<string, string, string[], int> ask)
        {
            bool camera = CameraProblem != DeviceProblem.None, microphone = MicrophoneProblem != DeviceProblem.None;
            string lost = camera && microphone ? Text.Get("kamera görüntün ve sesin") : camera ? Text.Get("kamera görüntün") : Text.Get("sesin");
            string goOn = camera && microphone ? Text.Get("Yalnızca Ekranı Kaydet") : camera ? Text.Get("Kamerasız Kaydet") : Text.Get("Mikrofonsuz Kaydet");
            string text = Text.Format("Böyle devam edersen %@ kaydedilmez.", lost);
            if (CameraProblem == DeviceProblem.Busy || MicrophoneProblem == DeviceProblem.Busy)
                text = Text.Get("Başka bir program kullanıyor olabilir; onu kapatıp yeniden deneyebilirsin.") + " " + text;
            List<string> buttons = new List<string> { goOn };
            if (IsDenied) buttons.Add(Text.Get("Ayarları Aç"));
            buttons.Add(Text.Get("Vazgeç"));
            int index = ask(Title, text, buttons.ToArray());
            if (index == 0) return Answer.RecordWithout;
            return IsDenied && index == 1 ? Answer.OpenSettings : Answer.Cancel;
        }

        /// <summary>The privacy page that matters.</summary>
        public void OpenSettings()
        {
            OpenSettings(MicrophoneProblem == DeviceProblem.NoPermission);
        }
    }
}
