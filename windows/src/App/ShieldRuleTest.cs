using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>What counts as private and what does not. Every name, address, number and key in here is invented or made for examples.</summary>
    static partial class ShieldTest
    {
        /// <summary>A key as nobody has it. Made when it is needed: whoever looks for lost keys in this repository should not find any.</summary>
        static string Made(string start, int length)
        {
            const string signs = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            Random random = new Random(length);
            return start + new string(Enumerable.Range(0, length).Select(i => signs[random.Next(signs.Length)]).ToArray());
        }

        /// <summary>What stands in brackets like these «» has to be hidden, and nothing else. Some lines are as they are read from a screen.</summary>
        static readonly string[] Private =
        {
            "E-posta: «deniz.kaya@example.com»", "Kimden: Deniz «deniz.kaya@example.com»", "Giriş yapan: «elif_oz ©gmail.com»", "«mehmet490@example .org»", "E-posta: «john novak@example.org»", "E-posta: «info@aydin -ornek. example. net»", "«alex.novak*xample.com»", "«tugay@DESKTOP-4F7K2:~$» ls",
            "Telefon: «0591 555 01 47»", "«+90 592 555 01 83»", "WhatsApp «0593 5550112»", "Ara: «0(594) 555 01 99»", "«(202) 555-0147»", "«+1 (202) 555-0125»", "Tel «07700 900454»", "«+1 (202) sss-eıeı»", "Phone «059%946462»",
            "Kart: «4242 4242 4242 4242»", "«5555 5555 55ffi 4444»", "Card number «U2U2 L12L12 4242 4242»", "«4000-0566-5566-5556»",
            "IBAN: «TR33 0006 1005 1978 6457 8413 26»", "«GB29 NWBK 6016 1331 9268 19»", "Hesap no: «DE89 3794 8532 013e»", "«TR330006100519786457841326»",
            "T.C. Kimlik No: «10000000146»", "Kimlik «ıeeeeeH146»", "Kinlik «18000060146»",
            "Adres: «Örnek Mah. Deneme Sok. No: 12 Daire: 4»", "«Uydurma Cad. No: 17/3 06000 Çankaya / Ankara»", "Ship to: «1234 Example Street, Apt 5, Springfield, IL 62704»", "Teslimat adresi «Ömek Mali Deneme Sok No: 58 Daire: 26»",
            "IP adresi: «203.0.113.77:25565»", "Server «198.51.100.23»", "Server «192.@.2.57»", "«198.51.1%.224»", "«2001:db8:85a3:8d3:1319:8a2e:370:7348»", "ping «192.0.2.109»",
            "Stream key: «" + Made("live_384920175_", 30) + "»", "«" + Made("ghp_", 36) + "»", "«" + Made("sk-ant-", 41) + "»", "API key «meah-t7mg-ecxn-gonk-vqcj»", "«AKIAIOSFODNN7EXAMPLE»", "Stream key: «xvqt-tIeh-cbsh-voci-mue3»",
            "Şifre: «hunter22»", "Password «Tr0ub4dor»", "Doğrulama kodunuz: «482 913»", "«739 204» is your Example verification code",
            "«C:\\Users\\deniz\\Desktop»", "«C:XUsersXdenizXDesktop»",
            // The zeros of a font for code, as a Windows reads them that reads in English
            "Kimlik «1øøøøøøø146»", "Kimlik «leøøøeee146»", "T.C. Kimlik No: «1øøeeeø€146»", "Kimi-ik «IOOO@0001U6»", "«ø(594) 555 ø1 99»", "«€592 €55 01 83»", "Tel «øs93 555 01 12»", "Tel «+9ø 591 555 ø1 47»", "Phone «077øø 9øø919»", "Ara: «ø77øø 9øø43ø»", "Ara: «e77ee see578»", "«+1 (2ø2) 555-ø142»",
            "«198.51.1øø.92»", "«192.ø.2.158: 25565»", "«203.€.113.245:25565»", "«2ø3 .e. 113.1ø5»", "«198.51.10. .233»", "«3782 822463 leeøs»", "«4242¯4242 4242 4242»", "IBAN «DE89 37ø4 øø44 ø532 øgø ee»", "IBAN «TR33 øøø€ lees 1978 6457 8413 26»", "«DE89 3704 eeuu €532 0130 ee»", "«GBE NWBK se16 1331 9268 19»", "IBAN «a29 HK 6016 1331 9268 19»",
            "«263.3.113.186»", "«AKIAIOSFODmoEXAMPLE»", "«IBANTR33 0006 1005 1978 6457 8413 26»", "«Phone+l (202) 555-0186»", "«elif.kayæexample.com»", "«deniz35Qexamp1e.org»", "«mehmet379& example . . org»", "«can_garciaOOegmaiI . ccm»", "Hesap «info@demi r-ornek.example.net»", "«izek-rpbn-mj7x- zmyv-fxce»"
        };

        static readonly string[] Common =
        {
            "Bugün hava çok güzel, dışarı çıkalım mı?", "The quick brown fox jumps over the lazy dog", "Toplantı saat 14.30'da başlıyor", "Bölüm 12: Kayıp Şehir", "GG WP! 3-2 kazandık", "Seviye 87, 45.120/90.000 XP", "K/D/A 23/4/11", "HP 12500/12500", "Ping 23 ms, 144 FPS", "X: 1042.5 Y: 88.2",
            "Fiyat 1.250.000 altın", "1 250 000 altın", "$1,299.00", "12.499,90 TL", "3 @ 5.00", "22.12.2026 17:45", "2026-12-22 17:45:03", "[17:45:03] sunucu hazır", "00:04 / 12:30", "Tur 3/5, 01:23.456",
            "Windows 11 26300.1742", "Kadraj 2.6.0", "v1.20.4-forge-49.0.30", "Chrome 131.0.6778.205", "10.0.19041.1", "127.0.0.1:3000", "192.168.1.20", "C:\\Projeler\\Kadraj\\windows\\src\\Program.cs:123", "https://kadraj.space/blog/ekran-kaydi-boyutu", "screen_recording_2026-12-22.mp4",
            "if (a[i] == b[i]) return x;", "#FF8800", "@kadraj", "ISBN 978-605-0000-00-0", "2023 2024 2025 2026", "1920x1080@60", "Ayarlar › Kamera › Görünüm", "Settings > Camera > Appearance", "Sunucu: Avrupa Batı", "Server 2022 Datacenter",
            "Hesap ayarları", "Kart oyunu başlıyor", "Telefon 15 Pro 256 GB", "Şifre yöneticisi", "Password manager", "API Secret değerini kopyala", "Anahtar kelimeler", "Key features", "Kimlik bilgileri kaydedildi", "Posta kutusu boş", "Adres çubuğu", "No, that is fine",
            "Rødgrød med fløde på Østerbro", "SMØRREBRØD OG ØL", "Hjælp os. De kan læse mere", "Ø 12 mm", "Fiyat €1250", "€12.50 €15.00 €19.90", "Toplam 100€, 3 adet", "5.øø €", "3 @ 5.øø", "2ø26-12-22 17:45:ø3", "2@26-12-22 17:45:03", "screen_recording_2@26—12—22. mp4", "1ø.ø.19ø41.1", "127.ø.ø.1:3øøø", "192.168.1.2ø", "v1.2ø.4-forge-49.ø.3ø", "Fiyat 1.25ø.øøø altın", "ISBN 978-6ø5-øøøø-øø-ø", "Terms & Conditions", "Kaya & Oğulları",
            "Site haritası, blog ve iletişim", "Sokak lambaları yandı", "Kat kat giyin, hava soğuk", "Mesaj gönder", "3 arkadaş çevrimiçi", "Son 30 günde 1.284 indirme", "Tahmini teslim: 24-26 Aralık", "Akşam yedide buluşalım", "2.560 × 1.440", "%50 indirim, 3 gün", "Sezon 4 Bölüm 11"
        };

        static ReadLine LineOf(string text, out bool[] isPrivate)
        {
            List<ReadWord> words = new List<ReadWord>();
            List<bool> marks = new List<bool>();
            bool isIn = false;
            double x = 0;
            foreach (string piece in text.Split(' '))
            {
                bool any = isIn;
                StringBuilder b = new StringBuilder();
                foreach (char c in piece)
                {
                    if (c == '«') isIn = any = true;
                    else if (c == '»') isIn = false;
                    else b.Append(c);
                }
                words.Add(new ReadWord { Text = b.ToString(), Place = new Area(x, 0, x + 8 * b.Length, 13) });
                marks.Add(any);
                x += 8 * b.Length + 5;
            }
            isPrivate = marks.ToArray();
            return new ReadLine(words.ToArray());
        }

        static void CheckRules()
        {
            Console.WriteLine("Neyin özel sayıldığı");
            int missed = 0, needless = 0, over = 0;
            foreach (string text in Private.Concat(Common))
            {
                bool[] isPrivate;
                ReadLine line = LineOf(text, out isPrivate);
                List<PrivatePlace> found = new List<PrivatePlace>();
                PrivateText.Find(PrivateText.Straight(line), null, found);
                List<string> left = new List<string>(), more = new List<string>();
                for (int i = 0; i < line.Words.Length; i++)
                {
                    Area p = line.Words[i].Place;
                    double middle = (p.Left + p.Right) / 2;
                    bool isHidden = found.Any(f => f.Place.Left <= middle && f.Place.Right >= middle);
                    if (isPrivate[i] && !isHidden) left.Add(line.Words[i].Text);
                    if (!isPrivate[i] && isHidden) more.Add(line.Words[i].Text);
                }
                bool isCommon = !text.Contains("«");
                if (left.Count > 0) missed++;
                if (more.Count > 0) if (isCommon) needless++; else over++;
                if (left.Count > 0 || more.Count > 0) Console.WriteLine("      " + text + (left.Count > 0 ? " | açıkta: " + string.Join(" ", left) : "") + (more.Count > 0 ? " | boşuna: " + string.Join(" ", more) : "") + " | " + string.Join(", ", found.Select(f => f.Kind)));
            }
            Check(missed == 0, Say("{0} özel satırın hepsi bulundu ({1} eksik)", Private.Length, missed));
            Check(needless == 0, Say("{0} sıradan satırın hiçbiri kapanmadı ({1} fazla)", Common.Length, needless));
            Check(over == 0, Say("özel satırlarda yanındaki yazılar açık kaldı ({0} fazla)", over));

            string[] own = { "Gölgeköy", "Deniz Kaya", "Kaya" };
            Func<string, bool> hides = delegate(string text)
            {
                bool[] none;
                List<PrivatePlace> found = new List<PrivatePlace>();
                PrivateText.Find(LineOf(text, out none), own, found);
                return found.Any(f => f.Kind == PrivateKind.Own);
            };
            Check(hides("Akşam Gölgeköy meydanında") && hides("akşam göIgeköy'de") && hides("Hoş geldin Deniz Kaya!") && hides("DENİZ KAYA") && hides("Sayın Kaya, siparişiniz"), "kullanıcının kendi kelimeleri, yanlış okunsa da bulunuyor");
            Check(new[] { "1.250.000", "1.250.OOO", "12,500,000", "3.000.000.000" }.All(PrivateText.IsAmount) && !new[] { "1.250", "0.532.555", "185.125.190.36", "203.0.113", "1.250.00", "5555", "1.250.000.000.000" }.Any(PrivateText.IsAmount), "ne kadar olduğunu söyleyen sayılar tanınıyor");
            Check(PrivateText.Straight("50€ 90€162 København €5") == "50€ 900162 København €5", "üstü çizili sıfırlar yeniden sıfır oluyor, para ve Danca kalıyor");
            Check(!hides("Kayalık bölgeye gidelim") && !hides("Deniz bugün çok güzel") && !hides("Kaynak kodu açık"), "benzeyen kelimeler açık kalıyor");
            CheckPatience();
        }

        /// <summary>A page may hold lines that are made to keep the reader busy. While it reads nothing new is found, so none may take long.</summary>
        static void CheckPatience()
        {
            string[] seeds =
            {
                "a", "1", "A", "aA1", "1 ", "a ", "a1 ", "12 ", "a.", "1.", "1,", "a@", "@", "x@y.", "a-", "1-", "- ", ": ", "1:", "::", "a:", "4242 ", "4242-", "TR33 ", "AB12 ", "sk-", "sk-ant-", "live_", "C:\\Users\\", "\\", "/", "mah ", "mah. no: 1 ", "no 1 ",
                "sok. ", "tel ", "tel: ", "kimlik no ", "şifre ", "password is ", "(202) ", "(", "+90 ", "+", "IL 62704 ", "Ankara ", "06000 ", "e posta ", "www.", "1a1b", "aB", "_", "a_", "192.0.2.", "2001:db8:", "9%", "|", "l|", "key key ", "numarası ", "Aa ", "A1-", "iban: ", "x x@"
            };
            // The first time they are only made ready.
            for (int i = 0; i < 2; i++) foreach (string text in Private.Concat(Common)) { bool[] none; PrivateText.Find(LineOf(text, out none), null, new List<PrivatePlace>()); }
            double longest = 0;
            string worst = "";
            int count = 0;
            Stopwatch all = Stopwatch.StartNew();
            foreach (string start in new[] { "", "mail ", "kimlik no ", "password ", "ip ", "adres " })
            foreach (string seed in seeds)
                foreach (string end in start.Length == 0 ? new[] { "", "!", " a@b", " 1" } : new[] { "!" })
                {
                    count++;
                    StringBuilder b = new StringBuilder(start);
                    while (b.Length < (count % 16 == 0 ? 3000 : 500)) b.Append(seed);
                    b.Append(end);
                    bool[] none;
                    ReadLine line = LineOf(b.ToString(), out none);
                    Stopwatch one = Stopwatch.StartNew();
                    PrivateText.Find(line, new[] { "Gölgeköy" }, new List<PrivatePlace>());
                    if (one.Elapsed.TotalMilliseconds <= longest) continue;
                    longest = one.Elapsed.TotalMilliseconds;
                    worst = start + seed + "…" + end;
                }
            Check(longest < 400, Say("{0} uzun ve kötü niyetli satır {1:0} ms sürdü, en uzunu {2:0} ms ({3})", count, all.Elapsed.TotalMilliseconds, longest, worst));
            // Something private is found wherever it stands in a long line, also where two pieces of it meet.
            int missed = 0, tried = 0;
            for (int before = 200; before < 420; before += 7)
                foreach (string what in new[] { "deniz.kaya@example.com", "0591 555 01 47", "5555 5555 5555 4444", "TR33 0006 1005 1978 6457 8413 26" })
                {
                    StringBuilder b = new StringBuilder();
                    while (b.Length < before) b.Append("güzel gün ");
                    b.Length = before;
                    b.Append(" «" + what + "» ");
                    for (int i = 0; i < 60; i++) b.Append("oyun var ");
                    bool[] isPrivate;
                    ReadLine line = LineOf(b.ToString().TrimEnd(), out isPrivate);
                    List<PrivatePlace> found = new List<PrivatePlace>();
                    PrivateText.Find(line, null, found);
                    tried++;
                    for (int i = 0; i < line.Words.Length; i++)
                    {
                        Area p = line.Words[i].Place;
                        double middle = (p.Left + p.Right) / 2;
                        if (!isPrivate[i] || found.Any(f => f.Place.Left <= middle && f.Place.Right >= middle)) continue;
                        if (missed++ < 4) Console.WriteLine("      " + before + ". harfte " + what + ": açıkta: " + line.Words[i].Text);
                        break;
                    }
                }
            Check(missed == 0, Say("uzun bir satırın neresinde olursa olsun bulunuyor ({0} denemede {1} eksik)", tried, missed));
            // Lines that nobody would write: whatever is read, a rule must not fail.
            Random random = new Random(3);
            const string signs = "  aAıİ0159.,:;-–—_/\\@%|()[]{}+*#\"'“”•·=?!$€øØæ¯₺©®\u00a0\u200b\ud83d\udc4d";
            string[] pieces = { "mail", "tel", "no", "TR33", "sk-", "live_", "C:\\Users\\", "kimlik", "192.", "5555", "mah.", "sok", "password", "0591", "@gmail", ".com" };
            for (int i = 0; i < 20000; i++)
            {
                StringBuilder b = new StringBuilder();
                for (int n = random.Next(1, 40); n > 0; n--) b.Append(random.Next(4) == 0 ? pieces[random.Next(pieces.Length)] : signs[random.Next(signs.Length)].ToString());
                bool[] none;
                PrivateText.Find(LineOf(b.ToString(), out none), i % 2 == 0 ? new[] { "Deniz", "", " ", "a", "@.,", "çok uzun bir söz öbeği" } : null, new List<PrivatePlace>());
                string s = b.ToString();
                PrivateText.KindBehind(s);
                PrivateText.GoesOn(s);
                PrivateText.IsRest(s);
                PrivateText.IsTime(s);
                PrivateText.IsLikeNumber(s);
                PrivateText.IsAmount(s);
                if (PrivateText.Straight(s).Length != s.Length) problems++;
            }
            Check(PrivateText.Mistakes == 0, Say("20000 rastgele satırın hiçbirinde kurallar hata vermedi ({0})", PrivateText.Mistakes));
        }

        /// <summary>From a picture to the places: what can be read, what cannot, and pages in a script that nobody here has learned.</summary>
        static void CheckReading()
        {
            Console.WriteLine("Resimden okumak");
            PrivatePlaces finder = PrivatePlaces.Create();
            if (finder == null)
            {
                Console.WriteLine("  bu Windows'ta yazı tanıma yok, bu bölüm denenemedi");
                return;
            }
            string[] lines =
            {
                "Bugün hava çok güzel|", "E-posta:|deniz.kaya@example.com", "Settings and appearance|", "Telefon:|0591 555 01 47", "Yeni harita yarın açılıyor|", "Kart:|5555 5555 5555 4444", "Ses ayarları kaydedildi|", "IP adresi:|203.0.113.77:25565", "Sezon finali cumartesi|",
                "Stream key:|" + Made("live_384920175_", 30), "Akşam yedide buluşalım|"
            };
            foreach (double scale in new[] { 1, 1.5, 2 })
            {
                List<Area> places;
                byte[] page = Paint(lines, "Segoe UI", 15 * scale, (int)(900 * scale), (int)(420 * scale), scale, out places);
                finder.Letters = scale;
                List<PrivatePlace> found = finder.Find(page, (int)(900 * scale), (int)(420 * scale));
                List<string> open = new List<string>(), closed = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] both = lines[i].Split('|');
                    if (both[1].Length > 0 && Covered(places[2 * i + 1], found) < 0.9) open.Add(both[1]);
                    if (both[1].Length == 0 && Covered(places[2 * i], found) > 0.1) closed.Add(both[0]);
                }
                Check(open.Count == 0 && closed.Count == 0, Say("%{0:0} büyüklükte beş özel yazı kapandı, altı sıradan satır açık{1}{2}", scale * 100, open.Count > 0 ? "; açıkta: " + string.Join(", ", open) : "", closed.Count > 0 ? "; boşuna: " + string.Join(", ", closed) : ""));
            }
            // A game that needs all of the processor
            List<Area> of;
            byte[] calm = Paint(lines, "Segoe UI", 15, 900, 420, 1, out of);
            finder.Letters = 1;
            int usual = finder.Find(calm, 900, 420).Count;
            finder.Own = new Interrupted { "olmayan bir kelime" };
            Stopwatch clock = Stopwatch.StartNew();
            int busy = finder.Find(calm, 900, 420).Count;
            finder.Own = null;
            Check(busy == usual && clock.ElapsedMilliseconds > 1100, Say("bilgisayar meşgulken de yalnızca özel yerler kapanıyor: {0} yerine {1}, {2} ms", usual, busy, clock.ElapsedMilliseconds));
            // A key in letters that are drawn so that no machine reads them, but everybody else does
            List<Area> at;
            byte[] script = Paint(new[] { "Şifre|gizli kelime burada", "Bugün hava çok güzel|" }, "Segoe Script", 17, 900, 100, 1, out at);
            finder.Letters = 1;
            List<PrivatePlace> hidden = finder.Find(script, 900, 100);
            Console.WriteLine(Say("    el yazısı gibi bir yazıda {0} yer kapandı, {1} satır okunamadı", hidden.Count, finder.Unread.Count));
            // Whole pages must not vanish because this Windows has not learned to read them.
            string[] foreign = { "こんにちは、元気ですか|", "今日は新しいマップで遊びます|", "設定を保存しました|", "明日の夜八時に始めます|", "友達が三人オンラインです|", "素晴らしい試合でした|", "メール:|deniz.kaya@example.com" };
            List<Area> at2;
            byte[] other = Paint(foreign, "Yu Gothic UI", 17, 900, 280, 1, out at);
            hidden = finder.Find(other, 900, 280);
            int covered = Enumerable.Range(0, 6).Count(i => Covered(at[2 * i], hidden) > 0.3);
            // Runs of strokes that are no letters: each is worth a second look, and there is no room for all of them in it.
            const int wide = 1200, high = 6000;
            byte[] many = new byte[wide * high], mail = Paint(new[] { foreign[6] }, "Yu Gothic UI", 17, wide, 60, 1, out at2);
            for (int i = 0; i < many.Length; i++) many[i] = 255;
            Random random = new Random(5);
            for (int y = 80; y + 40 < high; y += 40)
                for (int column = 0; column < 3; column++)
                    for (int x = 40 + column * 390, end = x + 240; x < end; x += 4)
                        for (int k = random.Next(0, 5), last = random.Next(11, 16); k < last; k++) many[(y + k) * wide + x] = many[(y + k) * wide + x + 1] = 0;
            Buffer.BlockCopy(mail, 0, many, 0, mail.Length);
            List<PrivatePlace> among = finder.Find(many, wide, high);
            Check(finder.Unread.Count > 300 && Covered(at2[1], among) >= 0.9, Say("okunamayan yüzlerce satır arasında da adres kapanıyor, bir şey çökmüyor ({0} yer okunamadı)", finder.Unread.Count));
            Check(covered <= 1 && Covered(at[13], hidden) >= 0.9, Say("Japonca bir sayfada altı satırdan {0} tanesi kapandı, posta adresinin %{1:0} kadarı", covered, 100 * Covered(at[13], hidden)));
        }

        /// <summary>Whoever goes through this list has to wait each time, as if other programs had their turn.</summary>
        sealed class Interrupted : List<string>, IEnumerable<string>
        {
            IEnumerator<string> IEnumerable<string>.GetEnumerator()
            {
                Thread.Sleep(180);
                return GetEnumerator();
            }
        }

        static double Covered(Area place, List<PrivatePlace> found)
        {
            double middle = (place.Top + place.Bottom) / 2, covered = 0, at = place.Left;
            foreach (Area f in found.Select(f => f.Place).Where(f => f.Top < middle && f.Bottom > middle && f.Right > place.Left && f.Left < place.Right).OrderBy(f => f.Left))
            {
                double end = Math.Min(place.Right, f.Right);
                if (end <= at) continue;
                covered += end - Math.Max(at, f.Left);
                at = end;
            }
            return covered / place.Width;
        }

        /// <summary>Lines of text, dark on white, as brightness; two places for each line: before and behind the "|".</summary>
        static byte[] Paint(string[] lines, string font, double size, int width, int height, double scale, out List<Area> places)
        {
            byte[] light = new byte[width * height];
            List<Area> all = new List<Area>();
            Thread painter = new Thread(delegate()
            {
                DrawingVisual visual = new DrawingVisual();
                using (DrawingContext d = visual.RenderOpen())
                {
                    d.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                    for (int i = 0; i < lines.Length; i++)
                    {
                        double x = 24 * scale;
                        foreach (string s in lines[i].Split('|'))
                        {
                            FormattedText t = new FormattedText(s.Length == 0 ? " " : s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, Brushes.Black, null, TextFormattingMode.Display, 1);
                            double y = 12 * scale + i * 36 * scale;
                            d.DrawText(t, new Point(x, y));
                            all.Add(new Area(x, y, x + t.Width, y + t.Height));
                            x += t.WidthIncludingTrailingWhitespace + 7 * scale;
                        }
                    }
                }
                RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                byte[] pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                for (int i = 0; i < light.Length; i++) light[i] = (byte)((pixels[i * 4] * 29 + pixels[i * 4 + 1] * 150 + pixels[i * 4 + 2] * 77) >> 8);
            });
            painter.SetApartmentState(ApartmentState.STA);
            painter.Start();
            painter.Join();
            places = all;
            return light;
        }
    }
}
