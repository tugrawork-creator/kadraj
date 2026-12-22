using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Recorder;

namespace Kadraj.Export
{
    /// <summary>
    /// What one gets: the video as it looks now, in its real shape on black, between the corners of the viewfinder, and below
    /// it the name of the file. As wide as its column, and as high as what stands beside it.
    /// </summary>
    sealed class VideoPicture : Panel
    {
        static readonly DependencyProperty CornerColorProperty = DependencyProperty.Register("CornerColor", typeof(Brush), typeof(VideoPicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        const double Edge = 22, Line = 6, ToName = 18;
        static readonly Geometry Corner = Corners.UpperLeft(27, 9);

        /// <summary>The corners take hold of the picture: 0 = still away from it, 1 = there.</summary>
        static readonly DependencyProperty HoldProperty = DependencyProperty.Register("Hold", typeof(double), typeof(VideoPicture), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        readonly FadingPicture picture = new FadingPicture(6);
        /// <summary>As long as there is no picture.</summary>
        readonly TextBlock sign = Ui.Icon(Glyph.Film, 34, Theme.Text3);
        readonly TextBlock name = Ui.Text("", 14.5, FontWeights.Bold);
        double proportion = 16 / 9.0;
        Rect place;

        public VideoPicture()
        {
            Theme.Paint(this, CornerColorProperty, Theme.Accent);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (UIElement e in new UIElement[] { sign, picture, name }) Children.Add(e);
        }

        /// <param name="proportion">Width / height of the video, which is known before there is a picture</param>
        public void Show(BitmapSource bitmap, double proportion)
        {
            this.proportion = proportion;
            picture.Source = bitmap;
            Ui.Show(sign, bitmap == null);
            InvalidateVisual();
        }

        /// <summary>When it appears, and once more when the video is made.</summary>
        public void Hold()
        {
            Motion.Run(this, HoldProperty, 0.26);
        }

        /// <param name="path">The whole of it once it is known, for the tip; or null</param>
        public void Say(string file, string path)
        {
            name.Text = file;
            name.ToolTip = path;
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 0 : available.Width;
            name.Measure(new Size(Math.Max(0, width - 2 * Edge), double.PositiveInfinity));
            sign.Measure(available);
            picture.Measure(available);
            return new Size(width, 0);
        }

        protected override Size ArrangeOverride(Size final)
        {
            const double around = Edge + Line;
            Rect r = Viewfinder.Fit(new Rect(around, around, Math.Max(1, final.Width - 2 * around), Math.Max(1, final.Height - 2 * around - ToName - name.DesiredSize.Height)), proportion);
            place = new Rect(Math.Round(r.X), Math.Round(r.Y), Math.Round(r.Width), Math.Round(r.Height));
            picture.Arrange(place);
            sign.Arrange(place);
            name.Arrange(new Rect(Edge, place.Bottom + ToName, Math.Max(0, final.Width - 2 * Edge), name.DesiredSize.Height));
            return final;
        }

        protected override void OnRender(DrawingContext d)
        {
            d.DrawRoundedRectangle(Theme.Well, null, new Rect(RenderSize), 16, 16);
            double away = Line / 2 + 1 + 9 * (1 - (double)GetValue(HoldProperty));
            Corners.Draw(d, Rect.Inflate(place, away, away), Corner, Corners.Pen((Brush)GetValue(CornerColorProperty), Line));
        }
    }

    /// <summary>A kind of file in words that need no knowledge. How experts call it stands below, smaller.</summary>
    sealed class FormatTile : RadioButton
    {
        readonly Border back = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 10, 12, 10), Height = 88 };
        readonly TextBlock tick = Ui.Icon(Glyph.Check, 13);

        /// <param name="exact">The name in full, for those who listen to the screen</param>
        public FormatTile(string words, string name, string exact, string tip, Action chosen)
        {
            Style = Theme.Style("BareChoice");
            FocusVisualStyle = Theme.Style("RoundedFocus");
            Look.SetRadius(this, back.CornerRadius);
            GroupName = "ExportFormat";
            Cursor = Cursors.Hand;
            TextBlock title = Ui.Text(words, 14, FontWeights.Bold), below = Ui.Text(name, 13);
            title.TextWrapping = TextWrapping.Wrap;
            title.LineHeight = 18;
            title.VerticalAlignment = VerticalAlignment.Top;
            below.VerticalAlignment = tick.VerticalAlignment = VerticalAlignment.Bottom;
            tick.HorizontalAlignment = HorizontalAlignment.Right;
            tick.Margin = new Thickness(0, 0, 0, 1);
            below.Opacity = 0.72;
            Grid all = new Grid();
            foreach (TextBlock t in new[] { title, below, tick })
            {
                // All of it has the colour of the tile, which is another one when that is chosen.
                t.ClearValue(TextBlock.ForegroundProperty);
                all.Children.Add(t);
            }
            back.Child = all;
            Content = back;
            Ui.Explain(this, tip);
            AutomationProperties.SetName(this, exact);
            AutomationProperties.SetHelpText(this, words + ". " + tip);
            MouseEnter += delegate { Update(); };
            MouseLeave += delegate { Update(); };
            Unchecked += delegate { Update(); };
            Checked += delegate
            {
                Update();
                chosen();
            };
            IsEnabledChanged += delegate { back.Opacity = IsEnabled ? 1 : 0.4; };
            Update();
        }

        void Update()
        {
            bool on = IsChecked == true;
            Theme.Paint(back, Border.BackgroundProperty, on ? Theme.Accent : IsMouseOver ? Theme.FillOver : Theme.Fill);
            Theme.Paint(this, ForegroundProperty, on ? Theme.OnAccent : Theme.Text);
            Ui.Show(tick, on);
        }
    }

