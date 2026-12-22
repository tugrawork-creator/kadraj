using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;
using Microsoft.Win32;

namespace Kadraj.Shots
{
    /// <summary>What the screenshot lies on: nothing, itself, a colour, a picture of the user, or one of the gradients the videos have as well.</summary>
    sealed class ShotBackground : ScrollViewer
    {
        static readonly uint[] ReadyColors = { 0x1E1E2E, 0x0B1220, 0x121212, 0xF4F4F6, 0x2F6BFF, 0x7A4DFF, 0x10A37F, 0xF29A1F };

        readonly ShotModel model;
        readonly List<Action> updates = new List<Action>();
        /// <summary>The picture in small, and so small that nothing can be told from it any more: enlarged it is blurred by itself.</summary>
        readonly ImageBrush small = new ImageBrush { Stretch = Stretch.Fill }, blurred = new ImageBrush { Stretch = Stretch.UniformToFill };
        Shot smallOf;
        bool isRenewing;
        /// <summary>What the controls show</summary>
        ShotEdit shown;

        public ShotBackground(ShotModel model)
        {
            this.model = model;
            smallOf = model.Shot;
            small.ImageSource = ShotStore.Small(smallOf, 160, 160);
            blurred.ImageSource = ShotStore.Small(smallOf, 7, 7);
            Style = (Style)Theme.Styles[typeof(ScrollViewer)];
            Focusable = false;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Func<bool> has = () => model.Edit.HasBackground;
            Func<BackgroundKind, Func<bool>> isKind = k => () => model.Edit.HasBackground && Chosen.Kind == k;
            Stack all = Ui.Column(14, Ui.Heading(Text.Get("Arka Plan"), Glyph.Picture), Kinds(), ShownWhile(isKind(BackgroundKind.Solid), Colors()),
                ShownWhile(isKind(BackgroundKind.Image), Photo()),
                ShownWhile(isKind(BackgroundKind.Video), Slider(Text.Get("Bulanıklık"), 10, 60, 1, v => v.ToString("0"), s => s.Background.VideoBlur ?? BackgroundStyle.UsualVideoBlur, (s, v) => s.Background.VideoBlur = v, BackgroundStyle.UsualVideoBlur)),
                Gradients(),
                ShownWhile(has, Ui.Column(14,
                    Slider(Text.Get("Kenar boşluğu"), 0, 0.3, 0.005, Text.Percent, s => s.Padding, (s, v) => s.Padding = v, 0.08),
                    Slider(Text.Get("Köşe yuvarlaklığı"), 0, 60, 1, v => v.ToString("0"), s => s.CornerRadius, (s, v) => s.CornerRadius = v, 16),
                    Slider(Text.Get("Gölge"), 0, 1, 0.01, Text.Percent, s => s.ShadowOpacity, (s, v) => s.ShadowOpacity = v, 0.5),
                    Aspects())));
            all.Margin = new Thickness(16, 14, 16, 18);
            Content = all;
            model.Changed += Update;
            Update();
        }

        BackgroundStyle Chosen { get { return model.Edit.Style.Background; } }

        void Update()
        {
            if (smallOf != model.Shot && !isRenewing) Renew();
            // Not with every step of a mark that is moved.
            if (shown != null && shown.HasBackground == model.Edit.HasBackground && (shown == model.Edit || Json.Same(shown.Style, model.Edit.Style))) return;
            shown = model.Edit;
            foreach (Action a in updates) a();
        }

        /// <summary>The picture is from another moment now. The small ones follow when nobody is looking for it any more.</summary>
        async void Renew()
        {
            isRenewing = true;
            while (smallOf != model.Shot && IsLoaded)
            {
                await Task.Delay(250);
                if (model.IsDragging) continue;
                Shot shot = model.Shot;
                BitmapSource[] next = await Task.Run(() => new[] { ShotStore.Small(shot, 160, 160), ShotStore.Small(shot, 7, 7) });
                small.ImageSource = next[0];
                blurred.ImageSource = next[1];
                smallOf = shot;
            }
            isRenewing = false;
        }

        T ShownWhile<T>(Func<bool> isWanted, T element) where T : UIElement
        {
            updates.Add(delegate { Ui.Show(element, isWanted()); });
            return element;
        }

        void Choose(Action<BackgroundStyle> change)
        {
            model.Update(e =>
            {
                e.HasBackground = true;
                change(e.Style.Background);
            });
        }

        // ------------------------------------------------------------------ What it is

