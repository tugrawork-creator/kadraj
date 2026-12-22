using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Library
{
    /// <summary>
    /// On the picture of a recording: copies it, small enough for a chat. While that is being made the button fills from the
    /// left, and afterwards it says that the video can be pasted.
    /// </summary>
    sealed class ChatButton : PlateButton
    {
        public enum Condition { Rests, Works, IsReady }

        static readonly Color Filled = ((SolidColorBrush)Theme.Glass["FillStrong"]).Color, Free = Color.FromArgb(0, Filled.R, Filled.G, Filled.B);
        readonly Border reach;

        public ChatButton(bool isLarge) : base(isLarge)
        {
            reach = new Border { CornerRadius = new CornerRadius(Height / 2 - 1), Margin = Plate.BorderThickness };
            Layers.Children.Insert(1, reach);
            Say(Condition.Rests, 0, 0);
        }

        /// <param name="progress">0 ... 1 while it is made</param>
        /// <param name="limit">Megabytes</param>
        public void Say(Condition condition, double progress, int limit)
        {
            bool works = condition == Condition.Works, isReady = condition == Condition.IsReady;
            string percent = Text.Percent(Math.Floor(progress * 100) / 100);
            string words = works ? IsLarge ? Text.Format("Hazırlanıyor: %@", percent) : percent : isReady ? Text.Get("Panoda") : IsLarge ? Text.Get("Discord için Kopyala") : Text.Get("Kopyala");
            Write(isReady ? Glyph.Check : Glyph.Copy, isReady ? Theme.Good : Theme.Text, words);
            reach.Background = !works ? null : new LinearGradientBrush(new GradientStopCollection { new GradientStop(Filled, progress), new GradientStop(Free, progress) }, 0);
            AutomationProperties.SetName(this, condition == Condition.Rests ? Text.Get("Discord için Kopyala") : words);
            Ui.Explain(this, isReady ? Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") : works ? null : Text.Format("Videoyu %lld MB'a sığdırıp panoya koyar; sohbete Ctrl+V ile yapıştırırsın.", limit));
        }
    }
}
