using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Kadraj.App;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>What about a text is nobody's business.</summary>
    enum PrivateKind
    {
        Mail, Phone, Card, Account, Address, Internet, Key, Code, Identity,
        /// <summary>One of the words that the user never wants to be seen</summary>
        Own,
        /// <summary>It looks like text, but could not be read: nobody knows what it says.</summary>
        Unread
    }

    /// <summary>Something private, and where it stands: pixels of the picture that was read.</summary>
    struct PrivatePlace
    {
        public Area Place;
        public PrivateKind Kind;
    }

    /// <summary>
    /// Tells mail addresses, telephone numbers, cards, bank accounts, keys and the like from everything else that stands on a
    /// screen. Letters that look alike are often mixed up when a screen is read (0 and O, 1 and l and I), single ones are lost,
    /// and spaces appear in the middle of a word: the rules allow for that, and hide rather one thing too many. Any thread.
    /// </summary>
    static class PrivateText
    {
        /// <summary>What reads like a digit</summary>
        const string D = "[0-9OoQDöÖlIiıİ|SsşŞBZzGgeEa]";
        /// <summary>The same between points, where a zero is read as an @ and two of them as a %</summary>
        const string N = "[0-9OoQDöÖlIiıİ|SsşŞBZzGgeEa@%]";
        /// <summary>How the names of places end in the net</summary>
        const string Ending = "(com|net|org|edu|gov|info|io|co|tr|de|uk|fr|ru|me|dev|gg|tv)";
        const RegexOptions Plain = RegexOptions.CultureInvariant | RegexOptions.Compiled, Any = Plain | RegexOptions.IgnoreCase;

        /// <summary>
        /// No line of a real page keeps a rule busy for so long. One that is made for that is hidden as a whole: whoever
        /// writes a page must not be able to stop the reading.
        /// </summary>
        static Regex Rule(string pattern, RegexOptions options)
        {
            Regex rule = new Regex(pattern, options, TimeSpan.FromMilliseconds(100));
            rules.Add(rule);
            return rule;
        }

        // Before the first rule: they are made in the order in which they stand here.
        static readonly List<Regex> rules = new List<Regex>();
        static bool areReady;

        /// <summary>
        /// .NET translates a rule when it is used for the first time. For all of them that takes some tenths of a second, on a
        /// busy computer much longer, and must not count as the work on a line.
        /// </summary>
        public static void Prepare()
        {
            lock (rules)
            {
                if (areReady) return;
                foreach (Regex rule in rules)
                    for (int i = 0; i < 3; i++)
                        try
                        {
                            rule.Match("Ada: a@b.co, www.b.co/a_b-1 tel. +90 (5) 1.2.3.4 TR3 kart 4 No:1/2 sk. 12.01 a1:b2 $1 #a eyJ sk-1 ");
                            break;
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            // Now it is ready.
                        }
                areReady = true;
            }
        }

        /// <summary>Longer lines are looked at in pieces of so many letters. Something private may lie across a cut: they overlap by so many.</summary>
        const int Longest = 320, Overlap = 90;

        /// <summary>Somebody, the sign, a place with an ending. The sign is read as many things.</summary>
        static readonly Regex mail = Rule(@"[\p{L}\p{Nd}._+\-–—]{1,64} ?(@|©|®|\(a\)|\(at\)|â\)|\[at\]) ?[\p{L}\p{Nd}\-–—]{1,63}(?: ?[\-–—] ?[\p{L}\p{Nd}]{1,30}){0,2}( ?[.,·•] ?[\p{L}\p{Nd}\-–—]{2,63}){1,4}", Any);
        /// <summary>The rest of it was not read; or it is somebody at a computer.</summary>
        static readonly Regex mailBegin = Rule(@"(?<![\p{L}\p{Nd}/@])[\p{L}\p{Nd}._+\-]{2,64}@[\p{L}][\p{L}\p{Nd}\-]{2,}", Any);
        /// <summary>One of the places where most people have their mail</summary>
        static readonly Regex mailHouse = Rule(@"@(gma[il]|hotm|outl|yaho|iclo|yand|proto|myne)", Any);
        /// <summary>The same with a sign that was not read as one, before one of the places where most people have their mail. Compared in the form that Alike gives.</summary>
        static readonly Regex mailPlace = Rule(@"[^ ]{2}(gma ?i ?i|hotma ?i ?i|outiook|yahoo|icioud|yandex|proton|protonmaii|mynet|windowsiive|iive|msn|gmx|aoi)[.,·•\- ]{0,3}(c[oce]m|net|org|de|ru|me|fr|co|tr|ch)( ?[.,·•] ?(tr|uk|br|ar|mx))?(?![a-z])", Any);

        /// <summary>The point was lost.</summary>
        static readonly Regex mailWithoutPoint = Rule(@"[\p{L}\p{Nd}._+\-–—]{2,64}(@|©|®) ?[\p{L}\p{Nd}\-–—]{3,60}(com|net|org|edu|gov|tr|de|uk|fr|ru|io|gg|tv)(?![\p{L}\p{Nd}])", Any);
        /// <summary>Its sign was not read at all, but it says what it is.</summary>
        static readonly Regex mailLabel = Rule(@"\b(e ?[\-–—]? ?posta|e ?[\-–—]? ?mail|mail|kimden|kime|from|giriş yapan|signed in as|logged in as)\b( adresi| address)? *[:=]? *(?<what>[^ ]*( [^ ]+)? ?[.,·•] ?([^ .,·•]{2,}( ?[.,·•] ?[^ .,·•]{2,}){0,2} ?[.,·•]? ?)?" + Ending + @")(?![\p{L}\p{Nd}])", Any);
        /// <summary>The sign was read as another one that has no place in the middle of a word.</summary>
        static readonly Regex mailStar = Rule(@"(?<![\p{L}\p{Nd}/])[\p{L}\p{Nd}._+\-]{2,40}([*§#$%]|& ?)[\p{L}\p{Nd}\-]{2,40}( ?[.,·•] ?[\p{L}\p{Nd}\-]{2,40}){0,3}( ?[.,·•]){1,2} ?" + Ending + @"(?![\p{L}\p{Nd}])", Any);
        /// <summary>The same with a letter that nobody writes there: only without any space, for æ is one of the Danish.</summary>
        static readonly Regex mailLetter = Rule(@"(?<![\p{L}\p{Nd}/.@])(?!www[.,])[\p{L}\p{Nd}._+\-]{2,40}(æ|(?<=[a-z0-9])Q)[a-z0-9\-]{3,40}([.,][a-z0-9\-]{2,40}){0,2}[.,]" + Ending + @"(?![\p{L}\p{Nd}])", Plain);
        /// <summary>The rest of a place that was read as two words</summary>
        static readonly Regex mailRest = Rule(@"^[\p{L}\p{Nd}\-–—]{1,40}([.,][\p{L}\p{Nd}\-–—]{1,40}){0,3}[.,]" + Ending + @"[.,;)]?$", Any);
        /// <summary>The pieces that a number may be written in</summary>
        static readonly Regex piece = Rule(@"[^ :;=,“”""']+", Plain);
        static readonly Regex date = Rule(@"^\d{1,2}[.\-/ ]\d{1,2}[.\-/ ](19|20)\d\d|^(19|20)\d\d[.\-/ ]\d{1,2}[.\-/ ]\d{1,2}", Plain);
        /// <summary>The country and two digits, and then pieces of up to four signs</summary>
        static readonly Regex account = Rule(@"(?:(?<![\p{L}\p{Nd}])|(?<=[I1l]BAN))[A-Z][A-Za-z] ?[\-–—]? ?" + D + @"{2}(?:[ .·]{0,3}[\p{L}\p{Nd}|%]{1,5}){3,9}(?![\p{L}\p{Nd}])", Plain);
        /// <summary>So many digits in a row are never harmless, whatever stands around them.</summary>
        static readonly Regex longNumber = Rule(@"\d{14,}", Plain);
        static readonly Regex internet = Rule(@"(?<![\p{L}\p{Nd}.])(" + N + @"{1,3}) ?[.,·•\-] ?(" + N + @"{1,3}) ?[.,·•\-](?: ?[.,·•])? ?(" + N + @"{1,3}) ?[.,·•\-](?: ?[.,·•])? ?(" + N + @"{1,3})(?:(?: " + D + @"{1,2})? ?[:•] ?" + D + @"{2,5})?(?![\p{L}\p{Nd}])", Plain);
        /// <summary>The number of the port is glued to it; and the one that most servers of a game have, whatever is left of the rest.</summary>
        static readonly Regex internetGlued = Rule(@"(?<![\p{L}\p{Nd}.])(1[1-9]|[2-9]\d|1\d\d|2[0-5]\d)([.,·•]\d{1,3}){2}[.,·•]\d{5,8}(?![\p{L}\p{Nd}.])|(?<![\p{L}\p{Nd}.])\d[\d.,·•\-]{5,15} ?[:\-–] ?25565(?!\d)|" +
            // One of its points was lost.
            @"(?<![\p{L}\p{Nd}.])(\d{4,6}[.,](3[2-9]|[4-9]\d|\d{3})[.,]\d{1,3}|(1[1-9]|[2-9]\d|\d{3})[.,]\d{4}[.,]\d{1,3})(?![\p{L}\p{Nd}.])", Plain);
        /// <summary>A British one: two letters and two digits, the four letters of the bank, and the digits. The second was read as anything.</summary>
        static readonly Regex accountBroken = Rule(@"(?<![\p{L}\p{Nd}])[A-Z]{2}[^ ]{0,3} [A-Z]{4} " + D + "{4} " + D + "{4} " + D + "{4} " + D + @"{2}(?![\p{L}\p{Nd}])", Plain);
        static readonly Regex cardBroken = Rule(@"(?<![\p{L}\p{Nd}])(\d{4}[ \-–—]\d{4}[ \-–—][^ \-–—]{3,6}[ \-–—]\d{4}|\d{4}[ \-–—][^ \-–—]{3,6}[ \-–—]\d{4}[ \-–—]\d{4}|(?=[^ ]*[\d|])[^ \-–—:]{3,6}[ \-–—]\d{4}[ \-–—]\d{4}[ \-–—]\d{4})(?![\p{L}\p{Nd}])", Plain);
        static readonly Regex phoneBroken = Rule(@"\+ ?\d{1,3} ?\(\d{2,4}\) ?[^ ]{2,9}( [^ ]{2,6})?", Plain);
        static readonly Regex years = Rule(@"^((19|20)\d\d[^\d]*)+$", Plain), noughts = Rule(@"([eoOD0])\1{3,}", Plain);
        /// <summary>The points are small and get lost, but then it says what it is, or the number of a port stands behind it.</summary>
        static readonly Regex internetLabel = Rule(@"\b(ip|ipv4|ping|server|sunucu|host)(?!\p{L})( (adres|address)[^ ]?)? *[:=]? *(?<what>[\p{L}\p{Nd}|.,·•\-:]{7,24})(?![\p{L}\p{Nd}])", Any);
        static readonly Regex internetPort = Rule(@"(?<![\p{L}\p{Nd}.])(" + D + @"{1,3} ?[.,·•] ?){2,3}" + D + @"{1,6} ?: ?\d{4,5}(?![\p{L}\p{Nd}])", Plain);
        static readonly Regex internetNew = Rule(@"(?<![\p{L}\p{Nd}:])([0-9a-fA-F]{1,4}:){4,7}[0-9a-fA-F]{1,4}(?![\p{L}\p{Nd}])|[0-9a-fA-F]{1,4}(:[0-9a-fA-F]{1,4}){1,5}::([0-9a-fA-F]{1,4}(:[0-9a-fA-F]{1,4})*)?", Plain);
        static readonly Regex token = Rule(@"[^ ]{16,}", Plain);
        /// <summary>Only capitals, and digits in the middle of them</summary>
        static readonly Regex capitals = Rule(@"(?<![\p{L}\p{Nd}])(?=[A-Z0-9]*[A-Z][0-9]+[A-Z])[A-Z0-9]{16,}(?![\p{L}\p{Nd}])", Plain);
        static readonly Regex knownKey = Rule(@"(?<![\p{L}\p{Nd}])(live[_\-–— ]\d{5}|[s5] ?[kK] ?[\-–—_] ?(ant|proj|live|test|us|eu)(?= ?[\-–—_]| [^ ]{12,})|[s5][kK] (ant|proj|live|test|us|eu)(?= ?[\-–—_]| [^ ]{12,})|[gG]h[porsu][_\- ]|github[_ ]pat|xox[abpr][\-–—]|A[KXH][Il1]A[A-Za-z0-9 ]{10}|A[Il1]za[\w\-]|ey[Jj][\w\-]{8}|rtmps?://)", Plain);
        /// <summary>Groups of the same length, as in the keys of YouTube, of games and of licences</summary>
        static readonly Regex groups = Rule(@"(?<![\p{L}\p{Nd}])([\p{L}\p{Nd}]{4,5}) ?[\-–—] ?([\p{L}\p{Nd}]{4,5}) ?[\-–—] ?([\p{L}\p{Nd}]{4,5})(?: ?[\-–—] ?([\p{L}\p{Nd}]{4,5})){0,4}(?![\p{L}\p{Nd}])", Plain);

        /// <summary>Five groups of four: the key of a stream on YouTube, even if there is hardly a digit in it</summary>
        static bool IsStreamKey(Match m)
        {
            return m.Groups[4].Captures.Count >= 2 && m.Value.Any(char.IsLetter) && m.Value.Any(char.IsDigit) && Enumerable.Range(1, 4).All(i => m.Groups[i].Captures.Cast<System.Text.RegularExpressions.Capture>().All(c => c.Length == 4));
        }

        static readonly Regex denseGroups = Rule(@"[\p{L}\p{Nd}""']{3,6}([\-–—][\p{L}\p{Nd}""']{3,6}){3,6}", Plain);

        static readonly Regex secretLabel = Rule(@"\b(şifre(n|niz|si)?|parola(n|nız|sı)?|password|passwd|pin( kodu| code)?|cvv2?|cvc2?|doğrulama kodu(n|nuz)?|onay kodu(n|nuz)?|güvenlik kodu(n|nuz)?|tek kullanımlık (şifre|kod)(n|niz)?|verification code|security code|one-time code|login code|2fa( kodu| code)?|otp|recovery (key|code)|secret( key)?|private key|seed phrase)\b[”""']? *(?<sign>is|:|=|-|–|—)* *(?<what>[^ ]+)", Any);
        static readonly Regex codeBefore = Rule(@"(?<![\p{L}\p{Nd}])(?<what>\d{3}[ \-]?\d{3})(?![\p{L}\p{Nd}]).{0,40}\b(kod|kodu|kodun|kodunuz|code)\b|\b(kod|kodu|kodun|kodunuz|code)\b.{0,24}?(?<![\p{L}\p{Nd}])(?<what>\d{3}[ \-]?\d{3})(?![\p{L}\p{Nd}])", Any);
        static readonly Regex phoneLabel = Rule(@"\b(tel|telefon(u|um|unuz)?|gsm|cep|phone|mobile|cell|whats ?app|faks|fax|call)\b|\b(ara|arayın):", Any);
        static readonly Regex identityLabel = Rule(@"\b(kimlik( no| numarası)?|tckn|t\.? ?c\.?( kimlik)?|pasaport|passport|ssn|social security|vergi no|national id)\b", Any);

        /// <summary>Nearly all of it was read as letters, but it says what it is.</summary>
        static readonly Regex identityValue = Rule(@"\b(kimlik|tckn|pasaport|passport|ssn)(?!\p{L})( (no|numarası|number))?[ .:=#]*(?<what>[0-9OoQDlIiıİ|SsBZzGgeEa%]{8,12})(?![\p{L}\p{Nd}])", Any);
        static readonly Regex cardValue = Rule(@"\b(kart|card|visa|mastercard|troy)(?!\p{L})( (no|numarası|number|num))?[ .:=#]*(?<what>\d{4}([ \-]+\d{2,6})*)(?![\p{L}\p{Nd}])", Any);

        /// <summary>Two different ones of these and a number are an address.</summary>
        static readonly Regex street = Rule(@"(?<![\p{L}\p{Nd}])(mah(\.|allesi)?|mh\.?|sok(\.|ak|ağı)?|sk\.?|cad(\.|de|desi)?|cd\.?|bul(\.|varı)|blv\.|apt(\.|ı)?|apartman[ıi]?|daire|site(si)?|blok|kat|no|d)(?=[ :.,\-–—]|\d|$)", Any);
        /// <summary>The house and the door in it; and five digits before a town</summary>
        static readonly Regex houseNumber = Rule(@"(?<!\p{L})no ?[:.]? ?\d{1,4}\b.{0,16}?(?<!\p{L})(daire|d|kat|k|iç kapı( no)?) ?[:.]? ?\d{1,3}\b", Any), postCode = Rule(@"(?<![\d.,])[0-8]\d{4}(?![\d.,])", Plain);
        static readonly Regex addressLabel = Rule(@"(?<!\p{L})(adres(i|im|iniz)?|address|ship to|deliver to)(?!\p{L})", Any);
        /// <summary>Their point is lost: that alone does not say much.</summary>
        static readonly HashSet<string> bare = new HashSet<string> { "mah", "mh", "sok", "sk", "cad", "cd" };
        /// <summary>A line that ends like this goes on behind the next gap: with the number of the house.</summary>
        static readonly Regex streetEnd = Rule(@"\p{L} ?,$|(?<![\p{L}\p{Nd}])(mah(\.|allesi)|mh\.|sok(\.|ak|ağı)|sk\.|cad(\.|de|desi)|cd\.|bul(\.|varı)|blv\.|apt\.?|no|daire|kat|street|st\.?|avenue|ave\.?|road|rd\.?|apt) ?:?$", Any);

        public static bool GoesOn(string text)
        {
            return streetEnd.IsMatch(End(text));
        }

        /// <summary>Only what stands last says what comes next.</summary>
        static string End(string text)
        {
            return text.Substring(Math.Max(0, text.Length - 80));
        }

        static readonly Regex streetEnglish = Rule(@"(?<![\p{L}\p{Nd}])\d{1,5}[A-Za-z]? ([\p{L}.']+ ){1,4}(street|st|avenue|ave|road|rd|lane|ln|drive|dr|boulevard|blvd|court|ct|square|terrace)\b", Any);
        /// <summary>A town, its state and its five digits; and what stands before it from the first number on</summary>
        static readonly Regex state = Rule(@"(\d[^:]{0,60}?)?[\p{L}.]{3,}, ?[A-Zİ][A-Zİ] \d{5}(-\d{4})?(?![\p{L}\p{Nd}])", Plain);
        /// <summary>With one of these a single street and a number are enough.</summary>
        static readonly Regex province = Rule(@"(?<![\p{L}\p{Nd}])(Adana|Adıyaman|Afyon(karahisar)?|Ağrı|Aksaray|Amasya|Ankara|Antalya|Ardahan|Artvin|Aydın|Balıkesir|Bartın|Batman|Bayburt|Bilecik|Bingöl|Bitlis|Bolu|Burdur|Bursa|Çanakkale|Çankırı|Çorum|Denizli|Diyarbakır|Düzce|Edirne|Elazığ|Erzincan|Erzurum|Eskişehir|Gaziantep|Giresun|Gümüşhane|Hakkari|Hatay|Iğdır|Isparta|İstanbul|Istanbul|İzmir|Izmir|Kahramanmaraş|Karabük|Karaman|Kars|Kastamonu|Kayseri|Kırıkkale|Kırklareli|Kırşehir|Kilis|Kocaeli|Konya|Kütahya|Malatya|Manisa|Mardin|Mersin|Muğla|Muş|Nevşehir|Niğde|Ordu|Osmaniye|Rize|Sakarya|Samsun|Siirt|Sinop|Sivas|Şanlıurfa|Şırnak|Tekirdağ|Tokat|Trabzon|Tunceli|Uşak|Van|Yalova|Yozgat|Zonguldak)(?!\p{L})", Plain);
        static readonly HashSet<string> weak = new HashSet<string> { "no", "d", "kat", "site", "blok", "daire" };

        /// <summary>The name of an account of Windows in the names of folders, often that of its owner</summary>
        static readonly Regex home = Rule(@"(Users|Kullanıcılar|/home) ?[\\/|] ?(?<what>[^\\/|:*?""<> ]{2,})|(?<![\p{L}\p{Nd}])C ?: ?[\\/|XNV1lI]? ?(Users|Kullanıcılar) ?[\\/|XNV1lI] ?(?<what>[^\\/|:*?""<> ]{2,})", Any);

        /// <summary>What stands behind such words is private, even if nobody can read it.</summary>
        static readonly Regex label = Rule(@"(?<![\p{L}\p{Nd}])(" +
            @"(?<mail>(e ?[\-–—]? ?posta|e ?[\-–—]? ?mail|mail|kimden|kime|from|giriş yapan|signed in as|logged in as)( adresi| adresim| address)?)|" +
            @"(?<key>([\p{L}]+ )?(key|anahtar[ıi]?m?|token|secret|şifre(m|n|si)?|parola(m|n|sı)?|password|passwd|pin|cvv|cvc)( kodu| code)?)|" +
            @"(?<phone>(tel|telefon(u|um)?( no| numarası)?|gsm|cep|phone( number)?|mobile|whats ?app))|" +
            @"(?<identity>(kimlik|t\.? ?c\.? kimlik|tckn|pasaport|passport|ssn|vergi)( no| numarası| number)?)|" +
            @"(?<account>(iban|hesap|account)( no| numarası| number)?)|(?<card>(kart|card)( no| numarası| number)?)|" +
            @"(?<net>(ip|ipv4|server|sunucu|host)( adresi| address| ip)?)|(?<home>(adres|adresi|adresim|address|ship to))" +
            @")[ .]*[:=\-–—]?[ .]*$", Any);

        /// <summary>What stands behind these words in the same line, if they say so; otherwise null</summary>
        public static PrivateKind? KindBehind(string before)
        {
            Match m = label.Match(End(before));
            if (!m.Success) return null;
            if (m.Groups["mail"].Success) return PrivateKind.Mail;
            if (m.Groups["key"].Success) return PrivateKind.Key;
            if (m.Groups["phone"].Success) return PrivateKind.Phone;
            if (m.Groups["identity"].Success) return PrivateKind.Identity;
            if (m.Groups["account"].Success) return PrivateKind.Account;
            if (m.Groups["card"].Success) return PrivateKind.Card;
            return m.Groups["net"].Success ? PrivateKind.Internet : PrivateKind.Address;
        }

        /// <summary>What a zero with a stroke through it is read as where Windows reads in English; and a dash that hangs too high</summary>
        static readonly char[] strange = { 'ø', 'Ø', '€', '¯' };
        /// <summary>€592 €55 01 83: no price, but a number that begins with a zero. These two never look at more than a few letters: they need no limit.</summary>
        static readonly Regex phoneZero = new Regex(@"(?<![^ :(])€(?=\(?[2-5]\d{2}\)? ?[\d€]{3} ?[\d€]{2} ?[\d€]{2}(?![\p{L}\p{Nd}.,€]))", Plain);
        /// <summary>2@26-12-22</summary>
        static readonly Regex yearZero = new Regex(@"(?<=(?<![\p{L}\p{Nd}])2)[eEoO@](?=\d\d ?[\-–—.] ?\d\d ?[\-–—.] ?\d\d)", Plain);

        /// <summary>
        /// Fonts for code have a stroke through their zeros, and where Windows reads in English, it takes them for letters of the
        /// Danish and for euros. With zeros in their place again, and as long as before.
        /// </summary>
        public static string Straight(string text)
        {
            return yearZero.Replace(text.IndexOfAny(strange) < 0 ? text : WithZeros(text), "0");
        }

        static string WithZeros(string text)
        {
            char[] c = text.Replace('¯', '-').ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i] != 'ø' && c[i] != 'Ø') continue;
                int from = i, to = i;
                while (from > 0 && c[from - 1] != ' ') from--;
                while (to + 1 < c.Length && c[to + 1] != ' ') to++;
                // Beside other letters it is one: København. But no word is as long as a key.
                if (to - from + 1 >= 16 || !IsLetter(c, i - 1) && !IsLetter(c, i + 1)) c[i] = '0';
            }
            string s = new string(c);
            if (s.IndexOf('€') >= 0)
            {
                s = phoneZero.Replace(s, "0");
                c = s.ToCharArray();
                for (int i = 0; i < c.Length; i++)
                {
                    if (c[i] != '€') continue;
                    char before = i > 0 ? c[i - 1] : ' ', next = i + 1 < c.Length ? c[i + 1] : ' ';
                    // 90€162, 203.€.113.5. What stands behind a number is what it costs: 50€, 50 €
                    bool isIn = (char.IsDigit(before) || before == '.' && i > 1 && char.IsDigit(c[i - 2])) && (char.IsDigit(next) || next == '€' || next == '.' && i + 2 < c.Length && char.IsDigit(c[i + 2]));
                    // øøø€: whoever writes zeros like that has read this one like that as well.
                    bool isLast = !char.IsLetterOrDigit(next) && i > 0 && text[i - 1] == 'ø';
                    if (isIn || isLast || before == ' ' && IsPiece(s, c, i)) c[i] = '0';
                }
                s = new string(c);
            }
            return s;
        }

        /// <summary>A letter that does not look like a digit</summary>
        static bool IsLetter(char[] c, int i)
        {
            return i >= 0 && i < c.Length && char.IsLetter(c[i]) && c[i] != 'ø' && c[i] != 'Ø' && D.IndexOf(c[i]) < 0;
        }

        /// <summary>Whether a euro at the beginning of a word is a digit: there are nothing but digits behind it, and another number right before it that is no price.</summary>
        static bool IsPiece(string text, char[] c, int at)
        {
            int end = at + 1;
            while (end < c.Length && (char.IsDigit(c[end]) || c[end] == '€')) end++;
            if (end == at + 1 || end - at > 4 || end < c.Length && c[end] != ' ') return false;
            int stop = at - 1;
            for (int n = 0; n < 2 && stop > 0; n++)
            {
                int start = stop - 1;
                while (start > 0 && text[start - 1] != ' ') start--;
                // In a row of prices each has one.
                if (text[start] == '€') return false;
                int digits = 0;
                for (int i = start; i < stop; i++) if (c[i] >= '0' && c[i] <= '9') digits++;
                if (digits >= 2) return true;
                // One of them may have been read as letters only: 3704 eeuu €532
                if (stop - start > 4) return false;
                stop = start - 1;
            }
            return false;
        }

        /// <summary>The same for a whole line.</summary>
        public static ReadLine Straight(ReadLine line)
        {
            string text = string.Join(" ", line.Words.Select(w => w.Text)), straight = Straight(text);
            if (straight == text) return line;
            ReadWord[] words = new ReadWord[line.Words.Length];
            for (int i = 0, at = 0; i < words.Length; at += words[i++].Text.Length + 1)
                words[i] = new ReadWord { Text = straight.Substring(at, line.Words[i].Text.Length), Place = line.Words[i].Place };
            return new ReadLine(words);
        }

        /// <summary>Where something private stands in a line. The areas are those of whole words.</summary>
        /// <param name="own">What the user never wants to be seen; null: nothing</param>
        /// <param name="takesNames">"Deniz@home" may be the beginning of an address of which the rest was not read. In games it is a player and their guild.</param>
        public static void Find(ReadLine line, IList<string> own, List<PrivatePlace> found, bool takesNames = true)
        {
            ReadWord[] words = line.Words;
            for (int first = 0, end; first < words.Length; )
            {
                int length = 0, before = found.Count;
                for (end = first; end < words.Length && (end == first || length + words[end].Text.Length <= Longest); end++) length += words[end].Text.Length + 1;
                ReadLine piece = end - first == words.Length ? line : new ReadLine(words.Skip(first).Take(end - first).ToArray());
                try
                {
                    try
                    {
                        FindIn(piece, own, found, takesNames);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        // The clock that stops a rule goes on while other programs have their turn, and while a rule is made ready
                        // that is needed for the first time. A line that is made to keep it busy does so again.
                        found.RemoveRange(before, found.Count - before);
                        FindIn(piece, own, found, takesNames);
                    }
                }
                catch (Exception e)
                {
                    // A mistake in a rule must not open the whole page either.
                    if (!(e is RegexMatchTimeoutException) && Interlocked.Increment(ref mistakes) == 1) CrashLog.Write(e);
                    found.Add(new PrivatePlace { Place = words.Skip(first).Select(w => w.Place).Aggregate(Around), Kind = PrivateKind.Unread });
                    return;
                }
                if (end == words.Length) return;
                for (length = 0, first++; end - 1 > first && length + words[end - 1].Text.Length <= Overlap; end--) length += words[end - 1].Text.Length + 1;
                first = end;
            }
        }

        static int mistakes;
        /// <summary>For tests: so many lines were hidden because a rule failed.</summary>
        internal static int Mistakes { get { return mistakes; } }

        static void FindIn(ReadLine line, IList<string> own, List<PrivatePlace> found, bool takesNames)
        {
            int[] starts = new int[line.Words.Length];
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < starts.Length; i++)
            {
                if (i > 0) b.Append(' ');
                starts[i] = b.Length;
                b.Append(line.Words[i].Text);
            }
            // The foot of a bracket is no underscore.
            string text = noUnderscore.Replace(b.ToString(), " ");
            bool[] isTaken = new bool[starts.Length];
            Action<int, int, PrivateKind> take = delegate(int from, int length, PrivateKind kind)
            {
                int first = WordAt(starts, from), last = WordAt(starts, from + Math.Max(1, length) - 1);
                Grow(line.Words, kind, ref first, ref last);
                Area place = new Area();
                bool isNew = false;
                for (int i = first; i <= last; i++)
                {
                    if (!isTaken[i]) isNew = true;
                    isTaken[i] = true;
                    place = i == first ? line.Words[i].Place : Around(place, line.Words[i].Place);
                }
                if (isNew) found.Add(new PrivatePlace { Place = place, Kind = kind });
            };

            if (own != null) foreach (string word in own) FindOwn(text, word, take);
            int before = found.Count;
            foreach (Match m in mail.Matches(text))
            {
                // 3 @ 5.00 is a price, even if its zeros were read as letters.
                string place = m.Value.Substring(m.Groups[1].Index - m.Index);
                if (place.Count(c => char.IsLetter(c) && "OoQSsIlBZze".IndexOf(c) < 0) >= 2) take(m.Index, m.Length, PrivateKind.Mail);
            }
            foreach (Match m in mailWithoutPoint.Matches(text)) take(m.Index, m.Length, PrivateKind.Mail);
            foreach (Match m in mailBegin.Matches(text)) if (takesNames || mailHouse.IsMatch(m.Value)) take(m.Index, m.Length, PrivateKind.Mail);
            // Behind "From" stands a name first, and that is no part of the address.
            foreach (Match m in mailLabel.Matches(text)) if (found.Count == before || "kKfF".IndexOf(m.Value[0]) < 0) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Mail);
            string alike = Alike(text);
            foreach (Match m in mailPlace.Matches(alike)) take(m.Index, m.Length, PrivateKind.Mail);
            foreach (Match m in mailStar.Matches(text)) take(m.Index, m.Length, PrivateKind.Mail);
            foreach (Match m in mailLetter.Matches(text)) take(m.Index, m.Length, PrivateKind.Mail);
            FindNamed(line.Words, starts, take);
            foreach (Match m in knownKey.Matches(text)) take(m.Index, WordEnd(text, m.Index + m.Length) - m.Index, PrivateKind.Key);
            foreach (Match m in account.Matches(text))
            {
                string number = m.Value;
                // The words behind it are short, too.
                for (int cut; (cut = number.LastIndexOf(' ')) > 0 && number.Skip(cut + 1).All(char.IsLetter) && number.Skip(cut + 1).Any(c => D.IndexOf(c) < 0); ) number = number.Substring(0, cut);
                int signs = number.Count(char.IsLetterOrDigit), digits = DigitsIn(number);
                if (signs >= 14 && digits >= 10 && digits * 10 >= signs * 6) take(m.Index, number.Length, PrivateKind.Account);
            }
            foreach (Match m in accountBroken.Matches(text)) if (DigitsIn(m.Value) >= 8) take(m.Index, m.Length, PrivateKind.Account);
            foreach (Match m in longNumber.Matches(text)) take(m.Index, m.Length, PrivateKind.Account);
            foreach (Match m in cardBroken.Matches(text)) if (DigitsIn(m.Value) >= 12 && !years.IsMatch(m.Value)) take(m.Index, m.Length, PrivateKind.Card);
            foreach (Match m in phoneBroken.Matches(text)) take(m.Index, m.Length, PrivateKind.Phone);
            FindGroups(text, take);
            foreach (Match m in groups.Matches(text)) if (LooksLikeKey(m.Value, 12) || IsStreamKey(m)) take(m.Index, m.Length, PrivateKind.Key);
            foreach (Match m in token.Matches(text)) if (LooksLikeKey(m.Value, 20)) take(m.Index, m.Length, PrivateKind.Key);
            foreach (Match m in capitals.Matches(text)) take(m.Index, m.Length, PrivateKind.Key);
            foreach (Match m in internet.Matches(text)) if (IsInternetAddress(m)) take(m.Index, m.Length, PrivateKind.Internet);
            foreach (Match m in internetGlued.Matches(text)) take(m.Index, m.Length, PrivateKind.Internet);
            foreach (Match m in internetNew.Matches(text)) take(m.Index, m.Length, PrivateKind.Internet);
            foreach (Match m in internetPort.Matches(text)) if (DigitsIn(m.Value) >= 8 && !m.Value.StartsWith("127")) take(m.Index, m.Length, PrivateKind.Internet);
            foreach (Match m in internetLabel.Matches(text))
            {
                string s = m.Groups["what"].Value;
                int signs = s.Count(c => ".,·•:".IndexOf(c) >= 0), digits = DigitsIn(s);
                if ((digits >= 6 && signs >= 1 || digits >= 5 && signs >= 2) && digits * 3 >= s.Count(char.IsLetterOrDigit) * 2 && !s.StartsWith("127") && !s.StartsWith("192.168") && !s.StartsWith("10."))
                    take(m.Groups["what"].Index, s.Length, PrivateKind.Internet);
            }
            foreach (Match m in secretLabel.Matches(text)) if (IsSecret(m.Groups["what"].Value, m.Groups["sign"].Success)) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Code);
            foreach (Match m in codeBefore.Matches(text)) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Code);
            foreach (Match m in identityValue.Matches(text)) if (DigitsIn(m.Groups["what"].Value) >= 2) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Identity);
            foreach (Match m in cardValue.Matches(text)) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Card);
            foreach (Match m in home.Matches(text)) take(m.Groups["what"].Index, m.Groups["what"].Length, PrivateKind.Identity);
            FindNumbers(text, take);
            if (IsAddress(text)) TakeAddress(line.Words, starts, text, take);
            foreach (Match m in streetEnglish.Matches(text)) take(m.Index, text.Length - m.Index, PrivateKind.Address);
            foreach (Match m in state.Matches(text)) take(m.Index, m.Length, PrivateKind.Address);
        }

        static readonly Regex noUnderscore = Rule(@"_(?=\()|(?<=\))_|(?<=\p{L}{2})_(?=\+?\d{3,4}( |$))", Plain);

        /// <summary>A date, or a time of the day: 17:45, 2026-12-22</summary>
        public static bool IsTime(string s)
        {
            return date.IsMatch(s) || time.IsMatch(s);
        }

        static readonly Regex time = Rule(@"^[\[(]?\d{1,2}:\d\d(:\d\d)?", Plain);

        /// <summary>"Password: horse" is one, and "password h0rse"; "password manager" and an empty field are none.</summary>
        static bool IsSecret(string s, bool isGiven)
        {
            if (s.Count(char.IsLetterOrDigit) < 3) return false;
            bool isMixed = s.Any(char.IsDigit);
            for (int i = 1; i < s.Length; i++) if (char.IsLower(s[i - 1]) && char.IsUpper(s[i])) isMixed = true;
            return isGiven || isMixed;
        }

        /// <summary>One name and one key are often read as several words. Those that belong to it come along.</summary>
        static void Grow(ReadWord[] words, PrivateKind kind, ref int first, ref int last)
        {
            if (kind == PrivateKind.Mail)
            {
                while (first > 0)
                {
                    string before = words[first - 1].Text, now = words[first].Text;
                    if (before.Length == 0 || now.Length == 0) break;
                    double gap = words[first].Place.Left - words[first - 1].Place.Right, high = Math.Max(words[first].Place.Height, words[first - 1].Place.Height);
                    bool isCut = before.IndexOf('_') >= 0 || "._-–—".IndexOf(before[before.Length - 1]) >= 0 || "._-–—@".IndexOf(now[0]) >= 0 ||
                        // "deni z_kaya@", "yi 1 maz_al@": a letter or two alone, which stand for others or in front of an underscore
                        before.Length <= 2 && before.All(c => char.IsDigit(c) || D.IndexOf(c) > 0) || Enumerable.Range(1, Math.Min(2, now.Length - 1)).Any(i => "_—".IndexOf(now[i]) >= 0);
                    if (before.EndsWith(":") || !(gap < high * 0.3 || isCut && gap < high * 1.2)) break;
                    first--;
                }
                while (last + 1 < words.Length && IsBeside(words[last], words[last + 1]) && ending.IsMatch(words[last + 1].Text)) last++;
                // info@demi r-ornek.example.net
                int sign = words[last].Text.IndexOf('@');
                if (sign > 0 && words[last].Text.IndexOf('.', sign) < 0 && last + 1 < words.Length && IsBeside(words[last], words[last + 1]) && mailRest.IsMatch(words[last + 1].Text)) last++;
            }
            else if (kind == PrivateKind.Phone)
            {
                // 0(594) 517 46 99, of which the beginning was read as letters
                while (first > 0 && IsBeside(words[first - 1], words[first]) && (words[first - 1].Text.IndexOf('(') >= 0 && DigitsIn(words[first - 1].Text) >= 2 || words[first - 1].Text.IndexOf('+') >= 0)) first--;
            }
            else if (kind == PrivateKind.Key)
            {
                while (first > 0 && IsPieceOfKey(words[first - 1], words[first])) first--;
                while (last + 1 < words.Length && IsPieceOfKey(words[last + 1], words[last])) last++;
            }
            else if (kind == PrivateKind.Card || kind == PrivateKind.Account)
            {
                // The country before it, and an end of which nothing was read as a digit
                string s = first > 0 ? words[first - 1].Text : "";
                if (s.Length >= 2 && s.Length <= 5 && char.IsUpper(s[0]) && char.IsUpper(s[1]) && !s.EndsWith(":") && Named(s) == null && IsBeside(words[first - 1], words[first])) first--;
                if (first > 1 && country.IsMatch(words[first - 2].Text) && IsBeside(words[first - 1], words[first]) && IsBeside(words[first - 2], words[first - 1])) first -= 2;
                // "IBAN a29 HK 6016 …": all that stands behind the word that says what it is
                for (int i = first - 1; i >= 0 && i >= first - 3 && IsBeside(words[i], words[i + 1]); i--)
                {
                    string word = words[i].Text;
                    PrivateKind? named = Named(word);
                    bool isLabel = named == PrivateKind.Card || named == PrivateKind.Account || i > 0 && between.Contains(Alike(word.Trim(signs))) && Named(words[i - 1].Text) != null;
                    if (isLabel) first = i + 1;
                    // Only what may be a piece of it: digits, or a few capitals
                    if (isLabel || !word.Any(char.IsDigit) && (word.Length > 5 || word.Any(char.IsLower))) break;
                }
                // A card has four groups, whatever was read there.
                while (kind == PrivateKind.Card && last - first < 3 && last + 1 < words.Length && words[last + 1].Text.Length >= 3 && words[last + 1].Text.Length <= 6 && IsBeside(words[last], words[last + 1])) last++;
                while (last + 1 < words.Length && words[last + 1].Text.Length <= 5 && (words[last + 1].Text.Length == 1 || IsLikeNumber(words[last + 1].Text)) && IsBeside(words[last], words[last + 1])) last++;
            }
        }

        static readonly Regex ending = Rule(@"^[.,·•]*" + Ending + @"?[.,·•]*$", Any);

        static bool IsBeside(ReadWord a, ReadWord b)
        {
            // Where every letter is as wide as any other, spaces are wider than elsewhere, and the letters lower.
            double high = Math.Max(a.Place.Height, b.Place.Height), wide = double.MaxValue;
            foreach (ReadWord w in new[] { a, b }) if (w.Text.Length >= 3) wide = Math.Min(wide, w.Place.Width / w.Text.Length);
            return b.Place.Left - a.Place.Right < Math.Max(high * 1.2, wide == double.MaxValue ? 0 : wide * 1.6);
        }

        /// <summary>A few letters beside a gap that nobody could read, which look as if they were a piece of the same key</summary>
        public static bool IsRest(string s)
        {
            if (s.Length <= 2 || ending.IsMatch(s) || s.Length >= 3 && s.All(char.IsDigit)) return true;
            bool isMixed = s.Any(char.IsDigit) && s.Any(char.IsLetter);
            for (int i = 1; i < s.Length; i++) if (char.IsLower(s[i - 1]) && char.IsUpper(s[i])) isMixed = true;
            return isMixed || s.IndexOf('_') >= 0;
        }

        static bool IsPieceOfKey(ReadWord word, ReadWord beside)
        {
            double gap = Math.Max(word.Place.Left - beside.Place.Right, beside.Place.Left - word.Place.Right);
            if (gap > Math.Max(word.Place.Height, beside.Place.Height) * 1.2 || word.Text.EndsWith(":")) return false;
            // Closer than any space: it was one word.
            if (gap < Math.Max(word.Place.Height, beside.Place.Height) * 0.28) return true;
            string s = word.Text;
            int digits = DigitsIn(s), letters = s.Count(char.IsLetter), changes = 0, upper = s.Count(char.IsUpper);
            for (int i = 1; i < s.Length; i++) if (char.IsLetter(s[i]) && char.IsLetter(s[i - 1]) && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) changes++;
            // CIHkb
            if (upper >= 2 && upper < letters && char.IsLower(s[s.Length - 1])) changes += 2;
            return s.IndexOf('_') >= 0 || s.Length >= 4 && (digits > 0 && letters > 0 || digits >= 4 || changes >= 2) || s.Length > 0 && s.Length <= 2 && "-–—".IndexOf(s[0]) >= 0;
        }

        // ------------------------------------------------------------------ Numbers

        struct Piece
        {
            public int At, Length;
            public string Digits;
        }

        /// <summary>
        /// Numbers are written in pieces, and beside one that matters may stand one that does not: every row of pieces beside
        /// each other is looked at, the longest first.
        /// </summary>
        static void FindNumbers(string text, Action<int, int, PrivateKind> take)
        {
            List<Piece> run = new List<Piece>();
            int end = 0;
            foreach (Match m in piece.Matches(text))
            {
                int real = 0, alike = 0, other = 0;
                string value = m.Value;
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    if (c >= '0' && c <= '9') real++;
                    else if (c == '%' && IsZeros(value, i)) alike++;
                    else if (D.IndexOf(c) > 0 && c != '-' && c != '[' && c != ']') alike++;
                    else if ("+().-–—/·•#*".IndexOf(c) < 0) other++;
                }
                // "e77ee 9oo154": two digits are enough for the first piece, one for those behind it.
                bool isNumber = other == 0 && real > 0 && (real >= alike || value.Length <= 6 && (run.Count > 0 || real >= 2)), mayBe = other == 0 && real == 0 && alike > 0 && alike <= 4 && run.Count > 0;
                // Only spaces lie between the pieces of one number.
                if (run.Count > 0 && (!isNumber && !mayBe || text.Substring(end, m.Index - end).Trim().Length > 0))
                {
                    FindNumbers(text, run, take);
                    run.Clear();
                }
                if (isNumber || mayBe) run.Add(new Piece { At = m.Index, Length = m.Length, Digits = Digits(m.Value) });
                end = m.Index + m.Length;
            }
            if (run.Count > 0) FindNumbers(text, run, take);
        }

        static void FindNumbers(string text, List<Piece> run, Action<int, int, PrivateKind> take)
        {
            int first = 0;
            while (first < run.Count)
            {
                int count = Math.Min(run.Count - first, 12);
                PrivateKind? kind = null;
                for (; count > 0; count--)
                {
                    int at = run[first].At, length = run[first + count - 1].At + run[first + count - 1].Length - at;
                    kind = KindOf(text, at, length, count == run.Count);
                    if (kind == null) continue;
                    take(at, length, kind.Value);
                    break;
                }
                first += Math.Max(1, count);
            }
        }

        static readonly Regex noDigits = Rule(@"[^\p{L}\p{Nd}|]+", Plain), american = Rule(@"^\(?...\)?[ .\-–—]{0,2}...[.\-–—]....$|^\(...\) ", Plain);

        /// <param name="isAll">Nothing else that is a number stands beside it.</param>
        static PrivateKind? KindOf(string text, int at, int length, bool isAll)
        {
            string s = zeros.Replace(text.Substring(at, length), "00");
            string[] parts = noDigits.Split(s).Where(p => p.Length > 0).Select(p => Digits(p)).ToArray();
            string digits = string.Concat(parts), sizes = string.Join("-", parts.Select(p => p.Length.ToString()));
            int n = digits.Length;
            if (n < 6 || date.IsMatch(s) || years.IsMatch(s)) return null;
            bool hasPlus = s[0] == '+' || s.StartsWith("(+"), isWhole = parts.Length == 1, isCalled = Before(phoneLabel, text, at);
            // Numbers of thousands are written in groups of three behind the first: 1 250 000
            if (!hasPlus && parts.Length > 1 && parts[0].Length <= 3 && digits[0] != '0' && parts.Skip(1).All(p => p.Length == 3) && n < 13) return null;
            if (hasPlus && n >= 8 && n <= 15) return PrivateKind.Phone;
            if (n >= 14 && n <= 19 && parts.All(p => p.Length >= 3) || sizes == "4-4-4") return PrivateKind.Card;
            if (n > 19 && (isWhole || parts.All(p => p.Length >= 2 && p.Length <= 5) && parts.Count(p => p.Length == 4) >= 4)) return PrivateKind.Account;
            // Turkey: 0 5xx xxx xx xx, with or without the zero, and the numbers of its cities
            if (n == 11 && digits[0] == '0' && digits[1] != '0' && parts.Length <= 5) return PrivateKind.Phone;
            if (n == 12 && digits.StartsWith("90") && "2345".IndexOf(digits[2]) >= 0 && (isWhole || parts[0].Length == 2)) return PrivateKind.Phone;
            // The plus was read as a 4, the zero before a bracket as something else.
            if (n == 13 && digits.StartsWith("490") && sizes == "3-3-3-2-2" || sizes == "1-3-3-2-2") return PrivateKind.Phone;
            if (n == 10 && digits[0] == '5' && (sizes == "3-3-2-2" || sizes == "3-7" || sizes == "3-5-2" || sizes == "6-2-2" || sizes == "3-3-4" && isAll)) return PrivateKind.Phone;
            // America, with brackets or dashes, which nothing else has in these places
            if (sizes == "3-3-4" && digits[0] >= '2' && (isAll || s.IndexOf(')') > 0) && american.IsMatch(s)) return PrivateKind.Phone;
            if (sizes == "1-3-3-4" && digits[0] == '1') return PrivateKind.Phone;
            // With the number of the country, and as they are written in Britain, France and Germany
            if (n >= 11 && n <= 14 && digits.StartsWith("00") && parts.Length >= 2) return PrivateKind.Phone;
            if (sizes == "5-6" && isAll || n == 10 && sizes == "2-2-2-2-2" && digits[0] == '0') return PrivateKind.Phone;
            // Eleven digits in one piece are the number of a Turkish identity card, or of a telephone.
            if (n == 11 && isWhole) return PrivateKind.Identity;
            if (n >= 7 && n <= 14 && isCalled) return PrivateKind.Phone;
            if (n >= 6 && Before(identityLabel, text, at)) return PrivateKind.Identity;
            return null;
        }

        /// <summary>Whether such a word stands shortly before this place.</summary>
        static bool Before(Regex label, string text, int at)
        {
            int from = Math.Max(0, at - 24);
            return label.IsMatch(text.Substring(from, at - from));
        }

        /// <summary>Two zeros beside each other are sometimes read as this sign.</summary>
        static readonly Regex zeros = Rule(@"(?<=\d)%(?=\d)", Plain);

        static bool IsZeros(string s, int i)
        {
            return i > 0 && i + 1 < s.Length && char.IsDigit(s[i - 1]) && char.IsDigit(s[i + 1]);
        }

        // ------------------------------------------------------------------ What says what it is

        /// <summary>What stands behind these words is what they say, however badly it was read. In the form that Alike gives.</summary>
        static readonly Dictionary<string, PrivateKind> names = Names();
        static readonly HashSet<string> between = new HashSet<string>(new[] { "no", "numarası", "numaram", "number", "num", "adresi", "address", "adres", "kodu", "code", "is", "" }.Select(s => Alike(s)));
        /// <summary>What a number is followed by when it says how much</summary>
        static readonly Regex unit = Rule(@"^(tl|₺|\$|€|£|try|usd|eur|[kmgt]b|ms|fps|px|hz|sn|dk|sa|adet|puan|xp|gold|altın)[.,;)]*$", Any);

        static Dictionary<string, PrivateKind> Names()
        {
            Dictionary<string, PrivateKind> all = new Dictionary<string, PrivateKind>();
            Action<PrivateKind, string> add = delegate(PrivateKind kind, string words) { foreach (string s in words.Split(' ')) all[Alike(s)] = kind; };
            add(PrivateKind.Phone, "tel telefon telefonu telefonum telefonunuz gsm cep phone mobile whatsapp faks fax");
            add(PrivateKind.Identity, "kimlik tckn pasaport passport ssn");
            add(PrivateKind.Account, "iban hesap account");
            add(PrivateKind.Card, "kart card visa mastercard troy");
            add(PrivateKind.Internet, "ip ipv4 server sunucu host ping");
            add(PrivateKind.Key, "key anahtar anahtarı anahtarım token secret");
            return all;
        }

        static readonly char[] signs = " :.=#-–—,;()[]".ToCharArray();

        static PrivateKind? Named(string word)
        {
            // "Kimi-ik"
            string s = Alike(word.Trim(signs)).Replace("-", "");
            PrivateKind kind;
            if (names.TryGetValue(s, out kind)) return kind;
            // One letter of a longer word may be another one.
            if (s.Length >= 6) foreach (KeyValuePair<string, PrivateKind> n in names) if (n.Key.Length == s.Length && Enumerable.Range(0, s.Length).Count(i => n.Key[i] != s[i]) == 1) return n.Value;
            return null;
        }

        static void FindNamed(ReadWord[] words, int[] starts, Action<int, int, PrivateKind> take)
        {
            for (int i = 0; i + 1 < words.Length; i++)
            {
                PrivateKind? kind = Named(words[i].Text);
                if (kind == null) continue;
                int first = i + 1;
                while (first + 1 < words.Length && first < i + 4 && (between.Contains(Alike(words[first].Text.Trim(signs))) || first == i + 1 && words[first].Text.EndsWith(":") && !IsLikeNumber(words[first].Text))) first++;
                if (kind == PrivateKind.Identity && words[first].Text.Length >= 9 && noughts.IsMatch(words[first].Text) && words[first].Text.Count(c => D.IndexOf(c) < 0 && !char.IsDigit(c)) <= 1)
                {
                    // 10000000146, of which nothing was read as a digit
                    take(starts[first], words[first].Text.Length, PrivateKind.Identity);
                    continue;
                }
                if (kind == PrivateKind.Key)
                {
                    string s = words[first].Text;
                    int changes = 0;
                    for (int k = 1; k < s.Length; k++) if (char.IsLower(s[k - 1]) && char.IsUpper(s[k])) changes++;
                    if (s.Length >= 8 && (DigitsIn(s) > 0 && s.Any(char.IsLetter) || s.Count(c => "-–—_".IndexOf(c) >= 0) >= 2 || changes >= 2)) take(starts[first], s.Length, PrivateKind.Key);
                    continue;
                }
                int last = first - 1, digits = 0, all = 0, points = 0;
                while (last + 1 < words.Length && (IsLikeNumber(words[last + 1].Text) || kind == PrivateKind.Card && words[last + 1].Text.Length <= 6 && words[last + 1].Text.Any(char.IsDigit) || kind == PrivateKind.Account && (last + 1 == first && (country.IsMatch(words[first].Text) || first + 1 < words.Length && bank.IsMatch(words[first + 1].Text)) || last == first && bank.IsMatch(words[last + 1].Text))))
                {
                    string s = words[++last].Text;
                    digits += DigitsIn(s);
                    all += s.Count(c => char.IsLetterOrDigit(c) || c == '%' || c == '@');
                    points += s.Count(c => ".,·•:".IndexOf(c) >= 0);
                }
                if (last < first || digits < (all >= 9 ? 3 : 4) || all < 7 && !(kind == PrivateKind.Internet && (points >= 2 && digits >= 5 || digits >= 6)) || all > 34) continue;
                string what = string.Join(" ", Enumerable.Range(first, last - first + 1).Select(k => words[k].Text));
                if (date.IsMatch(what) || last + 1 < words.Length && unit.IsMatch(words[last + 1].Text)) continue;
                if (kind == PrivateKind.Internet && (points == 0 && what.IndexOf('_') < 0 && (digits < 6 || last > first) || what.StartsWith("127") || what.StartsWith("192.168") || what.StartsWith("10."))) continue;
                take(starts[first], starts[last] + words[last].Text.Length - starts[first], kind.Value);
            }
        }

        static readonly Regex country = Rule(@"^[A-Za-z]{2}[0-9OolI]{2}", Plain), bank = Rule(@"^[A-Z]{4}$", Plain);

        /// <summary>Digits, or letters that are read in place of digits; signs do not count.</summary>
        static readonly Regex amount = Rule("^(?![0OoQD])" + D + "{1,3}(?:[.,]" + D + "{3}){2,3}$", Plain);

        /// <summary>Millions with all their thousands, "1.250.000": nothing of this number is missing.</summary>
        public static bool IsAmount(string s)
        {
            return amount.IsMatch(s);
        }

        public static bool IsLikeNumber(string s)
        {
            int real = 0, alike = 0, other = 0;
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9') real++;
                else if (c == '%' || c == '@' || char.IsLetter(c) && D.IndexOf(c) >= 0) alike++;
                else if (char.IsLetter(c)) other++;
            }
            // ".e." is what is left of "203.0."
            return real > 0 && other * 4 <= real + alike || real == 0 && other == 0 && (alike >= 2 && alike <= 5 || alike == 1 && s.Length >= 2 && !char.IsLetter(s[s.Length - 1]));
        }

        static bool IsInternetAddress(Match m)
        {
            int[] parts = new int[4];
            for (int i = 0; i < 4; i++)
            {
                string s = Digits(m.Groups[i + 1].Value);
                if (s.Length == 0 || s.Length > 3) return false;
                parts[i] = int.Parse(s);
                // A zero with a point or a stroke in it is read as an 8 or a 6.
                if (parts[i] > 255) parts[i] = int.Parse(s.Replace('8', '0').Replace('6', '0'));
                if (parts[i] > 255) return false;
            }
            if (DigitsIn(m.Value) < 4) return false;
            // The own computer, and what every network at home looks like, say nothing about anybody.
            if (parts[0] == 127 || parts[0] == 0 || parts[0] == 10 || parts[0] == 192 && parts[1] == 168 || parts[0] == 172 && parts[1] >= 16 && parts[1] < 32) return false;
            // 22-12-20-26 is no address: at least two of the signs between have to be points, or two of the numbers longer than those of a date.
            return m.Value.Count(c => c == '.' || c == ',' || c == '·' || c == '•') >= 2 || parts.Count(p => p >= 100) >= 2;
        }

        // ------------------------------------------------------------------ Keys

        /// <summary>C:\Folder\Name.txt, of which the strokes were read as letters</summary>
        static readonly Regex path = Rule(@"^([A-Z] ?: ?)?[\\/|XNV1lI]?[A-Z][a-z]{2,}.*[a-zA-Z\\/|1]\.?[A-Za-z]+\.[a-z][a-z0-9]{0,4}(:\d+)?$", Plain);

        static readonly Regex fileEnding = Rule(@"\.[A-Za-z][A-Za-z0-9]{1,4}$", Plain);

        /// <summary>Letters and digits by chance, without a word in it</summary>
        static bool LooksLikeKey(string s, int shortest)
        {
            // Addresses of pages, files and folders; what is behind a question mark in one may be a key of its own.
            if (path.IsMatch(s)) return false;
            int question = s.IndexOf('?');
            if (question >= 0 && s.Length - question > shortest) s = s.Substring(question + 1);
            else if (s.IndexOf('/') >= 0 && s.IndexOf('/') < s.Length - 1 || s.IndexOf('\\') >= 0 || s.IndexOf("...") >= 0) return false;
            int letters = 0, digits = 0, changes = 0, other = 0, upper = 0, lower = 0;
            int before = 0;
            foreach (char c in s)
            {
                int now = char.IsDigit(c) ? 1 : char.IsLetter(c) ? char.IsUpper(c) ? 2 : 3 : 4;
                if (now == 1) digits++; else if (now == 4) other++; else letters++;
                if (now == 2) upper++; else if (now == 3) lower++;
                if (before != 0 && now != before && now != 4 && before != 4) changes++;
                before = now;
            }
            int length = letters + digits;
            if (length < shortest || other * 4 > length || letters == 0) return false;
            // Names of files end with a point and a few letters: screen_recording_2026-12-22.mp4
            if (fileEnding.IsMatch(s) && changes < length / 5) return false;
            return digits >= 2 && changes * 100 >= length * 18 || upper >= 3 && lower >= 3 && changes * 100 >= length * 30;
        }

        static readonly Regex isbn = Rule(@"(?<![\p{L}\p{Nd}])[I1l][S5s][B8]N(?!\p{L})", Plain);

        /// <summary>Groups of letters and digits with dashes between them, although spaces were read into them.</summary>
        static void FindGroups(string text, Action<int, int, PrivateKind> take)
        {
            List<int> places = new List<int>();
            string dense = Dense(text, places);
            foreach (Match m in denseGroups.Matches(dense))
            {
                // The number of a book has groups as well, and it stands in every shop.
                if (isbn.IsMatch(text)) break;
                string[] parts = m.Value.Split('-', '–', '—');
                // What stands before it is part of the first group now: it begins with a word.
                int usual = parts[1].Length, dash = m.Index + parts[0].Length, from = -1;
                foreach (int length in new[] { usual, usual + 1, usual - 1, 6, 5, 4, 3 })
                {
                    int at = dash - length;
                    if (at < m.Index || length < 3 || places[at] > 0 && text[places[at] - 1] != ' ') continue;
                    from = at;
                    break;
                }
                if (from < 0) from = Math.Max(m.Index, dash - usual);
                string s = dense.Substring(from, m.Index + m.Length - from);
                int letters = s.Count(char.IsLetter), digits = DigitsIn(s);
                if (digits < 2 || letters < 3 || Math.Abs(parts[1].Length - parts[2].Length) > 1) continue;
                take(places[from], places[m.Index + m.Length - 1] - places[from] + 1, PrivateKind.Key);
            }
        }

        /// <summary>Without spaces, and where each letter was</summary>
        static string Dense(string text, List<int> places)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ' ') continue;
                b.Append(text[i]);
                places.Add(i);
            }
            return b.ToString();
        }

        // ------------------------------------------------------------------ Addresses

        static bool IsAddress(string text)
        {
            bool hasDigit = text.Any(char.IsDigit), isShort = false;
            int bares = 0;
            HashSet<string> kinds = new HashSet<string>();
            foreach (Match m in street.Matches(text))
            {
                if (m.Value.EndsWith(".")) isShort = true;
                string s = m.Groups[1].Value.ToLowerInvariant();
                if (bare.Contains(s)) bares++;
                s = s.TrimEnd('.');
                kinds.Add(s.StartsWith("mah") || s == "mh" ? "mah" : s.StartsWith("so") || s == "sk" ? "sok" : s.StartsWith("cad") || s == "cd" ? "cad" : s.StartsWith("bul") || s == "blv" ? "bul" : s.StartsWith("ap") ? "apt" : s.StartsWith("site") ? "site" : s);
            }
            int strong = kinds.Count(k => !weak.Contains(k));
            if (hasDigit && kinds.Count > 0)
            {
                bool hasPlace = province.IsMatch(text), hasCode = postCode.IsMatch(text), isNamed = addressLabel.IsMatch(text), hasHouse = houseNumber.IsMatch(text);
                if (strong - bares >= 1 && (hasPlace || hasCode || isNamed || hasHouse)) return true;
                if (hasHouse && (strong >= 1 || isNamed) || hasPlace && hasCode && kinds.Count >= 2 || isNamed && strong >= 1 && kinds.Count >= 2) return true;
            }
            // "Sok" and "cd" are words as well.
            if (bares > 0 && strong - bares < 1 && !(hasDigit && strong >= 2 && kinds.Count >= 3)) return false;
            return hasDigit ? strong >= 2 || strong == 1 && kinds.Count >= 2 : strong >= 2 && isShort;
        }

        /// <summary>From the first piece of an address in this line to the last one: sentences beside it, further away than any space, may stay.</summary>
        static void TakeAddress(ReadWord[] words, int[] starts, string text, Action<int, int, PrivateKind> take)
        {
            bool[] isPart = new bool[words.Length];
            foreach (Regex r in new[] { street, province, postCode, houseNumber, streetEnglish })
                foreach (Match m in r.Matches(text))
                    for (int i = WordAt(starts, m.Index); i <= WordAt(starts, m.Index + m.Length - 1); i++) isPart[i] = true;
            int first = Array.IndexOf(isPart, true), last = Array.LastIndexOf(isPart, true);
            if (first < 0) return;
            while (first > 0 && IsBeside(words[first - 1], words[first]) && !words[first - 1].Text.EndsWith(":") && !addressLabel.IsMatch(words[first - 1].Text)) first--;
            for (bool isLeap = isPart[last]; last + 1 < words.Length; isLeap = false)
            {
                // "No:17" and the town behind it, and what stands between them was not read.
                double gap = words[last + 1].Place.Left - words[last].Place.Right, high = Math.Max(words[last].Place.Height, words[last + 1].Place.Height);
                if (gap >= high * (isLeap ? 4.5 : 1.2)) break;
                last++;
            }
            take(starts[first], starts[last] + words[last].Text.Length - starts[first], PrivateKind.Address);
        }

        // ------------------------------------------------------------------ Words of the user

        /// <summary>One wrong letter in five is still the same word; spaces do not count.</summary>
        static void FindOwn(string text, string word, Action<int, int, PrivateKind> take)
        {
            string what = Alike(word).Replace(" ", "");
            if (what.Length < 3) return;
            List<int> places = new List<int>();
            string b = Dense(Alike(text), places);
            int allowed = what.Length / 5, at = 0;
            while (true)
            {
                int length, from = Fuzzy.Find(b, what, allowed, at, out length);
                if (from < 0) return;
                int first = places[from], last = places[from + length - 1];
                // A short one has to be a word of its own: "Can" is not in "Canlı".
                bool isAlone = (first == 0 || !char.IsLetterOrDigit(text[first - 1])) && (last == text.Length - 1 || !char.IsLetterOrDigit(text[last + 1]));
                if (what.Length >= 6 || isAlone) take(first, last - first + 1, PrivateKind.Own);
                at = from + Math.Max(1, length);
            }
        }

        // ------------------------------------------------------------------ Letters

        /// <summary>Letters that are mixed up get the same form. As long as the text itself.</summary>
        public static string Alike(string text)
        {
            char[] c = text.ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                switch (c[i])
                {
                    case 'I': case 'l': case '1': case 'ı': case 'İ': case 'i': case '|': case '!': case 'L': case 'í': case 'ì': c[i] = 'i'; break;
                    case '0': case 'O': case 'o': case 'Q': case 'ö': case 'Ö': case 'û': case 'ô': case 'ø': case 'Ø': c[i] = 'o'; break;
                    case '5': case 'S': case 's': case 'ş': case 'Ş': c[i] = 's'; break;
                    case '8': case 'B': c[i] = 'b'; break;
                    case 'ç': case 'Ç': c[i] = 'c'; break;
                    case 'ğ': case 'Ğ': c[i] = 'g'; break;
                    case 'ü': case 'Ü': c[i] = 'u'; break;
                    case 'â': case 'Â': c[i] = 'a'; break;
                    case '–': case '—': c[i] = '-'; break;
                    default: c[i] = char.ToLowerInvariant(c[i]); break;
                }
            }
            return new string(c);
        }

        public static int DigitsIn(string s)
        {
            return s.Count(c => c >= '0' && c <= '9');
        }

        /// <summary>What was meant when it is a number</summary>
        static string Digits(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9') b.Append(c);
                else if ("OoQDöÖeEa".IndexOf(c) >= 0) b.Append('0');
                else if ("lIiıİ|".IndexOf(c) >= 0) b.Append('1');
                else if ("SsşŞ".IndexOf(c) >= 0) b.Append('5');
                else if (c == 'B') b.Append('8');
                else if ("Zz".IndexOf(c) >= 0) b.Append('2');
                else if (c == 'G') b.Append('6');
                else if (c == 'g') b.Append('9');
                else if (c == '@') b.Append('0');
                else if (c == '%') b.Append("00");
            }
            return b.ToString();
        }

        static int WordEnd(string text, int at)
        {
            while (at < text.Length && text[at] != ' ') at++;
            return at;
        }

        static int WordAt(int[] starts, int index)
        {
            int i = Array.BinarySearch(starts, index);
            return i >= 0 ? i : Math.Max(0, ~i - 1);
        }

        /// <summary>The place that both of them lie in</summary>
        public static Area Around(Area a, Area b)
        {
            return new Area(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
        }
    }

    /// <summary>Finds a word in a text although some letters are other ones, are missing, or too many.</summary>
    static class Fuzzy
    {
        /// <summary>The first place with at most "allowed" mistakes, from "start" on; -1: there is none.</summary>
        public static int Find(string text, string word, int allowed, int start, out int length)
        {
            length = 0;
            int n = word.Length, count = text.Length;
            // Sellers' algorithm: the distance of the word to every piece that ends here, and where the best of these begins.
            int[] cost = new int[n + 1], from = new int[n + 1];
            for (int j = 0; j <= n; j++)
            {
                cost[j] = j;
                from[j] = start;
            }
            int best = allowed + 1, bestFrom = -1, bestEnd = -1;
            for (int i = start; i < count; i++)
            {
                int diagonal = cost[0], diagonalFrom = i;
                cost[0] = 0;
                from[0] = i + 1;
                char c = text[i];
                for (int j = 1; j <= n; j++)
                {
                    int above = cost[j], aboveFrom = from[j];
                    int replace = diagonal + (word[j - 1] == c ? 0 : 1), more = above + 1, less = cost[j - 1] + 1;
                    if (replace <= more && replace <= less) { cost[j] = replace; from[j] = diagonalFrom; }
                    else if (more <= less) { cost[j] = more; from[j] = aboveFrom; }
                    else { cost[j] = less; from[j] = from[j - 1]; }
                    diagonal = above;
                    diagonalFrom = aboveFrom;
                }
                if (cost[n] < best)
                {
                    best = cost[n];
                    bestFrom = from[n];
                    bestEnd = i + 1;
                }
                // The next letters may fit even better, but not a whole word later.
                if (bestFrom >= 0 && i + 1 - bestEnd >= n) break;
            }
            if (bestFrom < 0 || bestEnd <= bestFrom) return -1;
            length = bestEnd - bestFrom;
            return bestFrom;
        }
    }
}
