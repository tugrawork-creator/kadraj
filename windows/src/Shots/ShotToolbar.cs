using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;

namespace Kadraj.Shots
{
    /// <summary>The bar below the picture: what the mouse makes, and how that looks.</summary>
    sealed class ShotToolbar : Border
    {
        readonly ShotModel model;
        readonly ShotStage stage;
        readonly RadioButton[] tools;
        readonly List<Tile> colors = new List<Tile>(), sizes = new List<Tile>();
        readonly Segments kinds;
        readonly Stack looks, crop;
        readonly TextBlock cropSize = Ui.Text("", 13, FontWeights.SemiBold);
        readonly Button delete;

        public ShotToolbar(ShotModel model, ShotStage stage)
        {
            this.model = model;
            this.stage = stage;
            string[] titles = { Text.Get("Ok çiz"), Text.Get("Çerçeve çiz"), Text.Get("Yazı yaz"), Text.Get("Gizle"), Text.Get("Görüntüyü Kırp") };
            string[] colorNames = { Text.Get("Kırmızı"), Text.Get("Sarı"), Text.Get("Yeşil"), Text.Get("Mavi"), Text.Get("Beyaz"), Text.Get("Siyah") };
            string[] sizeNames = { Text.Get("İnce"), Text.Get("Normal"), Text.Get("Kalın"), Text.Get("Çok kalın") };
            string group = Guid.NewGuid().ToString();
            Stack row = Ui.Row(2);
            tools = new RadioButton[titles.Length];
            for (int i = 0; i < titles.Length; i++)
            {
                ShotTool tool = (ShotTool)i;
                RadioButton r = tools[i] = new RadioButton { Style = Theme.Style("Segment"), GroupName = group, Width = 42, Height = 34, Content = Sign(tool) };
                Ui.Tip(r, titles[i] + " (" + (i + 1) + ")");
                r.Click += delegate { Choose(tool); };
                row.Children.Add(r);
            }

            looks = Ui.Row(1);
            for (int i = 0; i < ShotMark.Colors.Length; i++)
            {
                Rgba color = ShotMark.Colors[i];
                Border dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Theme.Brush(ColorWell.ToColor(color)), BorderBrush = Theme.Brush(0x47FFFFFF), BorderThickness = new Thickness(1) };
                Tile t = new Tile(dot, colorNames[i], 9, () => model.Color = color);
                colors.Add(t);
                looks.Children.Add(t);
            }
            looks.Children.Add(Ui.Margin(Ui.VerticalLine(20), 8, 0, 8, 0));
            for (int i = 0; i < ShotMark.Sizes.Length; i++)
            {
                double size = ShotMark.Sizes[i], side = 4 + 4 * i;
                Border dot = new Border { Width = 20, Height = 18, Child = Ui.Centered(new Ellipse { Width = side, Height = side, Fill = Theme.Text }) };
                Tile t = new Tile(dot, sizeNames[i], 7, () => model.Size = size);
                sizes.Add(t);
                looks.Children.Add(t);
            }
            kinds = new Segments(Titles.Names<MaskKind>(Titles.Of), 0) { Width = 236, Height = 30 };
            System.Windows.Automation.AutomationProperties.SetName(kinds, Text.Get("Nasıl gizlensin"));
            kinds.Changed += i => model.Hiding = (MaskKind)i;
            crop = Ui.Row(8, Ui.Margin(cropSize, 4, 0, 8, 0), Ui.Button(Text.Get("Vazgeç"), model.CancelCrop), Ui.Button(Text.Get("Uygula"), model.ApplyCrop, "AccentButton"));
            delete = Ui.IconButton(Glyph.Delete, Text.Get("Sil") + " (Delete)", model.RemoveSelected);

