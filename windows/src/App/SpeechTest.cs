using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.App
{
    /// <summary>
    /// "--speech-test folder": the rules for texts and subtitles, and the way of a recording to wiro.ai and back. Wiro is
    /// played by scripts/fake_wiro.py on this computer (KADRAJ_WIRO_URL); without it only the rules are tested.
    /// </summary>
    static class SpeechTest
    {
        static int failures;
        static string folder;

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  ok    " : "  HATA  ") + what);
            if (!ok) failures++;
        }

        static void Same(string what, string got, string expected)
        {
            Check(got == expected, what + (got == expected ? "" : ": " + got + " yerine " + expected));
        }

        public static int Run(string output)
        {
            folder = Path.GetFullPath(output);
            Directory.CreateDirectory(folder);
            WiroClient.Pace = 0.02;
            TestLetters();
            TestSubtitles();
            TestSubtitleFile();
            TestCutting();
            TestCompletion();
            TestCorrections();
            TestMending();
            TestVideoTexts();
            TestFillers();
            TestStore();
            Recording r = new Recording();
            r.Write(Path.Combine(folder, "konusma.mp4"));
            TestWordTimes(r);
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_WIRO_URL"))) Console.WriteLine("Wiro yok: bağlantı denenmedi");
            else
            {
                TestKeys();
                TestRecognition(r);
                TestWriting();
                TestTrouble(r);
                TestPatience(r);
                TestLongRecording(r);
                TestLog();
            }
            Console.WriteLine(failures == 0 ? "Hepsi tamam" : failures + " hata");
            return failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ Rules

        static void TestLetters()
        {
            Console.WriteLine("Harfler");
            Same("Türkçe küçük harf", Letters.Plain("“IŞIKLARI”,", "tr") + " " + Letters.Plain("İzmir’de", "tr"), "ışıkları izmir'de");
            Same("İngilizce küçük harf", Letters.Plain("I'm.", "en") + " " + Letters.Plain("INDIA", "en"), "i'm india");
            Same("öteki alfabeler", Letters.Plain("Ёлка!", "ru") + " " + Letters.Plain("Έλα;", "el") + " " + Letters.Plain("Žluťoučký", "cs"), "ёлка έλα žluťoučký");
            Check(Letters.StartsWithCapital("“Łódź") && !Letters.StartsWithCapital("ılık") && !Letters.StartsWithCapital("5. Kapitel".Substring(0, 2)), "büyük harf");
            Check(Letters.Width("日本語") == 6 && !Letters.HasSpaceBetween("日本", "語") && Letters.HasSpaceBetween("日本", "PC"), "Japonca");
            Same("temizleme", Transcript.Clean("  iki \r\n kelime\t") + "|" + Transcript.Clean("cafe\u0301") + "|" + Transcript.Clean("\ud800"), "iki kelime|café|");
        }

        /// <summary>A transcript that is said evenly: 60 ms for each letter, 40 ms between words, and half a second behind a full stop.</summary>
        static Transcript Say(string language, string text)
        {
            Transcript t = new Transcript { Language = language };
            SpokenSentence s = new SpokenSentence();
            double at = 0.5;
            foreach (string w in text.Split(' '))
            {
                if (w == "/")           // a long pause
                {
                    at += 2;
                    continue;
                }
                double end = at + 0.1 + 0.06 * w.Length;
                s.Words.Add(new SpokenWord { Text = w, Start = Math.Round(at, 3), End = Math.Round(end, 3) });
                bool isEnd = ".?!".IndexOf(w[w.Length - 1]) >= 0;
                at = end + (isEnd ? 0.5 : 0.04);
                if (!isEnd) continue;
                t.Sentences.Add(s);
                s = new SpokenSentence();
            }
            t.Sentences.Add(s);
            t.WasRead();
            return t;
        }

        static Project Around(Transcript t, double width, double height)
        {
            return Project.New("Deneme", Math.Ceiling(t.Words.Last().End + 1), new ScreenSource { PixelWidth = (int)width, PixelHeight = (int)height }, null);
        }

        static string Show(Subtitles s)
        {
            List<string> cues = new List<string>();
            foreach (Cue c in s.Cues)
            {
                int[] places;
                string text = s.Line(c, 0, out places);
                if (c.Upper < c.Count) text += "|" + s.Line(c, 1, out places);
                cues.Add(text);
            }
            return string.Join(" / ", cues);
        }

        static void TestSubtitles()
        {
            Console.WriteLine("Altyazı");
            Transcript t = Say("tr", "Önce uygulamayı açıyoruz ve sağ üstteki kırmızı düğmeye basıyoruz. Kayıt bittikten sonra düzenleyici kendiliğinden açılıyor. Evet, bu kadar kolay!");
            Project p = Around(t, 1920, 1080);
            SpokenText text = new SpokenText(t, p.Duration);
            Same("iki satır", Show(new Subtitles(p, text)), "Önce uygulamayı açıyoruz|ve sağ üstteki kırmızı düğmeye basıyoruz."
                + " / Kayıt bittikten sonra|düzenleyici kendiliğinden açılıyor. / Evet, bu kadar kolay!");
            p.Subtitles.Length = SubtitleLength.OneLine;
            Same("tek satır", Show(new Subtitles(p, text)), "Önce uygulamayı açıyoruz / ve sağ üstteki kırmızı düğmeye basıyoruz."
                + " / Kayıt bittikten sonra / düzenleyici kendiliğinden açılıyor. / Evet, bu kadar kolay!");
            p.Subtitles.Length = SubtitleLength.FewWords;
            Same("birkaç kelime", Show(new Subtitles(p, text)), "Önce uygulamayı / açıyoruz / ve sağ / üstteki kırmızı / düğmeye basıyoruz / Kayıt bittikten / sonra düzenleyici"
                + " / kendiliğinden / açılıyor / Evet / bu kadar kolay!");
            Subtitles s = Subtitles.ForFile(p, text);
            string srt = s.ToSrt();
            Check(srt.StartsWith("1\r\n00:00:00,500 --> 00:00:05,620\r\nÖnce uygulamayı açıyoruz\r\nve sağ üstteki kırmızı düğmeye basıyoruz.\r\n\r\n2\r\n"), "dosya görünüme bağlı değil: " + srt.Substring(0, 120).Replace("\r\n", "¶"));
            Cue first = s.Cues[0];
            Check(s.At(0.4) == null && s.At(0.5) == first && s.At(first.End / 1000.0) != first && s.SpokenAt(first, 0.5) == 0 && s.SpokenAt(first, 1.0) == 1, "zamanlar");
            // Cut: "ve sağ üstteki kırmızı"; faster; said wrongly.
            p.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = t.Words[3].Start }, new Clip { SourceStart = t.Words[7].Start, SourceEnd = t.Words[8].End + 0.2, Speed = 2 },
                new Clip { SourceStart = t.Words[8].End + 0.2, SourceEnd = t.Words[14].End + 0.2, Speed = 4 }, new Clip { SourceStart = t.Words[14].End + 0.2, SourceEnd = p.Duration } };
            p.Corrections = text.Correct(p.Corrections, 16, 16, "gerçekten bu");
            p.Subtitles.Length = SubtitleLength.TwoLines;
            s = new Subtitles(p, text);
            Same("kesilmiş, hızlandırılmış, düzeltilmiş", Show(s), "Önce uygulamayı açıyoruz|düğmeye basıyoruz. / Evet, gerçekten bu kadar kolay!");
            int duration = (int)Math.Round(p.TimeMap.OutputDuration * 1000);
            Check(s.Cues.Last().End <= duration && s.Cues.All(c => c.End > c.Start), "videonun sonunda bitiyor");
            p.Screen.PixelWidth = 1080;
            p.Screen.PixelHeight = 1920;
            Check(new Subtitles(p, text).LineLength == 28 && new Subtitles(Around(t, 1920, 1080), text).LineLength == 42, "dikey videoda satırlar kısa");
            Check(new Subtitles(p, new SpokenText(new Transcript(), p.Duration)).Cues.Length == 0 && Subtitles.None.At(1) == null, "boş metin");
        }

        static string Show(List<Clip> clips)
        {
            return string.Join(" ", clips.Select(c => c.SourceStart.ToString("0.###", CultureInfo.InvariantCulture) + "-" + c.SourceEnd.ToString("0.###", CultureInfo.InvariantCulture)
                + (c.Speed == 1 ? "" : "x" + c.Speed.ToString(CultureInfo.InvariantCulture))));
        }

        static void TestSubtitleFile()
        {
            Console.WriteLine("Altyazı dosyası");
            Transcript t = Say("tr", "Önce uygulamayı açıyoruz. Sonra kayıt başlıyor.");
            Project p = Around(t, 1920, 1080);
            SpokenText text = new SpokenText(t, p.Duration);
            p.Export.SubtitleFile = true;
            string place = Path.Combine(folder, "altyazi"), video = Path.Combine(place, "Ders.mp4"), file = Path.Combine(place, "Ders.tr.srt");
            if (Directory.Exists(place)) foreach (string f in Directory.GetFiles(place)) File.Delete(f);
            Directory.CreateDirectory(place);
            Func<bool, string> write = isReplaced => Path.GetFileName(SubtitleFile.WriteBeside(video, isReplaced, p, text) ?? "yok") + ": " + string.Join(" ", Directory.GetFiles(place).Select(f => Path.GetFileName(f)).OrderBy(f => f, StringComparer.Ordinal));
            RecycleBin.IsBypassed = true;
            Same("videonun yanında", write(false), "Ders.tr.srt: Ders.tr.srt");
            string first = File.ReadAllText(file);
            List<Clip> all = p.Clips;
            p.Clips = text.Cut(all, text.Items.Select(i => !i.IsPause && i.Word == 0).ToArray());
            Same("başkasının dosyası duruyor", write(false), "Ders (2).tr.srt: Ders (2).tr.srt Ders.tr.srt");
            File.Delete(Path.Combine(place, "Ders (2).tr.srt"));
            Same("video değişince o da değişiyor", write(true), "Ders.tr.srt: Ders.tr.srt");
            Check(File.ReadAllText(file) != first && File.ReadAllText(file).Contains("Uygulamayı açıyoruz."), "yeni altyazı");
            RecycleBin.IsMissing = true;
            Same("çöp kutusu olmayan yerde", write(true) + ", " + write(true), "Ders.tr.srt: Ders.tr.srt Ders.tr.srt.bak, Ders.tr.srt: Ders.tr.srt Ders.tr.srt (2).bak Ders.tr.srt.bak");
            RecycleBin.IsMissing = false;
            foreach (string f in Directory.GetFiles(place, "*.bak")) File.Delete(f);
            p.Export.SubtitleFile = false;
            File.WriteAllText(file, File.ReadAllText(file).Replace("Uygulamayı", "Programı"));
            Same("elle düzeltilen, aynı kesim", write(true), "yok: Ders.tr.srt");
            p.Clips = all;
            Same("elle düzeltilen, başka kesim", write(true), "yok: ");
            p.Export.SubtitleFile = true;
            p.Clips[0].Speed = 3;
            Same("okunamayacak kadar hızlı", write(true) + (SubtitleFile.HasLines(p, text) ? "!" : ""), "yok: ");
            Same("adı bozuk dil", string.Join(" ", new[] { "tr", "zh-Hans", "", "a:b", "tr/../../x" }.Select(l => SubtitleFile.NameFor("V", new SpokenText(new Transcript { Language = l }, 1)))), "V.tr.srt V.zh-Hans.srt V.srt V.ab.srt V.trx.srt");

            // Where they begin: not over the face.
            Func<AspectRatio, ScreenCorner, string> begin = delegate(AspectRatio aspect, ScreenCorner corner)
            {
                Project q = Project.New("Deneme", 10, new ScreenSource { PixelWidth = 1920, PixelHeight = 1080 }, new CameraSource { HasVideo = true, PixelWidth = 1280, PixelHeight = 720 });
                q.Style.Aspect = aspect;
                q.CameraStyle.Corner = corner;
                SubtitlePage.SetVisible(q, true);
                return q.Subtitles.Position.ToString();
            };
            Same("altyazının ilk yeri", string.Join(" ", begin(AspectRatio.Square, ScreenCorner.BottomRight), begin(AspectRatio.Square, ScreenCorner.TopRight), begin(AspectRatio.Landscape16x9, ScreenCorner.BottomRight),
                begin(AspectRatio.Portrait9x16, ScreenCorner.BottomLeft)), "Top Bottom Bottom Bottom");
        }

        static void TestCutting()
        {
            Console.WriteLine("Metinden kesme");
            // Words of half a second with a tenth between them, then a pause of three seconds.
            Transcript t = new Transcript { Language = "tr" };
            SpokenSentence s = new SpokenSentence();
            for (int i = 0; i < 8; i++)
            {
                double start = 1 + i * 0.6 + (i >= 4 ? 3 : 0);
                s.Words.Add(new SpokenWord { Text = "k" + i, Start = start, End = start + 0.5, From = start - 0.05, To = start + 0.55 });
            }
            t.Sentences.Add(s);
            t.WasRead();
            SpokenText text = new SpokenText(t, 12);
            Check(text.Items.Length == 11 && text.Items[0].IsPause && text.Items[5].IsPause && text.Items[10].IsPause, "sekiz kelime, üç sessizlik");
            List<Clip> all = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 12 } };
            Func<int[], bool[]> choose = delegate(int[] places) { return text.Items.Select((x, i) => places.Contains(i)).ToArray(); };
            List<Clip> one = text.Cut(all, choose(new int[] { 2, 3 }));
            Same("iki kelime kesildi", Show(one), "0-1.55 2.75-12");
            Check(one[0].Id == all[0].Id && one[1].Id != one[0].Id, "ilk parça aynı klip");
            Check(text.Kept(one).Select((k, i) => k ? -1 : i).Where(i => i >= 0).SequenceEqual(new int[] { 2, 3 }), "metinde de kesik görünüyor");
            Same("geri getirildi", Show(text.Restore(one, choose(new int[] { 2, 3 }))), "0-12");
            Same("yalnız biri geri getirildi", Show(text.Restore(one, choose(new int[] { 3 }))), "0-1.55 2.15-12");
            List<Clip> two = text.Cut(one, choose(new int[] { 4 }));
            Same("yanındaki kesildi", Show(two), "0-1.55 3.35-12");
            Same("sessizlik kesildi", Show(text.Cut(all, choose(new int[] { 5 }))), "0-3.35 6.35-12");
            Check(text.Cut(all, text.Items.Select(x => true).ToArray()).Count == 0, "geriye hiçbir şey kalmıyor");
            // A scrap between two cuts that has nothing to say goes as well.
            List<Clip> cut = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 2 }, new Clip { SourceStart = 3.2, SourceEnd = 12 } };
            Same("kırıntı kalmıyor", Show(text.Cut(cut, choose(new int[] { 6, 7, 8, 9, 10, 5 }))), "0-2");
            // Different speeds cannot become one clip.
            List<Clip> fast = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 1.55, Speed = 2 }, new Clip { SourceStart = 2.15, SourceEnd = 12 } };
            Same("hızlar kalıyor", Show(text.Restore(fast, choose(new int[] { 2 }))), "0-2.15x2 2.15-12");
            fast = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 1.55, Speed = 2 }, new Clip { SourceStart = 3.35, SourceEnd = 12, Speed = 2 } };
            Same("araya giren de hızlı", Show(text.Restore(fast, choose(new int[] { 3 }))), "0-1.55x2 2.15-2.75x2 3.35-12x2");
            fast.RemoveAt(0);
            Same("başa giren de hızlı", Show(text.Restore(fast, choose(new int[] { 2 }))), "1.55-2.15x2 3.35-12x2");
        }

        static void TestCompletion()
        {
            Console.WriteLine("Yeniden yazıya dökme");
            Func<List<Passage>, string> parts = list => string.Join(" ", list.Select(p => p.Start.ToString("0.###", CultureInfo.InvariantCulture) + "-" + p.End.ToString("0.###", CultureInfo.InvariantCulture)));
            List<Clip> clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 2 }, new Clip { SourceStart = 2, SourceEnd = 3, Speed = 2 }, new Clip { SourceStart = 5, SourceEnd = 9 } };
            Same("videodaki bölümler", parts(Passage.Of(clips)), "0-3 5-9");
            Same("eksik bölümler", parts(Passage.Without(Passage.Of(clips), new List<Passage> { new Passage { Start = 1, End = 2.5 }, new Passage { Start = 4, End = 5 }, new Passage { Start = 8, End = 20 } })), "0-1 2.5-3 5-8");
            Same("bitişik bölümler", parts(Passage.Joined(new List<Passage> { new Passage { Start = 4, End = 6 }, new Passage { Start = 0, End = 2 }, new Passage { Start = 2, End = 3 }, new Passage { Start = 5, End = 5.5 } })), "0-3 4-6");

            // "ııı" and the second sentence had been cut out when it was written down again.
            Transcript old = Say("tr", "bugün ııı size anlatacağım. Bunu sonra kestim. Şimdi başlıyoruz."), again = Say("tr", "Bugün xxx size anlatacağım. x x x Şimdi başlayalım.");
            old.Covered.Add(new Passage { Start = 0, End = 20 });
            again.Sentences[0].Words.RemoveAt(1);
            again.Sentences.RemoveAt(1);
            SpokenSentence last = new SpokenSentence();
            foreach (SpokenWord w in old.Sentences[2].Words) last.Words.Add(new SpokenWord { Text = w.Text == "başlıyoruz." ? "başlayalım." : w.Text, Start = w.Start + 0.02, End = w.End });
            again.Sentences.Add(last);
            again.WasRead();
            again.Covered = Passage.Without(old.Covered, new List<Passage> { new Passage { Start = old.Words[1].Start, End = old.Words[1].End }, new Passage { Start = old.Words[4].Start - 0.1, End = old.Words[6].End + 0.1 } });
            again.Complete(old);
            Same("kesilmiş kelimeler duruyor", string.Join(" / ", again.Sentences.Select(s => string.Join(" ", s.Words.Select(w => w.Text)))), "Bugün ııı size anlatacağım. / Bunu sonra kestim. / Şimdi başlayalım.");
            Check(again.Covered.Count == 1 && again.Covered[0].End == 20 && again.Words.Length == 9 && again.Firsts.SequenceEqual(new int[] { 0, 4, 7, 9 }), "bütün kayıt dinlenmiş sayılıyor");
            Transcript english = Say("en", "Today.");
            english.Complete(old);
            Check(english.Words.Length == 1, "başka dil karışmıyor");
        }

        static void TestCorrections()
        {
            Console.WriteLine("Düzeltme");
            SpokenText text = new SpokenText(Say("tr", "bu kadraş uygulaması çok iyi"), 5);
            Func<List<Correction>, string> show = c => string.Join("|", text.Texts(c));
            List<Correction> none = new List<Correction>(), c1 = text.Correct(none, 1, 1, " Kadraj ");
            Same("bir kelime", show(c1), "bu|Kadraj|uygulaması|çok|iyi");
            List<Correction> c2 = text.Correct(c1, 0, 4, "Bu Kadraj'ın uygulaması gerçekten çok iyi.");
            Same("bütün cümle", show(c2), "Bu|Kadraj'ın|uygulaması gerçekten|çok|iyi.");
            Same("silinen kelime", show(text.Correct(c2, 1, 1, "")), "Bu||uygulaması gerçekten|çok|iyi.");
            Check(text.Correct(c2, 0, 4, "bu kadraş uygulaması çok iyi").Count == 0, "eski hâline dönünce düzeltme kalmıyor");
            // Written down anew: the same words a little later, another one is recognized rightly now.
            Transcript again = Say("tr", "bu Kadraj uygulaması çok iyi");
            foreach (SpokenWord w in again.Words) w.Start += 0.08;
            SpokenText newer = new SpokenText(again, 5);
            Same("yeniden yazıya dökülünce", string.Join("|", newer.Texts(newer.Adopt(c2))), "Bu|Kadraj|uygulaması gerçekten|çok|iyi.");
            // The same words with a comma, with a capital: not everyone who listens writes them.
            Func<string, int, int, string, string> adopt = delegate(string now, int first, int last, string written)
            {
                SpokenText t = new SpokenText(Say("tr", now), 5);
                List<Correction> adopted = t.Adopt(text.Correct(none, first, last, written));
                return adopted.Count + " " + string.Join("|", t.Texts(adopted));
            };
            Same("virgül ve büyük harf", adopt("Bu Kadraş, uygulaması", 1, 1, "kadraj"), "1 Bu|Kadraj,|uygulaması");
            Same("elle konan işaretler", adopt("bu kadraş, uygulaması", 1, 1, "“Kadraj”"), "1 bu|“Kadraj”|uygulaması");
            Same("silinen söz geri gelmiyor", adopt("bu kadraş, uygulaması", 1, 1, ""), "1 bu||uygulaması");
            Same("artık doğru duyulan", adopt("Bu kadraş uygulaması", 0, 0, "Bu"), "0 Bu|kadraş|uygulaması");
        }

        static void TestMending()
        {
            Console.WriteLine("Sözü kesilen cümleler");
            SpokenText text = new SpokenText(Say("tr", "Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”"), 20);
            // The number of every word that is not in the video.
            Func<int[], List<Correction>, string> show = (cut, corrections) =>
                string.Join(" ", text.Shown(text.Words.Select((w, i) => !cut.Contains(i)).ToArray(), text.Texts(corrections)).Where(t => t.Length > 0));
            List<Correction> none = new List<Correction>();
            Same("hiçbir şey kesilmeyince", show(new int[0], none), "Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”");
            Same("başı ve sonu", show(new[] { 0, 3 }, none), "Şimdi başlıyoruz. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”");
            Same("virgülün yerine", show(new[] { 6, 7, 8, 9 }, none), "Iıı, şimdi başlıyoruz eee. Önce açıyoruz! “Sonra ilk video hazır”");
            Same("iki cümle bir oldu", show(new[] { 2, 3, 4 }, none), "Iıı, şimdi açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”");
            Same("özel ad olduğu gibi", show(new[] { 4, 5, 6 }, none), "Iıı, şimdi başlıyoruz eee. iPhone ile çekiyoruz! “Sonra ilk video hazır”");
            Same("büyük İ", show(new[] { 10 }, none), "Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! İlk video hazır”");
            Same("bir kelime kaldı", show(new[] { 0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }, none), "Şimdi.");
            Same("elle yazılan olduğu gibi", show(new[] { 0, 3 }, text.Correct(none, 1, 2, "hemen başlarız")), "hemen başlarız Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”");
            Same("büyük harfler", string.Join(" ", new[] { "ılık", "istanbul", "çay", "“élan", "žlutý", "ŷ", "ÿ", "ёлка", "привет", "έλα", "όχι", "ßa", "3d", "日本", "…" }.Select(w => Letters.Capitalized(w, "tr")))
                + " " + Letters.Capitalized("istanbul", "en"), "Ilık İstanbul Çay “Élan Žlutý Ŷ Ÿ Ёлка Привет Έλα Όχι ßa 3d 日本 … Istanbul");
            for (char c = 'A'; c < '\u0500'; c++)
            {
                if (c == 0x3A2) continue;       // no character
                string small = Letters.Plain(c.ToString(), "tr");
                if (Letters.IsCapital(c) && "ÂÎÛ".IndexOf(c) < 0 && Letters.Capitalized(small, "tr") != c.ToString()) Same("büyük ve küçük " + (int)c, Letters.Capitalized(small, "tr"), c.ToString());
            }
        }

        static void TestVideoTexts()
        {
            Console.WriteLine("YouTube metinleri");
            Transcript t = Say("tr", "Merhaba, hoş geldiniz. Iıı, bugün kayıt alacağız. Önce düğmeye basıyoruz. Sonra bekliyoruz.");
            Project p = Around(t, 1920, 1080);
            SpokenText text = new SpokenText(t, p.Duration);
            p.Clips = text.Cut(p.Clips, text.Items.Select(i => !i.IsPause && i.Word == 3).ToArray());
            List<Suggestions.Line> lines = Suggestions.LinesOf(p, text);
            Same("cümleler", string.Join("|", lines.Select(l => l.Text)), "Merhaba, hoş geldiniz.|Bugün kayıt alacağız.|Önce düğmeye basıyoruz.|Sonra bekliyoruz.");
            Check(lines[1].Source == t.Words[4].Start && lines[1].Time < lines[1].Source && lines[0].Time == lines[0].Source, "kayıttaki ve videodaki zamanları");
            VideoTexts made = Suggestions.Read("Tabii! ```json\n{\"titles\":[\" Bir \",\"Bir\",\"\",\"İki <b>\",\"Üç\",\"Dört\"],\"description\":\"İlk satır \\r\\n\\n\\n\\n • madde\\n• madde 2\\n\","
                + "\"chapters\":[{\"sentence\":1,\"title\":\"A\"},{\"sentence\":1,\"title\":\"tekrar\"},{\"sentence\":3,\"title\":\" \"},{\"sentence\":3,\"title\":\"B\"},{\"sentence\":2,\"title\":\"geri\"},{\"sentence\":5,\"title\":\"yok\"},{\"title\":\"numarasız\"}]}\n```", lines);
            Same("başlıklar", string.Join("|", made.Titles), "Bir|İki ‹b›|Üç");
            Same("açıklama", made.Description.Replace("\n", "¶"), "İlk satır¶¶• madde¶• madde 2");
            Same("bölümler", string.Join(" ", made.Chapters.Select(c => c.Title + c.Start.ToString(CultureInfo.InvariantCulture))), "A0.5 B" + lines[2].Source.ToString(CultureInfo.InvariantCulture));
            Check(Suggestions.Read("Bunu yapamam.", lines) == null && Suggestions.Read("{\"titles\":[],\"description\":\" \"}", lines) == null && Suggestions.Read("{{", lines) == null && Suggestions.Read("{\"titles\":7}", lines) == null, "işe yaramayan cevaplar");
            Check(Suggestions.Read("{\"titles\":[\"" + new string('a', 60) + " " + new string('b', 60) + "\"]}", lines).Titles[0] == new string('a', 60) + "…", "uzun başlık kısaltıldı");

            // Source seconds of a recording of two minutes; the middle 30 seconds are cut out.
            TimeMap map = new TimeMap(new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 40 }, new Clip { SourceStart = 70, SourceEnd = 120 } });
            Func<string, string> chapters = list => string.Join(" ", new VideoTexts { Chapters = list.Split(' ').Select((s, i) => new Chapter { Start = double.Parse(s, CultureInfo.InvariantCulture), Title = ((char)('a' + i)).ToString() }).ToList() }
                .ChaptersIn(map).Select(c => c.Title + c.Start.ToString(CultureInfo.InvariantCulture)));
            Same("videodaki yerleri", chapters("1.5 20.9 75 100"), "a0 b20 c45 d70");
            Same("kesilen bölüm", chapters("1 20 45 60 75"), "a0 b20 e45");
            Same("çok kısa olanlar", chapters("0 5 30 36 75 119"), "b0 c30 e45");
            Same("kesilenin adı kalmıyor", chapters("0 20 42 69.5 77 84 100"), "a0 b20 d40 f54 g70");
            Same("üçten az", chapters("0 30 35"), "");
            Same("tam metin", new VideoTexts { Description = "X", Chapters = new List<Chapter> { new Chapter { Title = "a" }, new Chapter { Start = 20, Title = "b" }, new Chapter { Start = 75, Title = "c" } } }
                .FullDescription(map).Replace("\n", "¶"), "X¶¶00:00 a¶00:20 b¶00:45 c");
            Same("dosya adı", Path.GetFileName(Export.SubtitleFile.NameFor(Path.Combine(folder, "Video 1.5"), text)) + " " + Path.GetFileName(Export.SubtitleFile.NameFor("V", new SpokenText(new Transcript(), 1))), "Video 1.5.tr.srt V.srt");
        }

        static void TestWriting()
        {
            Console.WriteLine("Wiro: öneriler");
            List<Suggestions.Line> lines = new List<Suggestions.Line> { new Suggestions.Line { Source = 3, Time = 1, Text = "Merhaba." } };
            File.WriteAllText(Path.Combine(folder, "writing.txt"), "{\"titles\":[\"Başlık\"],\"description\":\"Açıklama\",\"chapters\":[]}");
            VideoTexts made = Suggestions.Run(lines, 60, "tr", new WiroKey("good-12345678", ""), CancellationToken.None);
            Check(made.Titles.Single() == "Başlık" && made.Description == "Açıklama", "yazıldı");
            Check(Suggestions.CostOf(lines) > 0.002 && Suggestions.CostOf(lines) < 0.003, "ücreti 1 sentten az: " + Suggestions.CostOf(lines).ToString("0.0000"));
            Check(Problem(() => Suggestions.Run(lines, 60, "", new WiroKey("fail-12345678", ""), CancellationToken.None), WiroProblem.Other).Length > 9, "iş hatayla bitti");
            Check(Problem(() => Suggestions.Run(lines, 60, "xx", new WiroKey("poor-12345678", ""), CancellationToken.None), WiroProblem.Balance).Length > 9, "bakiye yetmiyor");
            Check(Client("good-12345678").Access() == WiroAccess.Full && Client("run-12345678").Access() == WiroAccess.Run && Client("read-12345678").Access() == WiroAccess.Read
                && Client("unknown-12345678").Access() == WiroAccess.Read, "anahtarların izinleri");
        }

        static void TestFillers()
        {
            Console.WriteLine("Dolgu sesleri");
            Func<string, string, string> find = delegate(string language, string words)
            {
                string[] w = words.Split(' ');
                return string.Join(" ", Fillers.Find(w, language, w.Select(x => true).ToArray()).Select(f => f.Name + (f.IsSound ? "*" : "") + string.Join(",", f.Places)));
            };
            Same("Türkçe", find("tr", "Iıı, şimdi şey yani bir şey söyleyeceğim. Eee… hani ıı bu iş işte hmm"), "ıı*0,9 eee*7 hmm*13 şey2 yani3 işte12 hani8");
            Same("İngilizce", find("en", "Um, so, I like it. It was, like, uh huh, you know, umm good"), "um*0,12 like7 you know10 so1");
            Same("Almanca", find("de", "äh er hat ähm er halt"), "äh*0 ähm*3 halt5");
            Same("bilinmeyen dil", find("xx", "er um hmm"), "hmm*2");
        }

        // ------------------------------------------------------------------ A recording

        /// <summary>Somebody who speaks only in tones, so that everybody knows when: seconds of the recording.</summary>
        public sealed class Recording
        {
            public const double Length = 60;
            const int Rate = 48000;
            public readonly List<SpokenWord> Words = new List<SpokenWord>();
            public string File;
            readonly Random random = new Random(11);

            public Recording() : this("bugün size ekran kaydını anlatacağım önce düğmeye basın sonra dikkat edin şey burada ayarlar var kamerayı açın ve konuşmaya başlayın") { }

            /// <param name="text">Said again and again until the time is over. There is always a little silence behind a full stop.</param>
            public Recording(string text)
            {
                string[] texts = text.Split(' ');
                double at = 1.5;
                for (int i = 0; at < Length - 3; i++)
                {
                    string word = texts[i % texts.Length];
                    double end = at + 0.15 + random.NextDouble() * 0.45, kind = random.NextDouble();
                    if (word.EndsWith(".")) kind = Math.Max(0.5, kind);
                    Words.Add(new SpokenWord { Text = word, Start = at, End = end });
                    at = end + (kind < 0.45 ? 0 : kind < 0.8 ? 0.13 + random.NextDouble() * 0.4 : 1.2 + random.NextDouble() * 1.5);
                }
            }

            public void Write(string path)
            {
                File = path;
                float[] samples = new float[(int)(Length * Rate)];
                double low = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    low = low * 0.9 + (random.NextDouble() - 0.5) * 0.002;
                    samples[i] = (float)low;
                }
                int n = 0;
                foreach (SpokenWord w in Words)
                {
                    int first = (int)(w.Start * Rate), count = (int)((w.End - w.Start) * Rate);
                    double pitch = 130 + random.NextDouble() * 60, phase = 0, closed = n++ % 3 == 0 && count > 0.35 * Rate ? 0.45 : 2;
                    for (int i = 0; i < count; i++)
                    {
                        double t = (double)i / Rate, left = (double)(count - i) / Rate, shape = Math.Min(1, t / 0.01) * Math.Min(1, left / 0.03), part = (double)i / count;
                        if (part > closed && t < closed * count / Rate + 0.05) shape = 0;      // the silence in the middle of "dikkat"
                        phase += pitch * (1 + 0.1 * Math.Sin(t * 9)) / Rate;
                        samples[first + i] += (float)(shape * 0.06 * (Math.Sin(phase * 2 * Math.PI) + 0.6 * Math.Sin(phase * 4 * Math.PI) + 0.4 * Math.Sin(phase * 10 * Math.PI)));
                    }
                }
                using (Mp4Writer file = Mp4Writer.Export(path, Length, 60, 60, true))
                {
                    Mp4Writer.Track track = null;
                    using (AudioEncoder encoder = new AudioEncoder(1, 128000, delegate(byte[] data, long sample) { file.WriteAudio(track, data, sample); }))
                    {
                        track = file.AddAudio(AudioEncoder.Rate, 1, encoder.Configuration, AudioEncoder.Priming);
                        encoder.Write(samples, samples.Length);
                        encoder.Finish();
                    }
                    file.Finish(Length);
                }
            }

            /// <summary>As Wiro hears them: the beginnings a little off and in steps of 0.08 s, the ends only guessed.</summary>
            public static List<SpokenWord> Heard(List<SpokenWord> words, int seed)
            {
                Random r = new Random(seed);
                List<SpokenWord> heard = new List<SpokenWord>();
                double last = 0;
                foreach (SpokenWord w in words)
                {
                    last = Math.Max(last, Math.Round((w.Start + (r.NextDouble() - 0.5) * 0.12) / 0.08) * 0.08);
                    heard.Add(new SpokenWord { Text = w.Text, Start = last, End = last + 0.96 });
                }
                for (int i = 0; i + 1 < heard.Count; i++) heard[i].End = Math.Min(heard[i].End, heard[i + 1].Start);
                return heard;
            }
        }

        static void TestWordTimes(Recording r)
        {
            Console.WriteLine("Kelimelerin yeri");
            List<Passage> whole = new List<Passage> { new Passage { Start = 0, End = Recording.Length } };
            float[] power;
            using (SpeechSound sound = new SpeechSound(r.File, Recording.Length, whole)) power = sound.Listen(CancellationToken.None, delegate { });
            WordTimes times = new WordTimes(power, Recording.Length);
            Check(!times.IsSilent && times.Speech > -30 && times.Speech < -15, "konuşma " + times.Speech.ToString("0.0") + " dB");
            int lost = 0, inside = 0, pauses = 0, late = 0, rests = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                List<SpokenWord> words = times.Arrange(Recording.Heard(r.Words, seed));
                if (words.Count != r.Words.Count) lost++;
                else
                    for (int i = 0; i + 1 < words.Count; i++)
                    {
                        double end = r.Words[i].End, start = r.Words[i + 1].Start;
                        if (start - end < 0.12) continue;
                        pauses++;
                        if (words[i].To < end - 0.02 || words[i].To > start + 0.01 || words[i + 1].From < end - 0.02 || words[i + 1].From > start + 0.01) inside++;
                        if (Math.Abs(words[i + 1].Start - start) > 0.03) late++;
                        if (start - end > 1.1 && words[i + 1].From - words[i].To < start - end - 0.9) rests++;
                    }
            }
            Check(lost == 0, "hiçbir kelime kaybolmadı");
            Check(inside == 0, pauses + " aranın hiçbirinde kelimenin içinden kesilmiyor (" + inside + ")");
            Check(late <= pauses / 100, "kelimeler sesin başladığı yerde başlıyor (" + late + ")");
            Check(rests == 0, "uzun sessizlikler kendi başına duruyor");
            List<SpokenWord> invented = Recording.Heard(r.Words, 0);
            invented.Insert(0, new SpokenWord { Text = "Evet", Start = 0.4, End = 0.72 });
            Check(times.Arrange(invented).Count == r.Words.Count, "sessizlikte duyulan kelime atıldı");
            Check(new WordTimes(new float[2000], 10).IsSilent, "sessiz kayıt");
        }

        // ------------------------------------------------------------------ Wiro

        static WiroClient Client(string key, string secret = "")
        {
            return new WiroClient(key, secret, CancellationToken.None);
        }

        /// <summary>What went wrong, or "" if nothing did.</summary>
        static string Problem(Action a, WiroProblem kind)
        {
            try
            {
                a();
                return "";
            }
            catch (WiroException e)
            {
                return e.Problem == kind ? e.Message : e.Problem + "!";
            }
        }

        static void TestKeys()
        {
            Console.WriteLine("Wiro: anahtar");
            const string k = "test-api-key-0123456789abcdef", s = "test-api-secret-0123456789abcdef";
            Check(WiroClient.Signature(k, s, "1800000004444") == "0b5d41a051ac89471fb31960870440d4403b26497e7958af163c0edbf59703ae"
                && WiroClient.Signature(k, s, "1800000006666") == "74115f550f693f85b138219b9d3670ffc8a26248e8da21b9c438e11bd5f8a946", "imza");
            Same("yapıştırılan anahtar", WiroKey.Clean("  “good-12345678”\r\n") + "|" + WiroKey.Clean("kısa") + "|" + WiroKey.Clean("iki ayrı kelime burada"), "good-12345678||");
            Check(Client("good-12345678").Balance() == 12.5, "bakiye okundu");
            Check(Problem(() => Client("unknown-123").Balance(), WiroProblem.Key) == Text.Get("Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir."), "tanınmayan anahtar");
            Check(Problem(() => Client("signature-12345").Balance(), WiroProblem.Key).Contains("API Secret"), "imza isteyen anahtar");
            Check(Problem(() => Client("signature-12345", "wrong-secret").Balance(), WiroProblem.Key) == Text.Get("“API Secret” bu anahtara uymuyor."), "yanlış secret");
            Check(Client("signature-12345", "right-secret").Balance() == 12.5, "doğru secret");
            string moved = Problem(() => Client("moved-12345678").Balance(), WiroProblem.Other);
            Check(moved.Length > 9 && !File.ReadAllText(Path.Combine(folder, "requests.txt")).Contains("Elsewhere"), "anahtar başka adrese yönlendirilemiyor");
        }

        /// <summary>Where a moment of the recording is in the sound that is sent; as simple as possible, to check Tape.</summary>
        static double OnTape(List<Passage> parts, double time)
        {
            double at = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) at += Math.Min(0.5, parts[i].Start - parts[i - 1].End);
                if (time <= parts[i].End) return at + time - parts[i].Start;
                at += parts[i].Length;
            }
            return at;
        }

        /// <summary>What the Wiro of the tests will answer: sentences end where they do, or after seven words.</summary>
        static void Publish(List<SpokenWord> heard, List<Passage> parts, string language)
        {
            Publish(folder, heard, parts, language);
        }

        public static void Publish(string folder, List<SpokenWord> heard, List<Passage> parts, string language)
        {
            List<object> segments = new List<object>();
            for (int i = 0; i < heard.Count; )
            {
                int end = heard.FindIndex(i, w => w.Text.EndsWith(".")) + 1;
                bool hasEnd = end > i;
                List<SpokenWord> words = heard.GetRange(i, hasEnd ? end - i : Math.Min(7, heard.Count - i));
                i += words.Count;
                segments.Add(new Dictionary<string, object>
                {
                    { "start", OnTape(parts, words[0].Start) }, { "end", OnTape(parts, words.Last().End) }, { "speaker", null }, { "text", string.Join(" ", words.Select(w => w.Text)) + (hasEnd ? "" : ".") },
                    { "words", words.Select((w, n) => (object)new Dictionary<string, object>
                        { { "text", w.Text + (n == words.Count - 1 && !hasEnd ? "." : "") }, { "start", OnTape(parts, w.Start) }, { "end", OnTape(parts, w.End) } }).ToList() },
                });
            }
            File.WriteAllText(Path.Combine(folder, "transcript.json"), Json.Write(new Dictionary<string, object>
            {
                { "version", 1.0 }, { "media", new Dictionary<string, object>() }, { "timing", "word" }, { "speakers", new Dictionary<string, object>() }, { "segments", segments }, { "language", language },
            }));
        }

        static SpeechOrder Order(Recording r, string key, List<Passage> parts = null)
        {
            return new SpeechOrder
            {
                File = r.File, Duration = Recording.Length, Parts = parts ?? new List<Passage> { new Passage { Start = 0, End = Recording.Length } },
                Language = "tr", Terms = " Kadraj,  Ayşe ", Key = new WiroKey(key, ""),
            };
        }

        static void TestRecognition(Recording r)
        {
            Console.WriteLine("Wiro: yazıya dökme");
            List<Passage> parts = new List<Passage> { new Passage { Start = 0, End = Recording.Length } };
            List<SpokenWord> heard = Recording.Heard(r.Words, 1);
            Publish(heard, parts, "tr");
            HashSet<int> stages = new HashSet<int>();
            double last = 0;
            SpeechResult all = Recognizer.Run(Order(r, "good-12345678"), CancellationToken.None, delegate(int stage, double done)
            {
                lock (stages) stages.Add(stage);
                last = done;
            });
            Transcript t = all.Transcript;
            Check(t.Words.Select(w => w.Text.TrimEnd('.')).SequenceEqual(r.Words.Select(w => w.Text)), t.Words.Length + " kelime");
            Check(t.Sentences.Count == (r.Words.Count + 6) / 7 && t.Language == "tr" && t.Engine == "wiro" && t.Covered.Count == 1, "cümleler ve dil");
            Check(all.Cost == 0.0024 && !all.LeftFiles && stages.Count >= 3, "ücret, silme ve aşamalar: " + string.Join(" ", stages));
            Check(!Directory.EnumerateFiles(Path.GetTempPath(), "Kadraj-*.m4a").Any(), "geçici ses silindi");
            string file = Path.Combine(folder, "transcript-saved.json");
            t.Save(file);
            bool isBusy;
            Transcript loaded = Transcript.Load(file, out isBusy);
            Check(Json.Same(t, loaded) && loaded.Words.Length == t.Words.Length && loaded.Firsts.SequenceEqual(t.Firsts), "kaydedildi ve okundu, " + new FileInfo(file).Length / 1024 + " KB");
            File.WriteAllText(file, "{\"sentences\":[{\"words\":[{\"text\":\"iki\",\"start\":2,\"end\":1},{\"text\":7},{\"text\":\" \",\"start\":3,\"end\":4},{\"text\":\"bir\",\"start\":1,\"end\":1.5}]},{\"words\":[]}]}");
            loaded = Transcript.Load(file, out isBusy);
            Check(loaded.Words.Length == 2 && loaded.Words[0].End == 2 && loaded.Words[1].Start == 2 && loaded.Sentences.Count == 1, "bozuk dosya toparlandı");
            File.WriteAllText(file, "{");
            Check(Transcript.Load(file, out isBusy) == null && !isBusy && Transcript.Load(file + "x", out isBusy) == null && !isBusy, "okunamayan dosya");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) Check(Transcript.Load(file, out isBusy) == null && isBusy, "başka bir programın kullandığı dosya");

            // Only what is in the video: without the words 10-12, and without a piece at the beginning.
            int from = Enumerable.Range(8, r.Words.Count).First(i => r.Words[i].Start - r.Words[i - 1].End > 0.3), to = Enumerable.Range(from + 3, r.Words.Count).First(i => r.Words[i].Start - r.Words[i - 1].End > 0.3);
            parts = new List<Passage> { new Passage { Start = 0.5, End = r.Words[from - 1].End + 0.1 }, new Passage { Start = r.Words[to].Start - 0.1, End = Recording.Length - 1 } };
            List<SpokenWord> left = r.Words.Where((w, i) => i < from || i >= to).ToList();
            heard = Recording.Heard(r.Words, 2).Where((w, i) => i < from || i >= to).ToList();
            Publish(heard, parts, "tr");
            t = Recognizer.Run(Order(r, "good-12345678", parts), CancellationToken.None, delegate { }).Transcript;
            Check(t.Words.Select(w => w.Text.TrimEnd('.')).SequenceEqual(left.Select(w => w.Text)), "yalnız videodaki bölümler: " + t.Words.Length + " kelime");
            int wrong = 0;
            for (int i = 0; i < Math.Min(left.Count, t.Words.Length); i++) if (Math.Abs(t.Words[i].Start - left[i].Start) > 0.15) wrong++;
            Check(wrong == 0, "kelimeler kayıttaki yerine döndü (" + wrong + ")");
            Check(t.Words[from - 1].To <= parts[0].End + 0.001 && t.Words[from].From >= parts[1].Start - 0.001, "kesilen bölüm hiçbir kelimenin değil");
            double length = OnTape(parts, parts[1].End);
            using (AudioReader sound = AudioReader.Open(Path.Combine(folder, "received.m4a")))
            {
                Func<double, double> level = delegate(double time)
                {
                    float[] f = new float[960 * 2];
                    sound.Read((long)(time * AudioReader.Rate), f, 0, 960);
                    return 10 * Math.Log10(f.Sum(x => (double)x * x) / f.Length + 1e-12);
                };
                double loud = level(OnTape(parts, left[from].Start + 0.05)), quiet = level(parts[0].Length + 0.2);
                Check(loud > -30 && quiet < -70, "gönderilen ses: konuşma " + loud.ToString("0") + " dB, kesik yer " + quiet.ToString("0") + " dB");
                Check(Math.Abs(sound.Duration - length - 0.3) < 0.06, "gönderilen ses " + sound.Duration.ToString("0.00") + " sn, beklenen " + (length + 0.3).ToString("0.00"));
            }
            Check(Math.Abs(Recognizer.CostOf(parts) - length * 0.00004) < 1e-6, "ücret tahmini");
        }

        /// <summary>Windows' real store for passwords. Only where nobody has any: on the machines of GitHub.</summary>
        static void TestStore()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            Console.WriteLine("Parola kasası");
            const string target = "Kadraj/Deneme";
            Check(Credentials.Delete(target) && Credentials.Read(target) == null, "boş");
            Credentials.Write(target, "wiro.ai", "anahtar-1\ngizli ı ş ğ");
            Check(Credentials.Read(target) == "anahtar-1\ngizli ı ş ğ", "yazılan aynen okundu");
            Credentials.Write(target, "wiro.ai", "anahtar-2");
            Check(Credentials.Read(target) == "anahtar-2", "yenisi eskinin yerine geçti");
            Check(Credentials.Delete(target) && Credentials.Read(target) == null, "silindi");
        }

        static string Fails(Recording r, string key, WiroProblem kind)
        {
            return Problem(() => Recognizer.Run(Order(r, key), CancellationToken.None, delegate { }), kind);
        }

        /// <summary>Cancels in the middle; how long that took (ms), or -1 if it went on.</summary>
        static long Cancelled(Recording r, string key, int stage)
        {
            CancellationTokenSource cancel = new CancellationTokenSource();
            ManualResetEventSlim there = new ManualResetEventSlim();
            Task work = Task.Run(delegate
            {
                Recognizer.Run(Order(r, key), cancel.Token, delegate(int s, double done) { if (s == stage) there.Set(); });
            });
            there.Wait(20000);
            Thread.Sleep(200);
            Stopwatch clock = Stopwatch.StartNew();
            cancel.Cancel();
            try
            {
                work.Wait(20000);
            }
            catch (AggregateException e)
            {
                return e.InnerException is OperationCanceledException ? clock.ElapsedMilliseconds : -1;
            }
            return -1;
        }

        static void TestTrouble(Recording r)
        {
            Console.WriteLine("Wiro: aksilikler");
            Publish(Recording.Heard(r.Words, 1), Order(r, "").Parts, "tr");
            Check(Fails(r, "poor-12345678", WiroProblem.Balance).Contains("0,50 $"), "bakiye yetmiyor");
            Check(Fails(r, "limit-12345678", WiroProblem.Other).Contains("2027-01-01"), "harcama sınırı");
            Check(Fails(r, "read-12345678", WiroProblem.Key).Contains("Full Access"), "izin yetmiyor");
            Check(Fails(r, "unknown-12345678", WiroProblem.Key).Length > 9, "bilinmeyen anahtar");
            Check(Fails(r, "fail-12345678", WiroProblem.Other).Contains("The input audio could not be read."), "iş hatayla bitti");
            Check(Fails(r, "busy-12345678", WiroProblem.Other) == "", "başka işler bitene kadar beklendi");
            Check(Fails(r, "broken-12345678", WiroProblem.Other) == "", "anlamsız cevaplara dayandı");
            string unsure = Text.Get("İstek gönderildi ama Wiro'dan cevap gelmedi. İş yine de başlamış olabilir; yeniden denemeden önce wiro.ai'daki işlerine bakabilirsin.");
            Check(Fails(r, "drop-12345678", WiroProblem.Other) == unsure, "bağlantı koptu");
            List<Suggestions.Line> lines = new List<Suggestions.Line> { new Suggestions.Line { Source = 3, Time = 1, Text = "Merhaba." } };
            Client("drop-12345678").Balance();      // leaves a connection open, which the next request may use
            Check(Problem(() => Suggestions.Run(lines, 60, "tr", new WiroKey("drop-12345678", ""), CancellationToken.None), WiroProblem.Other) == unsure, "öneri yazılırken bağlantı koptu");
            Check(Recognizer.Run(Order(r, "run-12345678"), CancellationToken.None, delegate { }).LeftFiles, "silemeyen anahtar bunu söylüyor");
            Check(Recognizer.Run(Order(r, "empty-12345678"), CancellationToken.None, delegate { }).Transcript.Words.Length == 0, "konuşma yok");
            long t = Cancelled(r, "slow-12345678", Recognizer.Waiting);
            Check(t >= 0 && t < 3000, "kuyruktayken vazgeçildi, " + t + " ms");
            t = Cancelled(r, "stuck-12345678", Recognizer.Recognizing);
            Check(t >= 0 && t < 3000, "çalışırken vazgeçildi, " + t + " ms");
            t = Cancelled(r, "silent-12345678", Recognizer.Sending);
            Check(t >= 0 && t < 5000, "cevap beklerken vazgeçildi, " + t + " ms");
            t = Cancelled(r, "late-12345678", Recognizer.Sending);
            Check(t >= 0 && t < 5000, "geç gelen cevap beklenip iş durduruldu, " + t + " ms");
            t = Cancelled(r, "deaf-12345678", Recognizer.Recognizing);
            Check(t >= 0 && t < 5000, "bağlantı kesikken vazgeçildi, " + t + " ms");
            Check(WiroAccount.Notice == null, "durdurulan işlerden söylenecek bir şey kalmadı " + WiroAccount.Notice);
            t = Cancelled(r, "ending-12345678", Recognizer.Recognizing);
            Check(t >= 0 && t < 5000, "tam biterken vazgeçildi, " + t + " ms");
            Same("durdurulamayan işin ücreti söyleniyor", WiroAccount.Notice ?? "", Text.Get("Vazgeçilen bir iş durdurulamadan Wiro'da bitti.") + " " + Text.Format("Wiro hesabından giden: %@.", Format.Dollars(0.0024)));
            string url = Environment.GetEnvironmentVariable("KADRAJ_WIRO_URL");
            Environment.SetEnvironmentVariable("KADRAJ_WIRO_URL", "http://127.0.0.1:9/v1/");
            Check(Fails(r, "good-12345678", WiroProblem.Other) == Text.Get("Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene."), "internet yok");
            Environment.SetEnvironmentVariable("KADRAJ_WIRO_URL", url);
            string silence = Path.Combine(folder, "sessiz.mp4");
            Recording quiet = new Recording();
            quiet.Words.Clear();
            quiet.Write(silence);
            try
            {
                SpeechOrder o = Order(quiet, "good-12345678", new List<Passage> { new Passage { Start = 0, End = 0.004 } });
                Recognizer.Run(o, CancellationToken.None, delegate { });
                Check(false, "sessiz kayıt gönderilmedi");
            }
            catch (UserException)
            {
                Check(true, "sessiz kayıt gönderilmedi");
            }
        }

        /// <summary>What has been paid for is waited for, and nothing is paid for twice.</summary>
        static void TestPatience(Recording r)
        {
            Console.WriteLine("Wiro: sabır");
            Publish(Recording.Heard(r.Words, 1), Order(r, "").Parts, "tr");
            Check(Fails(r, "offline-12345678", WiroProblem.Other) == "", "internet bir süre kesildi, metin yine de geldi");
            Check(Fails(r, "hiccup-12345678", WiroProblem.Other) == "", "Wiro'nun kendi hatası işi bitirmedi");
            SpeechResult kept = Recognizer.Run(Order(r, "keeps-12345678"), CancellationToken.None, delegate { });
            Check(kept.LeftFiles && !kept.MayDelete.HasValue && kept.Transcript.Words.Length == r.Words.Count, "ses silinemedi: söyleniyor, anahtar suçlanmıyor");
            Check(Recognizer.Run(Order(r, "run-12345678"), CancellationToken.None, delegate { }).MayDelete == false, "silme izni olmayan anahtar biliniyor");
            try
            {
                Recognizer.Run(Order(r, "nofile-12345678"), CancellationToken.None, delegate { });
                Check(false, "indirilemeyen metin");
            }
            catch (WiroException e)
            {
                Check(e.Cost == 0.0024 && e.Message.Contains("wiro.ai"), "indirilemeyen metin: ücreti ve nerede olduğu söyleniyor");
            }
            try
            {
                Recognizer.Run(Order(r, "riddle-12345678"), CancellationToken.None, delegate { });
                Check(false, "okunamayan metin");
            }
            catch (WiroException e)
            {
                Check(e.Cost == 0.0024 && e.Message == WiroClient.Unreadable().Message, "okunamayan metin: ücreti ve nerede olduğu söyleniyor");
            }
            Check(Recognizer.Run(Order(r, "cheap-12345678"), CancellationToken.None, delegate { }).Cost == 0.0018, "fiyat değil, alınan ücret söyleniyor");
            string[] both = new string[2];
            Task.WaitAll(Enumerable.Range(0, 2).Select(i => Task.Run(delegate { both[i] = Fails(r, "single-12345678", WiroProblem.Other); })).ToArray());
            Check(both.All(b => b == ""), "iki kayıt birbirini bekledi " + string.Join(" ", both));
        }

        /// <summary>Wiro takes an hour at a time. What was written down before something went wrong is kept.</summary>
        static void TestLongRecording(Recording r)
        {
            Console.WriteLine("Wiro: uzun kayıt");
            double longest = Recognizer.Longest;
            Recognizer.Longest = 36;
            List<Passage> all = Order(r, "").Parts;
            List<SpokenWord> heard = Recording.Heard(r.Words, 1);
            Publish(heard.Where(w => w.Start < 15).ToList(), all, "tr");
            SpeechResult first = Recognizer.Run(Order(r, "second-12345678"), CancellationToken.None, delegate { });
            List<Passage> missing = Passage.Without(all, first.Transcript.Covered);
            Check(first.Trouble != null && first.Trouble.Problem == WiroProblem.Balance && first.Cost == 0.0024 && first.Transcript.Words.Length == heard.Count(w => w.Start < 15), "ilk bölüm duruyor: " + first.Transcript.Words.Length + " kelime");
            Check(missing.Count == 1 && missing[0].Start > 15 && missing[0].Start < 37 && missing[0].End == Recording.Length, "gerisi eksik: " + missing[0].Start.ToString("0.0") + " sn'den sonra");
            CancellationTokenSource stop = new CancellationTokenSource();
            SpeechResult stopped = Recognizer.Run(Order(r, "halt-12345678"), stop.Token, delegate(int stage, double done) { if (stage == Recognizer.Waiting && done > 0.1) stop.Cancel(); });
            Check(stop.IsCancellationRequested && stopped.Trouble != null && stopped.Trouble.Message == "" && stopped.Cost == 0.0024
                && stopped.Transcript.Words.Length == first.Transcript.Words.Length && Passage.Without(all, stopped.Transcript.Covered).Count == 1, "kalanından vazgeçilince ilk bölüm duruyor");
            Recognizer.Longest = longest;
            // Nobody says anything in the rest: that is an answer, too.
            Publish(new List<SpokenWord>(), missing, "tr");
            SpeechOrder rest = Order(r, "second-12345678", missing);
            rest.IsRest = true;
            SpeechResult last = Recognizer.Run(rest, CancellationToken.None, delegate { });
            last.Transcript.Complete(first.Transcript);
            Check(last.Trouble == null && last.Transcript.Words.Length == first.Transcript.Words.Length && Passage.Without(all, last.Transcript.Covered).Count == 0, "geri kalan ayrıca istendi, eksik kalmadı");
            Check(!Directory.EnumerateFiles(Path.GetTempPath(), "Kadraj-*.m4a").Any(), "geçici sesler silindi");
        }

        /// <summary>What the server has seen of us.</summary>
        static void TestLog()
        {
            Console.WriteLine("Wiro: gönderilenler");
            List<Dictionary<string, object>> log = File.ReadAllLines(Path.Combine(folder, "requests.txt")).Select(l => (Dictionary<string, object>)Json.Parse(l)).ToList();
            Func<Dictionary<string, object>, string, string> get = (d, name) => d.ContainsKey(name) ? d[name] as string ?? "" : "";
            Check(log.Count > 60 && log.All(d => get(d, "agent") == "Kadraj" && !d.ContainsKey("wrong")), log.Count + " istek, hepsi anlaşıldı");
            List<Dictionary<string, object>> files = log.Where(d => d.ContainsKey("get")).ToList();
            Check(files.Count > 0 && files.All(d => false.Equals(d["hasKey"])), "dosyalar anahtarsız alındı");
            Dictionary<string, object> run = log.First(d => get(d, "post").StartsWith("Run/")), sound = (Dictionary<string, object>)((Dictionary<string, object>)run["files"])["inputAudio"];
            Same("istenenler", get(run, "post") + " " + Json.Write(run["fields"], false) + " " + get(sound, "name") + " " + get(sound, "type"),
                "Run/nvidia/nemotron-3-5-transcribe-30b-a4b {\"contextTerms\":\"Kadraj, Ayşe\",\"language\":\"tr\",\"speakerLabels\":\"false\",\"wording\":\"verbatim\"} kadraj.m4a audio/mp4");
            Func<string, string> posts = key => string.Join(" ", log.Where(d => get(d, "key") == key && d.ContainsKey("post") && get(d, "post") != "Task/Detail").Select(d => get(d, "post").Split('/')[0] == "Run" ? "Run" : get(d, "post").Substring(5)));
            Same("iyi anahtar", posts("good"), "t/List Run InputOutputDelete Run InputOutputDelete Run InputOutputDelete Limit/List");
            Same("meşgul", posts("busy"), "Run Run Run InputOutputDelete");
            Same("cevapsız kalan iş yinelenmedi", posts("drop"), "Run t/List Run");
            Same("kuyrukta vazgeçilen", posts("slow"), "Run Cancel InputOutputDelete");
            Same("çalışırken vazgeçilen", posts("stuck"), "Run Cancel Kill InputOutputDelete");
            Same("hatayla biten", posts("fail"), "Run InputOutputDelete Run InputOutputDelete");
            Same("cevabı geç gelen", posts("late"), "Run Cancel InputOutputDelete");
            Same("tam biterken vazgeçilen", posts("ending"), "Run Cancel Kill Cancel Kill Cancel Kill InputOutputDelete");
            Same("bağlantı kesikken vazgeçilen", posts("deaf"), "Run Cancel Kill InputOutputDelete");
            Same("internet kesilince yinelenmedi", posts("offline"), "Run InputOutputDelete");
            Same("Wiro'nun hatasında yinelenmedi", posts("hiccup"), "Run InputOutputDelete");
            Same("indirilemeyen metin silinmedi", posts("nofile"), "Run");
            Same("okunamayan metin silinmedi", posts("riddle"), "Run");
            Same("sırayla", posts("single"), "Run InputOutputDelete Run InputOutputDelete");
            Same("uzun kayıt", posts("second"), "Run InputOutputDelete Run Run InputOutputDelete");
            Same("kalanından vazgeçilen uzun kayıt", posts("halt"), "Run InputOutputDelete Run Cancel InputOutputDelete");
        }
    }
}
