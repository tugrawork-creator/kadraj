using System;
using System.Collections.Generic;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Paints over what a stream must not show. A cover is made of the colours around it and of nothing else: not one point of
    /// what lies under it is looked at, so nothing can be made out of it. For one thread.
    /// </summary>
    sealed class ShieldPainter : IDisposable
    {
        /// <summary>So many cells from top to bottom carry the colours around.</summary>
        const int Rows = 9;
        /// <summary>A cover is so many points of the mask larger than its place, on each side.</summary>
        const int Margin = 2;
        /// <summary>So much of the colours of a cover stays from one picture to the next: it is meant to be calm.</summary>
        const double Calm = 0.9;
        readonly Gpu gpu;
        /// <summary>Its brightness is the mask: half as wide and high as the picture, like the colours of one.</summary>
        VideoPicture mask;
        /// <summary>For each of the two planes of a picture: the means of what is seen, and two in turn for the cover.</summary>
        readonly Surface[] seen = new Surface[2], filled = new Surface[4];
        int columns, width, height, turn;
        /// <summary>For each of the two planes: the means of the tiles.</summary>
        readonly Surface[] tiles = new Surface[2];

        /// <summary>Takes a moment the first time: not while somebody waits for the graphics card.</summary>
        public ShieldPainter(Gpu gpu)
        {
            this.gpu = gpu;
            foreach (string shader in new[] { "HiddenPlace", "SeenCells", "FilledCells", "Hidden", "TileCells", "Unread" }) Gpu.Prepare(shader);
        }

        /// <summary>Paints over these places of a picture that was made with targets. False: there was nothing to paint over.</summary>
        /// <param name="hidden">In fractions of the picture</param>
        public bool Cover(VideoPicture picture, IList<Area> hidden)
        {
            lock (gpu.Sync)
            {
                if (mask == null || width != picture.Width || height != picture.Height) Make(picture);
                List<Area> places = new List<Area>();
                foreach (Area a in hidden)
                {
                    // Whole points of the mask, and more all around: a picture that was made smaller is mixed of both sides at
                    // an edge, and its colours are mixed once more.
                    Area p = new Area(Math.Floor(a.Left * mask.Width) - Margin, Math.Floor(a.Top * mask.Height) - Margin, Math.Ceiling(a.Right * mask.Width) + Margin, Math.Ceiling(a.Bottom * mask.Height) + Margin)
                        .Intersect(new Area(0, 0, mask.Width, mask.Height));
                    if (!p.IsEmpty) places.Add(p);
                }
                if (places.Count == 0) return false;
                Constants c = new Constants();
                gpu.Begin(mask.LumaTarget, mask.Width, mask.Height);
                c.SetCanvas(mask.Width, mask.Height);
                c.Quad = new Float4(0, 0, mask.Width, mask.Height);
                gpu.Draw("HiddenPlace", ref c, false);
                c.A.X = 1;
                foreach (Area p in places)
                {
                    c.Quad = p.ToFloat4();
                    gpu.Draw("HiddenPlace", ref c, false);
                }
                turn ^= 1;
                for (int plane = 0; plane < 2; plane++)
                {
                    int each = 2 - plane;       // points of the plane for one of the mask
                    int w = mask.Width * each, h = mask.Height * each;
                    IntPtr view = plane == 0 ? picture.Luma : picture.Chroma, target = plane == 0 ? picture.LumaTarget : picture.ChromaTarget;
                    c = new Constants();
                    c.SetCanvas(columns, Rows);
                    c.Quad = new Float4(0, 0, columns, Rows);
                    c.A = new Float4(w / (double)columns, h / (double)Rows, each, 0);
                    gpu.Begin(seen[plane].Target, columns, Rows);
                    gpu.Draw("SeenCells", ref c, false, view, mask.Luma);
                    c.A = new Float4(columns, Rows, Calm, plane);
                    Surface now = filled[2 * plane + turn], before = filled[2 * plane + (turn ^ 1)];
                    gpu.Begin(now.Target, columns, Rows);
                    gpu.Draw("FilledCells", ref c, false, seen[plane].View, before.View);
                    gpu.Begin(target, w, h);
                    c.SetCanvas(w, h);
                    c.A = new Float4(columns / (double)w, Rows / (double)h, columns - 1, Rows - 1);
                    c.B = new Float4(each, plane, mask.Width - 1, mask.Height - 1);
                    foreach (Area p in places)
                    {
                        c.Quad = new Float4(p.Left * each, p.Top * each, p.Right * each, p.Bottom * each);
                        gpu.Draw("Hidden", ref c, false, now.View, mask.Luma);
                    }
                }
                gpu.End();
                return true;
            }
        }

        /// <summary>Blurs tiles of a picture so much that nobody can read what stands there.</summary>
        /// <param name="isCovered">This picture was covered in part right before: the covers stay as they are.</param>
        public void Blur(VideoPicture picture, Fog fog, bool isCovered)
        {
            int across = fog.Columns, down = fog.Rows;
            int left = across, top = down, right = -1, bottom = -1;
            byte[] marks = new byte[across * down * 4];
            for (int y = 0; y < down; y++)
                for (int x = 0; x < across; x++)
                {
                    if (!fog.Tiles[y * across + x]) continue;
                    for (int i = 0; i < 4; i++) marks[(y * across + x) * 4 + i] = 255;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            if (right < 0) return;
            lock (gpu.Sync)
                using (Surface marked = gpu.CreatePicture(marks, across, down))
                {
                    for (int plane = 0; plane < 2; plane++)
                    {
                        if (tiles[plane] != null && (tiles[plane].Width != across || tiles[plane].Height != down))
                        {
                            tiles[plane].Dispose();
                            tiles[plane] = null;
                        }
                        if (tiles[plane] == null) tiles[plane] = gpu.CreateFloatSurface(across, down);
                        int w = plane == 0 ? picture.Width : picture.Width / 2, h = plane == 0 ? picture.Height : picture.Height / 2;
                        double wide = fog.Width * w, high = fog.Height * h;
                        Constants c = new Constants();
                        c.SetCanvas(across, down);
                        c.Quad = new Float4(0, 0, across, down);
                        c.A = new Float4(wide, high, w - 1, h - 1);
                        gpu.Begin(tiles[plane].Target, across, down);
                        gpu.Draw("TileCells", ref c, false, plane == 0 ? picture.Luma : picture.Chroma, marked.View);
                        gpu.Begin(plane == 0 ? picture.LumaTarget : picture.ChromaTarget, w, h);
                        c.SetCanvas(w, h);
                        c.Quad = new Area((left - 1) * wide, (top - 1) * high, (right + 2) * wide, (bottom + 2) * high).Outward().Intersect(new Area(0, 0, w, h)).ToFloat4();
                        c.A = new Float4(1 / wide, 1 / high, across, down);
                        c.B = isCovered ? new Float4(2 - plane, 1, mask.Width - 1, mask.Height - 1) : new Float4();
                        gpu.Draw("Unread", ref c, true, tiles[plane].View, isCovered ? mask.Luma : IntPtr.Zero);
                    }
                    gpu.End();
                }
        }

        void Make(VideoPicture picture)
        {
            Dispose();
            width = picture.Width;
            height = picture.Height;
            mask = new VideoPicture(gpu, Math.Max(2, width / 2), Math.Max(2, height / 2), targets: true);
            columns = (int)Maths.Clamp(Math.Round(Rows * width / (double)height), 3, 40);
            for (int i = 0; i < seen.Length; i++) seen[i] = gpu.CreateFloatSurface(columns, Rows);
            for (int i = 0; i < filled.Length; i++) filled[i] = gpu.CreateFloatSurface(columns, Rows);
            Constants c = new Constants();
            c.SetCanvas(columns, Rows);
            c.Quad = new Float4(0, 0, columns, Rows);
            foreach (Surface s in filled)
            {
                gpu.Begin(s.Target, columns, Rows);
                gpu.Draw("HiddenPlace", ref c, false);
            }
            gpu.End();
        }

        public void Dispose()
        {
            if (mask != null) mask.Dispose();
            mask = null;
            foreach (Surface[] all in new[] { seen, filled, tiles })
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null) all[i].Dispose();
                    all[i] = null;
                }
        }
    }
}
