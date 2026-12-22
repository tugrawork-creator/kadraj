using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>What somebody wants to record, as they would say it.</summary>
    enum RecordingKind
    {
        Screen,
        Window,
        /// <summary>A display or a window, recorded as games are (see RecordingOptions.Game).</summary>
        Game,
        /// <summary>Not the screen: the camera alone, whose film is the video then.</summary>
        Camera
    }

    /// <summary>The kinds of recordings side by side. A pill lies under the chosen one and slides to the next.</summary>
    sealed class KindRow : Panel
    {
        static readonly DependencyProperty WayProperty = DependencyProperty.Register("Way", typeof(double), typeof(KindRow), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsArrange));
        const double Gap = 2;

        readonly Border pill = new Border { CornerRadius = new CornerRadius(22), IsHitTestVisible = false };
        readonly List<RadioButton> all = new List<RadioButton>();
        Rect from, shown;

        public RecordingKind Selected { get; private set; }
        /// <summary>The user has chosen another one.</summary>
        public event Action Changed;

        public KindRow(RecordingKind selected)
        {
            Selected = selected;
            Theme.Paint(pill, Border.BackgroundProperty, Theme.Accent);
            Children.Add(pill);
            Add(RecordingKind.Screen, Glyph.Display, Text.Get("Ekran"), Text.Get("Bütün ekranı kaydeder"));
            Add(RecordingKind.Window, Glyph.Window, Text.Get("Pencere"), Text.Get("Yalnızca seçtiğin pencereyi kaydeder"));
            Add(RecordingKind.Game, Glyph.Game, Text.Get("Oyun"), Text.Get("Oyunun üstünde yalnızca küçük bir işaret durur; istersen yalnızca son saniyeler saklanır"));
            Add(RecordingKind.Camera, Glyph.Video, Text.Get("Yalnızca Kamera"), Text.Get("Ekran kaydedilmez, video kameranın gördüğü olur"));
        }

        void Add(RecordingKind kind, string glyph, string title, string tip)
        {
            // They take the colour of the button, which changes with the pill.
            TextBlock sign = Ui.Icon(glyph, 18), word = Ui.Text(title, 15.5);
            sign.ClearValue(TextBlock.ForegroundProperty);
            word.ClearValue(TextBlock.ForegroundProperty);
            RadioButton r = new RadioButton { Style = Theme.Style("Kind"), GroupName = "Kind", Content = Ui.Row(9, sign, word), IsChecked = kind == Selected };
            AutomationProperties.SetName(r, title);
            Ui.Explain(r, tip);
            r.Checked += delegate
            {
                if (Selected == kind) return;
                Selected = kind;
                from = shown;
                Motion.Run(this, WayProperty, 0.18);
                InvalidateArrange();
                if (Changed != null) Changed();
            };
            all.Add(r);
            Children.Add(r);
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = Gap * (all.Count - 1), height = 0;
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
                if (i == (int)Selected) shown = Motion.Between(from, place, (double)GetValue(WayProperty));
                x += place.Width + Gap;
            }
            pill.Arrange(shown);
            return final;
        }
    }
}
