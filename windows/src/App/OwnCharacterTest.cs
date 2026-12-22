using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Kadraj.Characters;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Face = Kadraj.App.DrawingTools.Face;

namespace Kadraj.App
{
    /// <summary>The characters that a user has drawn: their pictures, the list of them, and what a recording has of them.</summary>
    static partial class CharacterTest
    {
        /// <summary>For the time of the test the user's own list is somewhere else.</summary>
        static void CheckOwn()
        {
            Console.WriteLine("Kendi resimleri");
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-own-" + Guid.NewGuid().ToString("N")), before = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
            Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
            try
            {
                CheckOwnNames();
                CheckOwnMouth();
                CheckOwnFiles(Path.Combine(folder, "a"));
                CheckOwnList(Path.Combine(folder, "b"));
                CheckOwnPictures(Path.Combine(folder, "c"));
                CheckOwnRecording(Path.Combine(folder, "d"));
            }
            finally
            {
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", before);
                RecordingFolder.RemoveFolder(folder);
            }
        }

        static string[] FilesOf(string sorted)
        {
            return sorted.Split('|').Select(n => n == "-" ? null : n + ".png").ToArray();
        }

        static bool Refuses(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (UserException e)
            {
                return e.Message.Length > 0;
            }
        }

        // ------------------------------------------------------------------ Names

        static void CheckOwnNames()
        {
            string fine = OwnPictures.NameOf(Enumerable.Range(0, 32).Select(i => (byte)(i * 7)).ToArray()), hex = fine.Substring(10, 32);
            string[] wrong = { null, "", "character-.png", hex + ".png", "character-" + hex, "character-" + hex + ".PNG", "Character-" + hex + ".png", "character-" + hex.Substring(1) + "g.png", "character-" + hex.ToUpperInvariant() + ".png",
                "character-" + hex + "0.png", "character-" + hex + ".png:x", @"..\character-" + hex + ".png", @"character-..\..\..\..\..\..\Windows\win32.png", @"C:\Windows\win.ini", @"\\server\share\x.png", "character-" + hex + ".png\0" };
            Check(OwnPictures.IsName(fine) && !wrong.Any(OwnPictures.IsName) && wrong.All(n => OwnCharacters.PlacesOf(n, @"C:\kayit") == null), "yalnızca Kadraj'ın verdiği adlar açılıyor");

            ScreenSource screen = new ScreenSource { PixelWidth = 1920, PixelHeight = 1080, Scale = 1, Kind = "display" };
            CharacterStyle who = new CharacterStyle { Own = new OwnPictures { Id = Guid.NewGuid(), Name = "Mavi" } };
            who.Own[OwnFace.Quiet] = fine;
            string text = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 10, screen, null, new RecordingEvents(), who).ToText();
            int from = text.IndexOf("\"files\" : [", StringComparison.Ordinal), until = text.IndexOf(']', from) + 1;
            Func<string, OwnPictures> read = files => Project.FromText(text.Substring(0, from) + files + text.Substring(until)).Character.Own;
            Check(read("\"files\": [\"" + fine + "\"]")[OwnFace.Quiet] == fine, "adları dosyada");
            bool isSafe = true;
            foreach (string files in wrong.Where(n => n != null).Select(n => "\"files\": [" + Json.Write(n).Trim() + ", \"" + fine + "\"]").Concat(new[] { "\"files\": null", "\"files\": []", "\"files\": 7", "\"files\": [1, null, {}]",
                "\"files\": [" + string.Join(", ", Enumerable.Repeat("\"" + fine + "\"", 5000)) + "]" }))
            {
                OwnPictures own = read(files);
                isSafe &= own.Files.Count == OwnPictures.Faces && own.Files.All(n => n == "" || n == fine) && own[OwnFace.Shouting] != null;
            }
            Check(isSafe, "hazırlanmış bir proje dosyası başka bir dosyaya ulaşamıyor");
            Project named = Project.FromText(text.Replace("\"Mavi\"", "null")), longer = Project.FromText(text.Replace("\"Mavi\"", "\"" + new string('a', 100000) + "\""));
            Check(Cast.NameOf(named.Character) == Text.Get("Karakterim") && longer.Character.Own.Name.Length == 40, "adsız da, upuzun adlı da okunuyor");
            Check(new[] { "own", "own x", "own " + Guid.NewGuid().ToString("N"), "own " + new string('0', 32) + " 2" }.All(s => Cast.Read(s) == null), "listede olmayan kimseyi seçmiyor");

