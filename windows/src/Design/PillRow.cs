using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace Kadraj.Design
{
    /// <summary>
    /// Names with their signs side by side, at the head of a window. A pill lies under the chosen one and slides to the next.
    /// Where the way through a window stands beside its main button, the pill is quiet: only one of them may be the lightest.
    /// </summary>
    class PillRow : Panel
    {
        static readonly DependencyProperty WayProperty = DependencyProperty.Register("Way", typeof(double), typeof(PillRow), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsArrange));
        const double Gap = 2;

        readonly bool isQuiet;
        readonly string group = Guid.NewGuid().ToString();
        readonly Border pill = new Border { CornerRadius = new CornerRadius(22), IsHitTestVisible = false };
        readonly List<RadioButton> all = new List<RadioButton>();
        readonly List<TextBlock> signs = new List<TextBlock>(), counts = new List<TextBlock>();
        Rect from, shown;

        /// <summary>Which one, counted from 0.</summary>
        public int Chosen { get; private set; }
        /// <summary>It is another one now.</summary>
        public event Action Changed;

        public PillRow(int chosen, bool isQuiet = false)
        {
            Chosen = chosen;
            this.isQuiet = isQuiet;
            Theme.Paint(pill, Border.BackgroundProperty, isQuiet ? Theme.FillStrong : Theme.Accent);
            Children.Add(pill);
            Ui.OneStop(this);
        }

        public void Add(string glyph, string title, string tip)
        {
            int index = all.Count;
            // They take the colour of the button, which changes with the pill.
            TextBlock sign = Ui.Icon(glyph, 18), word = Ui.Text(title, 15.5), count = Ui.Text("", 14);
            foreach (TextBlock t in new[] { sign, word }) t.ClearValue(TextBlock.ForegroundProperty);
            Theme.Paint(count, TextBlock.ForegroundProperty, Theme.Text2);
            Typography.SetNumeralAlignment(count, FontNumeralAlignment.Tabular);
            Ui.Show(count, false);
            RadioButton r = new RadioButton { Style = Theme.Style("Kind"), GroupName = group, Content = Ui.Row(9, sign, word, count), IsChecked = index == Chosen };
            AutomationProperties.SetName(r, title);
            // Otherwise this key would press the main button of the window.
            KeyboardNavigation.SetAcceptsReturn(r, true);
            Ui.Explain(r, tip);
            r.Checked += delegate
            {
                if (Chosen == index) return;
                Chosen = index;
                from = shown;
                Motion.Run(this, WayProperty, 0.18);
                InvalidateArrange();
                Paint();
                if (Changed != null) Changed();
            };
            all.Add(r);
            signs.Add(sign);
            counts.Add(count);
            Children.Add(r);
            Paint();
        }

        /// <summary>On a quiet pill the letters stay as they are, and the others step back.</summary>
        void Paint()
        {
            if (!isQuiet) return;
            for (int i = 0; i < all.Count; i++) Theme.Paint(all[i], Control.ForegroundProperty, i == Chosen ? Theme.Text : Theme.Text2);
        }

        /// <summary>As if the user had chosen it.</summary>
        public void Choose(int index)
        {
            all[index].IsChecked = true;
        }

        /// <summary>How many there are of something, after its name.</summary>
        /// <param name="count">Null: it is not said</param>
        public void Count(int index, int? count)
        {
            Ui.Show(counts[index], count.HasValue);
            if (count.HasValue) counts[index].Text = count.Value.ToString();
        }

        /// <summary>Where there is little room the names do without their signs.</summary>
        public bool HasSigns
        {
            set { foreach (TextBlock sign in signs) Ui.Show(sign, value); }
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = Gap * Math.Max(0, all.Count - 1), height = 0;
            foreach (RadioButton r in all)
            {
                r.Measure(new Size(double.PositiveInfinity, available.Height));
                width += r.DesiredSize.Width;
                height = Math.Max(height, r.DesiredSize.Height);
            }
            pill.Measure(new Size(width, height));
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double x = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Rect place = new Rect(x, 0, all[i].DesiredSize.Width, final.Height);
                all[i].Arrange(place);
                if (i == Chosen) shown = Motion.Between(from, place, (double)GetValue(WayProperty));
                x += place.Width + Gap;
            }
            pill.Arrange(shown);
            return final;
        }
    }
}
