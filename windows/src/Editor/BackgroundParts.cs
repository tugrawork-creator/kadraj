using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;
using Microsoft.Win32;

namespace Kadraj.Editor
{
    /// <summary>
    /// Choosing what lies behind a video, or behind a screenshot. Both have the same gradients, colours, pictures and shapes,
    /// and choose them in the same way; only the page around them is another one.
    /// </summary>
    sealed class BackgroundParts
    {
        static readonly uint[] ReadyColors = { 0x1E1E2E, 0x0B1220, 0x121212, 0xF4F4F6, 0x2F6BFF, 0x7A4DFF, 0x10A37F, 0xF29A1F };

        readonly PanelPage page;
        readonly Glimpse own;
        readonly Func<StyleSettings> style;
        readonly Action<string, Action<StyleSettings>, bool> change;
        readonly List<KindPicture> kinds = new List<KindPicture>();
        readonly SmallPhoto photo;

        /// <param name="own">What lies in front</param>
        /// <param name="style">How it is now</param>
        /// <param name="change">What the step is called, what it does, and whether it goes on with the last one of the same name</param>
        public BackgroundParts(PanelPage page, Glimpse own, Func<StyleSettings> style, Action<string, Action<StyleSettings>, bool> change)
        {
            this.page = page;
            this.own = own;
            this.style = style;
            this.change = change;
            photo = new SmallPhoto(delegate { kinds.ForEach(p => p.InvalidateVisual()); });
            page.OnUpdate(delegate { photo.Open(Chosen.ImagePath); });
        }

        BackgroundStyle Chosen { get { return style().Background; } }

        UIElement Slider(string title, string action, double low, double high, double step, Func<double, string> format, Func<StyleSettings, double> get, Action<StyleSettings, double> set, double standard)
        {
            return page.Slider(title, low, high, step, format, () => get(style()), v => change(action, s => set(s, v), true), standard);
        }

        // ------------------------------------------------------------------ Kinds

        /// <summary>One kind, with that in front of it which will lie there.</summary>
        /// <param name="isAlone">There is nothing behind it, and it fills its picture.</param>
        public Tile Kind(BackgroundKind kind, string title, Func<bool> isChosen, Action choose, bool isAlone = false)
        {
            KindPicture picture = new KindPicture(kind, own, photo, isAlone);
            kinds.Add(picture);
            Tile tile = new Tile(Edged(picture, isAlone || kind == BackgroundKind.Solid || kind == BackgroundKind.None), title, SmallPicture.Round, choose, title);
            page.OnUpdate(delegate
            {
                tile.IsChosen = isChosen();
                picture.Show(Chosen);
            });
            return tile;
        }

