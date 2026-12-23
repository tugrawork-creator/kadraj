using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Kadraj.Design
{
    /// <summary>
    /// Children in a row or a column with a distance between them. Hidden ones take no room. Those marked with
    /// Fill share what is left. A row that is too narrow leaves out those that have a number in GivesWay.
    /// </summary>
    sealed class Stack : Panel
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached("Fill", typeof(bool), typeof(Stack),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
        /// <summary>The lowest number goes first, and those with the same one go together. 0 always stays.</summary>
        public static readonly DependencyProperty GivesWayProperty = DependencyProperty.RegisterAttached("GivesWay", typeof(int), typeof(Stack),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

        readonly bool vertical;
        double spacing;
        /// <summary>There is no room for those with a number up to this one.</summary>
        int without;

        public Stack(bool vertical, double spacing)
        {
            this.vertical = vertical;
            this.spacing = spacing;
        }

        public double Spacing
        {
            get { return spacing; }
            set
            {
                spacing = value;
                InvalidateMeasure();
            }
        }

        static bool Fills(UIElement e)
        {
            return (bool)e.GetValue(FillProperty);
        }

        static int OrderOf(UIElement e)
        {
            return (int)e.GetValue(GivesWayProperty);
        }

        bool IsOut(UIElement e)
        {
            return e.Visibility == Visibility.Collapsed || OrderOf(e) > 0 && OrderOf(e) <= without;
        }

        void MakeRoom(Size available)
        {
            without = 0;
            int last = 0;
            foreach (UIElement e in InternalChildren) if (e.Visibility != Visibility.Collapsed) last = Math.Max(last, OrderOf(e));
            if (vertical || last == 0) return;
            foreach (UIElement e in InternalChildren) if (e.Visibility != Visibility.Collapsed && !Fills(e)) e.Measure(new Size(double.PositiveInfinity, available.Height));
            for (; without < last; without++)
            {
                double wanted = -spacing;
                foreach (UIElement e in InternalChildren) if (!IsOut(e)) wanted += spacing + (Fills(e) ? 0 : e.DesiredSize.Width);
                if (wanted <= available.Width) return;
            }
        }

        protected override Size MeasureOverride(Size available)
        {
            MakeRoom(available);
            double along = 0, across = 0, limit = vertical ? available.Height : available.Width;
            int count = 0, fillers = 0;
            foreach (UIElement e in InternalChildren)
            {
                if (IsOut(e)) continue;
                count++;
                if (Fills(e))
                {
                    fillers++;
                    continue;
                }
                // Rows let nothing grow beyond them, columns may (they scroll).
                double rest = vertical ? double.PositiveInfinity : Math.Max(0, limit - along);
                e.Measure(vertical ? new Size(available.Width, rest) : new Size(rest, available.Height));
                along += vertical ? e.DesiredSize.Height : e.DesiredSize.Width;
                across = Math.Max(across, vertical ? e.DesiredSize.Width : e.DesiredSize.Height);
            }
            if (count > 1) along += spacing * (count - 1);
            double share = fillers > 0 ? Math.Max(0, limit - along) / fillers : 0, filled = 0;
            foreach (UIElement e in InternalChildren)
            {
                if (IsOut(e) || !Fills(e)) continue;
                e.Measure(vertical ? new Size(available.Width, share) : new Size(share, available.Height));
                filled += vertical ? e.DesiredSize.Height : e.DesiredSize.Width;
                across = Math.Max(across, vertical ? e.DesiredSize.Width : e.DesiredSize.Height);
            }
            along += filled;
            return vertical ? new Size(across, along) : new Size(along, across);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double used = 0;
            int count = 0, fillers = 0;
            foreach (UIElement e in InternalChildren)
            {
                if (IsOut(e)) continue;
                count++;
                if (Fills(e)) fillers++;
                else used += vertical ? e.DesiredSize.Height : e.DesiredSize.Width;
            }
            if (count > 1) used += spacing * (count - 1);
            double share = fillers > 0 ? Math.Max(0, (vertical ? final.Height : final.Width) - used) / fillers : 0, at = 0;
            foreach (UIElement e in InternalChildren)
            {
                if (e.Visibility == Visibility.Collapsed) continue;
                if (IsOut(e))
                {
                    e.Arrange(new Rect());          // cut off to nothing
                    continue;
                }
                double length = Fills(e) ? share : vertical ? e.DesiredSize.Height : e.DesiredSize.Width;
                e.Arrange(vertical ? new Rect(0, at, final.Width, length) : new Rect(at, 0, length, final.Height));
                at += length + spacing;
            }
            return final;
        }
    }

    /// <summary>Short words for building an interface in code.</summary>
    static class Ui
    {
        // ------------------------------------------------------------------ Layout

        public static Stack Row(double spacing, params UIElement[] children)
        {
            return Fill(new Stack(false, spacing), children);
        }

        public static Stack Column(double spacing, params UIElement[] children)
        {
            return Fill(new Stack(true, spacing), children);
        }

        static Stack Fill(Stack stack, UIElement[] children)
        {
            foreach (UIElement e in children) if (e != null) stack.Children.Add(e);
            return stack;
        }

        /// <summary>Takes the room that is left in a row or column.</summary>
        public static T Stretch<T>(T element) where T : UIElement
        {
            element.SetValue(Stack.FillProperty, true);
            return element;
        }

        /// <summary>If its row is too narrow it is left out: those with the lowest number first, and those with the same one together.</summary>
        public static T GivesWay<T>(T element, int order) where T : UIElement
        {
            element.SetValue(Stack.GivesWayProperty, order);
            return element;
        }

        /// <summary>
        /// How wide something would like to be, with all that was just changed inside of it. Until the next layout only the
        /// nearest parent of that knows about it, and the others repeat what they said last.
        /// </summary>
        public static double WidthOf(UIElement element)
        {
            AskAgain(element);
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }

        /// <summary>Whoever has something new inside will measure again. Whether this one has.</summary>
        static bool AskAgain(UIElement element)
        {
            if (element.Visibility == Visibility.Collapsed) return false;
            bool hasNews = !element.IsMeasureValid;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                UIElement child = VisualTreeHelper.GetChild(element, i) as UIElement;
                if (child != null) hasNews |= AskAgain(child);
            }
            if (hasNews) element.InvalidateMeasure();
            return hasNews;
        }

        public static UIElement Spacer()
        {
            return Stretch(new Border { IsHitTestVisible = false });
        }

        public static T Centered<T>(T element) where T : FrameworkElement
        {
            element.HorizontalAlignment = HorizontalAlignment.Center;
            element.VerticalAlignment = VerticalAlignment.Center;
            return element;
        }

        public static T Middle<T>(T element) where T : FrameworkElement
        {
            element.VerticalAlignment = VerticalAlignment.Center;
            return element;
        }

        public static T Margin<T>(T element, double left, double top, double right, double bottom) where T : FrameworkElement
        {
            element.Margin = new Thickness(left, top, right, bottom);
            return element;
        }

        /// <summary>At a fixed place in a Grid. Without a size it keeps its own.</summary>
        public static T At<T>(T element, double x, double y, double width = double.NaN, double height = double.NaN) where T : FrameworkElement
        {
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.VerticalAlignment = VerticalAlignment.Top;
            element.Margin = new Thickness(x, y, 0, 0);
            if (!double.IsNaN(width)) element.Width = width;
            if (!double.IsNaN(height)) element.Height = height;
            return element;
        }

        public static void Show(UIElement element, bool visible)
        {
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The panel holds these afterwards, in this order. Only what differs is taken out or put in: anything else would be laid
        /// out anew down to the last letter, and would lose the keyboard.
        /// </summary>
        public static void SetChildren(Panel panel, IList<UIElement> wanted)
        {
            HashSet<UIElement> stay = new HashSet<UIElement>(wanted);
            for (int i = panel.Children.Count - 1; i >= 0; i--) if (!stay.Contains(panel.Children[i])) panel.Children.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < panel.Children.Count && panel.Children[i] == wanted[i]) continue;
                panel.Children.Remove(wanted[i]);
                panel.Children.Insert(i, wanted[i]);
            }
        }

        // ------------------------------------------------------------------ Text

        public static TextBlock Text(string text, double size = 14, FontWeight? weight = null, Brush color = null)
        {
            TextBlock t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (weight.HasValue) t.FontWeight = weight.Value;
            return Theme.Paint(t, TextBlock.ForegroundProperty, color ?? Theme.Text);
        }

        /// <summary>Sets a text in which some words are stronger, like the names of keys.</summary>
        public static void Emphasize(TextBlock block, string text, params string[] strong)
        {
            block.Inlines.Clear();
            for (int at = 0; at < text.Length; )
            {
                int next = text.Length;
                string found = null;
                foreach (string s in strong)
                {
                    int i = string.IsNullOrEmpty(s) ? -1 : text.IndexOf(s, at, StringComparison.Ordinal);
                    if (i < 0 || i >= next) continue;
                    next = i;
                    found = s;
                }
                if (next > at) block.Inlines.Add(new Run(text.Substring(at, next - at)));
                if (found == null) return;
                Run r = new Run(found) { FontWeight = FontWeights.Bold };
                r.SetResourceReference(TextElement.ForegroundProperty, "Text");
                block.Inlines.Add(r);
                at = next + found.Length;
            }
        }

        /// <summary>Several lines, quieter.</summary>
        public static TextBlock Note(string text, double size = 13)
        {
            TextBlock t = Text(text, size, null, Theme.Text2);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = Math.Round(size * 1.4);
            return t;
        }

        /// <summary>A sign stands beside its word, or on something that has a name. Nobody is helped by hearing its number.</summary>
        sealed class Sign : TextBlock
        {
            protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
            {
                return null;
            }
        }

        public static TextBlock Icon(string glyph, double size = 15, Brush color = null)
        {
            TextBlock t = new Sign
            {
                Text = glyph, FontFamily = Theme.Icons, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            return Theme.Paint(t, TextBlock.ForegroundProperty, color ?? Theme.Text);
        }

        // ------------------------------------------------------------------ Controls

        public static Button Button(string title, Action action, string style = "Button", string glyph = null)
        {
            Button b = new Button { Style = Theme.Style(style) };
            SetContent(b, title, glyph);
            if (action != null) b.Click += delegate { action(); };
            return b;
        }

        public static void SetContent(Button b, string title, string glyph)
        {
            AutomationProperties.SetName(b, title);
            TextBlock t = AsButton(Text(title));
            b.Content = glyph == null ? (object)t : Row(7, AsButton(Icon(glyph)), t);
        }

        /// <summary>In the colour and as large as the letters of the button that it stands in, also if those change later.</summary>
        static TextBlock AsButton(TextBlock t)
        {
            t.ClearValue(TextBlock.ForegroundProperty);
            t.ClearValue(TextBlock.FontSizeProperty);
            return t;
        }

        /// <summary>A button with nothing but a sign; the tip tells what it does.</summary>
        public static Button IconButton(string glyph, string tip, Action action, string style = "IconButton", double size = 14)
        {
            Button b = new Button { Style = Theme.Style(style), Content = new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = size } };
            Tip(b, tip);
            if (action != null) b.Click += delegate { action(); };
            return b;
        }

        /// <summary>For elements without words: the tip is their name, also for those who listen to the screen.</summary>
        public static T Tip<T>(T element, string tip) where T : FrameworkElement
        {
            AutomationProperties.SetName(element, tip);
            element.ToolTip = tip;
            ToolTipService.SetShowOnDisabled(element, true);
            return element;
        }

        /// <summary>More about an element that has a title.</summary>
        public static T Explain<T>(T element, string text) where T : FrameworkElement
        {
            AutomationProperties.SetHelpText(element, text ?? "");
            element.ToolTip = text;
            ToolTipService.SetShowOnDisabled(element, true);
            return element;
        }

        /// <summary>
        /// Things of which one is chosen: all of them together are one stop for the Tab key, and the arrows go on from there. One
        /// arrives where the TabIndex is lowest, and that is the chosen one. Whatever is no RadioButton sees to that itself.
        /// </summary>
        public static T OneStop<T>(T set) where T : Panel
        {
            KeyboardNavigation.SetTabNavigation(set, KeyboardNavigationMode.Once);
            Action<RadioButton> mark = r => { if (r != null) r.TabIndex = r.IsChecked == true ? 0 : int.MaxValue; };
            RoutedEventHandler changed = (sender, e) => mark(e.OriginalSource as RadioButton);
            set.AddHandler(ToggleButton.CheckedEvent, changed);
            set.AddHandler(ToggleButton.UncheckedEvent, changed);
            set.Loaded += delegate { foreach (UIElement each in set.Children) mark(each as RadioButton); };
            return set;
        }

        /// <summary>For the automatic tests: what was said last</summary>
        public static string Announced;

        /// <summary>
        /// Says something to those who listen to the screen. What appears without having the keyboard they would only find by
        /// chance.
        /// </summary>
        /// <param name="at">Where it is written</param>
        public static void Announce(UIElement at, string words)
        {
            Announced = words;
            AutomationPeer p = UIElementAutomationPeer.CreatePeerForElement(at);
            if (p != null) p.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, words, "news");
        }

        /// <summary>For the automatic tests, which leave the clipboard of the user alone: what would be in it, and whether another program holds it</summary>
        public static string Copied;
        public static bool IsClipboardHeld;
        public static uint TimesCopied = 1;

        /// <summary>Another one whenever somebody has put something on the clipboard; 0 if Windows does not tell. What it is nobody looks at.</summary>
        public static uint ClipboardNumber { get { return KadrajWindow.IsTest ? TimesCopied : GetClipboardSequenceNumber(); } }

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern uint GetClipboardSequenceNumber();

        /// <summary>False if another program holds the clipboard.</summary>
        public static bool Copy(string text)
        {
            return text.Length > 0 && Copy(text, text);
        }

        /// <summary>The file itself, as the Explorer copies it: for a folder or a chat.</summary>
        public static bool CopyFile(string path)
        {
            DataObject data = new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
            return Copy(data, path);
        }

        /// <summary>A picture: PNG for chats and browsers, and a bitmap for programs that know nothing newer.</summary>
        public static bool CopyPicture(byte[] png, byte[] bitmap, string shown)
        {
            return Copy(PictureData(png, bitmap), shown);
        }

        public static DataObject PictureData(byte[] png, byte[] bitmap)
        {
            DataObject data = new DataObject();
            data.SetData("PNG", new System.IO.MemoryStream(png), false);
            data.SetData(DataFormats.Dib, new System.IO.MemoryStream(bitmap), false);
            return data;
        }

        static bool Copy(object data, string shown)
        {
            if (KadrajWindow.IsTest)
            {
                if (!IsClipboardHeld) Copied = shown;
                return !IsClipboardHeld;
            }
            try
            {
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException)
            {
                return false;
            }
        }

        public static ToggleButton Switch(string title, bool on, Action<bool> changed, string glyph = null)
        {
            TextBlock t = Text(title);
            ToggleButton b = new SwitchButton
            {
                Style = Theme.Style("Switch"), IsChecked = on, HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = glyph == null ? (object)t : Row(8, new Border { Width = 18, Child = Icon(glyph, 14, Theme.Text2) }, t)
            };
            AutomationProperties.SetName(b, title);
            if (changed != null) b.Click += delegate { changed(b.IsChecked == true); };
            return b;
        }

        public static MenuItem MenuItem(string title, Action action, string glyph = null, string keys = null)
        {
            MenuItem m = new MenuItem { Header = title };
            if (glyph != null) m.Icon = Icon(glyph, 13, Theme.Text2);
            if (keys != null) m.InputGestureText = keys;
            m.Click += delegate { action(); };
            return m;
        }

        // ------------------------------------------------------------------ Surfaces

        /// <summary>A panel on the ground of the window.</summary>
        public static Border Panel(UIElement content, double radius = Theme.CardRadius, double padding = 16)
        {
            Border b = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = new Thickness(padding), Child = content };
            Theme.Paint(b, Border.BackgroundProperty, Theme.Card);
            return Theme.Paint(b, Border.BorderBrushProperty, Theme.Rim);
        }

        /// <summary>The heading of a panel.</summary>
        public static Stack Heading(string title, string glyph)
        {
            return Row(7, Icon(glyph, 13, Theme.Text2), Text(title, 12.5, FontWeights.SemiBold, Theme.Text2));
        }

        /// <summary>A panel with a heading.</summary>
        public static Border Card(string title, string glyph, params UIElement[] content)
        {
            Stack all = Column(12, Heading(title, glyph));
            foreach (UIElement e in content) if (e != null) all.Children.Add(e);
            return Panel(all);
        }

        public static Rectangle VerticalLine(double height)
        {
            return Theme.Paint(new Rectangle { Width = 1, Height = height, VerticalAlignment = VerticalAlignment.Center }, Shape.FillProperty, Theme.Line);
        }

        // ------------------------------------------------------------------ Motion

        public static void Fade(UIElement element, double to, double seconds, Action done = null)
        {
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromSeconds(seconds));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (done != null) a.Completed += delegate { done(); };
            element.BeginAnimation(UIElement.OpacityProperty, a);
        }
    }

    /// <summary>One of a few values, next to each other.</summary>
    sealed class Segments : Border
    {
        /// <summary>Equal columns if all names have room in them; otherwise long names get more than short ones.</summary>
        sealed class Columns : Panel
        {
            /// <summary>How wide the names are when nothing is cut off, and of all of them the widest and the sum.</summary>
            double[] natural = new double[0];
            double widest, sum;

            protected override Size MeasureOverride(Size available)
            {
                int count = InternalChildren.Count;
                double height = 0;
                natural = new double[count];
                widest = sum = 0;
                for (int i = 0; i < count; i++)
                {
                    InternalChildren[i].Measure(new Size(double.PositiveInfinity, available.Height));
                    Size wanted = InternalChildren[i].DesiredSize;
                    natural[i] = wanted.Width;
                    widest = Math.Max(widest, wanted.Width);
                    sum += wanted.Width;
                    height = Math.Max(height, wanted.Height);
                }
                // The names are cut to what they get. This has to happen here: to measure them while they are arranged would
                // make them ask for a new layout, again and again.
                if (sum > available.Width) for (int i = 0; i < count; i++) InternalChildren[i].Measure(new Size(WidthOf(i, available.Width), available.Height));
                return new Size(Math.Min(widest * count, available.Width), height);
            }

            double WidthOf(int index, double all)
            {
                int count = natural.Length;
                return widest <= all / count + 0.01 ? all / count : sum <= all ? natural[index] + (all - sum) / count : natural[index] * all / sum;
            }

            protected override Size ArrangeOverride(Size final)
            {
                double x = 0;
                for (int i = 0; i < natural.Length; i++)
                {
                    double width = WidthOf(i, final.Width);
                    InternalChildren[i].Arrange(new Rect(x, 0, width, final.Height));
                    x += width;
                }
                return final;
            }
        }

        readonly Columns grid = new Columns();
        int selected = -1;

        public event Action<int> Changed;

        /// <summary>In place of a name: a small display with something in one of its corners (0 = top left, 1 = top right, 2 and 3 below).</summary>
        public void ShowCorner(int index, int corner)
        {
            RadioButton r = (RadioButton)grid.Children[index];
            Border display = new Border { Width = 24, Height = 17, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(4), Padding = new Thickness(1.5) };
            Border thing = new Border
            {
                Width = 9, Height = 6, CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = corner % 2 == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = corner > 1 ? VerticalAlignment.Bottom : VerticalAlignment.Top
            };
            System.Windows.Data.Binding color = new System.Windows.Data.Binding("Foreground") { Source = r };
            display.SetBinding(Border.BorderBrushProperty, color);
            thing.SetBinding(Border.BackgroundProperty, color);
            display.Child = thing;
            string name = ((TextBlock)r.Content).Text;
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            Ui.Explain(r, name);
            r.Content = display;
        }

        /// <param name="names">Texts; or signs with a tip: "glyph|tip"</param>
        public Segments(string[] names, int selected)
        {
            Theme.Paint(this, BackgroundProperty, Theme.Fill);
            CornerRadius = new CornerRadius(12);
            Padding = new Thickness(3);
            Child = Ui.OneStop(grid);
            string group = Guid.NewGuid().ToString();
            for (int i = 0; i < names.Length; i++)
            {
                int index = i, bar = names[i].IndexOf('|');
                RadioButton r = new RadioButton { Style = Theme.Style("Segment"), GroupName = group };
                // Otherwise this key would press the main button of the window.
                KeyboardNavigation.SetAcceptsReturn(r, true);
                if (bar < 0) r.Content = new TextBlock { Text = names[i], TextTrimming = TextTrimming.CharacterEllipsis };
                else
                {
                    r.Content = new TextBlock { Text = names[i].Substring(0, bar), FontFamily = Theme.Icons, FontSize = 14 };
                    Ui.Tip(r, names[i].Substring(bar + 1));
                }
                r.Checked += delegate
                {
                    if (this.selected == index) return;
                    this.selected = index;
                    Action<int> changed = Changed;
                    if (changed != null) changed(index);
                };
                grid.Children.Add(r);
            }
            Selected = selected;
        }

        /// <summary>-1 = none. Setting it does not raise Changed.</summary>
        public int Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                for (int i = 0; i < grid.Children.Count; i++) ((RadioButton)grid.Children[i]).IsChecked = i == value;
            }
        }

        public void Enable(int index, bool enabled)
        {
            ((RadioButton)grid.Children[index]).IsEnabled = enabled;
        }

        /// <summary>More about one of the values.</summary>
        public void Explain(int index, string text)
        {
            Ui.Explain((RadioButton)grid.Children[index], text);
        }
    }

    /// <summary>Turns as long as something takes.</summary>
    sealed class Spinner : Grid
    {
        public Spinner(double size)
        {
            Width = Height = size;
            double line = Math.Max(1.5, size / 9);
            Ellipse ring = Theme.Paint(new Ellipse { StrokeThickness = line }, Shape.StrokeProperty, Theme.FillStrong);
            double r = (size - line) / 2, c = size / 2;
            PathFigure figure = new PathFigure { StartPoint = new Point(c, line / 2) };
            figure.Segments.Add(new ArcSegment(new Point(size - line / 2, c), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
            Path arc = new Path
            {
                StrokeThickness = line, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Data = new PathGeometry(new[] { figure }), RenderTransform = new RotateTransform(0, c, c)
            };
            Theme.Paint(arc, Shape.StrokeProperty, Theme.Text);
            Children.Add(ring);
            Children.Add(arc);
            IsVisibleChanged += delegate
            {
                DoubleAnimation turn = IsVisible ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever } : null;
                arc.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, turn);
            };
        }
    }
}
