using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// The panel beside the screenshot: what it lies on, and how. At first that is nothing; a click on one of the gradients,
    /// which already show the screenshot in front of them, changes that.
    /// </summary>
    sealed class ShotBackground : PanelPage
    {
        readonly ShotModel model;
        readonly BackgroundParts parts;
        readonly Glimpse own;
        /// <summary>What the small pictures were made of</summary>
        Shot ownOf;
        bool isRenewing;
        /// <summary>What the controls show, and what they have made last</summary>
        ShotEdit shown, made;
        /// <summary>The control that made it, if it can go on with that, and when</summary>
        string last;
        long lastChange;

        public ShotBackground(ShotModel model)
        {
            this.model = model;
            ownOf = model.Shot;
            int width = ownOf.Width, height = ownOf.Height;
            own = new Glimpse(SmallOf(ownOf), width, height);
            OnUpdate(delegate
            {
                Interop.RectI part = model.Edit.PartOf(width, height);
                own.Show(new Area(part.Left / (double)width, part.Top / (double)height, part.Right / (double)width, part.Bottom / (double)height));
            });
            parts = new BackgroundParts(this, own, () => model.Edit.Style, Choose);
            Func<bool> has = () => model.Edit.HasBackground;
            Add(
                Section(Text.Get("Arka Plan"),
                    Kinds(),
                    ShownWhile(() => !has(), Small(Text.Get("Arkasına koymak için birine tıkla."))),
                    ShownWhile(() => !has() || Is(BackgroundKind.Gradient), parts.Gallery(() => Is(BackgroundKind.Gradient))),
                    ShownWhile(() => Is(BackgroundKind.Solid), parts.Colors()),
                    ShownWhile(() => Is(BackgroundKind.Image), parts.Photo()),
                    ShownWhile(() => Is(BackgroundKind.Video), parts.OwnBlur())),
                ShownWhile(has, Section(Text.Get("Görüntünün Biçimi"), parts.Aspects(Text.Get("Görüntünün kendi en boy oranı"), a => model.Update(e => e.Style.Aspect = a)))),
                ShownWhile(has, Section(Text.Get("Kenar ve Gölge"), parts.Edges())));
            model.Changed += Follow;
            shown = model.Edit;
        }

        protected override void BeginDrag()
        {
            model.BeginDrag();
        }

        protected override void EndDrag()
        {
            model.EndDrag();
            last = null;
        }

        /// <summary>The screenshot lies on something of this kind.</summary>
        bool Is(BackgroundKind kind)
        {
            return model.Edit.HasBackground && model.Edit.Style.Background.Kind == kind;
        }

        static BitmapSource SmallOf(Shot shot)
        {
            return ShotStore.Small(shot, 320, 320);
        }

        /// <summary>The picture is one of another moment. The small ones follow as soon as nobody is looking for it any more.</summary>
        async void Renew()
        {
            isRenewing = true;
            while (ownOf != model.Shot && IsLoaded)
            {
                await Task.Delay(250);
                if (model.IsDragging) continue;
                Shot now = model.Shot;
                own.Take(await Task.Run(() => SmallOf(now)));
                ownOf = now;
            }
            isRenewing = false;
        }

        /// <summary>Not with every step of a mark that is moved.</summary>
        void Follow()
        {
            if (ownOf != model.Shot && !isRenewing) Renew();
            ShotEdit now = model.Edit;
            if (shown == now) return;
            bool isSame = shown.HasBackground == now.HasBackground && shown.CropLeft == now.CropLeft && shown.CropTop == now.CropTop
                && shown.CropWidth == now.CropWidth && shown.CropHeight == now.CropHeight && Json.Same(shown.Style, now.Style);
            shown = now;
            if (!isSame) Expire();
        }

        /// <param name="together">A slider that is moved on with the keys is one step back, not a hundred.</param>
        void Choose(string action, Action<StyleSettings> change, bool together)
        {
            ShotEdit before = model.Edit;
            long now = RecordingClock.Now;
            model.Update(e =>
            {
                e.HasBackground = true;
                change(e.Style);
            }, together && action == last && before == made && now - lastChange < EditorModel.Together * 1e7);
            if (model.Edit == before) return;
            last = together ? action : null;
            made = model.Edit;
            lastChange = now;
        }

        /// <summary>Whatever one chooses here, a background is wanted; only the first one takes it away.</summary>
        UIElement Kinds()
        {
            UniformGrid grid = Tile.Table(5, true);
            grid.Children.Add(parts.Kind(BackgroundKind.None, Titles.Of(BackgroundKind.None), () => !model.Edit.HasBackground, () => model.Update(e => e.HasBackground = false), true));
            foreach (BackgroundKind each in new[] { BackgroundKind.Gradient, BackgroundKind.Solid, BackgroundKind.Image, BackgroundKind.Video })
            {
                BackgroundKind kind = each;
                grid.Children.Add(parts.Kind(kind, Titles.Of(kind), () => Is(kind), delegate
                {
                    // The last picture may still be there; otherwise the user looks for one.
                    if (kind == BackgroundKind.Image && !parts.HasPhoto) parts.ChoosePhoto();
                    else Choose(null, s => s.Background.Kind = kind, false);
                }));
            }
            return grid;
        }
    }
}