        /// <summary>Something plain can be as dark as the panel or as light: a line shows where it ends.</summary>
        static UIElement Edged(UIElement picture, bool isPlain)
        {
            if (!isPlain) return picture;
            Grid all = new Grid();
            all.Children.Add(picture);
            all.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(SmallPicture.Round), BorderThickness = new Thickness(1) }, Border.BorderBrushProperty, Theme.FillStrong));
            return all;
        }

        /// <summary>How much of itself can be recognised behind it.</summary>
        public UIElement OwnBlur()
        {
            return Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 10, 60, 1, PanelPage.Whole, s => s.Background.VideoBlur ?? BackgroundStyle.UsualVideoBlur,
                (s, v) => s.Background.VideoBlur = v == BackgroundStyle.UsualVideoBlur ? (double?)null : v, BackgroundStyle.UsualVideoBlur);
        }

        /// <summary>How it lies there: the room around it, its corners, its shadow.</summary>
        public UIElement Edges()
        {
            return Ui.Column(14,
                Slider(Text.Get("Kenar boşluğu"), Text.Get("Kenar boşluğu"), 0, 0.3, 0.005, PanelPage.Percent, s => s.Padding, (s, v) => s.Padding = v, 0.08),
                Slider(Text.Get("Köşe yuvarlaklığı"), Text.Get("Köşe yuvarlaklığı"), 0, 60, 1, Format.Pixels, s => s.CornerRadius, (s, v) => s.CornerRadius = v, 16),
                Slider(Text.Get("Gölge"), Text.Get("Gölge opaklığı"), 0, 1, 0.01, PanelPage.Percent, s => s.ShadowOpacity, (s, v) => s.ShadowOpacity = v, 0.5));
        }

        // ------------------------------------------------------------------ Gradients

        /// <summary>Plain ones, many of them in a row.</summary>
        public UIElement Collection(Func<bool> isUsed)
        {
            return Gradients(6, isUsed, delegate(GradientPreset preset)
            {
                Border picture = Swatch();
                Swatches.WhenReady(delegate
                {
                    BitmapSource s = Swatches.At(preset.Index);
                    if (s != null) picture.Background = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
                });
                return picture;
            });
        }

        /// <summary>Fewer and larger ones, on which one sees what lies in front.</summary>
        public UIElement Gallery(Func<bool> isUsed)
        {
            return Gradients(4, isUsed, preset => new GradientPicture(preset, own));
        }

        /// <param name="isUsed">One of them lies behind it now.</param>
        UIElement Gradients(int columns, Func<bool> isUsed, Func<GradientPreset, UIElement> pictureOf)
        {
            GradientCategory[] all = Titles.All<GradientCategory>();
            Segments categories = new Segments(Titles.Names<GradientCategory>(Backgrounds.Title), 0);
            AutomationProperties.SetName(categories, Text.Get("Gradyan koleksiyonu"));
            UniformGrid grid = Tile.Table(columns, false);
            Dictionary<GradientPreset, Tile> tiles = new Dictionary<GradientPreset, Tile>();
            foreach (GradientPreset each in Backgrounds.All)
            {
                GradientPreset preset = each;
                Tile tile = tiles[preset] = new Tile(pictureOf(preset), preset.Name, SmallPicture.Round, () => change(Text.Get("Arka plan gradyanı"), s =>
                {
                    s.Background.GradientIndex = preset.Index;
                    s.Background.Kind = BackgroundKind.Gradient;
                }, false));
                grid.Children.Add(tile);
            }
            Action showCategory = delegate
            {
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) Ui.Show(t.Value, t.Key.Category == all[categories.Selected]);
            };
            categories.Changed += delegate { showCategory(); };
            TextBlock name = Ui.Text("", 13, null, Theme.Text2);
            int shown = -1;
            page.OnUpdate(delegate
            {
                GradientPreset current = Backgrounds.At(Chosen.GradientIndex);
                bool isOne = isUsed();
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) t.Value.IsChosen = isOne && t.Key == current;
                name.Text = current.Name;
                Ui.Show(name, isOne);
                // Undo can bring back one of another collection: follow it. Otherwise one may look around.
                if (shown == current.Index) return;
                shown = current.Index;
                categories.Selected = Array.IndexOf(all, current.Category);
                showCategory();
            });
            return Ui.Column(12, categories, Ui.Column(8, grid, name));
        }

        /// <summary>One of many: gradients and colours have the same size.</summary>
        static Border Swatch()
        {
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(SmallPicture.Round), Height = 32 }, Border.BackgroundProperty, Theme.Fill);
        }

        // ------------------------------------------------------------------ Plain colours

        /// <summary>The ready ones, and in the room that they leave the one of the user.</summary>
        public UIElement Colors()
        {
            const int columns = 6;
            UniformGrid grid = Tile.Table(columns, false);
            foreach (uint each in ReadyColors)
            {
                Rgba color = Rgba.Hex(each);
                Border picture = Swatch();
                picture.Background = Theme.Brush(ColorWell.ToColor(color));
                picture.BorderThickness = new Thickness(1);
                Theme.Paint(picture, Border.BorderBrushProperty, Theme.FillStrong);
                Tile tile = new Tile(picture, ColorWell.Code(color), SmallPicture.Round, () => change(Text.Get("Arka plan rengi"), s => s.Background.Solid = color, false));
                page.OnUpdate(delegate { tile.IsChosen = AreClose(Chosen.Solid, color); });
                grid.Children.Add(tile);
            }
            string title = Text.Get("Kendi rengin");
            TextBlock name = Ui.Text(title, 14);
            Marking marking = Ui.Margin(new Marking(SmallPicture.Round + Tile.Rim - 1.25), -Tile.Rim, -Tile.Rim, -Tile.Rim, -Tile.Rim);
            Grid well = new Grid();
            well.Children.Add(page.Well(title, false, () => Chosen.Solid, c => change(Text.Get("Arka plan rengi"), s => s.Background.Solid = c, true)));
            well.Children.Add(marking);
            page.OnUpdate(delegate
            {
                bool isOwn = !Array.Exists(ReadyColors, c => AreClose(Chosen.Solid, Rgba.Hex(c)));
                marking.Color = isOwn ? Theme.Accent : null;
                name.FontWeight = isOwn ? FontWeights.Bold : FontWeights.Medium;
                Theme.Paint(name, TextBlock.ForegroundProperty, isOwn ? Theme.Text : Theme.Text2);
            });
            Stack mine = Ui.Row(12, name, Ui.Middle(well));
            mine.Height = 32;
            mine.VerticalAlignment = VerticalAlignment.Bottom;
            mine.HorizontalAlignment = HorizontalAlignment.Right;
            Grid all = new Grid();
            all.Children.Add(grid);
            all.Children.Add(mine);
            return all;
        }

        static bool AreClose(Rgba a, Rgba b)
        {
            return Math.Abs(a.R - b.R) < 0.004 && Math.Abs(a.G - b.G) < 0.004 && Math.Abs(a.B - b.B) < 0.004;
        }

        // ------------------------------------------------------------------ The user's own picture

        /// <summary>There is one, and it is still where it was.</summary>
        public bool HasPhoto { get { return !string.IsNullOrEmpty(Chosen.ImagePath) && File.Exists(Chosen.ImagePath); } }

        public UIElement Photo()
        {
            ImageBrush brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            Border preview = Theme.Paint(new Border { Height = 120, CornerRadius = new CornerRadius(12), Child = new Border { CornerRadius = new CornerRadius(12), Background = brush } }, Border.BackgroundProperty, Theme.Fill);
            TextBlock name = Theme.Paint(Ui.Text("", 13), TextBlock.ForegroundProperty, Theme.Text2), note = PanelPage.Small("");
            Stack chosen = Ui.Column(8, preview, name);
            Button choose = PanelPage.Wide(Text.Get("Görsel Seç…"), null, ChoosePhoto), remove = PanelPage.Wide(Text.Get("Kaldır"), null, () => change(Text.Get("Arka plan görseli"), s => s.Background.ImagePath = null, false));
            UIElement blur = Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 0, 60, 1, PanelPage.Whole, s => s.Background.ImageBlur, (s, v) => s.Background.ImageBlur = v, 0);

            string shownPath = null;
            long shownStamp = -1;
            page.OnUpdate(async delegate
            {
                string path = Chosen.ImagePath;
                bool isChosen = !string.IsNullOrEmpty(path), exists = HasPhoto;
                Ui.Show(remove, isChosen);
                Ui.Show(chosen, isChosen);
                name.Text = isChosen ? System.IO.Path.GetFileName(path) : "";
                name.ToolTip = path;
                if (!exists) Say(note, isChosen ? Text.Get("Görsel dosyası bulunamadı. Yerine varsayılan gradyan kullanılır.") : Text.Get("PNG, JPEG ya da HEIC olabilir. Sen seçene kadar bir gradyan görünür."), isChosen);
                Ui.Show(blur, exists);
                long stamp = Pictures.Stamp(path);
                if (path == shownPath && stamp == shownStamp) return;
                shownPath = path;
                shownStamp = stamp;
                brush.ImageSource = null;
                Ui.Show(preview, exists);
                if (!exists) return;
                Say(note, null, false);
                BitmapSource b = await Task.Run(() => Pictures.Open(path, 640));
                if (path != shownPath || stamp != shownStamp) return;
                brush.ImageSource = b;
                Ui.Show(preview, b != null);
                if (b == null) Say(note, Text.Get("Bu görsel açılamadı. Yerine varsayılan gradyan kullanılır."), true);
            });
            return Ui.Column(12, chosen, Ui.Row(8, Ui.Stretch(choose), remove), note, blur);
        }

        static void Say(TextBlock note, string text, bool isWarning)
        {
            note.Text = text ?? "";
            Theme.Paint(note, TextBlock.ForegroundProperty, isWarning ? Theme.Orange : Theme.Text2);
            Ui.Show(note, text != null);
        }

        /// <summary>The user looks for one. Without one everything stays as it is.</summary>
        public void ChoosePhoto()
        {
            if (KadrajWindow.IsTest) return;
            OpenFileDialog d = new OpenFileDialog
            {
                Title = Text.Get("Arka Plan Görseli Seç"),
                Filter = Text.Get("Görseller") + "|*.png;*.jpg;*.jpeg;*.jfif;*.heic;*.heif;*.webp;*.bmp;*.tif;*.tiff|" + Text.Get("Tüm dosyalar") + "|*.*"
            };
            d.InitialDirectory = HasPhoto ? System.IO.Path.GetDirectoryName(Chosen.ImagePath) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (d.ShowDialog(Window.GetWindow(page)) == true) Show(d.FileName);
        }

        public void Show(string path)
        {
            change(Text.Get("Arka plan görseli"), s =>
            {
                s.Background.ImagePath = path;
                s.Background.Kind = BackgroundKind.Image;
            }, false);
        }

        // ------------------------------------------------------------------ Shape

        /// <param name="auto">Tells what the first one is</param>
        public UIElement Aspects(string auto, Action<AspectRatio> choose)
        {
            UniformGrid grid = Tile.Table(3, true);
            foreach (AspectRatio each in Titles.All<AspectRatio>())
            {
                AspectRatio aspect = each;
                Rectangle sign = Theme.Paint(new Rectangle { RadiusX = 2.5, RadiusY = 2.5, StrokeThickness = 1.5 }, Shape.StrokeProperty, Theme.Text);
                if (aspect == AspectRatio.Auto) sign.StrokeDashArray = new DoubleCollection(new[] { 1.8, 1.4 });
                Border back = Theme.Paint(new Border { Height = 44, CornerRadius = new CornerRadius(SmallPicture.Round), Child = Ui.Centered(sign) }, Border.BackgroundProperty, Theme.Fill);
                Tile tile = new Tile(back, aspect == AspectRatio.Auto ? auto : Titles.Of(aspect), SmallPicture.Round, () => choose(aspect), Titles.Of(aspect));
                page.OnUpdate(delegate
                {
                    tile.IsChosen = style().Aspect == aspect;
                    double ratio = Maths.Sane(Scene.Ratio(aspect) ?? own.Ratio, 0.25, 4, 1);
                    sign.Width = ratio >= 1 ? 22 : 22 * ratio;
                    sign.Height = ratio >= 1 ? 22 / ratio : 22;
                });
                grid.Children.Add(tile);
            }
            return grid;
        }
    }

    /// <summary>One kind of background in small, with that in front of it which will lie there.</summary>
    sealed class KindPicture : SmallPicture
    {
        readonly BackgroundKind kind;
        readonly SmallPhoto photo;
        readonly bool isAlone;
        BackgroundStyle background;
        string shown;

        public KindPicture(BackgroundKind kind, Glimpse own, SmallPhoto photo, bool isAlone) : base(own, 34)
        {
            this.kind = kind;
            this.photo = photo;
            this.isAlone = isAlone;
            if (kind == BackgroundKind.Gradient) Swatches.WhenReady(InvalidateVisual);
        }

        public void Show(BackgroundStyle now)
        {
            background = now;
            string looks = kind == BackgroundKind.Gradient ? now.GradientIndex.ToString() : kind == BackgroundKind.Solid ? ColorWell.Code(now.Solid) : kind == BackgroundKind.Image ? now.ImagePath ?? "" : "";
            if (looks == shown) return;
            shown = looks;
            InvalidateVisual();
        }

        protected override void Draw(DrawingContext d, Rect all)
        {
            if (background == null) return;
            if (isAlone)
            {
                Miniature.Screen(d, all, 0, Own.Picture);
                return;
            }
            Brush own = kind == BackgroundKind.Image ? photo.Brush : null;
            if (kind == BackgroundKind.Image && own == null) Miniature.Landscape(d, all);
            else d.DrawRectangle(Miniature.Behind(background, kind, own, Own), null, all);
            Rect room = all;
            room.Inflate(-9, -8);
            Miniature.Screen(d, Miniature.Within(room, Own.Ratio), 2, Own.Picture);
        }
    }

    /// <summary>One of the gradients, with that in front of it which will lie there.</summary>
    sealed class GradientPicture : SmallPicture
    {
        readonly GradientPreset preset;

        public GradientPicture(GradientPreset preset, Glimpse own) : base(own, 42)
        {
            this.preset = preset;
            Swatches.WhenReady(InvalidateVisual);
        }

        protected override void Draw(DrawingContext d, Rect all)
        {
            BitmapSource s = Swatches.At(preset.Index);
            if (s == null) return;
            d.DrawRectangle(new ImageBrush(s) { Stretch = Stretch.UniformToFill }, null, all);
            Rect room = all;
            room.Inflate(-12, -10);
            Miniature.Screen(d, Miniature.Within(room, Own.Ratio), 2, Own.Picture);
        }
    }
}
