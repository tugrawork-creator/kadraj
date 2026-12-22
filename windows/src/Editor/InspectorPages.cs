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
    /// <summary>What lies behind the recording, and how the recording lies on it.</summary>
    sealed partial class BackgroundPage : InspectorPage
    {
        static readonly uint[] ReadyColors = { 0x1E1E2E, 0x0B1220, 0x121212, 0xF4F4F6, 0x2F6BFF, 0x7A4DFF, 0x10A37F, 0xF29A1F };

        readonly Glimpse own;

        public BackgroundPage(EditorModel model, Glimpse own) : base(model)
        {
            this.own = own;
            Func<BackgroundKind, Func<bool>> isKind = k => () => Chosen.Kind == k;
            Add(
                Styles(),
                Section(Text.Get("Arka Plan"),
                    Kinds(),
                    ShownWhile(isKind(BackgroundKind.Gradient), Gradients()),
                    ShownWhile(isKind(BackgroundKind.Solid), Colors()),
                    ShownWhile(isKind(BackgroundKind.Image), Photo()),
                    ShownWhile(isKind(BackgroundKind.Video), Ui.Column(14, Small(Text.Get("Boşlukları görüntünün kendisi doldurur: büyütülmüş, bulanık ve biraz koyu.")),
                        Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 10, 60, 1, Whole, p => p.Style.Background.VideoBlur ?? BackgroundStyle.UsualVideoBlur, (p, v) => p.Style.Background.VideoBlur = v == BackgroundStyle.UsualVideoBlur ? (double?)null : v, BackgroundStyle.UsualVideoBlur))),
                    ShownWhile(isKind(BackgroundKind.None), Small(Text.Get("Kaydın çevresi siyah kalır."))),
                    ShownWhile(() => Chosen.Kind != BackgroundKind.None, Slider(Text.Get("Film dokusu"), Text.Get("Film dokusu"), 0, 1, 0.01, Percent,
                        p => p.Style.Background.Grain ?? 0, (p, v) => p.Style.Background.Grain = v > 0.004 ? v : (double?)null, 0))),
                Section(Text.Get("Videonun Biçimi"), Aspects(), Crop()),
                Section(Text.Get("Kenar ve Gölge"),
                    Slider(Text.Get("Kenar boşluğu"), Text.Get("Kenar boşluğu"), 0, 0.3, 0.005, Percent, p => p.Style.Padding, (p, v) => p.Style.Padding = v, 0.08),
                    Slider(Text.Get("Köşe yuvarlaklığı"), Text.Get("Köşe yuvarlaklığı"), 0, 60, 1, Format.Pixels, p => p.Style.CornerRadius, (p, v) => p.Style.CornerRadius = v, 16),
                    Slider(Text.Get("Gölge"), Text.Get("Gölge opaklığı"), 0, 1, 0.01, Percent, p => p.Style.ShadowOpacity, (p, v) => p.Style.ShadowOpacity = v, 0.5),
                    Slider(Text.Get("Gölge yumuşaklığı"), Text.Get("Gölge yumuşaklığı"), 0, 100, 1, Whole, p => p.Style.ShadowRadius, (p, v) => p.Style.ShadowRadius = v, 40)));
        }

        BackgroundStyle Chosen { get { return Project.Style.Background; } }

        /// <summary>What can lie behind the recording: each shows it with the recording in front.</summary>
        UIElement Kinds()
        {
            UniformGrid grid = Tile.Table(5, true);
            List<KindPicture> pictures = new List<KindPicture>();
            SmallPhoto photo = new SmallPhoto(delegate { pictures.ForEach(p => p.InvalidateVisual()); });
            foreach (BackgroundKind each in Titles.All<BackgroundKind>())
            {
                BackgroundKind kind = each;
                KindPicture picture = new KindPicture(kind, own, photo);
                pictures.Add(picture);
                Tile tile = new Tile(Edged(picture, kind), Titles.Of(kind), 9, () => Change(Text.Get("Arka plan türü"), p => p.Style.Background.Kind = kind, false), Titles.Of(kind));
                OnUpdate(delegate
                {
                    tile.IsChosen = Chosen.Kind == kind;
                    picture.Show(Chosen);
                });
                grid.Children.Add(tile);
            }
            OnUpdate(delegate { photo.Open(Chosen.ImagePath); });
            return grid;
        }

        /// <summary>A plain colour can be as dark as the panel or as light: a line shows where it ends.</summary>
        static UIElement Edged(KindPicture picture, BackgroundKind kind)
        {
            if (kind != BackgroundKind.Solid && kind != BackgroundKind.None) return picture;
            Grid all = new Grid();
            all.Children.Add(picture);
            all.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) }, Border.BorderBrushProperty, Theme.FillStrong));
            return all;
        }

        // ------------------------------------------------------------------ Gradients

        UIElement Gradients()
        {
            GradientCategory[] all = Titles.All<GradientCategory>();
            Segments categories = new Segments(Titles.Names<GradientCategory>(Backgrounds.Title), 0);
            AutomationProperties.SetName(categories, Text.Get("Gradyan koleksiyonu"));
            UniformGrid grid = Tile.Table(6, false);
            Dictionary<GradientPreset, Tile> tiles = new Dictionary<GradientPreset, Tile>();
            foreach (GradientPreset each in Backgrounds.All)
            {
                GradientPreset preset = each;
                Border picture = Swatch();
                Tile tile = tiles[preset] = new Tile(picture, preset.Name, 9, () => Change(Text.Get("Arka plan gradyanı"), p =>
                {
                    p.Style.Background.GradientIndex = preset.Index;
                    p.Style.Background.Kind = BackgroundKind.Gradient;
                }, false));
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
            TextBlock name = Ui.Text("", 13, null, Theme.Text2);
            int shown = -1;
            OnUpdate(delegate
            {
                GradientPreset current = Backgrounds.At(Chosen.GradientIndex);
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) t.Value.IsChosen = t.Key == current;
                name.Text = current.Name;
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
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(9), Height = 32 }, Border.BackgroundProperty, Theme.Fill);
        }

        // ------------------------------------------------------------------ Plain colours

        /// <summary>The ready ones, and in the room that they leave the one of the user.</summary>
        UIElement Colors()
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
                Tile tile = new Tile(picture, ColorWell.Code(color), 9, () => Change(Text.Get("Arka plan rengi"), p => p.Style.Background.Solid = color, false));
                OnUpdate(delegate { tile.IsChosen = AreClose(Chosen.Solid, color); });
                grid.Children.Add(tile);
            }
            string title = Text.Get("Kendi rengin");
            TextBlock name = Ui.Text(title, 14);
            Marking marking = Ui.Margin(new Marking(9 + Tile.Rim - 1.25), -Tile.Rim, -Tile.Rim, -Tile.Rim, -Tile.Rim);
            Grid well = new Grid();
            well.Children.Add(Well(title, Text.Get("Arka plan rengi"), false, p => p.Style.Background.Solid, (p, c) => p.Style.Background.Solid = c));
            well.Children.Add(marking);
            OnUpdate(delegate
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

        UIElement Photo()
        {
            ImageBrush brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            Border preview = Theme.Paint(new Border { Height = 120, CornerRadius = new CornerRadius(12), Child = new Border { CornerRadius = new CornerRadius(12), Background = brush } }, Border.BackgroundProperty, Theme.Fill);
            TextBlock name = Theme.Paint(Ui.Text("", 13), TextBlock.ForegroundProperty, Theme.Text2), note = Small("");
            Stack chosen = Ui.Column(8, preview, name);
            Button choose = Wide(Text.Get("Görsel Seç…"), null, ChoosePhoto), remove = Wide(Text.Get("Kaldır"), null, () => Change(Text.Get("Arka plan görseli"), p => p.Style.Background.ImagePath = null, false));
            Stack blur = Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 0, 60, 1, Whole, p => p.Style.Background.ImageBlur, (p, v) => p.Style.Background.ImageBlur = v, 0);

            string shownPath = null;
            long shownStamp = -1;
            OnUpdate(async delegate
            {
                string path = Chosen.ImagePath;
                bool isChosen = !string.IsNullOrEmpty(path), exists = isChosen && File.Exists(path);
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
                BitmapSource s = await Task.Run(() => Pictures.Open(path, 640));
                if (path != shownPath || stamp != shownStamp) return;
                brush.ImageSource = s;
                Ui.Show(preview, s != null);
                if (s == null) Say(note, Text.Get("Bu görsel açılamadı. Yerine varsayılan gradyan kullanılır."), true);
            });
            return Ui.Column(12, chosen, Ui.Row(8, Ui.Stretch(choose), remove), note, blur);
        }

        static void Say(TextBlock note, string text, bool isWarning)
        {
            note.Text = text ?? "";
            Theme.Paint(note, TextBlock.ForegroundProperty, isWarning ? Theme.Orange : Theme.Text2);
            Ui.Show(note, text != null);
        }

        void ChoosePhoto()
        {
            OpenFileDialog d = new OpenFileDialog
            {
                Title = Text.Get("Arka Plan Görseli Seç"),
                Filter = Text.Get("Görseller") + "|*.png;*.jpg;*.jpeg;*.jfif;*.heic;*.heif;*.webp;*.bmp;*.tif;*.tiff|" + Text.Get("Tüm dosyalar") + "|*.*"
            };
            string current = Chosen.ImagePath;
            d.InitialDirectory = !string.IsNullOrEmpty(current) && File.Exists(current) ? System.IO.Path.GetDirectoryName(current) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (d.ShowDialog(Window.GetWindow(this)) != true) return;
            string path = d.FileName;
            Change(Text.Get("Arka plan görseli"), p =>
            {
                p.Style.Background.ImagePath = path;
                p.Style.Background.Kind = BackgroundKind.Image;
            }, false);
        }

        // ------------------------------------------------------------------ Shape of the video

        UIElement Aspects()
        {
            UniformGrid grid = Tile.Table(3, true);
            foreach (AspectRatio each in Titles.All<AspectRatio>())
            {
                AspectRatio aspect = each;
                Rectangle sign = Theme.Paint(new Rectangle { RadiusX = 2.5, RadiusY = 2.5, StrokeThickness = 1.5 }, Shape.StrokeProperty, Theme.Text);
                if (aspect == AspectRatio.Auto) sign.StrokeDashArray = new DoubleCollection(new[] { 1.8, 1.4 });
                Border back = Theme.Paint(new Border { Height = 44, CornerRadius = new CornerRadius(9), Child = Ui.Centered(sign) }, Border.BackgroundProperty, Theme.Fill);
                Tile tile = new Tile(back, aspect == AspectRatio.Auto ? Text.Get("Kaydın kendi en boy oranı") : Titles.Of(aspect), 9, () => Model.SetAspect(aspect), Titles.Of(aspect));
                OnUpdate(delegate
                {
                    tile.IsChosen = Project.Style.Aspect == aspect;
                    double ratio = Maths.Sane(Scene.Ratio(aspect) ?? own.Ratio, 0.25, 4, 1);
                    sign.Width = ratio >= 1 ? 22 : 22 * ratio;
                    sign.Height = ratio >= 1 ? 22 / ratio : 22;
                });
                grid.Children.Add(tile);
            }
            return grid;
        }

        UIElement Crop()
        {
            TextBlock size = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2);
            Button edit = Wide("", Glyph.Crop, delegate { Model.IsCropping = true; }), remove = Wide(Text.Get("Kaldır"), null, Model.RemoveCrop);
            Button fit = Wide(Text.Get("Biçime Göre Kırp"), Glyph.FullScreen, Model.CropToCanvas);
            Ui.Explain(fit, Text.Get("Görüntüyü seçtiğin biçime göre ortasından kırpar; yanlarda boşluk kalmaz"));
            Ui.Explain(remove, Text.Get("Görüntünün tamamı yeniden görünür"));
            OnUpdate(delegate
            {
                bool isCropped = Project.Crop != null;
                Area a = Scene.CropOf(Project);
                size.Text = isCropped ? Maths.Round(a.Width * Project.Screen.PixelWidth) + " × " + Maths.Round(a.Height * Project.Screen.PixelHeight) : Text.Get("Tamamı");
                Ui.SetContent(edit, isCropped ? Text.Get("Kırpmayı Düzenle") : Text.Get("Görüntüyü Kırp"), isCropped ? null : Glyph.Crop);
                edit.IsEnabled = !Model.IsCropping;
                Ui.Show(remove, isCropped && !Model.IsCropping);
                Ui.Show(fit, !Model.IsCropping && Model.CanCropToCanvas);
            });
            return Ui.Column(8, Ui.Row(8, Caption(Text.Get("Görünen bölüm")), Ui.Spacer(), size), Ui.Row(8, Ui.Stretch(edit), remove), fit);
        }
    }

    /// <summary>One kind of background in small, with the recording on it.</summary>
    sealed class KindPicture : SmallPicture
    {
        readonly BackgroundKind kind;
        readonly SmallPhoto photo;
        BackgroundStyle background;
        string shown;

        public KindPicture(BackgroundKind kind, Glimpse own, SmallPhoto photo) : base(own, 34)
        {
            this.kind = kind;
            this.photo = photo;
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
            Brush own = kind == BackgroundKind.Image ? photo.Brush : null;
            if (kind == BackgroundKind.Image && own == null) Miniature.Landscape(d, all);
            else d.DrawRectangle(Miniature.Behind(background, kind, own, Own), null, all);
            Rect room = all;
            room.Inflate(-9, -8);
            Miniature.Screen(d, Miniature.Within(room, Own.Ratio), 2, Own.Picture);
        }
    }

    // ---------------------------------------------------------------------------------------------- Cursor and keys

    sealed class CursorPage : InspectorPage
    {
        public CursorPage(EditorModel model) : base(model)
        {
            Func<bool> isVisible = () => Project.CursorStyle.Visible;
            Add(
                ShownWhile(() => Model.Events.Cursor.Count == 0, Hint(Text.Get("Bu kayıtta imleç hareketi verisi yok; imleç ve tıklama efektleri görünmeyebilir."), Glyph.Mouse, true)),
                Section(Text.Get("İmleç"),
                    Switch(Text.Get("İmleci göster"), Text.Get("İmleci göster"), p => p.CursorStyle.Visible, (p, v) => p.CursorStyle.Visible = v),
                    ShownWhile(isVisible, Ui.Column(14,
                        Slider(Text.Get("Boyut"), Text.Get("İmleç boyutu"), 0.5, 4, 0.05, Format.Factor, p => p.CursorStyle.Size, (p, v) => p.CursorStyle.Size = v, 1.6),
                        Slider(Text.Get("Hareket yumuşatma"), Text.Get("İmleç yumuşatma"), 0, 1, 0.01, Percent, p => p.CursorStyle.Smoothing, (p, v) => p.CursorStyle.Smoothing = v, 0.6, Text.Get("Doğal"), Text.Get("Yumuşak")),
                        Switch(Text.Get("Hareketsizken gizle"), Text.Get("İmleci boştayken gizle"), p => p.CursorStyle.HideWhenIdle, (p, v) => p.CursorStyle.HideWhenIdle = v, Text.Get("İmleç bir süre kıpırdamazsa yavaşça kaybolur")),
                        ShownWhile(() => Project.CursorStyle.HideWhenIdle,
                            Slider(Text.Get("Kaç saniye sonra gizlensin"), Text.Get("İmleç gizleme gecikmesi"), 0.5, 5, 0.1, OneDigit, p => p.CursorStyle.IdleDelay, (p, v) => p.CursorStyle.IdleDelay = v, 2))))),
                Section(Text.Get("Tıklamalar"),
                    Switch(Text.Get("Tıklama efektleri"), Text.Get("Tıklama efektleri"), p => p.CursorStyle.ShowClicks, (p, v) => p.CursorStyle.ShowClicks = v, Text.Get("Her tıklamada halka şeklinde bir dalga gösterir")),
                    ShownWhile(() => Project.CursorStyle.ShowClicks, Colour(Text.Get("Efekt rengi"), Text.Get("Tıklama efekti rengi"), true, p => p.CursorStyle.ClickColor, (p, c) => p.CursorStyle.ClickColor = c)),
                    ShownWhile(() => !isVisible(), Small(Text.Get("İmleç gizliyken tıklama efektleri de görünmez.")))),
                Section(Text.Get("Klavye Kısayolları"),
                    ShownWhile(() => !HasKeys, Small(Text.Get("Bu kayıtta kısayol yok. Kaydetmek için kayıt penceresinde “Klavye kısayollarını kaydet” seçeneğini aç; yazdığın metinler hiçbir zaman kaydedilmez."))),
                    ShownWhile(() => HasKeys, Ui.Column(14,
                        Switch(Text.Get("Basılan kısayolları göster"), Text.Get("Klavye kısayollarını göster"), p => p.KeyStyle.Visible, (p, v) => p.KeyStyle.Visible = v, Text.Get("Ctrl+C gibi kısayollar, basıldıkları anda videonun altında belirir")),
                        ShownWhile(() => Project.KeyStyle.Visible, Slider(Text.Get("Boyut"), Text.Get("Kısayol boyutu"), 0.5, 2, 0.05, Format.Factor, p => p.KeyStyle.Size, (p, v) => p.KeyStyle.Size = v, 1))))));
        }

        bool HasKeys { get { return Model.Events.Keys.Count > 0; } }
    }

    // ---------------------------------------------------------------------------------------------- Zoom

    sealed class ZoomPage : InspectorPage
    {
        public ZoomPage(EditorModel model, Thumbnails thumbnails) : base(model)
        {
            Func<bool> has = () => Selected != null, isFixed = () => has() && Selected.Focus.Manual, isAny = () => Project.Zooms.Count > 0;
            // What a camera has seen and a game have no pointer that a zoom could follow, and no clicks to make zooms of.
            Func<bool> hasPointer = () => Project.Screen.HasPointer;
            FocusPad pad = new FocusPad(model, thumbnails);
            OnUpdate(pad.Update);
            Segments modes = new Segments(new[] { Text.Get("İmleci takip et"), Text.Get("Sabit nokta") }, 0);
            AutomationProperties.SetName(modes, Text.Get("Büyütülen yer"));
            modes.Changed += SetMode;
            OnUpdate(delegate { modes.Selected = isFixed() ? 1 : 0; });
            Button add = Adds(Text.Get("Zoom Ekle"), Glyph.ZoomIn, Theme.Zoom, () => model.AddZoom(model.Time));
            Ui.Explain(add, Text.Get("Videoda durduğun yere 2 saniyelik zoom ekler (Z)"));

            Add(
                ShownWhile(() => !has(), Section(Text.Get("Zoom"),
                    Lead(() => Text.Get(isAny() ? "Değiştirmek istediğin zoom'a zaman çizelgesinde tıkla ya da yenisini ekle." : "Önemli bir yeri büyüt, izleyen tam oraya baksın.")),
                    UsableWhile(() => !model.IsCropping, add))),
                ShownWhile(has, Section(() => Text.Get("Seçili Zoom"), Theme.Zoom, Word,
                    Slider(Text.Get("Büyütme"), EditorModel.SmallestScale, EditorModel.LargestScale, 0.05, Format.Factor, () => Of(z => z.Scale), v => ChangeZoom(Text.Get("Büyütme"), z => z.Scale = v), Project.ZoomSettings.DefaultScale),
                    ShownWhile(hasPointer, Ui.Column(8, Caption(Text.Get("Büyütülen yer")), modes)),
                    ShownWhile(isFixed, Ui.Column(14,
                        Ui.Column(8, pad, Small(Text.Get("Yeri buradan ya da videonun üstüne tıklayarak seç."))),
                        Slider(Text.Get("Yatay yeri"), 0, 1, 0.005, Percent, () => Of(z => z.Focus.X), v => ChangeZoom(Text.Get("Büyütülen yer"), z => z.Focus = ZoomFocus.At(v, z.Focus.Y)), 0.5),
                        Slider(Text.Get("Dikey yeri"), 0, 1, 0.005, Percent, () => Of(z => z.Focus.Y), v => ChangeZoom(Text.Get("Büyütülen yer"), z => z.Focus = ZoomFocus.At(z.Focus.X, v)), 0.5))),
                    Times(() => Of(z => z.Start), () => Of(z => z.End)),
                    Wide(Text.Get("Zoom'u Sil"), Glyph.Delete, delegate { if (has()) model.DeleteZoom(Selected.Id); }, true))),
                ShownWhile(hasPointer, Section(Text.Get("Otomatik Zoom"),
                    Small(Text.Get(model.Events.Clicks.Count == 0 ? "Bu kayıtta tıklama yok; büyütülecek yer bulunamayabilir."
                        : "Kadraj tıkladığın yerlere zoom koyar. Kendi eklediklerin ve değiştirdiklerin olduğu gibi kalır.")),
                    UsableWhile(() => !model.IsCropping, Wide(Text.Get("Tıkladığın Yerleri Büyüt"), Glyph.Wand, model.RenewAutoZooms)))),
                Section(Text.Get("Bütün Zoom'lar"),
                    Slider(Text.Get("Geçiş süresi"), Text.Get("Zoom geçiş süresi"), 0.2, 2, 0.05, TwoDigits, p => p.ZoomSettings.TransitionDuration, (p, v) => p.ZoomSettings.TransitionDuration = v, 0.8),
                    Slider(Text.Get("Yeni zoom'larda büyütme"), Text.Get("Yeni zoom'larda büyütme"), EditorModel.SmallestScale, EditorModel.LargestScale, 0.05, Format.Factor, p => p.ZoomSettings.DefaultScale, (p, v) => p.ZoomSettings.DefaultScale = v, 2),
                    ShownWhile(isAny, Wide(Text.Get("Tüm Zoom'ları Kaldır"), Glyph.Delete, AskToRemoveAll, true))));
        }

        Zoom Selected { get { return Model.SelectedZoom; } }

        /// <summary>What the bar in the timeline says.</summary>
        string Word()
        {
            Zoom z = Selected;
            if (z == null) return "";
            return z.Focus.Manual ? Text.Get("Sabit") : z.IsAuto ? Text.Get("Otomatik") : Format.Factor(Math.Round(z.Scale, 1));
        }

        T Of<T>(Func<Zoom, T> value)
        {
            Zoom z = Selected;
            return z == null ? default(T) : value(z);
        }

        void ChangeZoom(string action, Action<Zoom> change)
        {
            Zoom zoom = Selected;
            if (zoom == null) return;
            Change(action, p =>
            {
                Zoom z = p.Zooms.Find(other => other.Id == zoom.Id);
                if (z != null) change(z);
            });
        }

        void SetMode(int mode)
        {
            Zoom zoom = Selected;
            if (zoom == null || zoom.Focus.Manual == (mode == 1)) return;
            ZoomFocus focus = mode == 1 ? Model.CursorAt(zoom) : new ZoomFocus();
            ChangeZoom(Text.Get("Büyütülen yer"), z => z.Focus = focus);
        }

        void AskToRemoveAll()
        {
            int answer = Dialog.Ask(Window.GetWindow(this), Text.Get("Tüm zoom'lar kaldırılsın mı?"), Text.Format("%lld zoom kaldırılacak. Bu işlemi Geri Al (Ctrl+Z) ile geri alabilirsin.", Project.Zooms.Count),
                new[] { Text.Get("Tümünü Kaldır"), Text.Get("Vazgeç") }, 1, 0);
            if (answer == 0) Model.RemoveAllZooms();
        }
    }

    // ---------------------------------------------------------------------------------------------- Masks

    /// <summary>Areas that nobody shall be able to read.</summary>
    sealed class MaskPage : InspectorPage
    {
        public MaskPage(EditorModel model, Glimpse own) : base(model)
        {
            Func<bool> has = () => Selected != null, isCover = () => Of(m => m.Kind) == MaskKind.Cover;
            Button add = Adds(Text.Get("Maske Ekle"), Glyph.Hide, Theme.Mask, () => model.AddMask(model.Time));
            Ui.Explain(add, Text.Get("Videoda durduğun yere maske ekler (M)"));
            Add(
                ShownWhile(() => !has(), Section(Text.Get("Maske"),
                    Lead(() => Text.Get(Project.Masks.Count > 0 ? "Değiştirmek istediğin maskeye zaman çizelgesinde tıkla ya da yenisini ekle."
                        : "Görünmesini istemediğin yeri kapat: parola, e-posta ya da bildirim.")),
                    UsableWhile(() => !model.IsCropping, add),
                    Small(Text.Get("Sonra videonun üstünde sürükleyip yerine koyarsın. Altında kalan, dışa aktardığın videoya girmez; kaydın kendisi değişmez.")))),
                ShownWhile(has, Section(() => Text.Get("Seçili Maske"), Theme.Mask, () => Titles.Of(Of(m => m.Kind)),
                    Kinds(own),
                    ShownWhile(() => !isCover(), Slider(Text.Get("Yoğunluk"), 0, 1, 0.01, Percent, () => Of(m => m.Strength), v => ChangeMask(m => m.Strength = v), 0.5)),
                    ShownWhile(() => !isCover(), Small(Text.Get("Parola gibi gizli bilgiler için “Düz” en güvenlisidir: altındakinden iz kalmaz."))),
                    Times(() => Of(m => m.Start), () => Of(m => m.End)),
                    Ui.Column(8,
                        UsableWhile(() => has() && (Selected.Start > 0.001 || Selected.End < Project.Duration - 0.001), Wide(Text.Get("Tüm Videoya Uygula"), Glyph.Film, () => ChangeMask(m =>
                        {
                            m.Start = 0;
                            m.End = Project.Duration;
                        }, false))),
                        Wide(Text.Get("Maskeyi Sil"), Glyph.Delete, delegate { if (has()) model.DeleteMask(Selected.Id); }, true)))));
        }

        Mask Selected { get { return Model.SelectedMask; } }

        UIElement Kinds(Glimpse own)
        {
            UniformGrid grid = Tile.Table(3, true);
            foreach (MaskKind each in Titles.All<MaskKind>())
            {
                MaskKind kind = each;
                Tile tile = new Tile(new MaskPicture(kind, own), Titles.Of(kind), 9, () => ChangeMask(m => m.Kind = kind, false), Titles.Of(kind));
                OnUpdate(delegate { tile.IsChosen = Selected != null && Selected.Kind == kind; });
                grid.Children.Add(tile);
            }
            return grid;
        }

        T Of<T>(Func<Mask, T> value)
        {
            Mask m = Selected;
            return m == null ? default(T) : value(m);
        }

        void ChangeMask(Action<Mask> change, bool together = true)
        {
            Mask mask = Selected;
            if (mask == null) return;
            Change(Text.Get("Maskeyi Düzenle"), p =>
            {
                Mask m = p.Masks.Find(other => other.Id == mask.Id);
                if (m != null) change(m);
            }, together);
        }
    }

    /// <summary>What a kind of mask makes of the recording, in the middle of it.</summary>
    sealed class MaskPicture : SmallPicture
    {
        readonly MaskKind kind;

        public MaskPicture(MaskKind kind, Glimpse own) : base(own, 48)
        {
            this.kind = kind;
        }

        protected override void Draw(DrawingContext d, Rect all)
        {
            Miniature.Screen(d, all, 0, Own.Picture);
            Rect part = all;
            part.Inflate(-all.Width * 0.17, -all.Height * 0.19);
            if (kind == MaskKind.Cover || Own.Coarse == null)
            {
                d.DrawRectangle(Theme.Brush(Own.Coarse == null ? Colors.Gray : Own.Average), null, part);
                return;
            }
            DrawingGroup hidden = new DrawingGroup { ClipGeometry = new RectangleGeometry(part) };
            RenderOptions.SetBitmapScalingMode(hidden, kind == MaskKind.Pixelate ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            hidden.Children.Add(new GeometryDrawing(Own.Coarse, null, new RectangleGeometry(all)));
            d.DrawDrawing(hidden);
        }
    }

    // ---------------------------------------------------------------------------------------------- Clip

    sealed class ClipPage : InspectorPage
    {
        static readonly double[] Speeds = { 0.5, 1, 1.5, 2, 3, 4 };

        public ClipPage(EditorModel model) : base(model)
        {
            Func<bool> has = () => Selected != null;
            Segments speeds = new Segments(Array.ConvertAll(Speeds, s => Format.Factor(s)), -1);
            AutomationProperties.SetName(speeds, Text.Get("Hız"));
            speeds.Changed += i => SetSpeed(Speeds[i]);
            OnUpdate(delegate { speeds.Selected = Array.FindIndex(Speeds, s => Math.Abs(s - Of(c => c.Speed)) < 0.001); });
            Button delete = Wide(Text.Get("Klibi Sil"), Glyph.Delete, delegate { if (has()) model.DeleteClip(Selected.Id); }, true);
            OnUpdate(delegate
            {
                delete.IsEnabled = Project.Clips.Count > 1;
                Ui.Explain(delete, Text.Get(delete.IsEnabled ? "Klibi zaman çizelgesinden kaldırır" : "Son kalan klip silinemez"));
            });
            Add(
                ShownWhile(() => !has(), Section(Text.Get("Klip"),
                    Lead(() => Text.Get(Project.Clips.Count > 1 ? "Değiştirmek istediğin klibe zaman çizelgesinde tıkla." : "Videoyu parçalara böl: fazlalıkları sil, sıkıcı yerleri hızlandır.")),
                    Split(),
                    Ui.Column(6,
                        Info(Text.Get("Videonun süresi"), () => Format.Timecode(model.Duration)),
                        ShownWhile(() => Math.Abs(model.Duration - Project.Duration) > 0.05, Info(Text.Get("Kaydın tamamı"), () => Format.Timecode(Project.Duration)))))),
                ShownWhile(has, Section(() => Text.Get("Seçili Klip"), null, () => Project.Clips.Count > 1 ? Project.Clips.IndexOf(Selected) + 1 + " / " + Project.Clips.Count : null,
                    Ui.Column(8, Caption(Text.Get("Hız")), speeds),
                    Slider(Text.Get("Özel hız"), EditorModel.SlowestSpeed, EditorModel.FastestSpeed, 0.05, Format.Factor, () => has() ? Selected.Speed : 1, SetSpeed, 1, Format.Factor(EditorModel.SlowestSpeed), Format.Factor(EditorModel.FastestSpeed), true),
                    Ui.Column(6,
                        Info(Text.Get("Videodaki süresi"), () => TwoDigits(Of(c => c.OutputDuration))),
                        ShownWhile(() => has() && Selected.Speed != 1, Info(Text.Get("Kayıttaki süresi"), () => TwoDigits(Of(c => c.SourceDuration))))),
                    Ui.Column(8, Split(), delete))),
                Idle(),
                Marked());
        }

        Button Split()
        {
            Button b = Wide(Text.Get("Buradan Böl"), Glyph.Cut, Model.Split);
            Ui.Explain(b, Text.Get("Klibi videoda durduğun yerden ikiye böler (S)"));
            Action update = delegate { b.IsEnabled = Model.CanSplit; };
            OnUpdate(update);
            // Where the video stands is nothing that changes the project.
            Model.Moved += delegate { if (b.IsVisible) update(); };
            b.IsVisibleChanged += delegate { if (b.IsVisible) update(); };
            return b;
        }

        /// <summary>The moments that were marked while recording: going from one to the next, and keeping only what is around them.</summary>
        Stack Marked()
        {
            TextBlock found = Ui.Text("", 14), left = Value("");
            Button previous = Wide(Text.Get("Önceki"), Glyph.Previous, delegate { Model.SeekToMark(-1); }), next = Wide(Text.Get("Sonraki"), Glyph.Next, delegate { Model.SeekToMark(1); });
            Button keep = Wide(Text.Get("Yalnızca Çevrelerini Tut"), null, Model.KeepAroundMarks);
            Ui.Explain(keep, Text.Get("Her işaretin öncesini ve sonrasını tutar, gerisini videodan çıkarır; kaydın kendisi değişmez"));
            Action show = delegate
            {
                int all = Model.Events.Moments.Count, inVideo = Model.Marks.Count;
                found.Text = inVideo == all ? Text.Format("%lld işaret", all) : Text.Format("%lld işaret, %lld tanesi videoda", all, inVideo);
                left.Text = Format.Clock(Model.DurationAroundMarks);
                previous.IsEnabled = next.IsEnabled = inVideo > 0;
                keep.IsEnabled = Model.CanKeepAroundMarks;
            };
            OnUpdate(show);
            // The keys stay together on one line.
            string keys = HotKeys.MarkName.Replace("+", "\u2060+\u2060");
            return ShownWhile(() => Model.Events.Moments.Count > 0, Section(Text.Get("İşaretler"),
                Small(Model.Events.Reactions.Count == 0
                    ? Text.Format("Kaydederken %@ ile işaretlediğin anlar. Zaman çizelgesinde bayrakla dururlar; Page Up ve Page Down tuşlarıyla aralarında gezersin.", keys)
                    : Text.Get("Sesinin yükseldiği an. Zaman çizelgesinde bayrakla durur; Page Up ve Page Down tuşlarıyla oraya gidersin.")),
                Ui.Column(8, found, Ui.Row(8, Ui.Stretch(previous), Ui.Stretch(next))),
                Slider(Text.Get("İşaretten öncesi"), 0, 60, 1, OneDigit, () => Model.BeforeMark, delegate(double seconds)
                {
                    Model.BeforeMark = seconds;
                    show();
                }, 20),
                Slider(Text.Get("İşaretten sonrası"), 0, 60, 1, OneDigit, () => Model.AfterMark, delegate(double seconds)
                {
                    Model.AfterMark = seconds;
                    show();
                }, 10),
                Info(Text.Get("Kalacak süre"), left),
                keep));
        }

        Stack Idle()
        {
            const double speed = EditorModel.FastestSpeed;
            // In what a camera has seen and in films the pauses of the voice are looked for, see IdleRules.
            bool isVoice = Project.Screen.IsAlone, isFilm = Project.Screen.IsFilm;
            TextBlock found = Value("");
            Button faster = Wide(Text.Format("%@ Hızlandır", Format.Factor(speed)), Glyph.Lightning, delegate { Model.SpeedUpIdle(speed); }), cut = Wide(Text.Get("Kes"), Glyph.Cut, Model.CutIdle);
            Ui.Explain(faster, Text.Get(isVoice ? "Sessiz bölümleri ayrı kliplere ayırıp hızlandırır" : "Hareketsiz bölümleri ayrı kliplere ayırıp hızlandırır"));
            Ui.Explain(cut, Text.Get(isVoice ? "Sessiz bölümleri videodan çıkarır; kaydın kendisi değişmez" : "Hareketsiz bölümleri videodan çıkarır; kaydın kendisi değişmez"));
            Action show = delegate
            {
                List<IdlePart> parts = Model.IdleInVideo();
                double seconds = 0;
                foreach (IdlePart p in parts) seconds += p.Length;
                found.Text = Model.Idle.Parts == null ? Text.Get("Aranıyor…") : parts.Count == 0 ? Text.Get("Yok") : Text.Format("%lld bölüm", parts.Count) + " · " + OneDigit(seconds);
                cut.IsEnabled = parts.Count > 0;
                faster.IsEnabled = Model.IdleInVideo(speed).Count > 0;
            };
            OnUpdate(delegate
            {
                // Nobody has to wait for it who does not come here.
                if (IsVisible) Model.Idle.Look(Project, Model.ShortestPause);
                show();
            });
            Model.Idle.Changed += show;
            return Section(Text.Get(isVoice ? "Sessiz Bölümler" : "Hareketsiz Bölümler"),
                Small(Text.Get(isFilm ? "Kimsenin konuşmadığı yerler, yalnızca videonun sesinden bulunur. Her birinin başında ve sonunda kısa bir pay kalır."
                    : isVoice ? "Sustuğun yerler, yalnızca mikrofonun sesinden bulunur. Her birinin başında ve sonunda kısa bir pay kalır."
                    : "Farenin durduğu, hiçbir şeyin tıklanmadığı, ses olmayan ve ekranın değişmediği, 2 saniyeden uzun bölümler.")),
                ShownWhile(() => isVoice && !Project.HasMicAudio, Small(Text.Get(isFilm ? "Bu videoda ses yok; sessiz yerler ancak sesten bulunabilir."
                    : "Bu kayıtta mikrofon sesi yok; sessiz yerler ancak sesten bulunabilir."))),
                ShownWhile(() => isVoice && Project.HasMicAudio, Slider(Text.Get("En kısa susma"), IdleRules.TightestPause, IdleRules.CalmestPause, 0.1, OneDigit,
                    () => Model.ShortestPause, delegate(double seconds)
                    {
                        Model.ShortestPause = seconds;
                        Model.Idle.Look(Project, seconds);
                    }, IdleRules.StandardPause)),
                Info(Text.Get("Bulunan"), found),
                Ui.Row(8, Ui.Stretch(faster), cut));
        }

        Clip Selected { get { return Model.SelectedClip; } }

        T Of<T>(Func<Clip, T> value)
        {
            Clip c = Selected;
            return c == null ? default(T) : value(c);
        }

        void SetSpeed(double speed)
        {
            if (Selected != null) Model.SetSpeed(Selected.Id, speed);
        }
    }

    // ---------------------------------------------------------------------------------------------- Sound

    sealed class SoundPage : InspectorPage
    {
        public SoundPage(EditorModel model) : base(model)
        {
            if (Project.Screen.IsFilm)
            {
                // One sound, which counts as that of the microphone.
                Add(Section(Text.Get("Videonun Sesi"),
                    ShownWhile(() => !Project.HasMicAudio, Small(Text.Get("Bu videoda Kadraj'ın açabildiği bir ses yok."))),
                    ShownWhile(() => Project.HasMicAudio, One(Text.Get("Ses düzeyi"), Text.Get("Sesi kapat"), p => p.Audio.MicVolume, (p, v) => p.Audio.MicVolume = v, p => p.Audio.MicMuted, (p, v) => p.Audio.MicMuted = v))));
                return;
            }
            Add(
                Section(Text.Get("Bilgisayar Sesi"),
                    ShownWhile(() => !Project.Screen.HasSystemAudio, Small(Text.Get("Bu kayıtta bilgisayar sesi yok."))),
                    ShownWhile(() => Project.Screen.HasSystemAudio, One(Text.Get("Bilgisayar sesi düzeyi"), Text.Get("Bilgisayar sesini kapat"), p => p.Audio.SystemVolume, (p, v) => p.Audio.SystemVolume = v,
                        p => p.Audio.SystemMuted, (p, v) => p.Audio.SystemMuted = v))),
                Section(Text.Get("Mikrofon"),
                    ShownWhile(() => !Project.HasMicAudio, Small(Text.Get("Bu kayıtta mikrofon sesi yok."))),
                    ShownWhile(() => Project.HasMicAudio, One(Text.Get("Mikrofon düzeyi"), Text.Get("Mikrofonu kapat"), p => p.Audio.MicVolume, (p, v) => p.Audio.MicVolume = v, p => p.Audio.MicMuted, (p, v) => p.Audio.MicMuted = v))));
        }

        /// <summary>One sound: how loud it is, and whether it is heard at all.</summary>
        Stack One(string volume, string mute, Func<Project, double> get, Action<Project, double> set, Func<Project, bool> isMuted, Action<Project, bool> setMuted)
        {
            return Ui.Column(14,
                UsableWhile(() => !isMuted(Project), Slider(Text.Get("Ses düzeyi"), volume, 0, AudioSettings.Loudest, 0.01, Percent, get, set, 1, Percent(0), Percent(AudioSettings.Loudest))),
                ShownWhile(() => get(Project) > 1.004 && !isMuted(Project), Small(Text.Get("Kaydedildiğinden daha yüksek çalar. Çok açarsan ses bozulabilir."))),
                Switch(Text.Get("Sessize al"), mute, isMuted, setMuted));
        }
    }
}