            // The files in the order: quiet, speaking, blinking, both, shouting
            string[] sorts =
            {
                "Aksu_MouthClosed|Aksu_MouthOpen|-|-|-", "ağzı kapalı|ağzı açık|gözü kapalı|-|bağırıyor", "idle|talk|blink|talk_blink|scream", "closed|open|-|-|-", "1|2|-|-|-", "Img (1)|Img (2)|Img (3)|-|-",
                "closed mouth open eyes|open mouth open eyes|closed mouth closed eyes|open mouth closed eyes|-", "fox-mouth-closed-eyes-open|fox-mouth-open-eyes-open|fox-mouth-closed-eyes-closed|fox-mouth-open-eyes-closed|-",
                "MouthClosedEyesOpen|MouthOpenEyesOpen|MouthClosedEyesClosed|MouthOpenEyesClosed|-", "Susarken|Konuşurken|Göz kırparken|-|Bağırınca", "Lina|Lina talking|-|-|-", "Lina_normal|Lina_speaking|Lina_blink|Lina_speaking_blink|Lina_yell", "SUSUYOR|KONUŞUYOR|-|-|-"
            };
            Random random = new Random(5);
            foreach (string sort in sorts)
            {
                string[] files = FilesOf(sort), sorted = OwnCharacters.Sort(files.Where(f => f != null).OrderBy(f => random.Next()));
                bool isRight = sorted.SequenceEqual(files);
                if (!isRight) Check(false, "resimler karıştı: " + string.Join("|", sorted) + " yerine " + sort);
            }
            Check(OwnCharacters.Sort(new[] { "talking.png" }).SequenceEqual(FilesOf("talking|-|-|-|-")) && OwnCharacters.Sort(new string[0]).All(f => f == null)
                && OwnCharacters.Sort(Enumerable.Range(1, 9).Select(i => i + ".png")).SequenceEqual(FilesOf("1|2|3|4|5")), "tek resim de, çok resim de, " + sorts.Length + " türlü ad da yerini buluyor");
            string mine = Text.Get("Karakterim");
            string[][] names =
            {
                new[] { "Aksu", "Aksu_MouthClosed.png", "Aksu_MouthOpen.png" }, new[] { "Mor kedi", @"C:\x\mor kedi ağzı açık.png", @"C:\x\mor kedi ağzı kapalı.png" }, new[] { mine, "img1.png", "img2.png" }, new[] { mine, "1.png", "2.png" },
                new[] { mine, "open.png", "closed.png" }, new[] { "İnci", "inci konuşurken.png", "inci susarken.png" }, new[] { "Lina", "Lina.png" }, new[] { mine, ".png" }
            };
            foreach (string[] n in names) if (OwnCharacters.NameOf(n.Skip(1)) != n[0] && !(n[0] == "İnci" && OwnCharacters.NameOf(n.Skip(1)) == "Inci")) Check(false, "adı " + n[0] + " olmalıydı: " + OwnCharacters.NameOf(n.Skip(1)));
            Check(OwnCharacters.NameOf(new[] { new string('x', 300) + ".png" }).Length == 40, "adını dosyalardan alıyor");
        }

        // ------------------------------------------------------------------ When it speaks

