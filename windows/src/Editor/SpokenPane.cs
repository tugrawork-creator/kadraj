using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;
using Text = Kadraj.App.Text;

namespace Kadraj.Editor
{
    /// <summary>
    /// The text of the recording with what can be done with it. Above it, scrolling along: what could be cleaned up. Below it,
    /// always in sight: what can be done with the words that are marked, or how all of this works.
    /// </summary>
    sealed class SpokenPane : Grid
    {
        /// <summary>Whoever wants to change more than a long sentence would not find it again in the field.</summary>
        const int MostCorrected = 40;

        readonly EditorModel model;
        readonly SpokenList list;

        // Above the text
        readonly Stack head;
        readonly Border news, missing;
        readonly Stack cleaning;
        readonly TextBlock newsText = Ui.Note(""), newsSign = Ui.Icon(Glyph.Check), missingText = Ui.Note("");
        /// <summary>What the button does; that some of the chosen words may be needed; what is lost with the pauses.</summary>
        readonly TextBlock promise = InspectorPage.Small(""), doubt = InspectorPage.Small(""), silence = InspectorPage.Small("");
        readonly WrapPanel chips = new WrapPanel { Margin = new Thickness(-4) };
        readonly Button clean;
        /// <summary>Filler words that are chosen although they may mean something, and sounds that are not.</summary>
        readonly HashSet<string> wanted = new HashSet<string>(), unwanted = new HashSet<string>();
        bool wantsSilence, isStale = true, isNew;
        List<Filler> fillers = new List<Filler>();
        bool[] doomed, lastKept;
        string[] lastTexts;

        // Below it
        readonly TextBlock about = Ui.Text("", 13.5, null, Theme.Text2);
        readonly Button correct, cut;
        readonly Stack guide, tools, writing;
        readonly TextBox field = new TextBox { Height = double.NaN, MinHeight = 38, MaxHeight = 104, Padding = new Thickness(11, 8, 11, 9), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        int firstWord, lastWord;
        /// <summary>The text that is being corrected right now.</summary>
        SpokenText corrected;

        /// <summary>The parts that nobody has listened to shall be written down too.</summary>
        public event Action Completing;

        public SpokenPane(EditorModel model)
        {
            this.model = model;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Above
            Button dismiss = Ui.IconButton(Glyph.Close, Text.Get("Kapat"), delegate { newsText.Text = ""; Refresh(); }, "IconButton", 11);
            dismiss.Width = dismiss.Height = 28;
            dismiss.VerticalAlignment = VerticalAlignment.Top;
            dismiss.Margin = new Thickness(-6, -5, -7, -5);
            news = InspectorPage.Hint(newsText, newsSign, dismiss, null);
            missing = InspectorPage.Hint(missingText, Ui.Icon(Glyph.Info), null, InspectorPage.Wide(Text.Get("Eksikleri Yazıya Dök"), null, delegate { if (Completing != null) Completing(); }));
            clean = InspectorPage.Wide("", Glyph.Cut, Clean);
            cleaning = Ui.Column(20, InspectorPage.Section(Text.Get("Temizle"), chips, Ui.Column(5, promise, doubt, silence), clean), InspectorPage.Divider());
            head = Ui.Column(14, news, missing, cleaning);

            list = new SpokenList(model, head);
            list.Asked += Correct;
            Children.Add(list);

            // Below
            TextBlock sign = Ui.Icon(Glyph.Cut, 18, Theme.Text2);
            guide = Ui.Middle(Ui.Row(13, sign, Ui.Stretch(Ui.Middle(Ui.Note(Text.Get("Fareyle birkaç söz seç. Metinden kestiğin söz videodan da çıkar."), 13.5)))));
            Typography.SetNumeralAlignment(about, FontNumeralAlignment.Tabular);
            cut = Action("", Glyph.Cut, model.CutMarked, "AccentButton");
            correct = Action(Text.Get("Düzelt"), Glyph.Edit, Correct);
            tools = Ui.Column(10, about, Ui.Row(8, Ui.Stretch(cut), Ui.Stretch(correct)));
            AutomationProperties.SetName(field, Text.Get("Düzeltilmiş metin"));
            writing = Ui.Column(10, field, Ui.Row(8, Ui.Stretch(Action(Text.Get("Kaydet"), Glyph.Check, Take, "AccentButton")), Ui.Stretch(Action(Text.Get("Vazgeç"), null, Stop))));
            Ui.Show(writing, false);
            field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                if (e.Key == Key.Enter) Take();
                else Stop();
            };
            // As high as with the buttons, so that the text does not move when somebody marks a word.
            Grid all = new Grid { MinHeight = 67 };
            foreach (Stack each in new[] { guide, tools, writing }) all.Children.Add(each);
            Border below = Theme.Paint(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 14, 15, 16), Child = all }, Border.BorderBrushProperty, Theme.Line);
            SetRow(below, 1);
            Children.Add(below);

