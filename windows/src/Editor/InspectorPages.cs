using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Highlights;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.Editor
{
    /// <summary>What lies behind the recording, and how the recording lies on it.</summary>
    sealed partial class BackgroundPage : InspectorPage
    {
        readonly Glimpse own;
        readonly BackgroundParts parts;

        public BackgroundPage(EditorModel model, Glimpse own) : base(model)
        {
            this.own = own;
            parts = new BackgroundParts(this, own, () => Project.Style, (action, change, together) => Change(action, p => change(p.Style), together));
            Func<BackgroundKind, Func<bool>> isKind = k => () => Chosen.Kind == k;
            Add(
                Styles(),
                Section(Text.Get("Arka Plan"),
                    Kinds(),
                    ShownWhile(isKind(BackgroundKind.Gradient), parts.Collection(() => true)),
                    ShownWhile(isKind(BackgroundKind.Solid), parts.Colors()),
                    ShownWhile(isKind(BackgroundKind.Image), parts.Photo()),
                    ShownWhile(isKind(BackgroundKind.Video), Ui.Column(14, Small(Text.Get("Boşlukları görüntünün kendisi doldurur: büyütülmüş, bulanık ve biraz koyu.")), parts.OwnBlur())),
                    ShownWhile(isKind(BackgroundKind.None), Small(Text.Get("Kaydın çevresi siyah kalır."))),
                    ShownWhile(() => Chosen.Kind != BackgroundKind.None, Slider(Text.Get("Film dokusu"), Text.Get("Film dokusu"), 0, 1, 0.01, Percent,
                        p => p.Style.Background.Grain ?? 0, (p, v) => p.Style.Background.Grain = v > 0.004 ? v : (double?)null, 0))),
                Section(Text.Get("Videonun Biçimi"), parts.Aspects(Text.Get("Kaydın kendi en boy oranı"), model.SetAspect), Crop()),
                Section(Text.Get("Kenar ve Gölge"),
                    parts.Edges(),
                    Slider(Text.Get("Gölge yumuşaklığı"), Text.Get("Gölge yumuşaklığı"), 0, 100, 1, Whole, p => p.Style.ShadowRadius, (p, v) => p.Style.ShadowRadius = v, 40)));
        }

        BackgroundStyle Chosen { get { return Project.Style.Background; } }

        /// <summary>What can lie behind the recording: each shows it with the recording in front.</summary>
        UIElement Kinds()
        {
            UniformGrid grid = Tile.Table(5, true);
            foreach (BackgroundKind each in Titles.All<BackgroundKind>())
            {
                BackgroundKind kind = each;
                grid.Children.Add(parts.Kind(kind, Titles.Of(kind), () => Chosen.Kind == kind, () => Change(Text.Get("Arka plan türü"), p => p.Style.Background.Kind = kind, false)));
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
            Func<bool> has = () => Selected != null, isCover = () => Of(m => m.Kind) == MaskKind.Cover, isGroup = () => model.SelectedGroup != null;
            Func<bool> isFound = () => Of(m => m.Origin) != null;
            Button add = Adds(Text.Get("Maske Ekle"), Glyph.Hide, Theme.Mask, () => model.AddMask(model.Time));
            Ui.Explain(add, Text.Get("Videoda durduğun yere maske ekler (M)"));
            Add(
                ShownWhile(() => !has() && !isGroup(), Section(Text.Get("Maske"),
                    Lead(() => Text.Get(Project.Masks.Exists(m => m.Origin == null) ? "Değiştirmek istediğin maskeye zaman çizelgesinde tıkla ya da yenisini ekle."
                        : "Görünmesini istemediğin yeri kapat: parola, e-posta ya da bildirim.")),
                    UsableWhile(() => !model.IsCropping, add),
                    Small(Text.Get("Sonra videonun üstünde sürükleyip yerine koyarsın. Altında kalan, dışa aktardığın videoya girmez; kaydın kendisi değişmez.")))),
                Doorway(MaskOrigin.Shield),
                ShownWhile(() => !has() && !isGroup() && !Project.Screen.IsCamera, Search()),
                ShownWhile(isGroup, Group()),
                ShownWhile(has, Section(() => Text.Get("Seçili Maske"), Theme.Mask, () => Titles.Of(Of(m => m.Kind)),
                    ShownWhile(isFound, Lead(() => Text.Get(Of(m => m.Origin) == MaskOrigin.Shield ? "Bunu kalkan kapattı: yayında izleyicilerin de görmedi." : "Bunu Kadraj kapattı: özel bir bilgiye benziyor."))),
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
                        ShownWhile(() => !isFound(), Wide(Text.Get("Maskeyi Sil"), Glyph.Delete, delegate { if (has()) model.DeleteMask(Selected.Id); }, true)),
                        ShownWhile(isFound, Wide(Text.Get("Bu Yeri Aç"), Glyph.Uncover, Uncover, true)),
                        ShownWhile(isFound, Wide(Text.Get("Kapalı Yerlerin Hepsi"), Glyph.Back, delegate { if (isFound()) model.SelectGroup(Selected.Origin.Value, Selected.Start); }))))));
        }

        /// <summary>Kadraj looks for what the user might have missed.</summary>
        UIElement Search()
        {
            PrivateSearch search = Model.Privacy;
            Func<PrivateSearchState, Func<bool>> now = state => () => search.State == state;
            Button find = Adds(Text.Get("Özel Bilgileri Bul"), Glyph.Shield, Theme.Mask, Model.FindPrivate);
            ProgressBar bar = new ProgressBar { Maximum = 1, Height = 4 };
            TextBlock share = Value("");
            AutomationProperties.SetName(bar, Text.Get("Özel bilgiler aranıyor"));
            OnUpdate(delegate
            {
                bar.Value = search.Share;
                share.Text = Text.Percent(search.Share);
            });
            search.Changed += delegate
            {
                Expire();
                // Whoever has stayed here sees at once what it is about.
                if (search.State == PrivateSearchState.Finished && search.Count > 0 && IsVisible && !Model.Selection.HasValue)
                    Model.SelectGroup(MaskOrigin.Finder, Model.MasksBy(MaskOrigin.Finder)[0].Start);
            };
            return Section(Text.Get("Özel bilgiler"),
                Small(Text.Get("E-posta, telefon, IBAN, kart ve anahtar gibi yazılar bütün videoda aranır ve kapatılır. Bunun için hiçbir şey internete gitmez.")),
                ShownWhile(() => !search.IsSearching, Ui.Column(8, UsableWhile(() => !Model.IsCropping, find), NeverShownWords())),
                ShownWhile(() => search.IsSearching, Ui.Column(10, Info(Text.Get("Aranıyor…"), share), bar, Wide(Text.Get("Aramayı Durdur"), Glyph.Close, search.Stop))),
                ShownWhile(() => search.State == PrivateSearchState.Finished && search.Count == 0,
                    Hint(Text.Get("Özel bilgiye benzeyen başka bir yazı bulunamadı. Gözden kaçan olabilir; paylaşmadan önce sen de bir bak."), Glyph.Info)),
                ShownWhile(now(PrivateSearchState.Failed), Hint(Told(() => search.Problem ?? ""), Ui.Icon(Glyph.Info, 18), null, null)),
                Doorway(MaskOrigin.Finder));
        }

        /// <summary>What the search finds besides: words that the user has chosen, the same as for streams.</summary>
        Button NeverShownWords()
        {
            Button b = null;
            b = Wide("", Glyph.Hide, delegate
            {
                if (NeverShown.Edit(Window.GetWindow(b))) Expire();
            });
            Ui.Explain(b, Text.Get("Adın ya da sokağın gibi, hiç görünmemesini istediğin sözler"));
            OnUpdate(delegate { if (AutomationProperties.GetName(b) != NeverShown.Title) Ui.SetContent(b, NeverShown.Title, Glyph.Hide); });
            return b;
        }

        /// <summary>The way to what was covered without the user, while nothing is chosen.</summary>
        UIElement Doorway(MaskOrigin origin)
        {
            Button b = Wide(Titles.Of(origin), Glyph.Shield, () => Model.SelectGroup(origin, Model.MasksBy(origin)[0].Start));
            return ShownWhile(() => Selected == null && Model.SelectedGroup == null && Project.Masks.Exists(m => m.Origin == origin), b);
        }

        /// <summary>Everything that the shield or the finder has covered. One wrong place among hundreds is best chosen where it is seen.</summary>
        UIElement Group()
        {
            Func<MaskOrigin> origin = () => Model.SelectedGroup ?? MaskOrigin.Shield;
            // Then nobody could look, or the recording was cut off: see ShieldNotes and RecordingFolder.
            Func<bool> hasFog = () => Model.MasksBy(origin()).Exists(m => m.Kind == MaskKind.Blur && m.X <= 0 && m.Y <= 0 && m.Width >= 1 && m.Height >= 1);
            return Section(() => Titles.Of(origin()), Theme.Mask, () => Model.MasksBy(origin()).Count.ToString(),
                Lead(() => Text.Get(origin() == MaskOrigin.Shield ? "Yayında izleyicilerin görmediği yerler bu kayıtta da kapalı." : "Özel bir bilgiye benzeyen yerler kapatıldı.")),
                Small(Text.Get("Yanlış kapanan bir yer varsa videonun üstünde ona tıkla. Kaydın kendisi değişmez.")),
                ShownWhile(() => origin() == MaskOrigin.Finder, Small(Text.Get("Gözden kaçan olabilir; paylaşmadan önce sen de bir bak."))),
                ShownWhile(hasFog, Hint(Text.Get("Bazı anlarda bütün görüntü bulanık: o sırada neyin gizlenmesi gerektiği bilinmiyor."), Glyph.Info)),
                Ui.Column(8,
                    UsableWhile(() => Model.HiddenNow(origin()).Count > 0, Wide(Text.Get("Bu Andakileri Aç"), Glyph.Uncover, () => Model.Uncover(origin(), true))),
                    Wide(Text.Get("Hepsini Aç…"), Glyph.Uncover, () => AskToUncover(Window.GetWindow(this), Model, origin()), true)));
        }

        /// <summary>Back to the others: there may be a next one.</summary>
        void Uncover()
        {
            Mask mask = Selected;
            if (mask == null || mask.Origin == null) return;
            Model.DeleteMask(mask.Id);
            Model.SelectGroup(mask.Origin.Value, mask.Start);
        }

        /// <summary>One wrong click must not show everything that viewers did not get to see.</summary>
        public static void AskToUncover(Window owner, EditorModel model, MaskOrigin origin)
        {
            int count = model.MasksBy(origin).Count;
            if (count == 0) return;
            int answer = Dialog.Ask(owner, Text.Get("Kapalı yerlerin hepsi açılsın mı?"),
                Text.Format(origin == MaskOrigin.Shield ? "Yayında izleyicilerden gizlenen %lld yer bu videoda görünür olur. Ctrl+Z ile geri alabilirsin."
                    : "Özel bilgiye benzediği için kapatılan %lld yer bu videoda görünür olur. Ctrl+Z ile geri alabilirsin.", count),
                new[] { Text.Get("Hepsini Aç"), Text.Get("Vazgeç") }, 1, 0);
            if (answer == 0) model.Uncover(origin, false);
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
                Moments(),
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

        /// <summary>The way to the best moments, for those who have opened the whole recording and look for its good parts.</summary>
        Stack Moments()
        {
            Button find = Wide(Text.Get("En İyi Anları Bul"), HighlightsWindow.Star, delegate
            {
                Model.Pause();
                // What was cut out a second ago is no best moment, either.
                Model.SaveNow();
                KadrajApp.OpenHighlights(Project);
            });
            Ui.Explain(find, Text.Get("Kendi penceresinde açılır"));
            return ShownWhile(() => HighlightsWindow.CanOpen(Project), Section(Text.Get("En İyi Anlar"),
                Small(Text.Get("Sesin yükseldiği ve ekranın hareketlendiği yerler bulunur; beğendiğini ayrı bir klip yaparsın. Bu video olduğu gibi kalır.")), find));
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
        /// <summary>A copy that an older Kadraj has made of a recording knows of the programs, but their files are not with it.</summary>
        readonly bool hasPrograms;

        public SoundPage(EditorModel model) : base(model)
        {
            hasPrograms = Project.Sounds.Exists(s => File.Exists(Path.Combine(model.Folder, s.File)));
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
                        p => p.Audio.SystemMuted, (p, v) => p.Audio.SystemMuted = v)),
                    ShownWhile(() => Project.Screen.HasSystemAudio && hasPrograms, Programs())),
                Section(Text.Get("Mikrofon"),
                    ShownWhile(() => !Project.HasMicAudio, Small(Text.Get("Bu kayıtta mikrofon sesi yok."))),
                    ShownWhile(() => Project.HasMicAudio, One(Text.Get("Mikrofon düzeyi"), Text.Get("Mikrofonu kapat"), p => p.Audio.MicVolume, (p, v) => p.Audio.MicVolume = v, p => p.Audio.MicMuted, (p, v) => p.Audio.MicMuted = v))));
        }

        /// <summary>What each program has played, in one line: whether it is heard, and how loud. Their number never changes.</summary>
        FrameworkElement Programs()
        {
            Stack rows = Ui.Column(8, Ui.Margin(Ui.Text(Text.Get("Programlar"), 13.5, FontWeights.Bold), 0, 6, 0, 0));
            for (int i = 0; i < Project.Sounds.Count; i++) rows.Children.Add(Program(i));
            rows.Children.Add(ShownWhile(() => !Project.HasOwnMix, Small(Text.Get("İstemediğini kapat ya da kıs: müziği çıkar, oyunu bırak."))));
            rows.Children.Add(ShownWhile(() => Project.HasOwnMix, Small(Text.Get("Şimdi her program kendi sesiyle çalıyor. Windows'un kendi uyarı sesleri duyulmaz."))));
            return UsableWhile(() => !Project.Audio.SystemMuted, rows);
        }

        FrameworkElement Program(int index)
        {
            string name = Project.Sounds[index].Name;
            if (name.Length == 0) name = Text.Get("Bir program");
            Button mute = Ui.IconButton(Glyph.Speaker, "", delegate { Change(Text.Format("%@ sesi", name), p => p.Sounds[index].Muted = !p.Sounds[index].Muted, false); });
            OnUpdate(delegate
            {
                bool isMuted = Project.Sounds[index].Muted;
                ((TextBlock)mute.Content).Text = isMuted ? Glyph.Muted : Glyph.Speaker;
                Ui.Tip(mute, Text.Format(isMuted ? "%@ sesini aç" : "%@ sesini kapat", name));
            });
            return Ui.Row(8, mute, Ui.Stretch(UsableWhile(() => !Project.Sounds[index].Muted, Slider(name, Text.Format("%@ sesinin düzeyi", name), 0, AudioSettings.Loudest, 0.01, Percent,
                p => p.Sounds[index].Volume, (p, v) => p.Sounds[index].Volume = v, 1))));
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
