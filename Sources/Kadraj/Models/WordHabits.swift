import Foundation

/// Which words of a language belong together, so that no line of the subtitles ends between them. Words are compared as
/// `Letters.plain` returns them. The same lists as in WordHabits.cs.
struct WordHabits {
    var isTurkish = false
    var isEnglish = false
    /// Belongs to the word before it: "için", "gibi", "up"
    var left: Set<Units> = []
    /// Belongs to the word behind it: "bir", "çok", "the"; `strongRight`: more than anything else
    var right: Set<Units> = []
    var strongRight: Set<Units> = []
    /// Begins something new, so a line may well end before it: "ama", "because"
    var opening: Set<Units> = []
    /// Something is complete with it, so a line may well end behind it: "sonra", "için"
    var closing: Set<Units> = []
    var numbers: Set<Units> = []
    /// A full stop behind these is not the end of a sentence: "Dr." never, "No." only if a pause follows.
    var titles: Set<Units> = []
    var abbreviations: Set<Units> = []
    /// Two words that are one
    var pairs: Set<Units> = []
    /// Endings of adjectives: the noun follows.
    var adjectives: [Units] = []

    static func of(_ language: String) -> WordHabits {
        language == "tr" ? turkish : language == "en" ? english : WordHabits()
    }

    private static func list(_ words: String, separator: Character = " ") -> [Units] {
        words.split { $0 == separator || $0 == "\n" }.map { Array($0.utf16) }
    }

    private static func set(_ words: String, separator: Character = " ") -> Set<Units> {
        Set(list(words, separator: separator))
    }

    /// "ve", "or": the last part of an enumeration follows.
    static let and = set("and or ve veya")

    // MARK: Turkish

    private static let turkish: WordHabits = {
        var h = WordHabits()
        h.isTurkish = true
        h.left = set("""
            ile için gibi kadar göre önce sonra beri dek değin doğru karşı rağmen karşın dolayı ötürü itibaren üzere
            diye birlikte beraber boyunca hakkında dair ait yüzünden sayesinde nedeniyle sebebiyle tarafından üzerinde
            üzerine üzerinden altında altına içinde içine içinden arasında arasına dışında önünde önüne arkasında
            arkasına yanında yanına sırasında esnasında halinde yerine ilgili bile dahi ilişkin yönelik diyen denen
            denilen adlı isimli benzeri ise iken idi imiş değil değildi değilse var yok varsa yoksa vardı yoktu lazım
            gerek gerekiyor gerekir gerekli şey şeyi şeyler şeyleri
            """)
        h.right = set("""
            ve veya yahut ya ama fakat ancak lakin çünkü zira oysa hem eğer şayet yani hatta bir bu şu o her hiç
            hiçbir bazı birkaç birçok tüm bütün aynı diğer öbür başka böyle şöyle öyle en daha çok pek gayet oldukça
            hangi kaç ne nasıl neden niye niçin ilk son tek yeni eski büyük küçük genel uzun kısa özel güzel gerçek
            önemli iyi kötü farklı geniş ana toplam yaklaşık sadece yalnızca tam neredeyse benim senin onun bizim
            sizin onların bunun şunun kimin satın sayın bay bayan
            """)
        h.strongRight = set("bir bu şu o her hiçbir en sayın")
        h.opening = set("""
            ve veya yahut ya ama fakat ancak lakin çünkü zira oysa oysaki halbuki hem eğer şayet yani mesela örneğin
            ayrıca böylece dolayısıyla üstelik hatta yoksa
            """)
        h.closing = set("""
            ki için gibi kadar göre önce sonra beri dek değin rağmen karşın dolayı ötürü itibaren üzere diye ile
            birlikte beraber boyunca hakkında yüzünden sayesinde nedeniyle sebebiyle tarafından üzerinde üzerine
            altında içinde arasında dışında önünde arkasında yanında sırasında esnasında olarak
            """)
        h.numbers = set("""
            iki üç dört beş altı yedi sekiz dokuz on yirmi otuz kırk elli altmış yetmiş seksen doksan yüz bin milyon
            milyar yarım çeyrek
            """)
        h.titles = set("dr prof doç yrd av sn")
        h.abbreviations = set("no vb vs vd örn bkz tel cad sok mah apt ltd şti")
        h.pairs = set("""
            gelmiş geçmiş|aşağı yukarı|er geç|iyi kötü|az çok|üst üste|yan yana|arka arkaya|art arda|peş peşe
            karşı karşıya|ister istemez|ne yazık|ne kadar|kim bilir|hiç kimse|hiç değilse
            """, separator: "|")
        h.adjectives = list("al el lı li lu lü sız siz suz süz daki deki taki teki")
        return h
    }()

