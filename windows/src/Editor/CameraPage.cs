using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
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
        public CameraPage(EditorModel model) : base(model)
        {
            Func<bool> has = () => Project.HasCameraVideo, isPart = () => Model.SelectedLayout != null;
            Func<bool> hasBubble = () => has() && HasAny(LayoutKind.Bubble), hasFrame = () => hasBubble() || has() && HasAny(LayoutKind.Split);
            Add(
                ShownWhile(() => !has(), Hint(Text.Get("Bu kayıtta ayrı bir kamera görüntüsü yok. Yüzün oyun görüntüsünün içindeyse Kadraj onu bulur ve kamera gibi kullanır."), Glyph.Video)),
                Card(Text.Get("Karakter"), CharacterPicker.Sign, CharacterPicker.Make(this, model)),
                Upright(),
                ShownWhile(has, Card(() => Text.Get(isPart() ? "Seçili Görünüm" : "Ekran ve Kamera"), Glyph.Layout,
                    Kinds(),
                    ShownWhile(() => Edited.Kind == LayoutKind.Bubble, Ui.Column(12,
                        Ui.Column(6, Caption(Text.Get("Konum")), new PlacePad(this), Small(Text.Get("Kamerayı önizlemede sürükleyerek istediğin yere de koyabilirsin."))),
                        Slider(Text.Get("Boyut"), 0.1, 0.6, 0.01, Percent, () => Edited.Size, v => Model.ChangeLayout(Text.Get("Kamera boyutu"), p => p.Size = v), 0.24))),
                    ShownWhile(() => Edited.Kind == LayoutKind.Split, Ui.Column(12,
                        Ui.Column(6, Caption(Text.Get("Kameranın yeri")), Sides()),
                        ShownWhile(() => LeastShare < Arrangement.LargestShare - 0.01,
                            Slider(Text.Get("Kameranın payı"), Arrangement.SmallestShare, Arrangement.LargestShare, 0.01, Percent, () => Math.Max(Edited.Share, LeastShare), v => Model.ChangeLayout(Text.Get("Kameranın payı"), p => p.Share = v), 0.3)))),
                    ShownWhile(isPart, Ui.Column(12,
                        Divider(),
                        Ui.Column(6,
                            Info(Text.Get("Başlangıç"), () => TwoDigits(OfPart(l => model.Map.NearestOutputTime(l.Start)))),
                            Info(Text.Get("Bitiş"), () => TwoDigits(OfPart(l => model.Map.NearestOutputTime(l.End)))),
                            Info(Text.Get("Süre"), () => TwoDigits(OfPart(l => model.Map.NearestOutputTime(l.End) - model.Map.NearestOutputTime(l.Start))))),
                        Small(Text.Get("Bunlar yalnızca seçili bölüm için. Videonun geri kalanını değiştirmek için Esc tuşuna bas.")),
                        Wide(Text.Get("Görünümü Sil"), Glyph.Delete, delegate { if (isPart()) model.DeleteLayout(model.SelectedLayout.Id); }, true))))),
                ShownWhile(has, Card(Text.Get("Görünümler"), Glyph.Film,
                    ShownWhile(() => Project.Layouts.Count > 0, Info(Text.Get("Toplam"), () => Text.Format("%lld görünüm", Project.Layouts.Count))),
                    UsableWhile(() => !model.IsCropping, Wide(Text.Get("Görünüm Ekle"), Glyph.Add, () => model.AddLayout(model.Time))),
                    ShownWhile(() => Project.Layouts.Count > 0, Slider(Text.Get("Geçiş süresi"), Text.Get("Görünüm geçiş süresi"), 0, 2, 0.05, TwoDigits, p => p.CameraStyle.Transition, (p, v) => p.CameraStyle.Transition = v, 0.6)),
                    Small(Text.Get("Videonun istediğin bölümünde kamerayı yana al, tüm görüntüye yay ya da gizle. Bir görünümden ötekine yumuşakça geçilir.")))),
                ShownWhile(hasBubble, Card(Text.Get("Kamera Balonu"), Glyph.Video,
                    ShownWhile(() => !Project.IsCutOut, Ui.Column(6, Caption(Text.Get("Şekil")), Choice(Text.Get("Kamera şekli"), Titles.Names<CameraShape>(Titles.Of), p => (int)p.CameraStyle.Shape, (p, i) => p.CameraStyle.Shape = (CameraShape)i))),
                    ShownWhile(() => Project.CameraStyle.Shape == CameraShape.RoundedRect && !Project.IsCutOut,
                        Slider(Text.Get("Köşe yuvarlaklığı"), Text.Get("Kamera köşe yuvarlaklığı"), 0, 0.5, 0.01, Percent, p => p.CameraStyle.Roundness, (p, v) => p.CameraStyle.Roundness = v, 0.22)),
                    Slider(Text.Get("Kenar mesafesi"), Text.Get("Kamera kenar mesafesi"), 0, 0.15, 0.005, Percent, p => p.CameraStyle.Margin, (p, v) => p.CameraStyle.Margin = v, 0.04),
                    Switch(Text.Get("Gölge"), Text.Get("Kamera gölgesi"), p => p.CameraStyle.Shadow, (p, v) => p.CameraStyle.Shadow = v))),
                ShownWhile(() => hasFrame() || has() && HasAny(LayoutKind.Camera), Card(Text.Get("Kamera Görüntüsü"), Glyph.Picture,
                    ShownWhile(() => Project.ShowsCameraFilm, Switch(Text.Get("Aynala"), Text.Get("Kamerayı aynala"), p => p.CameraStyle.Mirror, (p, v) => p.CameraStyle.Mirror = v, Text.Get("Görüntüyü yatay olarak çevirir"))),
                    ShownWhile(hasFrame, Ui.Column(12,
                        Slider(Text.Get("Çerçeve kalınlığı"), Text.Get("Kamera çerçeve kalınlığı"), 0, 20, 0.5, Format.Pixels, p => p.CameraStyle.BorderWidth, (p, v) => p.CameraStyle.BorderWidth = v, 0),
                        ShownWhile(() => Project.CameraStyle.BorderWidth > 0, Colour(Text.Get("Çerçeve rengi"), Text.Get("Kamera çerçeve rengi"), true, p => p.CameraStyle.BorderColor, (p, c) => p.CameraStyle.BorderColor = c)))))));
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
                Ui.SetContent(stack, Model.StackTitle, Glyph.Layout);
                about.Text = Project.Character != null ? Text.Get(isGame ? "Shorts, Reels ve TikTok için 9:16 video: karakter üstte, oyun altında, yanlarda boşluk yok."
                    : "Shorts, Reels ve TikTok için 9:16 video: karakter üstte, ekran altında, yanlarda boşluk yok.")
                    : Text.Get(isGame ? "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, oyun altında, yanlarda boşluk yok."
                    : "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, ekran altında, yanlarda boşluk yok.");
            });
            return Card(Text.Get("Dikey Klip"), isGame ? Glyph.Game : Glyph.Layout,
                ShownWhile(() => !isStacked(), UsableWhile(isFree, stack)),
                ShownWhile(() => Project.IsFaceInFilm, Ui.Column(7,
                    Info(Text.Get("Yüzün yeri"), delegate
                    {
                        Area face = Scene.FaceOf(Project);
                        return Maths.Round(face.Width * Project.Screen.PixelWidth) + " × " + Maths.Round(face.Height * Project.Screen.PixelHeight);
                    }),
                    Ui.Row(7, Ui.Stretch(UsableWhile(isFree, Wide(Text.Get("Yerini Değiştir"), Glyph.Crop, delegate { Model.IsChoosingFace = true; }))),
                        UsableWhile(isFree, Wide(Text.Get("Kaldır"), Glyph.Close, Model.RemoveFace))))),
                ShownWhile(isStacked, UsableWhile(isFree, Wide(Text.Get(isGame ? "Oyunun Görünen Yerini Seç" : "Ekranın Görünen Yerini Seç"), Glyph.Crop, delegate { Model.IsCropping = true; }))),
                about);
        }

        public IPlacement Edited { get { return Model.EditedLayout; } }

        /// <summary>For the parts of this page that are made elsewhere.</summary>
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
            UniformGrid grid = new UniformGrid { Columns = 2, Margin = new Thickness(-3) };
            List<LayoutPicture> pictures = new List<LayoutPicture>();
            SmallPhoto photo = new SmallPhoto(delegate { pictures.ForEach(p => p.InvalidateVisual()); });
            OnUpdate(delegate { photo.Open(Project.Style.Background); });
            foreach (LayoutKind each in Titles.All<LayoutKind>())
            {
                LayoutKind kind = each;
                LayoutPicture picture = new LayoutPicture(photo);
                pictures.Add(picture);
                TextBlock name = Ui.Text("", 11.5);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                Tile tile = new Tile(Ui.Column(4, picture, name), "", 8, delegate
                {
                    Model.ChangeLayout(Text.Get("Görünümü Değiştir"), p => Arrangement.Become(p, kind, Arrangement.IsWide(Project)), false);
                });
                OnUpdate(delegate
                {
                    LayoutPart like = Arrangement.Like(Edited, kind, Arrangement.IsWide(Project));
                    picture.Show(Project, like);
                    name.Text = Titles.Of(kind, like.Side);
                    Ui.Tip(tile, name.Text);
                    tile.IsChosen = Edited.Kind == kind;
                });
                grid.Children.Add(tile);
            }
            return grid;
        }

        UIElement Sides()
        {
            Segments sides = new Segments(Titles.Names<CameraSide>(Titles.Of), -1);
            System.Windows.Automation.AutomationProperties.SetName(sides, Text.Get("Kameranın yeri"));
            sides.Changed += i => Model.ChangeLayout(Text.Get("Kamera konumu"), p => p.Side = (CameraSide)i, false);
            OnUpdate(delegate { sides.Selected = (int)Edited.Side; });
            return sides;
        }
    }

    /// <summary>The picture in small, with nine places for the bubble. One that lies elsewhere has a dot of its own.</summary>
    sealed class PlacePad : Border
    {
        public PlacePad(CameraPage page)
        {
            string[] names =
            {
                Text.Get("Sol Üst"), Text.Get("Üst"), Text.Get("Sağ Üst"), Text.Get("Sol"), Text.Get("Orta"), Text.Get("Sağ"), Text.Get("Sol Alt"), Text.Get("Alt"), Text.Get("Sağ Alt")
            };
            Background = Theme.Fill;
            CornerRadius = new CornerRadius(9);
            Height = 90;
            UniformGrid grid = new UniformGrid { Columns = 3, Margin = new Thickness(3) };
            List<Ellipse> dots = new List<Ellipse>();
            List<Button> buttons = new List<Button>();
            for (int i = 0; i < names.Length; i++)
            {
                Vec place = new Vec(i % 3 / 2.0, i / 3 / 2.0);
                Ellipse dot = new Ellipse();
                Button b = new Button { Style = Theme.Style("PlainButton"), Content = dot, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                Ui.Tip(b, names[i]);
                b.Click += delegate { page.Put(place); };
                dots.Add(dot);
                buttons.Add(b);
                grid.Children.Add(b);
            }
            // Where the middles of the first and the last button are, there lie 0 and 1.
            Ellipse free = Round(new Ellipse { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, true);
            Grid all = new Grid();
            all.Children.Add(grid);
            all.Children.Add(free);
            Child = all;

            Action update = delegate
            {
                Vec now = Arrangement.PlaceOf(page.Edited);
                bool isFound = false;
                for (int i = 0; i < dots.Count; i++)
                {
                    bool isHere = Math.Abs(now.X - i % 3 / 2.0) < 0.001 && Math.Abs(now.Y - i / 3 / 2.0) < 0.001;
                    Round(dots[i], isHere);
                    System.Windows.Automation.AutomationProperties.SetItemStatus(buttons[i], isHere ? Text.Get("Seçili") : "");
                    isFound |= isHere;
                }
                Ui.Show(free, !isFound);
                double w = all.ActualWidth - 6, h = all.ActualHeight - 6;
                free.Margin = new Thickness(Math.Max(0, 3 + w / 6 + now.X * w * 2 / 3 - free.Width / 2), Math.Max(0, 3 + h / 6 + now.Y * h * 2 / 3 - free.Height / 2), 0, 0);
            };
            page.WhenChanged(update);
            all.SizeChanged += delegate { update(); };
        }

        static Ellipse Round(Ellipse e, bool isChosen)
        {
            e.Width = e.Height = isChosen ? 16 : 6;
            e.Fill = isChosen ? Theme.Accent : Theme.Text3;
            e.Stroke = isChosen ? Theme.Text : null;
            e.StrokeThickness = isChosen ? 1.75 : 0;
            return e;
        }
    }
}