            ContextMenuOpening += OpenMenu;
            ContextMenu = new ContextMenu();
            model.Changed += Expire;
            model.StateChanged += Expire;
            model.Speech.Changed += Expire;
            model.Replacing += Commit;
            IsVisibleChanged += delegate
            {
                if (!IsVisible)
                {
                    Commit();
                    model.Marked = null;
                }
                else if (isStale) Refresh();
            };
        }

        static Button Action(string title, string glyph, Action action, string style = "Button")
        {
            Button b = Ui.Button(title, action, style, glyph);
            b.Height = 38;
            b.Padding = new Thickness(8, 0, 8, 0);
            Look.SetRadius(b, new CornerRadius(12));
            return b;
        }

        // ------------------------------------------------------------------ What is shown

        void Expire()
        {
            isStale = true;
            if (IsVisible) Refresh();
        }

        void Refresh()
        {
            isStale = false;
            Transcription speech = model.Speech;
            SpokenText spoken = speech.Spoken;
            if (spoken == null) return;
            if (lastKept != speech.Kept || lastTexts != speech.Texts) Search();

            missingText.Text = Text.Format("Videonun bir bölümü (%@) henüz yazıya dökülmedi. Yaklaşık tutarı: %@.",
                Format.Roughly(TranscribePage.LengthOf(speech.Missing)), Format.Dollars(Recognizer.CostOf(speech.Missing)).Replace(' ', '\u00A0'));
            bool hasNews = newsText.Text.Length > 0, isIncomplete = speech.Missing.Count > 0, isUntidy = chips.Children.Count > 0;
            Ui.Show(news, hasNews);
            Ui.Show(missing, isIncomplete);
            Ui.Show(cleaning, isUntidy);
            head.Margin = hasNews || isIncomplete || isUntidy ? new Thickness(16, 16, 15, 16) : new Thickness(16, 10, 15, 0);

            // Whoever goes on to other words has finished with these.
            if (corrected != null && corrected != spoken) Stop();
            else if (corrected != null && !IsStillMarked()) Take();
            ShowMarked();
            if (!isNew) return;
            isNew = false;
            list.GoToTop();
        }

        /// <summary>A text has just been made. It is read from its beginning, where the news are.</summary>
        public void Announce(string about)
        {
            isNew = true;
            newsText.Text = about;
            bool isFine = model.Speech.Problem == null;
            newsSign.Text = isFine ? Glyph.Check : Glyph.Warning;
            Theme.Paint(newsSign, TextBlock.ForegroundProperty, isFine ? Theme.Good : Theme.Warning);
            wanted.Clear();
            unwanted.Clear();
            wantsSilence = false;
            lastKept = null;
            Expire();
        }

        void ShowMarked()
        {
            ItemRange? marked = model.Marked;
            Ui.Show(guide, corrected == null && !marked.HasValue);
            Ui.Show(tools, corrected == null && marked.HasValue);
            Ui.Show(writing, corrected != null);
            if (!marked.HasValue) return;
            int first, last;
            bool hasWords = WordsOf(marked, out first, out last);
            // In the video, not in the recording: clips may be faster, and something may be cut out already.
            double after = model.DurationWithoutMarked;
            string length = Format.Length(Math.Abs(model.Duration - after));
            bool isCut = model.IsMarkedCut;
            about.Text = (hasWords ? Text.Format("%lld kelime", last - first + 1) : Text.Get("Sessizlik")) + " · "
                + (after == 0 ? Text.Get("videoda başka bir şey yok") : isCut ? Text.Format("video %@ uzar", length) : Text.Format("video %@ kısalır", length));
            Ui.Show(correct, hasWords);
            correct.IsEnabled = last - first < MostCorrected;
            Ui.Explain(correct, correct.IsEnabled ? Text.Get("Yanlış duyulan sözleri düzelt. Video değişmez.") : Text.Get("Bir seferde en çok 40 kelime düzeltilebilir."));
            cut.IsEnabled = after > 0;
            Ui.SetContent(cut, isCut ? Text.Get("Geri Getir") : Text.Get("Kes"), isCut ? Glyph.Undo : Glyph.Cut);
            Ui.Explain(cut, isCut ? Text.Get("Seçili sözleri videoya geri koyar (Delete)") : cut.IsEnabled ? Text.Get("Seçili sözleri videodan çıkarır (Delete)") : Text.Get("Videoda en az bir bölüm kalmalı."));
        }

        /// <summary>The first and the last word of what is marked; false if it is only a pause.</summary>
        bool WordsOf(ItemRange? range, out int first, out int last)
        {
            first = 0;
            last = -1;
            if (!range.HasValue) return false;
            SpokenItem[] items = model.Speech.Spoken.Items;
            int a = range.Value.First, b = range.Value.Last;
            while (a <= b && items[a].IsPause) a++;
            while (b >= a && items[b].IsPause) b--;
            if (a > b) return false;
            first = items[a].Word;
            last = items[b].Word;
            return true;
        }

        // ------------------------------------------------------------------ Cleaning up

        /// <summary>What could go: sounds, empty words and long pauses that the video still has.</summary>
        void Search()
        {
            Transcription speech = model.Speech;
            SpokenText spoken = speech.Spoken;
            lastKept = speech.Kept;
            lastTexts = speech.Texts;
            fillers = Fillers.Find(lastTexts, spoken.Transcript.Language, spoken.WordsIn(lastKept));
            chips.Children.Clear();
            foreach (Filler f in fillers)
            {
                Filler each = f;
                Ui.Explain(Add(Text.Format("%@ · %lld", f.Name, f.Places.Count), IsChosen(f), delegate(bool on)
                {
                    HashSet<string> others = each.IsSound ? unwanted : wanted;
                    if (on == each.IsSound) others.Remove(each.Kind);
                    else others.Add(each.Kind);
                }), f.IsSound ? Text.Get("Bu sesi geçtiği her yerden çıkarır.") : Text.Get("Bu sözü geçtiği her yerden çıkarır."));
            }
            int pauses = 0;
            bool[] silent = new bool[spoken.Items.Length];
            for (int i = 0; i < silent.Length; i++) if (silent[i] = IsSilence(spoken, i)) pauses++;
            silence.Text = Text.Format("Bir saniyeden uzun duraklamalar, toplam %@. O sırada ekranda bir şey oluyorsa o da gider.", Format.Length(model.Duration - model.DurationWithout(silent)));
            if (pauses > 0) Ui.Explain(Add(Text.Format("Sessizlik · %lld", pauses), wantsSilence, delegate(bool on) { wantsSilence = on; }), silence.Text);
            Doom();
        }

        /// <summary>A pause that somebody has listened to. Where nobody has, anything may be said.</summary>
        bool IsSilence(SpokenText spoken, int i)
        {
            SpokenItem p = spoken.Items[i];
            return p.IsPause && lastKept[i] && TranscribePage.LengthOf(Passage.Without(new List<Passage> { new Passage { Start = p.From, End = p.To } }, spoken.Transcript.Covered)) < 0.1;
        }

        bool IsChosen(Filler f)
        {
            return f.IsSound ? !unwanted.Contains(f.Kind) : wanted.Contains(f.Kind);
        }

        ToggleButton Add(string title, bool on, Action<bool> changed)
        {
            ToggleButton b = new SwitchButton { Style = Theme.Style("Chip"), Height = 32, FontSize = 13.5, Content = new TextBlock { Text = title }, IsChecked = on, Margin = new Thickness(4) };
            AutomationProperties.SetName(b, title);
            b.Click += delegate
            {
                changed(b.IsChecked == true);
                Doom();
            };
            chips.Children.Add(b);
            return b;
        }

        /// <summary>Marks in the text what the button would cut out, and says on it how long that is.</summary>
        void Doom()
        {
            SpokenText spoken = model.Speech.Spoken;
            doomed = new bool[spoken.Items.Length];
            foreach (Filler f in fillers)
            {
                if (!IsChosen(f)) continue;
                foreach (int word in f.Places)
                    for (int i = spoken.Places[word]; i <= spoken.Places[word + f.Length - 1]; i++) doomed[i] = true;
            }
            if (wantsSilence) for (int i = 0; i < doomed.Length; i++) doomed[i] |= IsSilence(spoken, i);
            double after = model.DurationWithout(doomed), length = model.Duration - after;
            clean.IsEnabled = length > 0 && after > 0;
            Ui.SetContent(clean, length > 0 ? Text.Format("Seçilenleri Kes (%@)", Format.Length(length)) : Text.Get("Seçilenleri Kes"), Glyph.Cut);
            Ui.Explain(clean, length > 0 && after == 0 ? Text.Get("Videoda en az bir bölüm kalmalı.") : Text.Get("Seçtiklerini videodan çıkarır. Tek adımda geri alabilirsin."));
            promise.Text = Text.Get(length > 0 ? "Metinde altı çizili olanlar videodan çıkar." : "Videodan çıksın istediklerini seç.");
            List<string> doubtful = new List<string>();
            foreach (Filler f in fillers) if (!f.IsSound && IsChosen(f)) doubtful.Add(f.Name);
            doubt.Text = Text.Format("“%@” bazen anlamlıdır; kesmeden önce metne bak.", string.Join("”, “", doubtful));
            Ui.Show(doubt, doubtful.Count > 0);
            Ui.Show(silence, wantsSilence);
            list.DoomedItems = doomed;
        }

        void Clean()
        {
            model.Marked = null;
            model.CutItems(doomed, Text.Get("Metni Temizle"));
        }

        // ------------------------------------------------------------------ Correcting

        bool IsStillMarked()
        {
            int first, last;
            return WordsOf(model.Marked, out first, out last) && first == firstWord && last == lastWord;
        }

        /// <summary>A field with the words that are marked.</summary>
        public void Correct()
        {
            if (model.Speech.Spoken == null || !WordsOf(model.Marked, out firstWord, out lastWord) || lastWord - firstWord >= MostCorrected) return;
            model.Pause();
            corrected = model.Speech.Spoken;
            field.Text = Plain(firstWord, lastWord, false);
            field.IsUndoEnabled = false;        // the field had other words before
            field.IsUndoEnabled = true;
            field.FlowDirection = Letters.IsFromRight(corrected.Transcript.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            ShowMarked();
            field.UpdateLayout();
            field.Focus();
            field.SelectAll();
        }

        /// <summary>Whoever goes on to something else has finished writing.</summary>
        public void Commit()
        {
            if (corrected != null) Take();
        }

        void Take()
        {
            string text = field.Text;
            Stop();
            model.CorrectText(firstWord, lastWord, text);
        }

        void Stop()
        {
            corrected = null;
            bool hadFocus = field.IsKeyboardFocusWithin;
            ShowMarked();
            Window window = Window.GetWindow(this);
            if (hadFocus && window != null) window.Focus();
        }

        // ------------------------------------------------------------------ Copying

        /// <param name="onlyKept">As the video has it: without the words that were cut out, and one line for each sentence</param>
        string Plain(int first, int last, bool onlyKept)
        {
            Transcription speech = model.Speech;
            SpokenText spoken = speech.Spoken;
            string[] texts = onlyKept ? spoken.Shown(spoken.WordsIn(speech.Kept), speech.Texts) : speech.Texts;
            StringBuilder b = new StringBuilder();
            string before = null;
            int sentence = -1;
            for (int i = first; i <= last; i++)
            {
                string text = texts[i];
                if (text.Length == 0) continue;
                int now = spoken.Transcript.SentenceOf(i);
                if (before != null) b.Append(onlyKept && now != sentence ? Environment.NewLine : Letters.HasSpaceBetween(before, text) ? " " : "");
                b.Append(text);
                before = text;
                sentence = now;
            }
            return b.ToString();
        }

        /// <summary>True if something is marked. What is cut out is copied only if there is nothing else.</summary>
        public bool CopyMarked()
        {
            int first, last;
            if (model.Speech.Spoken == null || !WordsOf(model.Marked, out first, out last)) return false;
            Ui.Copy(Plain(first, last, !model.IsMarkedCut));
            return true;
        }

        public void CopyAll()
        {
            if (model.Speech.Spoken != null) Ui.Copy(Plain(0, model.Speech.Spoken.Words.Length - 1, true));
        }

        void OpenMenu(object sender, ContextMenuEventArgs e)
        {
            ContextMenu.Items.Clear();
            if (model.Speech.Spoken == null || corrected != null)
            {
                e.Handled = true;       // the field has a menu of its own
                return;
            }
            if (model.Marked.HasValue)
            {
                bool isCut = model.IsMarkedCut;
                int first, last;
                bool hasWords = WordsOf(model.Marked, out first, out last);
                ContextMenu.Items.Add(Ui.MenuItem(isCut ? Text.Get("Geri Getir") : Text.Get("Kes"), model.CutMarked, isCut ? Glyph.Undo : Glyph.Cut, "Delete"));
                if (hasWords && last - first < MostCorrected) ContextMenu.Items.Add(Ui.MenuItem(Text.Get("Düzelt"), Correct, Glyph.Edit));
                if (hasWords) ContextMenu.Items.Add(Ui.MenuItem(Text.Get("Kopyala"), delegate { CopyMarked(); }, Glyph.Copy, "Ctrl+C"));
                ContextMenu.Items.Add(new Separator());
            }
            ContextMenu.Items.Add(Ui.MenuItem(Text.Get("Tüm Metni Kopyala"), CopyAll, Glyph.Copy));
        }
    }
}