            row.Children.Add(Ui.Margin(Ui.VerticalLine(24), 8, 0, 8, 0));
            foreach (FrameworkElement e in new FrameworkElement[] { looks, kinds, crop }) row.Children.Add(Ui.Middle(e));
            row.Children.Add(Ui.Margin(Ui.Middle(delete), 6, 0, 0, 0));
            Child = Ui.Panel(row, 14, 6);
            HorizontalAlignment = HorizontalAlignment.Center;
            model.Changed += Update;
            stage.WritingChanged += Update;
            Update();
        }

        // For the automatic tests
        public Tile ColorTile(int index) { return colors[index]; }
        public Tile SizeTile(int index) { return sizes[index]; }

        /// <summary>A tool that is chosen again ends what is being done with it.</summary>
        public void Choose(ShotTool tool)
        {
            stage.EndWriting();
            model.Tool = tool;
            Update();
        }

        void Update()
        {
            for (int i = 0; i < tools.Length; i++) tools[i].IsChecked = (int)model.Tool == i;
            bool isHiding = model.Selected != null ? model.Selected.Kind == MarkKind.Hide : model.Tool == ShotTool.Hide;
            Ui.Show(crop, model.IsCropping);
            Ui.Show(kinds, !model.IsCropping && isHiding);
            Ui.Show(looks, !model.IsCropping && !isHiding);
            delete.Visibility = model.IsCropping ? Visibility.Collapsed : model.Selected != null ? Visibility.Visible : Visibility.Hidden;
            cropSize.Text = model.Cropping.Width + " × " + model.Cropping.Height;
            if (kinds.Selected != (int)model.Hiding) kinds.Selected = (int)model.Hiding;
            // While a text is typed the letters keep the focus.
            for (int i = 0; i < colors.Count; i++)
            {
                colors[i].IsChosen = Json.Same(model.Color, ShotMark.Colors[i]);
                colors[i].Focusable = !stage.IsWriting;
            }
            for (int i = 0; i < sizes.Count; i++)
            {
                sizes[i].IsChosen = Math.Abs(model.Size - ShotMark.Sizes[i]) < 0.01;
                sizes[i].Focusable = !stage.IsWriting;
            }
        }

        // ------------------------------------------------------------------ Signs

        /// <summary>Drawn, because not every Windows has fitting ones in its fonts.</summary>
        static UIElement Sign(ShotTool tool)
        {
            string line = tool == ShotTool.Arrow ? "M3.5,14.5 L14,4 M7,4 L14,4 L14,11"
                : tool == ShotTool.Frame ? "M5,3.5 L13,3.5 A2.5,2.5 0 0 1 15.5,6 L15.5,12 A2.5,2.5 0 0 1 13,14.5 L5,14.5 A2.5,2.5 0 0 1 2.5,12 L2.5,6 A2.5,2.5 0 0 1 5,3.5 Z"
                : tool == ShotTool.Text ? "M3.5,6 L3.5,3.5 L14.5,3.5 L14.5,6 M9,3.5 L9,14.5 M6.8,14.5 L11.2,14.5"
                : tool == ShotTool.Crop ? "M5,1.5 L5,13 L16.5,13 M1.5,5 L13,5 L13,16.5" : null;
            Grid all = new Grid { Width = 18, Height = 18 };
            if (line != null)
            {
                Path p = new Path { Data = Geometry.Parse(line), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                Follow(p, Shape.StrokeProperty);
                all.Children.Add(p);
                return all;
            }
            // Squares, as one knows them from what is hidden
            for (int faint = 0; faint < 2; faint++)
            {
                GeometryGroup g = new GeometryGroup();
                for (int i = 0; i < 9; i++)
                    if (i % 2 == faint) g.Children.Add(new RectangleGeometry(new Rect(2 + i % 3 * 5, 2 + i / 3 * 5, 4.2, 4.2), 0.8, 0.8));
                Path p = new Path { Data = g, Opacity = faint == 1 ? 0.4 : 1 };
                Follow(p, Shape.FillProperty);
                all.Children.Add(p);
            }
            return all;
        }

        /// <summary>In the colour that the letters of the button would have</summary>
        static void Follow(Shape shape, DependencyProperty property)
        {
            shape.SetBinding(property, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
        }
    }
}
