using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;
using Text = Kadraj.App.Text;

namespace Kadraj.Editor
{
    /// <summary>The text of the recording with what can be done with it: cutting, putting back, correcting, cleaning up.</summary>
    sealed class SpokenPane : Grid
    {
        /// <summary>Whoever wants to change more than a long sentence would not find it again in the field.</summary>
        const int MostCorrected = 40;

        readonly EditorModel model;
        readonly SpokenList list;

        // Above the text
        readonly Border news, missing;
        readonly Stack cleaning;
        readonly TextBlock newsText = Ui.Note("", 12), missingText = Ui.Note("", 12);
        readonly WrapPanel chips = new WrapPanel { Margin = new Thickness(-3) };
        readonly Button clean, complete;
        /// <summary>Filler words that are chosen although they may mean something, and sounds that are not.</summary>
        readonly HashSet<string> wanted = new HashSet<string>(), unwanted = new HashSet<string>();
        bool wantsSilence, isStale = true;
        List<Filler> fillers = new List<Filler>();
        bool[] doomed, lastKept;
        string[] lastTexts;

        // Below it
        readonly TextBlock about = Ui.Note("", 12);
        readonly Button correct, cut, save;
        readonly Stack tools, writing;
        readonly TextBox field = new TextBox { Height = double.NaN, MinHeight = 30, MaxHeight = 92, Padding = new Thickness(9, 5, 9, 6), TextWrapping = TextWrapping.Wrap };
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
            Button dismiss = Ui.IconButton(Glyph.Close, Text.Get("Kapat"), delegate { newsText.Text = ""; Refresh(); }, "IconButton", 10);
            dismiss.Width = dismiss.Height = 22;
            dismiss.VerticalAlignment = VerticalAlignment.Top;
            news = Surface(Ui.Row(8, Sign(Glyph.Check, Theme.Brush(0xFF4CD28A)), Ui.Stretch(newsText), dismiss));
            complete = InspectorPage.Wide(Text.Get("Eksikleri Yazıya Dök"), Glyph.Add, delegate { if (Completing != null) Completing(); });
            missing = Surface(Ui.Column(10, Ui.Row(8, Sign(Glyph.Info, Theme.Text2), Ui.Stretch(missingText)), complete));
            clean = InspectorPage.Wide("", Glyph.Cut, Clean);
            Ui.Explain(clean, Text.Get("Seçtiklerini videodan çıkarır. Tek adımda geri alabilirsin."));
            cleaning = InspectorPage.Section(Text.Get("Temizle"), chips, clean);
            Stack head = Ui.Column(10, news, missing, cleaning);
            head.Margin = new Thickness(12, 12, 12, 14);

            list = new SpokenList(model, head);
            list.Asked += Correct;
            Children.Add(list);

