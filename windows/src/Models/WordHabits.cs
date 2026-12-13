using System;
using System.Collections.Generic;

namespace Kadraj.Models
{
    /// <summary>
    /// Which words of a language belong together, so that no line of the subtitles ends between them. Words are compared as
    /// Letters.Plain returns them. The same lists as in WordHabits.swift.
    /// </summary>
    sealed class WordHabits
    {
        public bool IsTurkish, IsEnglish;
        /// <summary>Belongs to the word before it: "için", "gibi", "up"</summary>
        public HashSet<string> Left = none;
        /// <summary>Belongs to the word behind it: "bir", "çok", "the"; StrongRight: more than anything else</summary>
        public HashSet<string> Right = none, StrongRight = none;
        /// <summary>Begins something new, so a line may well end before it: "ama", "because"</summary>
        public HashSet<string> Opening = none;
        /// <summary>Something is complete with it, so a line may well end behind it: "sonra", "için"</summary>
        public HashSet<string> Closing = none;
        public HashSet<string> Numbers = none;
        /// <summary>A full stop behind these is not the end of a sentence: "Dr." never, "No." only if a pause follows.</summary>
        public HashSet<string> Titles = none, Abbreviations = none;
        /// <summary>Two words that are one</summary>
        public HashSet<string> Pairs = none;
        /// <summary>Endings of adjectives: the noun follows.</summary>
        public string[] Adjectives = new string[0];

        // The order matters: these two are used by everything below.
        static readonly HashSet<string> none = new HashSet<string>(StringComparer.Ordinal);
        static readonly WordHabits others = new WordHabits();

