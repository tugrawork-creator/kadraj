using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kadraj.Design;

namespace Kadraj.Editor
{
    /// <summary>
    /// The tools in the title bar of a window in which something is edited: some at the left, some at the right, and perhaps
    /// one in the middle of the window, unless the others need its place. In a narrow window they give up their words, one
    /// group after the other.
    /// </summary>
    sealed class HeadBar : Panel
    {
        /// <summary>How high the title bar is, how high the tools in it are, and how far everything stays away from the edges of the window.</summary>
        public const double Room = 60, ToolHeight = 42, Edge = 12;
        const double Apart = 16;

        readonly UIElement left, right;
        readonly ToolButton middle;
        readonly List<ToolButton> some = new List<ToolButton>();
        readonly Savings savings = new Savings();

        /// <param name="middle">Null: there is none</param>
        public HeadBar(UIElement left, ToolButton middle, UIElement right)
        {
            this.left = left;
            this.middle = middle;
            this.right = right;
            foreach (UIElement e in new[] { left, middle, right }) if (e != null) Children.Add(e);
            SizeChanged += delegate { MakeRoom(); };
        }

        /// <summary>What the window is there for in the end: larger than the tools, and never without its word.</summary>
        public static Button Main(string title, string glyph, Action action, string style)
        {
            Button b = Ui.Button(title, action, style);
            b.Height = ToolHeight;
            b.Padding = new Thickness(18, 0, 20, 0);
            Look.SetRadius(b, new CornerRadius(ToolHeight / 2));
            Say(b, title, glyph);
            return b;
        }

        /// <summary>How wide such a button is.</summary>
        public static double WidthOf(string title)
        {
            return 18 + 17 + 8 + ToolButton.WidthOf(title, 15) + 20;
        }

        /// <summary>Other words on such a button.</summary>
        public static void Say(Button b, string title, string glyph)
        {
            AutomationProperties.SetName(b, title);
            b.Content = Ui.Row(8, Inherited(Ui.Icon(glyph, 17)), Inherited(Ui.Text(title, 15)));
        }

        /// <summary>In the colour of the button that it stands in.</summary>
        static TextBlock Inherited(TextBlock t)
        {
            t.ClearValue(TextBlock.ForegroundProperty);
            return t;
        }

        /// <summary>These give up their words together, if those that were named before them have not saved enough.</summary>
        /// <param name="to">What remains of them: ToolButton.Brief or Bare</param>
        public void Give(int to, params ToolButton[] tools)
        {
            some.AddRange(tools);
            savings.Add(() => tools.Sum(t => WidthOf(t, ToolButton.Whole) - WidthOf(t, to)),
                delegate(bool isGiven) { foreach (ToolButton t in tools) t.Words = isGiven ? to : ToolButton.Whole; });
        }

        static double WidthOf(ToolButton t, int words)
        {
            return t.Visibility == Visibility.Collapsed ? 0 : t.WidthWith(words);
        }

        /// <summary>After a change of what stands in it.</summary>
        public void MakeRoom()
        {
            if (ActualWidth < 1) return;
            // The buttons have just as many words as there was room for before; the rest does not change.
            double others = Children.Cast<UIElement>().Sum(e => e.DesiredSize.Width) - some.Sum(t => t.DesiredSize.Width) + (middle == null ? 1 : 2) * Apart;
            savings.Make(others + some.Sum(t => WidthOf(t, ToolButton.Whole)) - ActualWidth);
        }

        protected override Size MeasureOverride(Size available)
        {
            double height = 0;
            foreach (UIElement e in Children)
            {
                e.Measure(new Size(double.PositiveInfinity, available.Height));
                height = Math.Max(height, e.DesiredSize.Height);
            }
            return new Size(0, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double first = left.DesiredSize.Width, last = final.Width - right.DesiredSize.Width;
            left.Arrange(new Rect(0, 0, first, final.Height));
            right.Arrange(new Rect(last, 0, right.DesiredSize.Width, final.Height));
            if (middle == null) return final;
            // Its margins are those of the window: what is as far from both edges lies in the middle.
            double width = middle.DesiredSize.Width, centre = (final.Width + Margin.Left + Margin.Right) / 2 - Margin.Left;
            middle.Arrange(new Rect(Math.Round(Math.Max(first + Apart, Math.Min(last - Apart - width, centre - width / 2))), 0, width, final.Height));
            return final;
        }
    }
}
