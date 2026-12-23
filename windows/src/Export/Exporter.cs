using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Threading;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Export
{
    /// <summary>
    /// Renders the edited project to MP4 or GIF. The unfinished file lies beside the destination; a file that already
    /// exists there is only replaced once the new one is complete.
    /// </summary>
    static class Exporter
    {
        public const int GifFps = 15;
        /// <summary>The folder in that of a recording for videos of it that are to be sent, see ChatCopy.</summary>
        public const string ShareFolder = "share";
        /// <summary>So a video ends that is still being written.</summary>
        public const string Unfinished = ".kadraj-tmp";
        const double GifLongSide = 960;
        /// <summary>Exports are never larger than the recording, except that tiny ones may still grow to this.</summary>
        const double SmallestLimit = 1280;
        /// <summary>
        /// An upright video is watched on a phone, and the places that show it expect 1080 pixels across: up to there even
        /// a narrow part of the recording grows, but never beyond 1920 in height.
        /// </summary>
        const double UprightWidth = 1080, UprightLimit = 1920;

        // ------------------------------------------------------------------ Sizes (also for the export window)

        public static double LongSideOf(ExportQuality q)
        {
            return q == ExportQuality.Hd720 ? 1280 : q == ExportQuality.Fhd1080 ? 1920 : q == ExportQuality.Qhd1440 ? 2560 : 3840;
        }

        /// <summary>The file has to fit into something, see ExportSettings.SizeLimit.</summary>
        public static bool IsLimited(Project p)
        {
            return p.Export.SizeLimit > 0 && p.Export.Format != ExportFormat.Gif;
        }

        /// <summary>With a limit it is the most, and may get less.</summary>
        public static double LongSide(Project p)
        {
            double wanted = IsLimited(p) ? Fit.MostLongSide : LongSideOf(p.Export.Quality);
            if (p.Export.Format == ExportFormat.Gif) wanted = Math.Min(wanted, GifLongSide);
            Area crop = Scene.CropOf(p);
            double source = Math.Max(p.Screen.PixelWidth * crop.Width, p.Screen.PixelHeight * crop.Height);
            if (!(source > 0)) return wanted;
            double aspect = Scene.Aspect(p), limit = aspect < 1 ? Math.Min(UprightLimit, UprightWidth / aspect) : SmallestLimit;
            return Math.Min(wanted, Math.Max(limit, Math.Max(2, Math.Floor(source / 2) * 2)));
        }

        /// <summary>
        /// How wide the shown part of the recording is in its own pixels, and how wide in the exported video. Where the
        /// second is larger, pixels are made up: the video gets larger, not sharper.
        /// </summary>
        public static bool IsEnlarged(Project p, out double from, out double to)
        {
            from = Math.Round(p.Screen.PixelWidth * Scene.CropOf(p).Width);
            to = 0;
            if (!(from > 0) || p.Export.Format == ExportFormat.Gif) return false;
            int width, height;
            Scene.CanvasSize(p, LongSide(p), out width, out height);
            Arrangement a = new Arrangement(p, p.CameraStyle, width, height);
            if (!a.Screen.HasValue) return false;
            to = Math.Round(a.Screen.Value.Width);
            return to > from * 1.05;
        }

        public static int Fps(Project p)
        {
            return p.Export.Format == ExportFormat.Gif ? GifFps : p.Export.Fps > 0 ? Math.Min(p.Export.Fps, 120) : 60;
        }

        /// <summary>Average bits per second, the same as on the Mac: at 1080p60 16.5 million with H.264 and 14.5 with HEVC.</summary>
        public static double BitRate(int width, int height, int fps, VideoCodec codec)
        {
            double megapixels = width * (double)height / 1000000, rate = Math.Max(fps, 1) / 60.0;
            double h264 = (7 + 4.6 * megapixels) * Math.Pow(rate, 0.57), hevc = (8.5 + 2.9 * megapixels) * Math.Pow(rate, 0.65);
            return (codec == VideoCodec.Hevc ? Math.Min(h264, hevc) : h264) * 1000000;
        }

        /// <summary>About how many bytes the file will have. Pictures that hardly change need far less.</summary>
        public static double Estimate(Project p)
        {
            int width, height, fps = Fps(p);
            Scene.CanvasSize(p, LongSide(p), out width, out height);
            double duration = Math.Max(0, p.OutputDuration);
            if (p.Export.Format == ExportFormat.Gif) return width * (double)height * 0.1 * duration * GifFps;
            bool hasSound = p.Screen.HasSystemAudio && !p.Audio.SystemMuted || p.HasMicAudio && !p.Audio.MicMuted;
            double usual = (BitRate(width, height, fps, CodecOf(p)) * 0.75 + (hasSound ? 192000 : 0)) / 8 * duration;
            return IsLimited(p) ? Math.Min(usual, p.Export.SizeLimit * Megabyte) : usual;
        }

        static VideoCodec CodecOf(Project p)
        {
            return p.Export.Format == ExportFormat.Mp4HEVC ? VideoCodec.Hevc : VideoCodec.H264;
        }

        /// <summary>GIFs count in 1/100 s: 7, 7, 6, 7, 7, 6 ... keeps them exactly in time.</summary>
        static int GifDelay(int index)
        {
            return (int)(Math.Round((index + 1) * 100.0 / GifFps) - Math.Round(index * 100.0 / GifFps));
        }

        // ------------------------------------------------------------------ Export

        /// <summary>
        /// Writes the file and returns where it is; call on an MTA thread. Throws UserException, or OperationCanceledException
        /// after a cancel.
        /// </summary>
        /// <param name="mayReplace">Otherwise the file gets another name if there is one like it when it is finished.</param>
        /// <param name="sized">Width, height and pictures per second of the video, as soon as they are known; with a limit more than once</param>
        public static string Run(Project project, RecordingEvents events, string folder, string destination, Action<double> progress, CancellationToken cancel, bool mayReplace = true, Action<int, int, int> sized = null, bool yields = false)
        {
            Exporter.yields = yields;
            Validate(project, folder, destination, mayReplace);
            if (mayReplace && IsHeld(destination)) throw new UserException(Text.Get("Aynı adlı dosya başka bir programda açık, belki bir oynatıcıda. Orada kapat ya da başka bir ad seç."));
            string temporary = Path.Combine(Path.GetDirectoryName(destination), "~" + Guid.NewGuid().ToString("N").Substring(0, 8) + Unfinished);
            Desktop.KeepAwake(true, false);
            try
            {
                try
                {
                    if (project.Character != null) CharacterMotion.Of(project, events, folder, cancel);
                    if (project.Export.Format == ExportFormat.Gif) WriteGif(project, events, folder, temporary, progress, cancel);
                    else if (IsLimited(project)) WriteWithin(project, events, folder, temporary, progress, cancel, sized);
                    else WriteMovie(project, events, folder, temporary, null, progress, cancel, sized);
                }
                catch (UnauthorizedAccessException)
                {
                    throw new UserException(Text.Get("Seçilen klasöre yazma izni yok. Lütfen başka bir konum seçin."));
                }
                catch (Exception e)
                {
                    if (e is UserException || e is OperationCanceledException) throw;
                    throw new UserException(Text.Format("Video kodlanırken bir hata oluştu: %@", e.Message.Trim()));
                }
                cancel.ThrowIfCancellationRequested();
                return Place(temporary, destination, mayReplace);
            }
            finally
            {
                Desktop.KeepAwake(false);
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Somebody plays while this is written, see Gpu.Yield. Of the thread that writes.</summary>
        [ThreadStatic] static bool yields;

        /// <summary>How long a virus scanner or a backup may take to look at the old file, in milliseconds.</summary>
        const int Patience = 2000;

        /// <summary>A file that a program has opened cannot be replaced. Windows would only say so when all the work is done.</summary>
        static bool IsHeld(string path)
        {
            for (int waited = 0; File.Exists(path); waited += 100)
            {
                try
                {
                    new FileStream(path, FileMode.Open, FileSystemRights.Delete, FileShare.None, 1, FileOptions.None).Dispose();
                    return false;
                }
                catch (IOException)
                {
                    if (waited >= Patience) return true;
                }
                catch (UnauthorizedAccessException)
                {
                    throw new UserException(Text.Get("Seçilen klasöre yazma izni yok. Lütfen başka bir konum seçin."));
                }
                Thread.Sleep(100);
            }
            return false;
        }

        /// <summary>Gives the finished file its name, or one like it if somebody has opened the old file in the meantime.</summary>
        static string Place(string temporary, string destination, bool mayReplace)
        {
            string start = Path.Combine(Path.GetDirectoryName(destination), Path.GetFileNameWithoutExtension(destination)), path = destination;
            for (int i = 2; ; i++)
            {
                bool isOld = mayReplace && path == destination;
                try
                {
                    if (isOld || !Exists(path))
                    {
                        Files.Move(temporary, path, Patience, isOld);
                        return path;
                    }
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    // Another program may have taken the name just now.
                    if (!isOld && !Exists(path)) throw new UserException(Text.Format("Dosya seçilen yere kaydedilemedi: %@", e.Message.Trim()));
                }
                path = start + " (" + i + ")" + Path.GetExtension(destination);
            }
        }

        static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        /// <summary>As those count who allow the least: for others it is 1 048 576.</summary>
        public const long Megabyte = 1000000;

        /// <summary>Writes the film until it is not larger than allowed, see Fit.</summary>
        static void WriteWithin(Project project, RecordingEvents events, string folder, string path, Action<double> progress, CancellationToken cancel, Action<int, int, int> sized)
        {
            Fit fit;
            using (AudioMix sound = new AudioMix(project, folder)) fit = new Fit(project.Export.SizeLimit * Megabyte, project.OutputDuration, sound.HasSound, LongSide(project), Fps(project));
            double low, high, begin = 0.04;
            Try(project, events, folder, cancel, out low, out high);
            fit.Begin(low, high);
            while (true)
            {
                // Mostly the first attempt is the last one.
                double from = begin, share = (0.99 - from) * 0.7;
                bool wasGivenUp;
                double pictures = WriteMovie(project, events, folder, path, fit, delegate(double done) { progress(from + share * done); }, cancel, sized, out wasGivenUp);
                if (fit.IsDone(new FileInfo(path).Length, pictures, wasGivenUp)) return;
                begin += share;
            }
        }

        /// <summary>So long is a piece that is written to see how much there is to see (seconds), and so many there are at least and at most.</summary>
        const double PieceLength = 0.4;
        const int FewestPieces = 6, MostPieces = 24;
        /// <summary>After so many milliseconds the fewest have to be enough.</summary>
        const int TrialTime = 2500;

        /// <summary>How many bits per second the pictures need in full size, with Fit.Low and Fit.High: from short pieces that nobody keeps.</summary>
        static void Try(Project project, RecordingEvents events, string folder, CancellationToken cancel, out double low, out double high)
        {
            int width, height, fps = Fps(project), length = (int)Math.Round(PieceLength * fps), pieces = 0;
            Scene.CanvasSize(project, LongSide(project), out width, out height);
            double free = Math.Max(0, project.OutputDuration - PieceLength);
            int wanted = Math.Max(FewestPieces, (int)Math.Min(free / 3, MostPieces));
            Sum a = new Sum(length), b = new Sum(length);
            Func<int, VideoSettings> with = quality => new VideoSettings { Codec = CodecOf(project), Width = width, Height = height, Fps = fps, KeyframeInterval = length, Quality = quality };
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            using (Source source = new Source(project, events, folder, width, height))
            using (VideoEncoder first = Encoder(source.Gpu, with(Fit.Low), a.Add))
            using (VideoEncoder second = Encoder(source.Gpu, with(Fit.High), b.Add))
            {
                for (; pieces < wanted && (pieces < FewestPieces || clock.ElapsedMilliseconds < TrialTime); pieces++)
                {
                    // In this order they are spread evenly over the video, however many there will be.
                    double begin = free * ((pieces + 0.5) * 0.6180339887 % 1);
                    for (int i = 0; i < length; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        source.Draw(begin + i / (double)fps);
                        double time = (pieces * length + i) / (double)fps;
                        Encode(source.Gpu, source.Canvas, first, time, i == 0);
                        Encode(source.Gpu, source.Canvas, second, time, i == 0);
                    }
                }
                first.Finish();
                second.Finish();
            }
            low = a.Rate(fps);
            high = b.Rate(fps);
        }

        /// <summary>Adds up the bytes of short pieces that begin with a key picture each.</summary>
        sealed class Sum
        {
            readonly int length;
            double keys, others;
            int number;

            public Sum(int length)
            {
                this.length = length;
            }

            public void Add(Packet p)
            {
                if (number++ % length == 0) keys += p.Length;
                else others += p.Length;
            }

            /// <summary>Bits per second of a film like this</summary>
            public double Rate(int fps)
            {
                double pieces = Math.Max(number / (double)length, 1);
                return (keys / pieces / KeySeconds + others / (pieces * (length - 1)) * fps) * 8;
            }
        }

        /// <summary>Hands the picture that was just drawn to the encoder.</summary>
        static void Encode(Gpu gpu, Surface canvas, VideoEncoder encoder, double time, bool asKey = false)
        {
            EncoderFrame f = encoder.Rent(true);
            try
            {
                FrameRenderer.ToNv12(gpu, canvas, f.Luma, f.Chroma);
            }
            catch
            {
                encoder.Return(f);
                throw;
            }
            encoder.Encode(f, (long)Math.Round(time * 1e7), asKey);
        }

        /// <summary>Seconds from one key picture to the next in a file that has to be small. Usually it is one.</summary>
        const int KeySeconds = 2;

        static void WriteMovie(Project project, RecordingEvents events, string folder, string path, Fit fit, Action<double> progress, CancellationToken cancel, Action<int, int, int> sized)
        {
            bool wasGivenUp;
            WriteMovie(project, events, folder, path, fit, progress, cancel, sized, out wasGivenUp);
        }

        /// <summary>
        /// Writes a film that becomes a part of another one, in exactly this size; call on an MTA thread. Whatever goes wrong
        /// comes as it is, and the file is that of the caller.
        /// </summary>
        /// <param name="bitRate">Bits per second for the pictures</param>
        public static void WritePiece(Project project, RecordingEvents events, string folder, string path, int width, int height, int fps, double bitRate, Action<double> progress, CancellationToken cancel)
        {
            bool wasGivenUp;
            VideoSettings settings = new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, KeyframeInterval = fps, BitRate = bitRate };
            WriteMovie(project, events, folder, path, settings, null, progress, cancel, out wasGivenUp);
        }

        /// <returns>Bytes of the pictures; if it was given up because the file got too large: about what they would have been</returns>
        /// <param name="fit">How it has to be; null = as the user has chosen it</param>
        static double WriteMovie(Project project, RecordingEvents events, string folder, string path, Fit fit, Action<double> progress, CancellationToken cancel, Action<int, int, int> sized, out bool wasGivenUp)
        {
            int width, height, fps = fit != null ? fit.Fps : Fps(project);
            Scene.CanvasSize(project, fit != null ? fit.LongSide : LongSide(project), out width, out height);
            if (sized != null) sized(width, height, fps);
            VideoSettings settings = new VideoSettings { Codec = CodecOf(project), Width = width, Height = height, Fps = fps, KeyframeInterval = fps };
            if (fit != null)
            {
                settings.KeyframeInterval = KeySeconds * fps;
                settings.Quality = fit.Quality;
                settings.BitRate = fit.BitRate;
            }
            return WriteMovie(project, events, folder, path, settings, fit, progress, cancel, out wasGivenUp);
        }

        static double WriteMovie(Project project, RecordingEvents events, string folder, string path, VideoSettings settings, Fit fit, Action<double> progress, CancellationToken cancel, out bool wasGivenUp)
        {
            using (Source source = new Source(project, events, folder, settings.Width, settings.Height))
            using (AudioMix sound = new AudioMix(project, folder))
                return Write(source.Gpu, source.Canvas, source.Draw, sound.HasSound ? sound.Channels : 0, sound.Read, project.OutputDuration, path, settings, fit, progress, cancel, out wasGivenUp);
        }

        /// <summary>Writes a film out of whatever is drawn and heard; call on an MTA thread. What goes wrong comes as it is.</summary>
        /// <param name="draw">Draws the picture of a moment (seconds) onto the canvas; they come in their order</param>
        /// <param name="channels">0: there is no sound.</param>
        /// <param name="listen">Fills so many frames of a stereo buffer, one piece after the other</param>
        public static void Write(Gpu gpu, Surface canvas, Action<double> draw, int channels, Action<float[], int> listen, double duration, string path, VideoSettings settings, Action<double> progress, CancellationToken cancel)
        {
            bool wasGivenUp;
            Write(gpu, canvas, draw, channels, listen, duration, path, settings, null, progress, cancel, out wasGivenUp);
        }

        static double Write(Gpu gpu, Surface canvas, Action<double> draw, int channels, Action<float[], int> listen, double duration, string path, VideoSettings settings, Fit fit, Action<double> progress, CancellationToken cancel, out bool wasGivenUp)
        {
            int fps = settings.Fps, count = FrameCount(duration, fps);
            double pictures = 0;
            bool hasSound = channels > 0;
            wasGivenUp = false;
            object gate = new object();
            Mp4Writer.Track picture = null, voice = null;
            using (Mp4Writer file = Mp4Writer.Export(path, duration, fps, settings.KeyframeInterval, hasSound))
            using (VideoEncoder encoder = Encoder(gpu, settings, delegate(Packet p)
            {
                lock (gate)
                {
                    file.WriteVideo(picture, p);
                    pictures += p.Length;
                }
            }))
            {
                picture = file.AddVideo(settings.Codec, settings.Width, settings.Height);
                AudioEncoder audio = null;
                try
                {
                    long soundDone = 0, soundLength = (long)Math.Round(duration * AudioMix.Rate);
                    float[] buffer = new float[AudioMix.Rate / 4 * 2];
                    if (hasSound)
                    {
                        audio = new AudioEncoder(channels, fit != null ? fit.SoundRate : channels == 1 ? 128000 : 192000, delegate(byte[] data, long first) { lock (gate) file.WriteAudio(voice, data, first); });
                        voice = file.AddAudio(AudioEncoder.Rate, channels, audio.Configuration, AudioEncoder.Priming);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        // Sound stays half a second ahead, so that both lie side by side in the file.
                        while (audio != null && soundDone < soundLength && soundDone < (i / (double)fps + 0.5) * AudioMix.Rate)
                        {
                            int frames = (int)Math.Min(buffer.Length / 2, soundLength - soundDone);
                            listen(buffer, frames);
                            if (channels == 1) for (int k = 0; k < frames; k++) buffer[k] = buffer[k * 2];
                            audio.Write(buffer, frames);
                            soundDone += frames;
                        }
                        draw(i / (double)fps);
                        Encode(gpu, canvas, encoder, i / (double)fps);
                        progress((i + 1) / (double)count * 0.99);
                        if (fit == null) continue;
                        // A little too much is worth knowing exactly; far too much is not worth waiting for.
                        lock (gate) wasGivenUp = pictures > fit.Most * 1.3;
                        if (wasGivenUp) return pictures * count / (i + 1);
                    }
                    encoder.Finish();
                    if (audio != null) audio.Finish();
                    lock (gate) file.Finish(duration);
                }
                finally
                {
                    if (audio != null) audio.Dispose();
                }
            }
            return pictures;
        }

        /// <summary>Changes the settings to H.264 if this computer cannot write HEVC, or not in this size.</summary>
        static VideoEncoder Encoder(Gpu gpu, VideoSettings settings, Action<Packet> output)
        {
            bool isUsual = settings.BitRate == 0 && settings.Quality == 0;
            while (true)
            {
                if (isUsual) settings.BitRate = BitRate(settings.Width, settings.Height, settings.Fps, settings.Codec);
                try
                {
                    return new VideoEncoder(gpu, settings, output);
                }
                catch (NotSupportedException)
                {
                    if (settings.Codec == VideoCodec.H264) throw;
                }
                settings.Codec = VideoCodec.H264;
            }
        }

        static void WriteGif(Project project, RecordingEvents events, string folder, string path, Action<double> progress, CancellationToken cancel)
        {
            int width, height;
            Scene.CanvasSize(project, LongSide(project), out width, out height);
            int count = FrameCount(project.OutputDuration, GifFps);
            using (Source source = new Source(project, events, folder, width, height))
            using (GifWriter gif = new GifWriter(path, width, height))
            {
                for (int i = 0; i < count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    source.Draw(i / (double)GifFps);
                    gif.Write(source.Gpu.ReadPixels(source.Canvas), GifDelay(i));
                    progress((i + 1) / (double)count * 0.99);
                }
                gif.Finish();
            }
        }

        static int FrameCount(double duration, int fps)
        {
            return (int)Math.Min(Math.Max(Math.Ceiling(duration * fps - 1e-6), 1), 1e8);
        }

        /// <param name="mayReplace">Otherwise what has the same name stays, and Place finds another one.</param>
        static void Validate(Project project, string folder, string destination, bool mayReplace)
        {
            if (project.OutputDuration <= 0.01) throw new UserException(Text.Get("Dışa aktarılacak içerik yok. Zaman çizelgesinde en az bir klip bulunmalı."));
            if (!File.Exists(Path.Combine(folder, project.Screen.File)))
                throw new UserException(Text.Format("Ekran kaydı dosyası (%@) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.", project.Screen.File));
            string own = Path.GetFullPath(folder).TrimEnd('\\') + "\\", whole = Path.GetFullPath(destination);
            if (whole.StartsWith(own, StringComparison.OrdinalIgnoreCase) && !Path.GetDirectoryName(whole).Equals(own + ShareFolder, StringComparison.OrdinalIgnoreCase))
                throw new UserException(Text.Get("Bu dosya projenin kendi dosyası, üzerine yazılamaz. Başka bir ad seç."));
            if (mayReplace && Directory.Exists(destination)) throw new UserException(Text.Get("Bu adda bir klasör var. Başka bir ad seç."));
            if (mayReplace && File.Exists(destination) && (File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0)
                throw new UserException(Text.Get("Aynı adlı dosya kilitli, üzerine yazılamıyor. Başka bir ad seç."));
            if (!Directory.Exists(Path.GetDirectoryName(destination))) throw new UserException(Text.Get("Hedef klasör bulunamadı."));
        }

        /// <summary>The frames of an edited project, one after the other.</summary>
        sealed class Source : IDisposable
        {
            public readonly Gpu Gpu;
            public readonly Surface Canvas;
            readonly FrameRenderer renderer;
            readonly VideoReader screen, camera;
            readonly Scene scene;
            readonly TimeMap map;

            public Source(Project project, RecordingEvents events, string folder, int width, int height)
            {
                Gpu = new Gpu();
                try
                {
                    if (yields) Gpu.Yield();
                    renderer = new FrameRenderer(Gpu);
                    Canvas = Gpu.CreateCanvas(width, height);
                    screen = Open(folder, project.Screen.File);
                    scene = new Scene(project, events, width, height);
                    if (scene.HasCamera && project.ShowsCameraFilm) camera = Open(folder, project.Camera.File);
                    map = project.TimeMap;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            VideoReader Open(string folder, string file)
            {
                try
                {
                    return new VideoReader(Gpu, Path.Combine(folder, file));
                }
                catch (COMException e)
                {
                    throw new UserException(VideoReader.Explain(e, file));
                }
            }

            public void Draw(double outputTime)
            {
                double t = map.SourceTime(outputTime);
                renderer.Draw(scene, screen.At(t), camera != null && scene.Layouts.ShowsCamera(t) ? camera.At(t) : null, t, Canvas);
                if (Gpu.IsLost) throw new UserException(Text.Get("Ekran kartının sürücüsü yeniden başladı. Tekrar dene."));
            }

            public void Dispose()
            {
                if (screen != null) screen.Dispose();
                if (camera != null) camera.Dispose();
                if (renderer != null) renderer.Dispose();
                if (Canvas != null) Canvas.Dispose();
                Gpu.Dispose();
            }
        }
    }
}
