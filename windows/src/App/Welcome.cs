using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Kadraj.Design;

namespace Kadraj.App
{
    /// <summary>
    /// How Kadraj introduces itself: what stands in the questions that it asks before it opens, and before it goes. For somebody
    /// who has opened a downloaded file this is the first thing there is to see of it.
    /// </summary>
    static class Welcome
    {
        const double Wide = 452;

        /// <summary>
        /// The viewfinder as it looks before anything is recorded: black glass and white corners. They take hold when it opens.
        /// Between them there is either the red dot, and then all of it is the sign of Kadraj, or something else.
        /// </summary>
        sealed class Stage : Grid
        {
            sealed class Frame : FrameworkElement
            {
                static readonly DependencyProperty ColorProperty = DependencyProperty.Register("Color", typeof(Brush), typeof(Frame), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
                static readonly DependencyProperty HoldProperty = DependencyProperty.Register("Hold", typeof(double), typeof(Frame), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
                const double Line = 11;
                static readonly Geometry Corner = Corners.UpperLeft(50, 17);
                readonly bool hasDot;

                public Frame(bool hasDot)
                {
                    this.hasDot = hasDot;
                    IsHitTestVisible = false;
                    Theme.Paint(this, ColorProperty, Theme.Text);
                    Loaded += delegate { Motion.Run(this, HoldProperty, 0.26); };
                }

                protected override void OnRender(DrawingContext d)
                {
                    double hold = (double)GetValue(HoldProperty), away = Line / 2 - 12 * (1 - hold);
                    Rect all = new Rect(RenderSize);
                    Corners.Draw(d, Rect.Inflate(all, -away, -away), Corner, Corners.Pen((Brush)GetValue(ColorProperty), Line));
                    double radius = all.Height * 0.24 * (0.8 + 0.2 * hold);
                    if (hasDot) d.DrawEllipse(Theme.Record, null, new Point(all.Width / 2, all.Height / 2), radius, radius);
                }
            }

            /// <param name="content">Between the corners; null: the dot</param>
            public Stage(FrameworkElement content)
            {
                Height = 188;
                Resources.MergedDictionaries.Add(Theme.Glass);
                Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(20) }, Border.BackgroundProperty, Theme.Ground));
                Children.Add(Ui.Margin(new Frame(content == null), 24, 24, 24, 24));
                if (content != null) Children.Add(Ui.Centered(content));
            }
        }

