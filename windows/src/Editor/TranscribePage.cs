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
    /// What comes before there is a text: the language and the button; then how far it is. This computer does all of it by
    /// itself, for nothing.
    /// </summary>
    sealed class TranscribePage : InspectorPage
    {
        sealed class SpokenLanguage
        {
            public string Code, Name;

            public override string ToString()
            {
                return Name;
            }
        }

        readonly Picker language = new Picker();
        bool isCompleting, isOffering;

        /// <summary>The user would rather go on with the text that is there.</summary>
        public event Action Left;
        /// <summary>The button: it can always be seen, however small the window is.</summary>
        public readonly Border Below;

        public TranscribePage(EditorModel model) : base(model)
        {
            isOffering = true;
            FillLanguages();
            isOffering = false;
            AutomationProperties.SetName(language, Text.Get("Dil"));
            language.SelectionChanged += delegate
            {
                if (isOffering || language.SelectedItem == null) return;
                Settings.Shared.SpeechLanguage = ((SpokenLanguage)language.SelectedItem).Code;
                Settings.Shared.Save();
                Expire();
            };
            // One that only Kadraj 2 knew is not in the list. Whoever then chooses what already stands there has chosen it, too.
            language.DropDownClosed += delegate { KeepLanguage(); };
            Button back = Wide(Text.Get("Metne Dön"), Glyph.Back, delegate { if (Left != null) Left(); });
            back.HorizontalAlignment = HorizontalAlignment.Left;
            string silent = Text.Get(Project.Screen.IsFilm ? "Bu videoda Kadraj'ın açabildiği bir ses yok; yazıya dökülecek konuşma da yok."
                : "Bu kayıtta mikrofon sesi yok. Kadraj yalnızca mikrofona söylenenleri yazıya döker. Kaydederken bir mikrofon seçersen burada metnini görürsün.");
            TextBlock problem = Ui.Note(""), cannot = Ui.Note("");
            OnUpdate(delegate
            {
                problem.Text = Model.Speech.Problem ?? "";
                cannot.Text = Text.Get(SpeechModel.Languages.Length == 0 ? "Bu Windows'ta konuşma tanıma parçası yok, o yüzden bu bilgisayar konuşmayı yazıya dökemiyor."
                    : "Kadraj şimdilik yalnızca Türkçe ve İngilizce yazıya döküyor, bu metnin dili başka. Baştan döktürürsen şimdiki yazı gider.");
            });
            Add(ShownWhile(() => HasText, back),
                ShownWhile(() => Model.Speech.IsBusy, Hint(Ui.Note(Text.Get("Bu kaydın metni var ama şu an açılamıyor. Yedekleme gibi başka bir program dosyayı kullanıyor olabilir.")), Ui.Icon(Glyph.Warning, 18, Theme.Warning), null,
                    Wide(Text.Get("Yeniden Dene"), Glyph.Refresh, model.Speech.Reload))),
                ShownWhile(() => Model.Speech.IsRunning, Running()),
                ShownWhile(() => IsReady && Model.Speech.Problem != null, Hint(problem, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, null)),
                // Whoever has just been told that something went wrong knows what this is about.
                ShownWhile(() => !HasText && !Model.Speech.IsRunning && !Model.Speech.IsBusy && Model.Speech.Problem == null, Welcome()),
                ShownWhile(() => !Project.HasMicAudio, Hint(Ui.Note(silent), Ui.Icon(Glyph.MicrophoneOff), null, null)),
                ShownWhile(() => IsReady && (Chosen == null || IsForeign), Hint(cannot, Ui.Icon(Glyph.Info, 18), null, null)),
                ShownWhile(() => IsReady && Chosen != null, Section(() => !HasText ? Text.Get("Konuşma") : IsCompleting ? Text.Get("Eksikleri Yazıya Dök") : Text.Get("Yeniden Yazıya Dök"),
                    ShownWhile(() => HasText && !IsCompleting, Small(Text.Get("Yeni metin şimdikinin yerine geçer. Kestiğin yerler kesik kalır. Düzeltmelerin de aynı söz yeniden duyulursa korunur."))),
                    ShownWhile(() => Given.Length == 0, Ui.Column(8, Caption(Text.Get("Konuşmanın dili")), language)),
                    ShownWhile(() => IsCompleting, Small(Text.Get("Yalnızca metinde olmayan bölümler dinlenir."))))));
            Below = new Border { Child = ShownWhile(() => IsReady && Chosen != null, Order()) };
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

        /// <summary>That of the text that is to be completed. Empty: the user chooses one.</summary>
        string Given { get { return IsCompleting ? Model.Speech.Spoken.Transcript.Language : ""; } }

        /// <summary>The text is to be completed, but nobody knows its language.</summary>
        public bool AsksLanguage { get { return IsCompleting && Given.Length == 0; } }

        string Wish
        {
            get { return Given.Length > 0 ? Given : language.SelectedItem == null ? "" : ((SpokenLanguage)language.SelectedItem).Code; }
        }

        /// <summary>The text is in a language that only Kadraj 2 could write down: once it is replaced, nothing brings it back.</summary>
        public bool IsForeign
        {
            get { return HasText && Model.Speech.Spoken.Transcript.Language.Length > 0 && SpeechModel.For(Model.Speech.Spoken.Transcript.Language) == null; }
        }

        /// <summary>Null: this computer does not know the language, or none at all.</summary>
        SpeechModel Chosen { get { return SpeechModel.For(Wish); } }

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

        /// <summary>That it costs nothing and stays here, and the button.</summary>
        UIElement Order()
        {
            TextBlock note = Small(""), safe = Ui.Icon(Glyph.Lock, 14, Theme.Text2);
            safe.VerticalAlignment = VerticalAlignment.Top;
            safe.Margin = new Thickness(0, 2, 0, 0);
            Button start = Ui.Button("", Begin, "AccentButton");
            start.Height = 44;
            Look.SetRadius(start, new CornerRadius(14));
            OnUpdate(delegate
            {
                SpeechModel model = Chosen;
                if (model == null) return;
                note.Text = Text.Get("Ücretsiz. Hepsi bu bilgisayarda olur, sesin dışarı çıkmaz.") + FirstTime(model);
                Ui.SetContent(start, IsCompleting ? Text.Get("Eksikleri Yazıya Dök") : Text.Get("Yazıya Dök"), Glyph.Edit);
            });
            Border all = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 14, 15, 16), Child = Ui.Column(12, Ui.Row(9, safe, Ui.Stretch(note)), start) };
            return Theme.Paint(all, Border.BorderBrushProperty, Theme.Line);
        }

        /// <summary>What has to be fetched before the first time, as a sentence that follows another one; "" if it is there.</summary>
        internal static string FirstTime(SpeechModel model)
        {
            return model.IsHere ? "" : " " + Text.Format("İlk seferde konuşma dosyası iner (%@), sonra internet gerekmez.", Format.Bytes(model.Size));
        }

        /// <summary>The way to the text in a few steps: what is done, what is being done and how far, and what comes then.</summary>
        UIElement Running()
        {
            UIElement fetched = Steps(() => Model.Speech.Fetches, new[] { Recognizer.Fetching, Recognizer.Preparing, Recognizer.Recognizing },
                    Text.Get("Konuşma dosyası iner"), Text.Get("Ses dinlenir"), Text.Get("Yazıya dökülür")),
                known = Steps(() => !Model.Speech.Fetches, new[] { Recognizer.Preparing, Recognizer.Recognizing }, Text.Get("Ses dinlenir"), Text.Get("Yazıya dökülür"));
            return Section(Text.Get("Yazıya dökülüyor…"), fetched, known, Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin. Uzun kayıtlar birkaç dakika sürer.")), Wide(Text.Get("Vazgeç"), Glyph.Close, Model.Speech.Cancel));
        }

        /// <param name="stages">Which stage of the work each of them is</param>
        UIElement Steps(Func<bool> condition, int[] stages, params string[] names)
        {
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
                int stage = Array.IndexOf(stages, speech.Stage);
                if (!speech.IsRunning || stage < 0) return;
                for (int i = 0; i < names.Length; i++)
                {
                    Ui.Show(signs[i], i < stage);
                    Ui.Show(numbers[i], i > stage);
                    texts[i].FontWeight = i == stage ? FontWeights.Bold : FontWeights.Normal;
                    Theme.Paint(texts[i], TextBlock.ForegroundProperty, i == stage ? Theme.Text : i < stage ? Theme.Text2 : Theme.Text3);
                }
                Grid.SetRow(now, stage);
                Grid.SetRow(done, stage);
                done.Text = Text.Percent(Math.Floor(speech.Progress * 100) / 100);
            });
            return ShownWhile(condition, steps);
        }

        // ------------------------------------------------------------------ Beginning

        /// <summary>Every language under its own name: whoever speaks it can read that. That of the user comes first, or English.</summary>
        void FillLanguages()
        {
            string own = Text.IsTurkish ? "tr" : Text.Culture.TwoLetterISOLanguageName;
            if (Array.IndexOf(SpeechModel.Languages, own) < 0) own = "en";
            foreach (string code in SpeechModel.Languages)
            {
                SpokenLanguage l = new SpokenLanguage { Code = code, Name = NameOf(code) };
                if (code == own) language.Items.Insert(0, l);
                else language.Items.Add(l);
            }
            Choose(Settings.Shared.SpeechLanguage);
        }

        /// <summary>The first one if that is not there</summary>
        void Choose(string code)
        {
            for (int i = language.Items.Count - 1; i >= 0; i--)
            {
                if (i > 0 && ((SpokenLanguage)language.Items[i]).Code != code) continue;
                language.SelectedIndex = i;
                return;
            }
        }

        /// <summary>
        /// The language of the text that is there, whatever was chosen for another recording since: that choice stays, and is
        /// offered where the text is in a language that only Kadraj 2 knew.
        /// </summary>
        public void OfferLanguage()
        {
            if (!HasText || Model.Speech.Spoken.Transcript.Language.Length == 0) return;
            string there = Model.Speech.Spoken.Transcript.Language;
            isOffering = true;
            Choose(SpeechModel.For(there) != null ? there : Settings.Shared.SpeechLanguage);
            isOffering = false;
        }

        static string NameOf(string code)
        {
            CultureInfo c = CultureInfo.GetCultureInfo(code);
            string name = c.NativeName;
            return char.ToUpper(name[0], c) + name.Substring(1);
        }

        /// <summary>Has written down what is wanted.</summary>
        public void Begin()
        {
            if (Given.Length == 0) KeepLanguage();
            Model.Speech.Start(Wish, Wanted);
        }

        /// <summary>
        /// Nobody has chosen one yet, or it was one that only Kadraj 2 knew: from now on it is this one, for the page "Yapay Zekâ" as well.
        /// That of the text that is there says nothing about other recordings (OfferLanguage).
        /// </summary>
        void KeepLanguage()
        {
            if (Chosen == null || SpeechModel.For(Settings.Shared.SpeechLanguage) != null || HasText && Model.Speech.Spoken.Transcript.Language == Wish) return;
            Settings.Shared.SpeechLanguage = Wish;
            Settings.Shared.Save();
        }
    }
}
