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
        /// <summary>Most programs give up after a minute.</summary>
        readonly RecordingReader reader = new RecordingReader(40000);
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
            reader.Dispose();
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

        // ------------------------------------------------------------------ Reading and looking

        List<object> Read(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            return new List<object> { Words(reader.Read(Find(Open(), a), a, progress, cancel)) };
        }

        List<object> Look(Arguments a, Action<double, string> progress, CancellationToken cancel)
        {
            string what;
            byte[] picture = reader.Look(Find(Open(), a), a, progress, cancel, out what);
            return new List<object> { Words(what), Picture(picture) };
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
                        masks = plan.Apply(own, () => reader.Voice(r, progress, cancel));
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
