using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Claude;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --guard-test: whether a clip that cannot be played, shows nothing or is silent is noticed as soon as it is saved, and
    /// one that is only dark or quiet is left alone. Nothing is seen or heard of it.
    /// </summary>
    static class GuardTest
    {
        const long Second = RecordingClock.Second;
        const int Width = 640, Height = 360, Fps = 30;
        static string folder;
        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        public static int Run(string where)
        {
            folder = where;
            Directory.CreateDirectory(folder);
            Rules();
            using (Gpu gpu = new Gpu()) Films(gpu);
            Saved();
            Microphone();
            Setting();
            Knocks();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ What counts as black

        static byte[] Plain(int level)
        {
            byte[] p = new byte[ClipGuard.Wide * ClipGuard.High * 4];
            for (int i = 0; i < p.Length; i++) p[i] = (byte)(i % 4 == 3 ? 255 : level);
            return p;
        }

        static byte[] With(byte[] picture, int cell, int level)
        {
            byte[] p = (byte[])picture.Clone();
            p[cell * 4 + 1] = (byte)level;
            return p;
        }

        static void Rules()
        {
            Console.WriteLine("Ne siyah sayılır");
            byte[] black = Plain(0), night = Plain(9);
            Func<double, byte[][], ClipHealth> of = (length, pictures) => ClipGuard.OfPictures(pictures, length);
            Check(of(30, new[] { black, black, black, black }) == ClipHealth.Black, "simsiyah");
            Check(of(30, new[] { black, Plain(2), black, Plain(3) }) == ClipHealth.Black, "sıkıştırmanın bıraktığı iz ışık değil");
            Check(of(30, new[] { night, With(night, 700, 90), night, With(night, 703, 90) }) == ClipHealth.Fine, "karanlık mağarada bir lamba yeter");
            Check(of(30, new[] { black, black, black, Plain(120) }) == ClipHealth.Fine, "yalnızca sonu aydınlık");
            Check(of(30, new[] { Plain(80), Plain(80), Plain(81), Plain(80) }) == ClipHealth.Still, "hep aynı görüntü");
            Check(of(3, new[] { Plain(80), Plain(80), Plain(80), Plain(80) }) == ClipHealth.Fine, "üç saniye kıpırdamamak olağan");
            Check(of(30, new[] { Plain(80), Plain(80), With(Plain(80), 5, 86), Plain(80) }) == ClipHealth.Fine, "köşede bir şey kıpırdadı");
        }

        // ------------------------------------------------------------------ Films

        /// <summary>A film of its own making: 0 black, 1 black with a lamp, 2 always the same, 3 a game.</summary>
        static string Make(Gpu gpu, string name, int kind, double length, float loud, double from = 0)
        {
            string path = Path.Combine(folder, name + ".mp4");
            VideoSettings video = new VideoSettings { Codec = VideoCodec.H264, Width = Width, Height = Height, Fps = Fps, Quality = 75, BitRate = 4e6, KeyframeInterval = Fps };
            using (MovieFile file = new MovieFile(path, gpu, video, 2, 192000))
            {
                float[] part = new float[1600 * 2];
                for (int n = 0; n < length * Fps; n++)
                {
                    byte[] p = kind >= 2 ? MediaTest.Picture(kind == 2 ? 7 : n, Width, Height) : new byte[Width * Height * 4];
                    if (kind == 1) for (int y = 40; y < 52; y++) for (int x = 60 + n; x < 72 + n; x++) p[(y * Width + x) * 4 + 2] = p[(y * Width + x) * 4 + 1] = 190;
                    EncoderFrame e;
                    while ((e = file.Rent()) == null) Thread.Sleep(1);
                    using (Surface picture = gpu.CreatePicture(p, Width, Height))
                        lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, e.Luma, e.Chroma);
                    file.WritePicture(e, n * Second / Fps);
                    for (int i = 0; i < 1600; i++) part[i * 2] = part[i * 2 + 1] = n / (double)Fps < from ? 0 : (float)Math.Sin((n * 1600 + i) * 0.06) * loud;
                    file.WriteSound(part, 0, 1600, n * Second / Fps, false);
                }
                file.Finish((long)(length * Second));
            }
            return path;
        }

        /// <summary>By how much the small pictures of a film differ at most</summary>
        static int Change(Gpu gpu, string path)
        {
            int most = 0;
            byte[] first = null;
            using (VideoReader film = new VideoReader(gpu, path))
            using (Resampler small = new Resampler(gpu))
            using (Surface canvas = gpu.CreateCanvas(ClipGuard.Wide, ClipGuard.High))
                for (double t = 0; t < film.Duration - 0.1; t += 0.25)
                {
                    small.Draw(film.At(t), canvas);
                    byte[] p = gpu.ReadPixels(canvas);
                    first = first ?? p;
                    for (int i = 0; i < p.Length; i++) most = Math.Max(most, Math.Abs(p[i] - first[i]));
                }
            return most;
        }

        static ClipHealth Look(Gpu gpu, string path, double length, bool hasSound = true)
        {
            using (VideoReader film = new VideoReader(gpu, path)) return ClipGuard.Look(gpu, film, path, length, hasSound);
        }

        static void Films(Gpu gpu)
        {
            Console.WriteLine("Filmler: " + gpu.Name);
            string game = Make(gpu, "oyun", 3, 6, 0.2f);
            Check(Look(gpu, game, 6) == ClipHealth.Fine, "sağlam klip");
            Check(Look(gpu, game, 6.4) == ClipHealth.Fine && Look(gpu, game, 14) == ClipHealth.Broken, "yarısından çoğu eksikse sağlam değil");
            Check(Look(gpu, Make(gpu, "siyah", 0, 6, 0.2f), 6) == ClipHealth.Black, "simsiyah klip");
            Check(Look(gpu, Make(gpu, "karanlik", 1, 6, 0.2f), 6) == ClipHealth.Fine, "karanlıkta küçük bir ışık");
            string frozen = Make(gpu, "donuk", 2, 6, 0.2f);
            Check(Look(gpu, frozen, 6) == ClipHealth.Still, "donmuş görüntü; sıkıştırma en çok " + Change(gpu, frozen) + " oynatıyor, oyun " + Change(gpu, game));
            string silent = Make(gpu, "sessiz", 3, 6, 0);
            Check(Look(gpu, silent, 6) == ClipHealth.Silent && Look(gpu, silent, 6, false) == ClipHealth.Fine, "sessiz klip; bilgisayarın sesi istenmediyse sorun değil");
            Check(Look(gpu, Make(gpu, "kisik", 3, 6, 0.002f, 4.5), 6) == ClipHealth.Fine, "çok kısık ve ancak sonunda: yine de ses var");
        }

        // ------------------------------------------------------------------ A running recording

        static RecordingClip Clip(RecordingSession s, ProjectStore store, double seconds)
        {
            while (s.Clock.Length < seconds * Second)
            {
                s.Poll();
                Thread.Sleep(50);
            }
            Guid id = Guid.NewGuid();
            s.Hold();
            try
            {
                RecordingClip clip = s.SaveLast(id, store.MakeFolder(id), s.Clock.Position(RecordingClock.Now), Timestamp.Now);
                clip.Close(store.Save(clip.Project) == null);
                return clip;
            }
            finally
            {
                s.LetGo();
            }
        }

        static bool Opens(ProjectStore store, RecordingClip clip)
        {
            try
            {
                using (Gpu gpu = new Gpu())
                using (VideoReader film = new VideoReader(gpu, Path.Combine(store.FolderOf(clip.Project), RecordingFolder.ScreenFile))) return film.At(film.Duration - 0.1) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Whether nothing moves in the film of a clip, from its beginning to where the guard looks last. Then it was right to say so.</summary>
        static bool StandsStill(ProjectStore store, RecordingClip clip)
        {
            using (Gpu gpu = new Gpu()) return Change(gpu, Path.Combine(store.FolderOf(clip.Project), RecordingFolder.ScreenFile)) <= 4;
        }

        /// <summary>What a full or dying disk leaves behind</summary>
        static void Cut(string path)
        {
            using (FileStream f = new FileStream(path, FileMode.Open)) f.SetLength(f.Length / 40);
        }

        static void Saved()
        {
            Console.WriteLine("Kaydedilirken");
            ProjectStore store = new ProjectStore(Path.Combine(folder, "library"));
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            RecordingSession s = null;
            try
            {
                s = new RecordingSession(Guid.NewGuid(), new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Fps = 30, Replay = 6 }, null, null);
                s.WaitForDevices(3000);
                s.Begin();
                RecordingClip clip = Clip(s, store, 2.5);
                Check(clip.Health == ClipHealth.Fine && File.Exists(Path.Combine(store.FolderOf(clip.Project), Project.ThumbnailFileName)), "sağlam: " + clip.Health + ", küçük resmi de var");
                // Otherwise it would seem to be changed, and never get to the clipboard by itself (ChatCopy.IsOld).
                Check(Versions.PrintOf(store.Latest(clip.Project)) == Versions.PrintOf(clip.Project), "diskten okununca değişmiş sayılmıyor");

                List<int> attempts = new List<int>();
                RecordingSession.Spoil = delegate(string path, int attempt)
                {
                    attempts.Add(attempt);
                    if (attempt == 1) Cut(path);
                };
                clip = Clip(s, store, 3.5);
                Check(attempts.SequenceEqual(new[] { 1, 2 }) && clip.Health == ClipHealth.Fine && Opens(store, clip), "diskte bozulan klip bellekten yeniden yazılıyor: " + clip.Health);
                RecordingSession.Spoil = delegate(string path, int attempt) { Cut(path); };
                clip = Clip(s, store, 4.5);
                Check(clip.Health == ClipHealth.Broken && !Opens(store, clip), "ikisi de bozuksa söyleniyor: " + clip.Health);
                RecordingSession.Spoil = null;

                for (int round = 1; ; round++)
                {
                    window.IsStill = true;
                    // A clip begins at a picture that is whole. That may be a second before the six, and more where few pictures are recorded.
                    clip = Clip(s, store, s.Clock.Length / (double)Second + 10);
                    Check(clip.Health == ClipHealth.Still, "görüntü on saniyedir aynı: " + clip.Health);
                    window.IsStill = false;
                    // Saving takes a slow computer longer than the picture has stood still.
                    clip = Clip(s, store, s.Clock.Length / (double)Second + 1.5);
                    // Its window may take a moment, too: once, and only if really nothing moves in the clip yet. Then the same is done again,
                    // and a picture that comes late again is Kadraj.
                    if (round == 2 || clip.Health != ClipHealth.Still || !StandsStill(store, clip)) break;
                    Console.WriteLine("    (klipte daha hiçbir şey kıpırdamıyor: bir kez olabilir, aynısı yeniden)");
                }
                Check(clip.Health == ClipHealth.Fine, "yine kıpırdıyor: " + clip.Health);
            }
            finally
            {
                RecordingSession.Spoil = null;
                if (s != null) s.Discard();
                window.End();
            }
        }

        // ------------------------------------------------------------------ The microphone

        /// <summary>Nobody speaks for a second and a half, then somebody does, for longer than Microphone waits at most.</summary>
        static string Voice()
        {
            string path = Path.Combine(folder, "voice.m4a");
            using (MovieFile file = new MovieFile(path, null, null, 1, 96000))
            {
                float[] part = new float[4800];
                for (int at = 0; at < 20 * 48000; at += 4800)
                {
                    for (int i = 0; i < 4800; i++) part[i] = at < 2 * 48000 ? 0 : (float)Math.Sin((at + i) * 0.03) * 0.2f;
                    file.WriteSound(part, 0, 4800, at * 625L / 3, false);
                }
                file.Finish(20 * Second);
            }
            return path;
        }

        static void Microphone()
        {
            Console.WriteLine("Mikrofon");
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            RecordingSession s = null;
            long before = RecordingSession.SilentAfter;
            try
            {
                s = new RecordingSession(Guid.NewGuid(), new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Fps = 30, Replay = 6, MicrophoneId = "file:" + Voice() }, null, null);
                s.WaitForDevices(3000);
                s.Begin();
                List<string> said = new List<string>();
                RecordingStatus last = null;
                // A slow computer stands still now and then. By the clock alone nobody would have looked while something was said. So each step
                // begins when the one before it was seen, and lasts for a number of looks: 50 of them take a second or longer.
                int deaf = 0, heard = 0, muted = 0, open = 0;
                while (open < 25 && deaf < 50 && s.Clock.Length < 15 * Second)
                {
                    last = s.Poll();
                    // Until then it is half a minute. Nothing has to be said before the first look.
                    if (said.Count == 0) RecordingSession.SilentAfter = s.Clock.Length + Second / 2;
                    string now = last.Warning ?? "-";
                    if (last.IsUrgent) now += "!";
                    if (said.Count == 0 || said[said.Count - 1] != now) said.Add(now);
                    // The voice has come, and still nothing counts as heard: not for long.
                    if (!last.WasHeard) deaf += last.Peak > 0.1f ? 1 : 0;
                    else if (heard < 50) heard++;
                    else if (muted < 25) muted++;
                    else open++;
                    SoundCapture.AllMuted = heard == 50 && muted < 25;
                    Thread.Sleep(20);
                }
                string[] expected = { "-", Text.Get("Mikrofonundan henüz hiç ses gelmedi"), "-", Text.Get("Mikrofonun Windows'ta kapalı"), "-" };
                Check(said.SequenceEqual(expected), "önce sessiz, sonra konuşuyor, sonra susturuluyor: " + string.Join(" > ", said));
                Check(last.WasHeard && !last.IsMuted && !last.IsSilent, "sonunda her şey yolunda");
                RecordingStatus off = new RecordingStatus { Microphone = DeviceState.On, IsMuted = true };
                Check(off.IsUrgent && !new RecordingStatus { Microphone = DeviceState.On, IsMuted = true, WasHeard = true }.IsUrgent && !new RecordingStatus { Microphone = DeviceState.On, IsSilent = true }.IsUrgent,
                    "baştan beri kapalıysa sesle de söyleniyor; konuşurken kapatana ya da yalnızca susana değil");
            }
            finally
            {
                SoundCapture.AllMuted = false;
                RecordingSession.SilentAfter = before;
                if (s != null) s.Discard();
                window.End();
            }
        }

        /// <summary>Only asks: of the loudspeaker, because nobody opens a microphone for a test.</summary>
        static void Setting()
        {
            IMMDeviceEnumerator all = CoreAudio.Enumerator();
            IMMDevice device = null;
            object volume = null;
            try
            {
                if (all.GetDefaultAudioEndpoint(CoreAudio.Render, 0, out device) < 0)
                {
                    Console.WriteLine("  (bu bilgisayarda ses aygıtı yok: Windows'un ayarı sorulamadı)");
                    return;
                }
                int hr = device.Activate(typeof(IAudioEndpointVolume).GUID, 23, IntPtr.Zero, out volume), mute = -1;
                float level = -1;
                IAudioEndpointVolume v = volume as IAudioEndpointVolume;
                bool answers = hr >= 0 && v != null && v.GetMute(out mute) >= 0 && v.GetMasterVolumeLevelScalar(out level) >= 0;
                Check(answers && (mute == 0 || mute == 1) && level >= 0 && level <= 1, "Windows bir aygıtın kapalı olup olmadığını söylüyor");
            }
            finally
            {
                MF.Free(volume);
                MF.Free(device);
                MF.Free(all);
            }
        }

        // ------------------------------------------------------------------ The knock

        static void Knocks()
        {
            Console.WriteLine("Tıklar");
            float[] good = Chime.Samples(true), bad = Chime.Samples(false);
            foreach (float[] s in new[] { good, bad })
            {
                float loudest = 0, step = 0;
                for (int i = 0; i < s.Length; i++)
                {
                    loudest = Math.Max(loudest, Math.Abs(s[i]));
                    if (i >= 2) step = Math.Max(step, Math.Abs(s[i] - s[i - 2]));
                }
                Check(loudest > 0.05 && loudest < 0.2 && step < 0.06 && Math.Abs(s[0]) < 0.001 && Math.Abs(s[s.Length - 1]) < 0.001,
                    (s == good ? "sağlam: " : "sorun: ") + s.Length / 96 + " ms, en yüksek " + loudest.ToString("0.00") + ", çatlamadan başlıyor ve bitiyor");
            }
            Check(good.Length * 2 == bad.Length, "sorun iki kez tıklıyor");
            List<bool> heard = new List<bool>();
            Chime.Instead = heard.Add;
            Chime.Good();
            Chime.Bad();
            Chime.Instead = null;
            Check(heard.SequenceEqual(new[] { true, false }), "testlerde hiçbir şey çalmıyor");
        }
    }
}
