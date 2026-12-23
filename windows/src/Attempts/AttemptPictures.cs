using System;
using System.IO;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>Draws the film of an AttemptPlan, one picture after the other, out of the small films of the attempts.</summary>
    sealed class AttemptPictures : IDisposable
    {
        /// <summary>So much of the colours and of the light of an attempt is gone when it is over (0 ... 1).</summary>
        const double Pale = 0.9, Dim = 0.86;
        /// <summary>Many end with a flash: what is bright gets darker than what is not.</summary>
        const double Soft = 14;
        /// <summary>It flashes when it happens, for so long (seconds) and so brightly.</summary>
        const double Flash = 0.09, Bright = 0.6;

        readonly Gpu gpu;
        readonly AttemptPlan plan;
        readonly Resampler resampler;
        readonly AttemptSigns signs;
        /// <summary>The attempts that are over and will not change any more: they are drawn only once.</summary>
        readonly Surface still;
        readonly VideoReader[] films;
        VideoReader first, last;
        /// <summary>What is being drawn onto</summary>
        Surface target;

        public Surface Canvas { get; private set; }

        /// <param name="folder">Where the small films are, see AttemptFilm</param>
        public AttemptPictures(Gpu gpu, AttemptPlan plan, string folder)
        {
            this.gpu = gpu;
            this.plan = plan;
            films = new VideoReader[plan.Count];
            try
            {
                resampler = new Resampler(gpu);
                signs = new AttemptSigns(gpu, plan);
                Canvas = gpu.CreateCanvas(plan.Width, plan.Height);
                still = gpu.CreateCanvas(plan.Width, plan.Height);
                first = new VideoReader(gpu, Path.Combine(folder, "first.mp4"));
                last = new VideoReader(gpu, Path.Combine(folder, "last.mp4"));
                for (int i = 0; i < plan.Count; i++) films[i] = new VideoReader(gpu, Path.Combine(folder, AttemptFilm.NameOf(i)));
                lock (gpu.Sync)
                {
                    Begin(still);
                    Fill(plan.Whole, 0.0025, 1);
                    gpu.End();
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < films.Length; i++) Close(ref films[i]);
            Close(ref first);
            Close(ref last);
            if (signs != null) signs.Dispose();
            if (resampler != null) resampler.Dispose();
            if (still != null) still.Dispose();
            if (Canvas != null) Canvas.Dispose();
        }

        static void Close(ref VideoReader film)
        {
            if (film != null) film.Dispose();
            film = null;
        }

        /// <summary>The picture of a moment (seconds); they come in the order of the film.</summary>
        public void Draw(double t)
        {
            double shrunk = plan.Shrunk(t), grew = plan.Grew(t);
            bool hasTiles = t >= plan.Reveal && grew < 1;
            VideoPicture[] pictures = new VideoPicture[plan.Count];
            // They are decoded before the graphics card is taken.
            if (hasTiles)
                for (int i = 0; i < plan.Count; i++) if (films[i] != null) pictures[i] = films[i].At(Math.Min(t, plan.Lengths[i]));
            VideoPicture large = shrunk < 1 ? first.At(t) : t >= plan.Grow ? last.At(t - plan.Grow) : null;
            lock (gpu.Sync)
            {
                if (hasTiles)
                {
                    PutAway(t, pictures);
                    Begin(Canvas);
                    Copy(still);
                    for (int i = 0; i < plan.Count; i++) if (pictures[i] != null) Tile(i, t, pictures[i]);
                    if (grew > 0) Fill(plan.Whole, 0, 0.75 * grew);
                    signs.Counter(plan.Left(t), plan.SinceLoss(t), AttemptPlan.Ease((t - plan.Reveal - 0.35) / 0.35) * (1 - AttemptPlan.Ease((t - plan.Grow) / 0.25)));
                }
                else
                {
                    Begin(Canvas);
                    Fill(plan.Whole, 0.0025, 1);
                }
                if (large != null)
                {
                    if (shrunk < 1) Picture(large, Area.Lerp(plan.Whole, plan.Tile(0), shrunk), shrunk * plan.Gap, plan.Over(0, t));
                    else Picture(large, Area.Lerp(plan.Tile(plan.Last), plan.Whole, grew), (1 - grew) * plan.Gap, -1);
                }
                signs.Pill(0, 1 - AttemptPlan.Ease((t - plan.Reveal) / 0.2));
                signs.Pill(plan.Last, AttemptPlan.Ease((t - plan.Grown) / 0.3));
                gpu.End();
            }
            if (gpu.IsLost) throw new UserException(Text.Get("Ekran kartının sürücüsü yeniden başladı. Tekrar dene."));
        }

        void Begin(Surface s)
        {
            target = s;
            gpu.Begin(s.Target, s.Width, s.Height);
        }

        /// <param name="light">0 = black, 1 = white; linear</param>
        void Fill(Area place, double light, double opacity)
        {
            Constants c = new Constants();
            c.SetCanvas(plan.Width, plan.Height);
            c.Quad = place.ToFloat4();
            c.C = new Float4(light * opacity, light * opacity, light * opacity, opacity);
            gpu.Draw("Solid", ref c, true);
        }

        void Copy(Surface s)
        {
            Constants c = new Constants();
            c.SetCanvas(plan.Width, plan.Height);
            c.Quad = plan.Whole.ToFloat4();
            c.A = new Float4(1.0 / plan.Width, 1.0 / plan.Height, 0, 0);
            c.B = new Float4(1, 0, 0, 0);
            gpu.Draw("Copy", ref c, false, s.View);
        }

        /// <summary>Whatever is over for long enough is drawn a last time, and its film is closed.</summary>
        void PutAway(double t, VideoPicture[] pictures)
        {
            bool hasBegun = false;
            for (int i = 0; i < plan.Count; i++)
            {
                if (pictures[i] == null || plan.Over(i, t) < AttemptPlan.Fading) continue;
                if (!hasBegun) Begin(still);
                hasBegun = true;
                Tile(i, t, pictures[i]);
                pictures[i] = null;
            }
            if (!hasBegun) return;
            gpu.End();
            for (int i = 0; i < plan.Count; i++) if (pictures[i] == null) Close(ref films[i]);
        }

        void Tile(int i, double t, VideoPicture picture)
        {
            double over = plan.Over(i, t);
            Area tile = plan.Tile(i);
            Picture(picture, tile, plan.Gap, over);
            signs.Number(i, tile, over < 0 ? 1 : 1 - 0.6 * AttemptPlan.Ease(over / AttemptPlan.Fading));
        }

        /// <param name="over">How long ago the attempt has ended (seconds)</param>
        void Picture(VideoPicture picture, Area place, double gap, double over)
        {
            Area frame = place.Inset(gap);
            Resampling r = new Resampling(new Area(0, 0, picture.VisibleWidth, picture.VisibleHeight), place, false, plan.Width, plan.Height, frame);
            if (!r.IsVisible) return;
            // The first pass has a target of its own.
            resampler.Rows(r, picture, 0);
            Begin(target);
            Constants c = new Constants();
            c.SetCanvas(plan.Width, plan.Height);
            double gone = over < 0 ? 0 : AttemptPlan.Ease(over / AttemptPlan.Fading);
            c.E = new Float4(Pale * gone, 1 - Dim * gone, Soft * gone, 0);
            resampler.Columns(ref c, r, 0, gap * 2, 1, gone > 0 ? "FadedColumns" : "Columns");
            if (over >= 0 && over < Flash) Fill(frame, 1, Bright * (1 - over / Flash));
        }
    }
}