        static HashSet<string> Set(string words, char separator = ' ')
        {
            return new HashSet<string>(words.Split(new char[] { separator }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        }

        static string[] List(string words)
        {
            return words.Split(' ');
        }

        public static WordHabits Of(string language)
        {
            return language == "tr" ? turkish : language == "en" ? english : others;
        }

        /// <summary>"ve", "or": the last part of an enumeration follows.</summary>
        public static readonly HashSet<string> And = Set("and or ve veya");

        // ------------------------------------------------------------------ Turkish

        static readonly WordHabits turkish = new WordHabits
        {
            IsTurkish = true,
            Left = Set("ile için gibi kadar göre önce sonra beri dek değin doğru karşı rağmen karşın dolayı ötürü itibaren üzere diye birlikte beraber boyunca"
                + " hakkında dair ait yüzünden sayesinde nedeniyle sebebiyle tarafından üzerinde üzerine üzerinden altında altına içinde içine içinden arasında"
                + " arasına dışında önünde önüne arkasında arkasına yanında yanına sırasında esnasında halinde yerine ilgili bile dahi ilişkin yönelik diyen denen"
                + " denilen adlı isimli benzeri ise iken idi imiş değil değildi değilse var yok varsa yoksa vardı yoktu lazım gerek gerekiyor gerekir gerekli şey şeyi"
                + " şeyler şeyleri"),
            Right = Set("ve veya yahut ya ama fakat ancak lakin çünkü zira oysa hem eğer şayet yani hatta bir bu şu o her hiç hiçbir bazı birkaç birçok tüm bütün aynı"
                + " diğer öbür başka böyle şöyle öyle en daha çok pek gayet oldukça hangi kaç ne nasıl neden niye niçin ilk son tek yeni eski büyük küçük genel uzun kısa"
                + " özel güzel gerçek önemli iyi kötü farklı geniş ana toplam yaklaşık sadece yalnızca tam neredeyse benim senin onun bizim sizin onların bunun şunun"
                + " kimin satın sayın bay bayan"),
            StrongRight = Set("bir bu şu o her hiçbir en sayın"),
            Opening = Set("ve veya yahut ya ama fakat ancak lakin çünkü zira oysa oysaki halbuki hem eğer şayet yani mesela örneğin ayrıca böylece dolayısıyla üstelik"
                + " hatta yoksa"),
            Closing = Set("ki için gibi kadar göre önce sonra beri dek değin rağmen karşın dolayı ötürü itibaren üzere diye ile birlikte beraber boyunca hakkında"
                + " yüzünden sayesinde nedeniyle sebebiyle tarafından üzerinde üzerine altında içinde arasında dışında önünde arkasında yanında sırasında esnasında"
                + " olarak"),
            Numbers = Set("iki üç dört beş altı yedi sekiz dokuz on yirmi otuz kırk elli altmış yetmiş seksen doksan yüz bin milyon milyar yarım çeyrek"),
            Titles = Set("dr prof doç yrd av sn"),
            Abbreviations = Set("no vb vs vd örn bkz tel cad sok mah apt ltd şti"),
            Pairs = Set("gelmiş geçmiş|aşağı yukarı|er geç|iyi kötü|az çok|üst üste|yan yana|arka arkaya|art arda|peş peşe|karşı karşıya|ister istemez|ne yazık"
                + "|ne kadar|kim bilir|hiç kimse|hiç değilse", '|'),
            Adjectives = List("al el lı li lu lü sız siz suz süz daki deki taki teki"),
        };

        /// <summary>These are a part of the word before them, only written apart.</summary>
        public static readonly HashSet<string> Attached = Set("de da ki mi mı mu mü miyim mıyım muyum müyüm misin mısın musun müsün miyiz mıyız muyuz müyüz misiniz"
            + " mısınız musunuz müsünüz midir mıdır mudur müdür miydi mıydı muydu müydü miydim miydik mıydım mıydık miymiş mıymış muymuş müymüş");
        /// <summary>"sonra" and "önce" belong to these: "iki gün sonra"</summary>
        public static readonly HashSet<string> Times = Set("saniye dakika saat gün hafta ay yıl sene süre daha az hemen biraz");
        /// <summary>Verbs that make one out of a noun: "yardım etmek"</summary>
        public static readonly HashSet<string> Helpers = Set("et ol olan yap");
        public static readonly string[] HelperBeginnings = List("eden ediyo edece edelim edebil edemi edeme eder edin edil edip etti etme etmi etse etsi oldu olaca olabil"
            + " olur oluyo olmak olmas olmaz olmuş olmad olsa olsu olup olarak yaptı yapıyo yapaca yapabil yapal yapar yapmak yapmış yapıp");
        /// <summary>What ends with one of these is complete: "açınca", "geliyorum"</summary>
        public static readonly string[] VerbEndings = List("arak erek ınca ince unca ünce ıp ip up üp ken dıkça dikçe dukça dükçe madan meden yor yorum yorsun yoruz yorsunuz"
            + " yorlar acağım eceğim acağız eceğiz acaksın eceksin acaksınız eceksiniz acaklar ecekler");
        /// <summary>"geldiği": the noun follows, unless it has an ending of its own ("geldiğinde").</summary>
        public static readonly string[] Participles = List("dığ diğ duğ düğ tığ tiğ tuğ tüğ");
        public static readonly string[] Cases = List("ını ini unu ünü ına ine una üne ında inde unda ünde ından inden undan ünden");
        public static readonly string[] Owners = List("nın nin nun nün"), Owned = List("sı si su sü");

        // ------------------------------------------------------------------ English

        static readonly WordHabits english = new WordHabits
        {
            IsEnglish = true,
            Left = Set("up out off down away back too else enough ago me him us them be been"),
            Right = Set("a an the my your his her its our their this that these those some any every each no and but or nor so because which who whose when where while if"
                + " unless until although though since than as to of in on at for from with by about into onto over after before between through without under during against"
                + " around i you he she it we they i'm you're he's she's it's we're they're i've you've we've they've i'll you'll he'll she'll it'll we'll they'll i'd you'd"
                + " we'd they'd am is are was were be been being have has had do does did will would can could shall should may might must let let's not don't doesn't didn't"
                + " can't couldn't won't wouldn't isn't aren't wasn't weren't shouldn't haven't hasn't hadn't very really more most less least too how what new other another"
                + " same such own first last next few many several both good great big small old high little main best upon among near across per"),
            StrongRight = Set("a an the my your his its our their some any every each no mr mrs ms dr prof"),
            Opening = Set("and but or nor so because that which who whom whose how what why when where while if unless until although though since than as then to of in on at"
                + " for from with by about into onto over after before between through without under during against around like"),
            Numbers = Set("one two three four five six seven eight nine ten eleven twelve twenty thirty forty fifty sixty seventy eighty ninety hundred thousand million"
                + " billion half"),
            Titles = Set("mr mrs ms dr prof st"),
            Abbreviations = Set("vs etc e.g i.e jr sr inc ltd co u.s a.m p.m"),
            Pairs = Set("going to|want to|have to|has to|had to|need to|able to|used to|trying to|got to|out of|because of|kind of|sort of|lot of|lots of|instead of|such as"
                + "|as well|each other|no one|of course|right now|thank you|at least", '|'),
            Adjectives = List("al ic ous ive ful less ian ary ish 's"),
        };

        /// <summary>These may also stand for themselves: "I like that because ..."</summary>
        public static readonly HashSet<string> Alone = Set("you it her his that this these those all some any each both more most less least other another first last many");
    }
}
