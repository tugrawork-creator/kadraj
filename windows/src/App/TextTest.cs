using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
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
    /// The text of a recording in the editor: having it written down, cutting by it, subtitles, texts for YouTube. What is
    /// fetched, who hears and who writes is made up (FakeSpeech, FakeMinds).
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
            Kadraj.Assistant.Talk.Hurry = true;
            using (minds = new FakeMinds())
            using (FakeSpeech speech = new FakeSpeech("tr", "en"))
            {
                foreach (string name in new[] { "KADRAJ_CLAUDE_URL", "KADRAJ_OPENAI_URL", "KADRAJ_CHATGPT_URL" }) Environment.SetEnvironmentVariable(name, minds.Address);
                Speak(speech);
            }
            return Finish();
        }

        static void Speak(FakeSpeech speech)
        {
            Settings.Shared.SpeechLanguage = "tr";
            const double length = SpeechTest.Recording.Length;
            SpeechTest.Recording voice = new SpeechTest.Recording(Narration);
            string screen = Path.Combine(folder, "yazi-ekran.mp4"), camera = Path.Combine(folder, "yazi-ses.mp4");
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu()) WriteQuietScreen(gpu, screen, length);
                voice.Write(camera);
            }).Wait();
            speech.Words = voice.Words;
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

            Console.WriteLine("Konuşma dosyası");
            Wait(200);
            ShootText(w, "start");
            Check(speech.All.Count == 0 && Shows(page, Text.Get("Ücretsiz. Hepsi bu bilgisayarda olur, sesin dışarı çıkmaz.") + TranscribePage.FirstTime(SpeechModel.For("tr"))), "sayfa açılınca bir şey inmiyor, ineceği yazıyor");
            speech.Mode = FakeSpeech.Mood.Slow;
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Fetching && m.Speech.Progress > 0.1, 20000) && m.Speech.Fetches, "iniyor");
            ShootText(w, "fetching");
            Press(Button(page, "Vazgeç"));
            Check(!m.Speech.IsRunning && m.Speech.Problem == null && m.Speech.Spoken == null && Button(page, "Yazıya Dök").IsEnabled, "vazgeçildi");
            speech.Mode = FakeSpeech.Mood.Broken;
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => !m.Speech.IsRunning, 20000) && m.Speech.Problem != null && Shows(page, m.Speech.Problem), "bağlantı kesildi: " + m.Speech.Problem);
            ShootText(w, "fault");
            speech.Mode = FakeSpeech.Mood.Good;

            Console.WriteLine("Yazıya dökme");
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                speech.Until = until;
                Press(Button(page, "Yazıya Dök"));
                Check(WaitFor(() => m.Speech.Stage == Recognizer.Recognizing, 20000), "dosya indi, yazıya dökülüyor");
                ShootText(w, "running");
                until.Set();
                Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Spoken != null, "bitti " + m.Speech.Problem);
                speech.Until = null;
            }
            SpokenText spoken = m.Speech.Spoken;
            Wait(200);
            int count = voice.Words.Count(x => x.Start < cut);
            Check(spoken.Words.Length == count && speech.Silent == 0 && m.Speech.Missing.Count == 0, count + " kelime, eksik yok");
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
            List<Correction> corrections = m.Project.Corrections;
            // In a language that this Kadraj does not write down nothing can be added: it says so, and offers to begin again.
            m.Speech.Spoken.Transcript.Language = "de";
            Press(Button(page, "Eksikleri Yazıya Dök"));
            Wait(50);
            Check(!m.Speech.IsRunning && Shows(page, Text.Get("Kadraj şimdilik yalnızca Türkçe ve İngilizce yazıya döküyor, bu metnin dili başka. Baştan döktürürsen şimdiki yazı gider."))
                && All<ComboBox>(page).Single(b => b.IsVisible).IsEnabled && Button(page, "Yazıya Dök").IsEnabled, "başka dildeki metin tamamlanamıyor, baştan döktürülebiliyor");
            ShootText(w, "missing-foreign");
            Press(Button(page, "Metne Dön"));
            Wait(50);
            // A text of Kadraj 2 may not say its language. Then the user does, and the rest is written down in that one.
            m.Speech.Spoken.Transcript.Language = "";
            Press(Button(page, "Eksikleri Yazıya Dök"));
            Wait(50);
            Check(!m.Speech.IsRunning && All<ComboBox>(page).Single(b => b.IsVisible).SelectedItem.ToString() == "Türkçe", "dilini söylemeyen metin için önce dil soruluyor");
            ShootText(w, "missing-language");
            Press(Button(page, "Eksikleri Yazıya Dök"));
            Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Missing.Count == 0, "eksik kalmadı " + m.Speech.Problem);
            Check(m.Speech.Spoken.Words.Length == voice.Words.Count && Json.Same(corrections, m.Project.Corrections), "metnin başı ve düzeltmeler duruyor: " + m.Speech.Spoken.Words.Length + " kelime");
            Check(page.Section == 0 && All<SpokenList>(page).Single().IsVisible, "yeni metin görünüyor");

            Console.WriteLine("Vazgeçme ve kapatma");
            ManualResetEvent hold = new ManualResetEvent(false);
            speech.Until = hold;
            page.BeginAgain();
            Wait(50);
            ComboBox language = All<ComboBox>(page).Single(b => b.IsVisible);
            language.SelectedItem = language.Items.Cast<object>().First(x => x.ToString() == "English");
            Press(Button(page, "Metne Dön"));
            page.BeginAgain();
            Wait(50);
            Check(language.SelectedItem.ToString() == "Türkçe" && Settings.Shared.SpeechLanguage == "en", "metnin dili öneriliyor: " + language.SelectedItem);
            ShootText(w, "again");
            // A text of Kadraj 2, in a language that this one does not write down: whoever goes on is told that it will be gone.
            string foreign = Text.Get("Kadraj şimdilik yalnızca Türkçe ve İngilizce yazıya döküyor, bu metnin dili başka. Baştan döktürürsen şimdiki yazı gider.");
            Transcript there = m.Speech.Spoken.Transcript;
            Action<string> speak = delegate(string code)
            {
                there.Language = code;
                Press(Button(page, "Metne Dön"));
                page.BeginAgain();
                Wait(50);
            };
            Check(!Shows(page, foreign), "metnin dili biliniyorsa uyarı yok");
            speak("de");
            Check(Shows(page, foreign) && language.IsVisible && Button(page, "Yazıya Dök").IsEnabled, "başka dildeki metnin gideceği söyleniyor");
            ShootText(w, "again-foreign");
            Settings.Shared.SpeechLanguage = "de";
            language.IsDropDownOpen = true;
            Wait(50);
            language.IsDropDownOpen = false;
            Check(WaitFor(() => Settings.Shared.SpeechLanguage == (language.SelectedItem.ToString() == "Türkçe" ? "tr" : "en"), 2000), "listede zaten duran dil de seçilebiliyor: " + Settings.Shared.SpeechLanguage);
            speak("tr");
            Check(!Shows(page, foreign) && language.SelectedItem.ToString() == "Türkçe", "kendi diliyle yine uyarısız");
            Settings.Shared.SpeechLanguage = "";
            bool isClosed = false;
            language.DropDownClosed += delegate { isClosed = true; };
            language.IsDropDownOpen = true;
            Wait(50);
            language.IsDropDownOpen = false;
            Check(WaitFor(() => isClosed, 2000) && Settings.Shared.SpeechLanguage == "", "metnin kendi dili öbür kayıtlar için seçilmiş sayılmıyor");
            Settings.Shared.SpeechLanguage = "en";
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Recognizing, 20000), "dinliyor");
            questions.Clear();
            w.Close();
            Check(w.IsVisible && questions.Count == 1, "kapatırken soruluyor");
            Press(Button(page, "Vazgeç"));
            Check(!m.Speech.IsRunning && Button(page, "Yazıya Dök").IsEnabled, "vazgeçildi");
            Press(Button(page, "Metne Dön"));
            Check(All<SpokenList>(page).Single().IsVisible, "metne dönüldü");
            page.BeginAgain();
            Press(Button(page, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Recognizing, 20000), "yine dinliyor");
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
            page = w.Inspector.TextPage;
            page.Section = 2;
            Wait(50);
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Forget();
                minds.Plan(new FakeMinds.Turn { Words = "Hâlâ yazıyor", Until = until });
                Press(Button(page, "Yeniden Yaz"));
                Check(WaitFor(() => minds.Questions.Count == 1, 10000), "yazılıyor");
                w.Close();
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                Job.WaitForAll(5000);
                Check(clock.ElapsedMilliseconds < 3000, "pencere kapanınca öneri de durdu: " + clock.ElapsedMilliseconds + " ms");
                until.Set();
            }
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
            w.Inspector.TextPage.BeginAgain();
            Wait(50);
            Press(Button(w.Inspector.TextPage, "Yazıya Dök"));
            Check(WaitFor(() => m.Speech.Stage == Recognizer.Recognizing, 20000), "bir kez daha dinliyor");
            ProjectStore.Shared.Delete(p);
            Wait(100);
            Check(Open<EditorWindow>() == null && !Directory.Exists(place), "yazıya dökülürken silindi, dosyalar bırakıldı");
            Job.WaitForAll(5000);
            hold.Dispose();
        }

        static bool Shows(DependencyObject page, string text)
        {
            return All<TextBlock>(page).Any(t => t.IsVisible && t.Text == text);
        }

        static void ShootText(EditorWindow w, string name)
        {
            Wait(120);
            ShootPart(w.Inspector, "text-" + name);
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

            Func<string, bool> isOffered = title => All<TextBlock>(page).Any(t => t.IsVisible && t.Text == Text.Get(title));
            Check(!isOffered("Harf kalınlığı") && isOffered("Büyük harf") && isOffered("Eğik"), "tek kalınlığı olan yazıda kalınlık sorulmuyor");
            m.Update("a", x => x.Subtitles.Font = "Bangers", false);
            Wait(50);
            Check(!isOffered("Büyük harf") && isOffered("Eğik"), "küçük harfi olmayan yazıda büyük harf sorulmuyor");
            m.Undo();
            m.Update("a", x => x.Subtitles.Font = "Kanit", false);
            Wait(50);
            Check(isOffered("Büyük harf") && !isOffered("Eğik"), "kendiliğinden eğik olan yazıda eğiklik sorulmuyor");
            m.Undo();
            m.Update("a", x => x.Subtitles.Font = "Manrope", false);
            Wait(50);
            Check(isOffered("Harf kalınlığı") && isOffered("Büyük harf") && isOffered("Eğik"), "Manrope'ta hepsi soruluyor");
            m.Undo();
            Wait(50);
            Picker fonts = All<Picker>(page).First(p => AutomationProperties.GetName(p) == Text.Get("Altyazı yazı tipi"));
            fonts.BringIntoView();
            Wait(100);
            Shoot(w, "editor-subtitles-letters");
            All<ScrollViewer>(page).First(v => v.IsVisible).ScrollToBottom();
            ShootText(w, "subtitles-letters");
            fonts.IsDropDownOpen = true;
            Check(WaitFor(() => fonts.Items.Count > 15, 20000), "bilgisayardaki yazı tipleri geldi: " + fonts.Items.Count);
            Check(now().Font == "Poppins", "liste dolarken yazı tipi değişmedi");
            fonts.SelectedIndex = fonts.Items.Count - 1;
            fonts.IsDropDownOpen = false;
            Wait(300);
            Check(now().Font != null && now().Font != "Poppins", "yazı tipi seçildi");
            Shoot(w, "editor-subtitles-font");
            m.Undo();
            Check(now().Font == "Poppins", "geri alındı");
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
            ShootText(w, "youtube-connect");
            Check(!All<Button>(page).Any(b => b.IsVisible && TextOf(b) == Text.Get("Öneri Yaz")), "hesap yokken yazdırılamıyor");
            Press(Button(page, "Hesap Bağla"));
            Wait(150);
            Check(w.Inspector.Tab == InspectorTab.Assistant && All<Button>(w.Inspector.Assistant).Any(b => b.IsVisible && TextOf(b) == Text.Get("ChatGPT ile Devam Et")) && minds.All.Count == 0, "hesap bağlanan yer açıldı");
            Kadraj.Assistant.Accounts.Connect(Kadraj.Assistant.Way.Claude, FakeMinds.ClaudeKey);
            w.Inspector.Tab = InspectorTab.Text;
            page.Section = 2;
            Wait(100);
            ShootText(w, "youtube-empty");
            // Chapters are at least ten seconds long.
            List<Suggestions.Line> said = Suggestions.LinesOf(m.Project, m.Speech.Spoken);
            int second = said.FindIndex(l => l.Time > 12) + 1, third = said.FindIndex(l => l.Time > said[second - 1].Time + 12) + 1;
            string answer = "{\"titles\":[\"Kadraj ile ekran kaydı nasıl alınır?\",\" Beş dakikada ekran kaydı \",\"\"],\"description\":\"Bu videoda <Kadraj> ile ekran kaydı almayı gösteriyorum.\\n\\n\\n"
                + "• Kaydı başlatma\\n• Düzenleme\\n• Dışa aktarma\",\"chapters\":[{\"sentence\":1,\"title\":\"Giriş\"},{\"sentence\":" + second + ",\"title\":\"Düzenleme\"},{\"sentence\":" + third + ",\"title\":\"Dışa aktarma\"},{\"sentence\":900,\"title\":\"Yok\"}]}";
            minds.Forget();
            minds.Plan(new FakeMinds.Turn { Tools = new[] { "write_video_texts", answer } });
            Press(Button(page, "Öneri Yaz"));
            Check(WaitFor(() => m.Project.VideoTexts != null, 20000) && minds.Complaints.Length == 0, "yazıldı " + minds.Complaints);
            Wait(100);
            VideoTexts t = m.Project.VideoTexts;
            Check(t.Titles.SequenceEqual(new[] { "Kadraj ile ekran kaydı nasıl alınır?", "Beş dakikada ekran kaydı" }) && t.Description.Contains("‹Kadraj›") && t.Description.Split('\n').Length == 5 && t.Chapters.Count == 3, "okundu");
            string full = t.FullDescription(m.Map);
            Check(full.Contains("\n\n00:00 Giriş\n00:"), "bölümler: " + full.Substring(Math.Max(0, full.IndexOf("00:00"))).Replace("\n", " / "));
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
            minds.Forget();
            minds.Plan(new FakeMinds.Turn { Words = "Üzgünüm, bunu yapamam." });
            Press(Button(page, "Yeniden Yaz"));
            Check(WaitFor(() => Shows(page, Text.Get("Gelen cevap anlaşılamadı. Yeniden dene.")), 20000) && Json.Same(m.Project.VideoTexts, t), "anlamsız cevap öneriyi bozmadı");
            minds.Forget();
            minds.Plan(new FakeMinds.Turn { Status = 402, Code = "billing_error" });
            Press(Button(page, "Yeniden Yaz"));
            Check(WaitFor(() => All<Button>(page).Any(b => b.IsVisible && TextOf(b) == Text.Get("Bakiye Sayfasını Aç")), 20000) && Json.Same(m.Project.VideoTexts, t), "bakiye yetmeyince nereden yükleneceği yazıyor");
            ShootText(w, "youtube-fault");
        }
    }
}
