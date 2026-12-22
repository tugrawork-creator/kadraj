using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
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
            terms.TextChanged += delegate { Expire(); };
            Button back = Wide(Text.Get("Metne Dön"), Glyph.Back, delegate { if (Left != null) Left(); });
            back.HorizontalAlignment = HorizontalAlignment.Left;
            string silent = Text.Get(Project.Screen.IsFilm ? "Bu videoda Kadraj'ın açabildiği bir ses yok; yazıya dökülecek konuşma da yok."
                : "Bu kayıtta mikrofon sesi yok. Kadraj yalnızca mikrofona söylenenleri yazıya döker. Kaydederken bir mikrofon seçersen burada metnini görürsün.");
            Add(ShownWhile(() => HasText, back),
                ShownWhile(() => Model.Speech.IsBusy, Hint(Ui.Note(Text.Get("Bu kaydın metni var ama şu an açılamıyor. Yedekleme gibi başka bir program dosyayı kullanıyor olabilir.")), Ui.Icon(Glyph.Warning, 18, Theme.Warning), null,
                    Wide(Text.Get("Yeniden Dene"), Glyph.Refresh, model.Speech.Reload))),
                ShownWhile(() => Model.Speech.IsRunning, Running()),
                Trouble(() => IsReady ? Model.Speech.Problem : null, () => Model.Speech.Cause), Notice(() => IsReady),
                // Whoever has just been told that something went wrong knows what this is about.
                ShownWhile(() => !HasText && !Model.Speech.IsRunning && !Model.Speech.IsBusy && (!IsConnected || Model.Speech.Problem == null && WiroAccount.Notice == null), Welcome()),
                ShownWhile(() => !Project.HasMicAudio, Hint(Ui.Note(silent), Ui.Icon(Glyph.MicrophoneOff), null, null)),
                ShownWhile(() => IsReady && !IsConnected, Beginning()),
                ShownWhile(() => IsReady && IsConnected, Section(() => !HasText ? Text.Get("Konuşma") : IsCompleting ? Text.Get("Eksikleri Yazıya Dök") : Text.Get("Yeniden Yazıya Dök"),
                    ShownWhile(() => HasText && !IsCompleting, Small(Text.Get("Yeni metin şimdikinin yerine geçer. Kestiğin yerler kesik kalır. Düzeltmelerin de aynı söz yeniden duyulursa korunur."))),
                    ShownWhile(() => !IsCompleting, Ui.Column(8, Caption(Text.Get("Dil")), language)),
                    Ui.Column(8, Caption(Text.Get("Özel adlar")), terms, Small(Text.Get("Kişi, ürün ve şirket adlarını virgülle ayırarak yaz; doğru yazılmalarına yardım eder."))))),
                ShownWhile(() => IsReady && IsConnected, Connected()));
            Below = new Border { Child = ShownWhile(() => IsReady && IsConnected, Order()) };
            model.Speech.Changed += Expire;
            OfferLanguage();
        }

        bool HasText { get { return Model.Speech.Spoken != null; } }
        /// <summary>There is something to write down, and nothing in the way.</summary>
        bool IsReady { get { return Project.HasMicAudio && !Model.Speech.IsRunning && !Model.Speech.IsBusy; } }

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

        static UIElement Welcome()
        {
            TextBlock title = Heading(Text.Get("Konuşman metne dönüşsün"));
            title.FontSize = 18;
            title.TextWrapping = TextWrapping.Wrap;
            return Ui.Column(16, Sample(), Ui.Column(6, title, Ui.Note(Text.Get("Metinden bir cümleyi sil, videodan da çıksın. Altyazı ve YouTube için başlık da bu metinden gelir."), 14)));
        }

        /// <summary>What it is good for, in one picture: words are struck out of a text, and the video has a gap where they were said.</summary>
        static UIElement Sample()
        {
            string[] words = Text.Get("Önce şunu [ııı şey] açıyoruz").Split('[', ']');
            Grid all = new Grid();
            foreach (double height in new double[] { 28, 34 }) all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
            for (int i = 0; i < words.Length; i++) all.ColumnDefinitions.Add(new ColumnDefinition { Width = i < 2 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            Action<UIElement, int, int> put = delegate(UIElement e, int row, int column)
            {
                Grid.SetRow(e, row);
                Grid.SetColumn(e, column);
                all.Children.Add(e);
            };
            // The words and the piece of the video that go are one thing.
            Border gone = Theme.Paint(new Border { CornerRadius = new CornerRadius(8), Opacity = 0.16 }, Border.BackgroundProperty, Theme.Orange);
            Grid.SetRowSpan(gone, 2);
            put(gone, 0, 1);
            for (int i = 0; i < words.Length; i++)
            {
                bool isCut = i == 1;
                TextBlock text = Ui.Margin(Ui.Text(words[i].Trim(), 15, null, isCut ? Theme.Orange : Theme.Text), i == 0 ? 0 : 8, 0, i == 2 ? 0 : 8, 0);
                if (isCut) text.TextDecorations = TextDecorations.Strikethrough;
                put(text, 0, i);
                if (isCut) put(Ui.Icon(Glyph.Cut, 15, Theme.Orange), 1, i);
                else put(Theme.Paint(new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(i == 0 ? 0 : 3, 0, i == 0 ? 3 : 0, 0), Child = new Voice(i * 7) }, Border.BackgroundProperty, Theme.FillOver), 1, i);
            }
            return new Border { Background = Theme.Lane, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 14), Child = all };
        }

        /// <summary>A voice as it looks in the timeline of a program like this, as long as there is room for it.</summary>
        sealed class Voice : FrameworkElement
        {
            static readonly DependencyProperty ColorProperty = DependencyProperty.Register("Color", typeof(Brush), typeof(Voice), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            const double Step = 5, Thick = 2.5, Beside = 10;

            readonly int first;

            public Voice(int first)
            {
                this.first = first;
                Theme.Paint(this, ColorProperty, Theme.Text2);
            }

            protected override void OnRender(DrawingContext d)
            {
                int count = (int)((ActualWidth - 2 * Beside + Step - Thick) / Step);
                double x = (ActualWidth - count * Step + Step - Thick) / 2;
                for (int i = 0; i < count; i++)
                {
                    double height = 4 + 15 * Math.Abs(Math.Sin((first + i) * 1.3) * Math.Cos((first + i) * 0.45));
                    d.DrawRoundedRectangle((Brush)GetValue(ColorProperty), null, new Rect(x + i * Step, (ActualHeight - height) / 2, Thick, height), Thick / 2, Thick / 2);
                }
            }
        }

        /// <summary>What it will cost, what leaves the computer, and the button.</summary>
        UIElement Order()
        {
            TextBlock price = Value(""), length = Small(""), privacy = Small(""), safe = Ui.Icon(Glyph.Lock, 14, Theme.Text2);
            price.FontWeight = FontWeights.ExtraBold;
            safe.VerticalAlignment = VerticalAlignment.Top;
            safe.Margin = new Thickness(0, 2, 0, 0);
            Button start = Ui.Button("", Begin, "AccentButton");
            start.Height = 44;
            Look.SetRadius(start, new CornerRadius(14));
            OnUpdate(delegate
            {
                price.Text = Format.Dollars(Recognizer.CostOf(Wanted));
                length.Text = Text.Format(IsCompleting ? "Eksik bölümler: %@, kendi Wiro hesabından" : "%@ konuşma, kendi Wiro hesabından", Format.Roughly(LengthOf(Wanted)));
                bool hasNames = terms.Text.Trim().Length > 0;
                privacy.Text = (hasNames
                    ? Text.Get(Project.Screen.IsFilm ? "Wiro'ya yalnızca videoda kalan bölümlerin sesi ve yukarıdaki özel adlar gider; görüntü gitmez."
                        : "Wiro'ya yalnızca videoda kalan bölümlerin mikrofon sesi ve yukarıdaki özel adlar gider; görüntü gitmez.")
                    : Text.Get(Project.Screen.IsFilm ? "Wiro'ya yalnızca videoda kalan bölümlerin sesi gider; görüntü gitmez."
                        : "Wiro'ya yalnızca videoda kalan bölümlerin mikrofon sesi gider; görüntü gitmez.")) + " "
                    + (WiroAccount.KeepsFiles ? Text.Get("Anahtarının silme izni olmadığı için ses orada bir ay kalır.") : Text.Get("Metin gelince ses oradan silinir."))
                    + (hasNames ? " " + Text.Get("Yazdığın adlar Wiro'daki iş kaydında kalır.") : "");
                Ui.SetContent(start, IsCompleting ? Text.Get("Eksikleri Yazıya Dök") : Text.Get("Yazıya Dök"), Glyph.Edit);
            });
            Border all = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 14, 15, 16),
                Child = Ui.Column(12, Ui.Column(3, Ui.Row(8, Caption(Text.Get("Yaklaşık tutar")), Ui.Spacer(), price), length), Ui.Row(9, safe, Ui.Stretch(privacy)), start)
            };
            return Theme.Paint(all, Border.BorderBrushProperty, Theme.Line);
        }

        public static double LengthOf(List<Passage> parts)
        {
            double length = 0;
            foreach (Passage p in parts) length += p.Length;
            return length;
        }

        /// <summary>The way to the text in four steps: what is done, what is being done and how far, and what comes then.</summary>
        UIElement Running()
        {
            string[] names = { Text.Get("Ses hazırlanır"), Text.Get("Wiro'ya gönderilir"), Text.Get("Sıra beklenir"), Text.Get("Yazıya dökülür") };
            TextBlock[] texts = new TextBlock[names.Length], signs = new TextBlock[names.Length], numbers = new TextBlock[names.Length];
            Grid steps = new Grid();
            foreach (GridLength width in new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), GridLength.Auto }) steps.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Action<FrameworkElement, int, int> put = delegate(FrameworkElement e, int row, int column)
            {
                if (column == 0) e.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetRow(e, row);
                Grid.SetColumn(e, column);
                steps.Children.Add(e);
            };
            for (int i = 0; i < names.Length; i++)
            {
                steps.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
                put(texts[i] = Ui.Text(names[i], 14), i, 1);
                put(signs[i] = Ui.Icon(Glyph.Check, 15, Theme.Good), i, 0);
                put(numbers[i] = Ui.Margin(Ui.Text((i + 1).ToString(Text.Culture), 14, FontWeights.Bold, Theme.Text3), 4, 0, 0, 0), i, 0);
            }
            Spinner now = new Spinner(18);
            now.VerticalAlignment = VerticalAlignment.Center;
            put(now, 0, 0);
            TextBlock done = Value("");
            put(done, 0, 2);
            OnUpdate(delegate
            {
                Transcription speech = Model.Speech;
                int stage = speech.Stage;
                for (int i = 0; i < names.Length; i++)
                {
                    Ui.Show(signs[i], i < stage);
                    Ui.Show(numbers[i], i > stage);
                    texts[i].FontWeight = i == stage ? FontWeights.Bold : FontWeights.Normal;
                    Theme.Paint(texts[i], TextBlock.ForegroundProperty, i == stage ? Theme.Text : i < stage ? Theme.Text2 : Theme.Text3);
                }
                Grid.SetRow(now, stage);
                Grid.SetRow(done, stage);
                done.Text = stage <= Recognizer.Sending ? Text.Percent(Math.Floor(speech.Progress * 100) / 100) : "";
            });
            return Section(Text.Get("Yazıya dökülüyor…"), steps, Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin. Uzun kayıtlar birkaç dakika sürer.")), Wide(Text.Get("Vazgeç"), Glyph.Close, Model.Speech.Cancel));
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