        static TextBlock Heading(string text, double size)
        {
            TextBlock t = Ui.Text(text, size, FontWeights.ExtraBold);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        static TextBlock Sentence(string text)
        {
            TextBlock t = Ui.Note(text, 15);
            t.LineHeight = 22;
            return t;
        }

        /// <summary>One line of a list: a sign or a number, and what it is about.</summary>
        static FrameworkElement Point(FrameworkElement sign, string text)
        {
            TextBlock t = Ui.Note(text, 14.5);
            t.LineHeight = 21;
            Theme.Paint(t, TextBlock.ForegroundProperty, Theme.Text);
            sign.Width = 24;
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            return Ui.Row(8, sign, Ui.Stretch(t));
        }

        /// <summary>That is how it will be, and it is good.</summary>
        static FrameworkElement Good(string text)
        {
            TextBlock tick = Ui.Icon(Glyph.Check, 17, Theme.Good);
            tick.FontWeight = FontWeights.Bold;
            tick.Margin = new Thickness(0, 3, 0, 0);
            return Point(tick, text);
        }

        static FrameworkElement Step(int number, string text)
        {
            TextBlock t = Ui.Text(number.ToString(Text.Culture), 15, FontWeights.ExtraBold);
            t.LineHeight = 21;
            return Point(t, text);
        }

        /// <summary>Without the viewfinder: there is nothing to look forward to.</summary>
        static Stack Page(string title, params UIElement[] rest)
        {
            Mark sign = new Mark(40) { HorizontalAlignment = HorizontalAlignment.Left };
            Stack all = Ui.Column(0, sign, Ui.Margin(Heading(title, 24), 0, 14, 0, 0));
            foreach (UIElement e in rest) all.Children.Add(e);
            all.Width = Wide;
            return all;
        }

        public static UIElement ToInstall()
        {
            Stack points = Ui.Column(8, Good(Text.Get("Başlat menüsüne eklenir")), Good(Text.Get("Yeni sürümlere geçmek kolaylaşır")), Good(Text.Get("Yönetici izni gerekmez, istediğin zaman kaldırırsın")));
            Stack all = Ui.Column(0, new Stage(null), Ui.Margin(Heading("Kadraj", 34), 0, 18, 0, 0),
                Ui.Margin(Sentence(Text.Get("Ekranını kaydet, düzenle, paylaş. Ücretsiz; sen istemedikçe hiçbir kaydın bilgisayarından çıkmaz.")), 0, 2, 0, 0),
                Ui.Margin(Heading(Text.Get("Kadraj kurulsun mu?"), 17), 0, 24, 0, 0), Ui.Margin(points, 0, 10, 0, 0));
            all.Width = Wide;
            return all;
        }

        public static UIElement ToUpdate(string from, string to)
        {
            TextBlock arrow = Ui.Icon(Glyph.ChevronRight, 22, Theme.Text2);
            arrow.Margin = new Thickness(18, 0, 18, 14);
            // The arrow is in the middle, however long the versions are.
            Grid versions = new Grid();
            foreach (FrameworkElement e in new[] { Version(from, Text.Get("Kurulu olan"), Theme.Text2), arrow, Version(to, Text.Get("Açtığın dosya"), Theme.Text) })
            {
                Grid.SetColumn(e, versions.Children.Count);
                versions.ColumnDefinitions.Add(new ColumnDefinition { Width = e == arrow ? GridLength.Auto : new GridLength(136) });
                versions.Children.Add(e);
            }
            Stack all = Ui.Column(0, new Stage(versions), Ui.Margin(Heading(Text.Get("Kadraj güncellensin mi?"), 24), 0, 20, 0, 0),
                Ui.Margin(Good(Text.Get("Kayıtların, stillerin ve ayarların yerinde kalır")), 0, 10, 0, 0));
            all.Width = Wide;
            return all;
        }

        static FrameworkElement Version(string number, string about, Brush color)
        {
            TextBlock large = Ui.Text(number, 38, FontWeights.ExtraBold, color), small = Ui.Text(about, 13.5, null, Theme.Text2);
            Typography.SetNumeralAlignment(large, FontNumeralAlignment.Tabular);
            large.HorizontalAlignment = small.HorizontalAlignment = HorizontalAlignment.Center;
            return Ui.Column(0, large, small);
        }

        /// <param name="folder">Where the recordings are</param>
        /// <param name="isNeeded">Another Kadraj goes on with the settings and keys of this one.</param>
        public static UIElement ToRemove(string folder, bool isNeeded = false)
        {
            TextBlock gone = Ui.Icon(Glyph.Close, 15, Theme.Text2);
            gone.FontWeight = FontWeights.Bold;
            gone.Margin = new Thickness(0, 4, 0, 0);
            return Page(Text.Get("Kadraj kaldırılsın mı?"), Ui.Margin(Ui.Column(8, Good(Text.Format("Kayıtların silinmez, %@ klasöründe kalır.", folder)), Good(Text.Get("Kaydettiğin stiller de kalır.")),
                isNeeded ? Good(Text.Get("Ayarların ve anahtarların, Microsoft Store'dan kurduğun Kadraj için kalır."))
                    : Point(gone, Text.Get("Ayarların, bütün anahtarların (yayın, OpenAI, Claude), ChatGPT girişin ve indirilen konuşma dosyaları silinir."))), 0, 14, 0, 0));
        }

        public static UIElement AboutWindows()
        {
            return Page(Text.Get("Kadraj bu Windows'ta çalışmaz"),
                Ui.Margin(Sentence(Text.Get("Windows 11 ya da Windows 10'un 2004 veya daha yeni bir sürümü gerekir. Windows'u güncelleyip yeniden dene.")), 0, 8, 0, 0));
        }

        public static UIElement AboutMedia()
        {
            return Page(Text.Get("Windows'un video parçaları eksik"),
                Ui.Margin(Sentence(Text.Get("Windows'un “N” sürümleri, Kadraj'ın kayıt ve oynatma için kullandığı parçalar olmadan gelir. Üç adımda ekleyebilirsin:")), 0, 8, 0, 0),
                Ui.Margin(Ui.Column(8, Step(1, Text.Get("Ayarlar'daki isteğe bağlı özelliklerden “Medya Özellik Paketi”ni (Media Feature Pack) ekle.")), Step(2, Text.Get("Bilgisayarı yeniden başlat.")),
                    Step(3, Text.Get("Kadraj'ı tekrar aç."))), 0, 16, 0, 0));
        }
    }
}
