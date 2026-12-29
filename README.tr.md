<p align="center"><img src="docs/icon.png" width="128" alt="Kadraj ikonu"></p>
<h1 align="center">Kadraj</h1>
<p align="center">Windows ve macOS için ücretsiz oyun ve ekran kaydedici; yerel bir uygulama, düzenleyicisi de içinde.<br>
Kadraj'ı <a href="https://kadraj.space/tugra-avci">Tuğra Avcı</a> geliştiriyor · <a href="https://www.linkedin.com/in/tugravci/">LinkedIn</a> · <a href="https://x.com/growthtugra">X</a><br>
<a href="https://kadraj.space">kadraj.space</a> · <a href="README.md">English</a></p>

<p align="center"><a href="https://kadraj.space"><img src="docs/demo.webp" width="1200" alt="Kadraj ile kaydedilip düzenlenmiş bir video: gradyan arka planın önünde bir tarayıcı penceresi, arama kutusuna otomatik zoom ve köşede kamera balonu"></a></p>

Kadraj, oyununu ya da ekranını sesiyle, kameranla ve mikrofonunla birlikte kaydeder; videoyu da aynı uygulamada
bitirirsin. Oynarken istersen oyunun yalnızca son 15 ile 120 saniyesini saklar: güzel bir şey olunca tek kısayolla klibi
kaydedersin. Kameran açıksa düzenleyicideki tek düğme klibi Shorts, Reels ya da TikTok için dikey videoya çevirir; yüzün
üstte, oyun altta. Windows'ta kaydederken Twitch, YouTube ya da Kick'e canlı yayın da yapar.

Ders ve tanıtım videoları için tıkladığın yere otomatik zoom'lar, yumuşatılmış imleç, tıklama dalgaları, gradyan arka
planlar, balon olarak ya da ekranın yanında duran kamera, altyazılar ve söylediklerinin metni var: metinden bir cümle
silince o yer videodan da çıkar. Videonu MP4 ya da GIF olarak dışa aktarırsın.

Aynı proje dosyalarını kullanan iki yerel uygulama var. Karakterler, En İyi Anlar, ekran görüntüsü ve canlı yayın gibi bazı
özellikler yalnızca Windows'ta; aşağıda yanlarında yazıyor. Mac uygulaması Swift ile, SwiftUI,
ScreenCaptureKit ve AVFoundation üzerine yazıldı ve macOS 26'nın Liquid Glass tasarım dilini kullanıyor. Windows
uygulaması C# ile, Windows'un kendi getirdikleri üzerine yazıldı: WPF, Direct3D 11 ve Media Foundation.
İkisinin de üçüncü taraf bağımlılığı yok. Arayüz Türkçe ve İngilizce.

## Özellikler

![Windows'ta düzenleyici: çizilmiş bir oyunun önünde turuncu bir kedi, sağda altı karakter, altta bir işaretle iki zoom'un durduğu zaman çizelgesi](docs/editor-windows-tr.webp)

**Kayıt**

- Bir ekran ya da tek pencere; sistem sesi, web kamerası ve mikrofon birlikte
- Ya da ekran olmadan yalnızca kamera: kayıt sırasında kendini büyük görürsün
- **Oyun kaydı**: oyunun üstünde yalnızca küçük bir kayıt işareti durur, fare ve tuşlar izlenmez, kayıt sen isteyene
  kadar kütüphanede bekler
- **Klip**: oyunun yalnızca son 15 ile 120 saniyesini sakla, güzel bir şey olunca tek kısayolla kaydet (⌥⌘M, Windows'ta
  Ctrl+Alt+M). O ana kadar diske hiçbir şey yazılmaz. Windows'ta istersen bağırınca da klip alır: Kadraj yalnızca sesinin
  yüksekliğine bakar. Orada kısayola hemen yine basınca aynı klip uzar; her klip kaydolur olmaz açılıp bakılır, istersen
  panoya da konur
- Windows'ta **canlı yayın**: kaydederken Twitch, YouTube, Kick ya da başka bir RTMP adresine, istersen birkaçına birden,
  kayıttaki görünümle yayın yap. Kayıt her zamanki gibi kaydedilir; yayın koparsa kayıt sürer. Yayın anahtarı Windows'un
  kimlik kasasında durur
- Windows'ta **Yayın Kalkanı**: izleyicinin hangi programları göreceğini sen seçersin, ekranındaki her şeyin gerisi örtülür.
  Küçük **yayın masasında** gidenleri görür, bir programın görüntüsünü ya da sesini kapatırsın. **Twitch sohbeti** oyununun
  üstünde durur, yalnızca sen görürsün
