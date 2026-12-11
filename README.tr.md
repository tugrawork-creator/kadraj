<p align="center"><img src="docs/icon.png" width="128" alt="Kadraj ikonu"></p>
<h1 align="center">Kadraj</h1>
<p align="center">Dahili editörü olan, ücretsiz ve yerel bir macOS ekran kaydedici.<br>
<a href="README.md">English</a></p>

<p align="center"><a href="https://kadraj.space"><img src="docs/demo.webp" width="1200" alt="Kadraj ile kaydedilip düzenlenmiş bir video: gradyan arka planın önünde bir tarayıcı penceresi, arama kutusuna otomatik zoom ve köşede kamera balonu"></a></p>

Kadraj ekranı, web kamerasını ve mikrofonu aynı anda kaydeder; ardından kaydı aynı uygulamada
düzenlemeni sağlar: imleci takip eden otomatik zoom'lar, yumuşatılmış imleç, tıklama dalgaları,
gradyan arka planlar ve kamera balonu. MP4 ya da GIF olarak dışa aktarır.

Swift ile, SwiftUI, ScreenCaptureKit ve AVFoundation üzerine yazıldı; üçüncü taraf bağımlılığı
yok ve macOS 26'nın Liquid Glass tasarım dilini kullanıyor. Arayüz Türkçe.

## Özellikler

- **Kayıt**: bir ekran ya da tek pencere; sistem sesi, web kamerası ve mikrofon birlikte
- **Otomatik zoom**: tıklamalarından üretilir; zaman çizelgesine elle zoom da eklenir
- **İmleç**: yumuşatma, boyutlandırma ve tıklama dalgaları
- **Düzenleme**: böl, kes, kırp, hız değiştir; tam geri al / yinele
- **Çerçeve**: 42 gradyan arka plan (mesh, pastel, koyu, klasik), film greni, kenar boşluğu,
  yuvarlak köşe, gölge, farklı en-boy oranları
- **Kamera balonu**: ekran yakınlaşırken yerinde kalır
- **Dışa aktarma**: 4K'ya kadar, 30 ya da 60 fps H.264 / HEVC MP4 veya GIF
- Kaydı durdurmak için genel kısayol ⌥⌘R; kayıtlar `~/Movies/Kadraj` altında durur

![Hazır arka planlar](docs/backgrounds.png)

## İndirme

[Son sürümden](https://github.com/tugrawork-creator/kadraj/releases/latest)
`Kadraj-<sürüm>-macos-arm64.zip` dosyasını indir (Apple Silicon, macOS 26+), zip'i aç ve
`Kadraj.app`'i Uygulamalar klasörüne taşı.

Uygulama Apple tarafından onaylanmış (notarized) değil, bu yüzden macOS ilk açılışı engeller.
Sistem Ayarları › Gizlilik ve Güvenlik'te **Yine de Aç**'a tıkla ya da şunu çalıştır:

```bash
xattr -dr com.apple.quarantine /Applications/Kadraj.app
```

## Gereksinimler

- macOS 26 veya üstü
- Kaynaktan derlemek için: Swift 6 araç zinciri — Xcode ya da yalnızca Command Line Tools (`xcode-select --install`)

## Kaynaktan derleme

```bash
git clone https://github.com/tugrawork-creator/kadraj.git && cd kadraj
./build.sh
open build/Kadraj.app
```

`build.sh` release derlemesi alır ve ad-hoc imzalı `build/Kadraj.app` paketini oluşturur.

### İzinler

İlk kayıtta macOS **Ekran ve Sistem Sesi Kaydı** iznini, kullanıyorsan **Kamera** ve
**Mikrofon** izinlerini ister. Sistem Ayarları › Gizlilik ve Güvenlik'ten izin ver, sonra
Kadraj'ı yeniden başlat.

Uygulama ad-hoc imzalı olduğu için macOS her derlemeyi yeni bir uygulama sayar: Ekran Kaydı
anahtarı açık görünmeye devam eder ama izin artık geçerli değildir. Yeniden derledikten sonra

```bash
tccutil reset ScreenCapture app.kadraj.studio
```

komutunu çalıştırıp izni yeniden ver. Kendi sabit sertifikanla imzalarsan (`build.sh` içindeki
`codesign --sign -` satırını değiştir) bu sorun yaşanmaz.

## Geliştirme

Kod haritası, render hattı ve tasarım sistemi kuralları [ARCHITECTURE.md](ARCHITECTURE.md)
dosyasında. Uygulamanın izin gerektirmeyen komut satırı geliştirme komutları da var:

```bash
BIN=build/Kadraj.app/Contents/MacOS/Kadraj
$BIN --make-sample /tmp/sample            # sentetik proje
$BIN --frame /tmp/sample 2 frame.png      # tek kare üret
$BIN --export /tmp/sample out.mp4 mp4 1080 60
```

## Durum

Kişisel bir proje, olduğu gibi paylaşılıyor. Otomatik test henüz yok; issue ve pull request'ler
memnuniyetle karşılanır.

## Lisans

[MIT](LICENSE)
