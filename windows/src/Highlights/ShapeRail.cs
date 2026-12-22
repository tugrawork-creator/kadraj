using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The shape that the clip gets, beside its picture: each with its name, as the tools of the other windows. Below them, if it
    /// is upright and there is one, whether the face is above the game.
    /// </summary>
    sealed class ShapeRail : Border
    {
        /// <summary>As wide as those of the other windows. The name of the pulse stands below it and is as wide.</summary>
        public const double Wide = 96;
        const double ButtonHeight = 82, Between = 6;

        readonly RadioButton[] buttons;
        readonly Marking[] corners;
        /// <summary>In the sign of the upright one: the game below a face, or the game alone</summary>
        readonly UIElement[] stacked, filled;
        readonly ToggleButton face;
        readonly FrameworkElement faceBox;
        readonly TextBlock faceWords;
        bool isFollowing;

        /// <summary>See ClipShape</summary>
        public event Action<int> Changed;
        /// <summary>The face shall be above the game, or not.</summary>
        public event Action<bool> FaceChanged;

        public ShapeRail()
        {
            string[] names = { Text.Get("Yatay"), Text.Get("Dikey"), Text.Get("Dikey, kırpmadan") };
            string[] tips =
            {
                Text.Get("Kaydın gibi geniş: Discord ve YouTube için"),
                Text.Get("Telefon için: boşluk kalmaz, görüntü iki yanından kırpılır; yüzün de kayıttaysa üstte durur. TikTok, Shorts ve Reels böyledir."),
                Text.Get("Telefon için, ama görüntü kırpılmaz; üstünü ve altını bulanık hâli doldurur.")
            };
            // The game is what is bright in them.
            const string wide = "M5,7 L27,7 A3,3 0 0 1 30,10 L30,20 A3,3 0 0 1 27,23 L5,23 A3,3 0 0 1 2,20 L2,10 A3,3 0 0 1 5,7 Z",
                upright = "M11,1 L21,1 A3,3 0 0 1 24,4 L24,26 A3,3 0 0 1 21,29 L11,29 A3,3 0 0 1 8,26 L8,4 A3,3 0 0 1 11,1 Z";
            stacked = new UIElement[]
            {
                Surface("M8,12 L24,12 L24,26 A3,3 0 0 1 21,29 L11,29 A3,3 0 0 1 8,26 Z", 0.4), Line("M8,12 L24,12"),
                Surface("M16,2.8 A2.1,2.1 0 1 1 15.99,2.8 Z M11.6,11 A4.4,3.2 0 0 1 20.4,11 Z", 1)
            };
            filled = new UIElement[] { Surface(upright, 0.4) };
            UIElement[][] signs =
            {
                new UIElement[] { Surface(wide, 0.4), Line(wide) }, stacked.Concat(filled).Concat(new[] { Line(upright) }).ToArray(),
                new UIElement[] { Surface("M8,10 L24,10 L24,20 L8,20 Z", 0.4), Line(upright), Line("M8,10 L24,10 M8,20 L24,20") }
            };
            string group = Guid.NewGuid().ToString();
            StackPanel all = new StackPanel { Margin = new Thickness(6, 3, 6, 3) }, shapes = Ui.OneStop(new StackPanel());
            all.Children.Add(shapes);
            buttons = new RadioButton[names.Length];
            corners = new Marking[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                Grid sign = new Grid { Width = 32, Height = 30, HorizontalAlignment = HorizontalAlignment.Center }, content = new Grid();
                foreach (UIElement part in signs[i]) sign.Children.Add(part);
                TextBlock name = new TextBlock { Text = names[i], TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxWidth = 80 };
                RadioButton b = buttons[i] = new RadioButton
                {
                    Style = Theme.Style("QuietTab"), GroupName = group, MinHeight = ButtonHeight, Margin = new Thickness(0, Between / 2, 0, Between / 2), Content = content
                };
                content.Children.Add(Ui.Centered(Ui.Margin(Ui.Column(7, sign, name), 0, 8, 0, 8)));
                content.Children.Add(corners[i] = new Marking(14, 2.5, 22));
                AutomationProperties.SetName(b, names[i]);
                Ui.Explain(b, tips[i] + " (" + (i + 1) + ")");
                KeyboardNavigation.SetAcceptsReturn(b, true);
                b.Checked += delegate
                {
                    ShowCorners();
                    if (!isFollowing && Changed != null) Changed(index);
                };
                shapes.Children.Add(b);
            }

            // The switch belongs to the shape above it: it says how upright looks.
            face = Ui.Switch("", true, delegate(bool on) { if (FaceChanged != null) FaceChanged(on); });
            face.Content = null;
            face.HorizontalAlignment = HorizontalAlignment.Center;
            // Its style keeps this distance to words, which stand above it here.
            face.Margin = new Thickness(-12, 0, 0, 0);
            faceWords = Ui.Text("", 13, FontWeights.SemiBold);
            faceWords.HorizontalAlignment = HorizontalAlignment.Center;
            faceWords.TextWrapping = TextWrapping.Wrap;
            faceWords.TextAlignment = TextAlignment.Center;
            Stack box = Ui.Column(7, faceWords, face);
            box.Background = Brushes.Transparent;
            box.Margin = new Thickness(0, 10, 0, 8);
            box.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                // The words are a part of the switch.
                e.Handled = true;
                face.IsChecked = face.IsChecked != true;
                if (FaceChanged != null) FaceChanged(face.IsChecked == true);
            };
            faceBox = box;
            all.Children.Add(box);

            Child = all;
            Width = Wide;
            CornerRadius = new CornerRadius(Theme.PanelRadius);
            Theme.Paint(this, BackgroundProperty, Theme.Card);
            isFollowing = true;
            buttons[0].IsChecked = true;
            isFollowing = false;
            ShowFace(false, false, false);
            IsEnabledChanged += delegate
            {
                all.Opacity = IsEnabled ? 1 : 0.4;
                ShowCorners();
            };
        }

        /// <summary>Around the chosen one, as around everything that is chosen beside a picture. As long as there is no clip, it has no shape.</summary>
        void ShowCorners()
        {
            for (int i = 0; i < buttons.Length; i++) if (corners[i] != null) corners[i].Color = IsEnabled && buttons[i].IsChecked == true ? Theme.Text : null;
        }

        /// <param name="isOffered">It can be chosen now.</param>
        /// <param name="isAbove">Upright, the face is above the game. The sign shows it.</param>
        /// <param name="isCharacter">Not the user's own face: somebody stands in for it.</param>
        public void ShowFace(bool isOffered, bool isAbove, bool isCharacter)
        {
            faceWords.Text = Text.Get(isCharacter ? "Karakter üstte" : "Yüzün üstte");
            AutomationProperties.SetName(face, faceWords.Text);
            Ui.Show(faceBox, isOffered);
            foreach (UIElement e in stacked) Ui.Show(e, isAbove);
            foreach (UIElement e in filled) Ui.Show(e, !isAbove);
        }

        /// <summary>As if somebody had pressed it</summary>
        public void Choose(int index)
        {
            buttons[index].IsChecked = true;
        }

        /// <summary>In the colour that the letters of the button have</summary>
        static Path Line(string data)
        {
            Path p = new Path { Data = Geometry.Parse(data), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            p.SetBinding(Shape.StrokeProperty, OfButton());
            return p;
        }

        static Path Surface(string data, double opacity)
        {
            Path p = new Path { Data = Geometry.Parse(data), Opacity = opacity };
            p.SetBinding(Shape.FillProperty, OfButton());
            return p;
        }

        static Binding OfButton()
        {
            return new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) };
        }
    }
}
