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

        bool isCompleting, isOffering;

        /// <summary>The user would rather go on with the text that is there.</summary>
        public event Action Left;
        /// <summary>The price and the button: they can always be seen, however small the window is.</summary>
        public readonly Border Below;

        public TranscribePage(EditorModel model) : base(model)
        {
            FillLanguages();
            AutomationProperties.SetName(terms, Text.Get("Özel adlar"));
            Look.SetPlaceholder(terms, Text.Get("Örneğin: Kadraj, Ayşe, GitHub"));
            terms.Text = Settings.Shared.SpeechTerms;
            terms.LostKeyboardFocus += delegate { Remember(); };
            UIElement speech = Card(Text.Get("Konuşma"), Glyph.Microphone, ShownWhile(() => !IsCompleting, Ui.Column(6, Caption(Text.Get("Dil")), language)),
                Ui.Column(6, Caption(Text.Get("Özel adlar")), terms, Small(Text.Get("Kişi, ürün ve şirket adlarını virgülle ayırarak yaz; doğru yazılmalarına yardım eder."))));
            terms.TextChanged += delegate { Expire(); };
            Add(ShownWhile(() => HasText, Wide(Text.Get("Metne Dön"), Glyph.Back, delegate { if (Left != null) Left(); })),
                ShownWhile(() => !Project.HasMicAudio, Hint(Text.Get(Project.Screen.IsFilm ? "Bu videoda Kadraj'ın açabildiği bir ses yok; yazıya dökülecek konuşma da yok."
                    : "Bu kayıtta mikrofon sesi yok. Kadraj yalnızca mikrofona söylenenleri yazıya döker. Kaydederken bir mikrofon seçersen burada metnini görürsün."), Glyph.MicrophoneOff)),
                ShownWhile(() => Model.Speech.IsBusy, Ui.Column(8, Hint(Text.Get("Bu kaydın metni var ama şu an açılamıyor. Yedekleme gibi başka bir program dosyayı kullanıyor olabilir."), Glyph.Warning, true),
                    Wide(Text.Get("Yeniden Dene"), Glyph.Refresh, model.Speech.Reload))),
                ShownWhile(() => Project.HasMicAudio && Model.Speech.IsRunning, Running()),
                ShownWhile(() => Project.HasMicAudio && !Model.Speech.IsRunning && !Model.Speech.IsBusy, Ui.Column(10,
                    Trouble(() => Model.Speech.Problem, () => Model.Speech.Cause), Notice(), ShownWhile(() => !HasText, Intro()), Account(), ShownWhile(() => IsConnected, speech))));
            Below = new Border { Child = ShownWhile(() => Project.HasMicAudio && IsConnected && !Model.Speech.IsRunning && !Model.Speech.IsBusy, Order()) };
            model.Speech.Changed += Expire;
            OfferLanguage();
        }

        bool HasText { get { return Model.Speech.Spoken != null; } }

        /// <summary>Only what is missing in the text is wanted, in its language: two languages would not become one text.</summary>
        public bool IsCompleting
        {
            get { return isCompleting && HasText && Model.Speech.Missing.Count > 0; }
            set
            {
                isCompleting = value;
                Expire();
            }
        }

        List<Passage> Wanted { get { return IsCompleting ? Model.Speech.Missing : Passage.Of(Project.Clips); } }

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
            Button start = Ui.Button("", Begin, "AccentButton");
            start.Height = 34;
            OnUpdate(delegate
            {
                string length = Format.Roughly(LengthOf(Wanted)), cost = Format.Dollars(Recognizer.CostOf(Wanted));
                price.Text = IsCompleting ? Text.Format("Eksik bölümler: %@. Yaklaşık tutarı: %@, kendi Wiro hesabından.", length, cost) : Text.Format("Videodaki konuşma: %@. Yaklaşık tutarı: %@, kendi Wiro hesabından.", length, cost);
                privacy.Text = Text.Get(Project.Screen.IsFilm ? "Wiro'ya yalnızca videoda kalan bölümlerin sesi ve yukarıdaki özel adlar gider; görüntü gitmez."
                    : "Wiro'ya yalnızca videoda kalan bölümlerin mikrofon sesi ve yukarıdaki özel adlar gider; görüntü gitmez.") + " "
                    + (WiroAccount.KeepsFiles ? Text.Get("Anahtarının silme izni olmadığı için ses orada bir ay kalır.") : Text.Get("Metin gelince ses oradan silinir."))
                    + (terms.Text.Trim().Length > 0 ? " " + Text.Get("Yazdığın adlar Wiro'daki iş kaydında kalır.") : "");
                Ui.SetContent(start, IsCompleting ? Text.Get("Eksikleri Yazıya Dök") : Text.Get("Yazıya Dök"), Glyph.Edit);
            });
            return new Border
            {
                BorderBrush = Theme.Brush(0x17FFFFFF), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 10, 12, 12),
                Child = Ui.Column(8, price, privacy, ShownWhile(() => HasText && !IsCompleting,
                    Small(Text.Get("Yeni metin şimdikinin yerine geçer. Kestiğin yerler kesik kalır. Düzeltmelerin de aynı söz yeniden duyulursa korunur."))), start)
            };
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
            Choose(now);
            AutomationProperties.SetName(language, Text.Get("Dil"));
            language.SelectionChanged += delegate
            {
                if (isOffering) return;
                Settings.Shared.SpeechLanguage = ((SpokenLanguage)language.SelectedItem).Code;
                Settings.Shared.Save();
            };
        }

        void Choose(string code)
        {
            for (int i = language.Items.Count - 1; i >= 0; i--)
            {
                if (i > 0 && ((SpokenLanguage)language.Items[i]).Code != code) continue;
                language.SelectedIndex = i;
                return;
            }
        }

        /// <summary>The language of the text that is there, whatever was chosen for another recording since. That choice stays.</summary>
        public void OfferLanguage()
        {
            if (!HasText || Model.Speech.Spoken.Transcript.Language.Length == 0) return;
            isOffering = true;
            Choose(Model.Speech.Spoken.Transcript.Language);
            isOffering = false;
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

        /// <summary>Has written down what is wanted.</summary>
        public void Begin()
        {
            Remember();
            string spoken = IsCompleting ? Model.Speech.Spoken.Transcript.Language : ((SpokenLanguage)language.SelectedItem).Code;
            Model.Speech.Start(spoken.Length > 0 ? spoken : "auto", terms.Text, Wanted);
        }
    }
}
