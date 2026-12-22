using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Claude
{
    /// <summary>
    /// What Claude can do with the recordings. What the tools are called and what they are called with is written in
    /// Resources/claude/tools.json. Any MTA thread, several at a time.
    /// </summary>
    sealed class Toolbox : IDisposable
    {
        delegate List<object> Tool(Arguments a, Action<double, string> progress, CancellationToken cancel);

        readonly Dictionary<string, Tool> tools = new Dictionary<string, Tool>();
        readonly Hearing hearing = new Hearing();
        readonly Exports exports = new Exports();
        /// <summary>Versions are written one after the other.</summary>
        readonly object writing = new object();

        public Toolbox()
        {
            tools["list_recordings"] = List;
            tools["read_recording"] = Read;
            tools["look"] = Look;
            tools["edit_recording"] = Edit;
            tools["export_video"] = Export;
        }

        public void Dispose()
        {
            hearing.Dispose();
            exports.Dispose();
        }

        public bool Has(string name)
        {
            return name != null && tools.ContainsKey(name);
        }

        /// <summary>Throws a UserException whose message tells what can be done about it.</summary>
        public List<object> Call(string name, Dictionary<string, object> arguments, Action<double, string> progress, CancellationToken cancel)
        {
            return tools[name](new Arguments(arguments), progress, cancel);
        }

        public static Dictionary<string, object> Words(string text)
        {
            return new Dictionary<string, object> { { "type", "text" }, { "text", text } };
        }

        static Dictionary<string, object> Picture(byte[] jpeg)
        {
            return new Dictionary<string, object> { { "type", "image" }, { "mimeType", "image/jpeg" }, { "data", Convert.ToBase64String(jpeg) } };
        }

        // ------------------------------------------------------------------ Recordings

        /// <summary>The library as it is now.</summary>
        static ProjectStore Open()
        {
            return new ProjectStore(ProjectStore.Shared.Root);
        }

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

        static Recording Find(ProjectStore store, Arguments a)
        {
            string id = a.Text("recording");
            if (id == null) throw new UserException("Which recording? Its id belongs into the field recording. list_recordings tells the ids.");
            string plain = id.Replace("-", "").Trim('{', '}').ToUpperInvariant();
            List<Project> found = plain.Length < 4 ? new List<Project>() : store.Projects.FindAll(delegate(Project p) { return p.Id.ToString("N").ToUpperInvariant().StartsWith(plain, StringComparison.Ordinal); });
            if (found.Count == 0) found = store.Projects.FindAll(delegate(Project p) { return string.Equals(p.Name, id, StringComparison.CurrentCultureIgnoreCase); });
            if (found.Count != 1) throw new UserException((found.Count == 0 ? "There is no recording \"" : "There is more than one recording \"") + id + "\". list_recordings tells the ids.");
            Recording r = new Recording { Folder = store.FolderOf(found[0]) };
            r.Text = TextIn(r.Folder);
            r.Project = (r.Text == null ? null : Project.FromText(r.Text)) ?? found[0];
            foreach (string film in new[] { r.Project.Screen.File, r.Project.Camera == null ? null : r.Project.Camera.File })
                if (film != null && !File.Exists(Path.Combine(r.Folder, film))) throw new UserException("The film " + film + " of this recording is missing, so nothing can be done with it.");
            r.Events = store.EventsOf(r.Project);
            r.Note = VersionNote.Load(r.Folder);
            return r;
        }

        /// <summary>Null: it is gone, or cannot be read.</summary>
        static string TextIn(string folder)
        {
            try
            {
                return File.ReadAllText(Path.Combine(folder, Project.FileName));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>Capital letters don't matter, and neither do the dots and hooks of Turkish.</summary>
        static bool Contains(string name, string part)
        {
            return CultureInfo.InvariantCulture.CompareInfo.IndexOf(name.Replace('ı', 'i'), part.Replace('ı', 'i'), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }

        List<object> List(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            string search = a.Text("search");
            int limit = a.Whole("limit", 1, 100) ?? 20;
            a.Check();
            ProjectStore store = Open();
            List<Project> found = search == null ? store.Projects : store.Projects.FindAll(delegate(Project p) { return Contains(p.Name, search); });
            StringBuilder b = new StringBuilder();
            if (found.Count == 0) b.Append(search == null ? "There are no recordings yet. The user makes them with Kadraj." : "No recording has \"" + search + "\" in its name.");
            else b.Append(found.Count + (found.Count == 1 ? " recording" : " recordings, newest first") + (found.Count > limit ? ", the first " + limit : "") + ":");
            foreach (Project p in found.Take(limit))
            {
                string folder = store.FolderOf(p);
                VersionNote note = VersionNote.Load(folder);
                b.Append("\n- ").Append(Digest.Card(p, note == null ? (Guid?)null : note.Original, File.Exists(Path.Combine(folder, Project.TranscriptFileName))));
            }
            string own = EditPlan.OwnOnes();
            if (own.Length > 0) b.Append("\n\nCharacters that the user has drawn, for the field character of edit_recording: " + own);
            return new List<object> { Words(b.ToString()) };
        }

        // ------------------------------------------------------------------ Reading

        List<object> Read(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            Recording r = Find(Open(), a);
            Project p = r.Project;
            bool isPart = a.Has("from") || a.Has("to");
            double from = a.Time("from", p.Duration) ?? 0, to = a.Time("to", p.Duration) ?? p.Duration;
            if (to <= from) a.Complain("to", "has to be later than from");
            a.Check();
            Listening microphone = Microphone(r), computer = p.Screen.HasSystemAudio ? hearing.Begin(Path.Combine(r.Folder, p.Screen.File), p.Duration) : null;
            Hearing.Wait(new[] { microphone, computer }.Where(l => l != null), progress, cancel);
            // Once is enough: who reads a part has read all of it before.
            Area? camera = isPart ? null : CameraInside(r, cancel);
            return new List<object> { Words(Digest.Write(p, r.Events, r.Original, from, to, isPart, microphone, computer, camera)) };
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
        WordTimes Voice(Recording r, Action<double, string> progress, CancellationToken cancel)
        {
            Listening microphone = Microphone(r);
            if (microphone == null) return null;
            Hearing.Wait(new[] { microphone }, progress, cancel);
            if (!microphone.IsDone) throw new UserException("Still listening to the sound (" + Arguments.Say(microphone.Progress * 100, 0) + " %), so nothing was changed yet. Call this again with the same arguments.");
            return Digest.VoiceOf(microphone, r.Project);
        }

        // ------------------------------------------------------------------ Looking

        List<object> Look(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            Recording r = Find(Open(), a);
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
            string what = (view == 0 ? "The screen" : view == 1 ? "The camera" : "The edited video") + " of " + Digest.IdOf(p.Id) + " at " + string.Join(", ", where) + " s" + (times.Count > 1 ? ", row by row from the left." : ".");
            return new List<object> { Words(what), Picture(picture) };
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

        // ------------------------------------------------------------------ Editing

        List<object> Edit(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            lock (writing)
            {
                // Asked for here already: what nobody has asked for when the plan is made counts as a mistake.
                bool wantsNew = a.Flag("new_version") ?? false;
                while (true)
                {
                    ProjectStore store;
                    Recording r;
                    Project edited;
                    EditPlan plan;
                    List<Guid> masks, own;
                    do
                    {
                        cancel.ThrowIfCancellationRequested();
                        store = Open();
                        r = Find(store, a);
                        edited = Json.Copy(r.Project);
                        plan = new EditPlan(edited, r.Events, a);
                        own = r.Note == null ? new List<Guid>() : r.Note.AreasIn(r.Project);
                        masks = plan.Apply(own, () => Voice(r, progress, cancel));
                        // Listening takes a while. If the user has changed or renamed the recording meanwhile, this begins
                        // anew with what they have made of it; what was heard is remembered.
                    }
                    while (TextIn(r.Folder) != r.Text);
                    bool isNew = wantsNew || r.Note == null;
                    if (a.Has("hide") && r.Note != null && r.Note.Areas.Exists(x => !own.Contains(x.Id) && r.Project.Masks.Exists(m => m.Id == x.Id)))
                        plan.Notes.Add("The user has changed an area that you had hidden. It stays hidden as they left it; hide does not replace it any more.");
                    if (!isNew && Versions.PrintOf(r.Project) != r.Note.Print)
                    {
                        isNew = true;
                        plan.Notes.Add("The user has changed this version since. It stays as they left it, and your changes went into a new one that begins with theirs.");
                    }
                    else if (!isNew && Versions.IsOpen(r.Project))
                    {
                        isNew = true;
                        plan.Notes.Add("The user has this version open in Kadraj. Your changes went into a new one, so that nothing gets lost.");
                    }
                    cancel.ThrowIfCancellationRequested();

                    VersionNote note = new VersionNote { Original = r.Original ?? r.Project.Id, Areas = edited.Masks.FindAll(m => masks.Contains(m.Id)) };
                    string folder = r.Folder;
                    if (isNew)
                    {
                        edited.Id = Guid.NewGuid();
                        edited.CreatedAt = Timestamp.Now;
                        bool isNamed = a.Has("name");
                        edited.Name = Versions.FreeName(store, isNamed || r.Note != null ? edited.Name : edited.Name + " (Claude)");
                        folder = Versions.Make(store, r.Folder, edited, note);
                    }
                    // The user has changed it in this very moment: once more, with what they have made of it.
                    else if (!Versions.Change(folder, edited, note, r.Text)) continue;
                    Versions.DrawThumbnail(edited, r.Events, folder);

                    StringBuilder b = new StringBuilder();
                    b.Append(isNew ? "Made a new version" : "Changed the version").Append(" \"" + edited.Name + "\", id " + Digest.IdOf(edited.Id) + ". It is in the user's Kadraj library. ");
                    b.Append("The recording " + Digest.IdOf(note.Original) + " is as it was.\n\n").Append(Digest.Edit(edited, r.Events));
                    if (plan.Notes.Count > 0) b.Append("\nPlease note:\n- ").Append(string.Join("\n- ", plan.Notes)).Append('\n');
                    b.Append("\nCheck it with look, view \"video\", before you tell the user that it is done.");
                    return new List<object> { Words(b.ToString()) };
                }
            }
        }

        // ------------------------------------------------------------------ Exporting

        static readonly int[] Heights = { 720, 1080, 1440, 2160 };

        List<object> Export(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            Recording r = Find(Open(), a);
            string name = a.Text("name") ?? r.Project.Name;
            int height = a.Choice("height", Heights.Select(h => h.ToString()).ToArray()), fps = a.Choice("fps", "30", "60"), format = a.Choice("format", "mp4", "gif");
            a.Check();
            Project p = Json.Copy(r.Project);
            p.Export.Quality = height < 0 ? ExportQuality.Fhd1080 : (ExportQuality)height;
            p.Export.Fps = fps == 0 ? 30 : 60;
            p.Export.Format = format == 1 ? ExportFormat.Gif : ExportFormat.Mp4H264;
            p.Export.SizeLimit = 0;
            return new List<object> { Words(exports.Run(p, r.Events, r.Folder, name, progress, cancel)) };
        }
    }
}