        /// <summary>The screenshot itself in small, on what one would get.</summary>
        UIElement Kinds()
        {
            UniformGrid grid = new UniformGrid { Columns = 4, Margin = new Thickness(-3, 0, -3, 0) };
            grid.Children.Add(Kind(Text.Get("Yok"), Theme.Fill, null, () => !model.Edit.HasBackground, () => model.Update(e => e.HasBackground = false)));
            grid.Children.Add(Kind(Titles.Of(BackgroundKind.Video), blurred, null, () => model.Edit.HasBackground && Chosen.Kind == BackgroundKind.Video, () => Choose(b => b.Kind = BackgroundKind.Video)));
            Border color = null;
            grid.Children.Add(Kind(Text.Get("Renk"), null, b => color = b, () => model.Edit.HasBackground && Chosen.Kind == BackgroundKind.Solid, () => Choose(b => b.Kind = BackgroundKind.Solid)));
            updates.Add(delegate { color.Background = Theme.Brush(ColorWell.ToColor(Chosen.Solid)); });
            Border photo = null;
            grid.Children.Add(Kind(Text.Get("Görsel"), Theme.Fill, b => photo = b, () => model.Edit.HasBackground && Chosen.Kind == BackgroundKind.Image, ChooseOrAsk));
            string last = null;
            updates.Add(async delegate
            {
                string path = Chosen.ImagePath;
                if (path == last) return;
                last = path;
                BitmapSource s = string.IsNullOrEmpty(path) ? null : await Task.Run(() => Pictures.Open(path, 160));
                if (path == last) photo.Background = s == null ? Theme.Fill : new ImageBrush(s) { Stretch = Stretch.UniformToFill };
            });
            return grid;
        }

        Tile Kind(string title, Brush behind, Action<Border> keep, Func<bool> isChosen, Action choose)
        {
            Border back = new Border { Height = 46, CornerRadius = new CornerRadius(8), Background = behind, BorderBrush = Theme.Brush(0x29FFFFFF), BorderThickness = new Thickness(0.5) };
            if (behind is ImageBrush) RenderOptions.SetBitmapScalingMode(back, BitmapScalingMode.Linear);
            if (keep != null) keep(back);
            double k = Math.Min(36.0 / model.Shot.Width, 26.0 / model.Shot.Height);
            Border front = new Border { Width = Math.Max(3, model.Shot.Width * k), Height = Math.Max(3, model.Shot.Height * k), CornerRadius = new CornerRadius(2.5), Background = small };
            RenderOptions.SetBitmapScalingMode(front, BitmapScalingMode.HighQuality);
            back.Child = Ui.Centered(front);
            TextBlock name = Ui.Text(title, 11.5, null, Theme.Text2);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            Tile t = new Tile(Ui.Column(5, back, name), title, 8, choose);
            t.ToolTip = null;
            updates.Add(delegate { t.IsChosen = isChosen(); });
            return t;
        }

        // ------------------------------------------------------------------ Gradients

