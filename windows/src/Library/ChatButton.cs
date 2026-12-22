using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Library
{
    /// <summary>
    /// On the picture of a recording: copies it, small enough for a chat. While that is being made the button fills from the
    /// left, and afterwards it says that the video can be pasted.
    /// </summary>
    sealed class ChatButton : Button
    {
        public enum Condition { Rests, Works, IsReady }

        static readonly Color Filled = ((SolidColorBrush)Theme.Glass["FillStrong"]).Color, Free = Color.FromArgb(0, Filled.R, Filled.G, Filled.B);
        readonly Border plate, reach;
        readonly TextBlock sign, title;
        readonly bool isLarge;

        public ChatButton(bool isLarge)
        {
            this.isLarge = isLarge;
            Style = Theme.Style("BareButton");
            FocusVisualStyle = Theme.Style("CapsuleFocus");
            Cursor = Cursors.Hand;
            Height = isLarge ? 34 : 26;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Bottom;
            sign = Ui.Icon(Glyph.Copy, isLarge ? 15 : 13);
            title = Ui.Text("", isLarge ? 14 : 13.5, FontWeights.Bold);
            Typography.SetNumeralAlignment(title, FontNumeralAlignment.Tabular);
            // Its edge is seen on a black picture as well.
            plate = Theme.Paint(new Border { CornerRadius = new CornerRadius(Height / 2), BorderThickness = new Thickness(1) }, Border.BorderBrushProperty, Theme.Rim);
            reach = new Border { CornerRadius = new CornerRadius(Height / 2 - 1), Margin = plate.BorderThickness };
            Grid all = new Grid();
            all.Children.Add(plate);
            all.Children.Add(reach);
            all.Children.Add(Ui.Margin(Ui.Row(isLarge ? 8 : 6, Ui.Middle(sign), Ui.Middle(title)), isLarge ? 14 : 10, 0, isLarge ? 16 : 12, 1));
            Content = all;
            MouseEnter += delegate { Theme.Paint(plate, Border.BackgroundProperty, Theme.FillOver); };
            MouseLeave += delegate { Theme.Paint(plate, Border.BackgroundProperty, Theme.Card); };
            Theme.Paint(plate, Border.BackgroundProperty, Theme.Card);
            Say(Condition.Rests, 0, 0);
        }

        /// <param name="progress">0 ... 1 while it is made</param>
        /// <param name="limit">Megabytes</param>
        public void Say(Condition condition, double progress, int limit)
        {
            bool works = condition == Condition.Works;
            string percent = Text.Percent(Math.Floor(progress * 100) / 100);
            sign.Text = condition == Condition.IsReady ? Glyph.Check : Glyph.Copy;
            Theme.Paint(sign, TextBlock.ForegroundProperty, condition == Condition.IsReady ? Theme.Good : Theme.Text);
            title.Text = works ? isLarge ? Text.Format("Hazırlanıyor: %@", percent) : percent : condition == Condition.IsReady ? Text.Get("Panoda") : isLarge ? Text.Get("Discord için Kopyala") : Text.Get("Kopyala");
            reach.Background = !works ? null : new LinearGradientBrush(new GradientStopCollection { new GradientStop(Filled, progress), new GradientStop(Free, progress) }, 0);
            AutomationProperties.SetName(this, condition == Condition.Rests ? Text.Get("Discord için Kopyala") : title.Text);
            Ui.Explain(this, condition == Condition.IsReady ? Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") : works ? null : Text.Format("Videoyu %lld MB'a sığdırıp panoya koyar; sohbete Ctrl+V ile yapıştırırsın.", limit));
        }
    }
}
