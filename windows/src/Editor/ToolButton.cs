using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Kadraj.Design;

namespace Kadraj.Editor
{
    /// <summary>
    /// A tool of the editor: a sign with its name. Where there is little room it makes do with fewer words, or with the
    /// sign alone. The tip always stays, and whoever listens to the screen always hears the whole name.
    /// </summary>
    sealed class ToolButton : Button
    {
        /// <summary>Everything can be read, only the short name, only the sign.</summary>
        public const int Whole = 0, Brief = 1, Bare = 2;
        const double Side = 11, Between = 8;

        readonly TextBlock label;
        /// <summary>The width of everything but the words.</summary>
        readonly double rest;
        string title, brief;
        int words;

        public ToolButton(string title, FrameworkElement sign, double signWidth, Action action, bool opensMenu = false)
        {
            Style = Theme.Style("PlainButton");
            Height = 36;
            Padding = new Thickness(Side, 0, Side, 0);
            FontWeight = FontWeights.Bold;
            Look.SetRadius(this, new CornerRadius(10));
            label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            TextBlock arrow = opensMenu ? Ui.Icon(Glyph.ChevronDown, 9, Theme.Text2) : null;
            Content = Ui.Row(Between, new Border { Width = signWidth, Child = sign }, label, arrow);
            rest = 2 * Side + signWidth + (opensMenu ? Between + WidthOf(arrow) : 0);
            SetTitle(title, null);
            Click += delegate { action(); };
        }

        /// <param name="color">Of the sign. Null: that of the words</param>
        public ToolButton(string title, string glyph, Action action, Brush color = null, bool opensMenu = false)
            : this(title, Sign(glyph, color), 18, action, opensMenu) { }

        static TextBlock Sign(string glyph, Brush color)
        {
            TextBlock t = Ui.Icon(glyph, 17, color);
            if (color == null) t.ClearValue(TextBlock.ForegroundProperty);
            return t;
        }

        /// <param name="brief">Fewer words that still say it. Null: there are none</param>
        public void SetTitle(string title, string brief)
        {
            this.title = title;
            this.brief = brief ?? title;
            AutomationProperties.SetName(this, title);
            Words = words;
        }

        /// <summary>Whole, Brief or Bare.</summary>
        public int Words
        {
            get { return words; }
            set
            {
                words = value;
                label.Text = value == Brief ? brief : title;
                Ui.Show(label, value != Bare);
            }
        }

        /// <summary>How wide it is with so many words.</summary>
        public double WidthWith(int words)
        {
            return words == Bare ? rest : rest + Between + WidthOf(words == Brief ? brief : title, FontSize);
        }

        /// <summary>How wide bold words are.</summary>
        public static double WidthOf(string words, double size)
        {
            return WidthOf(new TextBlock { Text = words, FontFamily = Theme.Font, FontSize = size, FontWeight = FontWeights.Bold });
        }

        static double WidthOf(TextBlock t)
        {
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return t.DesiredSize.Width;
        }
    }

    /// <summary>What a bar gives up when there is little room, one after the other, until everything else fits.</summary>
    sealed class Savings
    {
        sealed class Step
        {
            public Func<double> Saves;
            public Action<bool> Give;
        }

        readonly List<Step> steps = new List<Step>();

        /// <param name="saves">So many points</param>
        /// <param name="give">True: it is given up. All of them are asked in their order, so a later one may give up more of the same.</param>
        public void Add(Func<double> saves, Action<bool> give)
        {
            steps.Add(new Step { Saves = saves, Give = give });
        }

        /// <param name="missing">So many points are missing as long as nothing is given up.</param>
        public void Make(double missing)
        {
            foreach (Step s in steps)
            {
                bool isGiven = missing > 0;
                if (isGiven) missing -= s.Saves();
                s.Give(isGiven);
            }
        }
    }
}
