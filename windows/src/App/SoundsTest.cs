using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// The sound of each program by itself (ProgramSounds). The programs are made up: files that play as if somebody had made
    /// that sound, and two processes of our own that Windows is really asked for, playing a thirty-thousandth of the loudest
    /// sound, which nobody hears. What else this computer plays is not listened to.
    /// </summary>
    static class SoundsTest
    {
        const double Quiet = 3e-5;
        static int problems;
        static string folder;

        static void Check(bool condition, string what)
        {
            Console.WriteLine((condition ? "  tamam  " : "  HATA   ") + what);
            if (!condition) problems++;
        }

        public static int Run(string folder)
        {
            SoundsTest.folder = folder;
            Directory.CreateDirectory(folder);
            Written();
            Kept();
            Edited();
            CutOff();
            Recorded();
            Real();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ Made-up programs

        /// <summary>A file with a tone from one second to another, silent otherwise.</summary>
        static string Tone(string name, double pitch, double amplitude, double from, double to, double length)
        {
            string path = Path.Combine(folder, name);
            using (MovieFile file = new MovieFile(path, null, null, 2, 192000))
            {
                float[] part = new float[4800 * 2];
                for (int at = 0; at < length * 48000; at += 4800)
                {
                    for (int i = 0; i < 4800; i++)
                    {
                        double t = (at + i) / 48000.0;
                        part[i * 2] = part[i * 2 + 1] = (float)(t < from || t >= to ? 0 : Math.Sin(2 * Math.PI * pitch * t) * amplitude);
                    }
                    file.WriteSound(part, 0, 4800, at * 625L / 3, false);
                }
                file.Finish((long)(length * 1e7));
            }
            return path;
        }

        static List<ProgramSounds.Program> List(params string[] names)
        {
            List<ProgramSounds.Program> all = new List<ProgramSounds.Program>();
            foreach (string n in names) all.Add(new ProgramSounds.Program { Process = uint.Parse(n.Split('|')[0]), Key = n.Split('|')[1], Name = n.Split('|')[1] });
            return all;
        }

        static double Strength(string path, double pitch, double from, double length)
        {
            using (AudioReader r = AudioReader.Open(path))
            {
                if (r == null) return -1;
                float[] s = new float[(int)(length * 48000) * 2];
                r.Read((long)(from * 48000), s, 0, s.Length / 2);
                return MediaTest.Strength(s, pitch);
            }
        }

        static double LengthOf(string path)
        {
            using (AudioReader r = AudioReader.Open(path)) return r == null ? -1 : r.Duration;
        }

        static void Pretend(params string[] files)
        {
            ProgramSounds.Open = (process, receiver) => SoundCapture.Microphone("file:" + files[process - 1], 2, receiver);
        }

        static void Written()
        {
            Console.WriteLine("Kayıt sürerken");
            string place = Path.Combine(folder, "written");
            Directory.CreateDirectory(place);
            // The game from the beginning, music from the second second on, somebody who never says a word, and one that comes later.
            Pretend(Tone("a.m4a", 440, 0.2, 0, 9, 9), Tone("b.m4a", 880, 0.2, 2, 9, 9), Tone("c.m4a", 660, 0, 0, 1, 9), Tone("d.m4a", 1320, 0.2, 0, 9, 9));
            RecordingClock clock = new RecordingClock();
            List<ProgramSounds.Program> now = List("1|Oyun", "2|Müzik", "3|Sessiz");
            ProgramSounds sounds = new ProgramSounds(place, clock, null, () => now);
            Thread.Sleep(200);
            long start = RecordingClock.Now;
            clock.Start(start);
            Thread.Sleep(3000);
            now = List("1|Oyun", "2|Müzik", "3|Sessiz", "4|Sonradan");
            Thread.Sleep(1000);
            clock.Pause(RecordingClock.Now);
            Thread.Sleep(1000);
            clock.Resume(RecordingClock.Now);
            // The game ends, and the others go on.
            now = List("2|Müzik", "3|Sessiz", "4|Sonradan");
            Thread.Sleep(1600);
            bool isListed = ProgramSound.Load(place).Count == 3;
            clock.Stop(RecordingClock.Now);
            double length = clock.Position(long.MaxValue) / 1e7;
            Stopwatch watch = Stopwatch.StartNew();
            List<ProgramSound> made = sounds.Finish();
            Check(isListed, "kime ait oldukları kayıt sürerken de yazılı");
            Check(made.Count == 3 && made.Select(s => s.Name).OrderBy(n => n).SequenceEqual(new[] { "Müzik", "Oyun", "Sonradan" }), "ses çıkaran üç programın dosyası var, sessizinki yok: " + string.Join(", ", made.Select(s => s.Name + " " + s.Start.ToString("0.00"))) + "; kapanış " + watch.ElapsedMilliseconds + " ms");
            if (made.Count != 3) return;
            ProgramSound game = made.Find(s => s.Name == "Oyun"), music = made.Find(s => s.Name == "Müzik"), late = made.Find(s => s.Name == "Sonradan");
            Check(game.Start == 0 && music.Start > 1.4 && music.Start < 2.5 && late.Start > 2.9 && late.Start < 4.3, "her dosya programın ilk sesiyle başlıyor");
            foreach (ProgramSound s in made)
            {
                double l = LengthOf(Path.Combine(place, s.File));
                Check(Math.Abs(l + s.Start - length) < 0.06, s.Name + " kaydın sonunda bitiyor: " + (l + s.Start).ToString("0.00") + " / " + length.ToString("0.00"));
            }
            string path = Path.Combine(place, game.File);
            Check(Strength(path, 440, 1, 1) > 0.15 && Strength(path, 880, 2.2, 0.5) < 0.005, "oyunun dosyasında yalnızca oyun var");
            Check(Strength(path, 440, length - 0.5, 0.3) < 0.005, "kapanan oyunun yerinde sessizlik var");
            path = Path.Combine(place, music.File);
            Check(Strength(path, 880, 0.8, 0.5) > 0.15 && Strength(path, 440, 0.8, 0.5) < 0.005, "müziğin dosyasında yalnızca müzik var");
            ProgramSound.RemoveLeftovers(place);
            Check(Directory.GetFiles(place).Length == 3, "geriye yalnızca ses dosyaları kalıyor: " + Directory.GetFiles(place).Length);

            // One program alone is what the film has anyway.
            string single = Path.Combine(folder, "single");
            Directory.CreateDirectory(single);
            clock = new RecordingClock();
            sounds = new ProgramSounds(single, clock, null, () => List("1|Oyun"));
            clock.Start(RecordingClock.Now);
            Thread.Sleep(700);
            clock.Stop(RecordingClock.Now);
            made = sounds.Finish();
            ProgramSound.RemoveLeftovers(single);
            Check(made.Count == 0 && Directory.GetFiles(single).Length == 0, "tek program ses çıkardıysa ayrı dosya kalmıyor");

            // Windows does not want to: the recording must not notice.
            clock = new RecordingClock();
            ProgramSounds.Open = (process, receiver) => SoundCapture.Microphone("file:" + Path.Combine(folder, "yok.wav"), 2, receiver);
            sounds = new ProgramSounds(single, clock, null, () => List("1|Oyun", "2|Müzik"));
            clock.Start(RecordingClock.Now);
            Thread.Sleep(2300);
            clock.Stop(RecordingClock.Now);
            Check(sounds.Finish().Count == 0, "Windows izin vermeyince kayıt sessizce onsuz sürüyor");
        }

        static void Kept()
        {
            Console.WriteLine("Son saniyeler");
            string place = Path.Combine(folder, "clip");
            Directory.CreateDirectory(place);
            Pretend(Tone("e.m4a", 440, 0.2, 0, 12, 12), Tone("f.m4a", 880, 0.2, 0, 1, 12), Tone("g.m4a", 1320, 0.2, 4.5, 12, 12));
            RecordingClock clock = new RecordingClock();
            using (ProgramSounds sounds = new ProgramSounds(null, clock, new Keeping { Length = 3 * RecordingClock.Second }, () => List("1|Oyun", "2|Baştaki", "3|Sondaki")))
            {
                clock.Start(RecordingClock.Now);
                Thread.Sleep(6000);
                long until = clock.Position(RecordingClock.Now), from = (until - 3 * RecordingClock.Second) * 3 / 625 / 1024 * 1024 * 625 / 3;
                sounds.Hold();
                List<ProgramSound> made = sounds.Save(place, from, until);
                sounds.LetGo();
                Check(made.Count == 2 && made[0].Name == "Oyun" && made[1].Name == "Sondaki", "klipte yalnızca o sırada duyulanlar var: " + string.Join(", ", made.Select(s => s.Name + " " + s.Start.ToString("0.00"))));
                if (made.Count != 2) return;
                double began = 4.5 - from / 1e7;
                Check(made[0].Start < 0.03 && Math.Abs(made[1].Start - began) < 0.15, "yerleri doğru, beklenen " + began.ToString("0.00"));
                Check(Strength(Path.Combine(place, made[0].File), 440, 0.5, 2) > 0.15 && Strength(Path.Combine(place, made[1].File), 1320, 0.3, 0.8) > 0.15, "ikisinin de sesi klipte");
                Check(Math.Abs(LengthOf(Path.Combine(place, made[0].File)) + made[0].Start - (until - from) / 1e7) < 0.06, "klip kadar uzun");
            }
        }

        // ------------------------------------------------------------------ Editing

        static float[] Mix(AudioMix mix, double from, double length)
        {
            float[] all = new float[(int)(length * 100) * 480 * 2], part = new float[960];
            mix.Seek((long)(from * 48000));
            for (int at = 0; at < all.Length; at += part.Length)
            {
                mix.Read(part, 480);
                Array.Copy(part, 0, all, at, part.Length);
            }
            return all;
        }

        static void Heard(AudioMix mix, double from, string what, params double[] expected)
        {
            double[] pitches = { 550, 440, 880 };
            float[] sound = Mix(mix, from, 0.8);
            double[] found = pitches.Select(p => MediaTest.Strength(sound, p)).ToArray();
            bool fine = true;
            for (int i = 0; i < 3; i++) fine &= Math.Abs(found[i] - expected[i]) < 0.015;
            Check(fine, what + ": film " + found[0].ToString("0.000") + ", oyun " + found[1].ToString("0.000") + ", müzik " + found[2].ToString("0.000"));
        }

        static void Edited()
        {
            Console.WriteLine("Düzenlerken");
            // The film has a tone of its own here, so that one can tell what is heard.
            Tone("screen.m4a", 550, 0.2, 0, 6, 6);
            Tone("sound-1.m4a", 440, 0.2, 0, 6, 6);
            Tone("sound-2.m4a", 880, 0.2, 0, 4, 4);
            Project p = Project.New("Sesler", 6, new ScreenSource { File = "screen.m4a", PixelWidth = 64, PixelHeight = 64 }, null);
            p.Sounds.Add(new ProgramSound { File = "sound-1.m4a", Name = "Oyun" });
            p.Sounds.Add(new ProgramSound { File = "sound-2.m4a", Name = "Müzik", Start = 2 });
            using (AudioMix mix = new AudioMix(p, folder))
            {
                Heard(mix, 3, "hiçbiri değişmeden", 0.2, 0, 0);
                p.Sounds[1].Muted = true;
                mix.SetVolumes(p);
                Heard(mix, 3, "müzik kapalıyken", 0, 0.2, 0);
                p.Sounds[1].Muted = false;
                p.Sounds[1].Volume = 0.5;
                mix.SetVolumes(p);
                Heard(mix, 3, "müzik yarıdayken", 0, 0.2, 0.1);
                Heard(mix, 1, "müzik daha başlamamışken", 0, 0.2, 0);
                p.Audio.SystemVolume = 0.5;
                mix.SetVolumes(p);
                Heard(mix, 3, "bilgisayar sesi de yarıdayken", 0, 0.1, 0.05);
                p.Audio.SystemMuted = true;
                mix.SetVolumes(p);
                Heard(mix, 3, "bilgisayar sesi kapalıyken", 0, 0, 0);
                p.Audio = new AudioSettings();
                p.Sounds[1].Volume = 1;
                mix.SetVolumes(p);
                Heard(mix, 3, "hepsi eski yerinde", 0.2, 0, 0);
            }
            p.Sounds[0].Muted = true;
            p.Clips.Clear();
            p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = 1 });
            p.Clips.Add(new Clip { SourceStart = 2.5, SourceEnd = 5.5, Speed = 2 });
            using (AudioMix mix = new AudioMix(p, folder))
            {
                Heard(mix, 0.1, "kesikte, ilk parça", 0, 0, 0);
                Heard(mix, 1.2, "kesikte, iki kat hızlı ikinci parça", 0, 0, 0.2);
            }
            // While it plays.
            p = Json.Copy(p);
            p.Sounds[0].Muted = false;
            p.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 6 } };
            using (AudioMix mix = new AudioMix(p, folder))
            {
                float[] part = new float[960];
                mix.Seek(3 * 48000);
                for (int i = 0; i < 20; i++) mix.Read(part, 480);
                p.Sounds[0].Muted = true;
                mix.SetVolumes(p);
                float[] sound = new float[96000];
                for (int i = 0; i < 100; i++)
                {
                    mix.Read(part, 480);
                    Array.Copy(part, 0, sound, i * 960, 960);
                }
                double after = MediaTest.Strength(sound.Skip(9600).ToArray(), 880), jump = 0;
                for (int i = 2; i < sound.Length; i++) jump = Math.Max(jump, Math.Abs(sound[i] - sound[i - 2]));
                Check(after > 0.18 && jump < 0.06, "çalarken değişince tıklama yok: müzik " + after.ToString("0.000") + ", en büyük adım " + jump.ToString("0.000"));
            }
            foreach (string gone in new[] { "sound-1.m4a", "sound-2.m4a" }) File.Delete(Path.Combine(folder, gone));
            using (AudioMix mix = new AudioMix(p, folder)) Heard(mix, 3, "dosyaları kaybolunca filmin sesi", 0.2, 0, 0);

            Project read = Project.FromText(p.ToText());
            Check(read.Sounds.Count == 2 && read.Sounds[0].Muted && read.Sounds[1].Start == 2 && read.HasOwnMix, "projede saklanıyor");
            p.Sounds[0].File = "..\\baska\\gizli.m4a";
            for (int i = 0; i < 30; i++) p.Sounds.Add(new ProgramSound { File = "x" + i + ".m4a" });
            read = Project.FromText(p.ToText());
            Check(read.Sounds.Count == ProgramSound.Most && read.Sounds[0].File == "sound-2.m4a", "klasörün dışını gösteren ad ve fazlası atılıyor");
        }

        // ------------------------------------------------------------------ Cut off

        static void CutOff()
        {
            Console.WriteLine("Yarım kalan kayıt");
            string place = Path.Combine(folder, "7F3A1C52-0000-4000-8000-0000000000A1.kadraj");
            Directory.CreateDirectory(place);
            using (Gpu gpu = new Gpu())
                SampleTools.WriteFilm(gpu, Path.Combine(place, RecordingFolder.ScreenFile), 320, 180, 2, n => MediaTest.Picture(n, 320, 180), t => 0.1 * Math.Sin(t * 3000));
            Pretend(Tone("h.m4a", 440, 0.2, 0, 6, 6), Tone("i.m4a", 880, 0.2, 0.5, 6, 6));
            RecordingClock clock = new RecordingClock();
            ProgramSounds sounds = new ProgramSounds(place, clock, null, () => List("1|Oyun", "2|Müzik"));
            clock.Start(RecordingClock.Now);
            Thread.Sleep(3500);
            sounds.Dispose();
            Project p = RecordingRebuilder.Rebuild(place, Guid.NewGuid(), null, null);
            RecordingFolder.RemoveLeftovers(place);
            Check(p.Sounds.Count == 2 && p.Sounds.All(s => LengthOf(Path.Combine(place, s.File)) > 0.8), "sesler de kurtuluyor: " + string.Join(", ", p.Sounds.Select(s => s.Name + " " + LengthOf(Path.Combine(place, s.File)).ToString("0.0") + " sn")));
            Check(!Directory.GetFiles(place).Any(f => f.EndsWith(".index") || f.EndsWith("sounds.json")), "kurtarınca geçici dosya kalmıyor");
        }

        // ------------------------------------------------------------------ A whole recording

        /// <summary>The session with everything else in it. The sound of this computer itself is left alone.</summary>
        static void Recorded()
        {
            Console.WriteLine("Bütün bir kayıt");
            ProjectStore store = new ProjectStore(Path.Combine(folder, "library"));
            string game = Tone("j.m4a", 440, 0.2, 0, 20, 20), music = Tone("k.m4a", 880, 0.2, 0, 20, 20);
            Pretend(game, music);
            RecordingSession.Listened = () => List("1|Oyun", "2|Müzik");
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            try
            {
                RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, SeparateSounds = true, Fps = 30 };
                Guid id = Guid.NewGuid();
                RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), null);
                s.WaitForDevices(3000);
                s.Begin();
                Wait(s, 2.5);
                RecordingResult r = s.Finish();
                Exception problem = r.Project == null ? null : store.Save(r.Project);
                s.Close(r.Project != null && problem == null);
                Check(r.Project != null && problem == null && r.Project.Sounds.Count == 2, "kaydın projesinde iki program var " + r.Reason + problem);
                if (r.Project == null) return;
                string place = store.FolderOf(r.Project);
                Check(r.Project.Sounds.All(x => Math.Abs(LengthOf(Path.Combine(place, x.File)) + x.Start - r.Project.Duration) < 0.1), "ikisi de kayıt kadar uzun: " + r.Project.Duration.ToString("0.00"));
                Check(!File.Exists(Path.Combine(place, "sounds.json")) && Directory.GetFiles(place, "*.index").Length == 0, "geçici dosya kalmadı");

                o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, SeparateSounds = true, Fps = 30, Replay = 3 };
                s = new RecordingSession(Guid.NewGuid(), o, null, null);
                s.WaitForDevices(3000);
                s.Begin();
                Wait(s, 5);
                id = Guid.NewGuid();
                s.Hold();
                RecordingClip clip = s.SaveLast(id, store.MakeFolder(id), s.Clock.Position(RecordingClock.Now), Timestamp.Now);
                s.LetGo();
                problem = store.Save(clip.Project);
                clip.Close(problem == null);
                s.Discard();
                place = store.FolderOf(clip.Project);
                Check(problem == null && clip.Project.Sounds.Count == 2 && clip.Project.Sounds.All(x => Math.Abs(LengthOf(Path.Combine(place, x.File)) + x.Start - clip.Project.Duration) < 0.1),
                    "son saniyelerin klibinde de iki program var: " + clip.Project.Duration.ToString("0.00") + " sn");

                // Thrown away: nothing may stay behind.
                int before = store.Folders().Count;
                id = Guid.NewGuid();
                s = new RecordingSession(id, new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, SeparateSounds = true, Fps = 30 }, store.MakeFolder(id), null);
                s.WaitForDevices(3000);
                s.Begin();
                Wait(s, 1);
                s.Discard();
                Check(store.Folders().Count == before, "vazgeçilen kayıttan bir şey kalmıyor");
            }
            finally
            {
                RecordingSession.Listened = null;
                window.End();
            }
        }

        static void Wait(RecordingSession s, double until)
        {
            while (s.Clock.Length < until * RecordingClock.Second)
            {
                s.Poll();
                Thread.Sleep(50);
            }
        }

        // ------------------------------------------------------------------ Windows itself

        /// <summary>Another process that plays a tone nobody hears, and says when its beginning reached the device.</summary>
        public static int Play(double pitch, double silent)
        {
            long at = 0, first = (long)(silent * 48000);
            using (SoundOutput output = new SoundOutput(delegate(float[] buffer, int frames)
            {
                for (int i = 0; i < frames; i++, at++) buffer[i * 2] = buffer[i * 2 + 1] = (float)(at < first ? 0 : Math.Sin(2 * Math.PI * pitch * (at - first) / 48000) * Quiet);
            }))
            {
                if (!output.WaitUntilOpen(5000)) return 3;
                // Somebody may be on the phone while this runs.
                uint own = (uint)Process.GetCurrentProcess().Id;
                CoreAudio.ForSessions((process, session) => { if (process == own) Console.Error.WriteLine("kısma istenmiyor: " + session.SetDuckingPreference(1)); });
                double heard;
                while ((heard = output.Heard) < 0.2) Thread.Sleep(5);
                Console.WriteLine((RecordingClock.Now + (long)((silent - output.Heard) * 1e7)).ToString(CultureInfo.InvariantCulture));
                Thread.Sleep(15000);
            }
            return 0;
        }

        static Process Start(double pitch, double silent)
        {
            return Process.Start(new ProcessStartInfo(typeof(SoundsTest).Assembly.Location, "--sounds-play " + pitch.ToString(CultureInfo.InvariantCulture) + " " + silent.ToString(CultureInfo.InvariantCulture))
            {
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            });
        }

        static void Real()
        {
            Console.WriteLine("Windows'un verdiği sesler");
            Process game = Start(440, 1.5), music = Start(880, 1.5);
            try
            {
                string a = game.StandardOutput.ReadLine(), b = music.StandardOutput.ReadLine();
                if (a == null || b == null)
                {
                    Console.WriteLine("  Bu bilgisayarda ses çalan bir aygıt yok");
                    return;
                }
                List<uint> playing = CoreAudio.PlayingProcesses();
                Check(playing.Contains((uint)game.Id) && playing.Contains((uint)music.Id), "çalan süreçler bulunuyor (toplam " + playing.Count + ")");
                List<float> heard = new List<float>();
                long began = 0;
                TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
                using (SoundCapture c = SoundCapture.OfProgram((uint)game.Id, delegate(float[] s, int frames, long time, bool jumped)
                {
                    lock (heard)
                    {
                        if (began == 0) began = time;
                        for (int i = 0; i < frames * 2; i++) heard.Add(s[i]);
                    }
                }))
                {
                    if (!c.WaitUntilOpen(5000))
                    {
                        // Windows 10 before version 2004, or a computer that does not have it.
                        Console.WriteLine("  Bu Windows programları ayrı ayrı vermiyor: 0x" + c.Failure.ToString("X8"));
                        return;
                    }
                    Thread.Sleep(3500);
                }
                cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu;
                float[] all = heard.ToArray();
                int first = Array.FindIndex(all, v => Math.Abs(v) > Quiet / 20) / 2;
                float[] end = all.Skip(all.Length - 96000).ToArray();
                double own = MediaTest.Strength(end, 440), other = MediaTest.Strength(end, 880);
                Check(own > Quiet * 0.8 && own < Quiet * 1.2 && other < own / 50, "yalnızca o program geliyor, olduğu kadar yüksek: " + (own / Quiet).ToString("0.000") + ", öteki " + (other / Quiet).ToString("0.000") + "; " + all.Length / 96000.0 + " sn, işlemci " + (int)cpu.TotalMilliseconds + " ms");
                double late = (began + first * 625L / 3 - long.Parse(a, CultureInfo.InvariantCulture)) / 1e4;
                Console.WriteLine("  Sesin damgası duyulduğu andan " + late.ToString("0.0") + " ms farklı (ilk parça " + first + ")");
                Check(Math.Abs(late) < 60, "zamanı doğru");

                string place = Path.Combine(folder, "real");
                Directory.CreateDirectory(place);
                ProgramSounds.Open = SoundCapture.OfProgram;
                ProgramSounds.Gain = (float)(0.1 / own);
                RecordingClock clock = new RecordingClock();
                ProgramSounds sounds = new ProgramSounds(place, clock, null, () => List(game.Id + "|Oyun", music.Id + "|Müzik"));
                Thread.Sleep(300);
                clock.Start(RecordingClock.Now);
                Thread.Sleep(2000);
                clock.Stop(RecordingClock.Now);
                List<ProgramSound> made = sounds.Finish();
                Check(made.Count == 2 && Strength(Path.Combine(place, made.Find(s => s.Name == "Oyun").File), 440, 0.5, 1) > 0.07 && Strength(Path.Combine(place, made.Find(s => s.Name == "Müzik").File), 880, 0.5, 1) > 0.07
                    && Strength(Path.Combine(place, made.Find(s => s.Name == "Müzik").File), 440, 0.5, 1) < 0.003, "ikisi ayrı dosyalarda");

                // What that costs while somebody plays: eight programs, all of them heard and written.
                place = Path.Combine(folder, "eight");
                Directory.CreateDirectory(place);
                clock = new RecordingClock();
                uint[] both = { (uint)game.Id, (uint)music.Id };
                ProgramSounds.Open = (process, receiver) => SoundCapture.OfProgram(both[process % 2], receiver);
                sounds = new ProgramSounds(place, clock, null, () => List("1|a", "2|b", "3|c", "4|d", "5|e", "6|f", "7|g", "8|h"));
                clock.Start(RecordingClock.Now);
                Thread.Sleep(1000);
                cpu = Process.GetCurrentProcess().TotalProcessorTime;
                Thread.Sleep(3000);
                cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu;
                clock.Stop(RecordingClock.Now);
                made = sounds.Finish();
                Check(made.Count == 8 && (cpu.TotalMilliseconds < 600 || ShotTest.IsOnGitHub), "sekiz program birden: bir çekirdeğin %" + (cpu.TotalMilliseconds / 30).ToString("0.0") + "'i");
            }
            finally
            {
                ProgramSounds.Gain = 1;
                ProgramSounds.Open = SoundCapture.OfProgram;
                foreach (Process p in new[] { game, music })
                {
                    if (!p.HasExited) p.Kill();
                    p.Dispose();
                }
            }
        }
    }
}