        /// <summary>With two pictures the mouth is open or closed. It has to follow the syllables and must not flicker.</summary>
        static void CheckOwnMouth()
        {
            RecordingEvents nothing = new RecordingEvents();
            foreach (double level in new double[] { -12, -36 })
            {
                Speaker speaker = new Speaker(7, 60, level);
                CharacterMotion motion = new RecordedMotion(Hear(speaker.Samples), nothing, true, (double)speaker.Samples.Length / Rate);
                bool[] speaks = Enumerable.Range(0, 60 * 60).Select(i => motion.At(i / 60.0).Pose.Speaks > 0.5).ToArray();
                List<int> runs = new List<int>();
                for (int i = 1, from = 0; i < speaks.Length; i++)
                    if (speaks[i] != speaks[i - 1])
                    {
                        runs.Add(i - from);
                        from = i;
                    }
                double often = runs.Count / 2.0 / 60, much = speaks.Count(s => s) / (double)speaks.Length;
                double silent = speaker.Said.Skip(1).Where(s => s.Key == ' ').Average(s => motion.At(s.Value).Pose.Speaks), wide = speaker.Said.Skip(1).Where(s => s.Key == 'a').Average(s => motion.At(s.Value).Pose.Speaks);
                Check(often > 0.8 && often < 6 && runs.Min() >= 3 && silent < 0.05 && wide > 0.8,
                    Say("{0} dB: iki resimli ağız saniyede {1:0.0} kez açılıyor, en kısası {2} ms, a'da {3:0}% açık, susunca {4:0}%, toplam {5:0}%", level, often, runs.Min() * 1000 / 60, wide * 100, silent * 100, much * 100));
            }
        }

        // ------------------------------------------------------------------ Files of the user

