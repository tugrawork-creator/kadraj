using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.App
{
    /// <summary>
    /// The text of a recording in the editor: having it written down, cutting by it, subtitles, texts for YouTube. Wiro is
    /// played by scripts/fake_wiro.py, which has to run already (KADRAJ_WIRO_URL) and to look into the folder of this test.
    /// </summary>
    static partial class UiTest
    {
        const string Narration = "Merhaba, ııı bugün Kadraş ile ekran kaydı almayı göstereceğim. Önce şey uygulamayı açıyoruz ve sağ üstteki kırmızı düğmeye basıyoruz. "
            + "Eee kayıt bittikten sonra düzenleyici kendiliğinden açılıyor. Burada arka planı, kamerayı ve zoomları değiştirebilirsiniz. Evet, bu kadar kolay. "
            + "Şimdi dışa aktaralım. Hmm sağ üstte bir düğme var. Dosya birkaç saniyede hazır oluyor.";

        /// <summary>"--ui-text"</summary>
        public static int Speak(string output)
        {
            Start(output);
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_WIRO_URL"))) throw new InvalidOperationException("KADRAJ_WIRO_URL yok");
            WiroClient.Pace = 0.05;
            Settings.Shared.SpeechLanguage = "tr";
            const double length = SpeechTest.Recording.Length;
            SpeechTest.Recording voice = new SpeechTest.Recording(Narration);
            string screen = Path.Combine(folder, "yazi-ekran.mp4"), camera = Path.Combine(folder, "yazi-ses.mp4");
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu()) WriteQuietScreen(gpu, screen, length);
                voice.Write(camera);
            }).Wait();
            Project p = Project.New("Yazı denemesi", length, new ScreenSource { File = Path.GetFileName(screen), PixelWidth = 1280, PixelHeight = 720 },
                new CameraSource { File = Path.GetFileName(camera), HasVideo = false, HasAudio = true });
            // The end is not in the video at first.
            double cut = voice.Words.First(x => x.Start > 40 && x.Text == "Merhaba,").Start - 0.05;
            p.Clips[0].SourceEnd = cut;
            string place = ProjectStore.Shared.MakeFolder(p.Id);
            File.Copy(screen, Path.Combine(place, p.Screen.File));
            File.Copy(camera, Path.Combine(place, p.Camera.File));
            File.WriteAllText(Path.Combine(place, Project.EventsFileName), Json.Write(Json.From(new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 })));
            ProjectStore.Shared.Save(p);
            List<string> questions = new List<string>();
            int answer = 1;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return Math.Min(answer, buttons.Length - 1);
            };

            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            TextPage page = w.Inspector.TextPage;
            Wait(800);
            w.Inspector.Tab = InspectorTab.Text;

            Console.WriteLine("Bağlanma");
            Wait(200);
            ShootText(w, "connect");
            Check(Requests() == 0, "sayfa açılınca Wiro'ya bir şey gitmiyor");
            Check(!All<Button>(page).Any(b => b.IsVisible && TextOf(b) == Text.Get("Yazıya Dök")), "anahtar yokken başlatılamıyor");
            Connect(w, "kısa", "Bu bir API anahtarına benzemiyor. Anahtarı wiro.ai'daki projenden kopyalayıp olduğu gibi yapıştır.");
            Check(Requests() == 0, "anahtara benzemeyen bir şey gönderilmiyor");
            Connect(w, "unknown-12345678", "Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir.");
            ShootText(w, "connect-refused");
            Connect(w, "read-12345678", "Bu anahtar yalnızca bilgi okuyabiliyor. wiro.ai'daki projede “Key Access” ayarını “Full Access” yap, sonra yeniden bağla.");
            Check(All<SecretField>(page).Count(f => f.IsVisible) == 1, "API Secret sorulmuyor");
            Connect(w, "signature-12345678", null);
            Check(All<SecretField>(page).Count(f => f.IsVisible) == 2, "imza isteyen anahtarda API Secret soruluyor");
            All<SecretField>(page).Last().Value = "right-secret";
            Connect(w, "signature-12345678", "");
            Check(WiroAccount.Key != null && WiroAccount.Key.Secret == "right-secret" && WiroAccount.Balance == 12.5, "bağlandı, bakiye " + WiroAccount.Balance);
            Press(Button(page, "Bağlantıyı Kaldır"));
            Check(WiroAccount.Key != null && questions.Count == 1, "bağlantı sorulmadan kaldırılmıyor");
            answer = 0;
            Press(Button(page, "Bağlantıyı Kaldır"));
            Check(WiroAccount.Key == null && All<SecretField>(page).All(f => f.Value == ""), "bağlantı kaldırıldı");
            Connect(w, "run-12345678", "");
            Check(WiroAccount.KeepsFiles, "silme izni olmayan anahtar biliniyor");
            Press(Button(page, "Bağlantıyı Kaldır"));
            answer = 1;
            Connect(w, "good-12345678", "");
            Check(!WiroAccount.KeepsFiles, "tam yetkili anahtar");
            ShootText(w, "start");

            Console.WriteLine("Yazıya dökme");
            List<Passage> parts = new List<Passage> { new Passage { Start = 0, End = cut } };
            SpeechTest.Publish(folder, Heard(voice, parts), parts, "tr");
            WiroAccount.Connect(new WiroKey("ending-12345678", ""), 1, false);
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Recognizing, 20000), "yazıya dökülüyor");
            Press(Button(page, "Vazgeç"));
            string told = Text.Get("Vazgeçilen bir iş durdurulamadan Wiro'da bitti.");
            Check(WaitFor(() => All<TextBlock>(page).Any(t => t.IsVisible && t.Text.StartsWith(told)), 10000) && m.Speech.Problem == null && m.Speech.Spoken == null, "durdurulamayan işin ücreti söyleniyor");
            ShootText(w, "notice");
            WiroAccount.Connect(new WiroKey("good-12345678", ""), 12.5, false);
            Press(Button(page, "Yazıya Dök"));
            Check(m.Speech.IsRunning, "başladı");
            ShootText(w, "running");
            Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Spoken != null, "bitti " + m.Speech.Problem);
            SpokenText spoken = m.Speech.Spoken;
            Wait(200);
            int count = voice.Words.Count(x => x.Start < cut);
            Check(spoken.Words.Length == count && m.Speech.Missing.Count == 0, count + " kelime, eksik yok");
            Check(m.UndoTitle == Text.Get("Geri Al") && File.Exists(Path.Combine(place, Project.TranscriptFileName)), "geri alınacak bir adım değil, dosyası yazıldı");
            ShootText(w, "text");
            Shoot(w, "editor-text");
            Cutting(w);
            Subtitling(w, place);
            Suggesting(w);

            Console.WriteLine("Eksik bölüm");
            m.Update("a", x => x.Clips = new List<Clip> { new Clip { SourceEnd = length } }, false);
            Wait(50);
            Check(m.Speech.Missing.Count == 1 && Near(m.Speech.Missing[0].Start, cut, 0.01), "videonun sonu dinlenmemiş");
            page.Section = 0;
            Wait(50);
            ShootText(w, "missing");
            parts = new List<Passage> { new Passage { Start = cut, End = length } };
            SpeechTest.Publish(folder, Heard(voice, parts), parts, "tr");
            List<Correction> corrections = m.Project.Corrections;
            Press(Button(page, "Eksikleri Yazıya Dök"));
            Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Missing.Count == 0, "eksik kalmadı " + m.Speech.Problem);
            Check(m.Speech.Spoken.Words.Length == voice.Words.Count && Json.Same(corrections, m.Project.Corrections), "metnin başı ve düzeltmeler duruyor: " + m.Speech.Spoken.Words.Length + " kelime");
            Check(page.Section == 0 && All<SpokenList>(page).Single().IsVisible, "yeni metin görünüyor");

            Console.WriteLine("Vazgeçme ve kapatma");
            WiroAccount.Connect(new WiroKey("slow-12345678", ""), 1, false);
            page.BeginAgain();
            Wait(50);
            ComboBox language = All<ComboBox>(page).Single(b => b.IsVisible);
            language.SelectedItem = language.Items.Cast<object>().First(x => x.ToString() == "English");
            Press(Button(page, "Metne Dön"));
            page.BeginAgain();
            Wait(50);
            Check(language.SelectedItem.ToString() == "Türkçe" && Settings.Shared.SpeechLanguage == "en", "metnin dili öneriliyor: " + language.SelectedItem);
            ShootText(w, "again");
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Waiting, 20000), "sırada bekliyor");
            questions.Clear();
            w.Close();
            Check(w.IsVisible && questions.Count == 1, "kapatırken soruluyor");
            Press(Button(page, "Vazgeç"));
            Check(!m.Speech.IsRunning && Button(page, "Yazıya Dök").IsEnabled, "vazgeçildi");
            Press(Button(page, "Metne Dön"));
            Check(All<SpokenList>(page).Single().IsVisible, "metne dönüldü");
            page.BeginAgain();
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Waiting, 20000), "yine sırada");
            answer = 0;
            w.Close();
            Wait(100);
            Check(Open<EditorWindow>() == null && questions.Count == 2, "kapandı");

            Console.WriteLine("Yeniden açma");
            p = ProjectStore.Shared.Projects.Find(x => x.Id == p.Id);
            KadrajApp.OpenEditor(p);
            w = Open<EditorWindow>();
            m = w.Model;
            w.Inspector.Tab = InspectorTab.Text;
            Wait(500);
            Check(m.Speech.Spoken != null && m.Speech.Spoken.Words.Length == voice.Words.Count && m.Project.VideoTexts != null, "metin ve öneriler duruyor");
            WiroAccount.Connect(new WiroKey("stuck-12345678", ""), 1, false);
            page = w.Inspector.TextPage;
            page.Section = 2;
            Wait(50);
            Press(Button(page, "Yeniden Yaz"));
            Wait(700);
            w.Close();
            Job.WaitForAll(5000);
            string asked = string.Join(" ", File.ReadAllLines(Path.Combine(folder, "requests.txt")).Where(l => l.Contains("\"key\": \"stuck\"")).Select(l => new[] { "Run/", "Cancel", "Kill", "InputOutputDelete", "" }.First(l.Contains)).Where(l => l.Length > 0));
            Check(asked == "Run/ Cancel Kill InputOutputDelete", "pencere kapanınca öneri de durduruldu: " + asked);
            KadrajApp.OpenEditor(p);
            w = Open<EditorWindow>();
            w.Inspector.Tab = InspectorTab.Text;
            Wait(500);
            w.Close();
            Wait(50);
            // Somebody else has the file of the text while the editor opens.
            using (File.Open(Path.Combine(place, Project.TranscriptFileName), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                KadrajApp.OpenEditor(p);
                w = Open<EditorWindow>();
                m = w.Model;
                page = w.Inspector.TextPage;
                w.Inspector.Tab = InspectorTab.Text;
                Wait(500);
                ShootText(w, "busy");
                Check(m.Speech.Spoken == null && !All<Button>(page).Any(b => b.IsVisible && TextOf(b) == Text.Get("Yazıya Dök")), "açılamayan metnin üstüne yazdırılamıyor");
                Press(Button(page, "Yeniden Dene"));
                Check(m.Speech.IsBusy, "hâlâ açılamıyor");
            }
            Press(Button(page, "Yeniden Dene"));
            Check(m.Speech.Spoken != null && All<SpokenList>(page).Single().IsVisible, "açıldı");
            p = Late(p, voice, place, cut);
            w = Open<EditorWindow>();
            w.Inspector.TextPage.BeginAgain();
            Wait(50);
            Press(Button(w.Inspector.TextPage, "Yazıya Dök"));
            ProjectStore.Shared.Delete(p);
            Wait(100);
            Check(Open<EditorWindow>() == null && !Directory.Exists(place), "yazıya dökülürken silindi, dosyalar bırakıldı");
            Job.WaitForAll(5000);
            return Finish();
        }

        /// <summary>Whoever gives up gets what is paid for, but keeps the text that is there.</summary>
        static Project Late(Project p, SpeechTest.Recording voice, string place, double cut)
        {
            Console.WriteLine("Vazgeçilmişken gelen metin");
            double longest = Recognizer.Longest;
            Recognizer.Longest = 36;
            List<Passage> whole = new List<Passage> { new Passage { Start = 0, End = SpeechTest.Recording.Length } };
            SpeechTest.Publish(folder, Heard(voice, whole).Where(x => x.Start < 15).ToList(), whole, "tr");
            string cost = WiroAccount.Spent(0.0024).Trim();
            EditorWindow w = Open<EditorWindow>();
            SpokenText before = w.Model.Speech.Spoken;
            Check(GivesUpHalfway(w, "halt-12345678"), "ilk bölümden sonra vazgeçildi");
            Check(WaitFor(() => WiroAccount.Notice != null, 10000) && WiroAccount.Notice.Contains(cost), "ücreti söyleniyor: " + WiroAccount.Notice);
            Check(before != null && w.Model.Speech.Spoken == before, "duran metin değişmedi");
            w.Close();
            Wait(50);

            File.Delete(Path.Combine(place, Project.TranscriptFileName));
            KadrajApp.OpenEditor(p);
            w = Open<EditorWindow>();
            w.Inspector.Tab = InspectorTab.Text;
            Wait(500);
            Check(w.Model.Speech.Spoken == null, "metin yok");
            Check(GivesUpHalfway(w, "halt-87654321"), "ilk bölümden sonra yine vazgeçildi");
            Check(WaitFor(() => w.Model.Speech.Spoken != null, 10000) && w.Model.Speech.Missing.Count == 1, "ilk bölüm geldi, gerisi eksik");
            Check(w.Model.Speech.News.Contains(cost) && WiroAccount.Notice == null, "haberi: " + w.Model.Speech.News);
            Recognizer.Longest = longest;
            return w.Model.Project;
        }

        static bool GivesUpHalfway(EditorWindow w, string key)
        {
            TextPage page = w.Inspector.TextPage;
            WiroAccount.Connect(new WiroKey(key, ""), 1, false);
            if (w.Model.Speech.Spoken != null) page.BeginAgain();
            Wait(50);
            Press(Button(page, "Yazıya Dök"));
            bool isHalfway = WaitFor(() => w.Model.Speech.Stage == Recognizer.Waiting && w.Model.Speech.Progress > 0.1, 30000);
            Press(Button(page, "Vazgeç"));
            return isHalfway && !w.Model.Speech.IsRunning;
        }

        static int Requests()
        {
            string log = Path.Combine(folder, "requests.txt");
            return File.Exists(log) ? File.ReadAllLines(log).Length : 0;
        }

        static List<SpokenWord> Heard(SpeechTest.Recording voice, List<Passage> parts)
        {
            return SpeechTest.Recording.Heard(voice.Words, 4).Where((x, i) => parts.Exists(q => voice.Words[i].Start >= q.Start && voice.Words[i].End <= q.End)).ToList();
        }

        static void ShootText(EditorWindow w, string name)
        {
            Wait(120);
            ShootPart(w.Inspector, "text-" + name);
        }

        /// <param name="message">What has to be said about it; "" = nothing, it works; null = anything</param>
        static void Connect(EditorWindow w, string key, string message)
        {
            TextPage page = w.Inspector.TextPage;
            All<SecretField>(page).First().Value = key;
            Press(Button(page, "Bağla"));
            WaitFor(() => WiroAccount.Key != null || All<Button>(page).Any(b => b.IsVisible && b.IsEnabled && TextOf(b) == Text.Get("Bağla")), 10000);
            bool isFine = message == null || (message == "" ? WiroAccount.Key != null : WiroAccount.Key == null && All<TextBlock>(page).Any(t => t.IsVisible && t.Text == Text.Get(message)));
            Check(isFine, key.Split('-')[0] + (isFine ? "" : ": " + string.Join(" | ", All<TextBlock>(page).Where(t => t.IsVisible).Select(t => t.Text))));
        }

        static void Cutting(EditorWindow w)
        {
            Console.WriteLine("Metinden kesme");
            EditorModel m = w.Model;
            TextPage page = w.Inspector.TextPage;
            SpokenList list = All<SpokenList>(page).Single();
            SpokenText spoken = m.Speech.Spoken;
            double whole = m.Duration;
            int show = Array.FindIndex(spoken.Words, x => x.Text == "Kadraş"), first = spoken.Places[show];
            list.BringIntoView(first);
            Wait(50);
            list.Press(list.PointOf(first), false);
            Check(m.Marked.HasValue && m.Marked.Value.First == first && m.Marked.Value.Last == first && Near(m.ShownSource, spoken.Words[show].From.Value, 0.04), "tıklanan kelime seçildi, video oraya gitti");
            list.Extend(list.PointOf(first + 3));
            Check(m.Marked.Value.Last == first + 3, "sürükleyince dört kelime");
            list.Press(list.PointOf(first + 1), true);
            Check(m.Marked.Value.First == first && m.Marked.Value.Last == first + 1, "Shift ile tıklayınca iki kelime");
            ShootText(w, "marked");
            Key(w, System.Windows.Input.Key.Delete);
            double gone = spoken.Items[first + 1].To - spoken.Items[first].From;
            Check(Near(m.Duration, whole - gone, 0.002) && m.IsMarkedCut && m.Project.Clips.Count == 2, "kesildi: " + gone.ToString("0.00") + " sn");
            ShootText(w, "cut");
            Check(m.UndoTitle.EndsWith(Text.Get("Sözleri Kes")), m.UndoTitle);
            Key(w, System.Windows.Input.Key.Escape);
            Check(!m.Marked.HasValue, "Esc seçimi bırakıyor");
            list.Press(list.PointOf(first + 1), false);
            Check(m.Marked.Value.First == first && m.Marked.Value.Last == first + 1, "kesilen yere tıklayınca hepsi seçiliyor");
            Press(Button(page, "Geri Getir"));
            Check(Near(m.Duration, whole) && m.Project.Clips.Count == 1, "geri getirildi");
            Press(Button(page, "Kes"));
            m.Undo();
            Check(Near(m.Duration, whole) && m.Speech.Kept.All(k => k || true) && m.Speech.Kept[first], "geri alındı");
            // The words of a sentence are out, but not the long pause behind them: one press still brings the sentence back.
            int longest = -1;
            for (int i = 1; i < spoken.Items.Length; i++)
                if (spoken.Items[i].IsPause && m.Speech.Kept[i] && (longest < 0 || spoken.Items[i].Length > spoken.Items[longest].Length)) longest = i;
            int sentence = spoken.SentenceAt(longest), from = spoken.FirstItem(sentence), to = spoken.FirstItem(sentence + 1) - 1;
            bool[] said = new bool[spoken.Items.Length];
            for (int i = from; i <= to; i++) said[i] = !spoken.Items[i].IsPause;
            m.CutItems(said, "a");
            double without = m.Duration;
            Check(without < whole && m.Speech.Kept[longest], "sözleri kesilen cümlenin " + spoken.Items[longest].Length.ToString("0.0") + " saniyelik sessizliği duruyor");
            list.CutAll(new ItemRange(from, to));
            Check(Near(m.Duration, whole) && m.Project.Clips.Count == 1, "cümlenin düğmesi tek basışta hepsini geri getiriyor");
            list.CutAll(new ItemRange(from, to));
            Check(m.Duration < without && m.IsMarkedCut, "sonraki basış sessizliğiyle birlikte kesiyor");
            list.CutAll(new ItemRange(from, to));
            Check(Near(m.Duration, whole), "ve geri getiriyor");
            m.Selection = new Part(PartKind.Clip, m.Project.Clips[0].Id);
            Check(!m.Marked.HasValue, "çizelgede seçilen şey metindeki seçimi kaldırıyor");
            w.Inspector.Tab = InspectorTab.Text;
            list.Press(list.PointOf(first), false);
            Check(!m.Selection.HasValue, "metinde seçilen şey çizelgedekini kaldırıyor");

            Console.WriteLine("Düzeltme");
            Press(Button(page, "Düzelt"));
            TextBox field = All<TextBox>(page).Single(t => t.IsVisible && !t.IsReadOnly);
            Check(field.Text == "Kadraş" && !w.React(System.Windows.Input.Key.Delete, ModifierKeys.None), "yazarken Delete tuşu videoyu kesmiyor");
            field.Text = "Kadraj";
            ShootText(w, "correct");
            Press(Button(page, "Kaydet"));
            Check(m.Speech.Texts[show] == "Kadraj" && m.Project.Corrections.Count == 1 && Near(m.Duration, whole), "düzeltildi");
            Ui.Copied = null;
            Check(w.React(System.Windows.Input.Key.C, ModifierKeys.Control) && Ui.Copied == "Kadraj", "kopyalandı: " + Ui.Copied);
            list.Press(list.PointOf(first + 1), false);
            Press(Button(page, "Düzelt"));
            All<TextBox>(page).Single(t => t.IsVisible && !t.IsReadOnly).Text = "ile birlikte";
            list.Press(list.PointOf(first + 2), false);
            Check(m.Speech.Texts[show + 1] == "ile birlikte", "başka kelimeye geçince yazılan kaybolmuyor");
            m.Undo();
            m.Undo();
            Check(m.Speech.Texts[show] == "Kadraş", "iki adımda geri alındı");
            m.Redo();

            Console.WriteLine("Temizleme");
            string[] fillers = All<ToggleButton>(page).Where(b => b.IsVisible && b.Content is TextBlock && b.Style == Theme.Style("Chip")).Select(b => TextOf(b) + (b.IsChecked == true ? "*" : "")).ToArray();
            Check(fillers.Length >= 4 && fillers[0].EndsWith("*") && fillers.Any(f => f.StartsWith("şey") && !f.EndsWith("*")) && !fillers.Last().EndsWith("*"), string.Join(", ", fillers));
            int steps = m.Project.Clips.Count;
            Func<Button> clean = () => All<Button>(page).Single(b => b.IsVisible && TextOf(b).StartsWith(Text.Format("Seçilenleri Kes (%@)", "").TrimEnd(')')));
            string promised = TextOf(clean());
            Press(clean());
            Check(promised == Text.Format("Seçilenleri Kes (%@)", Format.Length(whole - m.Duration)), "düğmedeki süre: " + promised);
            Check(m.Project.Clips.Count > steps + 1 && spoken.Words.Where((x, i) => x.Text == "ııı" || x.Text == "Eee" || x.Text == "Hmm").Count() > 2
                && spoken.Words.Select((x, i) => x.Text != "ııı" && x.Text != "Eee" && x.Text != "Hmm" || !m.Speech.Kept[spoken.Places[i]]).All(x => x), "dolgu sesleri kesildi, kalan " + m.Duration.ToString("0.0") + " sn");
            ShootText(w, "cleaned");
            Shoot(w, "editor-cleaned");
            m.Undo();
            Check(Near(m.Duration, whole), "tek adımda geri alındı");
            m.Update("a", x => x.Clips[0].Speed = 2, false);
            Wait(30);
            promised = TextOf(clean());
            double twice = m.Duration;
            Press(clean());
            Check(Near(twice, whole / 2) && promised == Text.Format("Seçilenleri Kes (%@)", Format.Length(twice - m.Duration)), "iki kat hızda: " + promised);
            m.Undo();
            m.Undo();
            Press(clean());

            // The text goes along with the playhead, but not while somebody is busy with it.
            Func<bool> shows = () => All<SentenceRow>(list).Any(r => r.IsVisible && r.Sentence == spoken.SentenceAt(spoken.ItemAt(m.ShownSource)));
            list.Press(list.PointOf(spoken.FirstItem(0)), false);
            double place = list.PointOf(spoken.FirstItem(0)).Y;
            m.Seek(m.Duration - 3);
            Wait(100);
            Check(Near(list.PointOf(spoken.FirstItem(0)).Y, place), "metin okuyanın elinden kaymıyor");
            m.Seek(0);
            Wait(4200);
            m.Seek(m.Duration - 3);
            Check(WaitFor(shows, 3000), "metin oynatmayı izliyor");
            m.Seek(0);
            Wait(60);
        }

        static void Subtitling(EditorWindow w, string place)
        {
            Console.WriteLine("Altyazı");
            EditorModel m = w.Model;
            TextPage page = w.Inspector.TextPage;
            page.Section = 1;
            Wait(50);
            ShootText(w, "subtitles-off");
            Press(Button(page, "Vurgulu"));
            SubtitleStyle s = m.Project.Subtitles;
            Check(s.Visible && s.Length == SubtitleLength.OneLine && s.HighlightsWord, "stil seçildi, altyazı açıldı");
            SeekToSubtitle(m);
            ShootText(w, "subtitles");
            Shoot(w, "editor-subtitles");
            Press(Button(page, "Canlı"));
            Press(Button(page, "Ortada"));
            Check(m.Project.Subtitles.Look == SubtitleLook.Outline && m.Project.Subtitles.Position == SubtitlePosition.Middle, "görünüm ve konum");
            SeekToSubtitle(m);
            Shoot(w, "editor-subtitles-lively");
            Designs(w, page);
            Press(Button(page, "Dışa aktarırken de kaydet"));
            Check(m.Project.Export.SubtitleFile, "dosya istendi");
            // GitHub's machines have no graphics card: a part of it as a small video will do.
            m.Update("a", delegate(Project x)
            {
                x.Export.Quality = ExportQuality.Hd720;
                x.Export.Fps = 30;
                x.Clips.RemoveAll(c => c.SourceStart > 34 || c.SourceEnd < 22);
            }, false);
            string video = Path.Combine(folder, "Yazı.mp4"), file = Path.Combine(folder, "Yazı.tr.srt"), other = Path.Combine(folder, "Yazı (2).tr.srt");
            foreach (string old in new[] { video, file, other }) File.Delete(old);
            File.WriteAllText(file, "benim");
            ExportTo(w, video, "editor-export");
            Check(File.ReadAllText(file) == "benim" && File.Exists(other), "altyazı yanında, başka bir dosyaya dokunulmadı");
            string text = File.ReadAllText(other);
            Check(text.StartsWith("1\r\n00:00:0") && text.Contains("\r\nKayıt bittikten sonra"), "kesilen dolgu sesinden sonra cümle büyük harfle başlıyor");
            ExportTo(w, video, null);
            Check(File.ReadAllText(file) == text, "video yenisiyle değişince altyazısı da değişiyor");
            m.Undo();
        }

        /// <summary>The looks that come along, the fonts, and what is set by hand.</summary>
        static void Designs(EditorWindow w, TextPage page)
        {
            EditorModel m = w.Model;
            Func<SubtitleStyle> now = () => m.Project.Subtitles;
            SubtitlePosition place = now().Position;
            double size = now().Size;
            int alone = 0;
            foreach (SubtitleDesign d in SubtitleDesign.All)
            {
                Press(Button(page, d.Name));
                Wait(20);
                List<Tile> chosen = All<Tile>(page).Where(t => t.IsVisible && t.IsChosen && t.Content is Stack).ToList();
                if (d.Matches(now()) && chosen.Count == 1 && now().Position == place && now().Size == size) alone++;
                else Console.WriteLine("    " + d.Name + ": " + chosen.Count);
            }
            Check(alone == SubtitleDesign.All.Count, "her stil yalnızca kendini seçiyor, yer ve boyut kalıyor");
            Press(Button(page, "Klasik"));
            string written = Json.Write(Json.From(now()));
            Check(!written.Contains("\"font\"") && !written.Contains("\"motion\"") && !written.Contains("\"spoken\""), "eski stiller eski dosyadaki gibi");

            Rgba own = Rgba.Hex(0x12AB34);
            m.Update("a", x => x.Subtitles.HighlightColor = own, false);
            Press(Button(page, "Karaoke"));
            Check(Json.Same(now().HighlightColor, own), "kendi seçtiği renk stil değişince kalıyor");
            m.Undo();
            m.Undo();
            Press(Button(page, "Kutulu"));
            Check(Json.Same(now().HighlightColor, Rgba.Hex(0x7C4DFF)), "stilin rengi stille geliyor");
            SeekToSubtitle(m);
            ShootText(w, "subtitles-designs");

            Picker fonts = All<Picker>(page).First(p => AutomationProperties.GetName(p) == Text.Get("Altyazı yazı tipi"));
            fonts.BringIntoView();
            Wait(100);
            Shoot(w, "editor-subtitles-letters");
            All<ScrollViewer>(page).First(v => v.IsVisible).ScrollToBottom();
            ShootText(w, "subtitles-letters");
            fonts.IsDropDownOpen = true;
            Check(WaitFor(() => fonts.Items.Count > 15, 20000), "bilgisayardaki yazı tipleri geldi: " + fonts.Items.Count);
            Check(now().Font == "Manrope", "liste dolarken yazı tipi değişmedi");
            fonts.SelectedIndex = fonts.Items.Count - 1;
            fonts.IsDropDownOpen = false;
            Wait(300);
            Check(now().Font != null && now().Font != "Manrope", "yazı tipi seçildi");
            Shoot(w, "editor-subtitles-font");
            m.Undo();
            Check(now().Font == "Manrope", "geri alındı");
            Press(Button(page, "Canlı"));
            ((ScrollViewer)All<ScrollViewer>(page).First(v => v.IsVisible)).ScrollToTop();
        }

        /// <summary>To the middle of a line with several words.</summary>
        static void SeekToSubtitle(EditorModel m)
        {
            Cue cue = new Subtitles(m.Project, m.Speech.Spoken).Cues.First(c => c.Count > 2 && c.Start > 12000);
            m.Seek((cue.Start + cue.End) / 2000.0);
            Wait(400);
        }

        static void ExportTo(EditorWindow w, string video, string picture)
        {
            ExportPanel.Robot = () => video;
            w.OpenExport();
            Wait(200);
            if (picture != null) Shoot(w, picture);
            Press(Button(w.Export, "Dışa Aktar…"));
            Check(WaitFor(() => !w.Export.IsRunning && (w.Export.Result != null || w.Export.Problem != null), 300000) && w.Export.Result == video, "dışa aktarıldı " + w.Export.Problem);
            Wait(100);
            if (picture != null) Shoot(w, picture + "-finished");
            w.Export.Close();
            Wait(100);
        }

        static void Suggesting(EditorWindow w)
        {
            Console.WriteLine("YouTube");
            EditorModel m = w.Model;
            TextPage page = w.Inspector.TextPage;
            page.Section = 2;
            Wait(50);
            File.WriteAllText(Path.Combine(folder, "writing.txt"), "{\"titles\":[\"Kadraj ile ekran kaydı nasıl alınır?\",\" Beş dakikada ekran kaydı \",\"\"],\"description\":\"Bu videoda <Kadraj> ile ekran kaydı almayı gösteriyorum.\\n\\n\\n"
                + "• Kaydı başlatma\\n• Düzenleme\\n• Dışa aktarma\",\"chapters\":[{\"sentence\":1,\"title\":\"Giriş\"},{\"sentence\":3,\"title\":\"Düzenleme\"},{\"sentence\":6,\"title\":\"Dışa aktarma\"},{\"sentence\":900,\"title\":\"Yok\"}]}");
            ShootText(w, "youtube-empty");
            Press(Button(page, "Öneri Yaz"));
            Check(WaitFor(() => m.Project.VideoTexts != null, 20000), "yazıldı");
            Wait(100);
            VideoTexts t = m.Project.VideoTexts;
            Check(t.Titles.SequenceEqual(new[] { "Kadraj ile ekran kaydı nasıl alınır?", "Beş dakikada ekran kaydı" }) && t.Description.Contains("‹Kadraj›") && t.Description.Split('\n').Length == 5 && t.Chapters.Count == 3, "okundu");
            string full = t.FullDescription(m.Map);
            Check(full.Contains("\n\n00:00 Giriş\n00:"), "bölümler: " + full.Substring(full.IndexOf("00:00")).Replace("\n", " / "));
            ShootText(w, "youtube");
            Press(Button(page, "Kopyala"));
            Wait(30);
            Ui.Copied = null;
            Press(All<Button>(page).Last(b => b.IsVisible && TextOf(b) == Text.Get("Kopyala")));
            Check(Ui.Copied == full, "açıklama bölümlerle kopyalandı");
            m.Undo();
            Wait(30);
            Check(m.Project.VideoTexts == null, "geri alındı");
            m.Redo();
            File.WriteAllText(Path.Combine(folder, "writing.txt"), "Üzgünüm, bunu yapamam.");
            Press(Button(page, "Yeniden Yaz"));
            Check(WaitFor(() => All<TextBlock>(page).Any(x => x.IsVisible && x.Text.StartsWith(Text.Get("Wiro'nun cevabı anlaşılamadı."))), 20000) && Json.Same(m.Project.VideoTexts, t), "anlamsız cevap öneriyi bozmadı");
        }
    }
}
