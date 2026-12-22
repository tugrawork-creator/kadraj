using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Shots
{
    /// <summary>The tools beside the picture: what the mouse makes on it. All of them with their names, as the pages of the editor.</summary>
    sealed class ShotRail : Border
    {
        const double ButtonHeight = 66, Between = 6;

        readonly ShotModel model;
        readonly ShotStage stage;
        readonly RadioButton[] buttons;
        bool isFollowing;

        public ShotRail(ShotModel model, ShotStage stage)
        {
            this.model = model;
            this.stage = stage;
            string[] names = { Text.Get("Ok"), Text.Get("Çerçeve"), Text.Get("Yazı"), Text.Get("Gizle"), Text.Get("Kırpma") };
            string[] tips = { Text.Get("Ok çiz"), Text.Get("Çerçeve çiz"), Text.Get("Yazı yaz"), Text.Get("Bir yeri okunmaz yap"), Text.Get("Görüntüyü Kırp") };
            string group = System.Guid.NewGuid().ToString();
            StackPanel all = Ui.OneStop(new StackPanel { Margin = new Thickness(6, 3, 6, 3) });
            buttons = new RadioButton[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                ShotTool tool = (ShotTool)i;
                TextBlock name = new TextBlock { Text = names[i], HorizontalAlignment = HorizontalAlignment.Center };
                RadioButton b = buttons[i] = new RadioButton
                {
                    Style = Theme.Style("Tab"), GroupName = group, Height = ButtonHeight, Margin = new Thickness(0, Between / 2, 0, Between / 2), Content = Ui.Column(5, Sign(tool), name)
                };
                AutomationProperties.SetName(b, names[i]);
                Ui.Explain(b, tips[i] + " (" + (i + 1) + ")" + (tool == ShotTool.Text ? "\n" + Text.Get("Enter bitirir, Shift+Enter yeni satır açar") : ""));
                KeyboardNavigation.SetAcceptsReturn(b, true);
                b.Checked += delegate { if (!isFollowing) Choose(tool); };
                all.Children.Add(b);
            }
            Child = all;
            CornerRadius = new CornerRadius(Theme.PanelRadius);
            Theme.Paint(this, BackgroundProperty, Theme.Card);
            model.Changed += Follow;
            Follow();
        }

        public void Choose(ShotTool tool)
        {
            stage.EndWriting();
            model.Tool = tool;
            // It may not have been possible: something is held.
            Follow();
        }

        void Follow()
        {
            isFollowing = true;
            buttons[(int)model.Tool].IsChecked = true;
            isFollowing = false;
        }

        // ------------------------------------------------------------------ Signs

        /// <summary>Drawn, because not every Windows has fitting ones in its fonts.</summary>
        static UIElement Sign(ShotTool tool)
        {
            string line = tool == ShotTool.Arrow ? "M4,18 L17.4,4.6 M8.6,4.4 L17.6,4.4 L17.6,13.4"
                : tool == ShotTool.Frame ? "M5.5,4 L16.5,4 A2.7,2.7 0 0 1 19.2,6.7 L19.2,15.3 A2.7,2.7 0 0 1 16.5,18 L5.5,18 A2.7,2.7 0 0 1 2.8,15.3 L2.8,6.7 A2.7,2.7 0 0 1 5.5,4 Z"
                : tool == ShotTool.Text ? "M4,7 L4,4 L18,4 L18,7 M11,4 L11,18 M8.2,18 L13.8,18"
                : tool == ShotTool.Crop ? "M6,1.8 L6,16 L20.2,16 M1.8,6 L16,6 L16,20.2" : null;
            Grid all = new Grid { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center };
            if (line != null)
            {
                Path p = new Path { Data = Geometry.Parse(line), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                Follow(p, Shape.StrokeProperty);
                all.Children.Add(p);
                return all;
            }
            // Squares, as one knows them from what is hidden
            for (int faint = 0; faint < 2; faint++)
            {
                GeometryGroup g = new GeometryGroup();
                for (int i = 0; i < 9; i++)
                    if (i % 2 == faint) g.Children.Add(new RectangleGeometry(new Rect(2.5 + i % 3 * 6, 2.5 + i / 3 * 6, 5, 5), 1.1, 1.1));
                Path p = new Path { Data = g, Opacity = faint == 1 ? 0.4 : 1 };
                Follow(p, Shape.FillProperty);
                all.Children.Add(p);
            }
            return all;
        }

        /// <summary>In the colour that the letters of the button have</summary>
        static void Follow(Shape shape, DependencyProperty property)
        {
            shape.SetBinding(property, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
        }
    }
}