        static uint Crc(byte[] bytes, int from, int length)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = from; i < from + length; i++)
            {
                crc ^= bytes[i];
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            return ~crc;
        }

        /// <summary>A PNG that says it is so large, and has next to nothing in it.</summary>
        static byte[] HugePng(int width, int height)
        {
            MemoryStream s = new MemoryStream();
            Action<uint> number = n => s.Write(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }, 0, 4);
            Action<string, byte[]> chunk = delegate(string kind, byte[] data)
            {
                byte[] all = Encoding.ASCII.GetBytes(kind).Concat(data).ToArray();
                number((uint)data.Length);
                s.Write(all, 0, all.Length);
                number(Crc(all, 0, all.Length));
            };
            s.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            chunk("IHDR", new byte[] { (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0 });
            chunk("IDAT", new byte[] { 0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01 });
            chunk("IEND", new byte[0]);
            return s.ToArray();
        }

        static void CheckOwnFiles(string folder)
        {
            string fine = DrawingTools.Save(folder, "mavi.png", Face.Quiet), text = Path.Combine(folder, "yazi.png"), empty = Path.Combine(folder, "bos.png"), heavy = Path.Combine(folder, "agir.png"), huge = Path.Combine(folder, "dev.png"),
                half = Path.Combine(folder, "yarim.png"), nothing = DrawingTools.Save(folder, "gorunmez.png", new byte[DrawingTools.Width * DrawingTools.Height * 4]);
            File.WriteAllText(text, "resim değil");
            File.WriteAllBytes(empty, new byte[0]);
            using (FileStream f = File.Create(heavy)) f.SetLength(101L << 20);
            File.WriteAllBytes(huge, HugePng(60000, 60000));
            File.WriteAllBytes(half, File.ReadAllBytes(fine).Take(700).ToArray());
            Process here = Process.GetCurrentProcess();
            here.Refresh();
            long peak = here.PeakPagedMemorySize64;
            Stopwatch clock = Stopwatch.StartNew();
            string[] wrong = { text, empty, heavy, huge, Path.Combine(folder, "yok.png"), folder, nothing };
            foreach (string path in wrong) if (!Refuses(() => OwnCharacters.Make(new[] { path }))) Check(false, Path.GetFileName(path) + " alındı");
            here.Refresh();
            long much = here.PeakPagedMemorySize64 - peak >> 20;
            Check(much < 250 && clock.ElapsedMilliseconds < 5000 && !Directory.Exists(OwnCharacters.Folder) || Directory.GetFiles(OwnCharacters.Folder, "*.tmp").Length == 0,
                Say("{0} bozuk ya da dev dosya geri çevrildi: {1} ms, {2} MB", wrong.Length, clock.ElapsedMilliseconds, much));
            // Half of a picture is one, or it is not. In no case does it break anything.
            Check(!Refuses(() => OwnCharacters.Make(new[] { fine })), "sağlam olan alınıyor");
            Refuses(() => OwnCharacters.Make(new[] { half }));

            // Large ones are made smaller, and nothing of what a camera writes into a file is kept.
            const int w = 4000, h = 3000;
            byte[] pixels = new byte[w * h * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 4 == 3 ? 255 : 120);
            string kept = Path.Combine(OwnCharacters.Folder, OwnCharacters.Take(DrawingTools.Save(folder, "buyuk.jpg", pixels, w, h)));
            System.Windows.Media.Imaging.BitmapSource small = Pictures.Open(kept, 9999);
            Check(small.PixelWidth == OwnFigure.Largest && small.PixelHeight == OwnFigure.Largest * h / w && !Encoding.ASCII.GetString(File.ReadAllBytes(kept)).Contains("tEXt"), "büyük fotoğraf küçülüyor: " + small.PixelWidth + "x" + small.PixelHeight);
            Check(OwnCharacters.Take(fine) == OwnCharacters.Take(fine) && OwnPictures.IsName(OwnCharacters.Take(fine)), "aynı resmin adı hep aynı");
        }

        // ------------------------------------------------------------------ The list

        static void CheckOwnList(string folder)
        {
            string list = Path.Combine(OwnCharacters.Folder, "characters.json");
            string[] files = { DrawingTools.Save(folder, "mavi ağzı kapalı.png", Face.Quiet), DrawingTools.Save(folder, "mavi ağzı açık.png", Face.Speaks), DrawingTools.Save(folder, "mavi gözü kapalı.png", Face.Blinks),
                DrawingTools.Save(folder, "mavi bağırıyor.png", Face.Shouts) };
            CharacterStyle who = OwnCharacters.Make(files), second = OwnCharacters.Make(files.Take(1).ToList());
            Check(OwnCharacters.All().Count == 0 && who.Own.Name == "Mavi" && !who.HasCard && who.Own.Files.Count(n => n.Length > 0) == 4 && who.Own[OwnFace.SpeakingBlinking] == "" && second.Own.Id != who.Own.Id && second.Own[OwnFace.Quiet] == who.Own[OwnFace.Quiet],
                "resimlerden bir karakter: " + who.Own.Name);
            int told = 0;
            Action count = delegate { told++; };
            OwnCharacters.Changed += count;
            OwnCharacters.Put(who);
            OwnCharacters.Put(second);
            Check(told == 2 && OwnCharacters.All().Count == 2 && Json.Same(OwnCharacters.Find(who.Own.Id), who) && Json.Same(Cast.Read(Cast.Write(who)), who), "listede, ayarlardan da bulunuyor");
            OwnCharacters.All()[0].Own.Name = "başka";
            OwnCharacters.All().Clear();
            Check(OwnCharacters.All().Count == 2 && OwnCharacters.All()[0].Own.Name == "Mavi", "listeyi alan onu bozamıyor");

            // Somebody else writes into it: Claude's tools are a program of their own.
            string text = File.ReadAllText(list);
            File.WriteAllText(list, text.Replace("\"Mavi\"", "\"Derin Mavi\""));
            Check(OwnCharacters.Find(who.Own.Id).Own.Name == "Derin Mavi", "başka bir programın yazdığı görülüyor");
            File.SetLastWriteTimeUtc(list, DateTime.UtcNow.AddMinutes(-5));     // it looks new, so it would be read again
            using (new FileStream(list, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                bool isKnown = OwnCharacters.All().Count == 2, hasTold = false;
                try
                {
                    OwnCharacters.Remove(second.Own.Id);
                }
                catch (IOException)
                {
                    hasTold = true;
                }
                Check(isKnown && hasTold && told == 2, "liste kilitliyken bilineni gösteriyor, değişikliğin olmadığını söylüyor");
            }
            Check(OwnCharacters.All().Count == 2, "kilit kalkınca ikisi de yerinde");

            // What nobody needs goes, but not at once: a recording may be about to take it along.
            string gone = Path.Combine(OwnCharacters.Folder, who.Own[OwnFace.Shouting]), shared = Path.Combine(OwnCharacters.Folder, who.Own[OwnFace.Quiet]);
            foreach (string f in Directory.GetFiles(OwnCharacters.Folder, "*.png")) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-3));
            OwnCharacters.Remove(who.Own.Id);
            Check(OwnCharacters.All().Count == 1 && File.Exists(gone) && File.Exists(shared), "listeden çıkanın resmi bir süre daha duruyor");
            File.SetLastWriteTimeUtc(gone, DateTime.UtcNow.AddDays(-2));
            string foreign = Path.Combine(OwnCharacters.Folder, "character-benim.png");
            File.Copy(files[0], foreign);
            File.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddDays(-9));
            second.Look = 1;
            OwnCharacters.Put(second);
            Check(!File.Exists(gone) && File.Exists(shared) && File.Exists(foreign), "sonra gidiyor, başkasının dosyası ve hâlâ kullanılan kalıyor");

            // A list that cannot be read is not thrown away.
            foreach (string damaged in new[] { "{ \"characters\": [ {", new string(' ', (1 << 20) + 1), "[]", "\0\0\0" })
            {
                File.WriteAllText(list, damaged);
                bool isEmpty = OwnCharacters.All().Count == 0;
                if (File.Exists(list + ".bak")) File.Delete(list + ".bak");
                OwnCharacters.Put(second);
                if (!isEmpty || OwnCharacters.All().Count != 1 || !File.Exists(shared) || damaged != "[]" && File.ReadAllText(list + ".bak") != damaged) Check(false, "bozuk liste: " + damaged.Substring(0, 3));
            }
            File.WriteAllText(list, "{ \"characters\": [ {}, { \"own\": {} }, { \"own\": { \"files\": [\"..\\\\..\\\\x.png\"] } }, 5, null ] }");
            Check(OwnCharacters.All().Count == 0, "bozuk listeyle de çalışıyor, onu saklıyor");
            OwnCharacters.Changed -= count;
        }

        // ------------------------------------------------------------------ The pictures

        /// <summary>The same picture seen in a mirror</summary>
        static byte[] Mirrored(byte[] pixels, int width)
        {
            byte[] other = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length / 4; i++) Buffer.BlockCopy(pixels, i * 4, other, (i / width * width + width - 1 - i % width) * 4, 4);
            return other;
        }

        static void CheckOwnPictures(string folder)
        {
            Func<string[], CharacterStyle> make = files => OwnCharacters.Make(files);
            string quiet = DrawingTools.Save(folder, "ağzı kapalı.png", Face.Quiet), speaks = DrawingTools.Save(folder, "ağzı açık.png", Face.Speaks), blinks = DrawingTools.Save(folder, "gözü kapalı.png", Face.Blinks),
                both = DrawingTools.Save(folder, "ağzı açık gözü kapalı.png", Face.Speaks | Face.Blinks), shouts = DrawingTools.Save(folder, "bağırıyor.png", Face.Shouts);
            OwnFigure all = (OwnFigure)Cast.Of(make(new[] { quiet, speaks, blinks, both, shouts }), null), two = (OwnFigure)Cast.Of(make(new[] { quiet, speaks }), null), one = (OwnFigure)Cast.Of(make(new[] { quiet }), null);
            Check(all.IsReady && !all.IsPhoto && all.IsCutBelow && Enumerable.Range(0, OwnPictures.Faces).All(i => all.Has((OwnFace)i)) && !two.Has(OwnFace.Blinking), "çizim: alt kenarından kesik, beş resmi var");
            CharacterPose calm = new CharacterPose(), speaking = new CharacterPose { Speaks = 1 }, blinking = new CharacterPose { LeftLid = 1, RightLid = 1 }, neither = new CharacterPose { Speaks = 1, LeftLid = 1, RightLid = 1 }, shouting = new CharacterPose { Speaks = 1, Wonder = 1 };
            Func<OwnFigure, string> faces = f => string.Join(" ", new[] { calm, speaking, blinking, neither, shouting }.Select(p => (int)f.FaceOf(p)));
            Check(faces(all) == "0 1 2 3 4" && faces(two) == "0 1 0 1 1" && faces(one) == "0 0 0 0 0", "her duruma resmi, yoksa en yakını: " + faces(all) + " / " + faces(two) + " / " + faces(one));

            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            {
                const int w = 460, h = 520;
                Area card = new Area(30, 90, 430, 490);
                Colouring colours = OwnFigure.Cards[0];
                Func<Figure, CharacterPose, byte[]> draw = (f, pose) => Draw(gpu, painter, f, colours, pose, w, h, card, 56);
                byte[] behind = Card(gpu, colours, w, h, card, 56), closed = draw(all, calm), open = draw(all, speaking);
                double seen = Different(behind, closed, w, new Area(0, 0, w, h)), changed = Different(closed, open, w, new Area(0, 0, w, h));
                // Its mouth is 40 of 235 pixels wide, a little below the middle.
                double elsewhere = changed - Different(closed, open, w, new Area(card.CenterX - 50, 200, card.CenterX + 50, 460));
                Check(seen > 0.25 && changed > 0.003 && changed < 0.03 && elsewhere == 0, Say("konuşunca yalnızca ağzı değişiyor: resmin {0:0.0}% yerini kaplıyor, {1:0.00}% değişiyor, başka yerde {2:0.000}%", seen * 100, changed * 100, elsewhere * 100));

                CharacterStyle flipped = make(new[] { quiet, speaks });
                flipped.Own.IsFlipped = true;
                Figure other = Cast.Of(flipped, null);
                double mirror = Different(Mirrored(draw(two, calm), w), draw(other, calm), w, new Area(0, 0, w, h)), same = Different(draw(two, calm), draw(other, calm), w, new Area(0, 0, w, h));
                Check(other != (Figure)two && mirror < 0.004 && same > 0.003, Say("aynalanınca tam tersi: {0:0.00}% fark, düz hâline {1:0.00}%", mirror * 100, same * 100));

                // Pictures in other sizes lie where the first one lies.
                byte[] half = Halved(DrawingTools.Pixels(Face.Speaks), DrawingTools.Width, DrawingTools.Height);
                OwnFigure mixed = (OwnFigure)Cast.Of(make(new[] { quiet, DrawingTools.Save(folder, "yarım ağzı açık.png", half, DrawingTools.Width / 2, DrawingTools.Height / 2) }), null);
                Vec there = Middle(behind, draw(two, speaking), w), same2 = Middle(behind, draw(mixed, speaking), w);
                double moved = Math.Max(Math.Abs(there.X - same2.X), Math.Abs(there.Y - same2.Y));
                Check(moved < 2, Say("yarı boydaki resim aynı yerde duruyor: ortası {0:0.00} piksel oynuyor", moved));

                // A photo fills its card to the edge, and nothing of the card is seen.
                OwnFigure photo = (OwnFigure)Cast.Of(make(new[] { DrawingTools.Save(folder, "foto.jpg", DrawingTools.Pixels(Face.Quiet, true)) }), null);
                double full = Different(behind, draw(photo, calm), w, card.Inset(20)) * w * h / (card.Width - 40) / (card.Height - 40), beyond = Different(behind, draw(photo, calm), w, new Area(0, 0, w, card.Top - 2));
                Check(photo.IsPhoto && full > 0.98 && beyond == 0, Say("fotoğraf kartı dolduruyor: {0:0}%, kartın dışında {1:0.000}%", full * 100, beyond * 100));
                Check(!Refuses(() => { if (!make(new[] { DrawingTools.Save(folder, "foto2.jpg", DrawingTools.Pixels(Face.Speaks, true)) }).HasCard) throw new UserException("x"); }), "fotoğraf kartıyla geliyor");

                // Somebody with feet, and a drawing of few pixels
                byte[] whole = DrawingTools.Pixels(Face.Quiet);
                for (int y = 270; y < DrawingTools.Height; y++)
                    for (int x = 0; x < DrawingTools.Width; x++) if (y >= 305 || x > 110 && x < 190) whole[(y * DrawingTools.Width + x) * 4 + 3] = 0;
                OwnFigure standing = (OwnFigure)Cast.Of(make(new[] { DrawingTools.Save(folder, "ayakta.png", whole) }), null);
                Check(!standing.IsCutBelow && !standing.IsPhoto, "ayakları olan kesik sayılmıyor");
                const int side = 24;
                byte[] pixels = new byte[side * side * 4];
                for (int y = 2; y < side - 2; y++)
                    for (int x = 2; x < side - 2; x++)
                    {
                        int i = (y * side + x) * 4;
                        pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)((x + y) % 2 == 0 ? 255 : 0);
                        pixels[i + 3] = 255;
                    }
                byte[] squares = draw(Cast.Of(make(new[] { DrawingTools.Save(folder, "piksel.png", pixels, side, side) }), null), calm);
                int clear = 0, blurred = 0;
                for (int y = 250; y < 330; y++)
                    for (int x = 190; x < 270; x++)
                    {
                        byte grey = squares[(y * w + x) * 4 + 1];
                        if (grey < 40 || grey > 215) clear++;
                        else blurred++;
                    }
                Check(clear > blurred * 4, "piksel çizimi keskin kalıyor: " + clear + " net, " + blurred + " arada");

                // What is damaged or not there: only the card is seen.
                CharacterStyle lost = make(new[] { quiet });
                lost.Own[OwnFace.Quiet] = OwnPictures.NameOf(new byte[32]);
                Figure missing = Cast.Of(lost, folder);
                Check(Different(behind, draw(missing, calm), w, new Area(0, 0, w, h)) < 0.0001 && missing.IsReady, "resmi kayıpsa yalnızca kartı görünüyor");
                File.WriteAllBytes(Path.Combine(folder, OwnPictures.NameOf(new byte[] { 1 }.Concat(new byte[31]).ToArray())), HugePng(5000, 5000));
                lost.Own[OwnFace.Quiet] = OwnPictures.NameOf(new byte[] { 1 }.Concat(new byte[31]).ToArray());
                Check(Different(behind, draw(Cast.Of(lost, folder), calm), w, new Area(0, 0, w, h)) < 0.0001 && OwnCharacters.Open(OwnCharacters.PlacesOf(lost.Own[OwnFace.Quiet], folder), 200) == null
                    && OwnCharacters.Open(OwnCharacters.PlacesOf(two.IsReady ? make(new[] { quiet }).Own[OwnFace.Quiet] : "", folder), 200).PixelHeight == 200, "kayıttaki dev bir resim açılmıyor");
            }
        }

        /// <summary>The middle of everything that is seen in front of something</summary>
        static Vec Middle(byte[] behind, byte[] pixels, int width)
        {
            double x = 0, y = 0, all = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (Math.Abs(pixels[i] - behind[i]) + Math.Abs(pixels[i + 1] - behind[i + 1]) + Math.Abs(pixels[i + 2] - behind[i + 2]) < 60) continue;
                x += i / 4 % width;
                y += i / 4 / width;
                all++;
            }
            return new Vec(x / all, y / all);
        }

        static byte[] Halved(byte[] pixels, int width, int height)
        {
            byte[] half = new byte[width / 2 * (height / 2) * 4];
            for (int y = 0; y < height / 2; y++)
                for (int x = 0; x < width / 2; x++)
                {
                    int[] four = { (y * 2 * width + x * 2) * 4, (y * 2 * width + x * 2 + 1) * 4, ((y * 2 + 1) * width + x * 2) * 4, ((y * 2 + 1) * width + x * 2 + 1) * 4 };
                    int opacity = four.Sum(i => pixels[i + 3]), at = (y * (width / 2) + x) * 4;
                    if (opacity == 0) continue;
                    for (int k = 0; k < 3; k++) half[at + k] = (byte)(four.Sum(i => pixels[i + k] * pixels[i + 3]) / opacity);
                    half[at + 3] = (byte)(opacity / 4);
                }
            return half;
        }

        // ------------------------------------------------------------------ In a recording

        static void CheckOwnRecording(string folder)
        {
            string home = Path.Combine(folder, "kayit"), copy = Path.Combine(folder, "kopya");
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(copy);
            CharacterStyle who = OwnCharacters.Make(new[] { DrawingTools.Save(folder, "mavi ağzı kapalı.png", Face.Quiet), DrawingTools.Save(folder, "mavi ağzı açık.png", Face.Speaks) });
            who.Look = 2;
            ScreenSource screen = new ScreenSource { PixelWidth = 1920, PixelHeight = 1080, Scale = 1, Kind = "display" };
            Project p = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 10, screen, null, new RecordingEvents(), who), again = Project.FromText(p.ToText());
            Check(p.HasOwnCharacter && p.IsCutOut && Json.Same(again.Character, who), "kamerasının yerinde, dosyada da");
            Func<string, string[]> pictures = f => Directory.GetFiles(f).Select(Path.GetFileName).Where(OwnPictures.IsName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            string[] both = who.Own.Files.Where(n => n.Length > 0).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            ProjectStore.Write(p, home);
            Check(pictures(home).SequenceEqual(both) && Directory.GetFiles(home, "*.tmp").Length == 0, "kaydedilince resimleri yanına geliyor");

            // Its list is gone, as on another computer: a copy takes them from the recording.
            Directory.Move(OwnCharacters.Folder, OwnCharacters.Folder + "-yok");
            OwnCharacters.Give(who, copy, home);
            Check(pictures(copy).SequenceEqual(both) && both.All(n => File.ReadAllBytes(Path.Combine(copy, n)).SequenceEqual(File.ReadAllBytes(Path.Combine(home, n)))), "kopyası onları kayıttan alıyor");
            OwnFigure figure = (OwnFigure)Cast.Of(who, copy);
            figure.GetReady();
            Check(!figure.IsEmpty && figure.Has(OwnFace.Speaking), "oradan okunuyor");
            OwnCharacters.Adopt(who, copy);
            Check(OwnCharacters.HasAll(who.Own) && Json.Same(OwnCharacters.Find(who.Own.Id), who), "oradan listeye giriyor");
            Check(Cast.Of(who, home) == Cast.Of(who, folder) && Cast.Of(who, home) == Cast.Of(who, null), "listedeyken bütün kayıtlar için bir kez okunuyor");

            string own = Path.Combine(home, "character-not.png"), film = Path.Combine(home, "screen.mp4");
            File.WriteAllText(own, "x");
            File.WriteAllText(film, "x");
            OwnCharacters.Tidy(home, new[] { who.Own[OwnFace.Quiet] });
            Check(pictures(home).SequenceEqual(new[] { who.Own[OwnFace.Quiet] }) && File.Exists(own) && File.Exists(film), "gereksiz resim gidiyor, başka hiçbir dosya gitmiyor");
        }
    }
}
