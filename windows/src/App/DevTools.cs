using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// Commands for development and for the automatic tests, run as "Kadraj.exe --command ...". Their output is Turkish,
    /// like that of the Mac version.
    /// </summary>
    static class DevTools
    {
        /// <summary>Set for a test of the windows that already is on its own desktop, or that has to run on the one that everybody sees</summary>
        const string TestDesktop = "KADRAJ_TEST_DESKTOP";
        /// <summary>These record the screen, so they need the one that everybody sees.</summary>
        static readonly string[] recordsScreen = { "--ui-test", "--ui-game" };

        public static int Run(string[] a)
        {
            int? apart = RunApart(a[0]);
            if (apart.HasValue) return apart.Value;
            StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.AutoFlush = true;
            Console.SetOut(a[0].StartsWith("--ui-") ? (TextWriter)new Watchdog(output, 120000) : output);
            PretendDevice.IsAllowed = true;
            try
            {
                switch (a[0])
                {
                    case "--make-sample": return SampleTools.Make(a[1]);
                    case "--frame": return DrawFrame(a[1], Number(a[2]), a[3], a.Length > 4 ? (int)Number(a[4]) : 1920);
                    case "--timeline": return PrintTimeline(a[1], a.Length > 2 ? Number(a[2]) : 0.1);
                    case "--export": return Export(a);
                    case "--cancel-test": return CancelExports(a[1], a.Length > 2 ? (int)Number(a[2]) : 40);
                    case "--compare": return Compare(a[1], a[2]);
                    case "--json": return RewriteProject(a[1], a[2]);
                    case "--backgrounds": return ShowBackgrounds(a[1]);
                    case "--claude-extension":
                        Kadraj.Claude.Introduction.WriteExtension(a[1]);
                        Console.WriteLine(Kadraj.Claude.Introduction.CommandLine);
                        return 0;
                    case "--live-zoom": return LiveTest.ZoomCheck();
                    case "--live-evil": return LiveEvilTest.Run();
                    case "--chat-test": return ChatTest.Run();
                    case "--sounds-test": return SoundsTest.Run(a[1]);
                    case "--sounds-play": return SoundsTest.Play(Number(a[1]), Number(a[2]), a.Length > 3 ? a[3] : null);
                    case "--chat-read": return ChatTest.Read(a[1], a.Length > 2 ? (int)Number(a[2]) : 15);
                    case "--quit-other":
                        // Asks the Kadraj that runs with the same library to quit, as an update does; not while it records.
                        Console.WriteLine(KadrajApp.QuitOther(10000) ? "kapandı" : "hâlâ açık");
                        return 0;
                    case "--live-test":
                        LiveTest.TrustTestServer();
                        double behind = Array.IndexOf(a, "delay") > 0 ? 1.5 : 0;
                        bool isShielded = Array.IndexOf(a, "shield") > 0;
                        if (Array.IndexOf(a, "session") > 0) return LiveTest.RunSession(a[1], a.Length > 2 ? (int)Number(a[2]) : 10, a.Length > 3 && a[3] != "session" ? a[3] : "test", Path.GetFullPath("livesession"), null, behind, isShielded);
                        if (Array.IndexOf(a, "character") > 0) return LiveTest.RunSession(a[1], a.Length > 2 ? (int)Number(a[2]) : 10, a.Length > 3 && a[3] != "character" ? a[3] : "test", Path.GetFullPath("livesession"),
                            Array.IndexOf(a, "own") > 0 ? LiveTest.Drawn(Path.GetFullPath("livesession")) : new CharacterStyle { HasCard = Array.IndexOf(a, "cutout") < 0 }, behind, isShielded);
                        if (Array.IndexOf(a, "scene") > 0) return LiveTest.RunScene(a[1], a.Length > 2 ? (int)Number(a[2]) : 10, a.Length > 3 && a[3] != "scene" ? a[3] : "test");
                        return LiveTest.Run(a[1], a.Length > 2 ? (int)Number(a[2]) : 10, a.Length > 3 ? a[3] : "test");
                    case "--media-test": return MediaTest.Run(a[1]);
                    case "--replay-test": return ReplayTest.Run(a[1]);
                    case "--guard-test": return GuardTest.Run(a[1]);
                    case "--reaction-test": return ReactionTest.Run();
                    case "--direct": return DirectorTest.Direct(a[1]);
                    case "--attempts-test": return AttemptTest.Run(a[1]);
                    case "--attempts": return AttemptTest.Try(a[1], Number(a[2]), a[3], a.Length > 4 ? Number(a[4]) : 1);
                    case "--cost-game": return CostTest.Play(Number(a[1]));
                    case "--cost-test": return CostTest.Run(a.Length > 1 ? (int)Number(a[1]) : 2, a.Length > 2 ? Number(a[2]) : 7);
                    case "--live-replay": return LiveReplayTest.Run(a.Length > 1 ? a[1] : null);
                    case "--director-test": return DirectorTest.Run(a.Length > 1 ? a[1] : null);
                    case "--reactions": return ReactionTest.Listen(a[1], a.Length > 2 ? Number(a[2]) : 30);
                    case "--highlights": return HighlightTest.Show(a[1]);
                    case "--highlight-test": return HighlightTest.Run();
                    case "--fit-test": return FitTest.Run(a[1]);
                    case "--character-test": return CharacterTest.Run();
                    case "--character": return CharacterTest.Show(a[1], a.Length > 2 ? a[2] : null);
                    case "--character-voice": return CharacterTest.Listen(a[1], a[2], a.Length > 3 && a[3] != "-" ? a[3] : null, a.Length > 4 ? Number(a[4]) : 0);
                    case "--shot-test": return ShotTest.Run();
                    case "--shield-test": return ShieldTest.Run(a.Length > 1 ? a[1] : null, a.Length > 2 ? a[2] : null);
                    case "--shield-read": return ShieldTools.Read(a[1], a.Length > 3 ? Number(a[3]) : 1, a[2]);
                    case "--shield-windows": return ShieldTools.Windows();
                    case "--shield-cover": return ShieldTools.Cover(a[1], a[2], a.Skip(3));
                    case "--shield-film": return ShieldTools.Search(a[1], a.Length > 2 ? Number(a[2]) : 1, a.Length > 3 ? a[3] : null);
                    case "--shield-scrolls": return ShieldTest.Scrolls((int)Number(a[1]), (int)Number(a[2]));
                    case "--shield-find": return ShieldTools.Find(a[1], a[2], a.Length > 3 ? a[3] : null, a.Length > 4 ? Number(a[4]) : 1);
                    case "--own-windows": return OwnWindowsTest.Run(a[1]);
                    case "--shield-desk": return ShieldDeskTest.Run(a[1]);
                    case "--shield-actor": return ShieldDeskTest.Act(a[1]);
                    case "--face-test": return FaceTest.Run(a[1]);
                    case "--encoder-test": return MediaTest.RunEndings(a.Length > 1 ? (int)Number(a[1]) : 200);
                    case "--media-info": return MediaTest.Inspect(a[1]);
                    case "--film": return OpenFilm(a[1], a[2]);
                    case "--capture-test":
                        return CaptureTest.Run(a[1], Array.IndexOf(a, "mouse") > 0, a.Length > 2 && a[2] != "mouse" && a[2] != "pointer" ? (int)Number(a[2]) - 1 : 0,
                            Array.IndexOf(a, "pointer") > 0);
                    case "--session-test": return SessionTest.Run(a[1]);
                    case "--recycle-test": return RecycleTest.Run(a[1]);
                    case "--session-crash": return SessionTest.RecordForever(a[1], a.Length > 2 ? a[2] : "");
                    case "--camera-test": return SessionTest.RunAlone(a[1]);
                    case "--devices": return ListDevices();
                    case "--capture-check": return CaptureCheck.Run();
                    case "--capture-lost": return CaptureTest.Lost(a[1]);
                    case "--display-away": return CaptureTest.Away(a[1]);
                    case "--capture-sizes": return CaptureCheck.Resized();
                    case "--speech-test": return SpeechTest.Run(a[1]);
                    case "--text": return TextTools.Run(a[1], a[2]);
                    case "--transcribe": return TextTools.Transcribe(a[1], a[2], a[3]);
                    case "--store-test": return StoreTest.Run(a[1], Path.GetFullPath(a[2]));
                    case "--ui-test": return UiTest.Flow(a[1], Path.GetFullPath(a[2]));
                    case "--ui-shots": return UiTest.Shots(a[1], Path.GetFullPath(a[2]));
                    case "--ui-live": return UiTest.LiveShots(a[1]);
                    case "--ui-library": return UiTest.Library(a[1]);
                    case "--ui-editor": return UiTest.EditorShots(a[1]);
                    case "--ui-edit": return UiTest.EditFlow(a[1]);
                    case "--ui-idle": return UiTest.Idle(a[1]);
                    case "--ui-text": return UiTest.Speak(a[1]);
                    case "--ui-setup": return UiTest.SetUp(a[1]);
                    case "--ui-director": return UiTest.DirectorFlow(a[1]);
                    case "--ui-assistant": return UiTest.AssistantFlow(a[1]);
                    case "--ui-sounds": return UiTest.SoundsFlow(a[1]);
                    case "--ui-camera": return UiTest.CameraFlow(a[1]);
                    case "--ui-claude": return UiTest.Introduce(a[1]);
                    case "--ui-game": return UiTest.GameFlow(a[1], Path.GetFullPath(a[2]));
                    case "--ui-replay": return UiTest.ReplayShots(a[1]);
                    case "--ui-chat": return UiTest.ChatFlow(a[1]);
                    case "--ui-screenshot": return UiTest.ScreenshotFlow(a[1]);
                    case "--ui-attempts": return UiTest.AttemptFlow(a[1]);
                    case "--ui-highlights": return UiTest.HighlightFlow(a[1], a.Length > 2 ? Path.GetFullPath(a[2]) : null);
                    case "--ui-character": return UiTest.CharacterFlow(a[1]);
                    case "--ui-shield": return UiTest.ShieldFlow(a[1]);
                    case "--ui-shield-panel": return UiTest.ShieldPanel(a[1]);
                    case "--ui-films": return UiTest.FilmFlow(a[1], a.Skip(2).ToArray());
                    default:
                        Console.WriteLine(Usage);
                        return a[0] == "--help" ? 0 : 2;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return 1;
            }
        }

        /// <summary>
        /// The windows of a test lie where nobody sees them. But a test types into them, and with that Windows gives them the keyboard:
        /// whoever works or plays on this computer would lose it again and again. So these tests get a desktop of their own.
        /// GitHub's computers have nobody to disturb, and there everything is tried on the real one.
        /// </summary>
        /// <returns>What the test came to; null if it has to run here.</returns>
        static int? RunApart(string command)
        {
            if (!command.StartsWith("--ui-") || recordsScreen.Contains(command)) return null;
            if (Environment.GetEnvironmentVariable("CI") == "true" || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestDesktop))) return null;
            Environment.SetEnvironmentVariable(TestDesktop, "own");
            return Apart.Run();
        }

        const string Usage = @"Kadraj geliştirici araçları
  Kadraj --make-sample <klasör>                          12 sn'lik yapma bir kayıt üretir
  Kadraj --frame <proje-klasörü> <saniye> <çıktı.png> [uzun-kenar]  tek kare çizer (çıktı zamanı; yoksa 1920 px)
  Kadraj --timeline <proje-klasörü> [adım-sn]            zoom / imleç zaman çizelgesini yazdırır
  Kadraj --export <proje-klasörü> <çıktı> [mp4|hevc|gif] [720|1080|1440|2160] [30|60] [20mb]
  Kadraj --cancel-test <proje-klasörü> [sayı]            dışa aktarmayı başlatıp her seferinde başka bir anda durdurur
  Kadraj --compare <a.png> <b.png>                       iki görüntünün farkını ölçer
  Kadraj --json <proje.json> <çıktı.json>                projeyi okuyup yeniden yazar
  Kadraj --text <örnekler.json> <çıktı.txt>              metinden kesme ve altyazı kurallarının sonuçlarını yazar
  Kadraj --backgrounds <çıktı.png>                       tüm arka planları tek görselde çizer
  Kadraj --claude-extension <çıktı.mcpb>                 Claude uygulamasının uzantısını yazar, Claude Code komutunu gösterir
  Kadraj --media-test <klasör>                           kodlayıcıları, dosya yazıcıyı ve okuyucuları sınar
  Kadraj --guard-test <klasör>                           kaydedilen klibe bakılmasını, kapalı mikrofonu ve kısa sesi sınar (görünmez, sessiz)
  Kadraj --replay-test <klasör>                          son saniyelerin bellekten, sonra da meşgul bir diske kaydedilmesini sınar (görünmez, sessiz)
  Kadraj --reaction-test                                 bağırışı konuşmadan, masaya vurmaktan ve hoparlörden gelen oyundan ayırmayı sınar (görünmez, sessiz)
  Kadraj --ui-director <klasör>                           yönetmeni düzenleyicide, kayıt penceresinde ve yayın masasında sınar (görünmez)
  Kadraj --direct <proje-klasörü>                         yönetmenin bir kayıtta kamerayı ne zaman öne alacağını yazar (kayda dokunmaz)
  Kadraj --live-replay [klasör]                           yayında son saniyelerin ağır çekim tekrarını sınar (görünmez, sessiz)
  Kadraj --director-test [rules|stream]                   yayının ne zaman kamerayı öne aldığını sınar (görünmez, sessiz)
  Kadraj --reactions <proje-klasörü> [klip-sn]           bir kayıtta sesin nerede yükseldiğini yazar
  Kadraj --highlight-test                                bir oyunun en iyi anlarını uydurma kayıtlarla ve uydurma bir oyunla sınar (görünmez, sessiz)
  Kadraj --attempts-test <klasör>                        bir oyundaki bütün denemeleri bulup tek filmde oynatmayı uydurma bir oyunla sınar (görünmez, sessiz)
  Kadraj --attempts <film|proje-klasörü> <sn> <klasör> [hız]  bir filmdeki denemeleri bulur ve filmlerini yapar; <sn> birinin başladığı yer, hız 0 ise yalnızca bulur
  Kadraj --highlights <proje-klasörü>                    bir kaydın en iyi anlarını yazar
  Kadraj --fit-test <klasör>                             videoları bir dosya boyutuna sığdırmayı sınar (görünmez, sessiz)
  Kadraj --shot-test                                     ekran görüntüsünün kurallarını, dosyasını, panosunu ve hızını sınar (görünmez, sessiz)
  Kadraj --shield-desk <klasör>                          Yayın Kalkanı'nı başka programların gerçek pencereleriyle sınar (pencere açar: yalnızca GitHub'da)
  Kadraj --own-windows <klasör>                          kayıt çubuğunun, kartın ve işaretin hiçbir resme girmediğini sınar (pencere açıp tıklar: yalnızca GitHub'da)
  Kadraj --face-test <klasör>                            yüzü üste, oyunu alta dizer ve çizileni ölçer (görünmez, sessiz)
  Kadraj --encoder-test [sayı]                           kodlayıcıları işin her anında bitirip durdurur
  Kadraj --live-test <rtmp-adresi> [saniye] [anahtar] [scene|session|character [cutout]] [delay] [shield]  deneme yayını; scene: Kadraj'ın görünümüyle, session: görünmeyen bir pencerenin tam kaydı, character: aynısı, kameranın yerinde bir karakterle (cutout: kartsız); delay: 1,5 saniye geriden, shield: penceredeki özel yazılar kapalı
  Kadraj --shield-test [bölüm] [klasör]                  yayında yalnızca izin verilenin göründüğünü uydurma pencerelerle ve yazılarla sınar (görünmez, sessiz)
                                                         bölüm: rules, reading, windows, moments, cover, delay, stream, scroll, texts (klasöre izleyicinin gördüklerini koyar); time: hızını ölçer
  Kadraj --shield-scrolls <ilk> <kaç>                    bir sayfayı rastgele kaydırır, özel bir yazı açık kalırsa söyler (saniyede bir tane kadar)
  Kadraj --shield-find <klasör> <uzantı> [kelime;kelime] [ölçek]  klasördeki resimlerde neyin özel sayıldığını her birinin yanına yazar
  Kadraj --shield-film <video> [ölçek] [çıktı.tsv]       bir videoda kaç yerin özel sayıldığını ve ne kadar sürdüğünü söyler, yazıları söylemez
  Kadraj --shield-read <resim> <çıktı.tsv> [ölçek]       bir resimde okunan kelimeleri ve yerlerini yazar
  Kadraj --shield-cover <resim> <çıktı.png> <sol,üst,sağ,alt>...  bu yerler kapalıyken izleyicinin gördüğünü çizer
  Kadraj --shield-windows                                ekranda kaç pencere göründüğünü ve bunu bulmanın ne kadar sürdüğünü yazar (hangileri olduğunu yazmaz)
  Kadraj --live-evil                                     kötü niyetli bir yayın sunucusuna karşı: çökme, bellek, anahtar; kopup geri gelen yayın
  Kadraj --chat-test                                     Twitch sohbetini okuyanı bu bilgisayardaki uydurma bir sunucuyla sınar (görünmez, sessiz)
  Kadraj --chat-read <kanal> [saniye]                    bir Twitch kanalının sohbetinde kaç mesaj geldiğini sayar; mesajları ve yazanları söylemez
  Kadraj --media-info <video>                            bir videonun nasıl okunduğunu yazdırır
  Kadraj --film <video> <kütüphane>                      Kadraj'la çekilmemiş bir videoyu o kütüphaneye alır
  Kadraj --capture-test <klasör> [ekran] [mouse] [pointer]  kendi penceresini kaydedip zamanları karşılaştırır
  Kadraj --capture-lost <klasör>                         kayıt sürerken Windows'un yakalama programları çökerse ne olduğunu sınar (yalnızca GitHub'da)
  Kadraj --capture-check                                 bu Windows'un neleri kaydettirdiğini yazar
  Kadraj --capture-sizes                                 boyutu değişen bir pencereden ne geldiğini yazar
  Kadraj --display-away <klasör>                         kayıt sürerken ekran gidip gelirse ne olduğunu sınar (yalnızca GitHub'da)
  Kadraj --session-test <klasör>                         kendi penceresiyle baştan sona kayıtlar yapar
  Kadraj --camera-test <klasör>                          yalnızca kamerayla kayıtlar yapar (kamera bir video dosyası; görünmez, sessiz)
  Kadraj --recycle-test <klasör>                         silinenlerin nereye gittiğini sınar
  Kadraj --store-test <before|inside|new|updated> <klasör>  Microsoft Store paketinde neyin başka olduğunu sınar (yalnızca GitHub'da)
  Kadraj --ui-test <klasör> <video>                      pencerelerin düğmeleriyle baştan sona kayıtlar yapar
  Kadraj --ui-shots <klasör> <video>                     pencerelerin ekran dışında resmini çeker
  Kadraj --ui-library <boş-klasör>                       kütüphaneyi uydurma kayıtlarla doldurup resmini çeker (görünmez, sessiz)
  Kadraj --ui-editor <klasör>                            içindeki kütüphanenin ilk kaydını düzenleyicide açıp resmini çeker
  Kadraj --ui-edit <klasör>                              o kaydı baştan sona düzenler, dışa aktarır ve siler
  Kadraj --ui-idle <klasör>                              hareketsiz bölümlerin bulunmasını sınar
  Kadraj --ui-setup <klasör>                             Kadraj'ı o klasöre kurar, günceller ve kaldırır
  Kadraj --ui-camera <klasör>                            yalnızca kamerayla kaydı arayüzden dener (görünmez, sessiz)
  Kadraj --ui-game <klasör> <video>                      kendi penceresini oyun kaydı olarak kaydeder (pencere açar)
  Kadraj --ui-replay <klasör>                            son saniyeleri saklamanın seçeneklerini gösterir (görünmez, sessiz)
  Kadraj --ui-chat <klasör>                              bir kaydı Discord'a sığdırıp panoya koymayı dener (görünmez, sessiz; panoya dokunmaz)
  Kadraj --ui-screenshot <klasör>                        ekran görüntüsünü kısayoldan dosyaya, yapma bir masaüstünde dener (görünmez, sessiz; panoya dokunmaz)
  Kadraj --ui-attempts <klasör>                          aynı uydurma oyunu Bin Deneme penceresinde kütüphaneden filme kadar dener (görünmez, sessiz)
  Kadraj --ui-highlights <klasör> [proje-klasörü]        bir oyunun en iyi anlarını pencerede arar, klip yapar (görünmez, sessiz; panoya dokunmaz); kayıt verilirse yalnızca resim çeker
  Kadraj --ui-character <klasör>                         kameranın yerine bir karakter seçer, geri alır, önizlemede konuşturur (görünmez, sessiz)
  Kadraj --ui-shield-panel <klasör>                      Yayın Kalkanı'nın kartını, listesini ve yayın sürerken sorduğunu dener (görünmez, sessiz)
  Kadraj --ui-shield <klasör>                            Yayın Kalkanı'nın görünen yanını dener: düzenleyicide kapalı yerler (görünmez, sessiz)
  Kadraj --ui-films <klasör> <video>...                  hazır videoları kütüphaneye bırakır, düzenler ve siler (görünmez, sessiz)
  Kadraj --ui-claude <klasör>                            Claude'a bağlanma yolunu menüden dener (görünmez)
  Kadraj --ui-text <klasör>                              konuşmayı yazıya dökmeyi, metinden kesmeyi ve altyazıyı pencerede sınar (*)
  Kadraj --speech-test <klasör>                          aynı işin kurallarını ve konuşma dosyasının inişini penceresiz sınar (*)
  Kadraj --devices                                       ekranları, pencereleri, kameraları ve mikrofonları sayar
(*) KADRAJ_SETTINGS başka bir ayar dosyasını göstermeli. Uydurma bir konuşma dosyası ve uydurma cevaplarla; dışarıya hiçbir şey gitmez.
--ui- ile başlayanlar, ekranı kaydeden --ui-test ve --ui-game dışında, kendi görünmez masaüstlerinde çalışır: çalışan birinin klavyesini almazlar.";

        /// <summary>Only counts the windows: their titles are nobody's business.</summary>
        static int ListDevices()
        {
            foreach (CaptureSource s in CaptureSource.Displays())
            {
                DisplayDetails d = DisplayDetails.Of(s.Handle);
                Console.WriteLine("Ekran: " + s.Title + ", " + s.Bounds.Width + "x" + s.Bounds.Height + ", ölçek " + Print(s.Scale) + (d.IsAdvanced ? ", HDR, beyaz " + Print(d.White) : ""));
            }
            Console.WriteLine(CaptureSource.Windows().Count + " pencere");
            foreach (CaptureDevice d in CameraCapture.Devices()) Console.WriteLine("Kamera: " + d.Name);
            foreach (CaptureDevice d in SoundCapture.Microphones()) Console.WriteLine("Mikrofon: " + d.Name + ", " + SoundCapture.ChannelsOf(d.Id) + " kanal");
            return 0;
        }

        static double Number(string s)
        {
            return double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);
        }

        static string Print(double v, int digits = 2)
        {
            return v.ToString("F" + digits, CultureInfo.InvariantCulture);
        }

        static Project Load(string folder, out RecordingEvents events)
        {
            Project p = Project.FromText(File.ReadAllText(Path.Combine(folder, Project.FileName)));
            if (p == null) throw new InvalidDataException("project.json çözümlenemedi: " + folder);
            events = RecordingEvents.Of(p, folder);
            return p;
        }

        static int OpenFilm(string video, string library)
        {
            Directory.CreateDirectory(library);
            Stopwatch watch = Stopwatch.StartNew();
            bool isCopied = false;
            try
            {
                Library.ImportedFilm film = Library.FilmImport.Run(Path.GetFullPath(video), Path.GetFullPath(library), CancellationToken.None, delegate { isCopied = true; });
                Project p = film.Project;
                Console.WriteLine("Proje: " + p.Id.ToString().ToUpperInvariant());
                Console.WriteLine("Görüntü: " + p.Screen.PixelWidth + "x" + p.Screen.PixelHeight + ", " + Print(p.Duration, 3) + " sn, dışa aktarma " + p.Export.Fps + " fps");
                Console.WriteLine("Ses: " + (p.HasMicAudio ? "var" : "yok"));
                Console.WriteLine("Dosya: " + p.Screen.File + (isCopied ? ", kopyalandı" : ", paylaşıldı"));
                if (film.Note != null) Console.WriteLine("Not: " + film.Note);
                Console.WriteLine("Geçen süre: " + watch.ElapsedMilliseconds + " ms");
                return 0;
            }
            catch (UserException e)
            {
                Console.WriteLine("Açılamadı: " + e.Message);
                return 3;
            }
        }

        static int DrawFrame(string folder, double seconds, string path, int longSide)
        {
            RecordingEvents events;
            Project p = Load(folder, out events);
            int width, height;
            Scene.CanvasSize(p, longSide, out width, out height);
            if (p.Character != null) CharacterMotion.Of(p, events, folder, CancellationToken.None);
            using (Gpu gpu = new Gpu())
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            using (Surface canvas = gpu.CreateCanvas(width, height))
            using (VideoReader screen = new VideoReader(gpu, Path.Combine(folder, p.Screen.File)))
            using (VideoReader camera = p.ShowsCameraFilm ? new VideoReader(gpu, Path.Combine(folder, p.Camera.File)) : null)
            {
                TimeMap map = p.TimeMap;
                double t = Math.Min(Math.Max(seconds, 0), Math.Max(0, map.OutputDuration - 1.0 / 60)), source = map.SourceTime(t);
                Scene scene = new Scene(p, events, width, height);
                bool isEdge = IsEdge(screen, source) || IsEdge(camera, source);
                renderer.Draw(scene, screen.At(source), camera != null ? camera.At(source) : null, source, canvas);
                Pictures.Save(Pictures.FromPixels(gpu.ReadPixels(canvas), width, height), path);
                ZoomState zoom = scene.Zoom.StateAt(source);
                CursorState cursor = scene.Cursor.StateAt(source);
                Console.WriteLine("Kare kaydedildi: " + path + " (" + width + "x" + height + ")");
                Console.WriteLine("  çıktı zamanı " + Print(t, 3) + " sn -> kaynak zamanı " + Print(source, 3) + " sn");
                Console.WriteLine("  zoom x" + Print(zoom.Scale) + " merkez (" + Print(zoom.Center.X, 3) + ", " + Print(zoom.Center.Y, 3) + ")");
                Console.WriteLine("  imleç (" + Print(cursor.Position.X, 3) + ", " + Print(cursor.Position.Y, 3) + ") opaklık " + Print(cursor.Opacity) + " basma " + Print(cursor.PressScale));
                if (isEdge) Console.WriteLine("  videoda kare tam bu anda değişiyor");
            }
            return 0;
        }

        /// <summary>One picture ends here and the next begins; which of them belongs to this moment is a matter of rounding.</summary>
        static bool IsEdge(VideoReader video, double seconds)
        {
            if (video == null) return false;
            double before = video.At(seconds - 0.001).Time;
            return video.At(seconds + 0.001).Time != before;
        }

        /// <summary>The same lines as the Mac version prints.</summary>
        static int PrintTimeline(string folder, double step)
        {
            RecordingEvents events;
            Project p = Load(folder, out events);
            int width, height;
            Scene.CanvasSize(p, 1920, out width, out height);
            Scene scene = new Scene(p, events, width, height);
            TimeMap map = p.TimeMap;
            Console.WriteLine("Çıktı " + width + "x" + height + ", süre " + Print(map.OutputDuration) + " sn, " + p.Zooms.Count + " zoom, " + events.Clicks.Count + " tıklama");
            Console.WriteLine("çıktı-sn kaynak-sn  zoom  merkez(x,y)     imleç(x,y)      görünümde(x,y)  ekran x,y gxy  kamera x,y gxy");
            for (double t = 0; t <= map.OutputDuration + 1e-9; t += step)
            {
                double source = map.SourceTime(t);
                ZoomState zoom = scene.Zoom.StateAt(source);
                CursorState cursor = scene.Cursor.StateAt(source);
                Pose pose = scene.PoseAt(source);
                Vec at = pose.Picture.Point(cursor.Position);
                double x = at.X / width * 2 - 1, y = at.Y / height * 2 - 1;
                Subtitles s = scene.Subtitles;
                Cue cue = s == null ? null : s.At(s.VideoTime(source));
                int[] places;
                string said = cue == null ? "" : "  altyazı " + cue.Start + " " + cue.End + " " + s.Line(cue, 0, out places) + " / " + s.Line(cue, 1, out places) + " / " + s.SpokenAt(cue, s.VideoTime(source));
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,7:F2} {1,8:F2}  x{2:F2}  ({3:F3}, {4:F3})  ({5:F3}, {6:F3})  ({7:+0.00;-0.00;+0.00}, {8:+0.00;-0.00;+0.00})  {9}  {10}{11}{12}",
                    t, source, zoom.Scale, zoom.Center.X, zoom.Center.Y, cursor.Position.X, cursor.Position.Y, x, y,
                    pose.HasScreen ? Print(pose.Frame, pose.Radius) : "-", pose.HasCamera ? Print(pose.Camera, pose.CameraRadius) : "-",
                    cursor.Ripples.Count == 0 ? "" : "  tıklama", said));
            }
            return 0;
        }

        static string Print(Area a, double radius)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F1},{1:F1} {2:F1}x{3:F1} r{4:F1}", a.Left, a.Top, a.Width, a.Height, radius);
        }

        static int Export(string[] a)
        {
            RecordingEvents events;
            Project p = Load(a[1], out events);
            for (int i = 3; i < a.Length; i++)
            {
                switch (a[i])
                {
                    case "mp4": p.Export.Format = ExportFormat.Mp4H264; break;
                    case "hevc": p.Export.Format = ExportFormat.Mp4HEVC; break;
                    case "gif": p.Export.Format = ExportFormat.Gif; break;
                    case "720": p.Export.Quality = ExportQuality.Hd720; break;
                    case "1080": p.Export.Quality = ExportQuality.Fhd1080; break;
                    case "1440": p.Export.Quality = ExportQuality.Qhd1440; break;
                    case "2160": p.Export.Quality = ExportQuality.Uhd2160; break;
                    case "30": p.Export.Fps = 30; break;
                    case "60": p.Export.Fps = 60; break;
                    default:
                        int limit;
                        if (!a[i].EndsWith("mb") || !int.TryParse(a[i].Substring(0, a[i].Length - 2), out limit))
                        {
                            Console.WriteLine(Usage);
                            return 2;
                        }
                        p.Export.SizeLimit = limit;
                        break;
                }
            }
            Stopwatch clock = Stopwatch.StartNew();
            string path = Path.GetFullPath(a[2]);
            path = Exporter.Run(p, events, a[1], path, delegate { }, CancellationToken.None, true, (width, height, fps) => Console.WriteLine(width + "x" + height + ", " + fps + " fps, " + Print(clock.Elapsed.TotalSeconds) + " sn"));
            Console.WriteLine("Dışa aktarıldı: " + path + ", " + Print(p.OutputDuration) + " sn video, " + Print(clock.Elapsed.TotalSeconds) + " sn sürdü, "
                + Print(new FileInfo(path).Length / 1e6) + " MB");
            return 0;
        }

        /// <summary>
        /// Stops exports in the middle, while encoder and decoder are busy. A driver that does not like it would take the
        /// whole process along.
        /// </summary>
        static int CancelExports(string folder, int count)
        {
            RecordingEvents events;
            Project p = Load(folder, out events);
            p.Export.Quality = ExportQuality.Uhd2160;
            p.Export.Fps = 60;
            string path = Path.Combine(Path.GetTempPath(), "kadraj-cancel-" + Process.GetCurrentProcess().Id + ".mp4");
            Random random = new Random(1);
            int stopped = 0, left = 0;
            long longest = 0;
            for (int i = 0; i < count; i++)
            {
                p.Export.Format = i % 2 == 0 ? ExportFormat.Mp4H264 : ExportFormat.Mp4HEVC;
                int pictures = 0, last = random.Next(1, 30);
                using (CancellationTokenSource cancel = new CancellationTokenSource())
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    try
                    {
                        Exporter.Run(p, events, folder, path, delegate
                        {
                            if (++pictures != last) return;
                            cancel.Cancel();
                            clock.Restart();
                        }, cancel.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        stopped++;
                    }
                    longest = Math.Max(longest, clock.ElapsedMilliseconds);
                }
                if (File.Exists(path)) left++;
                Console.Write(".");
            }
            Console.WriteLine();
            Console.WriteLine(stopped + " / " + count + " kez durduruldu, en uzunu " + longest + " ms sürdü, " + left + " dosya kaldı");
            return stopped == count && left == 0 ? 0 : 1;
        }

        /// <summary>How much two pictures differ: average, and the part of the pixels that differ visibly.</summary>
        static int Compare(string first, string second)
        {
            BitmapSource a = Pictures.Open(first, int.MaxValue), b = Pictures.Open(second, int.MaxValue);
            if (a == null || b == null) throw new FileNotFoundException(a == null ? first : second);
            if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight)
            {
                Console.WriteLine("Boyutlar farklı: " + a.PixelWidth + "x" + a.PixelHeight + " / " + b.PixelWidth + "x" + b.PixelHeight);
                return 1;
            }
            int stride = a.PixelWidth * 4;
            byte[] p = new byte[stride * a.PixelHeight], q = new byte[p.Length];
            new FormatConvertedBitmap(a, System.Windows.Media.PixelFormats.Bgr32, null, 0).CopyPixels(p, stride, 0);
            new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgr32, null, 0).CopyPixels(q, stride, 0);
            double sum = 0;
            int visible = 0, worst = 0;
            double[] rows = new double[a.PixelHeight], columns = new double[a.PixelWidth], rowSteps = new double[a.PixelHeight], columnSteps = new double[a.PixelWidth];
            for (int i = 0; i < p.Length; i += 4)
            {
                int d = Distance(p, i, q, i), y = i / stride, x = i % stride / 4;
                sum += d;
                rows[y] += d / (double)a.PixelWidth;
                columns[x] += d / (double)a.PixelHeight;
                if (y > 0 && y + 1 < a.PixelHeight) rowSteps[y] += Distance(q, i - stride, q, i + stride) / (double)a.PixelWidth;
                if (x > 0 && x + 1 < a.PixelWidth) columnSteps[x] += Distance(q, i - 4, q, i + 4) / (double)a.PixelHeight;
                if (d > 24) visible++;
                worst = Math.Max(worst, d);
            }
            double share = 100.0 * visible / (p.Length / 4), average = sum / (p.Length / 4);
            // A single wrong line at an edge disappears in the average of all pixels.
            double row = rows.Max(), column = columns.Max();
            Console.WriteLine("ortalama fark " + Print(average) + ", belirgin farklı piksel %" + Print(share, 3) + ", en çok " + worst
                + ", en farklı satır " + Print(row, 1) + " (" + Array.IndexOf(rows, row) + "), sütun " + Print(column, 1) + " (" + Array.IndexOf(columns, column) + ")");
            return average < 3 && share < 2.5 && AreAlike(rows, rowSteps) && AreAlike(columns, columnSteps) ? 0 : 1;
        }

        static int Distance(byte[] a, int i, byte[] b, int j)
        {
            return Math.Max(Math.Abs(a[i] - b[j]), Math.Max(Math.Abs(a[i + 1] - b[j + 1]), Math.Abs(a[i + 2] - b[j + 2])));
        }

        /// <param name="steps">How much the lines before and behind each one differ. Between light and dark a fifth of a pixel, which nobody sees, is a lot.</param>
        static bool AreAlike(double[] differences, double[] steps)
        {
            for (int i = 0; i < differences.Length; i++) if (differences[i] >= Math.Max(30, 0.3 * steps[i])) return false;
            return true;
        }

        static int RewriteProject(string from, string to)
        {
            Project p = Project.FromText(File.ReadAllText(from));
            if (p == null) throw new InvalidDataException("project.json çözümlenemedi");
            File.WriteAllText(to, p.ToText());
            return 0;
        }

        /// <summary>All backgrounds in one picture.</summary>
        static int ShowBackgrounds(string path)
        {
            using (Gpu gpu = new Gpu())
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                const int columns = 7, w = 320, h = 200;
                int rows = (Backgrounds.All.Count + columns - 1) / columns;
                byte[] sheet = new byte[columns * w * rows * h * 4];
                Project p = Project.New("Deneme", 10, new ScreenSource { PixelWidth = 1600, PixelHeight = 1000 }, null);
                Stopwatch clock = Stopwatch.StartNew();
                for (int i = 0; i < Backgrounds.All.Count; i++)
                {
                    p.Style.Background.GradientIndex = i;
                    using (Surface canvas = gpu.CreateCanvas(w, h))
                    {
                        renderer.Draw(new Scene(Json.Copy(p), new RecordingEvents(), w, h), null, null, 0, canvas);
                        byte[] pixels = gpu.ReadPixels(canvas);
                        for (int y = 0; y < h; y++)
                            Buffer.BlockCopy(pixels, y * w * 4, sheet, ((i / columns * h + y) * columns * w + i % columns * w) * 4, w * 4);
                    }
                }
                Console.WriteLine(clock.ElapsedMilliseconds + " ms");
                Pictures.Save(Pictures.FromPixels(sheet, columns * w, rows * h), path);
            }
            return 0;
        }
    }
}