    /// <summary>The disc of the countdown, for its sister: here the ring fills, and in the middle stands how much is done.</summary>
    sealed class ProgressDisc : ProgressBar
    {
        const double Side = 200, Ring = 91, Thickness = 7, Letters = 48;
        static readonly Typeface Heavy = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal);

        public ProgressDisc()
        {
            // It draws itself. For those who listen to the screen it is a bar like any other.
            OverridesDefaultStyle = true;
            Width = Height = Side;
            Maximum = 1;
            Theme.Paint(this, BackgroundProperty, Theme.Well);
            Theme.Paint(this, BorderBrushProperty, Theme.FillStrong);
            Theme.Paint(this, ForegroundProperty, Theme.Accent);
        }

        protected override void OnValueChanged(double before, double now)
        {
            base.OnValueChanged(before, now);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            Point c = new Point(Side / 2, Side / 2);
            Pen done = new Pen(Foreground, Thickness);
            d.DrawEllipse(Background, null, c, Side / 2, Side / 2);
            d.DrawEllipse(null, new Pen(BorderBrush, Thickness), c, Ring, Ring);
            if (Value > 0.999) d.DrawEllipse(null, done, c, Ring, Ring);
            else if (Value > 0.001)
            {
                double a = Value * 2 * Math.PI;
                StreamGeometry arc = new StreamGeometry();
                using (StreamGeometryContext g = arc.Open())
                {
                    g.BeginFigure(new Point(c.X, c.Y - Ring), false, false);
                    g.ArcTo(new Point(c.X + Ring * Math.Sin(a), c.Y - Ring * Math.Cos(a)), new Size(Ring, Ring), 0, Value > 0.5, SweepDirection.Clockwise, true, false);
                }
                d.DrawGeometry(null, done, arc);
            }
            FormattedText t = new FormattedText(Text.Percent(Math.Floor(Value * 100) / 100), Text.Culture, FlowDirection.LeftToRight, Heavy, Letters, Foreground, null,
                TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            // Its middle by the height of the digits, not by that of the line.
            d.DrawText(t, new Point(c.X - t.Width / 2, c.Y + Letters * 0.36 - t.Baseline));
        }
    }

    /// <summary>A number in large letters, and below it in a word what it is.</summary>
    sealed class Figure
    {
        public readonly TextBlock Value = Ui.Text("", 22, FontWeights.ExtraBold), Title;
        public readonly Stack All;

        public Figure(string title)
        {
            Title = Ui.Text(title, 13, null, Theme.Text2);
            Typography.SetNumeralAlignment(Value, FontNumeralAlignment.Tabular);
            All = Ui.Column(0, Value, Title);
        }
    }
}
