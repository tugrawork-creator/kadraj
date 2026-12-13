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
    /// <summary>One sentence: when it is said, and its words. The list uses the same row again for another one.</summary>
    sealed class SentenceRow : Grid
    {
        static readonly Brush marked = Theme.Brush(0x732F86FF), current = Theme.Brush(0x30FFFFFF), pause = Theme.Brush(0x12FFFFFF);

        readonly SpokenList list;
        readonly TextBlock time = new TextBlock { FontSize = 10.5, Foreground = Theme.Text2, Margin = new Thickness(0, 3, 0, 0), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock text = new TextBlock { FontSize = 13, LineHeight = 21, TextWrapping = TextWrapping.Wrap, Cursor = Cursors.IBeam, VerticalAlignment = VerticalAlignment.Top };
        /// <summary>Two for each item: it, and the gap behind it.</summary>
        readonly List<Run> runs = new List<Run>();
        int[] looks = new int[0];

        /// <summary>-1: not in use</summary>
        public int Sentence { get; private set; }
        /// <summary>The number of the first item.</summary>
        public int First { get; private set; }
        public int Last { get { return First + looks.Length - 1; } }

        public SentenceRow(SpokenList list)
        {
            this.list = list;
            Sentence = -1;
            Margin = new Thickness(14, 0, 14, 9);
            Background = Brushes.Transparent;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39) });
            ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(text, 1);
            Children.Add(time);
            Children.Add(text);
            time.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                list.Choose(new ItemRange(First, Last));
                e.Handled = true;
            };
        }

        public void Show(int sentence)
        {
            SpokenText spoken = list.Spoken;
            Sentence = sentence;
            First = spoken.FirstItem(sentence);
            looks = new int[spoken.FirstItem(sentence + 1) - First];
            text.FlowDirection = Letters.IsFromRight(spoken.Transcript.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            runs.Clear();
            text.Inlines.Clear();
            for (int i = 0; i < looks.Length; i++)
            {
                looks[i] = -1;
                Run item = new Run { Tag = First + i }, gap = new Run { Tag = First + i };
                if (spoken.Items[First + i].IsPause) item.FontSize = 11;
                runs.Add(item);
                runs.Add(gap);
            }
            Spell();
            text.Inlines.AddRange(runs);
            Paint();
        }

        public void Clear()
        {
            Sentence = -1;
            looks = new int[0];
            runs.Clear();
            text.Inlines.Clear();
        }

        /// <summary>The words, some of which may have been corrected.</summary>
        public void Spell()
        {
            for (int i = 0; i < looks.Length; i++)
            {
                Set(runs[2 * i], list.TextOf(First + i));
                Set(runs[2 * i + 1], i + 1 < looks.Length && list.HasSpaceBetween(First + i, First + i + 1) ? " " : "");
            }
        }

        static void Set(Run run, string text)
        {
            if (run.Text != text) run.Text = text;
        }

        /// <summary>What has become of the words: only those change whose state is another one.</summary>
        public void Paint()
        {
            for (int i = 0; i < looks.Length; i++)
            {
                int now = list.LookOf(First + i), next = i + 1 < looks.Length ? list.LookOf(First + i + 1) : 0, look = now | next << 8;
                if (looks[i] == look) continue;
                looks[i] = look;
                Run item = runs[2 * i], gap = runs[2 * i + 1];
                bool isPause = (now & SpokenList.Pause) != 0, isCut = (now & SpokenList.Cut) != 0;
                item.Foreground = isCut ? Theme.Text3 : (now & SpokenList.Doomed) != 0 ? Theme.Orange : isPause || (now & SpokenList.Hidden) != 0 ? Theme.Text2 : Theme.Text;
                item.Background = (now & SpokenList.Marked) != 0 ? marked : (now & SpokenList.Current) != 0 ? current : isPause ? pause : null;
                item.TextDecorations = isCut ? TextDecorations.Strikethrough : null;
                int both = now & next;
                gap.Background = (both & SpokenList.Marked) != 0 ? marked : null;
                gap.Foreground = Theme.Text3;
                gap.TextDecorations = (both & SpokenList.Cut) != 0 ? TextDecorations.Strikethrough : null;
            }
            time.Text = list.TimeOf(First, Last);
            List<string> cut = new List<string>();
            for (int i = First; i <= Last; i++) if ((list.LookOf(i) & (SpokenList.Cut | SpokenList.Pause)) == SpokenList.Cut) cut.Add(list.TextOf(i));
            AutomationProperties.SetItemStatus(text, cut.Count == 0 ? "" : Text.Format("Kesildi: %@", string.Join(" ", cut)));
        }

        /// <summary>The item nearest to a point of this row.</summary>
        public int ItemNear(Point p)
        {
            p = TranslatePoint(p, text);
            if (looks.Length == 0 || p.Y < 0) return First;
            if (p.Y >= text.ActualHeight) return Last;
            TextPointer at = text.GetPositionFromPoint(p, true);
            if (at == null) return Last;
            Run run = at.Parent as Run ?? at.GetAdjacentElement(LogicalDirection.Backward) as Run ?? at.GetAdjacentElement(LogicalDirection.Forward) as Run;
            return run == null ? Last : (int)run.Tag;
        }

        public Point PointOf(int item)
        {
            Run run = runs[2 * (item - First)];
            Rect a = run.ContentStart.GetCharacterRect(LogicalDirection.Forward), b = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            return text.TranslatePoint(new Point((a.Left + b.Right) / 2, (a.Top + a.Bottom) / 2), this);
        }

        /// <summary>The time is no text: whoever presses there wants the sentence.</summary>
        public bool IsText(Point p)
        {
            return p.X >= ColumnDefinitions[0].ActualWidth - 6;
        }
    }

    /// <summary>
    /// What is said in the recording, sentence by sentence. Words are chosen with the mouse like in any text; what they do
    /// then is up to the model. Only the rows that can be seen exist, for a recording of an hour has thousands of words.
    /// </summary>
    sealed class SpokenList : ItemsControl
    {
        public const int Cut = 1, Marked = 2, Current = 4, Doomed = 8, Pause = 16, Hidden = 32;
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
            if (i.IsPause) return "\u202F" + Format.Length(i.Length).Replace(' ', '\u00A0') + "\u202F";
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

        /// <summary>Scrolls only if the sentence cannot be seen, and then to where the next ones can be seen too.</summary>
        public void BringIntoView(int item)
        {
            if (scroller == null || spoken == null) return;
            int sentence = spoken.SentenceAt(item);
            SentenceRow row = RowOf(sentence);
            if (row != null)
            {
                double top = row.TranslatePoint(new Point(), scroller).Y;
                if (top >= 0 && top + row.ActualHeight <= scroller.ActualHeight) return;
            }
            else
            {
                VirtualizingPanel panel = FindPanel(scroller);
                if (panel == null) return;
                panel.BringIndexIntoViewPublic(sentence + 1);
                UpdateLayout();
                row = RowOf(sentence);
            }
            if (row != null) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + row.TranslatePoint(new Point(), scroller).Y - scroller.ActualHeight * 0.3);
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

        /// <summary>The middle of an item, for the tests; it has to be visible.</summary>
        public Point PointOf(int item)
        {
            return RowOf(spoken.SentenceAt(item)).TranslatePoint(RowOf(spoken.SentenceAt(item)).PointOf(item), this);
        }

        /// <summary>The item under the mouse, or the nearest one in its row; -1: there is no text.</summary>
        int ItemAt(Point p)
        {
            foreach (SentenceRow r in rows)
            {
                if (!r.IsVisible) continue;
                Point inside = TranslatePoint(p, r);
                if (inside.Y < -r.Margin.Top || inside.Y >= r.ActualHeight + r.Margin.Bottom || !r.IsText(inside)) continue;
                return r.ItemNear(inside);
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
            int item = ItemAt(new Point(Math.Max(p.X, 14 + 39), p.Y));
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
