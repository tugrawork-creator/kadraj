using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Direction;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// How screen and camera share the picture: in the part that is selected in the timeline, or without one everywhere
    /// else. What the camera itself looks like is the same in the whole video.
    /// </summary>
    sealed class CameraPage : InspectorPage
    {
        readonly Glimpse own;

        public CameraPage(EditorModel model, Glimpse own) : base(model)
        {
            this.own = own;
            Func<bool> has = () => Project.HasCameraVideo, isPart = () => Model.SelectedLayout != null;
            Func<bool> hasBubble = () => has() && HasAny(LayoutKind.Bubble), hasFrame = () => hasBubble() || has() && HasAny(LayoutKind.Split);
            Button add = Adds(Text.Get("Görünüm Ekle"), Glyph.Layout, Theme.Layout, () => model.AddLayout(model.Time));
            Ui.Explain(add, Text.Get("Videoda durduğun yere görünüm ekler (L)"));
            UIElement upright = Upright(), character = Section(Text.Get("Karakter"), CharacterPicker.Make(this, model));
            // A game without a camera has nothing else to set, and with one it is mostly made for this.
            bool isUprightFirst = !Project.Screen.HasPointer || !Project.HasCameraVideo;
            Add(ShownWhile(() => !has(), Section(Text.Get("Kamera"), Lead(Text.Get("Bu kayıtta ayrı bir kamera görüntüsü yok. Yüzün oyun görüntüsünün içindeyse Kadraj onu bulur ve kamera gibi kullanır.")))));
            // Whoever was not filmed sees first who could be there instead.
            bool isCharacterFirst = Project.Character != null || !Project.HasCameraVideo;
            if (isCharacterFirst) Add(character);
            if (isUprightFirst) Add(upright);
            Add(
                ShownWhile(has, Section(() => Text.Get(isPart() ? "Seçili Görünüm" : "Ekran ve Kamera"), Theme.Layout, () => isPart() ? Titles.Of(Edited.Kind, Edited.Side) : null,
                    Kinds(),
                    ShownWhile(() => Edited.Kind == LayoutKind.Bubble, Ui.Column(14,
                        Ui.Column(8, Caption(Text.Get("Konum")), new PlacePad(this, own), Small(Text.Get("Kamerayı videonun üstünde sürükleyerek de taşıyabilirsin."))),
                        Slider(Text.Get("Boyut"), 0.1, 0.6, 0.01, Percent, () => Edited.Size, v => Model.ChangeLayout(Text.Get("Kamera boyutu"), p => p.Size = v), 0.24))),
                    ShownWhile(() => Edited.Kind == LayoutKind.Split, Ui.Column(14,
                        Ui.Column(8, Caption(Text.Get("Kameranın yeri")), Sides()),
                        ShownWhile(() => LeastShare < Arrangement.LargestShare - 0.01,
                            Slider(Text.Get("Kameranın payı"), Arrangement.SmallestShare, Arrangement.LargestShare, 0.01, Percent, () => Math.Max(Edited.Share, LeastShare), v => Model.ChangeLayout(Text.Get("Kameranın payı"), p => p.Share = v), 0.3)))),
                    ShownWhile(isPart, Ui.Column(14,
                        Times(() => OfPart(l => l.Start), () => OfPart(l => l.End)),
                        Small(Text.Get("Bunlar yalnızca seçili bölüm için. Videonun geri kalanını değiştirmek için Esc tuşuna bas.")),
                        Wide(Text.Get("Görünümü Sil"), Glyph.Delete, delegate { if (isPart()) model.DeleteLayout(model.SelectedLayout.Id); }, true))))),
                Director(),
                ShownWhile(has, Section(Text.Get("Görünümler"),
                    Small(Text.Get("Videonun istediğin bölümünde kamerayı yana al, tüm görüntüye yay ya da gizle. Bir görünümden ötekine yumuşakça geçilir.")),
                    UsableWhile(() => !model.IsCropping, add),
                    ShownWhile(() => Project.Layouts.Count > 0, Slider(Text.Get("Geçiş süresi"), Text.Get("Görünüm geçiş süresi"), 0, 2, 0.05, TwoDigits, p => p.CameraStyle.Transition, (p, v) => p.CameraStyle.Transition = v, 0.6)))),
                ShownWhile(hasBubble, Section(Text.Get("Kamera Balonu"),
                    ShownWhile(() => !Project.IsCutOut, Ui.Column(8, Caption(Text.Get("Şekil")), Choice(Text.Get("Kamera şekli"), Titles.Names<CameraShape>(Titles.Of), p => (int)p.CameraStyle.Shape, (p, i) => p.CameraStyle.Shape = (CameraShape)i))),
                    ShownWhile(() => Project.CameraStyle.Shape == CameraShape.RoundedRect && !Project.IsCutOut,
                        Slider(Text.Get("Köşe yuvarlaklığı"), Text.Get("Kamera köşe yuvarlaklığı"), 0, 0.5, 0.01, Percent, p => p.CameraStyle.Roundness, (p, v) => p.CameraStyle.Roundness = v, 0.22)),
                    Slider(Text.Get("Kenar mesafesi"), Text.Get("Kamera kenar mesafesi"), 0, 0.15, 0.005, Percent, p => p.CameraStyle.Margin, (p, v) => p.CameraStyle.Margin = v, 0.04),
                    Switch(Text.Get("Gölge"), Text.Get("Kamera gölgesi"), p => p.CameraStyle.Shadow, (p, v) => p.CameraStyle.Shadow = v))),
                ShownWhile(() => hasFrame() || has() && HasAny(LayoutKind.Camera), Section(Text.Get("Kamera Görüntüsü"),
                    ShownWhile(() => Project.ShowsCameraFilm, Switch(Text.Get("Aynala"), Text.Get("Kamerayı aynala"), p => p.CameraStyle.Mirror, (p, v) => p.CameraStyle.Mirror = v, Text.Get("Görüntüyü yatay olarak çevirir"))),
                    ShownWhile(hasFrame, Ui.Column(14,
                        Slider(Text.Get("Çerçeve kalınlığı"), Text.Get("Kamera çerçeve kalınlığı"), 0, 20, 0.5, Format.Pixels, p => p.CameraStyle.BorderWidth, (p, v) => p.CameraStyle.BorderWidth = v, 0),
                        ShownWhile(() => Project.CameraStyle.BorderWidth > 0, Colour(Text.Get("Çerçeve rengi"), Text.Get("Kamera çerçeve rengi"), true, p => p.CameraStyle.BorderColor, (p, c) => p.CameraStyle.BorderColor = c)))))));
            if (!isCharacterFirst) Add(character);
            if (!isUprightFirst) Add(upright);
        }

        /// <summary>One button for the whole video: the camera comes forward for whoever speaks and goes back when something happens.</summary>
        UIElement Director()
        {
            Func<bool> isWorking = () => Model.IsDirecting, isDone = () => Project.Layouts.Exists(l => l.IsAuto);
            Button direct = Adds(Text.Get("Kadraj Yönetsin"), Glyph.Wand, Theme.Layout, Model.Direct);
            Ui.Explain(direct, Text.Get("Kaydın sesini dinler ve kameranın görünümlerini senin yerine yerleştirir"));
            ProgressBar bar = new ProgressBar { Maximum = 1, Height = 4 };
            TextBlock share = Value(""), about = Small("");
            AutomationProperties.SetName(bar, Text.Get("Kayıt dinleniyor"));
            OnUpdate(delegate
            {
                bar.Value = Model.DirectingShare;
                share.Text = Text.Percent(Model.DirectingShare);
                about.Text = Text.Get(Project.Character != null ? "Konuşunca karakterin büyür, uzun uzun anlatınca yana geçer, ortalık hareketlenince köşesine döner, bağırınca öne çıkar."
                    : "Konuşunca kameran büyür, uzun uzun anlatınca yana geçer, ortalık hareketlenince köşesine döner, bağırınca öne çıkar.");
            });
            return ShownWhile(() => FilmDirector.CanDirect(Project) || isWorking() || isDone(), Section(Text.Get("Yönetmen"),
                about,
                ShownWhile(() => !isWorking() && FilmDirector.CanDirect(Project), UsableWhile(() => !Model.IsCropping, direct)),
                ShownWhile(isWorking, Ui.Column(10, Info(Text.Get("Dinleniyor…"), share), bar, Wide(Text.Get("Durdur"), Glyph.Close, () => Model.StopDirecting()))),
                ShownWhile(() => !isWorking() && Model.DirectingProblem != null, Hint(Told(() => Model.DirectingProblem ?? ""), Ui.Icon(Glyph.Info, 18), null, null)),
                ShownWhile(() => !isWorking() && isDone(), Ui.Column(8,
                    Small(Text.Get("Kendi eklediğin ve değiştirdiğin görünümler olduğu gibi kalır.")),
                    Wide(Text.Get("Yönetmenin Görünümlerini Sil"), Glyph.Delete, Model.RemoveDirected, true)))));
        }

        /// <summary>The face above, the game below. In a film that shows both together, also where the face is.</summary>
        UIElement Upright()
        {
            Func<bool> isStacked = () => Arrangement.IsStacked(Project), isFree = () => !Model.IsCropping;
            bool isGame = !Project.Screen.HasPointer;
            Button stack = Wide(Model.StackTitle, Glyph.Layout, Model.StackFace);
            TextBlock about = Small("");
            OnUpdate(delegate
            {
                if (AutomationProperties.GetName(stack) != Model.StackTitle) Ui.SetContent(stack, Model.StackTitle, Glyph.Layout);
                about.Text = Project.Character != null ? Text.Get(isGame ? "Shorts, Reels ve TikTok için 9:16 video: karakter üstte, oyun altında, yanlarda boşluk yok."
                    : "Shorts, Reels ve TikTok için 9:16 video: karakter üstte, ekran altında, yanlarda boşluk yok.")
                    : Text.Get(isGame ? "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, oyun altında, yanlarda boşluk yok."
                    : "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, ekran altında, yanlarda boşluk yok.");
            });
            return Section(Text.Get("Dikey Klip"),
                about,
                ShownWhile(() => !isStacked(), UsableWhile(isFree, stack)),
                ShownWhile(isStacked, UsableWhile(isFree, Wide(Text.Get(isGame ? "Oyunu Kırp" : "Ekranı Kırp"), Glyph.Crop, delegate { Model.IsCropping = true; }))),
                ShownWhile(() => Project.IsFaceInFilm, Ui.Column(8,
                    Caption(Text.Get("Yüzün yeri")),
                    Ui.Row(8, Ui.Stretch(UsableWhile(isFree, Wide(Text.Get("Yerini Değiştir"), null, delegate { Model.IsChoosingFace = true; }))),
                        UsableWhile(isFree, Wide(Text.Get("Kaldır"), null, Model.RemoveFace))))));
        }

        /// <summary>For the parts of this page that are made elsewhere.</summary>
        public Project Video { get { return Project; } }

        public IPlacement Edited { get { return Model.EditedLayout; } }

        public void WhenChanged(Action action)
        {
            OnUpdate(action);
        }

        public void Put(Vec place)
        {
            Model.ChangeLayout(Text.Get("Kamera konumu"), p => Arrangement.SetPlace(p, place), false);
        }

        bool HasAny(LayoutKind kind)
        {
            IPlacement main = Project.CameraStyle;
            return main.Kind == kind || Project.Layouts.Exists(l => l.Layout == kind);
        }

        T OfPart<T>(Func<LayoutPart, T> value)
        {
            LayoutPart l = Model.SelectedLayout;
            return l == null ? default(T) : value(l);
        }

        /// <summary>What the camera gets in any case, because the screen has no use for it.</summary>
        double LeastShare
        {
            get
            {
                int width, height;
                Scene.CanvasSize(Project, 1000, out width, out height);
                return Arrangement.LeastShare(Project, Edited.Side, width, height);
            }
        }

        UIElement Kinds()
        {
            UniformGrid grid = Tile.Table(2, true);
            List<LayoutPicture> pictures = new List<LayoutPicture>();
            SmallPhoto photo = new SmallPhoto(delegate { pictures.ForEach(p => p.InvalidateVisual()); });
            OnUpdate(delegate { photo.Open(Project.Style.Background); });
            foreach (LayoutKind each in Titles.All<LayoutKind>())
            {
                LayoutKind kind = each;
                LayoutPicture picture = new LayoutPicture(own, photo);
                pictures.Add(picture);
                Tile tile = new Tile(picture, "", 9, delegate
                {
                    Model.ChangeLayout(Text.Get("Görünümü Değiştir"), p => Arrangement.Become(p, kind, Arrangement.IsWide(Project)), false);
                }, "");
                OnUpdate(delegate
                {
                    LayoutPart like = Arrangement.Like(Edited, kind, Arrangement.IsWide(Project));
                    picture.Show(Project, like);
                    string name = Titles.Of(kind, like.Side);
                    tile.Title = name;
                    Ui.Tip(tile, name);
                    tile.IsChosen = Edited.Kind == kind;
                });
                grid.Children.Add(tile);
            }
            return grid;
        }

        UIElement Sides()
        {
            Segments sides = new Segments(Titles.Names<CameraSide>(Titles.Of), -1);
            AutomationProperties.SetName(sides, Text.Get("Kameranın yeri"));
            sides.Changed += i => Model.ChangeLayout(Text.Get("Kamera konumu"), p => p.Side = (CameraSide)i, false);
            OnUpdate(delegate { sides.Selected = (int)Edited.Side; });
            return sides;
        }
    }
}
