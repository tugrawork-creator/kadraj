using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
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

        public BackgroundPage(EditorModel model) : base(model)
        {
            Func<BackgroundKind, Func<bool>> isKind = k => () => Chosen.Kind == k;
            Add(
                Styles(),
                Card(Text.Get("Arka Plan"), Glyph.Picture,
                    Choice(Text.Get("Arka plan türü"), Titles.Names<BackgroundKind>(Titles.Of), p => (int)p.Style.Background.Kind, (p, i) => p.Style.Background.Kind = (BackgroundKind)i),
                    ShownWhile(isKind(BackgroundKind.Gradient), Gradients()),
                    ShownWhile(isKind(BackgroundKind.Solid), Colors()),
                    ShownWhile(isKind(BackgroundKind.Image), Photo()),
                    ShownWhile(isKind(BackgroundKind.Video), Ui.Column(9, Small(Text.Get("Boşlukları görüntünün kendisi doldurur: büyütülmüş, bulanık ve biraz koyu.")),
                        Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 10, 60, 1, Whole, p => p.Style.Background.VideoBlur ?? BackgroundStyle.UsualVideoBlur, (p, v) => p.Style.Background.VideoBlur = v == BackgroundStyle.UsualVideoBlur ? (double?)null : v, BackgroundStyle.UsualVideoBlur))),
                    ShownWhile(isKind(BackgroundKind.None), Small(Text.Get("Arka plan kapalı. Ekranın çevresindeki boşluklar siyah olarak işlenir."))),
                    ShownWhile(() => Chosen.Kind != BackgroundKind.None, Slider(Text.Get("Gren"), Text.Get("Arka plan greni"), 0, 1, 0.01, Percent,
                        p => p.Style.Background.Grain ?? 0, (p, v) => p.Style.Background.Grain = v > 0.004 ? v : (double?)null, 0))),
                Card(Text.Get("Yerleşim"), Glyph.FullScreen,
                    Ui.Column(6, Caption(Text.Get("En boy oranı")), Aspects()),
                    Crop(),
                    Slider(Text.Get("Kenar boşluğu"), Text.Get("Kenar boşluğu"), 0, 0.3, 0.005, Percent, p => p.Style.Padding, (p, v) => p.Style.Padding = v, 0.08),
                    Slider(Text.Get("Köşe yuvarlaklığı"), Text.Get("Köşe yuvarlaklığı"), 0, 60, 1, Format.Pixels, p => p.Style.CornerRadius, (p, v) => p.Style.CornerRadius = v, 16)),
                Card(Text.Get("Gölge"), Glyph.Copy,
                    Slider(Text.Get("Gölge opaklığı"), Text.Get("Gölge opaklığı"), 0, 1, 0.01, Percent, p => p.Style.ShadowOpacity, (p, v) => p.Style.ShadowOpacity = v, 0.5),
                    Slider(Text.Get("Gölge yumuşaklığı"), Text.Get("Gölge yumuşaklığı"), 0, 100, 1, Whole, p => p.Style.ShadowRadius, (p, v) => p.Style.ShadowRadius = v, 40)));
        }

        BackgroundStyle Chosen { get { return Project.Style.Background; } }

        // ------------------------------------------------------------------ Gradients

        UIElement Gradients()
        {
            GradientCategory[] all = Titles.All<GradientCategory>();
            Segments categories = new Segments(Titles.Names<GradientCategory>(Backgrounds.Title), 0);
            System.Windows.Automation.AutomationProperties.SetName(categories, Text.Get("Gradyan koleksiyonu"));
            UniformGrid grid = new UniformGrid { Columns = 6, Margin = new Thickness(-3, 0, -3, 0) };
            Dictionary<GradientPreset, Tile> tiles = new Dictionary<GradientPreset, Tile>();
            foreach (GradientPreset each in Backgrounds.All)
            {
                GradientPreset preset = each;
                Border picture = new Border { CornerRadius = new CornerRadius(8), Height = 34, BorderBrush = Theme.Brush(0x29FFFFFF), BorderThickness = new Thickness(0.5), Background = Theme.Fill };
                Tile tile = tiles[preset] = new Tile(picture, preset.Name, 8, () => Change(Text.Get("Arka plan gradyanı"), p =>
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
            TextBlock name = Ui.Text("", 12);
            int shown = -1;
            OnUpdate(delegate
            {
                GradientPreset current = Backgrounds.At(Chosen.GradientIndex);
                foreach (KeyValuePair<GradientPreset, Tile> t in tiles) t.Value.IsChosen = t.Key == current;
                name.Text = current.Name + " · " + Backgrounds.Title(current.Category);
                // Undo can bring back one of another collection: follow it. Otherwise one may look around.
                if (shown == current.Index) return;
                shown = current.Index;
                categories.Selected = Array.IndexOf(all, current.Category);
                showCategory();
            });
            return Ui.Column(9, categories, grid, name);
        }

        // ------------------------------------------------------------------ Plain colours

        UIElement Colors()
        {
            Stack row = Ui.Row(5);
            row.Margin = new Thickness(-3, 0, 0, 0);
            foreach (uint each in ReadyColors)
            {
                Rgba color = Rgba.Hex(each);
                Border dot = new Border { Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), Background = Theme.Brush(ColorWell.ToColor(color)), BorderBrush = Theme.Brush(0x38FFFFFF), BorderThickness = new Thickness(0.75) };
                Tile tile = new Tile(dot, Text.Get("Hazır renk"), 11, () => Change(Text.Get("Arka plan rengi"), p => p.Style.Background.Solid = color, false));
                OnUpdate(delegate { tile.IsChosen = AreClose(Chosen.Solid, color); });
                row.Children.Add(tile);
            }
            return Ui.Column(9, Colour(Text.Get("Renk"), Text.Get("Arka plan rengi"), false, p => p.Style.Background.Solid, (p, c) => p.Style.Background.Solid = c), row);
        }

        static bool AreClose(Rgba a, Rgba b)
        {
            return Math.Abs(a.R - b.R) < 0.004 && Math.Abs(a.G - b.G) < 0.004 && Math.Abs(a.B - b.B) < 0.004;
        }

        // ------------------------------------------------------------------ The user's own picture

        UIElement Photo()
        {
            ImageBrush brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            Border picture = new Border { CornerRadius = new CornerRadius(8), Background = brush };
            UIElement nothing = Ui.Centered(Ui.Column(5, Ui.Icon(Glyph.Picture, 22, Theme.Text3), Ui.Text(Text.Get("Görsel seçilmedi"), 11, null, Theme.Text3)));
            Grid preview = new Grid { Height = 110 };
            preview.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = Theme.Fill });
            preview.Children.Add(nothing);
            preview.Children.Add(picture);
            preview.Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderBrush = Theme.Line, BorderThickness = new Thickness(1) });

            Button choose = Wide(Text.Get("Görsel Seç…"), Glyph.Picture, ChoosePhoto), remove = Wide(Text.Get("Kaldır"), Glyph.Close, () => Change(Text.Get("Arka plan görseli"), p => p.Style.Background.ImagePath = null, false));
            TextBlock name = Ui.Text("", 11.5, null, Theme.Text2), note = Small("");
            Stack blur = Slider(Text.Get("Bulanıklık"), Text.Get("Arka plan bulanıklığı"), 0, 60, 1, Whole, p => p.Style.Background.ImageBlur, (p, v) => p.Style.Background.ImageBlur = v, 0);

            string shownPath = null;
            long shownStamp = -1;
            OnUpdate(async delegate
            {
                string path = Chosen.ImagePath;
                bool isChosen = !string.IsNullOrEmpty(path), exists = isChosen && File.Exists(path);
                Ui.Show(remove, isChosen);
                Ui.Show(name, isChosen);
                name.Text = isChosen ? System.IO.Path.GetFileName(path) : "";
                name.ToolTip = path;
                if (!exists) Say(note, isChosen ? Text.Get("Görsel dosyası bulunamadı. Yerine varsayılan gradyan kullanılır.") : Text.Get("PNG, JPEG veya HEIC bir görsel seçin. Görsel seçilene kadar varsayılan gradyan kullanılır."), isChosen);
                blur.IsEnabled = exists;
                long stamp = Pictures.Stamp(path);
                if (path == shownPath && stamp == shownStamp) return;
                shownPath = path;
                shownStamp = stamp;
                brush.ImageSource = null;
                Ui.Show(nothing, !exists);
                if (!exists) return;
                Say(note, null, false);
                BitmapSource s = await Task.Run(() => Pictures.Open(path, 640));
                if (path != shownPath || stamp != shownStamp) return;
                brush.ImageSource = s;
                Ui.Show(nothing, s == null);
                if (s == null) Say(note, Text.Get("Bu görsel açılamadı. Yerine varsayılan gradyan kullanılır."), true);
            });
            return Ui.Column(9, preview, Ui.Row(7, choose, remove), name, note, blur);
        }

        static void Say(TextBlock note, string text, bool isWarning)
        {
            note.Text = text ?? "";
            note.Foreground = isWarning ? Theme.Orange : Theme.Text2;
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
            UniformGrid grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3) };
            foreach (AspectRatio each in Titles.All<AspectRatio>())
            {
                AspectRatio aspect = each;
                Rectangle sign = new Rectangle { RadiusX = 2.5, RadiusY = 2.5, Stroke = Theme.Text, StrokeThickness = 1.5 };
                if (aspect == AspectRatio.Auto) sign.StrokeDashArray = new DoubleCollection(new[] { 1.8, 1.4 });
                Border box = new Border { Height = 22, Child = Ui.Centered(sign) };
                TextBlock title = Ui.Text(Titles.Of(aspect), 11.5);
                title.HorizontalAlignment = HorizontalAlignment.Center;
                Border back = new Border { Background = Theme.Fill, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 8, 4, 6), Child = Ui.Column(4, box, title) };
                Tile tile = new Tile(back, aspect == AspectRatio.Auto ? Text.Get("Kaydın kendi en boy oranı") : Titles.Of(aspect), 8, () => Model.SetAspect(aspect));
                OnUpdate(delegate
                {
                    tile.IsChosen = Project.Style.Aspect == aspect;
                    double ratio = Maths.Sane(Scene.Ratio(aspect) ?? OwnRatio, 0.25, 4, 1);
                    sign.Width = ratio >= 1 ? 21 : 21 * ratio;
                    sign.Height = ratio >= 1 ? 21 / ratio : 21;
                });
                grid.Children.Add(tile);
            }
            return grid;
        }

        double OwnRatio
        {
            get
            {
                Area crop = Scene.CropOf(Project);
                return Project.Screen.PixelWidth * crop.Width / Math.Max(1, Project.Screen.PixelHeight * crop.Height);
            }
        }

        UIElement Crop()
        {
            TextBlock size = Ui.Text("", 12.5, null, Theme.Text2);
            Button edit = Wide("", Glyph.Crop, delegate { Model.IsCropping = true; }), remove = Wide(Text.Get("Kaldır"), Glyph.Close, Model.RemoveCrop);
            Button fit = Wide(Text.Get("Tuvale Göre Kırp"), Glyph.FullScreen, Model.CropToCanvas);
            fit.ToolTip = Text.Get("Görünen bölümü tuvalin biçimine, ortasından kırpar; yanında boşluk kalmaz");
            OnUpdate(delegate
            {
                bool isCropped = Project.Crop != null;
                Area a = Scene.CropOf(Project);
                size.Text = isCropped ? Maths.Round(a.Width * Project.Screen.PixelWidth) + " × " + Maths.Round(a.Height * Project.Screen.PixelHeight) : Text.Get("Tamamı");
                Ui.SetContent(edit, isCropped ? Text.Get("Kırpmayı Düzenle") : Text.Get("Görüntüyü Kırp"), Glyph.Crop);
                edit.IsEnabled = !Model.IsCropping;
                Ui.Show(remove, isCropped && !Model.IsCropping);
                Ui.Show(fit, !Model.IsCropping && Model.CanCropToCanvas);
            });
            return Ui.Column(7, Ui.Row(8, Caption(Text.Get("Görünen bölüm")), Ui.Spacer(), size), Ui.Row(7, Ui.Stretch(edit), remove), fit);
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
                Card(Text.Get("İmleç"), Glyph.Mouse,
                    Switch(Text.Get("İmleci göster"), Text.Get("İmleci göster"), p => p.CursorStyle.Visible, (p, v) => p.CursorStyle.Visible = v),
                    ShownWhile(isVisible, Ui.Column(12,
                        Slider(Text.Get("Boyut"), Text.Get("İmleç boyutu"), 0.5, 4, 0.05, Format.Factor, p => p.CursorStyle.Size, (p, v) => p.CursorStyle.Size = v, 1.6),
                        Slider(Text.Get("Hareket yumuşatma"), Text.Get("İmleç yumuşatma"), 0, 1, 0.01, Percent, p => p.CursorStyle.Smoothing, (p, v) => p.CursorStyle.Smoothing = v, 0.6, Text.Get("Doğal"), Text.Get("Yumuşak")),
                        Switch(Text.Get("Hareketsizken gizle"), Text.Get("İmleci boştayken gizle"), p => p.CursorStyle.HideWhenIdle, (p, v) => p.CursorStyle.HideWhenIdle = v, Text.Get("İmleç bir süre kıpırdamazsa yavaşça kaybolur")),
                        ShownWhile(() => Project.CursorStyle.HideWhenIdle,
                            Slider(Text.Get("Gizleme gecikmesi"), Text.Get("İmleç gizleme gecikmesi"), 0.5, 5, 0.1, OneDigit, p => p.CursorStyle.IdleDelay, (p, v) => p.CursorStyle.IdleDelay = v, 2))))),
                Card(Text.Get("Tıklamalar"), Glyph.Record,
                    Switch(Text.Get("Tıklama efektleri"), Text.Get("Tıklama efektleri"), p => p.CursorStyle.ShowClicks, (p, v) => p.CursorStyle.ShowClicks = v, Text.Get("Her tıklamada halka şeklinde bir dalga gösterir")),
                    ShownWhile(() => Project.CursorStyle.ShowClicks, Colour(Text.Get("Efekt rengi"), Text.Get("Tıklama efekti rengi"), true, p => p.CursorStyle.ClickColor, (p, c) => p.CursorStyle.ClickColor = c)),
                    ShownWhile(() => !isVisible(), Small(Text.Get("İmleç gizliyken tıklama efektleri de görünmez.")))),
                Card(Text.Get("Klavye Kısayolları"), Glyph.Keyboard,
                    ShownWhile(() => !HasKeys, Small(Text.Get("Bu kayıtta kısayol yok. Kaydetmek için kayıt penceresinde “Klavye kısayollarını kaydet” seçeneğini aç; yazdığın metinler hiçbir zaman kaydedilmez."))),
                    ShownWhile(() => HasKeys, Ui.Column(12,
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
            Func<bool> isManual = () => Selected != null && Selected.Focus.Manual;
            // What a camera has seen and a game have no pointer that a zoom could follow, and no clicks to make zooms of.
            Func<bool> hasPointer = () => Project.Screen.HasPointer;
            FocusPad pad = new FocusPad(model, thumbnails);
            OnUpdate(pad.Update);
            TextBlock kind = Ui.Text("", 11.5, FontWeights.SemiBold);
            OnUpdate(delegate { kind.Text = Text.Get(Of(z => z.IsAuto) ? "Otomatik" : "Manuel"); });
            Segments modes = new Segments(new[] { Text.Get("İmleci takip et"), Text.Get("Sabit nokta") }, 0);
            modes.Changed += SetMode;
            OnUpdate(delegate { modes.Selected = isManual() ? 1 : 0; });

            Add(
                ShownWhile(() => Selected == null, Hint(Text.Get("Düzenlemek için zaman çizelgesinde bir zoom seç ya da zoom izinde boş bir alana tıklayarak yeni bir zoom ekle."), Glyph.Zoom)),
                ShownWhile(() => Selected != null, Card(Text.Get("Seçili Zoom"), Glyph.ZoomIn,
                    new Border { Background = Theme.Brush(0x478C5CF2), CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 2, 9, 3), HorizontalAlignment = HorizontalAlignment.Left, Child = kind },
                    Slider(Text.Get("Ölçek"), EditorModel.SmallestScale, EditorModel.LargestScale, 0.05, Format.Factor, () => Of(z => z.Scale), v => ChangeZoom(Text.Get("Zoom ölçeği"), z => z.Scale = v), Project.ZoomSettings.DefaultScale),
                    ShownWhile(hasPointer, Ui.Column(6, Caption(Text.Get("Odak")), modes)),
                    ShownWhile(isManual, Ui.Column(12,
                        pad,
                        Slider(Text.Get("Yatay konum (X)"), 0, 1, 0.005, Percent, () => Of(z => z.Focus.X), v => ChangeZoom(Text.Get("Zoom odağı"), z => z.Focus = ZoomFocus.At(v, z.Focus.Y)), 0.5),
                        Slider(Text.Get("Dikey konum (Y)"), 0, 1, 0.005, Percent, () => Of(z => z.Focus.Y), v => ChangeZoom(Text.Get("Zoom odağı"), z => z.Focus = ZoomFocus.At(z.Focus.X, v)), 0.5),
                        Small(Text.Get("Önizlemeye tıklayarak da odak noktasını seçebilirsin.")))),
                    Divider(),
                    Ui.Column(6,
                        Info(Text.Get("Başlangıç"), () => TwoDigits(Of(z => model.Map.NearestOutputTime(z.Start)))),
                        Info(Text.Get("Bitiş"), () => TwoDigits(Of(z => model.Map.NearestOutputTime(z.End)))),
                        Info(Text.Get("Süre"), () => TwoDigits(Of(z => model.Map.NearestOutputTime(z.End) - model.Map.NearestOutputTime(z.Start))))),
                    Wide(Text.Get("Zoom'u Sil"), Glyph.Delete, delegate { if (Selected != null) model.DeleteZoom(Selected.Id); }, true))),
                Card(Text.Get("Zoom Ayarları"), Glyph.Sliders,
                    Slider(Text.Get("Geçiş süresi"), Text.Get("Zoom geçiş süresi"), 0.2, 2, 0.05, TwoDigits, p => p.ZoomSettings.TransitionDuration, (p, v) => p.ZoomSettings.TransitionDuration = v, 0.8),
                    Slider(Text.Get("Varsayılan ölçek"), Text.Get("Varsayılan zoom ölçeği"), EditorModel.SmallestScale, EditorModel.LargestScale, 0.05, Format.Factor, p => p.ZoomSettings.DefaultScale, (p, v) => p.ZoomSettings.DefaultScale = v, 2),
                    Small(Text.Get("Varsayılan ölçek, yeni eklenen ve otomatik oluşturulan zoom'lara uygulanır."))),
                Card(Text.Get("Zoom'lar"), Glyph.Film,
                    Ui.Column(6,
                        Info(Text.Get("Toplam"), () => Text.Format("%lld zoom", Project.Zooms.Count)),
                        Info(Text.Get("Otomatik"), () => Project.Zooms.FindAll(z => z.IsAuto).Count.ToString()),
                        Info(Text.Get("Manuel"), () => Project.Zooms.FindAll(z => !z.IsAuto).Count.ToString())),
                    Ui.Column(7,
                        Wide(Text.Get("Oynatma kafasına zoom ekle"), Glyph.ZoomIn, () => model.AddZoom(model.Time)),
                        ShownWhile(hasPointer, Wide(Text.Get("Otomatik zoom'ları yeniden oluştur"), Glyph.Wand, model.RenewAutoZooms)),
                        UsableWhile(() => Project.Zooms.Count > 0, Wide(Text.Get("Tüm zoom'ları kaldır"), Glyph.Delete, AskToRemoveAll, true))),
                    ShownWhile(hasPointer, Small(Text.Get(model.Events.Clicks.Count == 0 ? "Bu kayıtta tıklama olmadığı için otomatik zoom oluşturulamayabilir." : "Otomatik zoom'lar tıklamalara göre oluşturulur; manuel zoom'lar korunur.")))));
        }

        Zoom Selected { get { return Model.SelectedZoom; } }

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
            ChangeZoom(Text.Get("Zoom odak modu"), z => z.Focus = focus);
        }

        void AskToRemoveAll()
        {
            int answer = Dialog.Ask(Window.GetWindow(this), Text.Get("Tüm zoom'lar kaldırılsın mı?"), Text.Format("%lld zoom kaldırılacak. Bu işlemi Geri Al (Ctrl+Z) ile geri alabilirsin.", Project.Zooms.Count),
                new[] { Text.Get("Tümünü Kaldır"), Text.Get("Vazgeç") }, 1, 0);
            if (answer == 0) Model.RemoveAllZooms();
        }
    }

    /// <summary>The whole recording in small, with the fixed point of the selected zoom and what will be seen.</summary>
    sealed class FocusPad : FrameworkElement
    {
        static readonly Brush Back = Theme.Fill, Dim = Theme.Brush(0x80000000), Shade = Theme.Brush(0x66000000);
        static readonly Pen Edge = Paint.Line(0x29FFFFFF, 1), View = Paint.Line(0xFFFFFFFF, 1.5), Ring = Paint.Line(0xFFFFFFFF, 2);

        readonly EditorModel model;
        readonly Thumbnails thumbnails;

        public FocusPad(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            this.thumbnails = thumbnails;
            thumbnails.Added += InvalidateVisual;
            Cursor = System.Windows.Input.Cursors.Cross;
            Ui.Tip(this, Text.Get("Odak noktasını taşımak için tıkla veya sürükle"));
        }

        public void Update()
        {
            InvalidateVisual();
        }

        double Aspect
        {
            get { return Maths.Sane(model.Project.Screen.PixelWidth / (double)Math.Max(1, model.Project.Screen.PixelHeight), 0.3, 4, 16.0 / 9); }
        }

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsInfinity(available.Width) ? 260 : available.Width;
            return new Size(w, Math.Min(190, w / Aspect));
        }

        Rect Picture
        {
            get
            {
                double h = Math.Min(ActualHeight, ActualWidth / Aspect), w = h * Aspect;
                return new Rect((ActualWidth - w) / 2, 0, w, h);
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            Zoom zoom = model.SelectedZoom;
            Rect all = Picture;
            if (zoom == null || all.Width < 4) return;
            RectangleGeometry shape = new RectangleGeometry(all, 7, 7);
            d.DrawGeometry(Back, null, shape);
            d.PushClip(shape);
            BitmapSource picture = thumbnails.At((zoom.Start + zoom.End) / 2);
            if (picture != null) d.DrawImage(picture, all);

            // What is cut away is never seen; what the zoom shows lies inside of the rest.
            Area crop = Scene.CropOf(model.Project);
            Rect kept = new Rect(all.Left + crop.Left * all.Width, all.Top + crop.Top * all.Height, crop.Width * all.Width, crop.Height * all.Height);
            double s = Math.Max(1, zoom.Scale), w = kept.Width / s, h = kept.Height / s;
            Point focus = new Point(all.Left + zoom.Focus.X * all.Width, all.Top + zoom.Focus.Y * all.Height);
            Rect view = new Rect(Maths.Clamp(focus.X - w / 2, kept.Left, kept.Right - w), Maths.Clamp(focus.Y - h / 2, kept.Top, kept.Bottom - h), w, h);
            GeometryGroup around = new GeometryGroup();
            around.Children.Add(new RectangleGeometry(all));
            around.Children.Add(new RectangleGeometry(view, 3, 3));
            d.DrawGeometry(Dim, null, around);
            d.DrawRoundedRectangle(null, View, view, 3, 3);
            d.DrawEllipse(Shade, null, new Point(focus.X, focus.Y + 0.5), 7.5, 7.5);
            d.DrawEllipse(Theme.Accent, Ring, focus, 5.5, 5.5);
            d.Pop();
            d.DrawGeometry(null, Edge, shape);
        }

        void Take(Point p)
        {
            Zoom zoom = model.SelectedZoom;
            Rect all = Picture;
            if (zoom == null || all.Width < 4) return;
            double x = Maths.Clamp((p.X - all.Left) / all.Width, 0, 1), y = Maths.Clamp((p.Y - all.Top) / all.Height, 0, 1);
            model.UpdateZoom(zoom.Id, z => z.Focus = ZoomFocus.At(x, y));
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!CaptureMouse()) return;
            model.BeginDrag();
            Take(e.GetPosition(this));
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            if (IsMouseCaptured) Take(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
        {
            model.EndDrag();
        }
    }

    // ---------------------------------------------------------------------------------------------- Masks

    /// <summary>Areas that nobody shall be able to read.</summary>
    sealed class MaskPage : InspectorPage
    {
        public MaskPage(EditorModel model) : base(model)
        {
            Func<bool> has = () => Selected != null;
            Segments kinds = new Segments(Titles.Names<MaskKind>(Titles.Of), 0);
            kinds.Changed += i => ChangeMask(m => m.Kind = (MaskKind)i, false);
            OnUpdate(delegate { kinds.Selected = (int)Of(m => m.Kind); });
            Add(
                ShownWhile(() => !has(), Hint(Text.Get("Parola, e-posta ya da bildirim gibi görünmesini istemediğin yerleri maskeyle kapat. Maskeyi önizlemede sürükleyerek yerleştirebilir, zaman çizelgesinde süresini ayarlayabilirsin."), Glyph.Hide)),
                ShownWhile(has, Card(Text.Get("Seçili Maske"), Glyph.Hide,
                    Ui.Column(6, Caption(Text.Get("Görünüm")), kinds),
                    ShownWhile(() => Of(m => m.Kind) != MaskKind.Cover, Slider(Text.Get("Yoğunluk"), 0, 1, 0.01, Percent, () => Of(m => m.Strength), v => ChangeMask(m => m.Strength = v), 0.5)),
                    ShownWhile(() => Of(m => m.Kind) != MaskKind.Cover, Small(Text.Get("Parola gibi gizli bilgiler için “Düz” en güvenlisidir: altındakinden iz kalmaz."))),
                    Divider(),
                    Ui.Column(6,
                        Info(Text.Get("Başlangıç"), () => TwoDigits(Of(m => model.Map.NearestOutputTime(m.Start)))),
                        Info(Text.Get("Bitiş"), () => TwoDigits(Of(m => model.Map.NearestOutputTime(m.End)))),
                        Info(Text.Get("Süre"), () => TwoDigits(Of(m => model.Map.NearestOutputTime(m.End) - model.Map.NearestOutputTime(m.Start))))),
                    Ui.Column(7,
                        UsableWhile(() => has() && (Selected.Start > 0.001 || Selected.End < Project.Duration - 0.001), Wide(Text.Get("Tüm videoya uygula"), Glyph.Film, () => ChangeMask(m =>
                        {
                            m.Start = 0;
                            m.End = Project.Duration;
                        }, false))),
                        Wide(Text.Get("Maskeyi Sil"), Glyph.Delete, delegate { if (has()) model.DeleteMask(Selected.Id); }, true)))),
                Card(Text.Get("Maskeler"), Glyph.Film,
                    Info(Text.Get("Toplam"), () => Text.Format("%lld maske", Project.Masks.Count)),
                    UsableWhile(() => !model.IsCropping, Wide(Text.Get("Maske Ekle"), Glyph.Add, () => model.AddMask(model.Time))),
                    Small(Text.Get("Maske, altındaki görüntüyü dışa aktarılan videodan tamamen çıkarır. Projedeki asıl kayıt değişmez."))));
        }

        Mask Selected { get { return Model.SelectedMask; } }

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

    // ---------------------------------------------------------------------------------------------- Clip

    sealed class ClipPage : InspectorPage
    {
        static readonly double[] Speeds = { 0.5, 1, 1.5, 2, 3, 4 };

        public ClipPage(EditorModel model) : base(model)
        {
            Func<bool> has = () => Selected != null;
            Segments speeds = new Segments(Array.ConvertAll(Speeds, s => Format.Factor(s)), -1);
            speeds.Changed += i => SetSpeed(Speeds[i]);
            OnUpdate(delegate { speeds.Selected = Array.FindIndex(Speeds, s => Math.Abs(s - Of(c => c.Speed)) < 0.001); });
            Button split = Wide(Text.Get("Oynatma kafasından böl"), Glyph.Cut, model.Split), delete = Wide(Text.Get("Klibi Sil"), Glyph.Delete, delegate { if (has()) model.DeleteClip(Selected.Id); }, true);
            Ui.Explain(split, Text.Get("Oynatma kafasının bulunduğu klibi ikiye böler (S)"));
            OnUpdate(delegate
            {
                split.IsEnabled = model.CanSplit;
                delete.IsEnabled = Project.Clips.Count > 1;
                Ui.Explain(delete, Text.Get(delete.IsEnabled ? "Klibi zaman çizelgesinden kaldırır" : "Son kalan klip silinemez"));
            });
            model.Moved += delegate { if (IsVisible) split.IsEnabled = model.CanSplit; };
            Add(
                ShownWhile(() => !has(), Hint(Text.Get("Zaman çizelgesinde bir klip seçin"), Glyph.Film)),
                ShownWhile(has, Card(Text.Get("Seçili Klip"), Glyph.Film,
                    Info(Text.Get("Sıra"), () => Text.Format("Klip %lld / %lld", Project.Clips.IndexOf(Selected) + 1, Project.Clips.Count)),
                    Ui.Column(6, Caption(Text.Get("Hız")), speeds),
                    Slider(Text.Get("Özel hız"), EditorModel.SlowestSpeed, EditorModel.FastestSpeed, 0.05, Format.Factor, () => has() ? Selected.Speed : 1, SetSpeed, 1, Format.Factor(EditorModel.SlowestSpeed), Format.Factor(EditorModel.FastestSpeed), true),
                    Divider(),
                    Ui.Column(6,
                        Info(Text.Get("Kaynak aralığı"), () => has() ? Format.Timecode(Selected.SourceStart) + " – " + Format.Timecode(Selected.SourceEnd) : ""),
                        Info(Text.Get("Kaynak süresi"), () => TwoDigits(Of(c => c.SourceDuration))),
                        Info(Text.Get("Çıktı süresi"), () => TwoDigits(Of(c => c.OutputDuration)))),
                    Ui.Column(7, split, delete))),
                Idle(),
                Marked(),
                Card(Text.Get("Genel"), Glyph.Timer,
                    Ui.Column(6,
                        Info(Text.Get("Toplam süre"), () => Format.Timecode(model.Duration)),
                        Info(Text.Get("Klip sayısı"), () => Project.Clips.Count.ToString()),
                        Info(Text.Get("Kaynak kayıt"), () => Format.Timecode(Project.Duration))),
                    ShownWhile(() => !has(), Small(Text.Get("Klipleri bölmek için oynatma kafasını konumlandırıp S tuşuna basabilir veya bir klip seçip bu sekmeden bölebilirsin.")))));
        }

        /// <summary>The moments that were marked while recording: going from one to the next, and keeping only what is around them.</summary>
        Border Marked()
        {
            TextBlock found = Ui.Text("", 12.5), left = Ui.Text("", 12.5);
            Button previous = Wide(Text.Get("Önceki"), Glyph.Previous, delegate { Model.SeekToMark(-1); }), next = Wide(Text.Get("Sonraki"), Glyph.Next, delegate { Model.SeekToMark(1); });
            Button keep = Wide(Text.Get("Yalnızca Çevrelerini Tut"), Glyph.Cut, Model.KeepAroundMarks);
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
            return ShownWhile(() => Model.Events.Moments.Count > 0, Card(Text.Get("İşaretler"), Glyph.Flag,
                Small(Model.Events.Reactions.Count == 0
                    ? Text.Format("Kaydederken %@ ile işaretlediğin anlar. Zaman çizelgesinde bayrakla dururlar; Page Up ve Page Down tuşlarıyla aralarında gezersin.", HotKeys.MarkName)
                    : Text.Get("Sesinin yükseldiği an. Zaman çizelgesinde bayrakla durur; Page Up ve Page Down tuşlarıyla oraya gidersin.")),
                Ui.Row(8, Ui.Text(Text.Get("Kayıtta"), 12.5, null, Theme.Text2), Ui.Spacer(), found),
                Ui.Row(7, Ui.Stretch(previous), Ui.Stretch(next)),
                Divider(),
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
                Ui.Row(8, Ui.Text(Text.Get("Kalacak süre"), 12.5, null, Theme.Text2), Ui.Spacer(), left),
                keep));
        }

        Border Idle()
        {
            const double speed = EditorModel.FastestSpeed;
            // In what a camera has seen and in films the pauses of the voice are looked for, see IdleRules.
            bool isVoice = Project.Screen.IsAlone, isFilm = Project.Screen.IsFilm;
            TextBlock found = Ui.Text("", 12.5);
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
            return Card(Text.Get(isVoice ? "Sessiz Bölümler" : "Hareketsiz Bölümler"), Glyph.Speed,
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
                Ui.Row(8, Ui.Text(Text.Get("Bulunan"), 12.5, null, Theme.Text2), Ui.Spacer(), found),
                Ui.Row(7, Ui.Stretch(faster), Ui.Stretch(cut)));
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
                Add(Card(Text.Get("Videonun Sesi"), Glyph.Speaker,
                    ShownWhile(() => !Project.HasMicAudio, Small(Text.Get("Bu videoda Kadraj'ın açabildiği bir ses yok."))),
                    ShownWhile(() => Project.HasMicAudio, Ui.Column(12,
                        UsableWhile(() => !Project.Audio.MicMuted, Volume(Text.Get("Ses düzeyi"), p => p.Audio.MicVolume, (p, v) => p.Audio.MicVolume = v)),
                        Switch(Text.Get("Sessize al"), Text.Get("Sesi kapat"), p => p.Audio.MicMuted, (p, v) => p.Audio.MicMuted = v)))),
                    Loudness());
                return;
            }
            Add(
                Card(Text.Get("Sistem Sesi"), Glyph.Speaker,
                    ShownWhile(() => !Project.Screen.HasSystemAudio, Small(Text.Get("Bu kayıtta sistem sesi yok."))),
                    ShownWhile(() => Project.Screen.HasSystemAudio, Ui.Column(12,
                        UsableWhile(() => !Project.Audio.SystemMuted, Volume(Text.Get("Sistem sesi düzeyi"), p => p.Audio.SystemVolume, (p, v) => p.Audio.SystemVolume = v)),
                        Switch(Text.Get("Sessize al"), Text.Get("Sistem sesini kapat"), p => p.Audio.SystemMuted, (p, v) => p.Audio.SystemMuted = v)))),
                Card(Text.Get("Mikrofon"), Glyph.Microphone,
                    ShownWhile(() => !Project.HasMicAudio, Small(Text.Get("Bu kayıtta mikrofon sesi yok."))),
                    ShownWhile(() => Project.HasMicAudio, Ui.Column(12,
                        UsableWhile(() => !Project.Audio.MicMuted, Volume(Text.Get("Mikrofon düzeyi"), p => p.Audio.MicVolume, (p, v) => p.Audio.MicVolume = v)),
                        Switch(Text.Get("Sessize al"), Text.Get("Mikrofonu kapat"), p => p.Audio.MicMuted, (p, v) => p.Audio.MicMuted = v)))),
                Loudness());
        }

        UIElement Loudness()
        {
            return ShownWhile(() => Project.Screen.HasSystemAudio || Project.HasMicAudio,
                Ui.Margin(Small(Text.Format("%@'ün üzerindeki değerler sesi yükseltir; çok yüksek düzeyler bozulmaya yol açabilir.", Percent(1))), 4, 0, 4, 0));
        }

        Stack Volume(string action, Func<Project, double> get, Action<Project, double> set)
        {
            return Slider(Text.Get("Ses düzeyi"), action, 0, AudioSettings.Loudest, 0.01, Percent, get, set, 1, Percent(0), Percent(AudioSettings.Loudest));
        }
    }
}
