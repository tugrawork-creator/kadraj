using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Claude
{
    /// <summary>A recording with everything that belongs to it.</summary>
    sealed class Recording
    {
        public Project Project;
        /// <summary>What is in its project.json. It is another text as soon as somebody changes the recording.</summary>
        public string Text;
        public string Folder;
        public RecordingEvents Events;
        /// <summary>Null: it is one of the user's.</summary>
        public VersionNote Note;

        public Guid? Original { get { return Note == null ? (Guid?)null : Note.Original; } }
    }

    /// <summary>
    /// What somebody who cannot see or hear a recording can be told and shown of it: Claude, or whoever else edits it. What
    /// was listened to once is remembered. Any MTA thread, several at a time.
    /// </summary>
    sealed class RecordingReader : IDisposable
    {
        readonly Hearing hearing = new Hearing();
        readonly int patience;

        /// <param name="patience">So long it listens to a recording before it answers with what it has heard so far (milliseconds).</param>
        public RecordingReader(int patience)
        {
            this.patience = patience;
        }

        public void Dispose()
        {
            hearing.Dispose();
        }

        // ------------------------------------------------------------------ Reading

        /// <summary>What happens in it, as text with times. Fields: from, to.</summary>
        public string Read(Recording r, Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            Project p = r.Project;
            bool isPart = a.Has("from") || a.Has("to");
            double from = a.Time("from", p.Duration) ?? 0, to = a.Time("to", p.Duration) ?? p.Duration;
            if (to <= from) a.Complain("to", "has to be later than from");
            a.Check();
            Listening microphone = Microphone(r), computer = p.Screen.HasSystemAudio ? hearing.Begin(Path.Combine(r.Folder, p.Screen.File), p.Duration) : null;
            Hearing.Wait(new[] { microphone, computer }.Where(l => l != null), progress, cancel, patience);
            // Once is enough: who reads a part has read all of it before.
            Area? camera = isPart ? null : CameraInside(r, cancel);
            return Digest.Write(p, r.Events, r.Original, from, to, isPart, microphone, computer, camera);
        }

        /// <summary>Where a film from elsewhere seems to have a camera in its picture, as streams do. Null: nowhere, or that is known already.</summary>
        static Area? CameraInside(Recording r, CancellationToken cancel)
        {
            if (!r.Project.Screen.IsFilm || r.Project.HasCameraVideo) return null;
            try
            {
                return FaceFinder.Find(Path.Combine(r.Folder, r.Project.Screen.File), FaceFinder.Moments(r.Project), cancel);
            }
            catch (Exception e)
            {
                // Everything else can be told without it.
                CrashLog.Write(e);
                return null;
            }
        }

        /// <summary>Null: there is none.</summary>
        Listening Microphone(Recording r)
        {
            return r.Project.HasMicAudio ? hearing.Begin(Path.Combine(r.Folder, r.Project.Camera.File), r.Project.Duration) : null;
        }

        /// <summary>Null: nobody can be heard.</summary>
        public WordTimes Voice(Recording r, Action<double, string> progress, CancellationToken cancel)
        {
            Listening microphone = Microphone(r);
            if (microphone == null) return null;
            Hearing.Wait(new[] { microphone }, progress, cancel, patience);
            if (!microphone.IsDone) throw new UserException("Still listening to the sound (" + Arguments.Say(microphone.Progress * 100, 0) + " %), so nothing was changed yet. Call this again with the same arguments.");
            return Digest.VoiceOf(microphone, r.Project);
        }

        // ------------------------------------------------------------------ Looking

        /// <summary>Moments of it in one picture, a JPEG file. Fields: view, times, from, to, count, area.</summary>
        /// <param name="what">What is seen on it</param>
        public byte[] Look(Recording r, Arguments a, Action<double, string> progress, CancellationToken cancel, out string what)
        {
            Project p = r.Project;
            TimeMap map = p.TimeMap;
            int view = Math.Max(0, a.Choice("view", "screen", "camera", "video"));
            bool isVideo = view == 2;
            if (view == 1 && !p.HasCameraVideo) a.Complain("view", p.Screen.IsCamera ? "this recording is one of the camera alone: use \"screen\"" : "there is no camera picture in this recording. If a face is seen in it, use \"screen\" with area");
            List<double> times = a.Times("times", p.Duration, Sheet.Most);
            double from = a.Time("from", p.Duration) ?? 0, to = a.Time("to", p.Duration) ?? p.Duration;
            int count = a.Whole("count", 1, Sheet.Most) ?? 12;
            if (to <= from) a.Complain("to", "has to be later than from");
            Crop part = null;
            Area area;
            Arguments wanted = a.Object("area");
            if (wanted != null && wanted.Rectangle(0.02, out area))
            {
                if (view != 0) a.Complain("area", "is only for view \"screen\"");
                part = area.ToCrop();
            }
            a.Check();
            if (times == null || times.Count == 0) times = Spread(from, to, count, isVideo ? map : null);

            List<double> moments = new List<double>();
            List<string> labels = new List<string>(), where = new List<string>();
            foreach (double t in times)
            {
                // The last picture of a film stands a little before its end.
                double moment = Math.Min(t, Math.Max(0, p.Duration - 0.05));
                double? shown = isVideo ? map.OutputTime(moment) : null;
                bool isCut = isVideo && !shown.HasValue;
                moments.Add(isCut ? double.NaN : moment);
                bool isElsewhere = isVideo && !isCut && Math.Abs(shown.Value - moment) > 0.05;
                labels.Add(Arguments.Say(t) + (isCut ? " cut out" : ""));
                where.Add(Arguments.Say(t) + (isCut ? " (cut out)" : isElsewhere ? " (in the video at " + Arguments.Say(shown.Value, 1) + ")" : ""));
            }
            Project drawn = view == 0 ? Sheet.ScreenOnly(p, part) : view == 1 ? Sheet.CameraOnly(p) : p;
            byte[] picture = Sheet.Draw(drawn, r.Events, r.Folder, moments, labels, done => progress(done, "Drawing"), cancel);
            what = (view == 0 ? "The screen" : view == 1 ? "The camera" : "The edited video") + " of " + Digest.IdOf(p.Id) + " at " + string.Join(", ", where) + " s" + (times.Count > 1 ? ", row by row from the left." : ".");
            return picture;
        }

        /// <param name="map">Null: spread over the recording. Otherwise over what the video has of it.</param>
        static List<double> Spread(double from, double to, int count, TimeMap map)
        {
            List<double> times = new List<double>();
            double a = map == null ? from : map.NearestOutputTime(from), b = map == null ? to : map.NearestOutputTime(to);
            for (int i = 0; i < count; i++)
            {
                // The middle of each of as many equal parts: the very beginning and the very end are seldom worth a look.
                double t = a + (b - a) * (i + 0.5) / count;
                times.Add(Math.Round(map == null ? t : map.SourceTime(t), 2));
            }
            return times;
        }
    }
}
