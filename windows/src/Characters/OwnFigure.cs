using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>
    /// A character that has no body: it is up to five pictures that the user has drawn. Nothing about them is changed. They only
    /// breathe, lean and jump as if they were made of jelly. All of them are cut to the part in which one of them shows anything,
    /// so nothing moves when one takes the place of another.
    /// </summary>
    sealed class OwnFigure : Figure
    {
        /// <summary>No side of a picture is longer (pixels).</summary>
        public const int Largest = 1600;
        /// <summary>Copies are made half as large again and again until they are smaller than twice this.</summary>
        const int Smallest = 16;

        /// <summary>A picture in one size: rows of BGRA bytes as the graphics card wants them, light multiplied with opacity.</summary>
        public sealed class Sheet
        {
            public int Width, Height;
            public byte[] Pixels;
        }

        /// <summary>A picture as it was read: opacity separate. X and Y: where it lies on the first one.</summary>
        sealed class Raster
        {
            public int Width, Height, X, Y;
            public byte[] Pixels;
        }

        readonly string[][] files;
        readonly bool isFlipped;
        readonly Sheet[][] sheets = new Sheet[OwnPictures.Faces][];

        /// <summary>The part of a sheet in which something is seen (fractions). Around it there is some room, but not where the drawing was cut off.</summary>
        Area seen;
        int width, height;
        /// <summary>The drawing goes on beyond this side: it has to end where something else ends, too.</summary>
        bool isCutBeside, isCutAbove;
        public bool IsCutBelow { get; private set; }
        /// <summary>How far its feet are apart from its middle, in parts of its height</summary>
        double foot;

        /// <param name="files">For each OwnFace where the picture may lie, the best place first; null: there is none.</param>
        OwnFigure(string[][] files, bool isFlipped)
        {
            this.files = files;
            this.isFlipped = isFlipped;
            Shader = "Picture";
            VertexShader = "PictureVertex";
            Looks = Cards;
        }

        // ------------------------------------------------------------------ Who is there

        static readonly Dictionary<string, WeakReference> known = new Dictionary<string, WeakReference>();
        /// <summary>The newest ones stay a while (ms), even if nobody needs them right now: somebody is choosing one.</summary>
        static readonly OwnFigure[] newest = new OwnFigure[3];
        const int Stay = 15000;
        static readonly Timer leaving = new Timer(delegate { lock (known) Array.Clear(newest, 0, newest.Length); });
        static int next;

        /// <summary>The same pictures are read once, for everybody. Any thread, and at once: GetReady reads them.</summary>
        /// <param name="folder">That of the recording: they may lie there if they are not in OwnCharacters.Folder. Null: there is none.</param>
        public static OwnFigure Of(OwnPictures own, string folder)
        {
            string everywhere = "|" + own.IsFlipped + "|" + string.Join("|", own.Files), here = OwnCharacters.Folder + "|" + folder + everywhere;
            lock (known)
            {
                OwnFigure figure = Known(here);
                if (figure != null) return figure;
                // What is in the user's own list is the same for all recordings.
                everywhere = OwnCharacters.Folder + "|" + everywhere;
                bool isShared = here != everywhere && OwnCharacters.HasAll(own);
                if (isShared) figure = Known(everywhere);
                if (figure == null)
                {
                    foreach (string gone in known.Where(p => !p.Value.IsAlive).Select(p => p.Key).ToList()) known.Remove(gone);
                    figure = new OwnFigure(own.Files.Select(name => OwnCharacters.PlacesOf(name, folder)).ToArray(), own.IsFlipped);
                    if (isShared) known[everywhere] = new WeakReference(figure);
                }
                known[here] = new WeakReference(figure);
                leaving.Change(Stay, Timeout.Infinite);
                return newest[next++ % newest.Length] = figure;
            }
        }

        /// <summary>This picture is another one than before, or is there again. Those who have it are read anew.</summary>
        /// <param name="name">Of the file</param>
        public static void Forget(string name)
        {
            lock (known) foreach (string key in known.Keys.Where(k => k.Contains(name)).ToList()) known.Remove(key);
        }

        static OwnFigure Known(string key)
        {
            WeakReference there;
            return known.TryGetValue(key, out there) ? (OwnFigure)there.Target : null;
        }

        /// <summary>The cards that they can have behind them</summary>
        public static readonly Colouring[] Cards =
        {
            new Colouring { Name = Text.Get("Gece"), Word = "night", Top = Rgba.Hex(0x3A3F78), Bottom = Rgba.Hex(0x1B1D3A) },
            new Colouring { Name = Text.Get("Mor"), Word = "purple", Top = Rgba.Hex(0xA98BF5), Bottom = Rgba.Hex(0x6440C4) },
            new Colouring { Name = Text.Get("Pembe"), Word = "pink", Top = Rgba.Hex(0xFFB2D0), Bottom = Rgba.Hex(0xE8619A) },
            new Colouring { Name = Text.Get("Nane"), Word = "mint", Top = Rgba.Hex(0xA6EBD3), Bottom = Rgba.Hex(0x3FB593) },
            new Colouring { Name = Text.Get("Gri"), Word = "grey", Top = Rgba.Hex(0x9AA3B5), Bottom = Rgba.Hex(0x555D70) }
        };

        // ------------------------------------------------------------------ What is seen

        /// <summary>None of its pictures could be read. Everything here only means something after GetReady.</summary>
        public bool IsEmpty { get { return width == 0; } }
        /// <summary>It fills its place like a photo and is cut off there on all sides: nothing of it is transparent where a head would look out.</summary>
        public bool IsPhoto { get { return isCutAbove; } }

        /// <summary>For tests and for the interface: is there a picture of its own for this?</summary>
        public bool Has(OwnFace face)
        {
            return sheets[(int)face] != null;
        }

        /// <summary>Which picture belongs to a pose. If there is none for it, the next best one does.</summary>
        public OwnFace FaceOf(CharacterPose pose)
        {
            bool speaks = pose.Speaks > 0.5, blinks = pose.LeftLid + pose.RightLid > 1;
            foreach (OwnFace face in new[] { pose.Wonder > 0.5 ? OwnFace.Shouting : OwnFace.Quiet, speaks && blinks ? OwnFace.SpeakingBlinking : OwnFace.Quiet,
                speaks || pose.Wonder > 0.5 ? OwnFace.Speaking : OwnFace.Quiet, blinks ? OwnFace.Blinking : OwnFace.Quiet })
                if (face != OwnFace.Quiet && sheets[(int)face] != null) return face;
            return (OwnFace)Math.Max(0, Array.FindIndex(sheets, s => s != null));
        }

        /// <summary>The smallest size that does for a picture that is drawn so high (pixels): the higher the number, the smaller it is.</summary>
        public int SizeFor(double drawn)
        {
            Sheet[] sizes = sheets.First(s => s != null);
            int i = sizes.Length - 1;
            while (i > 0 && sizes[i].Height < drawn * 0.98) i--;
            return i;
        }

        /// <summary>One of the pictures in this size, and in all smaller ones.</summary>
        public Surface Upload(Gpu gpu, OwnFace face, int size)
        {
            List<Sheet> sizes = sheets[(int)face].Skip(size).ToList();
            return gpu.CreatePicture(sizes.Select(s => s.Pixels).ToList(), sizes[0].Width, sizes[0].Height);
        }

        /// <summary>Where something is seen, if the whole sheet lies there.</summary>
        public Area SeenIn(Area sheet)
        {
            return new Area(sheet.Left + seen.Left * sheet.Width, sheet.Top + seen.Top * sheet.Height, sheet.Left + seen.Right * sheet.Width, sheet.Top + seen.Bottom * sheet.Height);
        }

        /// <summary>Where a whole sheet lies if the character looks out of a card, or stands in its place without one.</summary>
        /// <param name="above">The room above the card that there is</param>
        public Area Fit(Area card, double radius, double above, bool hasCard)
        {
            double w = seen.Width * width, h = seen.Height * height, k, floor = card.Bottom;
            if (isCutAbove)
            {
                // It ends with the card on all sides, a little beyond it: it moves. If something has to go, then rather below.
                k = 1.06 * Math.Max(card.Height / h, isCutBeside ? card.Width / w : 0);
                floor += (h * k - card.Height) * 0.6;
            }
            else
            {
                double lift = 0;
                for (int i = 0; ; i++)
                {
                    double high = card.Height - lift;
                    k = Math.Min(Math.Min(high * 1.12, high + above) / h, card.Width * (hasCard ? 0.98 : 1.25) / w);
                    if (i == 2 || !hasCard || IsCutBelow) break;
                    // Where the edge is round it is higher at its feet.
                    double beside = foot * h * k - (card.Width / 2 - radius);
                    lift = beside > 0 ? radius - Math.Sqrt(Math.Max(0, radius * radius - beside * beside)) : 0;
                }
                // Where it was cut off at its sides nobody should see that.
                if (hasCard && isCutBeside) k = Math.Max(k, Math.Min(1.04 * card.Width / w, 1.3 * card.Height / h));
                floor -= lift;
            }
            double left = card.CenterX - w * k / 2 - seen.Left * width * k, bottom = floor + (1 - seen.Bottom) * height * k;
            return new Area(left, bottom - height * k, left + width * k, bottom);
        }

        // ------------------------------------------------------------------ Reading

        protected override void Build()
        {
            MakeGrid();
            Raster[] all = new Raster[files.Length];
            int first = Array.FindIndex(files, f => f != null);
            for (; first >= 0 && first < files.Length && (all[first] = Read(files[first], null)) == null; first++) { }
            if (first < 0 || first == files.Length) return;
            Quietly.For(files.Length, 1, i =>
            {
                if (i != first) all[i] = Read(files[i], all[first]);
            });

            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            for (int i = 0; i < all.Length; i++)
            {
                int l, t, r, b;
                if (all[i] == null) continue;
                if (!See(all[i], out l, out t, out r, out b))
                {
                    all[i] = null;
                    continue;
                }
                left = Math.Min(left, l + all[i].X);
                top = Math.Min(top, t + all[i].Y);
                right = Math.Max(right, r + all[i].X);
                bottom = Math.Max(bottom, b + all[i].Y);
            }
            Raster one = all[first] ?? all.FirstOrDefault(r => r != null);
            if (one == null) return;

            // Where much of it reaches the edge in one piece it was cut off there. Feet are two pieces, and hair is thin.
            int w = right - left, h = bottom - top;
            isCutAbove = Widest(one, 0, 0, 1, 0) > 0.25 * w;
            IsCutBelow = Widest(one, 0, one.Height - 1, 1, 0) > 0.33 * w;
            bool isCutLeft = Widest(one, 0, 0, 0, 1) > 0.12 * h, isCutRight = Widest(one, one.Width - 1, 0, 0, 1) > 0.12 * h;
            isCutBeside = isCutLeft || isCutRight;
            foot = Feet(one, bottom - one.Y, (left + right) / 2.0 - one.X, (int)Math.Ceiling(h * 0.06)) / h;

            // Some room around it: so its edges stay soft in every size.
            int room = Math.Max(2, (int)Math.Ceiling(0.016 * Math.Max(w, h)));
            int x = left - (isCutLeft ? 0 : room), y = top - (isCutAbove ? 0 : room), wide = right + (isCutRight ? 0 : room) - x, high = bottom + (IsCutBelow ? 0 : room) - y;
            seen = new Area((left - x) / (double)wide, (top - y) / (double)high, (right - x) / (double)wide, (bottom - y) / (double)high);
            Quietly.For(all.Length, 1, i =>
            {
                if (all[i] == null) return;
                List<Sheet> sizes = new List<Sheet> { Cut(all[i], x, y, wide, high) };
                while (Math.Max(sizes.Last().Width, sizes.Last().Height) >= 2 * Smallest) sizes.Add(Halve(sizes.Last()));
                sheets[i] = sizes.ToArray();
            });
            width = wide;
            height = high;
        }

        /// <param name="like">If it has the same shape as this one it gets the same size. Otherwise it stands on the same floor, in the middle.</param>
        Raster Read(string[] places, Raster like)
        {
            BitmapSource b = OwnCharacters.Open(places, Largest, false);
            if (b == null) return null;
            Raster r = Of(b);
            if (isFlipped) Flip(r);
            Enlarge(r);
            if (like == null) return r;
            if ((r.Width != like.Width || r.Height != like.Height) && Math.Abs(Math.Log((double)r.Width * like.Height / ((double)r.Height * like.Width))) < 0.015)
                r = Of(Pictures.Sized(BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgra32, null, r.Pixels, r.Width * 4), like.Width, like.Height));
            r.X = (like.Width - r.Width) / 2;
            r.Y = like.Height - r.Height;
            return r;
        }

        static Raster Of(BitmapSource b)
        {
            Raster r = new Raster { Width = b.PixelWidth, Height = b.PixelHeight, Pixels = new byte[b.PixelWidth * b.PixelHeight * 4] };
            b.CopyPixels(r.Pixels, r.Width * 4, 0);
            return r;
        }

        static unsafe void Flip(Raster r)
        {
            fixed (byte* bytes = r.Pixels)
                for (int y = 0; y < r.Height; y++)
                    for (uint* a = (uint*)bytes + y * r.Width, b = a + r.Width - 1; a < b; a++, b--)
                    {
                        uint c = *a;
                        *a = *b;
                        *b = c;
                    }
        }

        /// <summary>
        /// Drawings of few and large pixels stay as they are meant: each pixel becomes a square of them, instead of a blur. They
        /// have few colours, and nothing in them is half transparent.
        /// </summary>
        static unsafe void Enlarge(Raster r)
        {
            const int small = 256, enough = 1024, mostColours = 256;
            int k = enough / Math.Max(r.Width, r.Height);
            if (Math.Max(r.Width, r.Height) > small) return;
            HashSet<uint> colours = new HashSet<uint>();
            byte[] large = new byte[r.Width * k * r.Height * k * 4];
            fixed (byte* source = r.Pixels, target = large)
            {
                for (int i = 0; i < r.Width * r.Height; i++)
                {
                    uint c = ((uint*)source)[i], opacity = c >> 24;
                    if (opacity == 0) continue;
                    if (opacity < 255 || colours.Add(c) && colours.Count > mostColours) return;
                }
                for (int y = 0; y < r.Height * k; y++)
                    for (int x = 0; x < r.Width * k; x++) ((uint*)target)[y * r.Width * k + x] = ((uint*)source)[y / k * r.Width + x / k];
            }
            r.Width *= k;
            r.Height *= k;
            r.Pixels = large;
        }

        /// <summary>The part in which anything is seen. False: nothing is.</summary>
        static bool See(Raster r, out int left, out int top, out int right, out int bottom)
        {
            const int faint = 12;
            left = top = int.MaxValue;
            right = bottom = 0;
            for (int y = 0; y < r.Height; y++)
            {
                int row = y * r.Width * 4 + 3, from = 0, to = r.Width - 1;
                while (from < r.Width && r.Pixels[row + from * 4] <= faint) from++;
                if (from == r.Width) continue;
                while (r.Pixels[row + to * 4] <= faint) to--;
                top = Math.Min(top, y);
                bottom = y + 1;
                left = Math.Min(left, from);
                right = Math.Max(right, to + 1);
            }
            return right > left;
        }

        /// <summary>
        /// How much of it reaches this edge in one piece (pixels). Those who cut somebody out like to leave a little room there, so
        /// what lies close to the edge counts as well.
        /// </summary>
        /// <param name="x">Where the edge begins, and in which direction it goes from there</param>
        static int Widest(Raster r, int x, int y, int stepX, int stepY)
        {
            int widest = 0, deep = 1 + (int)(0.012 * (stepX > 0 ? r.Height : r.Width)), length = stepX > 0 ? r.Width : r.Height;
            for (int d = 0; d < deep; d++)
            {
                int column = stepX > 0 ? 0 : x == 0 ? d : x - d, row = stepX > 0 ? (y == 0 ? d : y - d) : 0, run = 0;
                for (int i = 0; i < length; i++)
                {
                    run = r.Pixels[((row + i * stepY) * r.Width + column + i * stepX) * 4 + 3] >= 128 ? run + 1 : 0;
                    widest = Math.Max(widest, run);
                }
            }
            return widest;
        }

        /// <summary>The largest distance from its middle in its lowest rows</summary>
        static double Feet(Raster r, int bottom, double middle, int rows)
        {
            double most = 0;
            for (int y = Math.Max(0, bottom - rows); y < Math.Min(bottom, r.Height); y++)
                for (int x = 0; x < r.Width; x++)
                    if (r.Pixels[(y * r.Width + x) * 4 + 3] >= 128) most = Math.Max(most, Math.Abs(x + 0.5 - middle));
            return most;
        }

        // Light is counted in 65535 steps while it is multiplied and mixed.
        static readonly int[] light = Enumerable.Range(0, 256).Select(i => (int)Math.Round(65535 * (i <= 10 ? i / 255.0 / 12.92 : Math.Pow((i / 255.0 + 0.055) / 1.055, 2.4)))).ToArray();
        static readonly byte[] stored = Enumerable.Range(0, 16384).Select(i => (byte)Math.Round(255 * Stored((i + 0.5) / 16384))).ToArray();

        static double Stored(double c)
        {
            return c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        }

        static unsafe Sheet Cut(Raster r, int x, int y, int wide, int high)
        {
            Sheet s = new Sheet { Width = wide, Height = high, Pixels = new byte[wide * high * 4] };
            x -= r.X;
            y -= r.Y;
            int from = Math.Max(0, -x), to = Math.Min(wide, r.Width - x);
            fixed (byte* source = r.Pixels, target = s.Pixels)
                for (int row = Math.Max(0, -y); row < Math.Min(high, r.Height - y); row++)
                {
                    byte* p = source + ((row + y) * r.Width + from + x) * 4, q = target + (row * wide + from) * 4;
                    for (int i = from; i < to; i++, p += 4, q += 4)
                    {
                        int a = q[3] = p[3];
                        if (a == 0) continue;
                        for (int k = 0; k < 3; k++) q[k] = a == 255 ? p[k] : stored[light[p[k]] * a / 255 >> 2];
                    }
                }
            return s;
        }

        static unsafe Sheet Halve(Sheet s)
        {
            Sheet half = new Sheet { Width = Math.Max(1, s.Width / 2), Height = Math.Max(1, s.Height / 2) };
            half.Pixels = new byte[half.Width * half.Height * 4];
            int right = s.Width > 1 ? 4 : 0, below = s.Height > 1 ? s.Width * 4 : 0;
            fixed (byte* source = s.Pixels, target = half.Pixels)
                for (int y = 0; y < half.Height; y++)
                {
                    byte* p = source + y * 2 * s.Width * 4, q = target + y * half.Width * 4;
                    for (int x = 0; x < half.Width; x++, p += 8, q += 4)
                    {
                        for (int k = 0; k < 3; k++) q[k] = stored[light[p[k]] + light[p[k + right]] + light[p[k + below]] + light[p[k + right + below]] >> 4];
                        q[3] = (byte)(p[3] + p[3 + right] + p[3 + below] + p[3 + right + below] + 2 >> 2);
                    }
                }
            return half;
        }

        // ------------------------------------------------------------------ What bends

        const int Columns = 10, Rows = 16;

        /// <summary>Rectangles between -0.5 and 0.5 from left to right and 0 and 1 from bottom to top. The shader puts them where they belong.</summary>
        void MakeGrid()
        {
            float[] points = new float[(Columns + 1) * (Rows + 1) * SolidMesh.Stride];
            int[] corners = new int[Columns * Rows * 6];
            for (int y = 0, at = 0; y <= Rows; y++)
                for (int x = 0; x <= Columns; x++, at += SolidMesh.Stride)
                {
                    points[at] = x / (float)Columns - 0.5f;
                    points[at + 1] = y / (float)Rows;
                }
            for (int y = 0, at = 0; y < Rows; y++)
                for (int x = 0; x < Columns; x++)
                {
                    int a = y * (Columns + 1) + x, b = a + 1, c = a + Columns + 1, d = c + 1;
                    foreach (int corner in new[] { a, b, d, a, d, c }) corners[at++] = corner;
                }
            Put(points, corners, corners.Length);
        }
    }
}
