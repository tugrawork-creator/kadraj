using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>The shape of a clip</summary>
    enum ClipShape
    {
        /// <summary>That of the recording</summary>
        Same,
        /// <summary>Upright and filled by the game. A face that was recorded with it is above.</summary>
        Upright,
        /// <summary>Upright with all of the game. What is left free shows the same, blurred.</summary>
        UprightWhole
    }

    /// <summary>
    /// Makes clips of the best moments. A clip is a recording of its own in the library that shares the film with the one it
    /// comes from: it is there at once, takes no room on the disk, and whoever wants it to begin a little earlier finds the
    /// rest in the editor.
    /// </summary>
    static class HighlightClips
    {
        /// <summary>
        /// Clips that are being made anywhere, also for windows that were closed since: they are not in the library yet, so Kadraj
        /// does not quit before. Thread of the interface: up before the job begins, down first of all when it is over.
        /// </summary>
        public static int Making;

        /// <summary>Shorter pieces are not worth a cut (seconds).</summary>
        const double Scrap = 0.2;

        /// <summary>The recording with nothing but these moments, in the order in which they happened.</summary>
        /// <param name="face">Where the face is in a film that shows both. Null: there is none, or nobody knows.</param>
        /// <param name="showsFace">Upright, the face is above the game. Otherwise there is nothing but the game.</param>
        public static Project Of(Project recording, IEnumerable<Highlight> moments, ClipShape shape, Crop face = null, bool showsFace = true)
        {
            Project clip = Json.Copy(recording);
            clip.Clips = Parts(recording, moments);
            clip.VideoTexts = null;         // they tell about the whole recording
            if (shape == ClipShape.Upright && !showsFace)
            {
                clip.CameraStyle.Visible = false;
                clip.Layouts.Clear();       // they only say when the camera is where
            }
            else if (shape == ClipShape.Upright && face != null && !clip.HasCameraVideo)
            {
                clip.Face = face;
                clip.CameraStyle.Visible = true;        // it is off where there is no camera, but now there is somebody to show
            }
            Turn(clip, shape);
            return clip;
        }

        /// <summary>How long a clip of these moments would be (seconds). 0: the user has cut out all of it.</summary>
        public static double Length(Project recording, IEnumerable<Highlight> moments)
        {
            return Parts(recording, moments).Sum(c => c.OutputDuration);
        }

        /// <summary>How much of a moment is not cut out (seconds of the recording, however fast that is played)</summary>
        public static double Left(Project recording, Highlight moment)
        {
            return Parts(recording, new[] { moment }).Sum(c => c.SourceDuration);
        }

        /// <summary>What the user has cut out stays out, and what they have made faster stays fast.</summary>
        internal static List<Clip> Parts(Project recording, IEnumerable<Highlight> moments)
        {
            List<Clip> parts = new List<Clip>();
            double end = 0;
            foreach (Highlight h in moments.OrderBy(m => m.From))
            {
                // Two moments may share some seconds. Nobody wants to see them twice.
                double from = Math.Max(end, h.From);
                foreach (Clip c in recording.Clips)
                {
                    double first = Math.Max(c.SourceStart, from), last = Math.Min(c.SourceEnd, h.Until);
                    if (last - first < Scrap) continue;
                    Clip before = parts.Count > 0 ? parts[parts.Count - 1] : null;
                    // A little that lies between two moments is not worth a cut. What the user has cut out is one, however short.
                    double gap = c.SourceStart <= (before != null ? before.SourceEnd : 0) ? Scrap : 0.001;
                    if (before != null && before.Speed == c.Speed && first - before.SourceEnd < gap) before.SourceEnd = last;
                    else parts.Add(new Clip { SourceStart = first, SourceEnd = last, Speed = c.Speed });
                }
                end = Math.Max(end, h.Until);
            }
            return parts;
        }

        /// <summary>There is a camera that the user wants to be seen.</summary>
        public static bool ShowsFace(Project p)
        {
            return p.HasCameraVideo && !p.Screen.IsCamera && ((IPlacement)p.CameraStyle).Kind != LayoutKind.Screen;
        }

        static void Turn(Project clip, ClipShape shape)
        {
            if (shape == ClipShape.Same) return;
            if (shape == ClipShape.Upright && ShowsFace(clip))
            {
                Arrangement.Stack(clip);
                return;
            }
            Project before = Json.Copy(clip);
            Arrangement.SetAspect(clip, AspectRatio.Portrait9x16);
            clip.Style.Padding = clip.Style.CornerRadius = 0;
            if (shape == ClipShape.UprightWhole)
            {
                clip.Style.Background.Kind = BackgroundKind.Video;
                return;
            }
            Arrangement.KeepFilled(clip, before);
            clip.Crop = Arrangement.CropToCanvas(clip) ?? clip.Crop;
        }

        // ------------------------------------------------------------------ Into the library

        /// <summary>
        /// Whether this was made of the same film. No clip says where it comes from, but no two recordings are equally long to the
        /// last digit.
        /// </summary>
        public static bool IsOfSameFilm(Project clip, Project recording)
        {
            return clip.Id != recording.Id && clip.Duration == recording.Duration && clip.Clips.Count > 0 && Json.Same(clip.Screen, recording.Screen);
        }

        /// <summary>
        /// The middle of a clip of one moment that somebody has made of this recording before (seconds of the recording). Null: it
        /// is something else.
        /// </summary>
        /// <param name="moments">All that are known. Where something is left out between two of them, it is a video of several.</param>
        public static double? MiddleOf(Project clip, Project recording, IEnumerable<Highlight> moments)
        {
            double from = clip.Clips.Min(c => c.SourceStart), until = clip.Clips.Max(c => c.SourceEnd);
            // A copy of (nearly) all of it, or several moments with something between them that was not cut out of the recording
            if (until - from > 0.7 * recording.Duration || clip.Clips.Sum(c => c.SourceDuration) < 0.6 * Left(recording, new Highlight { From = from, Until = until })) return null;
            if (moments.Select(h => PartWith(clip, h.Best)).Where(part => part >= 0).Distinct().Count() > 1) return null;
            return (from + until) / 2;
        }

        /// <summary>A clip has parts where something is left out in between. This is the one with that second; -1 = it is not in there.</summary>
        static int PartWith(Project clip, double at)
        {
            int part = 0;
            double end = double.NaN;
            foreach (Clip c in clip.Clips.OrderBy(x => x.SourceStart))
            {
                if (c.SourceStart - end >= Scrap) part++;
                if (at >= c.SourceStart && at <= c.SourceEnd) return part;
                end = c.SourceEnd;
            }
            return -1;
        }

        /// <summary>Tells whether a clip still looks as it was made. Its name does not count, nor how it was exported.</summary>
        public static string PrintOf(Project clip)
        {
            Project p = Json.Copy(clip);
            p.Export = new ExportSettings();
            return Versions.PrintOf(p);
        }

        /// <param name="number">Its place in the list; 0 = several in one video</param>
        public static string NameOf(Project recording, int number, bool isUpright)
        {
            if (number == 0) return isUpright ? Text.Format("En iyi anlar, dikey · %@", recording.Name) : Text.Format("En iyi anlar · %@", recording.Name);
            return isUpright ? Text.Format("An %lld, dikey · %@", number, recording.Name) : Text.Format("An %lld · %@", number, recording.Name);
        }

        /// <summary>
        /// Puts a clip into the library. That takes a moment, or as long as a copy of the film where the disk cannot do better.
        /// The library sees it when it looks again. MTA threads.
        /// </summary>
        /// <param name="root">The folder of the library</param>
        /// <param name="place">The folder that the clip gets there, see ProjectStore.FolderOf</param>
        /// <param name="folder">That of the recording</param>
        /// <param name="best">The moment that its picture in the library shows (seconds of the recording)</param>
        public static void Make(string root, string place, string folder, Project clip, double best)
        {
            Versions.Make(root, place, folder, clip, null);
            Versions.DrawThumbnail(clip, RecordingEvents.Of(clip, place), place, best);
        }
    }
}