- Windows'ta **Yönetmen**: kameran ya da karakterin yayında konuşunca büyür, oyun kızışınca köşesine çekilir, bağırınca öne
  çıkar. Bitmiş bir kayda da aynısını yapar. **Tekrar Göster** son dört saniyeyi izleyicine ağır çekimde bir kez daha
  gösterir. Yayın bitince Kadraj kaydın güzel anlarını kendisi arar
- Windows'ta **ekran görüntüsü**, Ctrl+Alt+F ile, istersen ayarlayıp Print Screen ile: bir alan, bir pencere ya da bütün ekran; tam ekran
  oyunda hiç sormadan. Üstüne ok, çerçeve, yazı ve arka plan koy ya da bir yeri geri gelmeyecek biçimde gizle. Oyunun son
  saniyelerini saklarken geç bastıysan önceki beş saniyeden bir kare seç
- Duraklat, sürdür; aralar videoda yer almaz
- Kaydederken **bir anı işaretle** (⌥⌘M, Windows'ta Ctrl+Alt+M), düzenleyicide yeniden bul: işaretten işarete geç ya da
  yalnızca çevrelerini tut
- Tek kısayol kaydı her yerden durdurur, yenisini aynı ayarlarla başlatır: ⌥⌘R, Windows'ta Ctrl+Alt+R
- Çökme ya da elektrik kesintisiyle yarım kalan kayıt, son birkaç saniyesi dışında kurtarılabilir

**Düzenleme**

- İstersen **Claude senin yerine kurgular**: [kendi Claude'una](#claude-ile-kurgu) “son kaydımı bir dakikaya indir” yaz.
  Kurgusu kütüphanene yeni bir kayıt olarak gelir, seninki olduğu gibi kalır
- Windows'ta **En İyi Anlar**: Kadraj uzun bir kaydın güzel yerlerini işaretlerinden, bağırdığın yerlerden, ekranda bir anda
  beliren yazılardan ve oyunun sesinden bulur. Klip yap, birleştir ya da bir dakikalık özet iste. Hepsi bilgisayarında olur
- Windows'ta **Bin Deneme**: bir oyunda aynı yeri geçmek için yaptığın denemelerden birini göster, Kadraj öbürlerini arar ve
  hepsinin aynı anda başladığı bir film yapar. Biten söner, sonuncusu ekranı kaplar
- **Başka yerden gelen videolar** da düzenlenir: MP4 ya da MOV, Windows'ta MKV dosyasını da aç ya da kütüphanenin
  üstüne bırak. Dosyanın kendisi olduğu gibi kalır
- **Otomatik zoom** tıklamalarından üretilir; zaman çizelgesine elle zoom da eklenir
- **Boş anları**, yani hiçbir şeyin kımıldamadığı ve kimsenin konuşmadığı yerleri senin için bulur: hepsini birden
  hızlandır ya da kes
- Kamera kaydında **sustuğun yerleri** yalnızca sesinden bulur. Bir susmanın en az ne kadar süreceğini sen seçersin
- **Maskeler** kimsenin görmemesi gerekeni istediğin süre boyunca bulanıklaştırır, piksellere böler ya da örter. Windows'ta
  **Özel Bilgileri Bul** e-posta, telefon ve kart numarası arayıp örter; kaçırabilir, videoyu yine kendin izle
- Windows'ta her programın sesi ayrı durur: müziği sonradan çıkar, oyunu bırak
- **Kırpma** kaydın yalnızca önemli yerini gösterir
- Bastığın **klavye kısayolları** videoda tuş olarak görünebilir. Yalnızca kısayollar; yazdıkların asla, o da kayıttan
  önce açarsan
- **İmleç**: yumuşatma, boyutlandırma ve tıklama dalgaları
- Böl, kes, uçlarını kısalt, hızını değiştir; tam geri al / yinele

**Metin**

- Söylediklerin yazıya dökülür. **Bir cümleyi sil, videodan da çıksın**. Uzun duraklamaları ve “şey” gibi sözleri Kadraj
  senin için bulur: istediklerini seç, hepsini birden kes
- **Bu iş bilgisayarında olur ve ücretsizdir**: Windows'ta Türkçe ve İngilizce, bak: [Yazıya dökme](#yazıya-dökme). Mac'te
  bunu macOS ya da kendi hesabınla wiro.ai yapar
- **Altyazı**: Windows'ta on iki hazır stil var, yazı tipini, renkleri ve hareketi kendin de seçersin; Mac'te dört stil var.
  O an söylenen söz öne çıkabilir. Altyazı videonun yanında `.srt` dosyası olarak da çıkar
- Windows'ta tek düğmeyle **hazır klip**: Kadraj kaydın en iyi anını bulur, dikey yapar ve altyazısını ekler; hesap gerekmez
- YouTube için söylediklerinden **başlık, açıklama ve bölüm** önerileri: Windows'ta ChatGPT ya da Claude hesabınla, Mac'te
  Wiro ile

**Görünüm**

- **Kamera** görüntünün istediğin yerinde bir balon olur, ekranın yanına, üstüne ya da altına geçer ya da tek başına
  görünür. Videonun her bölümü başka türlü olabilir; birinden ötekine yumuşakça geçilir
- Windows'ta **kamera yerine karakter**: kedi, tilki, robot, kurbağa, hayalet ya da kuru kafa senin sesinle konuşur, fareni ya da
  oyunu izler; kayıtta da yayında da. Eski bir kayda sonradan ekle ya da kendi PNG resimlerini kullan
- **Yüz üstte, oyun altta**: tek düğmeyle oyundan Shorts, Reels ya da TikTok için dikey klip çıkar. Kameran
  yayınlardaki gibi zaten görüntünün içindeyse Kadraj onu arar
- 42 gradyan arka plan (mesh, pastel, koyu, klasik), düz renk, görsel ya da **kaydın kendisi, büyütülmüş ve bulanık**:
  yatay bir kaydın dikey videoda boş bıraktığı yerleri doldurur. Film greni, kenar boşluğu, yuvarlak köşe, gölge, farklı
  en-boy oranları
- **Stiller** bütün görünümü bir adla saklar, başka kayıtlara tek tıkla uygular; sekizi hazır gelir

**Dışa aktarma**

- 4K'ya kadar, 30 ya da 60 fps H.264 / HEVC MP4 veya GIF
- Windows'ta **Discord için Kopyala**: klibi 10, 20, 50 ya da 100 MB'a sığdırıp panoya koyar. Dışa aktarırken de dosya
  boyutuna sınır koyabilirsin
- Telefon için dikey videolar, gösterdikleri bölüm daha dar olsa da 1080 × 1920 (9:16) ya da 1080 × 1350 (4:5) çıkar

![Hazır arka planlar](docs/backgrounds.png)

## İndirme

### macOS

[`Kadraj-macos-arm64.zip`](https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-macos-arm64.zip)
dosyasını indir (Apple Silicon, macOS 26 ve üstü), zip'i aç ve `Kadraj.app`'i Uygulamalar klasörüne taşı.

Uygulama Apple tarafından onaylanmış (notarized) değil, bu yüzden macOS ilk açılışı engeller:

1. Kadraj'ı bir kez aç. Çıkan uyarıda **Bitti**'ye bas (Çöp Sepeti'ne taşıma).
2. Sistem Ayarları › Gizlilik ve Güvenlik'i aç, en alta in, **Yine de Aç**'a tıkla. Çıkan ikinci
   uyarıda da **Yine de Aç**'ı seç ve Mac parolanı gir. Ayarlardaki düğme ancak ilk denemeden sonra
   görünür.

Ya da şunu çalıştır:

```bash
xattr -dr com.apple.quarantine /Applications/Kadraj.app
```

macOS ilk kayıttan önce **Ekran ve Sistem Sesi Kaydı** iznini, kamera ve mikrofon seçtiysen
**Kamera** ve **Mikrofon** izinlerini de ister. Klavye kısayollarını göstermek için **Giriş İzleme** izni gerekir.
Sistem Ayarları › Gizlilik ve Güvenlik'ten izin ver, sonra Kadraj'ı yeniden başlat.

### Windows

[Kadraj'ı Microsoft Store'dan yükle](https://apps.microsoft.com/detail/9PM8FCLDHMRZ). Paketi Microsoft imzalar, bu yüzden
uyarı çıkmaz; yeni sürümleri de Store getirir.

Ya da [`Kadraj-windows-x64.zip`](https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-windows-x64.zip)
dosyasını indir, zip'i aç ve `Kadraj.exe`'yi çalıştır.

İkisi için de Windows 11 ya da Windows 10 sürüm 2004 ve üstü (64 bit) gerekir. Windows'un “N” sürümlerine önce
**Medya Özellik Paketi**'ni ekle (Ayarlar › İsteğe bağlı özellikler); eksikse Kadraj söyler.

Zip'teki dosya paralı bir sertifikayla imzalı değil, bu yüzden Windows bilgisayarını koruduğunu söyleyebilir: **Ek bilgi**'ye,
sonra **Yine de çalıştır**'a tıkla. Akıllı Uygulama Denetimi açıksa Windows, güvenli olduğundan emin olamadığı
imzasız uygulamaları engeller, bu dosya da bunlardan biri olabilir; tek bir uygulamaya ayrıca izin veremezsin. O zaman
Store'dakini yükle.

Zip'teki Kadraj ardından kendini kurmayı önerir. Yönetici izni gerekmez: kendini senin programlar klasörüne kopyalar ve Başlat
menüsüne ekler. Kurmadan da çalışır.

### Güncelleme

Mac'teki ve zip'ten kurduğun Kadraj, yeni sürüm çıkınca haber verir.

- **macOS**: önce Kadraj'dan çık (menü çubuğundaki simge › **Kadraj'dan Çık**), sonra yeni Kadraj'ı eskisinin üzerine
  taşı. macOS her yeni sürümün ilk açılışını yeniden engeller: yukarıdaki iki adımı yinele. Ekran kaydı izni açık
  göründüğü hâlde çalışmıyorsa Sistem Ayarları › Gizlilik ve Güvenlik › Ekran ve Sistem Sesi Kaydı listesinden Kadraj'ı
  eksi (−) düğmesiyle silip yeniden ekle. Wiro kullanıyorsan macOS her güncellemeden sonra bir kez, Kadraj'ın Anahtar
  Zinciri'ndeki anahtarını kullanmasına izin verip vermediğini sorar; Mac parolanla izin ver.
- **Windows**: Store'dan yüklediğin Kadraj'ı Store günceller. Zip'i kullanıyorsan yeni `Kadraj.exe`'yi aç; kurulu
  olanın yerine geçmeyi önerir. Kadraj'ı kurmadan kullanıyorsan yenisi açık olan eskisini kapatır ve onun yerine açılır.

### Kaldırma

- **macOS**: `Kadraj.app`'i Çöp Sepeti'ne taşı. Wiro'yu bağladıysan önce Kadraj'da bağlantısını kaldır; yoksa anahtar
  Anahtar Zinciri'nde kalır.
- **Windows**: Ayarlar › Uygulamalar › Yüklü uygulamalar › Kadraj › **Kaldır**. Yalnızca Store'dakini kullanıyorsan ya da
  Kadraj'ı kurmadan kullanıyorsan önce **Yapay Zekâ** sekmesinde modelin adı › **Hesapları Yönet…** altında **Bağlantıyı
  Kaldır**'a bas, yayın anahtarlarını sil ve **Asla görünmesin** listeni boşalt; yoksa anahtarların ve listen Windows'un
  Kimlik Bilgileri Yöneticisi'nde kalır. Kadraj'ı hiç kurmadıysan `%LOCALAPPDATA%\Kadraj` klasörünü de sil: ayarların orada,
  yazıya dökmek için inen dosyalar da içindeki `speech` klasöründe.

Kayıtların iki durumda da bilgisayarında kalır.

### Yazıya dökme

**Windows**'ta bunu Kadraj kendisi yapar, Türkçe ve İngilizce. Ücretsizdir, hesap istemez, sesin bilgisayarından çıkmaz. Bir
dili ilk kullandığında bu deponun sürümlerinden bir dosya iner: Türkçe için 35 MB, İngilizce için 105 MB. Sonrasında internet
gerekmez. Hata yapabilir; yanlış yazılan sözleri **Yazı** sekmesinde düzeltirsin.

**Mac**'te macOS yazıya döker, o da ücretsizdir. Orada daha az hata istersen [wiro.ai](https://wiro.ai) da yapabilir. Bu iş
oradaki kendi hesabında yapılır ve ücretini Wiro'ya sen ödersin. Kadraj bundan pay almaz ve şirketle bir bağı yoktur.

1. **API Key Only (Simple)** ve **Full Access** seçenekleriyle [bir proje aç](https://wiro.ai/panel/project/new).
2. [Bakiye ekle](https://wiro.ai/panel/wallet/deposit/credit-card). Wiro'ya şu an en az 20 $ yüklenebiliyor; bir saatlik
   konuşma yaklaşık 0,15 $ tutar.
3. Düzenleyicide **Yazı**'yı aç, orada **Wiro**'yu seç ve projenin API anahtarını yapıştır.

Kadraj önce yaklaşık tutarı gösterir ve sen düğmeye basmadan hiçbir şey göndermez. Anahtar Mac'inin Anahtar Zinciri'nde
durur.

### Claude ile kurgu

Ne istediğini yaz, [Claude](https://claude.ai) kurgulasın. Kayıtta ne söylendiğini ve nereye tıklandığını okur, önemli
anlara bakar, sonra düzenleyicide senin yapacağını yapar: keser, kamerayı taşır, yakınlaştırır, kırpar, altyazı ekler,
kimsenin görmemesi gerekeni örter. Sonuç, kütüphanende ayrı bir kayıttır. Onu elle düzenlemeye devam edebilirsin; asıl
kayıt hiç değişmez.

1. **Claude'a Bağla…**'yı seç: Mac'te Kadraj menüsünde, Windows'ta kütüphanedeki ••• menüsünde.
2. **Claude uygulaması** için Kadraj bir uzantı hazırlar, kurulumunu orada onaylarsın. **Claude Code** için bir komut
   kopyalar, onu terminalde çalıştırırsın.
3. Yeni bir sohbet aç ve “son kaydımı bir dakikaya indir” ya da “işaretlediğim anlardan dikey bir video yap” gibi bir şey
   yaz.

Kendi Claude hesabın gerekir. Kadraj'ın, Claude'u yapan Anthropic ile bir bağı yoktur. MCP (Model Context Protocol)
konuşan başka programlar da aynı araçları kullanabilir: `Kadraj mcp` komutunu başlatırlar.

### Gizlilik

Kayıtların bilgisayarında, `~/Movies/Kadraj` ya da `Videolar\Kadraj` klasöründe, ekran görüntülerin `Resimler\Kadraj`
klasöründe durur; Kadraj hiçbir veri toplamaz. İnternete yalnızca şunlar için çıkar:

- Günde en fazla bir kez GitHub'a yeni sürüm olup olmadığını sorar; Microsoft Store'daki hiç sormaz. Bunu **Güncellemeleri Otomatik Denetle** ile
  kapatabilirsin: Mac'te Kadraj menüsünde, Windows'ta kütüphanedeki ••• menüsünde.
- Windows'ta yazıya dökersen söylediklerin bilgisayarından çıkmaz. Kadraj her dil için, düğmeye ilk bastığında, GitHub'dan bir
  dosya indirir.
- Mac'te Wiro hesabınla yazıya dökersen videoda kalan bölümlerin mikrofon sesi ve bunun için yazdığın özel adlar wiro.ai'ya
  gider; görüntü asla gitmez. Metin gelince ses oradan silinir; anahtarının buna izni yoksa bir ay kalır. YouTube
  önerileri için metin gider. Yazdığın adlar ve metin, Wiro hesabındaki iş listesinde kalır.
- Claude'u bağlarsan Kadraj bunun için de internete çıkmaz: bilgisayarındaki Claude programı gerekeni Kadraj'dan ister ve
  senin hesabınla Claude'a gönderir. Bunlar kayıtlarının listesi, üstünde çalıştığı kaydın metni, tıklamaları, kısayolları
  ve işaretleri, bir de resimleridir. Video ve ses dosyaların hiçbir zaman gitmez.
- Windows'ta canlı yayın açarsan görüntü ve ses seçtiğin servislere gider. Twitch sohbetini açarsan Kadraj, adını
  yazdığın kanalın sohbetini konuk olarak okur.
- Windows'ta düzenleyicinin **Yapay Zekâ** sekmesini kullanırsan Kadraj internete kendisi çıkar ve senin hesabınla OpenAI
  ya da Anthropic ile konuşur: yazdığın istek, açık kaydın adı, tarihi, metni ve kurgusu, kendi yaptığın karakterlerin
  adları, kaydın işaretleri, tıklamaları ve kısayolları, farenin yeri, sesin nerede yükseldiği, bir de modelin istediği
  anların resimleri gider. Video ve ses dosyaların gitmez. YouTube önerileri için yalnızca metin gider. O sekmede **Kadraj
  Yapsın** altında duranlar bilgisayarında olur, hiçbir yere bir şey gitmez.
- Mac yazıya dökmeyi kendisi yaparsa hiçbir şey dışarı çıkmaz. macOS bir dilin dosyalarını Apple'dan bir kez alır.

## Kaynaktan derleme

### macOS

macOS 26 ve Swift 6 araç zinciri gerekir: Xcode ya da yalnızca Command Line Tools (`xcode-select --install`).

```bash
git clone https://github.com/tugrawork-creator/kadraj.git && cd kadraj
./build.sh
open build/Kadraj.app
```

`build.sh` release derlemesi alır ve ad-hoc imzalı `build/Kadraj.app` paketini oluşturur. Bu yüzden macOS her derlemeyi
yeni bir uygulama sayar: Ekran Kaydı anahtarı açık görünmeye devam eder ama izin artık geçerli değildir. Yeniden
derledikten sonra

```bash
tccutil reset ScreenCapture app.kadraj.studio
```

komutunu çalıştırıp izni yeniden ver. Kendi sabit sertifikanla imzalarsan bu sorun yaşanmaz:

```bash
KADRAJ_SIGN_IDENTITY="sertifikanın adı" ./build.sh
```

### Windows

Kurman gereken bir şey yok. `build.cmd`, Windows'un içinde gelen C# derleyicisini kullanır ve birkaç saniye sürer:

```bat
git clone https://github.com/tugrawork-creator/kadraj.git
cd kadraj
windows\build.cmd
windows\build\Kadraj.exe
```

## Geliştirme

Kod haritası, render hattı ve tasarım sistemi kuralları [ARCHITECTURE.md](ARCHITECTURE.md) dosyasında, Windows
uygulamasınınkiler [windows/ARCHITECTURE.md](windows/ARCHITECTURE.md) dosyasında. İki uygulamanın da pencere ve izin
gerektirmeyen komut satırı geliştirme komutları var. Mac'te bunlar yalnızca onlarla derlenen uygulamada bulunur:

```bash
KADRAJ_TOOLS=1 ./build.sh
BIN=build/Kadraj.app/Contents/MacOS/Kadraj
$BIN --make-sample /tmp/sample            # sentetik proje
$BIN --frame /tmp/sample 2 frame.png      # tek kare üret
$BIN --export /tmp/sample out.mp4 mp4 1080 60
```

Her gönderilen değişiklik GitHub'ın makinelerinde derlenir ve sınanır. Uygulamalar orada gerçek pencereleri kaydeder,
düzenler, dışa aktarır, kendi arayüzlerini kullanır ve birbirlerinin projelerini açıp görüntüleri karşılaştırır.

## Durum

[Tuğra Avcı](https://www.linkedin.com/in/tugravci/)'nın kişisel projesi, olduğu gibi paylaşılıyor. Issue ve pull request'ler memnuniyetle karşılanır. Windows'ta Kadraj
beklenmedik bir sorun bildirirse ayrıntısı `%LOCALAPPDATA%\Kadraj\log.txt` dosyasındadır. Issue'ya eklemeden önce göz
at, içinde klasör adları geçebilir. Yalnızca Store'dakini kullanıyorsan dosya, `%LOCALAPPDATA%\Packages` altında
Kadraj'ın klasöründe, `LocalCache\Local\Kadraj` içindedir.

## Lisans

[MIT](LICENSE)

Kadraj'ın Windows'ta konuşmayı yazıya dökmek için indirdiği modelleri başkaları eğitti, lisansları da ayrı. İkisi de Kadraj
için ONNX'in daha eski bir sürümüne çevrildi (`scripts/speech_model.py`), ağırlıkları aynı.

- Türkçe: ufakai'nin [ufakzeka-kulak](https://huggingface.co/ufakai/ufakzeka-kulak) modeli, [Apache License 2.0](docs/licenses/Apache-2.0.txt)
- İngilizce: NVIDIA'nın [Parakeet TDT-CTC 110M](https://huggingface.co/nvidia/parakeet-tdt_ctc-110m) modeli,
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)'in paketlediği hâliyle

Uygulamadaki yazı tipi [Manrope](https://github.com/sharanda/manrope). Altyazılar için Windows'ta Kadraj'la şunlar da gelir: Anton, Bangers, Barlow
Condensed, Bebas Neue, Kanit, Montserrat, Pixelify Sans, Poppins, Russo One (hepsi Manrope gibi [SIL Open Font License](windows/res/fonts/OFL.txt) ile) ve
Luckiest Guy (Apache License 2.0). Kime ait oldukları [licenses.txt](windows/res/licenses.txt) dosyasında yazar; uygulama bunu Kadraj Hakkında > Lisanslar'da gösterir.
