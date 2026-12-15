using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;
using Windows.Security.Cryptography;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    /// <summary>One picture of a film in shades of gray, and the faces in it (pixels).</summary>
    sealed class FaceShot
    {
        public byte[] Gray;
        public int Width, Height;
        public List<Area> Faces = new List<Area>();
    }

    /// <summary>
    /// Finds the camera that a streamer has in a corner of the film. Windows knows faces in single pictures. The one of the
    /// player stays in its place in most of them, those of a game do not. Around it, the camera ends at a straight line
    /// that is there in every picture, and beyond which everything keeps changing. Nothing of this leaves the computer.
    /// </summary>
    static class FaceFinder
    {
        const int Shots = 12, LongSide = 1920;
        /// <summary>A face that is wider than this part of the film belongs to somebody who fills it.</summary>
        const double WidestFace = 0.2;
        /// <summary>So much is left out beside a line that was found: there the pixels of both sides are mixed.</summary>
        const double Seam = 2;

        /// <summary>When to look: spread over what is left of the recording (seconds of the recording).</summary>
        public static List<double> Moments(Project project)
        {
            TimeMap map = project.TimeMap;
            List<double> moments = new List<double>();
            for (int i = 0; i < Shots; i++) moments.Add(map.SourceTime((i + 0.5) * map.OutputDuration / Shots));
            return moments;
        }

        /// <summary>Where the camera seems to be, as fractions of the film; null if there is none. On an MTA thread.</summary>
        public static Area? Find(string path, IList<double> moments, CancellationToken cancel)
        {
            if (!IsAvailable) return null;
            List<FaceShot> shots = Take(path, moments, cancel);
            if (shots.Count > 0) Recognize(shots, cancel);
            return cancel.IsCancellationRequested ? null : Locate(shots);
        }

        /// <summary>The pictures of a film at these moments, without any faces yet.</summary>
        public static List<FaceShot> Take(string path, IList<double> moments, CancellationToken cancel)
        {
            List<FaceShot> shots = new List<FaceShot>();
            using (Gpu gpu = new Gpu())
            using (VideoReader reader = new VideoReader(gpu, path))
            using (Resampler resampler = new Resampler(gpu))
            {
                double scale = Math.Min(1, LongSide / Math.Max(reader.Width * reader.PixelAspect, reader.Height));
                int width = Math.Max(2, (int)Math.Round(reader.Width * reader.PixelAspect * scale)), height = Math.Max(2, (int)Math.Round(reader.Height * scale));
                using (Surface canvas = gpu.CreateCanvas(width, height))
                    foreach (double moment in moments)
                    {
                        if (cancel.IsCancellationRequested) break;
                        VideoPicture p = reader.At(moment);
                        if (p == null) continue;
                        resampler.Draw(p, canvas);
                        shots.Add(new FaceShot { Gray = Gray(gpu.ReadPixels(canvas)), Width = width, Height = height });
                    }
            }
            return shots;
        }

        static byte[] Gray(byte[] bgra)
        {
            byte[] gray = new byte[bgra.Length / 4];
            for (int i = 0; i < gray.Length; i++) gray[i] = (byte)(bgra[i * 4] * 19 + bgra[i * 4 + 1] * 183 + bgra[i * 4 + 2] * 54 >> 8);
            return gray;
        }

        // ------------------------------------------------------------------ Faces in single pictures

        /// <summary>Some editions of Windows have no search for faces.</summary>
        public static bool IsAvailable
        {
            get
            {
                try
                {
                    return ApiInformation.IsTypePresent("Windows.Media.FaceAnalysis.FaceDetector") && IsSupported();
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IsSupported()
        {
            return FaceDetector.IsSupported && FaceDetector.IsBitmapPixelFormatSupported(BitmapPixelFormat.Gray8);
        }

        /// <summary>Looks for the faces in every picture.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Recognize(IList<FaceShot> shots, CancellationToken cancel)
        {
            FaceDetector detector = Wait(FaceDetector.CreateAsync());
            foreach (FaceShot s in shots)
            {
                if (cancel.IsCancellationRequested) return;
                Look(detector, s, 0, 0, s.Width, s.Height, 1);
            }
            if (IsSure(shots)) return;
            // Windows makes every picture small before it looks, and then a small camera has no face any more, however many
            // pixels the film has. So it gets to see the parts of the picture as well.
            foreach (FaceShot s in shots)
                for (int part = 0; part < 9; part++)
                {
                    if (cancel.IsCancellationRequested) return;
                    Look(detector, s, part % 3 * s.Width / 4, part / 3 * s.Height / 4, s.Width / 2, s.Height / 2, 1);
                }
            if (!IsSure(shots)) LookAgain(detector, shots, cancel);
        }

        /// <summary>Looks from close by wherever a face has been seen, be it in a single picture.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LookAgain(IList<FaceShot> shots, CancellationToken cancel)
        {
            LookAgain(Wait(FaceDetector.CreateAsync()), shots, cancel);
        }

        /// <summary>Windows 10 knows far fewer faces than Windows 11, and which ones changes with their size and with how the
        /// head is turned. The few pictures in which it sees one can look all the same, so whether it is alive shows only
        /// when the others have been looked at from close by, too.</summary>
        static void LookAgain(FaceDetector detector, IList<FaceShot> shots, CancellationToken cancel)
        {
            List<KeyValuePair<Area, int>> places = new List<KeyValuePair<Area, int>>();
            foreach (FaceShot s in shots)
                foreach (Area f in s.Faces)
                {
                    if (f.Width > s.Width * WidestFace || places.Exists(p => IsSame(f, p.Key))) continue;
                    places.Add(new KeyValuePair<Area, int>(f, shots.Count(o => o.Faces.Exists(g => IsSame(g, f)))));
                }
            // What was seen more rarely than four others is most likely no face at all.
            foreach (KeyValuePair<Area, int> p in places.OrderByDescending(p => p.Value).Take(4)) LookCloser(detector, shots, p.Key, cancel);
        }

        /// <summary>The same face is in most of the pictures.</summary>
        static bool IsSure(IList<FaceShot> shots)
        {
            List<FaceShot> with;
            return Steady(shots, shots.Count * 0.7, out with).HasValue;
        }

        /// <summary>Looks for a face only around this place (pixels), in all pictures that have none there yet.</summary>
        static void LookCloser(FaceDetector detector, IList<FaceShot> shots, Area place, CancellationToken cancel)
        {
            foreach (FaceShot s in shots)
                foreach (double scale in new[] { 2, 3, 1.5, 1 })
                {
                    if (cancel.IsCancellationRequested) return;
                    if (s.Faces.Exists(f => IsSame(f, place))) break;
                    Area around = place.Inset(-place.Width * 1.5).Intersect(new Area(0, 0, s.Width, s.Height));
                    int left = (int)around.Left, top = (int)around.Top, width = (int)(around.Right - left), height = (int)(around.Bottom - top);
                    if (width > 8 && height > 8) Look(detector, s, left, top, width, height, scale);
                }
        }

        /// <summary>Shows Windows a part of a picture, enlarged by a factor.</summary>
        static void Look(FaceDetector detector, FaceShot shot, int left, int top, int width, int height, double scale)
        {
            byte[] part = shot.Gray;
            if (width < shot.Width || height < shot.Height)
            {
                part = new byte[width * height];
                for (int y = 0; y < height; y++) Buffer.BlockCopy(shot.Gray, (top + y) * shot.Width + left, part, y * width, width);
            }
            int wide = (int)(width * scale), tall = (int)(height * scale);
            if (scale != 1) part = Resize(part, width, height, wide, tall);
            using (SoftwareBitmap picture = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(part), BitmapPixelFormat.Gray8, wide, tall))
                foreach (DetectedFace f in Wait(detector.DetectFacesAsync(picture)))
                {
                    BitmapBounds b = f.FaceBox;
                    // Half a face at the edge of a part: the next part shows all of it.
                    if (b.Width < b.Height * 0.55) continue;
                    shot.Faces.Add(new Area(left + b.X / scale, top + b.Y / scale, left + (b.X + (double)b.Width) / scale, top + (b.Y + (double)b.Height) / scale));
                }
        }

        /// <summary>A gray picture in another size, its pixels mixed.</summary>
        public static byte[] Resize(byte[] gray, int width, int height, int wide, int tall)
        {
            byte[] sized = new byte[wide * tall];
            int[] lefts = new int[wide], rights = new int[wide];
            double[] shares = new double[wide];
            for (int x = 0; x < wide; x++)
            {
                double at = Math.Max(0, (x + 0.5) * width / wide - 0.5);
                lefts[x] = Math.Min(width - 1, (int)at);
                rights[x] = Math.Min(width - 1, lefts[x] + 1);
                shares[x] = at - lefts[x];
            }
            for (int y = 0; y < tall; y++)
            {
                double at = Math.Max(0, (y + 0.5) * height / tall - 0.5);
                int top = Math.Min(height - 1, (int)at), bottom = Math.Min(height - 1, top + 1);
                double share = at - top;
                for (int x = 0; x < wide; x++)
                {
                    double above = gray[top * width + lefts[x]] * (1 - shares[x]) + gray[top * width + rights[x]] * shares[x];
                    double below = gray[bottom * width + lefts[x]] * (1 - shares[x]) + gray[bottom * width + rights[x]] * shares[x];
                    sized[y * wide + x] = (byte)(above * (1 - share) + below * share + 0.5);
                }
            }
            return sized;
        }

        static T Wait<T>(IAsyncOperation<T> work)
        {
            while (work.Status == AsyncStatus.Started) Thread.Sleep(2);
            return work.GetResults();
        }

        // ------------------------------------------------------------------ The camera around a face

        /// <summary>The camera in pictures whose faces are known, as fractions.</summary>
        public static Area? Locate(IList<FaceShot> all)
        {
            List<FaceShot> shots;
            // Nobody looks into the camera all the time.
            Area? found = Steady(all, Math.Max(3, all.Count * 0.3), out shots);
            if (!found.HasValue) return null;
            int width = shots[0].Width, height = shots[0].Height;
            Area face = found.Value;

            // What is seen of a person in most cameras, for the sides at which nothing is found.
            Area usual = new Area(face.CenterX - face.Width * 1.6, face.Top - face.Height * 0.6, face.CenterX + face.Width * 1.6, face.Bottom + face.Height * 0.8);
            double[] sides = new double[4];
            // First along the face, then along all of what was found: the longer a line is, the surer.
            Area along = new Area(face.Left, face.Top, face.Right, face.Bottom + face.Height * 0.3);
            for (int round = 0; round < 2; round++)
            {
                sides[0] = Side(shots, true, -1, face.Left, face.Width * 3.5, along.Top, along.Bottom) ?? usual.Left;
                sides[1] = Side(shots, false, -1, face.Top, face.Height * 2.5, along.Left, along.Right) ?? usual.Top;
                sides[2] = Side(shots, true, 1, face.Right, face.Width * 3.5, along.Top, along.Bottom) ?? usual.Right;
                sides[3] = Side(shots, false, 1, face.Bottom, face.Height * 2.5, along.Left, along.Right) ?? usual.Bottom;
                along = new Area(sides[0], sides[1], sides[2], sides[3]).Inset(face.Width * 0.12);
            }
            Area camera = new Area(sides[0], sides[1], sides[2], sides[3]);
            double aspect = camera.Width / camera.Height;
            if (aspect < 0.5 || aspect > 2.6 || camera.Width < face.Width * 1.2 || camera.Height < face.Height * 1.2) camera = usual;
            camera = camera.Intersect(new Area(0, 0, width, height));
            return new Area(camera.Left / width, camera.Top / height, camera.Right / width, camera.Bottom / height);
        }

        static bool IsSame(Area a, Area b)
        {
            return Math.Abs(a.CenterX - b.CenterX) < b.Width * 0.7 && Math.Abs(a.CenterY - b.CenterY) < b.Height * 0.6 && a.Width < b.Width * 1.5 && a.Width > b.Width / 1.5;
        }

        /// <summary>The face that is at the same place in most pictures (its middle, in pixels), and the pictures that have it.</summary>
        /// <param name="least">In so many pictures it has to be</param>
        static Area? Steady(IList<FaceShot> all, double least, out List<FaceShot> shots)
        {
            List<Area> best = new List<Area>();
            shots = null;
            foreach (FaceShot s in all)
                foreach (Area f in s.Faces)
                {
                    if (f.Width > s.Width * WidestFace) continue;
                    List<Area> same = new List<Area>();
                    List<FaceShot> with = new List<FaceShot>();
                    foreach (FaceShot other in all)
                    {
                        int i = other.Faces.FindIndex(g => IsSame(g, f));
                        if (i < 0) continue;
                        same.Add(other.Faces[i]);
                        with.Add(other);
                    }
                    if (same.Count <= best.Count || !IsAlive(with, f)) continue;
                    best = same;
                    shots = with;
                }
            if (best.Count == 0 || best.Count < least) return null;
            return new Area(Middle(best.Select(f => f.Left)), Middle(best.Select(f => f.Top)), Middle(best.Select(f => f.Right)), Middle(best.Select(f => f.Bottom)));
        }

        /// <summary>The picture of a hero beside the map of a game is a face, too, but it never moves. Around it, the game does.</summary>
        static bool IsAlive(List<FaceShot> shots, Area box)
        {
            Area face = box.Inset(box.Width * 0.28);
            long change = 0, count = 0;
            for (int n = 0; n + 1 < shots.Count; n++)
                for (int y = Math.Max(0, (int)face.Top); y < Math.Min(shots[n].Height, face.Bottom); y += 2)
                    for (int x = Math.Max(0, (int)face.Left); x < Math.Min(shots[n].Width, face.Right); x += 2)
                    {
                        int i = y * shots[n].Width + x;
                        change += Math.Abs(shots[n].Gray[i] - shots[n + 1].Gray[i]);
                        count++;
                    }
            return count > 0 && change > count * 2;
        }

        static double Middle(IEnumerable<double> values)
        {
            List<double> sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        /// <summary>Where the camera ends on one side of the face (pixels), or null if there is no such line.</summary>
        /// <param name="isUpright">The line goes from top to bottom</param>
        /// <param name="step">-1: to the left or up, 1: to the right or down</param>
        /// <param name="from">Where the face ends on that side</param>
        /// <param name="reach">How far away the line may be</param>
        /// <param name="first">The part of the line that is looked at</param>
        static double? Side(IList<FaceShot> shots, bool isUpright, int step, double from, double reach, double first, double last)
        {
            const int difference = 9;
            int size = isUpright ? shots[0].Width : shots[0].Height, across = isUpright ? shots[0].Height : shots[0].Width, stride = shots[0].Width;
            int begin = (int)Maths.Clamp(from, 2, size - 3), room = step < 0 ? begin : size - 1 - begin, count = (int)Math.Min(reach, room - 1);
            int low = (int)Maths.Clamp(first, 0, across - 1), high = (int)Maths.Clamp(last, low + 1, across);
            bool isBorderNear = room <= reach;
            // For every place: how much of the line is there in how many pictures, and how much changes from one picture to the next.
            double[] lines = new double[Math.Max(0, count)], changes = new double[Math.Max(0, count)];
            for (int i = 0; i < count; i++)
            {
                int at = begin + step * i, there = 0, total = 0;
                long change = 0;
                for (int n = 0; n < shots.Count; n++)
                {
                    byte[] now = shots[n].Gray, next = shots[(n + 1) % shots.Count].Gray;
                    for (int k = low; k < high; k += 2)
                    {
                        int here = isUpright ? k * stride + at : at * stride + k, beside = isUpright ? 1 : stride;
                        if (Math.Abs(now[here + beside] - now[here - beside]) > difference) there++;
                        change += Math.Abs(now[here] - next[here]);
                        total++;
                    }
                }
                lines[i] = there / (double)total;
                changes[i] = change / (double)total;
            }
            double best = 0.12;
            int place = -1;
            for (int i = 2; i < count; i++)
            {
                double around = (Mean(lines, i - 10, i - 4) + Mean(lines, i + 4, i + 10)) / 2;
                double outside = Mean(changes, i + 4, i + 20), inside = Mean(changes, i - 20, i - 4);
                // A door behind somebody is a line, too. But what is beside it stands still, in a game hardly anything does.
                double score = Math.Max(0, lines[i] - around) * Math.Max(0, outside - inside - 2) / (outside + 10);
                if (score <= best) continue;
                best = score;
                place = i;
            }
            if (place >= 0) return begin + step * (place - Seam) + (step < 0 ? 1 : 0);
            return isBorderNear ? (step < 0 ? 0 : size) : (double?)null;
        }

        static double Mean(double[] values, int first, int last)
        {
            first = Math.Max(0, first);
            last = Math.Min(values.Length - 1, last);
            if (last < first) return 0;
            double sum = 0;
            for (int i = first; i <= last; i++) sum += values[i];
            return sum / (last - first + 1);
        }
    }
}
