using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>
    /// --reaction-test: made-up voices of every kind, and what must not be taken for a shout. --reactions: the same rule for
    /// a recording that there is. Nothing is seen or heard of either.
    /// </summary>
    static class ReactionTest
    {
        const int Rate = 48000, Block = 480;
        const long Second = RecordingClock.Second;

        // ------------------------------------------------------------------ A recording

        public static int Listen(string folder, double kept)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            Project p = Project.FromText(File.ReadAllText(Path.Combine(folder, "project.json")));
            using (AudioReader voice = AudioReader.Open(Path.Combine(folder, RecordingFolder.CameraFile)))
            using (AudioReader computer = AudioReader.Open(Path.Combine(folder, RecordingFolder.ScreenFile)))
            {
                if (voice == null) throw new InvalidDataException("mikrofon sesi yok");
                ReactionListener listener = new ReactionListener(kept, new VoiceLevel());
                int found = 0;
                listener.Reacted += delegate(Reaction r)
                {
                    found++;
                    Console.WriteLine(string.Format(c, "  TEPKİ {0:0.0} sn, klip {1:0.0} sn'de biter, her zamankinden {2:0.0} dB yüksek", r.From / (double)Second, r.Until / (double)Second, r.Above));
                };
                float[] samples = new float[Block * 2];
                Stopwatch clock = Stopwatch.StartNew();
                long frames = (long)(p.Duration * Rate);
                for (long at = 0; at + Block <= frames; at += Block)
                {
                    long position = at * Second / Rate;
                    if (computer != null)
                    {
                        computer.Read(at, samples, 0, Block);
                        listener.HearComputer(samples, Block, 2, position);
                    }
                    voice.Read(at, samples, 0, Block);
                    listener.HearMicrophone(samples, Block, 2, position);
                    if (at % (Rate * 15) != 0 || at == 0) continue;
                    ReactionRules rules = listener.Rules;
                    VoiceLevel v = listener.Voice;
                    Console.WriteLine(string.Format(c, "  {0,4:0} sn: ortam {1:0} dB, ses {2:0} / {3:0} dB ({4:0} sn duyuldu), sınır {5:0} dB, hoparlör {6}", at / (double)Rate, rules.Floor, v.Usual, v.Loud, v.Heard,
                        rules.Limit, rules.Echo.HasValue ? rules.Echo.Value.ToString("0", c) + " dB" : "?"));
                }
                Console.WriteLine(string.Format(c, "{0:0} sn'de {1} tepki; dinlemek {2:0.0} sn sürdü", p.Duration, found, clock.Elapsed.TotalSeconds));
            }
            return 0;
        }

        // ------------------------------------------------------------------ Made-up voices

        /// <summary>A microphone and a computer whose sounds are put together from parts, and what is heard in them.</summary>
        sealed class Scene
        {
            /// <summary>One wave of a voice: the higher tones are strong, as they are where voices are heard.</summary>
            static readonly float[] Wave = MakeWave();
            readonly Random random;
            uint noise;
            readonly List<float> voice = new List<float>(), computer = new List<float>();
            public readonly List<Reaction> Found = new List<Reaction>();
            /// <summary>When the user makes a clip themselves (seconds)</summary>
            public double Press = -1;
            public double Kept = 30;
            public VoiceLevel Known;
            /// <summary>How loud this voice usually is (dB), and the noise of the room.</summary>
            public double Usual = -33, Room = -72;
            /// <summary>What comes back from loudspeakers (dB, 60 ms later); null = headphones</summary>
            public double? Echo;
            public VoiceLevel Learned;

            /// <summary>The moment that a test is about (seconds).</summary>
            public double Moment;

            public Scene(int seed)
            {
                random = new Random(seed);
                noise = (uint)seed;
            }

            static float[] MakeWave()
            {
                float[] wave = new float[4096];
                for (int i = 0; i < wave.Length; i++)
                    for (int k = 1; k <= 12; k++) wave[i] += (float)(Math.Sin(2 * Math.PI * k * i / wave.Length) / Math.Sqrt(k) * (k < 3 ? 0.6 : 1) * 0.9);
                return wave;
            }

            /// <summary>-1 ... 1, much faster than Random.</summary>
            float Noise()
            {
                noise = noise * 1664525 + 1013904223;
                return (int)noise / 2147483648f;
            }

            /// <summary>What comes next is what the test is about.</summary>
            public Scene Now()
            {
                Moment = Length;
                return this;
            }

            public double Length { get { return voice.Count / (double)Rate; } }

            double Normal()
            {
                double sum = 0;
                for (int i = 0; i < 12; i++) sum += random.NextDouble();
                return sum - 6;
            }

            static double Gain(double decibels)
            {
                return Math.Pow(10, decibels / 20);
            }

            /// <summary>A buzz as vocal cords make it, with a little noise: loud where voices are.</summary>
            void Buzz(double seconds, double level, double pitch)
            {
                int count = (int)(seconds * Rate), edge = Rate / 100;
                double gain = Gain(level) * 1.5, phase = random.NextDouble();
                for (int i = 0; i < count; i++)
                {
                    phase += pitch / Rate;
                    if (phase >= 1) phase--;
                    double x = Wave[(int)(phase * Wave.Length)] + Noise() * 0.3;
                    double fade = Math.Min(1, Math.Min(i, count - 1 - i) / (double)edge);
                    voice.Add((float)Math.Max(-1, Math.Min(1, x * gain * fade)));
                }
            }

            public Scene Silence(double seconds)
            {
                for (int i = (int)(seconds * Rate); i > 0; i--) voice.Add(0);
                return this;
            }

            /// <summary>Sentences with pauses between them, as somebody speaks who plays.</summary>
            public Scene Speak(double seconds, double louder = 0)
            {
                double end = Length + seconds;
                while (Length < end)
                {
                    double sentence = Length + 1 + 3 * random.NextDouble(), pitch = 110 + 30 * random.NextDouble();
                    while (Length < sentence)
                    {
                        Buzz(0.09 + 0.13 * random.NextDouble(), Usual + louder + 5 * Normal(), pitch * (0.9 + 0.2 * random.NextDouble()));
                        Silence(0.02 + 0.05 * random.NextDouble());
                    }
                    Silence(0.3 + 2.5 * random.NextDouble());
                }
                return this;
            }

            public Scene Shout(double seconds, double louder)
            {
                for (double end = Length + seconds; Length < end; ) Buzz(Math.Min(0.3, end - Length + 0.001), Usual + louder + 2 * Normal(), 260);
                return this;
            }

            public Scene Laugh(double seconds, double louder)
            {
                for (double end = Length + seconds; Length < end; )
                {
                    Buzz(0.1, Usual + louder + 2 * Normal(), 300);
                    Silence(0.09);
                }
                return this;
            }

            /// <summary>Keys that are pressed all the time, on what there already is.</summary>
            public Scene Type(double from, double seconds, double level)
            {
                double gain = Gain(level);
                for (double at = from; at < from + seconds - 0.1; at += 0.06 + 0.25 * random.NextDouble())
                    for (int i = 0; i < Rate / 100; i++) voice[(int)(at * Rate) + i] += (float)(Noise() * gain * Math.Exp(-i / (Rate * 0.003)));
                return this;
            }

            /// <summary>Somebody turns the microphone up or down.</summary>
            public Scene Turn(double decibels)
            {
                Usual += decibels;
                return this;
            }

            /// <summary>Short and very loud, on what there already is.</summary>
            public Scene Bang(double at)
            {
                for (int i = 0; i < Rate * 6 / 100; i++)
                {
                    int k = (int)(at * Rate) + i;
                    double x = Noise() * Math.Exp(-i / (Rate * 0.015));
                    voice[k] = (float)Math.Max(-1, Math.Min(1, voice[k] + x));
                }
                return this;
            }

            /// <summary>The computer plays noise, as music or a fight does.</summary>
            public Scene Play(double from, double seconds, double level)
            {
                int start = (int)(from * Rate), count = (int)(seconds * Rate);
                while (computer.Count < start + count) computer.Add(0);
                double gain = Gain(level) * Math.Sqrt(3) * 2.4, last = 0;       // most of the noise is above the voices
                for (int i = 0; i < count; i++)
                {
                    last += 0.4 * (Noise() * gain - last);
                    computer[start + i] = (float)Math.Max(-1, Math.Min(1, computer[start + i] + last));
                }
                return this;
            }

            /// <summary>The voice alone, as a WAV file.</summary>
            public void Save(string path)
            {
                using (BinaryWriter w = new BinaryWriter(File.Create(path)))
                {
                    int size = voice.Count * 2;
                    w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    w.Write(36 + size);
                    w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                    w.Write(16);
                    w.Write((short)1);              // whole numbers
                    w.Write((short)1);              // one channel
                    w.Write(Rate);
                    w.Write(Rate * 2);
                    w.Write((short)2);
                    w.Write((short)16);
                    w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    w.Write(size);
                    foreach (float x in voice) w.Write((short)Math.Round(x * 32767));
                }
            }

            /// <summary>Hears all of it, in blocks as they come from Windows.</summary>
            public Scene Hear()
            {
                Found.Clear();
                ReactionListener listener = new ReactionListener(Kept, Known);
                listener.Reacted += Found.Add;
                float[] own = new float[Block], other = new float[Block * 2];
                double room = Gain(Room) * Math.Sqrt(3) * 2.4;
                int delay = Rate * 6 / 100;
                double back = Echo.HasValue ? Gain(Echo.Value) : 0;
                for (int at = 0; at + Block <= voice.Count; at += Block)
                {
                    long position = at * Second / Rate;
                    if (Press >= 0 && at >= Press * Rate)
                    {
                        listener.Take(position);
                        Press = -1;
                    }
                    bool isPlaying = false;
                    for (int i = 0; i < Block; i++)
                    {
                        float x = at + i < computer.Count ? computer[at + i] : 0;
                        isPlaying |= x != 0;
                        other[2 * i] = other[2 * i + 1] = x;
                        int k = at + i - delay;
                        double echo = k >= 0 && k < computer.Count ? computer[k] * back : 0;
                        own[i] = (float)Math.Max(-1, Math.Min(1, voice[at + i] + echo + (Room > -100 ? Noise() * room : 0)));
                    }
                    // Windows sends nothing at all while nothing plays.
                    if (isPlaying) listener.HearComputer(other, Block, 2, position);
                    listener.HearMicrophone(own, Block, 1, position);
                }
                Learned = listener.Voice;
                return this;
            }
        }

        /// <summary>For other tests: somebody speaks for a while, shouts, and is silent. Tells when the shout begins and ends (seconds).</summary>
        public static void WriteVoice(string path, out double from, out double until)
        {
            Scene s = new Scene(21).Speak(24).Now().Shout(1.2, 17);
            from = s.Moment;
            until = s.Length;
            s.Save(path);
        }

        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static string Say(List<Reaction> found)
        {
            return found.Count == 0 ? "tepki yok"
                : string.Join(", ", found.ConvertAll(r => string.Format(CultureInfo.InvariantCulture, "{0:0.0}-{1:0.0} sn (+{2:0} dB)", r.From / (double)Second, r.Until / (double)Second, r.Above)));
        }

        /// <summary>One reaction that begins here, and a clip that ends a little after it.</summary>
        static bool IsOne(List<Reaction> found, double from, double end)
        {
            return found.Count == 1 && Math.Abs(found[0].From / (double)Second - from) < 0.2 && Math.Abs(found[0].Until / (double)Second - end - 3) < 0.4;
        }

        static bool IsOne(Scene s, double seconds)
        {
            return IsOne(s.Found, s.Moment, s.Moment + seconds);
        }

        /// <summary>Nobody can tell at once that it was the microphone and not the voice. But after a little while the next shout is found.</summary>
        static void CheckTurned(Task<Scene>[] scenes, string what)
        {
            int wrong = 0, most = 0, found = 0;
            foreach (Task<Scene> t in scenes)
            {
                List<Reaction> all = t.Result.Found, before = all.FindAll(r => r.From / (double)Second < t.Result.Moment - 0.3);
                wrong += before.Count;
                most = Math.Max(most, before.Count);
                if (IsOne(all.GetRange(before.Count, all.Count - before.Count), t.Result.Moment, t.Result.Moment + 1)) found++;
            }
            Check(most <= 2 && found >= scenes.Length - 1, what + ": " + scenes.Length + " sesten " + found + " tanesinde sonraki bağırış bulundu; yanlış klip " + wrong + ", bir seste en çok " + most);
        }

        static string At(Scene s)
        {
            return " " + s.Moment.ToString("0.0", CultureInfo.InvariantCulture) + " sn'de: " + Say(s.Found);
        }

        /// <summary>A game with a fight every nine seconds, and music under it.</summary>
        static Scene Fight(Scene s, double seconds)
        {
            s.Play(0, seconds, -34);
            for (double at = 30; at < seconds - 10; at += 9) s.Play(at, 1.5, -10);
            return s;
        }

        public static int Run()
        {
            Stopwatch clock = Stopwatch.StartNew();
            problems = 0;
            double[] voices = { -52, -33, -18 }, lengths = { 15, 30, 60, 120 };
            VoiceLevel usual = new VoiceLevel { Usual = -33, Loud = -28, Heard = 100 }, quiet = new VoiceLevel { Usual = -45, Loud = -40, Heard = 100 };
            double[] seeds = { 1, 2, 3, 4, 5, 6, 7, 8 };
            // All of them at the same time: that is what takes long.
            Func<Func<Scene>, Task<Scene>> soon = delegate(Func<Scene> make) { return Task.Run(make); };
            Task<Scene>[] speaking = Array.ConvertAll(voices, v => soon(() => new Scene(5) { Usual = v, Room = v - 35 }.Speak(300).Hear()));
            Task<Scene>[] chatting = Array.ConvertAll(seeds, n => soon(() => new Scene((int)n + 80) { Usual = n > 4 ? -18 : -33 }.Speak(600).Hear()));
            Task<Scene>[] shouting = Array.ConvertAll(voices, v => soon(() => new Scene(6) { Usual = v, Room = v - 35 }.Speak(60).Now().Shout(0.9, 17).Silence(5).Hear()));
            Task<Scene>[] calling = Array.ConvertAll(seeds, n => soon(() => new Scene((int)n + 30).Speak(60).Now().Shout(0.8, 13).Silence(5).Hear()));
            Task<Scene> laughing = soon(() => new Scene(7).Speak(60).Now().Laugh(2.5, 14).Silence(5).Hear());
            Task<Scene> banging = soon(() => new Scene(8).Speak(60).Silence(10).Bang(61.5).Bang(62).Bang(62.6).Bang(64).Bang(65).Hear());
            Task<Scene> beginning = soon(() => new Scene(9) { Usual = -20 }.Silence(3).Speak(60).Hear());
            Task<Scene> muted = soon(() => new Scene(10) { Room = -120 }.Silence(200).Speak(60).Hear());
            Task<Scene> speakers = soon(() => Fight(new Scene(11) { Echo = -10 }.Speak(150), 150).Hear());
            Task<Scene> over = soon(delegate
            {
                Scene s = Fight(new Scene(11) { Echo = -10 }.Speak(150).Now().Shout(1, 24).Silence(5), 156);
                return s.Play(s.Moment - 0.2, 1.5, -10).Hear();
            });
            Task<Scene> phones = soon(() => new Scene(12).Speak(60).Now().Shout(1, 17).Silence(5).Play(0, 67, -12).Hear());
            Task<Scene> known = soon(() => new Scene(13) { Known = usual }.Silence(20).Now().Shout(1, 17).Silence(5).Hear());
            Task<Scene>[] louder = Array.ConvertAll(seeds, n => soon(() => new Scene((int)n + 50) { Usual = -20, Known = quiet }.Silence(12).Speak(120).Now().Shout(1, 17).Silence(5).Hear()));
            Task<Scene>[] up = Array.ConvertAll(seeds, n => soon(() => new Scene((int)n + 60).Speak(180).Turn(15).Speak(120).Now().Shout(1, 15).Silence(5).Hear()));
            Task<Scene>[] down = Array.ConvertAll(seeds, n => soon(() => new Scene((int)n + 70) { Usual = -25 }.Speak(120).Turn(-20).Speak(600).Now().Shout(1, 17).Silence(5).Hear()));
            Task<Scene> typing = soon(() => new Scene(19) { Room = -65 }.Silence(240).Speak(60).Type(0, 299, -12).Hear());
            Task<Scene> silent = soon(delegate
            {
                Scene s = new Scene(20) { Known = usual };
                for (int i = 0; i < 12; i++) s.Silence(100).Shout(1.5, 20);
                return s.Silence(5).Hear();
            });
            Task<Scene>[] twice = Array.ConvertAll(lengths, kept => soon(() => new Scene(15) { Kept = kept }.Speak(130).Shout(1, 17).Silence(5).Now().Shout(1, 17).Silence(70).Hear()));
            // The user is as fast as Kadraj: before it is certain that this is a shout, after it, and long before.
            Task<Scene>[] pressing = Array.ConvertAll(new[] { 0.1, 3, -2 }, later => soon(delegate
            {
                Scene s = new Scene(16).Speak(60).Now().Shout(1.5, 17).Silence(20);
                s.Press = s.Moment + later;
                return s.Hear();
            }));
            Task<Scene> endless = soon(() => new Scene(17).Speak(90).Shout(40, 17).Silence(20).Hear());
            Task<Scene> angry = soon(delegate
            {
                Scene s = new Scene(18).Speak(60);
                for (int i = 0; i < 60; i++) s.Shout(1, 17).Speak(8);
                return s.Hear();
            });

            Console.WriteLine("Yalnızca konuşma");
            foreach (Task<Scene> t in speaking)
            {
                Scene s = t.Result;
                Check(s.Found.Count == 0, s.Usual + " dB'lik ses, 5 dk: " + Say(s.Found));
                Check(Math.Abs(s.Learned.Usual - s.Usual) < 3 && s.Learned.Loud > s.Learned.Usual + 2 && s.Learned.Loud < s.Learned.Usual + 9 && s.Learned.Heard > 60,
                    string.Format(CultureInfo.InvariantCulture, "öğrenilen ses {0:0} / {1:0} dB, {2:0} sn duyuldu", s.Learned.Usual, s.Learned.Loud, s.Learned.Heard));
            }

            int wrong = 0;
            foreach (Task<Scene> t in chatting) wrong += t.Result.Found.Count;
            Check(wrong <= 2, chatting.Length + " ses, yarısı çok gür, 10'ar dk: " + wrong + " yanlış klip");

            Console.WriteLine("Bağırış ve kahkaha");
            foreach (Task<Scene> t in shouting) Check(IsOne(t.Result, 0.9), t.Result.Usual + " dB'lik seste bağırış" + At(t.Result));
            int heard = 0;
            foreach (Task<Scene> t in calling) if (IsOne(t.Result, 0.8)) heard++;
            Check(heard >= 7, "yüksek sesle seslenmek, " + calling.Length + " sesten " + heard + " tanesinde duyuldu");
            Check(IsOne(laughing.Result, 2.5), "kahkaha" + At(laughing.Result));

            Console.WriteLine("Bağırış sayılmayanlar");
            Check(banging.Result.Found.Count == 0, "masaya beş kez vurmak: " + Say(banging.Result.Found));
            Check(beginning.Result.Found.Count == 0, "tanınmayan, gür bir sesin ilk cümleleri: " + Say(beginning.Result.Found));
            Check(typing.Result.Found.Count == 0, "4 dk yalnızca klavye, sonra konuşma: " + Say(typing.Result.Found));
            Check(muted.Result.Found.Count == 0, "sessize alınmış mikrofon açılıyor: " + Say(muted.Result.Found));

            Console.WriteLine("Hoparlör");
            Check(speakers.Result.Found.Count == 0, "gürültülü oyun mikrofona karışıyor: " + Say(speakers.Result.Found));
            Check(IsOne(over.Result, 1), "patlamanın içinde bağırış" + At(over.Result));
            Check(IsOne(phones.Result, 1), "kulaklıkla, gürültülü oyunda bağırış" + At(phones.Result));

            Console.WriteLine("Sesi önceden tanıyınca");
            Check(IsOne(known.Result, 1), "hiç konuşmadan bağırış" + At(known.Result));
            Check(silent.Result.Found.Count >= 6, "hiç konuşmayan biri 20 dk'da 12 kez bağırıyor: " + silent.Result.Found.Count + " klip");

            Console.WriteLine("Mikrofonun ayarı değişince");
            CheckTurned(louder, "geçen seferden beri açılmış");
            CheckTurned(up, "kayıt sırasında açılıyor");
            CheckTurned(down, "kayıt sırasında kısılıyor");

            Console.WriteLine("Klipler");
            foreach (Task<Scene> t in twice)
            {
                Scene s = t.Result;
                List<Reaction> f = s.Found;
                // The second one waits, so that the clips do not show the same twice; but it is in its clip.
                Check(f.Count == 2 && Math.Abs(f[1].From / (double)Second - s.Moment) < 0.2 && f[1].Until / (double)Second - s.Kept < s.Moment && f[1].Until - f[0].Until >= (long)(s.Kept * 0.4 * Second) - Second / 10,
                    s.Kept + " sn'lik klipler, arka arkaya iki bağırış, ikincisi" + At(s));
            }
            Check(pressing[0].Result.Found.Count == 0, "bağırırken kendisi klip alıyor: " + Say(pressing[0].Result.Found));
            Check(pressing[1].Result.Found.Count == 0, "bağırdıktan sonra kendisi klip alıyor: " + Say(pressing[1].Result.Found));
            Check(pressing[2].Result.Found.Count == 1 && pressing[2].Result.Found[0].Until / (double)Second > pressing[2].Result.Moment + 9.8, "bağırmadan önce klip almış, bağırış" + At(pressing[2].Result));
            Check(endless.Result.Found.Count >= 1 && endless.Result.Found.Count <= 4, "40 sn hiç susmadan bağırış: " + Say(endless.Result.Found));
            Check(angry.Result.Found.Count >= 3 && angry.Result.Found.Count <= 25, "10 dk'da 60 bağırış: " + angry.Result.Found.Count + " klip");

            Console.WriteLine((problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN") + ", " + clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " sn");
            return problems == 0 ? 0 : 1;
        }
    }
}
