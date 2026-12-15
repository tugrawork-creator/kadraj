using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Kadraj.Claude;
using Kadraj.Editor;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --face-test: the face above, the game below. First the rules, then a film that has a "camera" in its corner, as
    /// streams do, drawn and looked at pixel by pixel. Nothing is seen or heard of it.
    /// </summary>
    static class FaceTest
    {
        /// <summary>Where the film has its camera: red on the left, yellow on the right.</summary>
        static readonly Area Corner = new Area(0.01, 0.72, 0.19, 0.96);
        const int Width = 1280, Height = 720;
        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static bool Near(double a, double b, double tolerance = 1e-6)
        {
            return Math.Abs(a - b) <= tolerance;
        }

        static bool IsSame(Crop a, Crop b)
        {
            return a != null && b != null && Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Width, b.Width) && Near(a.Height, b.Height);
        }

        static string Say(Crop c)
        {
            return c == null ? "tamamı" : c.X.ToString("0.0000") + " " + c.Y.ToString("0.0000") + " " + c.Width.ToString("0.0000") + " " + c.Height.ToString("0.0000");
        }

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            Rules();
            Frames();
            using (Gpu gpu = new Gpu())
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                Drawn(gpu, folder);
                Search(gpu, folder);
            }
            Plans();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static Project WithCamera(int width, int height)
        {
            Project p = Project.New("Deneme", 4, new ScreenSource { PixelWidth = 1920, PixelHeight = 1080 }, new CameraSource { PixelWidth = width, PixelHeight = height });
            p.Style.Padding = 0.08;
            p.Style.CornerRadius = 18;
            return p;
        }

        /// <summary>What an edit does after each change.</summary>
        static void Change(Project p, Action<Project> change)
        {
            Project before = Json.Copy(p);
            change(p);
            EditorModel.Normalize(p, before);
        }

        /// <summary>Camera and screen cover the whole canvas, one above the other or beside each other.</summary>
        static bool IsFull(Project p, int width, int height)
        {
            Arrangement a = new Arrangement(p, p.CameraStyle, width, height);
            if (!a.Screen.HasValue || !a.Camera.HasValue) return false;
            Area s = a.Screen.Value, c = a.Camera.Value;
            return Near(s.Width * s.Height + c.Width * c.Height, width * (double)height, width + height) && s.Intersect(c).IsEmpty;
        }

        // ------------------------------------------------------------------ Rules

        static void Rules()
        {
            Console.WriteLine("Kurallar");
            Project p = WithCamera(1280, 720);
            Check(!Arrangement.IsStacked(p) && Arrangement.PlaceAspect(p) == null, "baştan: kaydın biçimi, doldurulacak bir yer yok");
            Change(p, Arrangement.Stack);
            Check(Arrangement.IsStacked(p) && IsFull(p, 1080, 1920) && Near(p.CameraStyle.Share, 0.35) && p.Style.Padding == 0, "yüz üstte, oyun altta: tuval dolu, kırpma " + Say(p.Crop));
            Check(Near(p.Crop.Height, 1) && Near(p.Crop.X + p.Crop.Width / 2, 0.5) && Near(p.Crop.Width * 1920 / 1080, 1080 / 1248.0, 1e-4), "oyunun ortası, bütün yüksekliğiyle");
            double full = p.Crop.Width;

            // The camera gets more, less and more again: no gap ever, and nothing is lost on the way.
            bool isAlways = true;
            foreach (double share in new[] { 0.36, 0.45, 0.6, 0.33, 0.4, 0.35 })
            {
                Change(p, x => x.CameraStyle.Share = share);
                isAlways &= IsFull(p, 1080, 1920) && IsFull(p, 405, 720) && Arrangement.IsStacked(p);
            }
            Check(isAlways && Near(p.Crop.Width, full), "kameranın payı değiştikçe oyun yerini dolduruyor; geri gelince kırpma eskisi gibi: " + Say(p.Crop));
            Change(p, x => Arrangement.SetAspect(x, AspectRatio.Square));
            // There the camera would be a strip if it went from edge to edge; the game does.
            Check(Arrangement.IsFilled(p) && new Arrangement(p, p.CameraStyle, 1080, 1080).Screen.Value.Width == 1080 && p.CameraStyle.Side == CameraSide.Top, "kare tuvalde oyun yerini yine dolduruyor: " + Say(p.Crop));
            Change(p, x => Arrangement.SetAspect(x, AspectRatio.Landscape16x9));
            Check(IsFull(p, 1920, 1080) && p.CameraStyle.Side == CameraSide.Left, "yatayda kamera yana geçti, yine dolu: " + Say(p.Crop));
            Change(p, x => Arrangement.SetAspect(x, AspectRatio.Portrait9x16));
            Change(p, x => x.CameraStyle.Visible = false);
            Check(Arrangement.IsFilled(p) && Near(p.Crop.Width, 0.31640625), "kamera kapanınca oyun tuvalin tamamını dolduruyor: " + Say(p.Crop));

            // A wide video shows everything, so nothing is left of what was chosen; whoever turns back wants it again.
            Project chosen = Json.Copy(p);
            chosen.Crop = new Crop { X = 0.65, Y = 0, Width = p.Crop.Width, Height = 1 };
            Project wide = Json.Copy(chosen);
            Arrangement.SetAspect(wide, AspectRatio.Landscape16x9);
            EditorModel.Normalize(wide, chosen, chosen);
            Project back = Json.Copy(wide);
            Arrangement.SetAspect(back, AspectRatio.Portrait9x16);
            EditorModel.Normalize(back, wide, chosen);
            Check(wide.Crop == null && IsSame(chosen.Crop, back.Crop), "yataya çevirip geri dönünce seçilen yer yine orada: " + Say(back.Crop));

            // A part that the user has chosen stays the middle, and as large as it was.
            p = WithCamera(1280, 720);
            Change(p, Arrangement.Stack);
            Change(p, x => x.Crop = new Crop { X = 0.6, Y = 0.3, Width = full / 2, Height = 0.5 });
            Check(Arrangement.IsFilled(p), "seçilen yarı boy bölüm de dolduruyor");
            Change(p, x => x.CameraStyle.Share = 0.5);
            Check(IsFull(p, 1080, 1920) && Near(p.Crop.Height, 0.5) && Near(p.Crop.X + p.Crop.Width / 2, 0.6 + full / 4, 1e-6), "pay değişince ortası ve büyütmesi aynı: " + Say(p.Crop));
            Change(p, x => x.Crop = new Crop { X = 0, Y = 0, Width = 0.5, Height = 1 });
            Crop own = p.Crop;
            Change(p, x => x.CameraStyle.Share = 0.4);
            Check(Json.Same(own, p.Crop) && !Arrangement.IsFilled(p), "başka biçimde kırpılmış kayda dokunulmuyor");
            Change(p, Arrangement.Stack);
            Check(IsFull(p, 1080, 1920) && p.Crop.X >= 0 && p.Crop.X + p.Crop.Width <= 0.5 + 1e-9, "dizilince kırpılmış bölümün içinden: " + Say(p.Crop));

            foreach (int[] size in new[] { new[] { 1280, 720, 35 }, new[] { 640, 480, 42 }, new[] { 720, 720, 45 }, new[] { 720, 1280, 45 } })
            {
                p = WithCamera(size[0], size[1]);
                Change(p, Arrangement.Stack);
                Check(IsFull(p, 1080, 1920) && Near(p.CameraStyle.Share, size[2] / 100.0, 0.003), size[0] + "x" + size[1] + " kamera: payı " + p.CameraStyle.Share.ToString("0.000"));
            }

            // Looks that were saved like this do the same to the next recording.
            p = WithCamera(1280, 720);
            Change(p, Arrangement.Stack);
            SavedStyle look = Json.To<SavedStyle>(Json.Parse(Json.Write(Json.From(SavedStyle.Of(p, "Klip")))));
            Project next = WithCamera(1280, 720);
            Change(next, look.ApplyTo);
            Check(look.IsFilled && Arrangement.IsStacked(next) && Json.Same(next.Crop, p.Crop), "kaydedilen stil yeni kaydı da aynı diziyor");
            Project again = Json.Copy(next);
            Change(again, look.ApplyTo);
            next = WithCamera(1280, 720);
            next.CameraStyle.Visible = false;
            Change(next, x => Arrangement.SetAspect(x, AspectRatio.Portrait9x16));
            Change(next, x => x.Crop = Arrangement.CropToCanvas(x));
            double narrow = next.Crop.Width;
            Change(next, look.ApplyTo);
            Check(Json.Same(again.Crop, p.Crop) && narrow < 0.32 && IsSame(next.Crop, p.Crop), "aynı stil bir daha uygulanınca ya da dar bir kırpmanın üstüne gelince daha fazla kırpmıyor: " + Say(next.Crop));
            Check(!SavedStyle.Of(WithCamera(1280, 720), "Düz").IsFilled, "kırpılmamış kaydın stilinde kırpma yok");
        }

        static void Frames()
        {
            Console.WriteLine("Biçimini koruyan çerçeve");
            const double ratio = 0.6, smallest = EditorModel.SmallestCrop;
            Random random = new Random(5);
            bool isInside = true, isShaped = true, isHeld = true, isLarge = true;
            for (int i = 0; i < 20000; i++)
            {
                double w = 0.05 + random.NextDouble() * 0.5, h = w / ratio;
                if (h > 1) continue;
                double x = random.NextDouble() * (1 - w), y = random.NextDouble() * (1 - h);
                Area from = new Area(x, y, x + w, y + h);
                Grip grip = new Grip { X = random.Next(3) - 1, Y = random.Next(3) - 1 };
                grip.IsBody = grip.X == 0 && grip.Y == 0;
                Area to = grip.DragInShape(from, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, smallest, ratio);
                isInside &= to.Left > -1e-9 && to.Top > -1e-9 && to.Right < 1 + 1e-9 && to.Bottom < 1 + 1e-9;
                isShaped &= Near(to.Width / to.Height, ratio, 1e-6);
                isHeld &= (grip.X >= 0 || Near(to.Right, from.Right, 1e-9)) && (grip.X <= 0 || Near(to.Left, from.Left, 1e-9)) && (grip.Y >= 0 || Near(to.Bottom, from.Bottom, 1e-9)) && (grip.Y <= 0 || Near(to.Top, from.Top, 1e-9));
                isLarge &= to.Width >= smallest - 1e-9 && to.Height >= smallest - 1e-9;
            }
            Check(isInside && isShaped && isHeld && isLarge, "20000 sürükleme: içeride " + isInside + ", biçimi aynı " + isShaped + ", karşı kenar yerinde " + isHeld + ", yeterince büyük " + isLarge);
        }

        // ------------------------------------------------------------------ Pictures

        static readonly byte[] Red = { 200, 30, 30 }, Yellow = { 225, 200, 40 }, Green = { 20, 130, 45 }, Blue = { 25, 45, 170 };

        /// <summary>The game is green in the middle and blue at the sides. Its camera sits in the lower left corner.</summary>
        static byte[] Film()
        {
            byte[] p = new byte[Width * Height * 4];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    double u = (x + 0.5) / Width, v = (y + 0.5) / Height;
                    byte[] c = Corner.Contains(u, v) ? (u < Corner.CenterX ? Red : Yellow) : u > 0.2 && u < 0.8 ? Green : Blue;
                    int i = (y * Width + x) * 4;
                    p[i] = c[2];
                    p[i + 1] = c[1];
                    p[i + 2] = c[0];
                    p[i + 3] = 255;
                }
            return p;
        }

        static void Write(Gpu gpu, string path)
        {
            byte[] film = Film();
            Write(gpu, path, Width, Height, 60, n => film);
        }

        internal static void Write(Gpu gpu, string path, int width, int height, int count, Func<int, byte[]> draw)
        {
            const int fps = 30;
            object gate = new object();
            using (Mp4Writer file = Mp4Writer.Export(path, count / (double)fps, fps, fps, false))
            {
                Mp4Writer.Track track = file.AddVideo(VideoCodec.H264, width, height);
                using (FrameRenderer renderer = new FrameRenderer(gpu))
                using (VideoEncoder video = new VideoEncoder(gpu, new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, BitRate = 8e6 }, delegate(Packet p) { lock (gate) file.WriteVideo(track, p); }))
                {
                    byte[] last = null;
                    Surface picture = null;
                    try
                    {
                        for (int n = 0; n < count; n++)
                        {
                            byte[] now = draw(n);
                            if (now != last)
                            {
                                if (picture != null) picture.Dispose();
                                picture = gpu.CreatePicture(last = now, width, height);
                            }
                            EncoderFrame f = video.Rent(true);
                            lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                            video.Encode(f, n * 10000000L / fps);
                        }
                    }
                    finally
                    {
                        if (picture != null) picture.Dispose();
                    }
                    video.Finish();
                }
                file.Finish(count / (double)fps);
            }
        }

        static bool Is(byte[] pixels, int at, byte[] colour)
        {
            return Math.Abs(pixels[at] - colour[2]) < 14 && Math.Abs(pixels[at + 1] - colour[1]) < 14 && Math.Abs(pixels[at + 2] - colour[0]) < 14;
        }

        /// <summary>How much of an area (pixels) has this colour, 0 ... 1. A few pixels at its edges may be mixed.</summary>
        static double Part(byte[] pixels, int width, Area area, byte[] colour)
        {
            int count = 0, right = 0;
            Area inner = area.Inset(3);
            for (int y = (int)inner.Top; y < (int)inner.Bottom; y++)
                for (int x = (int)inner.Left; x < (int)inner.Right; x++)
                {
                    count++;
                    if (Is(pixels, (y * width + x) * 4, colour)) right++;
                }
            return count == 0 ? 0 : right / (double)count;
        }

        /// <summary>All of an area, except for where the edges of the film's colours have become soft.</summary>
        const double All = 0.96;

        static byte[] Draw(Project p, string folder, double longSide, out int width, out int height, string name, double time = 1)
        {
            using (Painter painter = new Painter(p, new RecordingEvents(), folder, longSide))
            {
                System.Windows.Media.Imaging.BitmapSource picture = painter.At(time);
                Pictures.Save(picture, Path.Combine(folder, name + ".png"));
                width = picture.PixelWidth;
                height = picture.PixelHeight;
                byte[] pixels = new byte[width * 4 * height];
                picture.CopyPixels(pixels, width * 4, 0);
                return pixels;
            }
        }

        static void Drawn(Gpu gpu, string folder)
        {
            Console.WriteLine("Yüzü görüntünün içinde olan film");
            Write(gpu, Path.Combine(folder, "film.mp4"));
            Project p = Project.New("Yayın", 2, new ScreenSource { File = "film.mp4", PixelWidth = Width, PixelHeight = Height, Kind = ScreenSource.FilmKind }, null);
            p.CameraStyle.Visible = false;
            p.Style.Padding = 0;
            Check(!p.HasCameraVideo && Json.Same(Project.FromText(p.ToText()), p), "yüzü bilinmeyen filmde kamera yok");
            p.Face = Corner.ToCrop();
            Change(p, Arrangement.Stack);
            Project read = Project.FromText(p.ToText());
            Check(p.HasCameraVideo && p.IsFaceInFilm && !p.HasCameraFilm && Json.Same(read, p) && read.Face != null, "yüzün yeri projeyle kaydediliyor: " + Say(read.Face));

            int width, height;
            byte[] pixels = Draw(p, folder, 960, out width, out height, "stacked");
            int camera = (int)Math.Round(height * p.CameraStyle.Share);
            double red = Part(pixels, width, new Area(0, 0, width / 2, camera), Red), yellow = Part(pixels, width, new Area(width / 2, 0, width, camera), Yellow), green = Part(pixels, width, new Area(0, camera, width, height), Green);
            Check(width == 540 && height == 960 && red > All && yellow > All && green > 0.999,
                width + "x" + height + ": üstte yüz, aynalanmamış (" + red.ToString("0.000") + ", " + yellow.ToString("0.000") + "), altta yalnızca oyun (" + green.ToString("0.000") + ")");

            // What is covered in the film is covered wherever the film is seen.
            Change(p, x => x.Masks.Add(new Mask { Start = 0, End = 2, X = 0.06, Y = 0.7, Width = 0.08, Height = 0.3, Kind = MaskKind.Cover }));
            pixels = Draw(p, folder, 960, out width, out height, "covered");
            Area hidden = new Area(width * (0.05 / 0.18), 0, width * (0.13 / 0.18), camera);
            Check(Part(pixels, width, hidden, Red) == 0 && Part(pixels, width, hidden, Yellow) == 0 && Part(pixels, width, new Area(0, 0, hidden.Left, camera), Red) > All, "kapatılan yer yüzün görüntüsünde de kapalı");
            int w, h;
            byte[] alone = Draw(Sheet.CameraOnly(p), folder, 960, out w, out h, "camera-only");
            Check(Part(alone, w, new Area(w * 0.35, 0, w * 0.65, h), Red) == 0 && Part(alone, w, new Area(w * 0.35, 0, w * 0.65, h), Yellow) == 0, "Claude kameraya bakınca da kapalı");
            byte[] whole = Draw(Sheet.ScreenOnly(p, null), folder, 960, out w, out h, "screen-only");
            Check(Part(whole, w, new Area(w * 0.25, 0, w * 0.75, h), Green) > 0.99 && Part(whole, w, new Area(w * 0.82, 0, w, h), Blue) > 0.99, "ekrana bakınca filmin tamamı");

            // The other layouts take the face, too.
            p.Masks.Clear();
            Change(p, x => x.CameraStyle.Layout = LayoutKind.Camera);
            pixels = Draw(p, folder, 960, out width, out height, "full");
            Check(Part(pixels, width, new Area(0, 0, width / 2, height), Red) > All && Part(pixels, width, new Area(width / 2, 0, width, height), Yellow) > All, "yalnızca kamera: yüz bütün tuvalde");
            Change(p, x => { x.CameraStyle.Layout = LayoutKind.Bubble; x.CameraStyle.Shape = CameraShape.Square; x.CameraStyle.Corner = ScreenCorner.TopRight; x.CameraStyle.Shadow = false; });
            pixels = Draw(p, folder, 960, out width, out height, "bubble");
            Area bubble = new Arrangement(p, p.CameraStyle, width, height).Camera.Value;
            Check(Part(pixels, width, new Area(bubble.Left, bubble.Top, bubble.CenterX, bubble.Bottom), Red) > All && Part(pixels, width, new Area(bubble.CenterX, bubble.Top, bubble.Right, bubble.Bottom), Yellow) > All, "köşede balon olarak");
            Fading(p, folder, bubble);
            p.Face = null;
            pixels = Draw(p, folder, 960, out width, out height, "none");
            Check(!p.HasCameraVideo && Part(pixels, width, bubble, Red) == 0, "yüzün yeri kaldırılınca kamera da yok");
        }

        /// <summary>
        /// While a camera fades, what covers a part of it does too, as one picture with it: a cover that stays would lie there
        /// without a camera, and one that fades by itself would let through what it hides.
        /// </summary>
        static void Fading(Project p, string folder, Area bubble)
        {
            p = Json.Copy(p);
            Change(p, x =>
            {
                x.Masks.Add(new Mask { Start = 0, End = 2, X = 0.06, Y = 0.7, Width = 0.08, Height = 0.3, Kind = MaskKind.Cover });
                x.Layouts.Add(new LayoutPart { Start = 1, End = 2, Layout = LayoutKind.Screen });
                x.CameraStyle.Transition = 0.6;
            });
            const double half = 1.3;
            int width, height;
            byte[] before = Draw(p, folder, 960, out width, out height, "fade-before", 0.5), pixels = Draw(p, folder, 960, out width, out height, "fade-half", half), after = Draw(p, folder, 960, out width, out height, "fade-after", 1.8);
            double opacity = new Scene(p, new RecordingEvents(), width, height).PoseAt(half).CameraOpacity;
            int x0 = (int)bubble.CenterX, y0 = (int)bubble.CenterY;
            double worst = 0;
            for (int y = y0 - 20; y < y0 + 20; y++)
                for (int x = x0 - 20; x < x0 + 20; x++)
                    for (int i = (y * width + x) * 4, k = 0; k < 3; k++)
                        worst = Math.Max(worst, Math.Abs(pixels[i + k] - Mixed(after[i + k], before[i + k], opacity)));
            Check(opacity > 0.2 && opacity < 0.8 && worst <= 4, "kamera solarken üstündeki kapatma da onunla soluyor (" + opacity.ToString("0.00") + ", en çok " + worst.ToString("0.0") + " fark)");
        }

        /// <summary>What is seen of one value (sRGB) through another: light is mixed, not its numbers.</summary>
        static double Mixed(byte below, byte above, double opacity)
        {
            double light = Light(below) * (1 - opacity) + Light(above) * opacity;
            return 255 * (light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055);
        }

        static double Light(byte value)
        {
            double v = value / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        // ------------------------------------------------------------------ Finding the camera

        /// <summary>How much two places have in common: 1 = they are the same.</summary>
        static double Common(Area a, Area b)
        {
            Area both = a.Intersect(b);
            double common = both.IsEmpty ? 0 : both.Width * both.Height;
            return common / (a.Width * a.Height + b.Width * b.Height - common);
        }

        static byte[] Gray(byte[] p)
        {
            byte[] gray = new byte[p.Length / 4];
            for (int i = 0; i < gray.Length; i++) gray[i] = (byte)(p[i * 4] * 19 + p[i * 4 + 1] * 183 + p[i * 4 + 2] * 54 >> 8);
            return gray;
        }

        static List<FaceShot> Shots(StreamPictures stream, List<Area> faces)
        {
            List<FaceShot> shots = new List<FaceShot>();
            for (int n = 0; n < 12; n++)
            {
                shots.Add(new FaceShot { Gray = Gray(stream.Draw(n)), Width = stream.Width, Height = stream.Height });
                if (stream.HasCamera) faces.Add(stream.Face);
            }
            return shots;
        }

        static string Say(Area? a)
        {
            return a.HasValue ? Say(a.Value.ToCrop()) : "yok";
        }

        static System.Drawing.Rectangle Box(int x, int y, int width, int height)
        {
            return new System.Drawing.Rectangle(x, y, width, height);
        }

        static void Search(Gpu gpu, string folder)
        {
            // Not every Windows knows faces. The rules for what is around one can be tested all the same.
            bool knowsFaces = FaceFinder.IsAvailable;
            Console.WriteLine("Kamerayı kendisi bulmak" + (knowsFaces ? "" : " (bu Windows yüz tanımıyor)"));
            Dictionary<string, StreamPictures> streams = new Dictionary<string, StreamPictures>
            {
                { "sol alt köşede", new StreamPictures { Seed = 1, Camera = Box(0, 810, 480, 270) } },
                { "sağ üstte, oyunda da bir yüz var", new StreamPictures { Seed = 2, Camera = Box(1500, 40, 380, 285), HasOtherFace = true } },
                { "çerçeveli", new StreamPictures { Seed = 5, Camera = Box(1540, 700, 340, 340), Border = 6 } },
                { "küçük, oyunun kahramanı yanında duruyor", new StreamPictures { Seed = 4, Camera = Box(24, 900, 268, 150), HasPortrait = true } },
                { "arka planı kesilmiş", new StreamPictures { Seed = 9, Camera = Box(1400, 640, 480, 420), IsCutOut = true } }
            };
            foreach (KeyValuePair<string, StreamPictures> s in streams)
            {
                List<Area> faces = new List<Area>();
                List<FaceShot> shots = Shots(s.Value, faces);
                // Without a border around it nobody can say where it ends.
                double least = s.Value.IsCutOut ? 0.4 : 0.92;
                for (int n = 0; n < shots.Count; n++) shots[n].Faces.Add(faces[n]);
                Area? found = FaceFinder.Locate(shots);
                Check(found.HasValue && Common(found.Value, s.Value.Place) > least, s.Key + ", yüzün yeri söylenince: " + Say(found));
                if (!knowsFaces) continue;
                foreach (FaceShot shot in shots) shot.Faces.Clear();
                FaceFinder.Recognize(shots, System.Threading.CancellationToken.None);
                found = FaceFinder.Locate(shots);
                Check(found.HasValue && Common(found.Value, s.Value.Place) > least, s.Key + ": " + Say(found) + ", yüz görülen görüntü " + Seen(shots, s.Value.Place));
            }
            List<FaceShot> without = Shots(new StreamPictures { Seed = 3, HasCamera = false, HasOtherFace = true, HasPortrait = true }, null);
            for (int n = 0; n < without.Count; n++) without[n].Faces.Add(new Area(900, 860, 1010, 990));
            Check(!FaceFinder.Locate(without).HasValue, "hiç kıpırdamayan bir yüz kamera sayılmıyor");
            if (!knowsFaces) return;
            foreach (FaceShot shot in without) shot.Faces.Clear();
            FaceFinder.Recognize(without, System.Threading.CancellationToken.None);
            Check(!FaceFinder.Locate(without).HasValue, "kamera yoksa bulunmuyor");

            // A film in which the camera changes its place. What counts is the part that is left of it.
            StreamPictures first = new StreamPictures { Seed = 6, Width = Width, Height = Height, Camera = Box(0, 540, 320, 180) }, then = new StreamPictures { Seed = 6, Width = Width, Height = Height, Camera = Box(930, 20, 330, 220) };
            string path = Path.Combine(folder, "yayın.mp4");
            Dictionary<int, byte[]> drawn = new Dictionary<int, byte[]>();
            Write(gpu, path, Width, Height, 240, delegate(int n)
            {
                int picture = n / 12;
                if (!drawn.ContainsKey(picture)) drawn[picture] = (picture < 10 ? first : then).Draw(picture);
                return drawn[picture];
            });
            Project p = Project.New("Yayın", 8, new ScreenSource { File = "yayın.mp4", PixelWidth = Width, PixelHeight = Height, Kind = ScreenSource.FilmKind }, null);
            foreach (StreamPictures place in new[] { first, then })
            {
                p.Clips[0].SourceStart = place == first ? 0 : 4;
                p.Clips[0].SourceEnd = p.Clips[0].SourceStart + 4;
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                Area? found = FaceFinder.Find(path, FaceFinder.Moments(p), System.Threading.CancellationToken.None);
                Check(found.HasValue && Common(found.Value, place.Place) > 0.92, "filmin " + (place == first ? "ilk" : "ikinci") + " yarısında: " + Say(found) + ", " + clock.ElapsedMilliseconds + " ms");
                FromOnePicture(FaceFinder.Take(path, FaceFinder.Moments(p), System.Threading.CancellationToken.None), place.Place);
                WhatHelps(FaceFinder.Take(path, FaceFinder.Moments(p), System.Threading.CancellationToken.None), place.Place);
            }
            Check(!FaceFinder.Find(path, FaceFinder.Moments(p), new System.Threading.CancellationToken(true)).HasValue, "vazgeçilince aranmıyor");
        }

        /// <summary>In how many pictures a face is seen where the camera is.</summary>
        static string Seen(List<FaceShot> shots, Area camera)
        {
            int count = 0;
            foreach (FaceShot s in shots)
                if (s.Faces.Exists(f => IsIn(f, s, camera))) count++;
            return count + "/" + shots.Count;
        }

        static bool IsIn(Area face, FaceShot shot, Area camera)
        {
            return face.CenterX / shot.Width > camera.Left && face.CenterX / shot.Width < camera.Right && face.CenterY / shot.Height > camera.Top && face.CenterY / shot.Height < camera.Bottom;
        }

        /// <summary>Older editions of Windows know fewer faces. In which size do they see them?</summary>
        static void WhatHelps(List<FaceShot> shots, Area camera)
        {
            string told = "";
            foreach (double scale in new[] { 0.5, 0.75, 1, 1.5, 2, 3 })
            {
                List<FaceShot> sized = shots.ConvertAll(s => Sized(s, scale));
                FaceFinder.Recognize(sized, System.Threading.CancellationToken.None);
                told += "  x" + scale.ToString("0.##", CultureInfo.InvariantCulture) + " " + Seen(sized, camera);
            }
            Console.WriteLine("         yüz görülen görüntüler, büyüklüğe göre:" + told);
        }

        static FaceShot Sized(FaceShot shot, double scale)
        {
            int width = (int)(shot.Width * scale), height = (int)(shot.Height * scale);
            return new FaceShot { Width = width, Height = height, Gray = FaceFinder.Resize(shot.Gray, shot.Width, shot.Height, width, height) };
        }

        /// <summary>An older Windows knows the face in a picture or two. From there it has to get to the camera, and so has
        /// every other Windows that is told only as much.</summary>
        static void FromOnePicture(List<FaceShot> shots, Area camera)
        {
            FaceFinder.Recognize(shots, System.Threading.CancellationToken.None);
            FaceShot one = shots.Find(s => s.Faces.Exists(f => IsIn(f, s, camera)));
            foreach (FaceShot s in shots) s.Faces.RemoveAll(f => s != one || !IsIn(f, s, camera));
            FaceFinder.LookAgain(shots, System.Threading.CancellationToken.None);
            Area? found = FaceFinder.Locate(shots);
            Check(found.HasValue && Common(found.Value, camera) > 0.92, "yüz tek görüntüde tanınınca da bulunuyor: " + Say(found) + ", yüz görülen görüntü " + Seen(shots, camera));
        }

        // ------------------------------------------------------------------ Claude

        static EditPlan Plan(Project p, string wanted, out string refusal)
        {
            EditPlan plan = new EditPlan(p, new RecordingEvents(), new Arguments((Dictionary<string, object>)Json.Parse(wanted)));
            refusal = null;
            try
            {
                plan.Apply(new List<Guid>(), () => null);
            }
            catch (UserException e)
            {
                refusal = e.Message;
            }
            return plan;
        }

        static void Plans()
        {
            Console.WriteLine("Claude");
            const string face = "\"face\": {\"left\": 0.01, \"top\": 0.72, \"right\": 0.19, \"bottom\": 0.96}";
            Project p = Project.New("Yayın", 2, new ScreenSource { File = "film.mp4", PixelWidth = Width, PixelHeight = Height, Kind = ScreenSource.FilmKind }, null);
            p.CameraStyle.Visible = false;
            string refusal;
            EditPlan plan = Plan(Json.Copy(p), "{\"camera\": {\"view\": \"beside\"}}", out refusal);
            Check(refusal != null && refusal.Contains("say with face where"), "kamera yokken yüzün yerini soruyor");
            Project q = Json.Copy(p);
            plan = Plan(q, "{" + face + "}", out refusal);
            Check(refusal == null && q.IsFaceInFilm && plan.Notes.Exists(n => n.Contains("the camera is hidden")), "yalnızca yüz: kameranın gizli olduğunu söylüyor");
            q = Json.Copy(p);
            plan = Plan(q, "{\"shape\": \"9:16\", " + face + ", \"camera\": {\"view\": \"beside\", \"side\": \"top\", \"share\": 0.4}, \"frame\": {\"margin\": 0}, \"fill\": true}", out refusal);
            Check(refusal == null && Arrangement.IsStacked(q) && IsFull(q, 1080, 1920) && plan.Notes.Count == 0, "tek istekle yüz üstte, oyun altta: " + (refusal ?? Say(q.Crop)));
            string told = Digest.Edit(q, new RecordingEvents());
            Check(told.Contains("face: left 0.01, top 0.72, right 0.19, bottom 0.96") && told.Contains("which fills its place") && !told.Contains("fill only"), "düzenleme böyle anlatılıyor:\n" + told);
            double before = q.Crop.Width;
            plan = Plan(q, "{\"camera\": {\"share\": 0.5}, \"fill\": true}", out refusal);
            Check(refusal == null && IsFull(q, 1080, 1920) && Near(q.Crop.Height, 1) && q.Crop.Width > before, "pay sonradan değişince yeniden, bütün kayıttan: " + Say(q.Crop));
            q = Json.Copy(p);
            plan = Plan(q, "{\"fill\": true}", out refusal);
            Check(refusal == null && q.Crop == null && plan.Notes.Exists(n => n.StartsWith("fill changes nothing")), "doldurulacak yer yoksa söylüyor");
            q = WithCamera(1280, 720);
            plan = Plan(q, "{" + face + "}", out refusal);
            Check(refusal != null && refusal.Contains("a picture of its own"), "kendi filmi olan kamerada yüz istenmiyor");
        }
    }
}
