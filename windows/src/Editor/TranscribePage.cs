using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>
    /// What comes before there is a text: the account, the language, what it costs and what is sent; then how far it is.
    /// </summary>
    sealed class TranscribePage : WiroPage
    {
        sealed class SpokenLanguage
        {
            public string Code, Name;

            public override string ToString()
            {
                return Name;
            }
        }

        readonly ComboBox language = new ComboBox();
        readonly TextBox terms = new TextBox { MaxLength = 1000 };

        /// <summary>The user would rather go on with the text that is there.</summary>
        public event Action Left;

        public TranscribePage(EditorModel model) : base(model)
        {
            FillLanguages();
            AutomationProperties.SetName(terms, Text.Get("Özel adlar"));
            Look.SetPlaceholder(terms, Text.Get("Örneğin: Kadraj, Ayşe, GitHub"));
            terms.Text = Settings.Shared.SpeechTerms;
            terms.LostKeyboardFocus += delegate { Remember(); };
            UIElement speech = Card(Text.Get("Konuşma"), Glyph.Microphone, Ui.Column(6, Caption(Text.Get("Dil")), language),
                Ui.Column(6, Caption(Text.Get("Özel adlar")), terms, Small(Text.Get("Kişi, ürün ve şirket adlarını virgülle ayırarak yaz; doğru yazılmalarına yardım eder."))));
            Add(ShownWhile(() => HasText && !Model.Speech.IsRunning, Wide(Text.Get("Metne Dön"), Glyph.Back, delegate { if (Left != null) Left(); })),
                ShownWhile(() => !Project.HasMicAudio, Hint(Text.Get("Bu kayıtta mikrofon sesi yok, yazıya dökülecek bir konuşma da yok. Kaydederken bir mikrofon seçersen burada metnini görürsün."), Glyph.MicrophoneOff)),
                ShownWhile(() => Project.HasMicAudio && Model.Speech.IsRunning, Running()),
                ShownWhile(() => Project.HasMicAudio && !Model.Speech.IsRunning, Ui.Column(10,
                    ShownWhile(() => !HasText, Intro()), Account(), ShownWhile(() => IsConnected, speech), ShownWhile(() => IsConnected, Order()))));
            model.Speech.Changed += Expire;
        }

        bool HasText { get { return Model.Speech.Spoken != null; } }

        static UIElement Intro()
        {
            TextBlock title = Ui.Text(Text.Get("Konuşman metne dönüşsün"), 15, FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            return Ui.Margin(Ui.Column(5, title, Ui.Note(Text.Get("Metinden bir cümleyi sildiğinde video da kesilir. Altyazı, .srt dosyası ve YouTube için başlık da bu metinden çıkar."), 12)), 4, 2, 4, 4);
        }

        /// <summary>What it will cost, what leaves the computer, and the button.</summary>
        UIElement Order()
        {
            TextBlock price = Ui.Note("", 12), privacy = Small("");
            price.Foreground = Theme.Text;
            OnUpdate(delegate
            {
                List<Passage> parts = Passage.Of(Project.Clips);
                price.Text = Text.Format("Videodaki konuşma: %@. Yaklaşık tutarı: %@, kendi Wiro hesabından.", Format.Roughly(LengthOf(parts)), Format.Dollars(Recognizer.CostOf(parts)));
                privacy.Text = Text.Get("Wiro'ya yalnızca videoda kalan bölümlerin mikrofon sesi ve yukarıdaki özel adlar gider; görüntü gitmez.") + " "
                    + (WiroAccount.KeepsFiles ? Text.Get("Anahtarının silme izni olmadığı için ses orada bir ay kalır.") : Text.Get("Metin gelince ses oradan silinir."));
            });
            Button start = Ui.Button(Text.Get("Yazıya Dök"), delegate { Begin(Passage.Of(Project.Clips)); }, "AccentButton", Glyph.Edit);
            start.Height = 34;
            return Ui.Column(10, Trouble(() => Model.Speech.Problem, () => Model.Speech.Cause), Ui.Margin(Ui.Column(6, price, privacy), 4, 0, 4, 0), start,
                ShownWhile(() => HasText, Ui.Margin(Small(Text.Get("Yeni metin şimdikinin yerine geçer. Kestiklerin kesik kalır; düzeltmelerin de, aynı söz yeniden duyulduysa.")), 4, 0, 4, 0)));
        }

        public static double LengthOf(List<Passage> parts)
        {
            double length = 0;
            foreach (Passage p in parts) length += p.Length;
            return length;
        }

        UIElement Running()
        {
            string[] names = { Text.Get("Ses hazırlanıyor…"), Text.Get("Wiro'ya gönderiliyor…"), Text.Get("Wiro'da sıra bekleniyor…"), Text.Get("Yazıya dökülüyor…") };
            TextBlock stage = Ui.Text("", 13, FontWeights.SemiBold), done = Ui.Text("", 12, null, Theme.Text2);
            OnUpdate(delegate
            {
                Transcription speech = Model.Speech;
                stage.Text = names[speech.Stage];
                done.Text = speech.Stage <= Recognizer.Sending ? Text.Percent(Math.Floor(speech.Progress * 100) / 100) : "";
            });
            return Card(Text.Get("Konuşma"), Glyph.Microphone, Ui.Row(10, Ui.Middle(new Spinner(18)), Ui.Stretch(stage), done),
                Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin. Uzun kayıtlar birkaç dakika sürer.")), Wide(Text.Get("Vazgeç"), Glyph.Close, Model.Speech.Cancel));
        }

        // ------------------------------------------------------------------ Beginning

        /// <summary>Every language under its own name: whoever speaks it can read that.</summary>
        void FillLanguages()
        {
            List<SpokenLanguage> all = new List<SpokenLanguage>();
            foreach (string code in Recognizer.Languages)
            {
                string name = NameOf(code);
                if (name != null) all.Add(new SpokenLanguage { Code = code, Name = name });
            }
            all.Sort(delegate(SpokenLanguage a, SpokenLanguage b) { return string.Compare(a.Name, b.Name, StringComparison.InvariantCulture); });
            string now = Settings.Shared.SpeechLanguage;
            if (now.Length == 0) now = Text.IsTurkish ? "tr" : Text.Culture.TwoLetterISOLanguageName;
            // The likely ones first; nobody wants to look for their own language among forty.
            foreach (string likely in new string[] { "en", "tr" })
            {
                int i = all.FindIndex(delegate(SpokenLanguage l) { return l.Code == likely; });
                SpokenLanguage first = all[i];
                all.RemoveAt(i);
                all.Insert(0, first);
            }
            all.Insert(0, new SpokenLanguage { Code = "auto", Name = Text.Get("Otomatik algıla") });
            foreach (SpokenLanguage l in all) language.Items.Add(l);
            language.SelectedIndex = Math.Max(0, all.FindIndex(delegate(SpokenLanguage l) { return l.Code == now; }));
            AutomationProperties.SetName(language, Text.Get("Dil"));
            language.SelectionChanged += delegate
            {
                Settings.Shared.SpeechLanguage = ((SpokenLanguage)language.SelectedItem).Code;
                Settings.Shared.Save();
            };
        }

        static string NameOf(string code)
        {
            try
            {
                CultureInfo c = CultureInfo.GetCultureInfo(code == "tl" ? "fil" : code);
                string name = c.NativeName;
                return char.ToUpper(name[0], c) + name.Substring(1);
            }
            catch (CultureNotFoundException)
            {
                return null;
            }
        }

        void Remember()
        {
            if (Settings.Shared.SpeechTerms == terms.Text.Trim()) return;
            Settings.Shared.SpeechTerms = terms.Text.Trim();
            Settings.Shared.Save();
        }

        /// <summary>Has these parts of the recording written down.</summary>
        /// <param name="spoken">Null: in the language that is chosen here; empty: nobody knows</param>
        public void Begin(List<Passage> parts, string spoken = null)
        {
            Remember();
            if (spoken == null) spoken = ((SpokenLanguage)language.SelectedItem).Code;
            Model.Speech.Start(spoken.Length > 0 ? spoken : "auto", terms.Text, parts);
        }
    }
}
