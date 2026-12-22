using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>
    /// One sentence: when it is said, and below that its words. With the mouse over it, a button cuts out all of it or brings
    /// it back. The list uses the same row again for another one.
    /// </summary>
    sealed class SentenceRow : Grid
    {
        /// <summary>The line above the words: the time.</summary>
        public const double Head = 24;

        readonly SpokenList list;
        readonly TextBlock time = Ui.Text("", 12.5), sign = Ui.Icon(Glyph.Cut, 12, Theme.Text3);
        readonly SentenceText words;
        /// <summary>Not before the mouse was there.</summary>
        Button whole;
        int count;
        bool isGone;

        /// <summary>-1: not in use</summary>
        public int Sentence { get; private set; }
        /// <summary>The number of the first item.</summary>
        public int First { get; private set; }
        public int Last { get { return First + count - 1; } }

        public SentenceRow(SpokenList list)
        {
            this.list = list;
            Sentence = -1;
            Margin = new Thickness(16, 0, 15, 14);
            Background = Brushes.Transparent;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(Head) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            words = new SentenceText(list);
            SetRow(words, 1);
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            Stack when = Ui.Row(7, sign, time);
            when.HorizontalAlignment = HorizontalAlignment.Left;
            // On one line with the button that the mouse brings.
            when.Margin = new Thickness(0, 0, 0, 5);
            when.Background = Brushes.Transparent;
            when.Cursor = Cursors.Hand;
            when.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                list.Choose(new ItemRange(First, Last));
                e.Handled = true;
            };
            Ui.Explain(when, Text.Get("Cümlenin tamamını seçer"));
            Children.Add(when);
            Children.Add(words);
        }

        public void Show(int sentence)
        {
            SpokenText spoken = list.Spoken;
            Sentence = sentence;
            First = spoken.FirstItem(sentence);
            count = spoken.FirstItem(sentence + 1) - First;
            words.FlowDirection = Letters.IsFromRight(spoken.Transcript.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Spell();
            Paint(true);
        }

        public void Clear()
        {
            Sentence = -1;
            count = 0;
            words.Spell(0, 0);
            if (whole != null) Ui.Show(whole, false);
        }

        /// <summary>The words, some of which may have been corrected.</summary>
        public void Spell()
        {
            words.Spell(First, count);
        }

        /// <summary>What has become of the words, and when they are said now.</summary>
        /// <param name="isForced">Also if they look as before</param>
        public void Paint(bool isForced = false)
        {
            words.Paint(isForced);
            string at = list.TimeOf(First, Last);
            isGone = at.Length == 0;
            time.Text = isGone ? Text.Get("Videodan çıkarıldı") : at;
            Theme.Paint(time, TextBlock.ForegroundProperty, list.IsSaid(First, Last) ? Theme.Text : Theme.Text3);
            Ui.Show(sign, isGone);
            if (whole != null) ShowButton();
            List<string> cut = new List<string>();
            for (int i = First; i <= Last; i++) if ((list.LookOf(i) & (SpokenList.Cut | SpokenList.Pause)) == SpokenList.Cut) cut.Add(list.TextOf(i));
            AutomationProperties.SetItemStatus(words, cut.Count == 0 ? "" : Text.Format("Kesildi: %@", string.Join(" ", cut)));
        }

        // ------------------------------------------------------------------ The whole sentence

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (whole == null)
            {
                whole = Ui.Button("", delegate { list.CutAll(new ItemRange(First, Last)); });
                whole.Height = 32;
                whole.FontSize = 13;
                whole.Padding = new Thickness(12, 0, 13, 0);
                whole.HorizontalAlignment = HorizontalAlignment.Right;
                whole.VerticalAlignment = VerticalAlignment.Top;
                // It reaches into the gap above, not into the words.
                whole.Margin = new Thickness(0, -8, 0, 0);
                // Whoever works with the keys has the arrows and Delete for this.
                whole.Focusable = false;
                Look.SetRadius(whole, new CornerRadius(16));
                Children.Add(whole);
            }
            ShowButton();
            Ui.Show(whole, true);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (whole != null) Ui.Show(whole, false);
        }

        void ShowButton()
        {
            Ui.SetContent(whole, isGone ? Text.Get("Geri Getir") : Text.Get("Cümleyi Kes"), isGone ? Glyph.Undo : Glyph.Cut);
            if (isGone) AutomationProperties.SetName(whole, Text.Get("Cümleyi Geri Getir"));
        }

        // ------------------------------------------------------------------ Finding words

        /// <summary>The item nearest to a point of this row.</summary>
        public int ItemNear(Point p)
        {
            return words.ItemNear(TranslatePoint(p, words));
        }

        public Point PointOf(int item)
        {
            return words.TranslatePoint(words.PointOf(item), this);
        }
    }

    /// <summary>
    /// What is said in the recording, sentence by sentence. Words are chosen with the mouse like in any text; what they do
    /// then is up to the model. Only the rows that can be seen exist, for a recording of an hour has thousands of words.
    /// </summary>
    sealed class SpokenList : ItemsControl
    {
        public const int Cut = 1, Marked = 2, Current = 4, Doomed = 8, Pause = 16, Hidden = 32;
        /// <summary>What the rows draw with: letters, on the ground and on what is marked, and the plates behind them.</summary>
        public static readonly DependencyProperty LettersProperty = Colour("Letters"), QuietProperty = Colour("Quiet"), FaintProperty = Colour("Faint"), GoingProperty = Colour("Going"),
            OnPlateProperty = Colour("OnPlate"), PlateProperty = Colour("Plate"), SpokenProperty = Colour("SpokenPlate"), PauseProperty = Colour("PausePlate");
        /// <summary>Seconds that the text stays where somebody has scrolled it to while the video plays.</summary>
        const double Rest = 4;

        readonly EditorModel model;
        readonly UIElement head;
        readonly HashSet<SentenceRow> rows = new HashSet<SentenceRow>();
        readonly DispatcherTimer pulling = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        SpokenText spoken;
        bool[] kept, doomed;
        string[] texts;
        ScrollViewer scroller;
        int current = -1, anchor, anchorEnd;
        bool isStale = true;
        DateTime scrolled;

        /// <summary>Somebody wants to change the words that are marked.</summary>
        public event Action Asked;

        /// <param name="head">What lies above the first sentence and scrolls with it</param>
        public SpokenList(EditorModel model, UIElement head)
        {
            this.model = model;
            this.head = head;
            Style = Theme.Style("LongList");
            Focusable = true;
            FocusVisualStyle = Theme.Style("RoundedFocus");
            AutomationProperties.SetName(this, Text.Get("Konuşma metni"));
            Theme.Paint(this, LettersProperty, Theme.Text);
            Theme.Paint(this, QuietProperty, Theme.Text2);
            Theme.Paint(this, FaintProperty, Theme.Text3);
            Theme.Paint(this, GoingProperty, Theme.Orange);
            Theme.Paint(this, OnPlateProperty, Theme.OnAccent);
            Theme.Paint(this, PlateProperty, Theme.Accent);
            Theme.Paint(this, SpokenProperty, Theme.FillStrong);
            Theme.Paint(this, PauseProperty, Theme.Fill);
            model.Changed += Expire;
            model.StateChanged += Expire;
            model.Moved += Follow;
            pulling.Tick += delegate { Pull(); };
            IsVisibleChanged += delegate
            {
                if (!IsVisible) return;
                Refresh();
                Follow();
            };
            AddHandler(ScrollBar.ScrollEvent, (ScrollEventHandler)delegate { scrolled = DateTime.UtcNow; });
        }

        static DependencyProperty Colour(string name)
        {
            return DependencyProperty.Register(name, typeof(Brush), typeof(SpokenList), new FrameworkPropertyMetadata(null, delegate(DependencyObject o, DependencyPropertyChangedEventArgs e)
            {
                foreach (SentenceRow r in ((SpokenList)o).rows) r.Paint(true);
            }));
        }

        public Brush ColorOf(DependencyProperty use)
        {
            return (Brush)GetValue(use);
        }

        public SpokenText Spoken { get { return spoken; } }

        /// <summary>The words that the button for cleaning up would cut out. Null = none</summary>
        public bool[] DoomedItems
        {
            set
            {
                // They belong to the newest text, which this list may not have seen yet.
                isStale = true;
                Refresh();
                doomed = value;
                foreach (SentenceRow r in rows) r.Paint();
            }
        }

        // ------------------------------------------------------------------ Rows

        protected override DependencyObject GetContainerForItemOverride()
        {
            return new SentenceRow(this);
        }

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);
            SentenceRow row = element as SentenceRow;
            if (row == null) return;
            rows.Add(row);
            row.Show((int)item);
        }

        protected override void ClearContainerForItemOverride(DependencyObject element, object item)
        {
            base.ClearContainerForItemOverride(element, item);
            SentenceRow row = element as SentenceRow;
            if (row == null) return;
            rows.Remove(row);
            row.Clear();
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            scroller = (ScrollViewer)GetTemplateChild("Scroller");
        }

        void Expire()
        {
            isStale = true;
            if (IsVisible) Refresh();
        }

        void Refresh()
        {
            if (!isStale) return;
            isStale = false;
            Transcription speech = model.Speech;
            if (spoken != speech.Spoken)
            {
                spoken = speech.Spoken;
                kept = speech.Kept;
                texts = speech.Texts;
                doomed = null;
                current = CurrentItem;
                List<object> all = new List<object> { head };
                if (spoken != null) for (int i = 0; i < spoken.Transcript.Sentences.Count; i++) all.Add(i);
                ItemsSource = all;
                return;
            }
            bool isSpelledAnew = texts != speech.Texts;
            kept = speech.Kept;
            texts = speech.Texts;
            current = CurrentItem;
            foreach (SentenceRow r in rows)
            {
                if (isSpelledAnew) r.Spell();
                r.Paint();
            }
        }

        // ------------------------------------------------------------------ For the rows

        public string TextOf(int item)
        {
            SpokenItem i = spoken.Items[item];
            // In one piece, also where the line ends.
            if (i.IsPause) return Text.Format("%@ sessizlik", Format.Length(i.Length)).Replace(' ', '\u00A0');
            // What no subtitle shows any more must still be there to be chosen.
            return texts[i.Word].Length > 0 ? texts[i.Word] : "(" + spoken.Words[i.Word].Text + ")";
        }

        public bool HasSpaceBetween(int left, int right)
        {
            SpokenItem a = spoken.Items[left], b = spoken.Items[right];
            return a.IsPause || b.IsPause || Letters.HasSpaceBetween(spoken.Words[a.Word].Text, spoken.Words[b.Word].Text);
        }

        public int LookOf(int item)
        {
            SpokenItem i = spoken.Items[item];
            return (kept[item] ? 0 : Cut) | (model.Marked.HasValue && model.Marked.Value.Has(item) ? Marked : 0) | (item == current ? Current : 0)
                | (doomed != null && doomed[item] ? Doomed : 0) | (i.IsPause ? Pause : texts[i.Word].Length == 0 ? Hidden : 0);
        }

        /// <summary>When the first of these items that the video has is said there; nothing if it has none.</summary>
        public string TimeOf(int first, int last)
        {
            for (int i = first; i <= last; i++)
                if (kept[i] && !spoken.Items[i].IsPause) return Format.Clock(model.Map.NearestOutputTime(spoken.Words[spoken.Items[i].Word].Start));
            return "";
        }

        /// <summary>Whether one of these is what the video shows right now.</summary>
        public bool IsSaid(int first, int last)
        {
            return current >= first && current <= last;
        }

        // ------------------------------------------------------------------ The playhead

        int CurrentItem { get { return spoken == null || model.Duration <= 0 ? -1 : spoken.ItemAt(model.ShownSource); } }

        void Follow()
        {
            if (!IsVisible || spoken == null) return;
            int item = CurrentItem;
            if (item == current && !model.IsPlaying) return;
            int before = current;
            current = item;
            if (item != before)
                foreach (SentenceRow r in rows)
                    if (before >= r.First && before <= r.Last || item >= r.First && item <= r.Last) r.Paint();
            // Whoever reads somewhere else is left alone for a while.
            if (item < 0 || IsMouseCaptured || (DateTime.UtcNow - scrolled).TotalSeconds < Rest) return;
            if (item != before) BringIntoView(item);
        }

        /// <summary>To the beginning, with what lies above it.</summary>
        public void GoToTop()
        {
            if (scroller == null) return;
            // Twice: only there the panel finds out how high the beginning is by now, and then it keeps the text in its place.
            for (int i = 0; i < 2; i++)
            {
                UpdateLayout();
                scroller.ScrollToTop();
            }
        }

        /// <summary>Scrolls only if the sentence cannot be seen, and then to where the next ones can be seen too.</summary>
        public void BringIntoView(int item)
        {
            if (scroller == null || spoken == null) return;
            int sentence = spoken.SentenceAt(item);
            double before = scroller.VerticalOffset;
            SentenceRow row = RowOf(sentence);
            if (row == null)
            {
                VirtualizingPanel panel = FindPanel(scroller);
                if (panel == null) return;
                panel.BringIndexIntoViewPublic(sentence + 1);
                UpdateLayout();
                row = RowOf(sentence);
                if (row == null) return;
            }
            double top = row.TranslatePoint(new Point(), scroller).Y;
            if (scroller.VerticalOffset == before && top >= 0 && top + row.ActualHeight <= scroller.ActualHeight) return;
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top - scroller.ActualHeight * 0.3);
        }

        SentenceRow RowOf(int sentence)
        {
            foreach (SentenceRow r in rows) if (r.Sentence == sentence && r.IsVisible) return r;
            return null;
        }

        static VirtualizingPanel FindPanel(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                VirtualizingPanel found = child as VirtualizingPanel ?? FindPanel(child);
                if (found != null) return found;
            }
            return null;
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            scrolled = DateTime.UtcNow;
            base.OnPreviewMouseWheel(e);
        }

        // ------------------------------------------------------------------ Choosing words

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled && IsKeyboardFocused && (Keyboard.Modifiers & ~ModifierKeys.Shift) == 0) e.Handled = Go(e.Key, Keyboard.Modifiers != 0);
        }

        /// <summary>Like in any text: the arrows go to the next word or sentence, and with Shift everything up to there is marked.</summary>
        public bool Go(Key key, bool extends)
        {
            bool isBack = key == Key.Left || key == Key.Up;
            if (!isBack && key != Key.Right && key != Key.Down || spoken == null || spoken.Items.Length == 0) return false;
            int to = Math.Max(0, current), step = isBack ? -1 : 1, last = spoken.Items.Length - 1;
            if (model.Marked.HasValue)
            {
                ItemRange now = model.Marked.Value;
                int from = extends ? now.First == anchor ? now.Last : now.First : isBack ? now.First : now.Last;
                int sentence = spoken.SentenceAt(from) + step;
                to = key == Key.Left || key == Key.Right ? from + step : sentence < 0 ? 0 : sentence < spoken.Transcript.Sentences.Count ? spoken.FirstItem(sentence) : last;
                to = Math.Max(0, Math.Min(last, to));
            }
            if (extends && model.Marked.HasValue)
            {
                anchorEnd = anchor;
                model.Marked = new ItemRange(anchor, to);
            }
            else Choose(kept[to] ? new ItemRange(to, to) : Hole(to));
            BringIntoView(to);
            return true;
        }

        /// <summary>Marks something and shows it in the video.</summary>
        public void Choose(ItemRange range)
        {
            anchor = range.First;
            anchorEnd = range.Last;
            scrolled = DateTime.UtcNow;         // it can be seen: the text must not move under the mouse
            model.Marked = range;
            model.Seek(model.Map.NearestOutputTime(spoken.Items[range.First].From));
        }

        /// <summary>
        /// A sentence goes out of the video, or comes back if none of its words are in it any more: a pause behind them may still
        /// be there. It stays marked.
        /// </summary>
        public void CutAll(ItemRange sentence)
        {
            bool isGone = TimeOf(sentence.First, sentence.Last).Length == 0;
            Choose(sentence);
            if (isGone) model.RestoreMarked();
            else model.CutMarked();
        }

        /// <summary>The middle of an item, for the tests; it has to be visible.</summary>
        public Point PointOf(int item)
        {
            return RowOf(spoken.SentenceAt(item)).TranslatePoint(RowOf(spoken.SentenceAt(item)).PointOf(item), this);
        }

        /// <summary>The item under the mouse, or the nearest one in its row; -1: there is no text.</summary>
        /// <param name="isPulling">The mouse has been pressed on a word: now it may as well be above the first line of a sentence.</param>
        int ItemAt(Point p, bool isPulling = false)
        {
            foreach (SentenceRow r in rows)
            {
                if (!r.IsVisible) continue;
                Point inside = TranslatePoint(p, r);
                if (inside.Y < -r.Margin.Top || inside.Y >= r.ActualHeight + r.Margin.Bottom) continue;
                return isPulling || inside.Y >= SentenceRow.Head ? r.ItemNear(inside) : -1;
            }
            return -1;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.Handled || spoken == null) return;
            e.Handled = true;
            if (e.ClickCount >= 2)
            {
                if (model.Marked.HasValue && Asked != null) Asked();
            }
            else if (Press(e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) CaptureMouse();
        }

        /// <summary>The button goes down at a point of the list. False if there is no text.</summary>
        /// <param name="extends">Up to there from where the last one was</param>
        public bool Press(Point p, bool extends)
        {
            int item = ItemAt(p);
            if (item < 0) model.Marked = null;
            else if (extends && model.Marked.HasValue) model.Marked = From(item);
            else Choose(kept[item] ? new ItemRange(item, item) : Hole(item));
            return item >= 0;
        }

        /// <summary>Everything around an item that went with it: one click, and it can be put back as a whole.</summary>
        ItemRange Hole(int item)
        {
            int first = item, last = item;
            while (first > 0 && !kept[first - 1]) first--;
            while (last + 1 < kept.Length && !kept[last + 1]) last++;
            return new ItemRange(first, last);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!IsMouseCaptured || spoken == null) return;
            Point p = e.GetPosition(this);
            if (p.Y < 0 || p.Y > ActualHeight) pulling.Start();
            else
            {
                pulling.Stop();
                Extend(p);
            }
        }

        /// <summary>The mouse is there now, with its button down.</summary>
        public void Extend(Point p)
        {
            int item = ItemAt(p, true);
            if (item < 0 || spoken == null || !model.Marked.HasValue) return;
            ItemRange now = model.Marked.Value;
            // A hand that trembles on a hole has not chosen a part of it.
            if (now.Has(item) && now.First == anchor && !kept[item] && now.Last > now.First && Hole(anchor).Last == now.Last) return;
            model.Marked = From(item);
        }

        /// <summary>From what was chosen first up to this item.</summary>
        ItemRange From(int item)
        {
            return new ItemRange(item < anchor ? anchorEnd : anchor, item);
        }

        /// <summary>The mouse is held above or below the list: the text comes to it.</summary>
        void Pull()
        {
            if (!IsMouseCaptured)
            {
                pulling.Stop();
                return;
            }
            double y = Mouse.GetPosition(this).Y, beyond = y < 0 ? y : y > ActualHeight ? y - ActualHeight : 0;
            if (beyond == 0) return;
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Math.Sign(beyond) * Math.Min(30, 4 + Math.Abs(beyond) / 4));
            scroller.UpdateLayout();
            Extend(new Point(Mouse.GetPosition(this).X, beyond < 0 ? 2 : ActualHeight - 2));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            pulling.Stop();
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            int item = spoken == null ? -1 : ItemAt(e.GetPosition(this));
            if (item >= 0 && !(model.Marked.HasValue && model.Marked.Value.Has(item))) Choose(kept[item] ? new ItemRange(item, item) : Hole(item));
        }
    }
}