            // Below
            correct = Small(Text.Get("Düzelt"), Glyph.Edit, Correct);
            Ui.Explain(correct, Text.Get("Yanlış duyulan sözleri düzelt. Video değişmez."));
            cut = Small("", Glyph.Cut, model.CutMarked);
            tools = Ui.Row(6, Ui.Stretch(Ui.Middle(about)), correct, cut);
            save = Small(Text.Get("Kaydet"), Glyph.Check, Take);
            save.VerticalAlignment = VerticalAlignment.Bottom;
            AutomationProperties.SetName(field, Text.Get("Düzeltilmiş metin"));
            writing = Ui.Row(6, Ui.Stretch(field), save);
            Ui.Show(writing, false);
            field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                if (e.Key == Key.Enter) Take();
                else Stop();
            };
            Grid both = new Grid();
            both.Children.Add(tools);
            both.Children.Add(writing);
            Border below = new Border { BorderBrush = Theme.Brush(0x17FFFFFF), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 10, 12, 11), MinHeight = 51, Child = both };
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

        static Border Surface(UIElement content)
        {
            return new Border { Background = Theme.Brush(0x0DFFFFFF), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 10, 11), Child = content };
        }

        static TextBlock Sign(string glyph, Brush color)
        {
            TextBlock sign = Ui.Icon(glyph, 13, color);
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 2, 0, 0);
            return sign;
        }

        static Button Small(string title, string glyph, Action action)
        {
            Button b = Ui.Button(title, action, "Button", glyph);
            b.Height = 28;
            b.FontSize = 12;
            b.FontWeight = FontWeights.Normal;
            b.Padding = new Thickness(10, 0, 11, 0);
            Look.SetRadius(b, new CornerRadius(8));
            Ui.SetContent(b, title, glyph);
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

            Ui.Show(news, newsText.Text.Length > 0);
            missingText.Text = Text.Format("Videonun bir bölümü (%@) henüz yazıya dökülmedi. Yaklaşık tutarı: %@.",
                Format.Roughly(TranscribePage.LengthOf(speech.Missing)), Format.Dollars(Recognizer.CostOf(speech.Missing)));
            Ui.Show(missing, speech.Missing.Count > 0);
            Ui.Show(cleaning, chips.Children.Count > 0);

            // Whoever goes on to other words has finished with these.
            if (corrected != null && corrected != spoken) Stop();
            else if (corrected != null && !IsStillMarked()) Take();
            ShowMarked();
        }

        /// <summary>A text has just been made.</summary>
        public void Announce(string about)
        {
            newsText.Text = about;
            wanted.Clear();
            unwanted.Clear();
            wantsSilence = false;
            lastKept = null;
            Expire();
        }

        void ShowMarked()
        {
            ItemRange? marked = model.Marked;
            Ui.Show(cut, marked.HasValue);
            int first, last;
            Ui.Show(correct, WordsOf(marked, out first, out last));
            if (!marked.HasValue)
            {
                about.Text = Text.Get("Sözleri seç, Delete tuşuna bas: videodan çıkarlar.");
                return;
            }
            // In the video, not in the recording: clips may be faster, and something may be cut out already.
            double after = model.DurationWithoutMarked;
            string length = Format.Length(Math.Abs(model.Duration - after));
            about.Text = last < first ? Text.Format("Sessizlik · %@", length) : Text.Format("%lld kelime", last - first + 1) + " · " + length;
            correct.IsEnabled = last - first < MostCorrected;
            Ui.Explain(correct, correct.IsEnabled ? Text.Get("Yanlış duyulan sözleri düzelt. Video değişmez.") : Text.Get("Bir seferde en çok 40 kelime düzeltilebilir."));
            bool isCut = model.IsMarkedCut;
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
                Add(Text.Format("%@ · %lld", f.Name, f.Places.Count), IsChosen(f), delegate(bool on)
                {
                    HashSet<string> others = each.IsSound ? unwanted : wanted;
                    if (on == each.IsSound) others.Remove(each.Kind);
                    else others.Add(each.Kind);
                });
            }
            int pauses = 0;
            bool[] silent = new bool[spoken.Items.Length];
            for (int i = 0; i < silent.Length; i++) if (silent[i] = IsSilence(spoken, i)) pauses++;
            if (pauses > 0)
                Ui.Explain(Add(Text.Format("Sessizlik · %lld", pauses), wantsSilence, delegate(bool on) { wantsSilence = on; }),
                    Text.Format("Bir saniyeden uzun duraklamalar, toplam %@. O sırada ekranda bir şey oluyorsa o da gider.", Format.Length(model.Duration - model.DurationWithout(silent))));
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
            ToggleButton b = new SwitchButton { Style = Theme.Style("Chip"), Content = new TextBlock { Text = title }, IsChecked = on, Margin = new Thickness(3) };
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
            Ui.Explain(clean, length > 0 && after == 0 ? Text.Get("Videoda en az bir bölüm kalmalı.") : null);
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
            Ui.Show(tools, false);
            Ui.Show(writing, true);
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
            Ui.Show(writing, false);
            Ui.Show(tools, true);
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
