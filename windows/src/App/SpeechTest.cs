using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Assistant;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.App
{
    /// <summary>
    /// "--speech-test folder": the rules for texts and subtitles, fetching what is needed to write speech down, and writing it
    /// down. The server, the ear and those who write the texts for YouTube are made up (FakeSpeech, FakeMinds).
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
            using (FakeSpeech speech = new FakeSpeech("tr", "en"))
            {
                TestFetching(speech);
                TestRecognition(r, speech);
            }
            TestListener();
            TestWriting();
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
            Same("büyük harf", Letters.Capitals("ışık iyi çığ", "tr") + " " + Letters.Capitals("iyi straße", "en"), "IŞIK İYİ ÇIĞ IYI STRAßE");
            Same("başka dillerde de", Letters.Capitals("λόγος", "el") + " " + Letters.Capitals("și ța", "ro") + " " + Letters.Capitals("việt ơn", "vi") + " " + Letters.Capitals("µ", "en"), "ΛΌΓΟΣ ȘI ȚA VIỆT ƠN µ");
            // The font of Windows has no name in a project, and that must not make all of its weights one.
            Func<int?, bool, SubtitleFont> font = (weight, isItalic) => SubtitleFont.Of(new SubtitleStyle { Look = SubtitleLook.Outline, Weight = weight, Italic = isItalic ? true : (bool?)null });
            Check(font(null, false).Face.Weight.ToOpenTypeWeight() == 700 && font(400, false).Face.Weight.ToOpenTypeWeight() == 400 && font(800, true).Face.Style == System.Windows.FontStyles.Italic && font(400, false).Face.Style == System.Windows.FontStyles.Normal
                && SubtitleFont.Of(new SubtitleStyle()).Face.Weight.ToOpenTypeWeight() == 600 && SubtitleFont.Of(new SubtitleStyle { Capitals = true }).Scale != 1 && SubtitleFont.Of(new SubtitleStyle()).Scale == 1, "Windows yazısının kalınlığı ve eğikliği seçildiği gibi");
            TestFonts();
        }

        /// <summary>The fonts that Kadraj brings along: found, whole, and nothing of theirs is cut off.</summary>
        static void TestFonts()
        {
            const string needed = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789ĞğİıŞşÇçÖöÜü.,:;?!'\"()-…’“”%&";
            string licenses = Rendering.Resources.Text("licenses.txt");
            List<string> wrong = new List<string>();
            foreach (string name in SubtitleFont.Names)
            {
                foreach (int weight in new[] { 400, 700, 800 })
                {
                    SubtitleFont font = SubtitleFont.Of(new SubtitleStyle { Look = SubtitleLook.Outline, Font = name, Weight = weight });
                    GlyphTypeface face;
                    // Fattened by Windows, or that of another font: then ours is not as it was drawn.
                    if (!font.Face.TryGetGlyphTypeface(out face) || !face.FamilyNames.Values.Contains(name) && !face.Win32FamilyNames.Values.Any(n => n.StartsWith(name)) || face.StyleSimulations != StyleSimulations.None)
                    {
                        wrong.Add(name + " " + weight);
                        continue;
                    }
                    if (needed.Any(c => !face.CharacterToGlyphMap.ContainsKey(c))) wrong.Add(name + ": harf eksik");
                    // In a font without small letters "ı" and "i" are the same.
                    Func<char, Rect> shape = c => face.GetGlyphOutline(face.CharacterToGlyphMap[c], 100, 100).Bounds;
                    if ((shape('ı') == shape('i')) == SubtitleFont.HasSmallLetters(name) || font.IsCapital == SubtitleFont.HasSmallLetters(name)) wrong.Add(name + ": küçük harf");
                    string owner = face.Copyrights.Values.First();
                    if (!licenses.Contains("\n" + name + ": " + owner.Substring(0, Math.Min(70, owner.Length)))) wrong.Add(name + ": lisansı yok");
                }
            }
            Check(wrong.Count == 0 && SubtitleFont.Names.Count == 11, "yanında gelen 11 yazı tipi tam" + (wrong.Count == 0 ? "" : ": " + string.Join(", ", wrong)));
            wrong.Clear();
            List<SubtitleStyle> styles = SubtitleDesign.All.ConvertAll(d => d.Style);
            foreach (string name in SubtitleFont.Names)
                foreach (bool isCapital in new[] { false, true })
                    foreach (bool isItalic in new[] { false, true })
                    {
                        styles.Add(new SubtitleStyle { Look = SubtitleLook.Outline, Font = name, Weight = 800, Capitals = isCapital, Italic = isItalic, Edge = 0.2, Shadow = 0.08 });
                        styles.Add(new SubtitleStyle { Look = SubtitleLook.Outline, Font = name, Weight = 800, Capitals = isCapital, Italic = isItalic, Edge = 0.4 });
                    }
            const int size = 40;
            foreach (SubtitleStyle style in styles)
            {
                string title = (style.Font ?? "Windows") + (style.Capitals ?? false ? " büyük" : "") + (style.Italic ?? false ? " eğik" : "") + string.Format(CultureInfo.InvariantCulture, " {0} {1}", style.Edge, style.Shadow);
                foreach (string[] texts in new[] { new[] { "jĞİ gjpqy Gördü", "Çığ ŞÇ gitti!" }, new[] { "Âbç köfte KEKİ", "fikir ÖÇ TOF" }, new[] { "Söz verdiK", "ĞÜ gelsin mİ" } })
                {
                    SubtitlePainter painter = Lined(style, size, texts);
                    int width, height;
                    // See SubtitlePainter.IsAsBefore: of those only the letters and the black edge
                    byte[] pixels = Drawn(painter, false, out width, out height);
                    int least = style.Edge.HasValue ? 12 : 72;
                    if (HasInk(pixels, width, 0, 0, RoomAround, height, least) || HasInk(pixels, width, width - RoomAround, 0, width, height, least)) wrong.Add(title + " yanda: " + string.Join("/", texts));
                    if (HasInk(pixels, width, 0, 0, width, RoomAround, least) || HasInk(pixels, width, 0, height - RoomAround, width, height, least)) wrong.Add(title + " üstte, altta: " + string.Join("/", texts));
                    if (Math.Abs(SubtitlePainter.HeightOf(style, 2, size) - painter.Height) > 0.01) wrong.Add(title + ": yükseklik");
                }
                if (style.Font == null) continue;
                // Between two lines nothing may reach over the middle: a full stop is all there is on the other side.
                for (int n = 0; n < 2; n++)
                {
                    SubtitlePainter painter = Lined(style, size, n == 0 ? new[] { "ŞÇgjpqyç", "." } : new[] { ".", "ĞİÖÜÂb" });
                    int width, height, middle = RoomAround + (int)Math.Round(painter.Height / 2), far = (int)(0.12 * painter.Size);
                    byte[] pixels = Drawn(painter, true, out width, out height);
                    if (HasInk(pixels, width, 0, n == 0 ? middle + 1 : middle - far, width, n == 0 ? middle + far : middle - 1, 72)) wrong.Add(title + (n == 0 ? " alt satıra" : " üst satıra") + " giriyor");
                }
            }
            Check(wrong.Count == 0, "hiçbir harfin ucu kesilmiyor, satırlar birbirine girmiyor" + (wrong.Count == 0 ? "" : ": " + wrong.Count + ": " + string.Join(", ", wrong.Take(12))));
            wrong.Clear();
            // The dot of the "i" after an "f": as many dots as without the "f" before it
            foreach (string name in SubtitleFont.Names)
            {
                if (!SubtitleFont.HasSmallLetters(name)) continue;
                Func<string, int> parts = text => SubtitleFont.Of(new SubtitleStyle { Font = name }).Lay(text, false, 100).BuildGeometry(new Point(0, 0)).GetFlattenedPathGeometry().Figures.Count;
                foreach (string pair in new[] { "fi", "fl", "ffi", "fj" }) if (parts(pair) != pair.Sum(c => parts(c.ToString()))) wrong.Add(name + " " + pair);
            }
            Check(wrong.Count == 0, "\"film\" sözünde i'nin noktası duruyor" + (wrong.Count == 0 ? "" : ": " + string.Join(", ", wrong)));
            // Heavy letters stay heavy in an alphabet that the font does not have.
            SubtitleStyle pop = SubtitleDesign.All.Find(d => d.Key == "Patlayan").Style;
            Func<string, int, double> wide = (text, weight) => new System.Windows.Media.FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal), 100, Brushes.Black, 1).Width;
            double russian = SubtitleFont.Of(pop).Lay("ПРИВЕТ", false, 100).Width;
            Check(Math.Abs(russian - wide("ПРИВЕТ", 800)) < Math.Abs(russian - wide("ПРИВЕТ", 400)), "yazı tipinde olmayan harfler de kalın");
        }

        /// <summary>Pixels around a drawing, where nothing of it may be: it would be cut off in the video.</summary>
        const int RoomAround = 24;

        static SubtitlePainter Lined(SubtitleStyle style, double size, string[] texts)
        {
            return new SubtitlePainter(style, texts.ToList(), texts.Select(t => new[] { 0, t.Length }).ToList(), "tr", false, size, 1e6);
        }

        static byte[] Drawn(SubtitlePainter painter, bool isOnlyLetters, out int width, out int height)
        {
            DrawingVisual drawing = new DrawingVisual();
            using (DrawingContext d = drawing.RenderOpen())
            {
                d.PushTransform(new TranslateTransform(RoomAround, RoomAround));
                painter.DrawWords(d, null, null, isOnlyLetters);
            }
            width = (int)Math.Ceiling(painter.Width) + 2 * RoomAround;
            height = (int)Math.Ceiling(painter.Height) + 2 * RoomAround;
            RenderTargetBitmap picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(drawing);
            byte[] pixels = new byte[width * height * 4];
            picture.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        static bool HasInk(byte[] pixels, int width, int left, int top, int right, int bottom, int least)
        {
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++) if (pixels[(y * width + x) * 4 + 3] >= least) return true;
            return false;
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

        /// <summary>Whoever is connected writes them. OpenAI and Anthropic are played by FakeMinds.</summary>
        static void TestWriting()
        {
            Console.WriteLine("Öneriler");
            List<Suggestions.Line> lines = new List<Suggestions.Line> { new Suggestions.Line { Source = 3, Time = 1, Text = "Merhaba." }, new Suggestions.Line { Source = 9, Time = 7, Text = "Hoşça kal." } };
            const string answer = "{\"titles\":[\"Başlık\"],\"description\":\"Açıklama\",\"chapters\":[{\"sentence\":2,\"title\":\"Son\"}]}";
            Talk.Hurry = true;
            Check(Suggestions.Begin(Way.None, "tr") == null && Suggestions.Begin(Way.Claude, "tr") == null, "kimse bağlı değilken sorulmuyor");
            using (FakeMinds minds = new FakeMinds())
            {
                foreach (string name in new[] { "KADRAJ_CLAUDE_URL", "KADRAJ_OPENAI_URL", "KADRAJ_CHATGPT_URL" }) Environment.SetEnvironmentVariable(name, minds.Address);
                foreach (Way way in new[] { Way.OpenAi, Way.Claude })
                {
                    Accounts.Connect(way, way == Way.Claude ? FakeMinds.ClaudeKey : FakeMinds.OpenAiKey);
                    Func<FakeMinds.Turn, VideoTexts> write = delegate(FakeMinds.Turn turn)
                    {
                        minds.Forget();
                        minds.Plan(turn);
                        return Suggestions.Run(lines, 60, Suggestions.Begin(way, "tr"), CancellationToken.None);
                    };
                    Func<FakeMinds.Turn, string> fails = delegate(FakeMinds.Turn turn)
                    {
                        try
                        {
                            write(turn);
                            return "";
                        }
                        catch (UserException e)
                        {
                            return e.Message;
                        }
                    };
                    VideoTexts made = write(new FakeMinds.Turn { Tools = new[] { "write_video_texts", answer } });
                    Check(made.Titles.Single() == "Başlık" && made.Description == "Açıklama" && made.Chapters.Single().Start == 9, Accounts.NameOf(way) + ": yazıldı");
                    string body = minds.Questions.Single().Body;
                    Check(minds.Complaints.Length == 0 && body.Contains("write_video_texts") && body.Contains("in Turkish") && body.Contains("[0:00:07] Hoşça kal.") && !body.Contains("edit_recording"), "yalnızca metin gitti " + minds.Complaints);
                    Check(write(new FakeMinds.Turn { Words = "Tabii: " + answer }).Titles.Single() == "Başlık", "aracı kullanmayan da anlaşılıyor");
                    Check(fails(new FakeMinds.Turn { Words = "Bunu yapamam." }) == Text.Get("Gelen cevap anlaşılamadı. Yeniden dene."), "anlamsız cevap");
                    Check(fails(new FakeMinds.Turn { Tools = new[] { "write_video_texts", "{\"titles\":7}" } }) == Text.Get("Gelen cevap anlaşılamadı. Yeniden dene."), "eksik cevap");
                    Check(fails(new FakeMinds.Turn { IsRefused = true }) == Text.Get("Yapay zekâ bu video için öneri yazmak istemedi."), "yazmak istemeyen");
                    double cost = Suggestions.CostOf(lines, Accounts.MindOf(way));
                    Check(cost > 0.0005 && cost < 0.1, "yaklaşık tutarı: " + cost.ToString("0.0000", CultureInfo.InvariantCulture));
                    Accounts.Disconnect(way);
                }
                Check(Suggestions.CostOf(lines, new Mind("x", "X")) == 0, "ChatGPT planında ek ücret yok");
            }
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

            /// <summary>As they are heard: the beginnings a little off and in steps of 0.08 s, the ends only guessed.</summary>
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
            // An hour of a game with a very good microphone, and half a minute of talking
            float[] hour = new float[360000];
            for (int i = 0; i < hour.Length; i++) hour[i] = i > 200000 && i < 203000 ? 1e-3f : 1e-8f;
            WordTimes rare = new WordTimes(hour, 3600);
            Check(rare.IsSilent && !Recognizer.IsSilent(rare, hour) && Recognizer.IsSilent(new WordTimes(new float[2000], 10), new float[2000]), "çok az konuşulan uzun kayıt sessiz sayılmıyor");
        }

        // ------------------------------------------------------------------ What has to be fetched

        static string Fetched(SpeechModel model, List<double> told = null)
        {
            try
            {
                model.Fetch(CancellationToken.None, delegate(double done) { if (told != null) told.Add(done); });
                return "";
            }
            catch (UserException e)
            {
                return e.Message;
            }
        }

        static void TestFetching(FakeSpeech speech)
        {
            Console.WriteLine("Konuşma dosyası");
            SpeechModel model = SpeechModel.For("tr");
            string root = Path.GetDirectoryName(model.Folder), part = Path.Combine(root, "tr-0.part"), broken = Text.Get("Konuşma dosyası eksik ya da bozuk indi. İnternet bağlantını kontrol edip yeniden dene.");
            Func<string> there = () => Directory.Exists(root) ? string.Join(" ", Directory.GetFileSystemEntries(root).Select(f => Path.GetFileName(f)).OrderBy(f => f, StringComparer.Ordinal)) : "";
            Func<string> froms = () => string.Join(" ", speech.All.Select(a => a.From));
            Check(!model.IsHere && SpeechModel.For("xx") == null && string.Join(" ", SpeechModel.Languages) == "tr en", "başta yok");

            speech.Mode = FakeSpeech.Mood.Gone;
            Check(Fetched(model).Contains("(HTTP 404)") && there() == "tr-0.part", "sunucuda yoksa nedeni söyleniyor");
            speech.Mode = FakeSpeech.Mood.Elsewhere;
            Check(Fetched(model).Length > 0 && speech.All.All(a => a.Path == "/tr-0.zip"), "başka bir adrese gönderilince gidilmiyor");
            speech.Mode = FakeSpeech.Mood.Wrong;
            int before = speech.All.Count;
            Check(Fetched(model) == broken && there() == "" && speech.All.Count == before + 2, "başka bir dosya gelirse atılıyor: " + there());
            speech.Mode = FakeSpeech.Mood.Broken;
            Check(Fetched(model).Length > 0 && new FileInfo(part).Length == 300000, "yarıda kesildi: " + new FileInfo(part).Length);
            Check(Fetched(model).Length > 0 && new FileInfo(part).Length == 600000 && speech.All.Last().From == 300000, "kaldığı yerden sürdü: " + froms());
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                speech.Mode = FakeSpeech.Mood.Slow;
                Stopwatch clock = new Stopwatch();
                Task work = Task.Run(() => model.Fetch(stop.Token, delegate { }));
                Check(SpinWait.SpinUntil(() => new FileInfo(part).Length >= 800000, 10000), "sürerken");
                clock.Start();
                stop.Cancel();
                Check(Ends(work) && clock.ElapsedMilliseconds < 3000, "vazgeçildi, " + clock.ElapsedMilliseconds + " ms");
            }
            speech.Mode = FakeSpeech.Mood.Good;
            List<double> told = new List<double>();
            Check(Fetched(model, told) == "" && model.IsHere && there() == "tr-0", "indi ve açıldı: " + there());
            Check(told.First() > 0.5 && told.Last() == 1 && told.SequenceEqual(told.OrderBy(x => x)), "ilerlemesi söylendi");
            Check(Directory.GetFiles(model.Folder).Length == 5 && !File.Exists(Path.Combine(root, "disari.txt")), "arşivdeki başka dosyalar açılmadı");
            before = speech.All.Count;
            Check(Fetched(model) == "" && speech.All.Count == before, "ikinci kez inmiyor");
            Check(model.IsWhole, "dosyaları açıldığı gibi");
            Check(speech.All.All(a => a.Agent == "Kadraj"), "kullanıcı hakkında bir şey gitmiyor");

            // Something else is there from before.
            model.Forget();
            Check(!model.IsHere, "silindi");
            File.WriteAllBytes(part, new byte[5000]);
            before = speech.All.Count;
            Check(Fetched(model) == "" && string.Join(" ", speech.All.Skip(before).Select(a => a.From)) == "5000 0", "bozuk bir başlangıç yeniden iniyor: " + froms());
            model.Forget();
            File.WriteAllBytes(part, new byte[5000]);
            speech.Mode = FakeSpeech.Mood.Stubborn;
            Check(Fetched(model) == "", "sürdürmeyen sunucudan da iniyor");
            model.Forget();
            string address = Environment.GetEnvironmentVariable(SpeechModel.Variable);
            Environment.SetEnvironmentVariable(SpeechModel.Variable, "http://127.0.0.1:9/");
            Check(Fetched(model).StartsWith(Text.Get("Konuşma dosyası indirilemedi. İnternet bağlantını kontrol edip yeniden dene; kaldığı yerden sürer.")), "internet yok");
            Environment.SetEnvironmentVariable(SpeechModel.Variable, address);
            speech.Mode = FakeSpeech.Mood.Good;
            // Two windows want it at the same time.
            before = speech.All.Count;
            Task<string>[] both = Enumerable.Range(0, 2).Select(i => Task.Run(() => Fetched(model))).ToArray();
            Task.WaitAll(both);
            Check(both.All(b => b.Result == "") && speech.All.Count == before + 1, "iki pencere isteyince bir kez iniyor");
            SpeechModel.DeleteAll();
            Check(!Directory.Exists(root), "hepsi silindi");

            // A virus scanner is looking at a new file: it is let go after a moment.
            speech.Mode = FakeSpeech.Mood.Slow;
            Task<string> slow = Task.Run(() => Fetched(model));
            Check(SpinWait.SpinUntil(() => File.Exists(part) && new FileInfo(part).Length >= 250000, 10000), "iniyor");
            speech.Hang();
            Check(slow.Result.StartsWith(Text.Get("Konuşma dosyası indirilemedi. İnternet bağlantını kontrol edip yeniden dene; kaldığı yerden sürer.")), "kopan bağlantı disk hatası sayılmıyor: " + slow.Result);
            speech.Mode = FakeSpeech.Mood.Good;
            Directory.CreateDirectory(model.Folder);
            string held = Path.Combine(model.Folder, "x");
            FileStream scanner = File.Open(held, FileMode.Create, FileAccess.Write, FileShare.None);
            Task<string> patient = Task.Run(() => Fetched(model));
            Thread.Sleep(700);
            Check(!patient.IsCompleted, "başka bir program dosyaya bakarken bekliyor");
            scanner.Dispose();
            Check(patient.Result == "" && model.IsWhole && there() == "tr-0", "o bırakınca yerine geçti: " + patient.Result + " " + there());
            SpeechModel.DeleteAll();
        }

        /// <summary>Whether something that was cancelled ends as it should</summary>
        static bool Ends(Task work)
        {
            try
            {
                work.Wait(20000);
            }
            catch (AggregateException e)
            {
                return e.InnerException is OperationCanceledException;
            }
            return false;
        }

        // ------------------------------------------------------------------ Writing it down

        static SpeechOrder Order(Recording r, List<Passage> parts = null)
        {
            return new SpeechOrder { File = r.File, Duration = Recording.Length, Parts = parts ?? new List<Passage> { new Passage { Start = 0, End = Recording.Length } }, Model = SpeechModel.For("tr") };
        }

        static string Fails(SpeechOrder order)
        {
            try
            {
                Recognizer.Run(order, CancellationToken.None, delegate { });
                return "";
            }
            catch (UserException e)
            {
                return e.Message;
            }
        }

        /// <summary>The other process, without a model: it has to go by itself, and whoever waits for it hears of that.</summary>
        static void TestListener()
        {
            Console.WriteLine("Dinleyen ayrı işlem");
            string nothing = Path.Combine(folder, "bos model");
            Directory.CreateDirectory(nothing);
            Stopwatch clock = Stopwatch.StartNew();
            string end = "";
            try
            {
                using (Listener listener = new Listener(nothing, CancellationToken.None)) listener.Listen(new float[Ear.Rate]);
            }
            catch (IOException)
            {
                end = "gitti";
            }
            Check(end == "gitti" && clock.ElapsedMilliseconds < 20000, "dosyaları yoksa kapanıyor, " + clock.ElapsedMilliseconds + " ms");
            Func<byte[], int> first = bytes => Listener.First(new BinaryReader(new MemoryStream(bytes)));
            Check(first(new byte[] { 0x80, 0xBB, 0, 0, 9 }) == 48000 && first(new byte[] { 0xEF, 0xBB, 0xBF, 0x80, 0xBB, 0, 0, 9 }) == 48000, "Windows'un UTF-8 ayarında başa konan üç bayt atlanıyor");
            bool isOver = false;
            try
            {
                first(new byte[] { 0xEF, 0xBB, 0xBF });
            }
            catch (EndOfStreamException)
            {
                isOver = true;
            }
            Check(isOver, "hiçbir şey gelmezse bitiyor");
        }

        static void TestRecognition(Recording r, FakeSpeech speech)
        {
            Console.WriteLine("Yazıya dökme");
            speech.Words = r.Words;
            List<int> stages = new List<int>();
            Transcript t = Recognizer.Run(Order(r), CancellationToken.None, delegate(int stage, double done) { if (stages.Count == 0 || stages[stages.Count - 1] != stage) stages.Add(stage); });
            Check(t.Words.Select(w => w.Text).SequenceEqual(r.Words.Select(w => w.Text)), t.Words.Length + " kelime");
            Check(speech.Silent == 0 && speech.Pieces > 1, "kelimeler sesin içindeki yerlerinde, " + speech.Pieces + " parça, " + speech.Silent + " yanlış");
            Check(t.Sentences.Count > 1 && t.Sentences.All(s => s.Words.Count <= 40) && t.Language == "tr" && t.Engine == "kadraj" && t.Covered.Count == 1, "cümleler ve dil");
            Check(stages.SequenceEqual(new[] { Recognizer.Fetching, Recognizer.Preparing, Recognizer.Recognizing }), "aşamalar: " + string.Join(" ", stages));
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

            // Only what is in the video: without some words in the middle, and without a piece at the beginning.
            int from = Enumerable.Range(8, r.Words.Count).First(i => r.Words[i].Start - r.Words[i - 1].End > 0.3), to = Enumerable.Range(from + 3, r.Words.Count).First(i => r.Words[i].Start - r.Words[i - 1].End > 0.3);
            List<Passage> parts = new List<Passage> { new Passage { Start = 0.5, End = r.Words[from - 1].End + 0.1 }, new Passage { Start = r.Words[to].Start - 0.1, End = Recording.Length - 1 } };
            List<SpokenWord> left = r.Words.Where((w, i) => i < from || i >= to).ToList();
            speech.Seed = 2;
            Transcript some = Recognizer.Run(Order(r, parts), CancellationToken.None, delegate { });
            Check(some.Words.Select(w => w.Text).SequenceEqual(left.Select(w => w.Text)) && speech.Silent == 0, "yalnız videodaki bölümler: " + some.Words.Length + " kelime");
            int wrong = 0;
            for (int i = 0; i < Math.Min(left.Count, some.Words.Length); i++) if (Math.Abs(some.Words[i].Start - left[i].Start) > 0.15) wrong++;
            Check(wrong == 0, "kelimeler kayıttaki yerine döndü (" + wrong + ")");
            Check(some.Words[from - 1].To <= parts[0].End + 0.001 && some.Words[from].From >= parts[1].Start - 0.001, "kesilen bölüm hiçbir kelimenin değil");
            List<Passage> missing = Passage.Without(Order(r).Parts, some.Covered);
            SpeechOrder rest = Order(r, missing);
            rest.IsRest = true;
            Transcript whole = Recognizer.Run(rest, CancellationToken.None, delegate { });
            whole.Complete(some);
            Check(missing.Count == 3 && whole.Words.Length == r.Words.Count && Passage.Without(Order(r).Parts, whole.Covered).Count == 0, "geri kalan ayrıca döküldü, eksik kalmadı: " + whole.Words.Length);

            // Nobody says anything there.
            speech.Pieces = 0;
            List<Passage> end = new List<Passage> { new Passage { Start = 0, End = 1 } };
            Check(Fails(Order(r, end)) == Text.Get("Bu kayıtta hiç ses duyulmuyor.") || Recognizer.Run(Order(r, end), CancellationToken.None, delegate { }).Words.Length == 0, "sessiz bölüm");
            rest = Order(r, end);
            rest.IsRest = true;
            Check(Recognizer.Run(rest, CancellationToken.None, delegate { }).Words.Length == 0, "eksik bölümde kimse konuşmuyor: o da bir cevap");
            Recording quiet = new Recording();
            quiet.Words.Clear();
            quiet.Write(Path.Combine(folder, "sessiz.mp4"));
            speech.Pieces = 0;
            string silent = Fails(Order(quiet, new List<Passage> { new Passage { Start = 0, End = 0.004 } }));
            Check(silent == Text.Get("Bu kayıtta hiç ses duyulmuyor.") && speech.Pieces == 0, "sessiz kayıt dinlenmedi: " + silent + " " + speech.Pieces);

            Console.WriteLine("Yazıya dökerken aksilikler");
            SpeechModel model = SpeechModel.For("tr");
            speech.Pieces = 0;
            speech.BreaksAt = 1;
            Check(Fails(Order(r)) == Text.Get("Konuşma tanıma yarıda kaldı. Yeniden dene; bellek azsa önce büyük programları kapat.") && model.IsHere, "ortada kapandı");
            speech.Pieces = 0;
            speech.BreaksAt = 0;
            Check(Fails(Order(r)).StartsWith(Text.Get("Konuşma tanıma başlayamadı.")) && model.IsHere, "hiç başlayamadı, ama dosyası sağlam: kalıyor");
            string tokens = Path.Combine(model.Folder, "tokens.txt");
            byte[] was = File.ReadAllBytes(tokens);
            was[1000] ^= 1;
            File.WriteAllBytes(tokens, was);
            speech.Pieces = 0;
            Check(Fails(Order(r)) == Text.Get("Konuşma dosyası bozulmuş. Yeniden denersen baştan iner.") && !model.IsHere, "dosyası bozulmuşsa yeniden inecek");
            speech.BreaksAt = -1;
            using (ManualResetEvent until = new ManualResetEvent(false))
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                speech.Until = until;
                bool isListening = false;
                Task work = Task.Run(() => { Recognizer.Run(Order(r), stop.Token, delegate(int stage, double done) { if (stage == Recognizer.Recognizing) isListening = true; }); });
                Check(SpinWait.SpinUntil(() => isListening, 20000), "dinliyor");
                Thread.Sleep(100);
                Stopwatch clock = Stopwatch.StartNew();
                stop.Cancel();
                Check(Ends(work) && clock.ElapsedMilliseconds < 3000, "vazgeçildi, " + clock.ElapsedMilliseconds + " ms");
                speech.Until = null;
            }
        }

        /// <summary>Windows' real store for passwords. Only where nobody has any: on the machines of GitHub.</summary>
        static void TestStore()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            Console.WriteLine("Parola kasası");
            const string target = "Kadraj/Deneme";
            Check(Credentials.Delete(target) && Credentials.Read(target) == null, "boş");
            Credentials.Write(target, "deneme", "anahtar-1\ngizli ı ş ğ");
            Check(Credentials.Read(target) == "anahtar-1\ngizli ı ş ğ", "yazılan aynen okundu");
            Credentials.Write(target, "deneme", "anahtar-2");
            Check(Credentials.Read(target) == "anahtar-2", "yenisi eskinin yerine geçti");
            Check(Credentials.Delete(target) && Credentials.Read(target) == null, "silindi");
        }
    }
}
