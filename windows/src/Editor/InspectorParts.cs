using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Editor
{
    /// <summary>A small picture, colour or shape that can be chosen, with or without its name below.</summary>
    sealed class Tile : Button
    {
        /// <summary>From the picture to the outer edge of the corners. Grids of tiles reach that far beyond their column.</summary>
        public const double Rim = 5;
        /// <summary>Below a name, so that it stands nearer to its own picture than to the one of the next row.</summary>
        const double Below = 8;
        /// <summary>The names of narrow pictures may be a little wider than these.</summary>
        const double Beyond = 6;

        readonly Marking marking;
        readonly TextBlock title;
        bool isChosen;

        /// <param name="tip">What it is called for those who listen to the screen, too</param>
        /// <param name="title">Below the picture; null: nothing is</param>
        public Tile(UIElement picture, string tip, double radius, Action action, string title = null)
        {
            Style = Theme.Style("BareButton");
            FocusVisualStyle = Theme.Style("RoundedFocus");
            Cursor = Cursors.Hand;
            marking = new Marking(radius + Rim - 1.25);
            Grid framed = new Grid { Background = Brushes.Transparent };
            framed.Children.Add(new Border { Margin = new Thickness(Rim), Child = picture });
            framed.Children.Add(marking);
            if (title != null)
            {
                this.title = Ui.Text(title, 13);
                this.title.HorizontalAlignment = HorizontalAlignment.Center;
                this.title.Margin = new Thickness(-Beyond, 0, -Beyond, Below);
            }
            Content = title == null ? (object)framed : Ui.Column(1, framed, this.title);
            Ui.Tip(this, tip);
            MouseEnter += delegate { Look_(); };
            MouseLeave += delegate { Look_(); };
            Click += delegate { action(); };
            Look_();
        }

        /// <summary>Rows of tiles whose pictures begin and end where everything else on the page does.</summary>
        public static UniformGrid Table(int columns, bool hasTitles)
        {
            return Ui.OneStop(new UniformGrid { Columns = columns, Margin = new Thickness(-Rim, -Rim, -Rim, hasTitles ? -Below : -Rim) });
        }

        public string Title { set { title.Text = value; } }

        public bool IsChosen
        {
            get { return isChosen; }
            set
            {
                isChosen = value;
                TabIndex = value ? 0 : int.MaxValue;
                AutomationProperties.SetItemStatus(this, value ? Text.Get("Seçili") : "");
                Look_();
            }
        }

        void Look_()
        {
            marking.Color = isChosen ? Theme.Accent : IsMouseOver ? Theme.Text3 : null;
            if (title == null) return;
            title.FontWeight = isChosen ? FontWeights.Bold : FontWeights.Medium;
            Theme.Paint(title, TextBlock.ForegroundProperty, isChosen || IsMouseOver ? Theme.Text : Theme.Text2);
        }
    }

    /// <summary>What belongs together on a page, one below the other, with a line between those that are there.</summary>
    sealed class Sections : Panel
    {
        const double Gap = 18;
        static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush), typeof(Sections), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsArrange));
        /// <summary>Filled anew whenever something moves. Asking for another OnRender from there would never come to an end.</summary>
        readonly DrawingGroup lines = new DrawingGroup();

        public Sections()
        {
            Theme.Paint(this, LineProperty, Theme.Line);
        }

        protected override Size MeasureOverride(Size available)
        {
            double height = 0, width = 0;
            foreach (UIElement e in InternalChildren)
            {
                if (e.Visibility == Visibility.Collapsed) continue;
                e.Measure(new Size(available.Width, double.PositiveInfinity));
                height += (height > 0 ? 2 * Gap + 1 : 0) + e.DesiredSize.Height;
                width = Math.Max(width, e.DesiredSize.Width);
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Brush line = (Brush)GetValue(LineProperty);
            double y = 0;
            using (DrawingContext d = lines.Open())
                foreach (UIElement e in InternalChildren)
                {
                    if (e.Visibility == Visibility.Collapsed) continue;
                    if (y > 0)
                    {
                        d.DrawRectangle(line, null, new Rect(0, y + Gap, final.Width, 1));
                        y += 2 * Gap + 1;
                    }
                    e.Arrange(new Rect(0, y, final.Width, e.DesiredSize.Height));
                    y += e.DesiredSize.Height;
                }
            return final;
        }

        protected override void OnRender(DrawingContext d)
        {
            base.OnRender(d);
            d.DrawDrawing(lines);
        }
    }
}