    /// These are a part of the word before them, only written apart.
    static let attached = set("""
        de da ki mi mı mu mü miyim mıyım muyum müyüm misin mısın musun müsün miyiz mıyız muyuz müyüz misiniz mısınız
        musunuz müsünüz midir mıdır mudur müdür miydi mıydı muydu müydü miydim miydik mıydım mıydık miymiş mıymış
        muymuş müymüş
        """)
    /// "sonra" and "önce" belong to these: "iki gün sonra"
    static let times = set("saniye dakika saat gün hafta ay yıl sene süre daha az hemen biraz")
    /// Verbs that make one out of a noun: "yardım etmek"
    static let helpers = set("et ol olan yap")
    static let helperBeginnings = list("""
        eden ediyo edece edelim edebil edemi edeme eder edin edil edip etti etme etmi etse etsi oldu olaca olabil olur
        oluyo olmak olmas olmaz olmuş olmad olsa olsu olup olarak yaptı yapıyo yapaca yapabil yapal yapar yapmak
        yapmış yapıp
        """)
    /// What ends with one of these is complete: "açınca", "geliyorum"
    static let verbEndings = list("""
        arak erek ınca ince unca ünce ıp ip up üp ken dıkça dikçe dukça dükçe madan meden yor yorum yorsun yoruz
        yorsunuz yorlar acağım eceğim acağız eceğiz acaksın eceksin acaksınız eceksiniz acaklar ecekler
        """)
    /// "geldiği": the noun follows, unless it has an ending of its own ("geldiğinde").
    static let participles = list("dığ diğ duğ düğ tığ tiğ tuğ tüğ")
    static let cases = list("ını ini unu ünü ına ine una üne ında inde unda ünde ından inden undan ünden")
    static let owners = list("nın nin nun nün")
    static let owned = list("sı si su sü")

    // MARK: English

    private static let english: WordHabits = {
        var h = WordHabits()
        h.isEnglish = true
        h.left = set("up out off down away back too else enough ago me him us them be been")
        h.right = set("""
            a an the my your his her its our their this that these those some any every each no and but or nor so
            because which who whose when where while if unless until although though since than as to of in on at for
            from with by about into onto over after before between through without under during against around i you
            he she it we they i'm you're he's she's it's we're they're i've you've we've they've i'll you'll he'll
            she'll it'll we'll they'll i'd you'd we'd they'd am is are was were be been being have has had do does did
            will would can could shall should may might must let let's not don't doesn't didn't can't couldn't won't
            wouldn't isn't aren't wasn't weren't shouldn't haven't hasn't hadn't very really more most less least too
            how what new other another same such own first last next few many several both good great big small old
            high little main best upon among near across per
            """)
        h.strongRight = set("a an the my your his its our their some any every each no mr mrs ms dr prof")
        h.opening = set("""
            and but or nor so because that which who whom whose how what why when where while if unless until although
            though since than as then to of in on at for from with by about into onto over after before between
            through without under during against around like
            """)
        h.numbers = set("""
            one two three four five six seven eight nine ten eleven twelve twenty thirty forty fifty sixty seventy
            eighty ninety hundred thousand million billion half
            """)
        h.titles = set("mr mrs ms dr prof st")
        h.abbreviations = set("vs etc e.g i.e jr sr inc ltd co u.s a.m p.m")
        h.pairs = set("""
            going to|want to|have to|has to|had to|need to|able to|used to|trying to|got to|out of|because of|kind of
            sort of|lot of|lots of|instead of|such as|as well|each other|no one|of course|right now|thank you|at least
            """, separator: "|")
        h.adjectives = list("al ic ous ive ful less ian ary ish 's")
        return h
    }()

    /// These may also stand for themselves: "I like that because ..."
    static let alone = set("""
        you it her his that this these those all some any each both more most less least other another first last many
        """)
}
