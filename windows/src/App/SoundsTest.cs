using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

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
            Outputs();
            Blended();
            AtOnce();
            Everywhere();
            Listened();
            AskedAgain();
            Lowered();
            Written();
            Kept();
            Edited();
            CutOff();
            Recorded();
            Turned();
            HeldUp();
            Streamed();
            StreamedAndKept();
            RealOutput();
            Real();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ Several outputs

        static OtherOutputs.Output Place(string name, string card, string bus, params string[] players)
        {
            OtherOutputs.Output o = new OtherOutputs.Output { Id = name + "/" + card, Name = name, Card = card, Bus = bus };
            foreach (string p in players) o.Players[uint.Parse(p.TrimEnd('*'))] = p.EndsWith("*");
            return o;
        }

        /// <summary>A star: that one plays right now. The browser, 3, was started from TeamSpeak, 7.</summary>
        static string Chosen(OtherOutputs.Output first, OtherOutputs.Output forChats, params OtherOutputs.Output[] all)
        {
            Dictionary<uint, string> names = new Dictionary<uint, string>
            {
                { 1, "game.exe" }, { 2, "discord.exe" }, { 3, "browser.exe" }, { 4, "audiodg.exe" }, { 5, "steelseriessonar.exe" }, { 6, "voicemeeter8x64.exe" }, { 7, "ts3client_win64.exe" },
                { 8, "nvidia broadcast.exe" }, { 9, "fxsound.exe" }, { 10, "voicemod.exe" }, { 11, "goxlr app.exe" }, { 12, "audiorepeater.exe" }, { 13, "newmixer.exe" }
            };
            Func<OtherOutputs.Output, string> id = o => o != null ? o.Id : null;
            OtherOutputs.Choice c = OtherOutputs.Choose(all.ToList(), id(first), id(forChats), delegate(uint p) { string n; return names.TryGetValue(p, out n) ? n : null; }, (p, above) => p == 3 && above == 7);
            return string.Join(",", c.Devices.Select(d => d.Split('/')[0])) + "|" + string.Join(",", c.Chats) + "|" + string.Join(",", c.Players.OrderBy(p => p));
        }

        static void Outputs()
        {
            Console.WriteLine("Hangi çıkışlar dinleniyor");
            const string sonar = "SteelSeries Sonar Virtual Audio Device", root = "ROOT", usb = "USB", hd = "HDAUDIO";
            Action<string, string, string> check = (s, wanted, what) => Check(s == wanted, what + ": " + s);

            // As it is on a computer with Sonar.
            OtherOutputs.Output game = Place("SteelSeries Sonar - Gaming", sonar, root, "1*", "2"), chat = Place("SteelSeries Sonar - Chat", sonar, root, "2*"),
                media = Place("SteelSeries Sonar - Media", sonar, root, "3*", "2"), aux = Place("SteelSeries Sonar - Aux", sonar, root), voice = Place("SteelSeries Sonar - Microphone", sonar, root, "5*", "2"),
                head = Place("Headphones", "Arctis Nova 5", usb, "4*", "5"), speakers = Place("Speakers", "Realtek", hd, "1*");
            const string channels = "SteelSeries Sonar - Aux,SteelSeries Sonar - Chat,SteelSeries Sonar - Media";
            check(Chosen(game, chat, head, aux, chat, media, voice, game), channels + "||1,2,3", "karıştırıcıda oyun, sohbet ve müzik; mikrofonun kendi sesi ve hepsinin karıştığı kulaklık değil");
            check(Chosen(head, chat, head, aux, chat, media, voice, game), "||4,5", "karışmış ses dinlenirken ötekiler ikinci kez eklenmiyor");
            check(Chosen(speakers, chat, head, aux, chat, media, voice, speakers), "SteelSeries Sonar - Chat||1,2", "oyun hoparlörde, sohbet karıştırıcıdan kulaklıkta");
            check(Chosen(speakers, speakers, head, aux, chat, media, voice, speakers), "|2|1,2", "aynısı, sohbetin içinde seçilmişse");
            game = Place("SteelSeries Sonar - Gaming", sonar, root, "1*", "10*");
            check(Chosen(game, chat, head, aux, chat, media, voice, game), channels + "||1,2,3", "ses değiştirici oyunun kanalında kendini duyururken sohbet susmuyor, kendisi programlar arasında yok");
            chat = Place("SteelSeries Sonar - Chat", sonar, root, "2*", "10*");
            check(Chosen(game, chat, head, chat, game), "|2|1,2", "ya da sohbetin kanalında");
            game = Place("SteelSeries Sonar - Gaming", sonar, root, "1*");
            head = Place("Headphones", "Arctis Nova 5", usb, "4*", "2*");
            check(Chosen(game, head, head, game), "|2|1,2", "sohbet, karışmış sesin çıktığı kulaklıkta: yalnızca sohbetin kendisi");
            head = Place("Headphones", "Arctis Nova 5", usb, "4");
            check(Chosen(game, head, head, game), "||1", "o kulaklık, karıştırıcı susarken de dinlenmiyor");

            // The finished mix for a stream has the microphone in it, also while the mixer is silent there.
            head = Place("Headphones", "Arctis Nova 5", usb, "4*", "5");
            chat = Place("SteelSeries Sonar - Chat", sonar, root, "2*");
            check(Chosen(game, chat, head, aux, chat, media, voice, game, Place("SteelSeries Sonar - Stream", sonar, root)), channels + "||1,2,3", "yayına giden hazır karışım, içinde çalan yokken de dinlenmiyor");
            check(Chosen(game, chat, head, aux, chat, media, voice, game, Place("SteelSeries Sonar - Stream", sonar, root, "4*")), channels + "||1,2,3", "çalan varken de");

            // Two real ones
            OtherOutputs.Output headset = Place("Headset", "USB Audio", usb, "2*");
            check(Chosen(speakers, headset, speakers, headset), "Headset||1,2", "Windows'un iletişim için ayırdığı kulaklık");
            headset = Place("Headset", "USB Audio", usb, "7*");
            check(Chosen(speakers, speakers, speakers, headset), "|7|1,7", "sohbetin içinde seçilmiş başka bir çıkıştan yalnızca sohbet");
            headset = Place("Headset", "USB Audio", usb, "7*", "1*");
            check(Chosen(speakers, speakers, speakers, headset), "|7|1,7", "başkaları da orada çalarken yine yalnızca sohbet");
            headset = Place("Headset", "USB Audio", usb, "2");
            check(Chosen(speakers, speakers, speakers, headset), "||1", "susan sohbet için bir şey açılmıyor");
            Func<OtherOutputs.Output, bool> isWaiting = o => OtherOutputs.Choose(new List<OtherOutputs.Output> { speakers, o }, speakers.Id, speakers.Id, p => p == 2 ? "discord.exe" : "game.exe", (p, above) => false).IsWaiting;
            Check(isWaiting(headset) && !isWaiting(Place("Headset", "USB Audio", usb, "1")), "ama başlaması bekleniyor; sohbet yokken beklenen bir şey de yok");
            headset = Place("Headset", "USB Audio", usb, "2*");
            speakers = Place("Speakers", "Realtek", hd, "1*", "2*");
            check(Chosen(speakers, speakers, speakers, headset), "||1,2", "iki yerde birden çalan sohbet iki kez duyulmuyor");
            speakers = Place("Speakers", "Realtek", hd, "1*", "3*");
            headset = Place("Headset", "USB Audio", usb, "7*");
            check(Chosen(speakers, speakers, speakers, headset), "Headset||1,3,7", "sohbetin açtığı tarayıcı hoparlörde çalarken iki kez duyulmuyor");
            check(Chosen(speakers, speakers, speakers, Place("Headset", "USB Audio", usb, "7*", "1*")), "Headset||1,3,7", "kulaklıkta başkaları çalarken de");
            check(Chosen(speakers, speakers, speakers, Place("Headset", "USB Audio", usb, "2*", "7*")), "Headset||1,2,3,7", "orada ikinci bir sohbet varken de");
            speakers = Place("Speakers", "Realtek", hd, "1*");
            headset = Place("Headphones", "Yeti Stereo Microphone", usb, "2*");
            check(Chosen(speakers, headset, speakers, headset), "Headphones||1,2", "mikrofonun kulaklık girişi bir mikrofon sayılmıyor");
            headset = Place("Headset", "USB Audio", usb, "2*", "10");
            check(Chosen(speakers, headset, speakers, headset), "|2|1,2", "ses değiştirici kulaklığı açmışsa oradan yalnızca sohbet, kendisi programlar arasında yok");
            speakers = Place("Speakers", "", hd, "1*");
            check(Chosen(speakers, speakers, speakers, Place("Headset", "", usb, "3*")), "||1", "kartının adı bilinmeyenler bir sayılmıyor");
            check(Chosen(null, null), "||", "çıkışı olmayan bilgisayar");
            check(Chosen(aux, aux, game), "||", "bir anda kaybolan çıkış");

            // Outputs of one card
            const string high = "NVIDIA High Definition Audio";
            check(Chosen(Place("Monitor", high, hd, "1*"), null, Place("Monitor", high, hd, "1*"), Place("TV", high, hd, "3*")), "||1", "aynı ekran kartındaki televizyonda çalan film dinlenmiyor");
            check(Chosen(Place("Monitor", high, hd, "1*"), null, Place("Monitor", high, hd, "1*"), Place("TV", high, hd, "3*", "2*")), "|2|1,2", "orada bir sohbet varsa yalnızca o");
            const string device = "TC-Helicon GoXLR";
            check(Chosen(Place("System", device, usb, "1*"), Place("Chat", device, usb, "2*"), Place("System", device, usb, "1*"), Place("Chat", device, usb, "2*"), Place("Music", device, usb), Place("Sample", device, usb, "11*")),
                "Chat,Music,Sample||1,2,11", "GoXLR'ın kendi efekti yarıda kesilmiyor");

            // Made up by programs that play it once more
            head = Place("Headphones", "USB Audio", usb, "1*", "8*");
            OtherOutputs.Output clean = Place("Speakers", "NVIDIA Broadcast", root, "2*");
            check(Chosen(head, head, head, clean), "||1,8", "gürültüsü alınmış sohbet kulaklıkta zaten var");
            check(Chosen(head, clean, head, clean), "||1,8", "Windows'ta iletişim için seçilmişse de");
            head = Place("Headphones", "USB Audio", usb, "8*");
            speakers = Place("Speakers", "Realtek", hd, "1*");
            check(Chosen(speakers, speakers, speakers, head, clean), "|2|1,2", "gürültüsü alınmış sohbet, dinlenmeyen bir kulaklıkta: sohbetin kendisi");
            check(Chosen(speakers, speakers, speakers, Place("Speakers", "Bilinmeyen", root, "2*")), "||1", "nereye çaldığı bilinmeyen sanal bir çıkış iki kez duyulmasın diye dinlenmiyor");
            check(Chosen(speakers, clean, speakers, Place("CABLE Input", "VB-Audio Virtual Cable", root, "2*")), "||1", "başkaları için mikrofon olan bir çıkış dinlenmiyor");
            head = Place("Headset", "USB Audio", usb, "9*");
            OtherOutputs.Output better = Place("Speakers", "FxSound Audio Enhancer", root, "1*");
            check(Chosen(better, head, better, head), "||1", "sesi güzelleştiren programın çaldığı kulaklık ikinci kez dinlenmiyor");
            OtherOutputs.Output vaio = Place("Voicemeeter Input", "VB-Audio Voicemeeter VAIO", root, "1*"), second = Place("Voicemeeter Aux Input", "VB-Audio Voicemeeter AUX VAIO", root, "2*");
            head = Place("Headset", "USB Audio", usb, "6*");
            check(Chosen(vaio, second, vaio, second, head), "Voicemeeter Aux Input||1,2", "Voicemeeter'in iki girişi");
            check(Chosen(head, second, vaio, second, head), "||6", "Voicemeeter'in çıktığı kulaklık varsayılansa yalnızca o");
            check(Chosen(vaio, second, vaio, second, Place("Headset", "USB Audio", usb)), "Voicemeeter Aux Input||1,2", "Voicemeeter Windows'u atlayıp (ASIO) çalarken de iki girişi");
            check(Chosen(vaio, vaio, vaio, Place("Voicemeeter Aux Input", "VB-Audio Voicemeeter AUX VAIO", root, "3*"), head), "Voicemeeter Aux Input||1,3", "müzik öteki girişinde");
            // Nobody here knows the program that plays the default output once more on the headphones.
            OtherOutputs.Output unknown = Place("Speakers", "Yeni Karıştırıcı", root, "1*");
            head = Place("Headset", "USB Audio", usb, "13*");
            check(Chosen(unknown, head, unknown, head), "||1", "tanınmayan bir programın çaldığı kulaklık, iletişim için seçilmiş olsa da ikinci kez dinlenmiyor");
            check(Chosen(unknown, head, unknown, Place("Headset", "USB Audio", usb, "13*", "2*")), "|2|1,2", "orada bir sohbet varsa yalnızca o");
            OtherOutputs.Output line = Place("Line 1", "Virtual Audio Cable", root, "1*");
            check(Chosen(line, line, line, Place("Line 2", "Virtual Audio Cable", root, "12*")), "||1", "mikrofonun geçtiği sanal kablo dinlenmiyor");
            check(Chosen(line, line, line, Place("Line 2", "Virtual Audio Cable", root)), "||1", "sustuğu an da");

            Settings.Shared.OtherOutputs = false;
            OtherOutputs.Choice none = OtherOutputs.Look();
            Settings.Shared.OtherOutputs = true;
            Check(none.Devices.Count + none.Chats.Count + none.Players.Count == 0, "kapatılınca öteki çıkışlara bakılmıyor");

            // Of this computer only numbers are said.
            Stopwatch watch = Stopwatch.StartNew();
            string first, talks;
            int count = 0;
            TimeSpan began = Process.GetCurrentProcess().TotalProcessorTime;
            for (int i = 0; i < 20; i++) count = CoreAudio.Outputs(out first, out talks).Count;
            double busy = (Process.GetCurrentProcess().TotalProcessorTime - began).TotalMilliseconds / 20;
            Console.WriteLine("  Bu bilgisayar: " + count + " çıkış, bakması " + (watch.Elapsed.TotalMilliseconds / 20).ToString("0.0") + " ms, işlemci " + busy.ToString("0.0") + " ms");
            Check(watch.Elapsed.TotalMilliseconds / 20 < 60 || ShotTest.IsOnGitHub, "bakmak oyunu yavaşlatmıyor");
        }

        const long Base = 5000 * RecordingClock.Second;

        /// <summary>What a SoundBlend gives, put where it says that it belongs.</summary>
        sealed class Film
        {
            public readonly float[] Samples = new float[48000 * 30];
            public int Pieces, Overlaps, Holes;
            public long End = -1, First = -1;

            public void Write(float[] samples, int frames, long time, bool jumped)
            {
                long at = (time - Base) * 3 / 625;
                if (End >= 0 && at < End - 1) Overlaps++;
                if (End >= 0 && at > End + 1) Holes++;
                if (First < 0) First = at;
                for (int i = 0; i < frames; i++) if (at + i >= 0 && at + i < Samples.Length) Samples[at + i] += samples[i * 2];
                End = at + frames;
                Pieces++;
            }

            public double Strength(double pitch, double from, double length)
            {
                double a = 0, b = 0;
                int n = (int)(length * 48000), start = (int)(from * 48000);
                for (int i = 0; i < n; i++)
                {
                    a += Samples[start + i] * Math.Sin(2 * Math.PI * pitch * (start + i) / 48000);
                    b += Samples[start + i] * Math.Cos(2 * Math.PI * pitch * (start + i) / 48000);
                }
                return Math.Sqrt(a * a + b * b) * 2 / n;
            }
        }

        /// <summary>Somebody who plays a tone: each piece of 10 ms comes when it is over, and as late as he is.</summary>
        sealed class Player
        {
            public object Who;
            public double Pitch, Loud, From, Until, Late;
            /// <summary>During this time nothing is handed over; it comes all at once afterwards.</summary>
            public double HeldFrom = 99, HeldUntil = 99;
            /// <summary>So many samples too many in a second.</summary>
            public double Fast;
            public int Sent;
        }

        static Film Blend(double length, params Player[] players)
        {
            Film film = new Film();
            long now = Base;
            SoundBlend blend = new SoundBlend(film.Write) { Now = () => now };
            for (int ms = 0; ms < length * 1000; ms++)
            {
                now = Base + ms * 10000L;
                foreach (Player p in players)
                {
                    double t = ms / 1000.0;
                    if (t >= p.HeldFrom && t < p.HeldUntil) continue;
                    while (true)
                    {
                        double begins = p.From + p.Sent * 0.01, pace = 1 + p.Fast / 48000;
                        if (begins + 0.01 + p.Late > t || begins + 0.01 > p.Until) break;
                        float[] piece = new float[480 * 2];
                        for (int i = 0; i < 480; i++) piece[i * 2] = piece[i * 2 + 1] = (float)(Math.Sin(2 * Math.PI * p.Pitch * (begins + i / 48000.0 * pace)) * p.Loud);
                        long time = Base + (long)Math.Round(begins * 1e7);
                        if (p.Who == null) blend.Usual(piece, 480, time, false);
                        else blend.Other(p.Who, piece, 480, time, false);
                        p.Sent++;
                    }
                }
                if (ms % 250 == 0) blend.Tend();
            }
            blend.Finish();
            return film;
        }

        static void Blended()
        {
            Console.WriteLine("Birden çok çıkış tek ses oluyor");
            Film f = Blend(4, new Player { Pitch = 440, Loud = 0.3, Until = 4 });
            Check(f.Pieces >= 399 && f.Overlaps == 0 && f.Holes == 0 && Math.Abs(f.Strength(440, 1, 2) - 0.3) < 0.001, "tek çıkış olduğu gibi geçiyor: " + f.Pieces + " parça");

            f = Blend(8, new Player { Pitch = 440, Loud = 0.3, Until = 8 }, new Player { Who = "chat", Pitch = 1000, Loud = 0.2, From = 2.003, Until = 5, Late = 0.012 });
            Check(f.Overlaps == 0 && f.Holes == 0, "arada başlayan ve biten sohbet boşluk ya da üst üste binme bırakmıyor: " + f.Overlaps + ", " + f.Holes);
            Check(Math.Abs(f.Strength(440, 0.5, 7) - 0.3) < 0.002, "oyunun sesi hiç eksilmiyor: " + f.Strength(440, 0.5, 7).ToString("0.0000"));
            Check(Math.Abs(f.Strength(1000, 2.1, 2.8) - 0.2) < 0.002 && f.Strength(1000, 0.5, 1.4) < 0.001 && f.Strength(1000, 5.1, 2) < 0.001, "sohbet kendi yerinde: " + f.Strength(1000, 2.1, 2.8).ToString("0.0000"));
            // What the film had already when the chat began stays as it is: the chat waits for nobody then, but comes a moment late.
            Check(Math.Abs(f.Strength(1000, 2.025, 0.05) - 0.2) < 0.01, "ilk hecesi de, 20 ms'den sonra: " + f.Strength(1000, 2.025, 0.05).ToString("0.000"));

            f = Blend(6, new Player { Who = "chat", Pitch = 1000, Loud = 0.2, From = 1, Until = 4 });
            Check(Math.Abs(f.Strength(1000, 1.1, 2.8) - 0.2) < 0.002, "oyun susarken sohbet tek başına");

            f = Blend(6, new Player { Pitch = 440, Loud = 0.3, Until = 6, HeldFrom = 3, HeldUntil = 3.6 }, new Player { Who = "chat", Pitch = 1000, Loud = 0.2, From = 0.5, Until = 6 });
            Check(f.Overlaps == 0 && f.Holes == 0 && Math.Abs(f.Strength(440, 2.8, 1) - 0.3) < 0.002 && Math.Abs(f.Strength(1000, 2.8, 1) - 0.2) < 0.002, "bilgisayar yarım saniye yetişemeyince hiçbiri eksilmiyor: "
                + f.Strength(440, 2.8, 1).ToString("0.000") + ", " + f.Strength(1000, 2.8, 1).ToString("0.000"));

            f = Blend(6, new Player { Pitch = 440, Loud = 0.9, Until = 6 }, new Player { Who = "chat", Pitch = 1000, Loud = 0.9, From = 1, Until = 3 });
            float loudest = f.Samples.Max(v => Math.Abs(v));
            Check(loudest <= 1 && f.Strength(440, 1.5, 1) > 0.45 && Math.Abs(f.Strength(440, 5, 0.9) - 0.9) < 0.01, "ikisi birden çok yüksekken bozulmuyor, sonra eski düzeyine dönüyor: " + loudest.ToString("0.00") + ", " + f.Strength(440, 5, 0.9).ToString("0.00"));

            f = Blend(25, new Player { Pitch = 440, Loud = 0.3, Until = 25 }, new Player { Who = "chat", Pitch = 1000, Loud = 0.2, From = 0.5, Until = 24, Fast = 20 });
            Check(f.Overlaps == 0 && f.Holes == 0 && f.Strength(1000, 20, 0.5) > 0.19, "saati biraz başka işleyen aygıt da yerinde kalıyor");

            f = Blend(12, new Player { Pitch = 440, Loud = 0.3, Until = 2 }, new Player { Pitch = 440, Loud = 0.3, From = 6, Until = 11 }, new Player { Who = "chat", Pitch = 1000, Loud = 0.2, From = 1, Until = 11 });
            Check(Math.Abs(f.Strength(440, 6, 0.05) - 0.3) < 0.02 && Math.Abs(f.Strength(440, 7, 3) - 0.3) < 0.002, "sessizlikten sonra oyunun ilk sesi kesilmiyor: " + f.Strength(440, 6, 0.05).ToString("0.000"));
        }

        /// <summary>
        /// A clip that is wanted in the moment in which a chat falls silent: what the game plays meanwhile is still on its way.
        /// </summary>
        static void AtOnce()
        {
            Console.WriteLine("Sohbet susar susmaz istenen klip");
            double[] waits = { 0.2, 0.5, 0.9 };
            double[] least = new double[waits.Length];
            Task[] all = new Task[waits.Length];
            for (int k = 0; k < waits.Length; k++)
            {
                int which = k;
                all[k] = Task.Factory.StartNew(delegate
                {
                    RecordingClock clock = new RecordingClock();
                    using (MovieFile file = new MovieFile(null, null, null, 2, 192000, new Keeping { Length = 20 * RecordingClock.Second }))
                    using (ManualResetEvent over = new ManualResetEvent(false))
                    {
                        SoundBlend blend = new SoundBlend((s, frames, time, jumped) => file.WriteSound(s, 0, frames, clock.Position(time), jumped));
                        long start = RecordingClock.Now;
                        clock.Start(start);
                        Task playing = Task.Factory.StartNew(delegate
                        {
                            float[] tone = new float[480 * 2], other = new float[480 * 2];
                            for (int n = 0; !over.WaitOne(0); n++)
                            {
                                long time = start + n * RecordingClock.Second / 100;
                                while (RecordingClock.Now < time + RecordingClock.Second / 100) Thread.Sleep(1);
                                for (int i = 0; i < 480; i++)
                                {
                                    tone[i * 2] = tone[i * 2 + 1] = (float)Math.Sin(2 * Math.PI * 440 * (n * 480 + i) / 48000) * 0.3f;
                                    other[i * 2] = other[i * 2 + 1] = (float)Math.Sin(2 * Math.PI * 1000 * (n * 480 + i) / 48000) * 0.2f;
                                }
                                blend.Usual(tone, 480, time, false);
                                if (n >= 50 && n < 200) blend.Other("chat", other, 480, time, false);
                                if (n % 25 == 0) blend.Tend();
                            }
                        }, TaskCreationOptions.LongRunning);
                        Thread.Sleep(TimeSpan.FromSeconds(2 + waits[which]));
                        long until = clock.Position(RecordingClock.Now);
                        file.WaitFor(until, clock, 0, blend.IsBlending ? 3 * RecordingClock.Second / 2 : 0);
                        string path = Path.Combine(folder, "at-once-" + which + ".m4a");
                        file.Save(path, until - 2 * RecordingClock.Second, until);
                        over.Set();
                        playing.Wait();
                        least[which] = double.MaxValue;
                        for (double t = 0.1; t < 1.85; t += 0.05) least[which] = Math.Min(least[which], Strength(path, 440, t, 0.05));
                    }
                }, TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(all);
            Check(least.All(v => v > 0.25), "oyunun sesi klibin sonuna kadar kesiksiz: " + string.Join(", ", least.Select(v => v.ToString("0.000"))));
        }

        /// <summary>A recording's sound from made-up outputs, one of which appears and goes away while it runs.</summary>
        static void Everywhere()
        {
            Console.WriteLine("Çıkışlar kayıt sürerken geliyor ve gidiyor");
            string game = Tone("usual.wav.m4a", 440, 0.3, 0, 9, 9), chat = Tone("chat.wav.m4a", 1000, 0.2, 0, 9, 9);
            OtherOutputs.Choice choice = new OtherOutputs.Choice();
            Func<OtherOutputs.Choice> look = OtherOutputs.Look;
            int opened = 0;
            try
            {
                OtherOutputs.Look = () => choice;
                ComputerSound.OpenUsual = receiver => SoundCapture.Microphone("file:" + game, 2, receiver);
                ComputerSound.OpenDevice = delegate(string id, SoundCapture.Receiver receiver)
                {
                    opened++;
                    return SoundCapture.Microphone("file:" + (id == "bozuk" ? Path.Combine(folder, "yok.wav") : chat), 2, receiver);
                };
                string path = Path.Combine(folder, "everywhere.m4a");
                int usual = 0, others = 0;
                RecordingClock clock = new RecordingClock();
                using (MovieFile file = new MovieFile(path, null, null, 2, 192000))
                {
                    clock.Start(RecordingClock.Now);
                    using (new ComputerSound((s, frames, time, jumped) => file.WriteSound(s, 0, frames, clock.Position(time), jumped), delegate { usual++; }, delegate { others++; }))
                    {
                        Thread.Sleep(1200);
                        choice = new OtherOutputs.Choice { Devices = new List<string> { "Chat", "bozuk" } };
                        Thread.Sleep(3500);
                        choice = new OtherOutputs.Choice();
                        Thread.Sleep(3300);
                    }
                    clock.Stop(RecordingClock.Now);
                    file.Finish(clock.Position(long.MaxValue));
                }
                double before = Strength(path, 1000, 0.3, 0.7), during = Strength(path, 1000, 2.7, 1.5), after = Strength(path, 1000, 6.2, 1.2), whole = Strength(path, 440, 0.5, 6.5);
                Check(before < 0.005 && during > 0.18 && during < 0.22 && after < 0.005, "sohbet yalnızca çıkışı dinlenirken: " + before.ToString("0.000") + ", " + during.ToString("0.000") + ", " + after.ToString("0.000"));
                Check(whole > 0.28 && whole < 0.32, "oyun baştan sona: " + whole.ToString("0.000"));
                Check(usual > 600 && others > 250 && others < 480, "yayın ikisini de ayrı ayrı ve beklemeden alıyor: " + usual + ", " + others);
                Check(opened == 2, "açılmayan çıkış sürekli denenmiyor: " + opened);

                // The user takes the output of the chat as the usual one: what the usual one brings must not come a second time.
                string device = "Oyun";
                int looked = 0;
                usual = others = 0;
                choice = new OtherOutputs.Choice { Devices = new List<string> { "Chat" } };
                OtherOutputs.Look = delegate
                {
                    looked++;
                    return choice;
                };
                ComputerSound.DeviceOf = c => device;
                using (new ComputerSound(delegate { }, delegate { usual++; }, delegate { others++; }))
                {
                    Thread.Sleep(1600);
                    int heard = others, asked;
                    device = "Chat";
                    Thread.Sleep(60);
                    int then = others;
                    asked = looked;
                    Thread.Sleep(330);
                    Check(heard > 60 && others == then && then - heard < 12, "varsayılan yapılan çıkış hemen bırakılıyor, iki kez duyulmuyor: " + heard + ", " + then + ", " + others);
                    Check(looked > asked, "ve çıkışlara hemen yeniden bakılıyor");
                }

                // The headphones were away for a moment. And while a chat has not begun yet, one looks more often.
                ComputerSound.DeviceOf = c => c.Device;
                bool works = false;
                opened = others = 0;
                ComputerSound.OpenDevice = delegate(string id, SoundCapture.Receiver receiver)
                {
                    opened++;
                    return SoundCapture.Microphone("file:" + (works ? chat : Path.Combine(folder, "yok.wav")), 2, receiver);
                };
                choice = new OtherOutputs.Choice { Devices = new List<string> { "Kulaklık" } };
                using (new ComputerSound(delegate { }, delegate { }, delegate { others++; }))
                {
                    Thread.Sleep(1500);
                    int refused = opened;
                    choice = new OtherOutputs.Choice();
                    Thread.Sleep(1300);
                    works = true;
                    looked = 0;
                    choice = new OtherOutputs.Choice { Devices = new List<string> { "Kulaklık" }, IsWaiting = true };
                    Thread.Sleep(2200);
                    Check(refused == 1 && opened == 2 && others > 50, "çıkarılıp takılan kulaklık hemen yeniden dinleniyor: " + refused + ", " + opened + ", " + others);
                    Check(looked >= 5, "sohbetin başlaması beklenirken daha sık bakılıyor: " + looked);
                }
            }
            finally
            {
                OtherOutputs.Look = look;
                ComputerSound.OpenUsual = SoundCapture.Computer;
                ComputerSound.OpenDevice = SoundCapture.Output;
                ComputerSound.DeviceOf = c => c.Device;
            }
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

        /// <summary>Who has started whom: "number name parent"</summary>
        static string Listened(uint[] playing, params string[] running)
        {
            Dictionary<uint, Desktop.ProcessEntry> all = new Dictionary<uint, Desktop.ProcessEntry>();
            foreach (string r in running)
            {
                string[] parts = r.Split(' ');
                all.Add(uint.Parse(parts[0]), new Desktop.ProcessEntry { Name = parts[1], Parent = uint.Parse(parts[2]) });
            }
            return string.Join(", ", ProgramSounds.Listened(playing.ToList(), all, 99, p => null).Select(p => p.Name + " " + p.Process).OrderBy(x => x, StringComparer.Ordinal));
        }

        static void Listened()
        {
            Console.WriteLine("Kim dinleniyor");
            string[] chat = { "1 windows.exe 0", "10 chat.exe 1", "11 chat.exe 10", "12 chat.exe 10", "20 browser.exe 10", "21 browser.exe 20" };
            Check(Listened(new uint[] { 11 }, chat) == "chat 10", "tek başına çalan sohbet programı bütün olarak");
            Check(Listened(new uint[] { 11, 21 }, chat) == "browser 20, chat 11", "sohbette tıklanan bağlantıyı açan tarayıcı çalınca sohbet susmuyor: " + Listened(new uint[] { 11, 21 }, chat));
            Check(Listened(new uint[] { 11, 12, 21 }, chat) == "browser 20, chat 11, chat 12", "sohbetin iki ayrı sesi de duyuluyor");
            Check(Listened(new uint[] { 10, 21 }, chat) == "browser 20", "oyunu açan başlatıcının kendi sesi oyunla iki kez duyulmuyor");
            Check(Listened(new uint[] { 11, 13, 21 }, chat.Concat(new[] { "13 chat.exe 11" }).ToArray()) == "browser 20, chat 11", "iç içe iki süreç iki kez dinlenmiyor");
            Check(Listened(new uint[] { 99, 11 }, chat.Concat(new[] { "99 kadraj.exe 1" }).ToArray()) == "chat 10", "Kadraj'ın kendisi dinlenmiyor");
        }

        /// <summary>The long list of all processes is read when it has to be, and only then.</summary>
        static void AskedAgain()
        {
            Console.WriteLine("Süreç listesi ne zaman okunuyor");
            int read = 0;
            List<uint> playing = new List<uint> { 11 };
            uint gone = 0;
            bool isWilling = true;
            ProgramSounds.Roster roster = new ProgramSounds.Roster
            {
                Playing = () => new List<uint>(playing), IsGone = p => p == gone, PathOf = p => null,
                Running = delegate
                {
                    read++;
                    Dictionary<uint, Desktop.ProcessEntry> all = new Dictionary<uint, Desktop.ProcessEntry>();
                    if (!isWilling) return all;
                    if (gone != 10) all.Add(10, new Desktop.ProcessEntry { Name = "chat.exe", Parent = 1 });
                    all.Add(11, new Desktop.ProcessEntry { Name = "chat.exe", Parent = 10 });
                    all.Add(20, new Desktop.ProcessEntry { Name = "game.exe", Parent = 1 });
                    return all;
                }
            };
            Func<string> now = () => string.Join(", ", roster.Now().Select(p => p.Name + " " + p.Process).OrderBy(x => x, StringComparer.Ordinal));
            string first = now();
            for (int i = 0; i < 20; i++) first = now() == first ? first : "başka";
            Check(first == "chat 10" && read == 1, "aynı programlar çalarken bir kez: " + first + ", " + read);
            playing.Add(20);
            Check(now() == "chat 10, game 20" && read == 2, "oyun başlayınca hemen: " + now());
            playing.Reverse();
            Check(now() == "chat 10, game 20" && read == 2, "sırası değişince değil");
            gone = 10;
            Check(now() == "chat 11, game 20" && read == 3, "dinlenen süreç gidince hemen: " + now());
            playing.Remove(11);
            Check(now() == "game 20" && read == 4, "biri susunca hemen: " + now());
            for (int i = 0; i < 3 * ProgramSounds.Roster.Patience; i++) now();
            Check(read == 7, "yarım dakikada bir de her durumda: " + (read - 4));
            playing.Clear();
            Check(now() == "" && now() == "" && read == 7, "kimse çalmıyorken hiç");
            playing.Add(20);
            isWilling = false;
            Check(now() == "" && read == 8, "Windows vermezse kimse yok");
            isWilling = true;
            Check(now() == "game 20" && read == 9, "ve hemen yeniden soruluyor");

            uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            using (System.Diagnostics.Process child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true }))
            {
                child.WaitForExit();
                // This handle keeps the number of the process alive: Windows still knows it, but it is over.
                Check(Desktop.IsGone((uint)child.Id) && !Desktop.IsGone(self) && !Desktop.IsGone(4), "biten süreç biliniyor, süren ve sorulamayan bitmiş sayılmıyor");
            }
        }

        /// <summary>A thread that has played or listened leaves nothing behind.</summary>
        static void Lowered()
        {
            Action<int> run = delegate(int times)
            {
                for (int i = 0; i < times; i++)
                {
                    Thread t = new Thread(delegate() { CoreAudio.LowerPriority(CoreAudio.RaisePriority()); });
                    t.Start();
                    t.Join();
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            };
            Func<int> handles = delegate { using (System.Diagnostics.Process p = System.Diagnostics.Process.GetCurrentProcess()) return p.HandleCount; };
            // What this program does besides comes and goes. What is left behind comes every time.
            int least = int.MaxValue;
            for (int round = 0; round < 4; round++)
            {
                int before = handles();
                run(60);
                least = Math.Min(least, handles() - before);
            }
            Check(least < 10, "60 ses işinden sonra fazladan " + least + " tutamaç");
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
            double added = clock.Position(RecordingClock.Now) / 1e7;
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
            Check(game.Start == 0 && music.Start > 1.4 && music.Start < 2.5 && late.Start > added - 0.1 && late.Start < added + 1.3, "her dosya programın ilk sesiyle başlıyor");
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

        /// <summary>What happens to the sound of the stream when a program is left out, sample by sample.</summary>
        static void Turned()
        {
            Console.WriteLine("Yayından çıkarırken");
            LiveSounds heard = new LiveSounds();
            SoundMixer mixer = new SoundMixer { Sounds = heard };
            object game = new object(), music = new object();
            const int block = 480, late = 9600;
            float[] a = new float[block * 2], b = new float[block * 2], both = new float[block * 2], voice = new float[block], read = new float[block * 2];
            List<float> sent = new List<float>();
            for (int n = 0; n < 700; n++)
            {
                long at = n * (long)block;
                if (n == 200) heard.Set("müzik", false);
                if (n == 400) heard.Set("müzik", true);
                if (n == 550) heard.IsMicrophoneOff = true;
                for (int i = 0; i < block; i++)
                {
                    a[2 * i] = a[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 440 * (at + i) / 48000));
                    b[2 * i] = b[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 880 * (at + i) / 48000));
                    both[2 * i] = both[2 * i + 1] = a[2 * i] + b[2 * i];
                    voice[i] = (float)(0.1 * Math.Sin(2 * Math.PI * 1320 * (at + i) / 48000));
                }
                mixer.Tell(at + block);
                mixer.Computer(both, block, 2, 0);
                mixer.Program(game, "oyun", a, block, 0);
                mixer.Program(music, "müzik", b, block, 0);
                mixer.Microphone(voice, block, 1, 0);
                if (at < late) continue;
                mixer.Read(at - late, block, read, at + block);
                for (int i = 0; i < block; i++) sent.Add(read[2 * i]);
            }
            Func<double, double, double> level = delegate(double pitch, double from)
            {
                float[] part = new float[24000 * 2];
                for (int i = 0; i < 24000; i++) part[2 * i] = part[2 * i + 1] = sent[(int)(from * 48000) + i];
                return MediaTest.Strength(part, pitch);
            };
            Check(Math.Abs(level(440, 1) - 0.2) < 0.005 && Math.Abs(level(880, 1) - 0.2) < 0.005, "önce ikisi de duyuluyor");
            Check(Math.Abs(level(440, 3) - 0.2) < 0.005 && level(880, 3) < 0.0005, "müzik çıkınca oyun aynı düzeyde kalıyor: " + level(440, 3).ToString("0.000") + ", " + level(880, 3).ToString("0.0000"));
            Check(Math.Abs(level(440, 5) - 0.2) < 0.005 && Math.Abs(level(880, 5) - 0.2) < 0.005, "geri alınınca ikisi de");
            Check(Math.Abs(level(1320, 1) - 0.1) < 0.005 && level(1320, 6) < 0.0005 && Math.Abs(level(440, 6) - 0.2) < 0.005, "mikrofon kapanınca yalnızca ses gidiyor");
            double steepest = 0;
            for (int i = 1; i < sent.Count; i++) steepest = Math.Max(steepest, Math.Abs(sent[i] - sent[i - 1]));
            // The steepest that these three tones get by themselves.
            double own = 2 * Math.PI * (0.2 * 440 + 0.2 * 880 + 0.1 * 1320) / 48000;
            Check(steepest < own * 1.1, "çıt yok: en dik adım " + steepest.ToString("0.0000") + ", seslerin kendisinde " + own.ToString("0.0000"));
        }

        /// <summary>
        /// What the stream does with sound that the computer had no time for: every sample is heard where it belongs, or not at
        /// all, and never twice at once. Time passes here as the test likes, so that no slow machine has a say in it.
        /// </summary>
        static void HeldUp()
        {
            Console.WriteLine("Bilgisayar bir an takılınca yayının sesi");
            // Every piece comes when it is over: those of these 300 ms only then, all together.
            Func<int, double> stops = n => n >= 300 && n < 330 ? 3300 : 10 * (n + 1);
            // It works off what waited, one piece in two milliseconds, while new ones come.
            Func<int, double> slow = n => n >= 300 && n < 370 ? Math.Max(10 * (n + 1), 3500 + 2 * (n - 300)) : 10 * (n + 1);
            Func<int, double> steady = n => 10 * (n + 1);
            Func<int, long> right = n => n * 100000L;
            Check(Missing(steady, right, 0, true) == 0, "takılmayınca her ses yerinde");
            double lost = Missing(stops, right, 0, true);
            Check(lost > 0.05 && lost < 0.125, "kayıt 0,3 saniye durunca yalnızca geç kalan kısım sessiz: " + lost.ToString("0.000") + " s");
            lost = Missing(slow, right, 0, true);
            Check(lost > 0.25 && lost < 0.45, "0,5 saniye durup yavaş yetişince de: " + lost.ToString("0.000") + " s");
            lost = Missing(steady, right, 300, true);
            Check(lost < 0.125, "yayını karıştıran 0,3 saniye durunca: " + lost.ToString("0.000") + " s");
            // Another device, from the third second on, that says of everything that it was heard 300 ms earlier.
            lost = Missing(steady, n => n * 100000L - (n < 300 ? 0 : 3000000), 0, false);
            Check(lost < 0.5, "saati geriden gelen bir aygıt susmuyor: " + lost.ToString("0.000") + " s");
        }

        /// <summary>Eight seconds of a tone go through the mixer.</summary>
        /// <param name="comes">When a piece of 10 ms comes, in milliseconds</param>
        /// <param name="says">When it says that it began to sound, 100 ns</param>
        /// <param name="stands">Whoever reads the mixer stands still for so long, in the fifth second (ms)</param>
        /// <param name="isExact">Every sample has to be at its place; else it only must not get louder than it is</param>
        /// <returns>How much of the tone nobody hears, in seconds; 100: something else is heard</returns>
        static double Missing(Func<int, double> comes, Func<int, long> says, int stands, bool isExact)
        {
            const int block = 480, late = 9600, length = 8000;
            const long began = 50000000000;
            // Not 440 Hz: two pieces of that, a tenth of a second apart, are the same.
            Func<long, double> tone = at => 0.2 * Math.Sin(2 * Math.PI * 517 * at / 48000);
            RecordingClock clock = new RecordingClock();
            clock.Start(began);
            int now = 0, next = 0;
            SoundMixer mixer = new SoundMixer { Clock = clock, Now = () => began + now * 10000L };
            float[] piece = new float[block * 2], read = new float[96000];
            float[] heard = new float[length * 48];
            long sent = 0;
            for (; now < length; now++)
            {
                if (now % 10 == 0 && (now < 5000 || now >= 5000 + stands))
                {
                    long due = Math.Max(sent, now * 48L - late);
                    if (due == sent) mixer.Tell(now * 48L);
                    else mixer.Read(sent, (int)(due - sent), read, now * 48L);
                    for (int i = 0; i < due - sent; i++) heard[sent + i] = read[2 * i];
                    sent = due;
                }
                for (; comes(next) <= now; next++)
                {
                    for (int i = 0; i < block; i++) piece[2 * i] = piece[2 * i + 1] = (float)tone(next * (long)block + i);
                    mixer.Computer(piece, block, 2, says(next));
                }
            }
            int missing = 0;
            for (int i = 48000; i < sent; i++)
            {
                // A moment of silence, not the tone passing through zero
                bool isSilent = heard[i] == 0 && (heard[i - 1] == 0 || heard[Math.Min(i + 1, sent - 1)] == 0);
                if (isSilent) missing++;
                else if (isExact ? Math.Abs(heard[i] - tone(i)) > 0.0001 : Math.Abs(heard[i]) > 0.2001) return 100;
            }
            return missing / 48000.0;
        }

        /// <summary>Waits so long from now on, by the clock of the recording: whatever came before may have taken longer than usual.</summary>
        static void Pass(RecordingSession s, double seconds)
        {
            Wait(s, s.Clock.Length / (double)RecordingClock.Second + seconds);
        }

        /// <summary>A recording that is streamed, to nobody: the music is left out of the stream and stays in the recording.</summary>
        static void Streamed()
        {
            Console.WriteLine("Yayında duyulan ve görülen");
            ProjectStore store = new ProjectStore(Path.Combine(folder, "library"));
            Pretend(Tone("l.m4a", 440, 0.2, 0, 20, 20), Tone("m.m4a", 880, 0.2, 0, 20, 20));
            RecordingSession.Listened = () => List("1|Oyun", "2|Müzik");
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            try
            {
                LiveTarget nobody = LiveTarget.Nobody;
                LiveSounds heard = nobody.Settings.Sounds = new LiveSounds(new[] { new LiveSounds.Heard { Key = "müzik", Name = "Müzik" } });
                LiveMirror mirror = nobody.Settings.Mirror = new LiveMirror();
                RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, SeparateSounds = true, Fps = 30, Live = nobody };
                Guid id = Guid.NewGuid();
                RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), null);
                s.WaitForDevices(3000);
                s.Begin();
                Check(s.Live != null, "yayın başladı " + s.LiveFailure);
                if (s.Live == null)
                {
                    s.Discard();
                    return;
                }
                List<float> sent = new List<float>();
                s.Live.Mixed = delegate(float[] samples, int frames, long first)
                {
                    lock (sent) for (int i = 0; i < frames * 2; i++) sent.Add(samples[i]);
                };
                // The small picture belongs to the one that was drawn when it was asked for: the last but one, mostly.
                Queue<double> drawn = new Queue<double>();
                int pictures = 0, wide = 0, high = 0;
                double worst = 0;
                Gpu gpu = s.Live.Gpu;
                s.Live.Drawn = delegate(Surface canvas, long inStream, long moment)
                {
                    drawn.Enqueue(Mean(gpu.ReadPixels(canvas)));
                    while (drawn.Count > 6) drawn.Dequeue();
                };
                mirror.Seen += delegate(byte[] pixels, int w, int h)
                {
                    double mean = Mean(pixels);
                    pictures++;
                    wide = w;
                    high = h;
                    worst = Math.Max(worst, drawn.Min(d => Math.Abs(d - mean)));
                };
                Wait(s, 1);
                Check(pictures == 0, "kimse bakmazken küçük görüntü çizilmiyor");
                mirror.Rows = 180;
                Wait(s, 3);
                Func<double, double> level = delegate(double pitch)
                {
                    float[] last = new float[24000 * 2];
                    lock (sent) sent.CopyTo(sent.Count - last.Length, last, 0, last.Length);
                    return MediaTest.Strength(last, pitch);
                };
                // Sound that finds its place again is a little higher or lower meanwhile: half a second of it is no longer one
                // tone, but each tenth is.
                Func<double, double> clear = delegate(double pitch)
                {
                    float[] last = new float[24000 * 2];
                    lock (sent) sent.CopyTo(sent.Count - last.Length, last, 0, last.Length);
                    return Enumerable.Range(0, 5).Select(i => MediaTest.Strength(last.Skip(i * 9600).Take(9600).ToArray(), pitch)).OrderBy(x => x).ElementAt(2);
                };
                double game = clear(440), music = level(880);
                // A computer that is busy with something else leaves gaps now and then.
                for (int i = 0; i < 8 && game <= 0.15; i++)
                {
                    Pass(s, 0.5);
                    game = clear(440);
                    music = Math.Max(music, level(880));
                }
                Check(game > 0.15 && music < 0.001, "müzik yayında yok, oyun var: " + game.ToString("0.000") + ", " + music.ToString("0.0000"));
                Check(heard.All.Length == 2 && heard.All.All(h => h.Plays), "ikisi de masadaki listede");
                heard.Set("müzik", true);
                heard.Set("oyun", false);
                Pass(s, 2);
                game = level(440);
                music = clear(880);
                for (int i = 0; i < 8 && (game >= 0.001 || music <= 0.15); i++)
                {
                    Pass(s, 0.5);
                    game = level(440);
                    music = clear(880);
                }
                Check(game < 0.001 && music > 0.15, "değiştirince yer değiştiriyorlar: " + game.ToString("0.0000") + ", " + music.ToString("0.000"));
                Check(pictures > 8 && wide == 320 && high == 180, "küçük görüntü geliyor: " + pictures + " kez, " + wide + " × " + high);
                Check(worst < 3, "gönderilenle aynı: ortalama renk farkı en çok " + worst.ToString("0.0"));
                mirror.Rows = 0;
                Pass(s, 0.2);
                int until = pictures;
                Pass(s, 0.6);
                Check(pictures == until, "masa kapanınca duruyor");
                RecordingResult r = s.Finish();
                Exception problem = r.Project == null ? null : store.Save(r.Project);
                s.Close(r.Project != null && problem == null);
                Check(r.Project != null && r.Project.Sounds.Count == 2, "kayıtta ikisi de var " + r.Reason + problem);
                if (r.Project == null) return;
                string place = store.FolderOf(r.Project);
                foreach (ProgramSound p in r.Project.Sounds)
                    Check(Strength(Path.Combine(place, p.File), p.Name == "Oyun" ? 440 : 880, 1, 3.5) > 0.15, "kayıtta baştan sona duyuluyor: " + p.Name);
            }
            finally
            {
                RecordingSession.Listened = null;
                window.End();
            }
        }

        /// <summary>Viewers, but no long recording: only the last seconds are kept, and a clip can be made of them, also when the stream is just over.</summary>
        static void StreamedAndKept()
        {
            Console.WriteLine("Yayın sürerken yalnızca son saniyeler");
            ProjectStore store = new ProjectStore(Path.Combine(folder, "library"));
            Pretend(Tone("l.m4a", 440, 0.2, 0, 45, 45), Tone("m.m4a", 880, 0.2, 0, 45, 45));
            RecordingSession.Listened = () => List("1|Oyun", "2|Müzik");
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            try
            {
                LiveTarget nobody = LiveTarget.Nobody;
                nobody.Settings.Sounds = new LiveSounds(new[] { new LiveSounds.Heard { Key = "müzik", Name = "Müzik" } });
                nobody.Settings.Shield = new ShieldRules(null) { ReadsTexts = true };
                RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, SeparateSounds = true, Fps = 30, Replay = 3, Live = nobody };
                RecordingSession s = new RecordingSession(Guid.NewGuid(), o, null, null);
                s.WaitForDevices(3000);
                s.Begin();
                Check(s.Live != null && s.Live.Shield != null, "yayın kalkanla başladı " + s.LiveFailure);
                int drawn = 0;
                if (s.Live != null) s.Live.Drawn = delegate { Interlocked.Increment(ref drawn); };
                int before = Directory.GetDirectories(store.Root).Length;
                Wait(s, 4);
                Check(Directory.GetDirectories(store.Root).Length == before, "diske bir şey yazılmıyor");
                RecordingStatus status = s.Poll();
                for (int i = 0; i < 10 && status.Kept < 2.9; i++)
                {
                    Pass(s, 0.5);
                    status = s.Poll();
                }
                Check(status.IsKeeping && status.Kept >= 2.9 && status.Live != null, "son saniyeler saklanıyor: " + status.Kept.ToString("0.0"));
                Clip(s, store, "yayın sürerken klip");
                int sent = drawn;
                for (int i = 0; i < 10 && drawn <= sent + 5; i++) Pass(s, 0.5);
                Check(drawn > sent + 5 && s.Live != null, "klipten sonra yayın sürüyor: " + (drawn - sent) + " görüntü");
                Stopwatch time = Stopwatch.StartNew();
                RecordingResult end = s.EndLive();
                Check(s.Live == null && !end.LiveBegan && time.ElapsedMilliseconds < 4000, "yayın bitiyor, saklama sürüyor: " + time.ElapsedMilliseconds + " ms");
                Clip(s, store, "yayın biter bitmez klip");
                s.Discard();
            }
            finally
            {
                RecordingSession.Listened = null;
                window.End();
            }
        }

        static void Clip(RecordingSession s, ProjectStore store, string what)
        {
            // A computer that was busy with something else gets a second chance to be fast, and only for that.
            if (!Clip(s, store, what, false)) Clip(s, store, what + ", ikinci kez", true);
        }

        /// <returns>false: it is all right, but took too long</returns>
        static bool Clip(RecordingSession s, ProjectStore store, string what, bool isLast)
        {
            Guid id = Guid.NewGuid();
            Stopwatch time = Stopwatch.StartNew();
            s.Hold();
            RecordingClip clip = s.SaveLast(id, store.MakeFolder(id), s.Clock.Position(RecordingClock.Now), Timestamp.Now);
            s.LetGo();
            Exception problem = store.Save(clip.Project);
            clip.Close(problem == null);
            long took = time.ElapsedMilliseconds;
            Check(problem == null && clip.Project.Duration > 2 && clip.Project.Sounds.Count == 2 && (took < 8000 || !isLast),
                what + ": " + clip.Project.Duration.ToString("0.0") + " sn, " + clip.Project.Sounds.Count + " program, " + took + " ms " + problem);
            string music = clip.Project.Sounds.Where(p => p.Name == "Müzik").Select(p => p.File).FirstOrDefault();
            Check(music != null && Strength(Path.Combine(store.FolderOf(clip.Project), music), 880, 0.5, 1.5) > 0.15, "yayından çıkarılan müzik klipte duyuluyor");
            return took < 8000;
        }

        static double Mean(byte[] bgra)
        {
            long sum = 0;
            for (int i = 0; i < bgra.Length; i += 4) sum += bgra[i] + bgra[i + 1] + bgra[i + 2];
            return sum / (bgra.Length * 0.75);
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
        /// <param name="device">See SoundOutput</param>
        public static int Play(double pitch, double silent, string device = null)
        {
            long at = 0, first = (long)(silent * 48000);
            using (SoundOutput output = new SoundOutput(delegate(float[] buffer, int frames)
            {
                for (int i = 0; i < frames; i++, at++) buffer[i * 2] = buffer[i * 2 + 1] = (float)(at < first ? 0 : Math.Sin(2 * Math.PI * pitch * (at - first) / 48000) * Quiet);
            }, device))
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

        static Process Start(double pitch, double silent, string device = "")
        {
            return Process.Start(new ProcessStartInfo(typeof(SoundsTest).Assembly.Location, "--sounds-play " + pitch.ToString(CultureInfo.InvariantCulture) + " " + silent.ToString(CultureInfo.InvariantCulture) + " " + device)
            {
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            });
        }

        /// <summary>
        /// An output that Windows does not use by default, of the same card, where nobody plays: whoever plays something there is not
        /// listened to by a test.
        /// </summary>
        static void RealOutput()
        {
            Console.WriteLine("Windows'un öteki çıkışı");
            string first, forChats;
            List<OtherOutputs.Output> all = CoreAudio.Outputs(out first, out forChats);
            OtherOutputs.Output usual = all.Find(o => o.Id == first);
            List<string> heard = OtherOutputs.Look().Devices;
            OtherOutputs.Output other = usual == null ? null : all.Find(o => heard.Contains(o.Id) && o.Card == usual.Card && !o.Players.ContainsValue(true));
            if (other == null)
            {
                Console.WriteLine("  Bu bilgisayarda kimsenin çalmadığı ikinci bir çıkış yok");
                return;
            }
            using (Process chat = Start(660, 0.5, other.Id))
            {
                try
                {
                    if (chat.StandardOutput.ReadLine() == null)
                    {
                        Console.WriteLine("  O çıkış açılmadı");
                        return;
                    }
                    List<float> samples = new List<float>();
                    bool isAlone = !CoreAudio.Outputs(out first, out forChats).Find(o => o.Id == other.Id).Players.Any(p => p.Value && p.Key != chat.Id);
                    if (!isAlone) return;
                    using (SoundCapture c = SoundCapture.Output(other.Id, delegate(float[] s, int frames, long time, bool jumped) { lock (samples) for (int i = 0; i < frames * 2; i++) samples.Add(s[i]); }))
                    {
                        Check(c.WaitUntilOpen(5000), "açılıyor: 0x" + c.Failure.ToString("X8"));
                        Thread.Sleep(2500);
                        Check(c.Failure == 0, "ve açık kalıyor");
                    }
                    float[] end = samples.Skip(Math.Max(0, samples.Count - 96000)).ToArray();
                    double strength = end.Length < 96000 ? 0 : MediaTest.Strength(end, 660);
                    Check(strength > Quiet * 0.8 && strength < Quiet * 1.2, "orada çalan, olduğu kadar yüksek duyuluyor: " + (strength / Quiet).ToString("0.000"));
                    Thread.Sleep(2100);
                    Check(CoreAudio.PlayingProcesses().Contains((uint)chat.Id), "orada çalan program da ayrı ayrı dinlenenler arasında");
                }
                finally
                {
                    if (!chat.HasExited) chat.Kill();
                }
            }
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