        UIElement Gradients()
        {
            GradientCategory[] all = Titles.All<GradientCategory>();
            Segments categories = new Segments(Titles.Names<GradientCategory>(Backgrounds.Title), 0);
            System.Windows.Automation.AutomationProperties.SetName(categories, Text.Get("Gradyan koleksiyonu"));
            UniformGrid grid = new UniformGrid { Columns = 5, Margin = new Thickness(-3, 0, -3, 0) };
            Dictionary<GradientPreset, Tile> tiles = new Dictionary<GradientPreset, Tile>();
            foreach (GradientPreset each in Backgrounds.All)
            {
                GradientPreset preset = each;
                Border picture = new Border { CornerRadius = new CornerRadius(8), Height = 36, BorderBrush = Theme.Brush(0x29FFFFFF), BorderThickness = new Thickness(0.5), Background = Theme.Fill };
                Tile tile = tiles[preset] = new Tile(picture, preset.Name, 8, () => Choose(b =>
                {
                    b.GradientIndex = preset.Index;
                    b.Kind = BackgroundKind.Gradient;
                }));
                Swatches.WhenReady(delegate
                {
                    BitmapSource s = Swatches.At(preset.Index);
                    if (s != null) picture.Background = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
                });
                grid.Children.Add(tile);
            }
            Action showCategory = delegate
            {
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) Ui.Show(t.Value, t.Key.Category == all[categories.Selected]);
            };
            categories.Changed += delegate { showCategory(); };
            int last = -1;
            updates.Add(delegate
            {
                GradientPreset current = Backgrounds.At(Chosen.GradientIndex);
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) t.Value.IsChosen = t.Key == current && model.Edit.HasBackground && Chosen.Kind == BackgroundKind.Gradient;
                // Undo can bring back one of another collection: follow it. Otherwise one may look around.
                if (last == current.Index) return;
                last = current.Index;
                categories.Selected = Array.IndexOf(all, current.Category);
                showCategory();
            });
            return Ui.Column(9, categories, grid);
        }

        // ------------------------------------------------------------------ A colour, a picture

        UIElement Colors()
        {
            ColorWell well = new ColorWell(Text.Get("Arka plan rengi"), false);
            well.Changed += c => Choose(b => b.Solid = c);
            well.DragBegan += model.BeginDrag;
            well.DragEnded += model.EndDrag;
            updates.Add(delegate { well.Color = Chosen.Solid; });
            Stack row = Ui.Row(1, Ui.Margin(Ui.Middle(well), 0, 0, 5, 0));
            foreach (uint each in ReadyColors)
            {
                Rgba color = Rgba.Hex(each);
                Border dot = new Border { Width = 19, Height = 19, CornerRadius = new CornerRadius(9.5), Background = Theme.Brush(ColorWell.ToColor(color)), BorderBrush = Theme.Brush(0x38FFFFFF), BorderThickness = new Thickness(0.75) };
                Tile tile = new Tile(dot, Text.Get("Hazır renk"), 9.5, () => Choose(b => b.Solid = color));
                updates.Add(delegate { tile.IsChosen = Json.Same(Chosen.Solid, color); });
                row.Children.Add(tile);
            }
            return row;
        }

        UIElement Photo()
        {
            Button choose = Ui.Button(Text.Get("Görsel Seç…"), AskForPhoto, "Button", Glyph.Picture);
            choose.HorizontalAlignment = HorizontalAlignment.Stretch;
            TextBlock note = Ui.Note("");
            updates.Add(delegate
            {
                string path = Chosen.ImagePath;
                bool isLost = !string.IsNullOrEmpty(path) && !File.Exists(path);
                note.Text = isLost ? Text.Get("Görsel dosyası bulunamadı. Yerine varsayılan gradyan kullanılır.") : string.IsNullOrEmpty(path) ? "" : System.IO.Path.GetFileName(path);
                note.Foreground = isLost ? Theme.Orange : Theme.Text2;
                Ui.Show(note, note.Text.Length > 0);
            });
            return Ui.Column(9, choose, note, Slider(Text.Get("Bulanıklık"), 0, 60, 1, v => v.ToString("0"), s => s.Background.ImageBlur, (s, v) => s.Background.ImageBlur = v, 0));
        }

        /// <summary>The last picture is still there; otherwise the user looks for one.</summary>
        void ChooseOrAsk()
        {
            if (!string.IsNullOrEmpty(Chosen.ImagePath) && File.Exists(Chosen.ImagePath)) Choose(b => b.Kind = BackgroundKind.Image);
            else AskForPhoto();
        }

        void AskForPhoto()
        {
            OpenFileDialog d = new OpenFileDialog
            {
                Title = Text.Get("Arka Plan Görseli Seç"),
                Filter = Text.Get("Görseller") + "|*.png;*.jpg;*.jpeg;*.jfif;*.heic;*.heif;*.webp;*.bmp;*.tif;*.tiff|" + Text.Get("Tüm dosyalar") + "|*.*"
            };
            string current = Chosen.ImagePath;
            d.InitialDirectory = !string.IsNullOrEmpty(current) && File.Exists(current) ? System.IO.Path.GetDirectoryName(current) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (KadrajWindow.IsTest || d.ShowDialog(Window.GetWindow(this)) != true) return;
            Show(d.FileName);
        }

        public void Show(string photo)
        {
            Choose(b =>
            {
                b.ImagePath = photo;
                b.Kind = BackgroundKind.Image;
            });
        }

        // ------------------------------------------------------------------ Shape

        UIElement Slider(string title, double low, double high, double step, Func<double, string> format, Func<StyleSettings, double> get, Action<StyleSettings, double> set, double standard)
        {
            ValueSlider slider = new ValueSlider(low, high, step) { Standard = standard };
            System.Windows.Automation.AutomationProperties.SetName(slider, title);
            TextBlock value = Ui.Text("", 12, null, Theme.Text2);
            slider.Changed += v => model.Update(e => set(e.Style, v));
            slider.DragBegan += model.BeginDrag;
            slider.DragEnded += model.EndDrag;
            updates.Add(delegate
            {
                slider.Value = get(model.Edit.Style);
                value.Text = format(get(model.Edit.Style));
            });
            return Ui.Column(4, Ui.Row(8, Ui.Stretch(Ui.Text(title, 12.5)), value), slider);
        }

        UIElement Aspects()
        {
            AspectRatio[] all = Titles.All<AspectRatio>();
            Segments shapes = new Segments(Array.ConvertAll(all, a => a == AspectRatio.Auto ? Text.Get("Oto") : Titles.Of(a)), 0);
            System.Windows.Automation.AutomationProperties.SetName(shapes, Text.Get("En-boy oranı"));
            shapes.Changed += i => model.Update(e => e.Style.Aspect = all[i]);
            updates.Add(delegate
            {
                int index = Array.IndexOf(all, model.Edit.Style.Aspect);
                if (shapes.Selected != index) shapes.Selected = index;
            });
            return Ui.Column(6, Ui.Text(Text.Get("En-boy oranı"), 12.5), shapes);
        }
    }
}
