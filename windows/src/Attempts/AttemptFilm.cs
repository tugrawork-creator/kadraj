using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.Attempts
{
    /// <summary>
    /// Makes the film of an AttemptPlan. A film that shows sixty places of a recording at once cannot be read from that
    /// recording. So every attempt is first written as a small film of its own, as large as its tile, and the first and the
    /// last one also as they are seen large. These lie side by side in a folder that is gone afterwards.
    /// </summary>
    static class AttemptFilm
    {
        /// <summary>Bits for each pixel of a small film. It is written a second time, so it has more than one needs to look at it.</summary>
        const double TileBits = 0.35;
        const double LeastTileRate = 500000;
        /// <summary>The film is so large at most (pixels on its long side).</summary>
        const double LongSide = 1920;
        /// <summary>So much stays free on the disk (bytes).</summary>
        const long Reserve = 1L << 30;
        /// <summary>How long a second of the finished film takes, compared to one of an attempt</summary>
        const double Weight = 3;

        /// <summary>The recording as it is written here, and how large and how fluent that film is</summary>
        public static Project Shape(Project recording, out int width, out int height, out int fps)
        {
            Project p = Json.Copy(recording);
            p.Export.Format = ExportFormat.Mp4H264;
            p.Export.Quality = ExportQuality.Fhd1080;
            p.Export.SizeLimit = 0;
            // A margin around every tile would be the loudest thing in the picture.
            p.Style.Padding = p.Style.CornerRadius = p.Style.ShadowOpacity = 0;
            Scene.CanvasSize(p, Math.Min(LongSide, Exporter.LongSide(p)), out width, out height);
            fps = Math.Min(60, Exporter.Fps(p));
            return p;
        }

        /// <summary>Makes it and puts it into the library, as a film of its own. MTA threads. Throws UserException, or OperationCanceledException.</summary>
        public static Project Make(Project recording, RecordingEvents events, string folder, IList<Attempt> attempts, string library, Action<double> progress, CancellationToken cancel)
        {
            const double share = 0.98;
            string place = Path.Combine(library, Guid.NewGuid().ToString().ToUpperInvariant() + ProjectStore.Unfinished);
            Desktop.KeepAwake(true, false);
            try
            {
                Directory.CreateDirectory(place);
                string film = Path.Combine(place, "film.mp4");
                Write(recording, events, folder, attempts, place, film, done => progress(done * share), cancel);
                return FilmImport.Run(film, library, cancel, done => progress(share + (1 - share) * done), Text.Format("%@: Bin Deneme", recording.Name)).Project;
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException(UserException.Describe(e, Text.Get("Film hazırlanamadı.")));
            }
            catch (IOException e)
            {
                throw new UserException(UserException.Describe(e, Text.Get("Film hazırlanamadı.")));
            }
            catch (COMException e)
            {
                throw new UserException(Text.Format("Video kodlanırken bir hata oluştu: %@", e.Message.Trim()));
            }
            finally
            {
                Desktop.KeepAwake(false);
                RecordingFolder.RemoveFolder(place);
            }
        }

        /// <summary>The film alone; what goes wrong comes as it is.</summary>
        /// <param name="place">An empty folder for what is needed on the way</param>
        public static AttemptPlan Write(Project recording, RecordingEvents events, string folder, IList<Attempt> attempts, string place, string path, Action<double> progress, CancellationToken cancel)
        {
            int width, height, fps;
            Project shaped = Shape(recording, out width, out height, out fps);
            AttemptPlan plan = new AttemptPlan(attempts.Select(a => a.Length), width, height, attempts[0].Number);
            double tileRate = Math.Max(LeastTileRate, TileBits * plan.TileWidth * plan.TileHeight * fps), largeRate = 1.5 * Exporter.BitRate(width, height, fps, VideoCodec.H264);
            double opening = Math.Min(plan.Reveal + AttemptPlan.Shrinking, plan.Lengths[0]), closing = plan.End - plan.Grow, all = plan.Lengths.Sum();
            CheckRoom(place, (all * (tileRate + 192000) + (opening + closing) * largeRate + plan.End * largeRate) / 8);
            if (shaped.Character != null) CharacterMotion.Of(shaped, events, folder, cancel);

            double work = all + opening + closing + plan.End * Weight, done = 0;
            Action<int, double, double, string, bool> piece = delegate(int i, double from, double until, string name, bool isLarge)
            {
                double before = done;
                Exporter.WritePiece(attempts[i].PieceOf(shaped, from, until), events, folder, Path.Combine(place, name), isLarge ? width : plan.TileWidth, isLarge ? height : plan.TileHeight, fps,
                    isLarge ? largeRate : tileRate, k => progress((before + k * (until - from)) / work), cancel);
                done += until - from;
            };
            for (int i = 0; i < plan.Count; i++) piece(i, 0, plan.Lengths[i], NameOf(i), false);
            piece(0, 0, opening, "first.mp4", true);
            piece(plan.Last, plan.Grow, plan.End, "last.mp4", true);

            using (Gpu gpu = new Gpu())
            using (AttemptPictures pictures = new AttemptPictures(gpu, plan, place))
            using (AttemptSound sound = new AttemptSound(plan, Enumerable.Range(0, plan.Count).Select(i => Path.Combine(place, NameOf(i)))))
            {
                VideoSettings settings = new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, KeyframeInterval = fps };
                Exporter.Write(gpu, pictures.Canvas, pictures.Draw, sound.HasSound ? 2 : 0, sound.Read, plan.End, path, settings, k => progress((done + k * plan.End * Weight) / work), cancel);
            }
            return plan;
        }

        internal static string NameOf(int attempt)
        {
            return attempt + ".mp4";
        }

        static void CheckRoom(string folder, double needed)
        {
            long free = Desktop.FreeSpace(folder);
            if (free >= 0 && free < needed + Reserve)
                throw new UserException(Text.Format("Diskte yeterli yer yok: %@ boş yer gerekiyor, şu anda %@ var.", Format.Bytes((long)needed + Reserve), Format.Bytes(free)));
        }
    }
}
