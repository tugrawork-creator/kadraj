using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Highlights;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --highlights: the best moments of a recording that there is. Nothing is changed. --highlight-test: the rules with made-up
    /// recordings, and a made-up game from the film to the list. Nothing is seen or heard of it.
    /// </summary>
    static class HighlightTest
    {
        public static int Show(string folder)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            Project p = Project.FromText(File.ReadAllText(Path.Combine(folder, "project.json")));
            Stopwatch clock = Stopwatch.StartNew();
            RecordingPulse pulse = RecordingPulse.Of(p, RecordingEvents.Of(p, folder), folder, delegate { }, CancellationToken.None);
            double listening = clock.Elapsed.TotalSeconds;
            clock.Restart();
            bool canRead = pulse.ReadScreen(Path.Combine(folder, p.Screen.File), delegate { }, CancellationToken.None);
            Console.WriteLine(canRead ? string.Format(c, "ekrandaki yazılar {0:0.0} sn", clock.Elapsed.TotalSeconds) : "bu Windows'ta yazı tanıma yok");
            clock.Restart();
            List<Highlight> found = HighlightFinder.Find(pulse);
            Console.WriteLine(string.Format(c, "{0:0} sn; dinlemek {1:0.0} sn, seçmek {2:0} ms; {3} işaret, {4} tepki", p.Duration, listening, clock.Elapsed.TotalMilliseconds, pulse.Marks.Count, pulse.Reactions.Count));
            int n = 0;
            foreach (Highlight h in found) Console.WriteLine(string.Format(c, "{0,3}. {1,6:0.0} sn ({2:0.0} … {3:0.0})  puan {4:0.00}  {5}", ++n, h.Best, h.From, h.Until, h.Score, h.Reasons));
            return 0;
        }

        static int problems;

        static void Check(bool fine, string what)
        {
            Console.WriteLine((fine ? "  geçti  " : "  HATA   ") + what);
            if (!fine) problems++;
        }

        public static int Run()
        {
            CheckRules();
            CheckChat();
            CheckLong();
            CheckOdd();
            CheckIndex();
            CheckCuts();
            CheckClips();
            CheckModel();
            CheckNotes();
            CheckFilm();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems;
        }

        // ------------------------------------------------------------------ The rules

        /// <summary>A game in which nothing happens: always about as loud, always moving, five words on the screen.</summary>
        static RecordingPulse Quiet(double seconds)
        {
            RecordingPulse p = new RecordingPulse { Duration = seconds };
            Random random = new Random(7);
            p.Game = Enumerable.Range(0, p.Steps).Select(i => (float)(-46 + 2 * random.NextDouble())).ToArray();
            p.Pace = Enumerable.Range(0, p.Steps).Select(i => (float)(1e6 * (0.8 + 0.4 * random.NextDouble()))).ToArray();
            p.News = Enumerable.Range(0, p.Steps).Select(i => (float)(random.Next(8) == 0 ? 1 : 0)).ToArray();
            p.Words = Enumerable.Range(0, p.Steps).Select(i => 5f).ToArray();
            return p;
        }

        static void Set(float[] values, double from, double until, float value)
        {
            for (int i = (int)(from / RecordingPulse.Step); i < until / RecordingPulse.Step; i++) values[i] = value;
        }

        static Reaction Shout(double from, double until, double above)
        {
            return new Reaction { From = (long)(from * RecordingClock.Second), Until = (long)(until * RecordingClock.Second), Above = above };
        }

        static string Say(List<Highlight> found)
        {
            return found.Count == 0 ? "hiç" : string.Join(", ", found.Select(h => string.Format(CultureInfo.InvariantCulture, "{0:0.0} ({1:0}-{2:0}) {3} {4:0.00}", h.Best, h.From, h.Until, h.Reasons, h.Score)));
        }

        static void CheckRules()
        {
            Console.WriteLine("Kurallar");
            List<Highlight> found = HighlightFinder.Find(Quiet(600));
            Check(found.Count == 0, "sakin oyunda bir şey yok: " + Say(found));

            RecordingPulse p = Quiet(600);
            p.Marks.Add(100);
            p.Marks.Add(5);
            found = HighlightFinder.Find(p);
            Check(found.Count == 2 && found.All(h => h.Reasons == HighlightReason.Mark) && found.Any(h => h.From == 88 && h.Until == 102) && found.Any(h => h.From == 0 && h.Until == 10), "işaretler, tuştan önceki saniyelerle: " + Say(found));

            p = Quiet(600);
            Set(p.News, 200, 210, 6);
            found = HighlightFinder.Find(p);
            Check(found.Count == 1 && found[0].Reasons == HighlightReason.News && found[0].From <= 200 && found[0].From > 190 && found[0].Until >= 210 && found[0].Until < 220, "ekranda çok şey yazılıyor: " + Say(found));
            Set(p.Pace, 180, 230, 50000);
            found = HighlightFinder.Find(p);
            Check(found.Count == 0, "aynısı resim durgunken, menüde: " + Say(found));
            p = Quiet(600);
            Set(p.News, 200, 210, 6);
            Set(p.Words, 195, 215, 90);
            found = HighlightFinder.Find(p);
            Check(found.Count == 0, "aynısı yazı dolu bir ekranda, tabloda: " + Say(found));

            p = Quiet(600);
            Set(p.Game, 0, 60, RecordingPulse.Silence);
            Set(p.Pace, 0, 60, 20000);
            found = HighlightFinder.Find(p);
            Check(found.Count == 0, "oyunun başlaması bir an değil: " + Say(found));

            p = Quiet(600);
            p.Marks.Add(500);
            p.Reactions.Add(Shout(400, 403, 15));
            Set(p.News, 200, 210, 6);
            Set(p.Game, 300, 303, -30);
            found = HighlightFinder.Find(p);
            Check(string.Join(" ", found.Select(h => h.Reasons)) == "Mark Voice News Game", "sırası: işaret, bağırış, yazılar, ses: " + Say(found));

            p.Marks.Add(212);
            found = HighlightFinder.Find(p);
            Check(found.Count == 4 && found[0].Reasons == (HighlightReason.Mark | HighlightReason.News) && found[0].From <= 200 && found[0].Until >= 214 && found[0].Until < 217, "ikisi bir arada tek an, daha önde: " + Say(found));

            p = Quiet(600);
            Set(p.News, 100, 220, 6);
            found = HighlightFinder.Find(p);
            Check(found.Count > 0 && found.All(h => h.Until - h.From <= 34 && h.From > 90 && h.Until < 230), "iki dakikalık çarpışma bulunuyor, ondan uzun klip çıkmıyor: " + Say(found));

            p = Quiet(600);
            for (int i = 0; i < p.News.Length; i++) p.News[i] += 4;
            found = HighlightFinder.Find(p);
            Check(found.Count == 0, "durmadan akan sohbet bir an değil: " + Say(found));

            p = Quiet(600);
            p.Marks.AddRange(new double[] { 100, 104 });
            found = HighlightFinder.Find(p);
            Check(found.Count == 1 && found[0].From == 88 && found[0].Until == 106, "arka arkaya iki işaret tek klip: " + Say(found));
            p.Marks.Clear();
            for (int i = 0; i < 20; i++) p.Marks.Add(60 + i * 10);
            found = HighlightFinder.Find(p);
            Check(p.Marks.All(m => found.Any(h => h.From <= m && h.Until >= m)) && found.All(h => h.Until - h.From <= 45), "on saniyede bir işaret: " + found.Count + " klip, hiçbiri dışarıda kalmıyor");
            p.Marks.Clear();
            for (int i = 0; i < 16; i++) p.Marks.Add(30 + i * 35);
            found = HighlightFinder.Find(p);
            Check(found.Count == 16, "on altı işaretin hepsi listede: " + found.Count);

            p = Quiet(600);
            Set(p.News, 200, 210, 6);
            for (int i = 0; i < p.Game.Length; i++) p.Game[i] -= 40;
            found = HighlightFinder.Find(p);
            Check(found.Count == 1, "sesi çok kısık bir oyun: " + Say(found));
            Set(p.Game, 0, 600, RecordingPulse.Silence);
            found = HighlightFinder.Find(p);
            Check(found.Count == 1, "sessiz oynanan bir oyun: " + Say(found));
        }

        /// <summary>A chat in which so many messages come every two seconds, and something happened that so many write about nine seconds later</summary>
        static int[] Chatting(double seconds, double usual, Random random, params double[] bursts)
        {
            int[] chat = new int[(int)(seconds / RecordingEvents.ChatStep)];
            for (int i = 0; i < chat.Length; i++) chat[i] = (int)usual + (random.NextDouble() < usual % 1 ? 1 : 0);
            foreach (double at in bursts) for (int k = 0; k < 6; k++) chat[(int)((at + 9) / RecordingEvents.ChatStep) + k] += (int)Math.Ceiling(5 * Math.Max(1, usual));
            return chat;
        }

        static void CheckChat()
        {
            Console.WriteLine("Sohbet");
            RecordingPulse p = Quiet(1200);
            foreach (double usual in new[] { 0, 0.3, 3, 40 })
            {
                Random random = new Random(5);
                p.Chat = Chatting(1200, usual, random);
                List<Highlight> calm = HighlightFinder.Find(p);
                p.Chat = Chatting(1200, usual, random, 400, 900);
                List<Highlight> found = HighlightFinder.Find(p);
                Check(calm.Count == 0 && found.Count == 2 && found.All(h => h.Reasons == HighlightReason.Chat) && found.Any(h => IsNear(h.Best, 400, 4) && h.From < 395 && h.Until > 403) && found.Any(h => IsNear(h.Best, 900, 4)),
                    string.Format(CultureInfo.InvariantCulture, "iki saniyede {0} mesaj gelirken: olaysızda hiç, sonra {1}", usual, Say(found)));
            }
            p.Chat = Chatting(1200, 3, new Random(5), 400);
            p.Reactions.Add(Shout(402, 404, 15));
            List<Highlight> both = HighlightFinder.Find(p);
            Check(both.Count == 1 && both[0].Reasons == (HighlightReason.Voice | HighlightReason.Chat) && both[0].Best == 402 && both[0].Score > 1.9, "bağırınca sohbet de coşarsa tek an, daha önde: " + Say(both));
            p = Quiet(1200);
            p.Chat = Chatting(1200, 3, new Random(5), 400);
            Set(p.Game, 401, 403, -36);
            both = HighlightFinder.Find(p);
            Check(both.Count == 1 && both[0].Reasons == (HighlightReason.Game | HighlightReason.Chat) && IsNear(both[0].Best, 401.75, 1), "yerini daha kesin bilen söylüyor: " + Say(both));
            p = Quiet(1200);
            p.Chat = Enumerable.Range(0, 600).Select(i => i / 60).ToArray();
            Check(HighlightFinder.Find(p).Count == 0, "yavaş yavaş kalabalıklaşan bir sohbet an değil: " + Say(HighlightFinder.Find(p)));
            RecordingEvents e = new RecordingEvents { Chat = new List<int> { 1, 0, 5, 7 } };
            RecordingEvents again = Json.To<RecordingEvents>(Json.Parse(Json.Write(Json.From(e))));
            RecordingFolderTrim(again);
            Check(again.Chat.SequenceEqual(new[] { 1, 0, 5 }), "sayılar kaydın yanında duruyor, sondan sonrası atılıyor");
        }

        static void RecordingFolderTrim(RecordingEvents e)
        {
            Kadraj.Recorder.RecordingRebuilder.Trim(e, 5);
        }

        static void CheckLong()
        {
            RecordingPulse p = Quiet(3 * 3600);
            Random random = new Random(3);
            for (int i = 0; i < 60; i++) Set(p.News, 60 + i * 170, 66 + i * 170, 3 + (float)random.NextDouble() * 4);
            for (int i = 0; i < 20; i++) p.Reactions.Add(Shout(130 + i * 500, 132 + i * 500, 8 + i * 0.5));
            Stopwatch clock = Stopwatch.StartNew();
            List<Highlight> found = HighlightFinder.Find(p);
            clock.Stop();
            List<double> times = found.Select(h => h.Best).OrderBy(t => t).ToList();
            Check(found.Count == 40 && Enumerable.Range(1, 39).All(i => times[i] - times[i - 1] >= 15) && found.Take(20).All(h => (h.Reasons & HighlightReason.Voice) != 0) && clock.ElapsedMilliseconds < 3000,
                "üç saatlik oyundan en iyi 40, başta bağırılan anlar, " + clock.ElapsedMilliseconds + " ms");
        }

        static void CheckOdd()
        {
            RecordingPulse p = new RecordingPulse { Duration = 60 };
            Check(HighlightFinder.Find(p).Count == 0, "sesi de yazısı da bilinmeyen kayıt");
            p.Marks.Add(30);
            Check(HighlightFinder.Find(p).Count == 1, "yalnızca işareti olan kayıt");
            Check(HighlightFinder.Find(new RecordingPulse()).Count == 0, "boş kayıt");
            string wrong = null;
            Random random = new Random(11);
            for (int n = 0; n < 400 && wrong == null; n++)
            {
                p = new RecordingPulse { Duration = random.NextDouble() * (n % 10 == 0 ? 2 : 400) };
                if (n % 3 != 0) p.Game = Noise(random, -120, 0);
                if (n % 5 != 0) p.Pace = Noise(random, 0, 5e6);
                if (n % 4 != 0) p.News = Noise(random, 0, 12);
                if (n % 4 != 0) p.Words = Noise(random, 0, 120);
                if (n % 2 != 0) p.Chat = Enumerable.Range(0, random.Next(300)).Select(i => random.Next(20) == 0 ? random.Next(200) : random.Next(3)).ToArray();
                for (int i = random.Next(6); i > 0; i--) p.Marks.Add(random.NextDouble() * p.Duration);
                for (int i = random.Next(6); i > 0; i--) p.Reactions.Add(Shout(random.NextDouble() * p.Duration, p.Duration, random.NextDouble() * 40));
                try
                {
                    List<Highlight> found = HighlightFinder.Find(p);
                    if (found.Any(h => h.From < 0 || h.Until > p.Duration || h.Until <= h.From || double.IsNaN(h.Score)) || Enumerable.Range(1, Math.Max(0, found.Count - 1)).Any(i => found[i].Score > found[i - 1].Score))
                        wrong = n + ": " + Say(found);
                }
                catch (Exception e)
                {
                    wrong = n + ": " + e.GetType().Name + " " + e.Message;
                }
            }
            Check(wrong == null, "400 rastgele kayıt" + (wrong == null ? "" : ", " + wrong));
        }

        /// <summary>Not always as long as the recording</summary>
        static float[] Noise(Random random, double least, double most)
        {
            return Enumerable.Range(0, random.Next(900)).Select(i => (float)(least + (most - least) * random.NextDouble())).ToArray();
        }

        // ------------------------------------------------------------------ From a moment to a clip

        static bool IsNear(double a, double b, double most = 0.001)
        {
            return Math.Abs(a - b) <= most;
        }

        /// <summary>Where the clip of a mark at 100 begins and ends (it would be 88 and 102) while somebody speaks, with pauses at these places</summary>
        static Highlight Cut(float voice, params double[] pauses)
        {
            RecordingPulse p = Quiet(600);
            p.Speech = Enumerable.Range(0, 6000).Select(i => voice + (i * 7 % 5 - 2)).ToArray();
            foreach (double at in pauses) for (int i = -2; i < 2; i++) p.Speech[(int)Math.Round(at * 10) + i] = -58;
            p.Marks.Add(100);
            return HighlightFinder.Find(p).Single();
        }

        static void CheckCuts()
        {
            Console.WriteLine("Kesim yerleri");
            Highlight h = Cut(-20, 87.4, 103.1);
            Check(IsNear(h.From, 87.5) && IsNear(h.Until, 103), string.Format(CultureInfo.InvariantCulture, "konuşurken en yakın iki kelime arası: {0:0.0} - {1:0.0}", h.From, h.Until));
            h = Cut(-20, 88, 102);
            Check(h.From == 88 && h.Until == 102, "zaten iki kelimenin arasındaysa yerinde kalıyor");
            h = Cut(-20, 80, 110);
            Check(h.From == 88 && h.Until == 102, "yakında ara yoksa yerinde kalıyor");
            h = Cut(-65);
            Check(h.From == 88 && h.Until == 102, "kimse konuşmuyorsa yerinde kalıyor");
            h = Cut(-20, 88.9, 100.2);
            Check(h.From <= 100 && h.Until >= 100 && h.Until - h.From > 9, string.Format(CultureInfo.InvariantCulture, "an klibin içinde kalıyor: {0:0.0} - {1:0.0}", h.From, h.Until));
            RecordingPulse p = Quiet(600);
            Set(p.News, 200, 202, 6);
            List<Highlight> found = HighlightFinder.Find(p);
            Check(found.Count == 1 && found[0].Until - found[0].From >= 10 && found[0].From > 185 && found[0].Until < 215, "kısa bir an da en az on saniye: " + Say(found));
            p = new RecordingPulse { Duration = 6 };
            p.Marks.Add(4);
            found = HighlightFinder.Find(p);
            Check(found.Count == 1 && found[0].From == 0 && found[0].Until == 6, "altı saniyelik kayıt: " + Say(found));
        }

        static Highlight At(double from, double until)
        {
            return new Highlight { From = from, Until = until, Best = (from + until) / 2, Score = 1, Reasons = HighlightReason.Mark };
        }

        static Project Recorded(bool hasCamera)
        {
            Project p = Project.New("Oyun", 600, new ScreenSource { PixelWidth = 1920, PixelHeight = 1080, Game = true }, hasCamera ? new CameraSource { PixelWidth = 1280, PixelHeight = 720 } : null);
            p.VideoTexts = new VideoTexts();
            return p;
        }

        static string Say(Project p)
        {
            return string.Join(" + ", p.Clips.Select(c => string.Format(CultureInfo.InvariantCulture, "{0:0.#}-{1:0.#}{2}", c.SourceStart, c.SourceEnd, c.Speed == 1 ? "" : " ×" + c.Speed)));
        }

        /// <summary>The editor would leave it as it is.</summary>
        static bool IsInOrder(Project clip)
        {
            Project tidy = Json.Copy(clip);
            Editor.EditorModel.Normalize(tidy, clip);
            return Json.Same(tidy, clip) && Json.Same(Project.FromText(clip.ToText()).Clips, clip.Clips);
        }

        static void CheckClips()
        {
            Console.WriteLine("Klipler");
            Project p = Recorded(false);
            string before = p.ToText();
            Project clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Same);
            Check(Say(clip) == "100-114" && clip.VideoTexts == null && Json.Same(clip.Style, p.Style) && IsInOrder(clip) && p.ToText() == before, "bir an, kaydın biçiminde: " + Say(clip));
            clip = HighlightClips.Of(p, new[] { At(300, 312), At(100, 114), At(110, 124) }, ClipShape.Same);
            Check(Say(clip) == "100-124 + 300-312" && IsInOrder(clip) && IsNear(HighlightClips.Length(p, new[] { At(300, 312), At(100, 114), At(110, 124) }), 36), "üç an tek videoda, oluş sırasıyla, ortak saniyeler bir kez: " + Say(clip));

            p.Clips = new List<Clip> { new Clip { SourceStart = 50, SourceEnd = 105 }, new Clip { SourceStart = 108, SourceEnd = 200, Speed = 2 } };
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Same);
            Check(Say(clip) == "100-105 + 108-114 ×2" && IsInOrder(clip) && IsNear(HighlightClips.Length(p, new[] { At(100, 114) }), 8), "kullanıcının kestiği dışarıda, hızlandırdığı hızlı: " + Say(clip));
            Check(HighlightClips.Length(p, new[] { At(20, 40) }) == 0 && HighlightClips.Length(p, new[] { At(300, 320) }) == 0, "tümü kesilmişse geriye bir şey kalmıyor");
            p.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 103 }, new Clip { SourceStart = 108.5, SourceEnd = 600 } };
            // A word is short, and it must not come back.
            Project word = Json.Copy(p);
            word.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 105 }, new Clip { SourceStart = 105.15, SourceEnd = 600 } };
            string cut = Say(HighlightClips.Of(word, new[] { At(100, 114) }, ClipShape.Same)), joined = Say(HighlightClips.Of(Recorded(true), new[] { At(100, 114), At(114.1, 120) }, ClipShape.Same));
            Check(HighlightClips.Of(word, new[] { At(100, 114) }, ClipShape.Same).Clips.Count == 2 && HighlightClips.Of(Recorded(true), new[] { At(100, 114), At(114.1, 120) }, ClipShape.Same).Clips.Count == 1,
                "kesilen kısacık kelime klipte de yok, yan yana iki an ise kesintisiz: " + cut + " | " + joined);

            clip = HighlightClips.Of(p, new[] { At(100, 112) }, ClipShape.Same);
            clip.Id = Guid.NewGuid();
            Project several = HighlightClips.Of(p, new[] { At(100, 112), At(150, 162) }, ClipShape.Same);
            several.Id = Guid.NewGuid();
            Highlight[] none = new Highlight[0];
            // Of a short recording a clip has nearly all: it is known by its shape, or by its name if the recording has that shape already.
            Project brief = Json.Copy(p), whole = Json.Copy(p), turned = Json.Copy(p), later = Json.Copy(p);
            foreach (Project x in new[] { brief, whole, turned, later }) x.Clips = new List<Clip> { new Clip { SourceEnd = 14 } };
            turned.Style.Aspect = AspectRatio.Portrait9x16;
            turned.Clips[0].SourceStart = 0.4;
            later.Style.Aspect = AspectRatio.Portrait9x16;
            later.Clips[0].SourceStart = 3;
            whole.Name = "An 1 · Maç (2)";
            Project next = Json.Copy(brief);
            next.Style.Aspect = AspectRatio.Portrait9x16;
            Check(ReadyClip.IsSame(turned, next, "?", true) && !ReadyClip.IsSame(brief, next, "?", true) && !ReadyClip.IsSame(later, next, "?", true), "kısa kaydın dikey klibi tanınıyor, kopyası klip sayılmıyor");
            Check(ReadyClip.IsSame(whole, brief, "An 1 · Maç", false) && !ReadyClip.IsSame(whole, brief, "An 2 · Maç", false) && !ReadyClip.IsSame(p, brief, "An 1 · Maç", false), "dikey kayıtta adından tanınıyor");
            Check(HighlightClips.IsOfSameFilm(clip, p) && !HighlightClips.IsOfSameFilm(p, p) && HighlightClips.MiddleOf(clip, p, none) == 106 && HighlightClips.MiddleOf(several, p, none) == null, "ortası kesik anın klibi de tanınıyor, birleşik klip o anın değil");
            // The user has cut out nearly everything between the moments, so nothing seems to be missing in a video of all of them.
            p.Clips = new List<Clip> { new Clip { SourceStart = 95, SourceEnd = 112 }, new Clip { SourceStart = 200, SourceEnd = 214 }, new Clip { SourceStart = 295, SourceEnd = 314 } };
            Highlight[] three = { At(200, 212), At(100, 112), At(300, 312) };
            several = HighlightClips.Of(p, three, ClipShape.Same);
            clip = HighlightClips.Of(p, three.Take(1), ClipShape.Same);
            several.Id = clip.Id = Guid.NewGuid();
            Check(HighlightClips.MiddleOf(several, p, three) == null && HighlightClips.MiddleOf(clip, p, three) == 206, "aradakiler kayıttan kesilmişse de birleşik klip ortadaki anın değil: " + Say(several));
            clip.Clips[0].SourceEnd = 230;
            Check(HighlightClips.MiddleOf(clip, p, three.Concat(new[] { At(216, 228) })) == 215, "komşusuna uzatılan anın klibi tanınıyor");

            p = Recorded(false);
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Upright);
            Check(clip.Style.Aspect == AspectRatio.Portrait9x16 && clip.Style.Padding == 0 && Arrangement.IsFilled(clip) && IsNear(clip.Crop.X + clip.Crop.Width / 2, 0.5) && IsInOrder(clip), "dikey, kamerasız: ortası dolduruyor");
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.UprightWhole);
            Check(clip.Style.Aspect == AspectRatio.Portrait9x16 && clip.Crop == null && clip.Style.Background.Kind == BackgroundKind.Video && IsInOrder(clip), "dikey, tamamı: boşlukta bulanık hâli");
            p.Crop = new Crop { X = 0.1, Y = 0.1, Width = 0.5, Height = 0.5 };
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Upright);
            Check(Arrangement.IsFilled(clip) && clip.Crop.X >= 0.1 && clip.Crop.X + clip.Crop.Width <= 0.6 + 1e-9 && clip.Crop.Y >= 0.1 - 1e-9, "dikey: kullanıcının kırptığı yerin dışı görünmüyor");

            p = Recorded(true);
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Upright);
            Check(Arrangement.IsStacked(clip) && IsInOrder(clip), "dikey, kameralı: yüz üstte, oyun altta");
            p.CameraStyle.Visible = false;
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Upright);
            Check(!clip.CameraStyle.Visible && Arrangement.IsFilled(clip) && IsInOrder(clip), "kamerasını gizleyenin yüzü klipte de yok");

            p = Recorded(false);
            p.Screen.Kind = ScreenSource.FilmKind;
            p.CameraStyle.Visible = false;      // as FilmImport makes it
            Crop face = new Crop { X = 0.02, Y = 0.7, Width = 0.2, Height = 0.25 };
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Upright, face);
            Check(clip.IsFaceInFilm && Arrangement.IsStacked(clip) && IsInOrder(clip), "yayın kaydında yüzün yeri biliniyorsa o üstte");
            clip = HighlightClips.Of(p, new[] { At(100, 114) }, ClipShape.Same, face);
            Check(clip.Face == null, "yatayda yüz ikinci kez konmuyor");
            Check(HighlightClips.NameOf(p, 3, false) == Text.Format("An %lld · %@", 3, "Oyun") && HighlightClips.NameOf(p, 0, true).EndsWith("Oyun"), "adı: " + HighlightClips.NameOf(p, 3, true) + ", " + HighlightClips.NameOf(p, 0, false));
        }

        /// <summary>What the window keeps when there is a better list, and when something is cut out in the editor</summary>
        static void CheckModel()
        {
            Console.WriteLine("Penceredeki liste");
            Project p = Recorded(false);
            Highlight first = At(100, 114), second = At(300, 312), better = At(200, 212);
            HighlightModel model = new HighlightModel(p);
            model.Take(new[] { first, second });
            Check(model.Selected == first && Say(model.Clip) == "100-114", "ilk listenin en iyisi görünüyor");
            model.Take(new[] { better, At(101, 113), At(302, 314) });
            Check(model.Selected == better && model.Moments.Count == 3, "kimse bakmıyorsa yeni listenin en iyisi");

            model = new HighlightModel(p);
            model.Take(new[] { first, second });
            model.Hold();
            Project seen = model.Clip;
            model.Take(new[] { better, At(101, 113), At(302, 314) });
            Check(model.Selected == first && model.Clip == seen && model.Moments.IndexOf(first) == 1 && model.Moments.Count == 3, "izlenen an yerinde kalıyor, yalnızca sırası değişiyor");
            model.Tick(model.Moments[2], true);
            model.Take(new[] { better });
            Check(model.Selected != better && model.Moments.Count == 2 && model.TickedCount == 1, "seçilen, yeni listede olmasa da kalıyor: " + Say(model.Moments.ToList()));
            string key = model.Key;
            seen = model.Clip;
            model.Select(better);
            Check(model.Key != key && model.Clip != seen, "başka an, başka klip");
            model.Select(model.Moments[1]);
            Check(model.Key == key, "geri dönünce aynı klip");
            model.Shape = ClipShape.UprightWhole;
            Check(model.Key != key, "başka biçim, başka klip");
            model.Shape = ClipShape.Same;
            model.FoundFace = new Crop { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 };
            Check(model.Key == key, "yatayda yüzün yeri bir şey değiştirmiyor");
            model.Stretch(model.Selected, model.Selected.From - 1, model.Selected.Until);
            Check(model.Key != key, "başı başka yerdeyse başka klip");

            // Whoever has set the ends of a moment and gone on to the next one keeps it when the better list comes.
            Highlight set = At(100, 114), next = At(300, 312);
            model = new HighlightModel(p);
            model.Take(new[] { set, next });
            model.Stretch(set, 109, 114);
            model.Select(next);
            model.Take(new[] { better, At(100, 114), At(302, 314) });
            Check(model.Moments.Contains(set) && model.Moments.Contains(next) && model.Moments.Count == 3 && set.From == 109 && set.Until == 114 && set.Best == 109, "ucu ayarlanan an yeni listede de öyle: " + Say(model.Moments.ToList()));
            model.Stretch(set, 100, 114);
            Check(set.Best == 107, "ucu geri çekilince en iyi yeri de geri geliyor: " + set.Best);
            model.Point(400);
            Highlight own = model.Selected;
            model.Stretch(own, own.From, own.Until + 5);
            model.Point(500);
            Check(model.Moments.Contains(own) && model.Moments.Count == 5, "ucu ayarlanan kendi anı bakınırken kaybolmuyor");
            // The better list may come while such a moment is cut out, and one that was made longer may reach over the next one.
            Highlight longer = At(100, 112), beside = At(116, 128);
            model = new HighlightModel(p);
            model.Take(new[] { longer, beside });
            model.Stretch(longer, 100, 126);
            model.Take(new[] { At(117, 127), At(101, 111) });
            Check(model.Moments.Count == 2 && model.Moments[0].From == 117 && model.Moments[1] == longer && longer.Until == 126, "uzatılan an komşusunun yerine geçmiyor: " + Say(model.Moments.ToList()));
            Project without = Json.Copy(p);
            without.Clips = new List<Clip> { new Clip { SourceStart = 200, SourceEnd = 600 } };
            model.Recording = without;
            bool isGone = !model.Moments.Contains(longer);
            model.Take(new[] { At(300, 312), At(101, 111) });
            model.Recording = p;
            Check(isGone && model.Moments.Contains(longer) && model.Moments.Count == 2 && longer.Until == 126, "kesmeyi geri alan, ayarladığı ucu yeni listede de buluyor: " + Say(model.Moments.ToList()));
            // A moment that was made shorter is cut out, but not all of the longer one that the better list has instead.
            Highlight shorter = At(97, 109), wide = At(75, 106);
            model = new HighlightModel(p);
            model.Take(new[] { shorter, second });
            model.Stretch(shorter, 101, 108);
            without.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 100 }, new Clip { SourceStart = 110, SourceEnd = 600 } };
            model.Recording = without;
            model.Take(new[] { wide, At(301, 311) });
            isGone = !model.Moments.Contains(shorter) && model.Moments.Contains(wide) && model.Moments.Count == 2;
            model.Recording = p;
            Check(isGone && model.Moments.Contains(shorter) && shorter.From == 101 && shorter.Until == 108, "kesilen an, kalan yeni anın yerini tutmuyor: " + Say(model.Moments.ToList()));
            Check(model.Moments.Count == 2 && model.Moments[0] == shorter, "kesme geri alınınca aynı an listede iki kez durmuyor");
            // Also if the better list was there before the cut.
            model.Recording = without;
            Check(model.Moments.Count == 2 && model.Moments[0] == wide, "yeniden kesilince yerine bulunan geliyor: " + Say(model.Moments.ToList()));
            model.Tick(wide, true);
            model.Recording = p;
            Check(model.Moments.Count == 3 && model.IsTicked(wide) && model.Moments.Contains(shorter), "bu arada seçilen, kesme geri alınınca da kalıyor: " + Say(model.Moments.ToList()));
            shorter = At(97, 109);
            wide = At(75, 106);
            model = new HighlightModel(p);
            model.Take(new[] { shorter, second });
            model.Stretch(shorter, 101, 108);
            model.Take(new[] { wide, At(301, 311) });
            bool isOne = model.Moments.Count == 2 && model.Moments[0] == shorter;
            model.Recording = without;
            Check(isOne && model.Moments.Count == 2 && model.Moments[0] == wide, "kesme yeni listeden sonra gelince de: " + Say(model.Moments.ToList()));
            Highlight again = At(98, 110);
            model.Take(new[] { At(300, 312), again });
            bool isSame = model.Selected == wide && model.Moments.Count == 2 && model.Moments[1] == wide;
            model.Recording = p;
            Check(isSame && model.Moments.Count == 2 && model.Moments[1] == shorter && model.Moments[0].From == 300, "bir liste daha gelince de tek duruyor: " + Say(model.Moments.ToList()));
            Check(model.Selected == shorter, "bakan, o anın geri gelen halinde kalıyor");
            // Seconds of the recording are not seconds of a video that was made faster.
            Project fast = Json.Copy(p);
            fast.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 600, Speed = 4 } };
            Highlight brief = At(100, 112);
            model = new HighlightModel(fast);
            model.Take(new[] { brief, At(300, 312) });
            model.Stretch(brief, 105, 108);
            Check(model.Point(400) && model.Moments.Contains(brief) && model.Point(1), "hızlandırılmış kayıtta kısa an listede kalıyor, en başa da tıklanıyor");
            Project slow = Json.Copy(p);
            slow.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 90 }, new Clip { SourceStart = 100, SourceEnd = 101.5, Speed = 0.25 }, new Clip { SourceStart = 110, SourceEnd = 600 } };
            model = new HighlightModel(slow);
            model.Take(new[] { At(92, 104), second });
            Check(model.Moments.Count == 2 && model.Point(100.5), "yavaşlatılan bir buçuk saniye izlenecek kadar uzun: " + Say(model.Moments.ToList()));
            // A shape is a choice, too.
            model = new HighlightModel(p);
            model.Take(new[] { first });
            model.Shape = ClipShape.Upright;
            model.Take(new[] { better, first });
            Check(model.Selected == first, "biçim seçilince görünen an yerinde kalıyor");

            List<Highlight> many = Enumerable.Range(0, 40).Select(i => new Highlight { From = 10 + i * 14, Until = 20 + i * 14, Best = 15 + i * 14, Score = 40 - i, Reasons = HighlightReason.Voice }).ToList();
            model = new HighlightModel(p);
            model.Take(many);
            Check(model.Moments.SequenceEqual(many.Take(12)), "kırk andan en iyi on ikisi");
            Project cut = Json.Copy(p);
            cut.Clips = new List<Clip> { new Clip { SourceStart = 290, SourceEnd = 600 } };
            model.Recording = cut;
            Check(model.Moments.SequenceEqual(many.Skip(20).Take(12)) && model.Selected == many[20], "en iyileri kesilmişse yerlerine sıradakiler geliyor");
            Check(!model.Point(100) && model.Selected == many[20], "kesilen yere tıklanmıyor");
            Check(model.Point(400) && HighlightModel.IsOwn(model.Selected) && model.Moments.Count == 13 && Say(model.Clip) == "392-404", "kalan yere tıklanıyor: " + Say(model.Clip));
            model.Point(500);
            Check(model.Moments.Count == 13 && Say(model.Clip) == "492-504", "etrafa bakanın bir kendi anı var");
            model.Recording = p;
            Check(model.Moments.Take(12).SequenceEqual(many.Take(12)) && HighlightModel.IsOwn(model.Selected), "geri gelince en iyiler yine başta");
            many.ForEach(h => h.Reasons = HighlightReason.Mark);
            model.Take(many);
            Check(model.Moments.Count == 40 && !HighlightModel.IsOwn(model.Selected) && Say(model.Clip) == "492-504", "kullanıcının işaretlerinin hepsi görünüyor, kendi seçtiği onlardan biriymiş");

            cut.Clips = new List<Clip> { new Clip { SourceStart = 50, SourceEnd = 105 }, new Clip { SourceStart = 108, SourceEnd = 200, Speed = 2 } };
            model.Recording = cut;
            string gone = string.Join(" ", model.CutBetween(0, 600).Select(h => string.Format(CultureInfo.InvariantCulture, "{0:0.#}-{1:0.#}", h.From, h.Until)));
            Check(Math.Abs(model.Kept(At(100, 114), 106) - 104.95) < 0.001 && model.Kept(At(100, 114), 107) == 108 && model.Kept(At(100, 114), 103) == 103 && model.Kept(At(300, 312), 306) == 306, "resmi hep kalan bir yerden: " + model.Kept(At(100, 114), 106) + " " + model.Kept(At(100, 114), 107));
            Check(gone == "0-50 105-108 200-600" && model.CutBetween(60, 100).Count == 0 && model.CutBetween(106, 106).Count == 1 && model.CutBetween(150, 150).Count == 0, "kesilen yerler: " + gone);
        }

        static void CheckNotes()
        {
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-notes-" + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, HighlightNotes.FileName);
            Directory.CreateDirectory(folder);
            try
            {
                Project p = Recorded(false);
                Check(HighlightNotes.Load(folder, p) == null, "notu olmayan kayıt");
                List<Highlight> all = new List<Highlight> { At(100, 114.12345), At(20, 30), At(590, 600) };
                all[1].Reasons = HighlightReason.Voice | HighlightReason.News;
                HighlightReport report = new HighlightReport { Moments = all, Curve = new[] { 0, 0.254f, 1 } };
                HighlightNotes.Save(folder, p, report);
                HighlightReport read = HighlightNotes.Load(folder, p);
                Check(read != null && Say(read.Moments) == Say(all) && read.Moments[1].Reasons == all[1].Reasons, "yazılan geri okunuyor: " + (read == null ? "hiç" : Say(read.Moments)));
                Check(read != null && read.Curve != null && string.Join(" ", read.Curve.Select(c => Math.Round(c * 100))) == "0 25 100", "nabzı da");
                HighlightNotes.Save(folder, p, new HighlightReport());
                read = HighlightNotes.Load(folder, p);
                Check(read != null && read.Moments.Count == 0 && read.Curve == null, "“bir şey bulunamadı” da bir sonuç");
                HighlightNotes.Save(folder, p, report);
                string whole = File.ReadAllText(file);
                p.Duration = 700;
                Check(HighlightNotes.Load(folder, p) == null, "başka uzunlukta bir kaydın notu sayılmıyor");
                p.Duration = 600;
                File.WriteAllText(file, whole + new string(' ', 1 << 20));
                Check(HighlightNotes.Load(folder, p) == null, "dev bir not okunmuyor");
                report.Moments = Enumerable.Range(0, 1000).Select(i => new Highlight { From = i * 0.4 + 0.123, Until = i * 0.4 + 12.345, Best = i * 0.4 + 6.789, Score = 1.234, Reasons = (HighlightReason)15 }).ToList();
                report.Curve = Enumerable.Repeat(1f, HighlightFinder.MostOfCurve).ToArray();
                HighlightNotes.Save(folder, p, report);
                read = HighlightNotes.Load(folder, p);
                Check(read != null && read.Moments.Count == 1000 && read.Curve.Length == HighlightFinder.MostOfCurve, "bin işaretli bir oyunun notu okunuyor: " + new FileInfo(file).Length / 1000 + " KB");

                Random random = new Random(23);
                string wrong = null;
                string[] odd = { "null", "-5", "1e300", "\"x\"", "[]", "{}", "700", "0", "true", "[[[[" };
                for (int n = 0; n < 1000 && wrong == null; n++)
                {
                    string text = whole;
                    if (n % 2 == 0)
                    {
                        // Another value in the place of a number
                        System.Text.RegularExpressions.MatchCollection numbers = System.Text.RegularExpressions.Regex.Matches(whole, @"[0-9][0-9.]*");
                        System.Text.RegularExpressions.Match m = numbers[random.Next(numbers.Count)];
                        text = whole.Substring(0, m.Index) + odd[random.Next(odd.Length)] + whole.Substring(m.Index + m.Length);
                    }
                    else text = whole.Remove(random.Next(whole.Length), 1).Insert(random.Next(whole.Length - 1), ((char)random.Next(32, 126)).ToString());
                    File.WriteAllText(file, text);
                    try
                    {
                        read = HighlightNotes.Load(folder, p);
                        if (read != null && read.Moments.Any(h => !(h.From >= 0 && h.Until <= 600 && h.Best >= h.From && h.Best <= h.Until && h.Until > h.From))) wrong = n + ": " + Say(read.Moments);
                        if (read != null && read.Curve != null && read.Curve.Any(c => !(c >= 0 && c <= 1))) wrong = n + ": " + string.Join(" ", read.Curve);
                    }
                    catch (Exception e)
                    {
                        wrong = n + ": " + e.GetType().Name + " " + text;
                    }
                }
                Check(wrong == null, "1000 bozuk not" + (wrong == null ? "" : ", " + wrong));
                Directory.Delete(folder, true);
                HighlightNotes.Save(folder, p, report);
                Check(!Directory.Exists(folder), "silinmiş bir kaydın klasörü geri gelmiyor");
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        // ------------------------------------------------------------------ The index of a film

        static byte[] Box(string type, params byte[][] parts)
        {
            byte[] body = parts.SelectMany(p => p).ToArray();
            return Numbers(body.Length + 8).Concat(System.Text.Encoding.ASCII.GetBytes(type)).Concat(body).ToArray();
        }

        static byte[] Numbers(params long[] values)
        {
            return values.SelectMany(v => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }).ToArray();
        }

        /// <summary>Ten seconds with 30 pictures each and no picture in them, made by hand. As many programs write it: each picture is
        /// shown two later than its turn, and an edit list says so.</summary>
        static byte[] Index(bool haveOneSize)
        {
            const int count = 300, every = 60, shift = 2000;
            byte[] nothing = Numbers(0);
            long[] sizes = Enumerable.Range(0, count).Select(i => i % every == 0 ? 50000L : i < count / 2 ? 1000 : 5000).ToArray();
            long[] keys = Enumerable.Range(0, count / every).Select(i => i * every + 1L).ToArray();
            byte[] table = Box("stbl",
                Box("stsd", nothing, Numbers(1), Numbers(86), System.Text.Encoding.ASCII.GetBytes("avc1"), new byte[78]),
                Box("stts", nothing, Numbers(2, 100, 1000, 200, 1000)),
                Box("ctts", nothing, Numbers(3, 1, shift, 1, shift, count - 2, shift)),
                Box("stss", nothing, Numbers(keys.Length), Numbers(keys)),
                haveOneSize ? Box("stsz", nothing, Numbers(700, count)) : Box("stsz", nothing, Numbers(0, count), Numbers(sizes)));
            return Box("ftyp", new byte[8]).Concat(Box("moov",
                Box("mvhd", nothing, Numbers(0, 0, 1000, 10000), new byte[80]),
                Box("trak",
                    Box("tkhd", nothing, new byte[36], Numbers(1 << 16, 0, 0, 0, 1 << 16, 0, 0, 0, 1 << 30), new byte[8]),
                    Box("edts", Box("elst", nothing, Numbers(1, 10000, shift, 1 << 16))),
                    Box("mdia",
                        Box("mdhd", nothing, Numbers(0, 0, 30000, count * 1000), new byte[4]),
                        Box("hdlr", nothing, Numbers(0), System.Text.Encoding.ASCII.GetBytes("vide"), new byte[13]),
                        Box("minf", table))))).ToArray();
        }

        static void CheckIndex()
        {
            Mp4Info info = Read(Index(false));
            float[] pace = info.Pace;
            string keys = string.Join(" ", info.Keys.Select(k => k.ToString("0.###", CultureInfo.InvariantCulture)));
            Check(pace != null && pace.Length == 20 && pace[0] == 50000 + 14 * 1000 && pace[1] == 15 * 1000 && pace[12] == 50000 + 14 * 5000 && pace[19] == 15 * 5000 && keys == "0 2 4 6 8",
                "dizin: her adımın boyutu, anahtar kareler " + keys);
            pace = Read(Index(true)).Pace;
            Check(pace != null && pace.Length == 20 && pace.All(b => b == 15 * 700), "her kare aynı boyutta");

            // Counts and lengths that mean nothing, and any other damage
            byte[] whole = Index(false), one = Index(true);
            Random random = new Random(17);
            string wrong = null;
            long slowest = 0;
            Stopwatch clock = new Stopwatch();
            for (int n = 0; n < 3000 && wrong == null; n++)
            {
                byte[] broken = (byte[])(n % 2 == 0 ? whole : one).Clone();
                for (int i = random.Next(1, 6); i > 0; i--)
                {
                    int at = random.Next(60, broken.Length - 4);
                    if (n % 3 == 0) broken[at] = (byte)random.Next(256);
                    else
                    {
                        // Whole numbers lie at places that can be divided by four in most parts of it.
                        long value = new long[] { 0, 1, 0x7fffffff, 0x80000000, 0xffffffff, 0x01000000 }[random.Next(6)];
                        Numbers(value).CopyTo(broken, at / 4 * 4);
                    }
                }
                if (n % 7 == 0) Array.Resize(ref broken, random.Next(60, broken.Length));
                clock.Restart();
                try
                {
                    info = Read(broken);
                    pace = info.Pace;
                    if (pace != null && (pace.Length > 86400 / RecordingPulse.Step || pace.Any(b => float.IsNaN(b) || b < 0)) || info.Keys.Any(k => !(k >= 0 && k < 86400))) wrong = n + ": olamayacak değerler";
                }
                catch (Exception e)
                {
                    wrong = n + ": " + e.GetType().Name;
                }
                slowest = Math.Max(slowest, clock.ElapsedMilliseconds);
            }
            // The slowest one that there can be: as many pictures as the index can speak of, and none lasts any time.
            byte[] endless = Index(true);
            int times = Find(endless, "stts"), sizes = Find(endless, "stsz");
            Numbers(1, 0xffffffff, 0).CopyTo(endless, times + 8);
            Numbers(1, 0xffffffff).CopyTo(endless, sizes + 8);
            clock.Restart();
            Read(endless);
            Check(wrong == null && slowest < 1500 && clock.ElapsedMilliseconds < 1500, "3000 bozuk dizin: " + (wrong ?? "en uzunu " + slowest + " ms") + ", dört milyar kare diyen " + clock.ElapsedMilliseconds + " ms");
        }

        static Mp4Info Read(byte[] film)
        {
            using (MemoryStream s = new MemoryStream(film)) return Mp4Info.Read(s, RecordingPulse.Step);
        }

        /// <summary>Where the name of a box stands</summary>
        static int Find(byte[] file, string type)
        {
            byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
            for (int i = 0; i + 4 <= file.Length; i++) if (file[i] == name[0] && file[i + 1] == name[1] && file[i + 2] == name[2] && file[i + 3] == name[3]) return i;
            return -1;
        }

        // ------------------------------------------------------------------ From the film to the list

        public const int Width = 960, Height = 540;
        /// <summary>When the made-up game begins, when there is a fight in it, when it gets loud, and when it ends (seconds)</summary>
        public const double Begins = 10, Fight = 40, Peace = 48, Bang = 70, Ends = 90;

        static readonly string[] Vocabulary = ("anchor basket candle dragon eleven falcon garden hammer island jungle kettle ladder magnet needle orange pepper quarry ribbon saddle tunnel " +
            "umbrella velvet window yellow zipper armour bridge copper desert engine forest goblet hunter insect jacket knight lantern meadow number oyster pirate rocket silver temple uncle " +
            "violin walnut wizard zebra acorn bottle castle dinner empire flower guitar helmet income jumper kitten legend monkey nephew onions planet rabbit spider turtle upward vessel winter").Split(' ');

        /// <summary>White words on dark bars, as games write them; what is empty is transparent.</summary>
        static byte[] Write(IEnumerable<string> words, int columns, int left, int top)
        {
            byte[] pixels = new byte[Width * Height * 4];
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
                using (System.Drawing.Font f = new System.Drawing.Font("Segoe UI", 15, System.Drawing.FontStyle.Bold))
                {
                    int i = 0;
                    foreach (string word in words)
                    {
                        int x = left + i % columns * 125, y = top + i / columns * 38;
                        g.FillRectangle(System.Drawing.Brushes.Black, x, y, 118, 32);
                        g.DrawString(word, f, System.Drawing.Brushes.White, x + 6, y + 1);
                        i++;
                    }
                }
                System.Drawing.Imaging.BitmapData d = b.LockBits(new System.Drawing.Rectangle(0, 0, Width, Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0, pixels, 0, pixels.Length);
                b.UnlockBits(d);
            }
            return pixels;
        }

        static void CheckFilm()
        {
            Console.WriteLine("Uydurma oyun, filmden listeye");
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-highlights-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string film = Path.Combine(folder, "screen.mp4");
                Stopwatch clock = Stopwatch.StartNew();
                using (Gpu gpu = new Gpu()) WriteGame(gpu, film);
                Console.WriteLine("  film " + (int)Ends + " sn, " + new FileInfo(film).Length / 1000000 + " MB, " + clock.ElapsedMilliseconds + " ms");

                Mp4Info info = Mp4Info.Read(film, RecordingPulse.Step);
                float[] pace = info.Pace;
                List<double> keys = info.Keys;
                double menu = pace.Skip(4).Take(10).Average(), game = pace.Skip(60).Take(60).Average();
                Check(Math.Abs(pace.Length * RecordingPulse.Step - Ends) <= 1 && Math.Abs(pace.Sum(v => (double)v) / new FileInfo(film).Length - 1) < 0.2 && menu < game * 0.1,
                    string.Format(CultureInfo.InvariantCulture, "dizindeki boyutlar: {0} adım, menüde {1:0} KB, oyunda {2:0} KB", pace.Length, menu / 1000, game / 1000));
                Check(keys.Count >= Ends / 5 && keys[0] == 0 && Enumerable.Range(1, keys.Count - 1).All(i => keys[i] > keys[i - 1]) && keys[keys.Count - 1] < Ends, "anahtar kareler: " + keys.Count);

                Project p = Project.New("Oyun", Ends, new ScreenSource { File = "screen.mp4", PixelWidth = Width, PixelHeight = Height, HasSystemAudio = true, Game = true }, null);
                RecordingEvents events = new RecordingEvents();
                events.Marks.Add(25);
                RecordingPulse pulse = RecordingPulse.Of(p, events, folder, delegate { }, CancellationToken.None);
                Check(pulse.Game[4] < -90 && Math.Abs(pulse.Game[60] + 43) < 3 && Math.Abs(pulse.Game[(int)(Bang * 2) + 2] + 29) < 3 && pulse.Voice == null, "sesi duyuldu: " + pulse.Game[4] + " " + pulse.Game[60] + " " + pulse.Game[(int)(Bang * 2) + 2] + " dB");
                List<Highlight> found = HighlightFinder.Find(pulse);
                Check(string.Join(" ", found.Select(h => h.Reasons)) == "Mark Game" && Math.Abs(found[1].Best - Bang - 1.5) < 3, "yazılar okunmadan önce: " + Say(found));
                CheckMaking(folder, p, events, found);

                clock.Restart();
                double most = 0;
                bool canRead = pulse.ReadScreen(film, delegate(double part) { most = Math.Max(most, part); }, CancellationToken.None);
                if (!canRead)
                {
                    Console.WriteLine("  bu Windows'ta yazı tanıma yok, gerisi denenmedi");
                    return;
                }
                double calm = pulse.News.Skip(56).Take(20).Average(), fight = pulse.News.Skip((int)(Fight * 2) + 2).Take(12).Average();
                Check(fight > 2 && calm < 0.5 && most > 0.8, string.Format(CultureInfo.InvariantCulture, "yeni sözcükler: sakinken saniyede {0:0.0}, çarpışmada {1:0.0}; {2} ms", calm, fight, clock.ElapsedMilliseconds));
                found = HighlightFinder.Find(pulse);
                Check(string.Join(" ", found.Select(h => h.Reasons)) == "Mark News Game" && found[1].From < Fight + 1 && found[1].Until > Peace - 1 && found.All(h => h.From > Begins), "yazılarla: " + Say(found));
                float[] curve = HighlightFinder.Report(pulse).Curve;
                Func<double, double, double> mean = (from, until) => curve.Skip((int)(from / Ends * curve.Length)).Take((int)((until - from) / Ends * curve.Length)).Average();
                double still = mean(1, 8), usual = mean(50, 65), high = mean(Fight + 1, Peace - 1), bang = mean(Bang, Bang + 4);
                Check(curve.All(v => v >= 0 && v <= 1) && still < 0.1 && usual > still + 0.2 && high > usual + 0.05 && bang > usual + 0.02,
                    string.Format(CultureInfo.InvariantCulture, "nabız: menüde {0:0.00}, sakinken {1:0.00}, patlamada {2:0.00}, çarpışmada {3:0.00}; {4} nokta", still, usual, bang, high, curve.Length));

                float[] news = pulse.News, words = pulse.Words;
                using (CancellationTokenSource stop = new CancellationTokenSource())
                {
                    bool hasStopped = false;
                    try
                    {
                        pulse.ReadScreen(film, delegate(double part) { if (part > 0.3) stop.Cancel(); }, stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        hasStopped = true;
                    }
                    double begins = 1;
                    clock.Restart();
                    pulse.ReadScreen(film, delegate(double part) { begins = Math.Min(begins, part); }, CancellationToken.None);
                    Check(begins > 0.3 && pulse.News != news && pulse.News.SequenceEqual(news) && pulse.Words.SequenceEqual(words),
                        string.Format(CultureInfo.InvariantCulture, "yarıda kalınca {0:0.00} yerinden sürüyor, sonuç aynı; {1} ms", begins, clock.ElapsedMilliseconds));
                    File.Delete(film);
                    Check(hasStopped && !File.Exists(film), "vazgeçilince duruyor, film serbest");
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>The clip as the library gets it</summary>
        static void CheckMaking(string folder, Project p, RecordingEvents events, List<Highlight> found)
        {
            events.Save(Path.Combine(folder, Project.EventsFileName));
            HighlightNotes.Save(folder, p, new HighlightReport { Moments = found });
            string library = Path.Combine(folder, "library");
            Directory.CreateDirectory(library);
            Library.ProjectStore store = new Library.ProjectStore(library);
            Project clip = HighlightClips.Of(p, found.Take(1), ClipShape.Upright);
            clip.Id = Guid.NewGuid();
            clip.Name = HighlightClips.NameOf(p, 1, true);
            string place = store.FolderOf(clip.Id);
            Stopwatch clock = Stopwatch.StartNew();
            HighlightClips.Make(library, place, folder, clip, found[0].Best);
            clock.Stop();
            store.Reload();
            string picture = Path.Combine(place, Project.ThumbnailFileName);
            Check(store.Projects.Count == 1 && Json.Same(store.Projects[0], Project.FromText(clip.ToText())) && store.EventsOf(clip).Marks.Count == 1 && !File.Exists(Path.Combine(place, HighlightNotes.FileName)) && !File.Exists(Path.Combine(place, "claude.json"))
                && Directory.GetDirectories(library).Length == 1 && File.Exists(picture), "klip kütüphanede: " + clip.Name + ", " + clock.ElapsedMilliseconds + " ms");
            using (System.Drawing.Image image = System.Drawing.Image.FromFile(picture)) Check(image.Height > image.Width, "resmi dikey: " + image.Width + " × " + image.Height);
            Check(Path.GetPathRoot(folder) != Path.GetPathRoot(library) || Links(Path.Combine(place, "screen.mp4")) == 2, "film diskte bir kez duruyor");
            store.Delete(store.Projects[0], true);
            Check(File.Exists(Path.Combine(folder, "screen.mp4")) && Links(Path.Combine(folder, "screen.mp4")) == 1 && Directory.GetDirectories(library).Length == 0, "klip silinince kaydın filmi duruyor");

            // The film is gone: nothing half is left in the library.
            string message = null;
            Project lost = Json.Copy(clip);
            lost.Screen.File = "gone.mp4";
            try
            {
                HighlightClips.Make(library, place, folder, lost, 1);
            }
            catch (UserException e)
            {
                message = e.Message;
            }
            Check(message != null && message.StartsWith(Text.Get("Klip kütüphaneye yazılamadı.")) && Directory.GetFileSystemEntries(library).Length == 0, "filmi olmayan kayıttan klip: " + message);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, [System.Runtime.InteropServices.Out] uint[] information);

        /// <summary>How many names the file has</summary>
        static uint Links(string path)
        {
            uint[] information = new uint[13];
            using (FileStream f = File.OpenRead(path)) return GetFileInformationByHandle(f.SafeFileHandle, information) ? information[10] : 0;
        }

        /// <summary>A menu full of words, then a landscape that goes by with a few words in a corner. In a fight others flash up all the time.</summary>
        public static void WriteGame(Gpu gpu, string path)
        {
            const int Fps = 30, wide = 512;
            Random random = new Random(5);
            byte[] grain = new byte[(Width + wide) * Height];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width + wide; x += 3)
                {
                    byte v = (byte)random.Next(20, 110);
                    for (int k = x; k < Math.Min(x + 3, Width + wide); k++) grain[y * (Width + wide) + k] = v;
                }
            byte[] menu = Write(Vocabulary.Take(49), 7, 40, 60), corner = Write(new[] { "health", "stamina", "arrows" }, 1, 20, 400);
            byte[] all = new byte[Width * Height * 4], flash = null;
            int shown = -1;
            SampleTools.WriteFilm(gpu, path, Width, Height, Ends, delegate(int n)
            {
                double at = n / (double)Fps;
                bool plays = at >= Begins, fights = at >= Fight && at < Peace;
                int second = (int)at;
                if (fights && second != shown)
                {
                    shown = second;
                    flash = Write(Enumerable.Range(0, 6).Select(i => Vocabulary[(second * 6 + i) % Vocabulary.Length]), 2, 360, 190);
                }
                int shift = n * 5 % wide;
                for (int y = 0, i = 0; y < Height; y++)
                {
                    int g = y * (Width + wide) + shift;
                    for (int x = 0; x < Width; x++, i += 4, g++)
                    {
                        byte v = plays ? grain[g] : (byte)30;
                        byte[] words = !plays ? menu : fights && flash[i + 3] != 0 ? flash : corner;
                        if (words[i + 3] != 0) v = words[i];
                        all[i] = all[i + 1] = all[i + 2] = v;
                        all[i + 3] = 255;
                    }
                }
                return all;
            }, delegate(double t)
            {
                double loud = t < Begins || t >= Ends ? 0 : t >= Bang && t < Bang + 3 ? 0.05 : 0.01;
                return loud * Math.Sin(2 * Math.PI * 440 * t);
            });
        }
    }
}
