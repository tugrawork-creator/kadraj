using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Assistant
{
    /// <summary>A short clip that somebody proposes. It is only made if the user wants it.</summary>
    sealed class ClipIdea
    {
        /// <summary>Its edit. The recording it belongs to stays as it is.</summary>
        public Project Project;
        /// <summary>What was covered in the open video when it was proposed. If one of these is not in the clip, that was wanted.</summary>
        public List<Mask> Covered = new List<Mask>();
        public string Why = "";
        public string Name { get { return Project.Name; } }
        public double Length { get { return Project.OutputDuration; } }
        /// <summary>Where in the recording it begins and ends (seconds)</summary>
        public double Start { get { return Project.Clips.Min(c => c.SourceStart); } }
        public double End { get { return Project.Clips.Max(c => c.SourceEnd); } }
        /// <summary>A moment that says what it is about: early, but after its first look (seconds of the recording)</summary>
        public double Best { get { return Project.TimeMap.SourceTime(Length * 0.3); } }

        /// <summary>A copy of its edit in which everything is covered that the user has covered in the open video since</summary>
        public Project CoveredAs(Project now)
        {
            Project clip = Json.Copy(Project);
            Session.KeepCovered(clip, now.Masks, Covered);
            return clip;
        }
    }

    /// <summary>What a model is doing at the moment, for the user</summary>
    enum Doing { Listening, Thinking, Looking, Editing, Clipping }

    /// <summary>
    /// What a model can do with the recording that is open in the editor. It works on a copy: the user goes on editing
    /// meanwhile, and gets everything at once when it is finished. The tools are those that Claude has in its own app
    /// (Resources/claude/tools.json), so there is only one place that knows how a recording is edited. One thread at a
    /// time, not that of the interface.
    /// </summary>
    sealed class Workbench : IDisposable
    {
        /// <summary>So many clips one wish may bring, and so many a whole conversation: they keep their numbers.</summary>
        const int MostClips = 10, MostNumbers = 60;
        const double ShortestClip = 1;

        /// <summary>Nobody waits for an answer at the other end, so it may listen as long as it takes.</summary>
        readonly RecordingReader reader = new RecordingReader(int.MaxValue);
        readonly string folder;
        readonly RecordingEvents events;
        /// <summary>The areas that were covered here, as they were left. One that the user has changed since is theirs.</summary>
        List<Mask> covered = new List<Mask>();
        /// <summary>What was covered when this wish began, and what is by now</summary>
        List<Mask> begun = new List<Mask>();
        Func<List<Mask>> covers;

        /// <summary>The edit as it is now</summary>
        public Project Draft { get; private set; }
        public bool HasChanged { get; private set; }
        /// <summary>All that were proposed in this conversation, also for earlier wishes: "make the second one longer" means one of them.</summary>
        public readonly List<ClipIdea> Clips = new List<ClipIdea>();
        /// <summary>One of them belongs to this wish.</summary>
        public bool HasProposed { get; private set; }
        int proposed;

        public Workbench(string folder, RecordingEvents events)
        {
            this.folder = folder;
            this.events = events;
        }

        public void Dispose()
        {
            reader.Dispose();
        }

        /// <summary>The next wish begins with this.</summary>
        /// <param name="covers">What is covered in the open video at that moment. A wish may take many minutes.</param>
        public void Begin(Project now, Func<List<Mask>> covers)
        {
            Draft = Json.Copy(now);
            begun = Json.Copy(now.Masks);
            this.covers = covers;
            HasChanged = HasProposed = false;
            proposed = 0;
        }

        /// <summary>A clip that the user has on their list already. False: there is no more room.</summary>
        public bool Know(ClipIdea idea)
        {
            if (Clips.Count == MostNumbers) return false;
            Clips.Add(idea);
            return true;
        }

        /// <summary>What a model has to know about these before it begins; "" if there are none.</summary>
        public string Known()
        {
            if (Clips.Count == 0) return "";
            StringBuilder b = new StringBuilder("Clips that are on the user's list already, from an earlier conversation. Do not propose them once more. If the user wants one of them changed, use make_clip with replaces:\n<clips>\n");
            for (int i = 0; i < Clips.Count; i++) b.Append("Clip " + (i + 1) + " \"" + Clips[i].Name + "\"\n" + Digest.Edit(Clips[i].CoveredAs(Draft), events) + "\n");
            return b.Append("</clips>\n\n").ToString();
        }

        // ------------------------------------------------------------------ The tools

        static Dictionary<string, object> Object(params object[] namesAndValues)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < namesAndValues.Length; i += 2) d[(string)namesAndValues[i]] = namesAndValues[i + 1];
            return d;
        }

        /// <summary>Those of Claude's own app, without what makes no sense here: there is one recording, and it is open.</summary>
        public static List<object> Tools()
        {
            List<object> tools = new List<object>();
            foreach (Dictionary<string, object> tool in McpServer.Tools())
            {
                string name = (string)tool["name"];
                if (name != "read_recording" && name != "look" && name != "edit_recording") continue;
                Dictionary<string, object> schema = (Dictionary<string, object>)tool["inputSchema"], fields = (Dictionary<string, object>)schema["properties"];
                foreach (string alien in new[] { "recording", "name", "new_version" }) fields.Remove(alien);
                schema.Remove("required");
                object character;
                if (fields.TryGetValue("character", out character))
                {
                    Dictionary<string, object> about = (Dictionary<string, object>)character;
                    about["description"] = ((string)about["description"]).Replace("list_recordings tells which ones there are", "the first message tells which ones there are");
                }
                if (name == "look")
                    fields["clip"] = Object("type", "integer", "minimum", 1.0, "maximum", (double)MostNumbers, "description", "Look at the clip with this number instead of the open video.");
                if (name == "edit_recording")
                {
                    Dictionary<string, object> clip = Object("name", "make_clip",
                        "description", "Proposes a short clip from the recording, beside the open video, which stays as it is. The clip begins with how the open video is edited now, but has only what keep says; "
                            + "every other field is as in edit_recording. The user sees name, length and why in a list and decides whether it is made. A good clip begins right before something happens, "
                            + "can be understood without having seen the rest, and ends soon after its best moment.",
                        "inputSchema", Json.Parse(Json.Write(schema, false)));
                    Dictionary<string, object> own = (Dictionary<string, object>)((Dictionary<string, object>)clip["inputSchema"])["properties"];
                    own["name"] = Object("type", "string", "description", "Name of the clip, short and in the user's language.");
                    own["why"] = Object("type", "string", "description", "For the user, in their language and in at most 12 words: what happens in it.");
                    own["replaces"] = Object("type", "integer", "minimum", 1.0, "maximum", (double)MostNumbers,
                        "description", "Number of a clip of yours that this one takes the place of, as a correction. Give it completely then.");
                    ((Dictionary<string, object>)clip["inputSchema"])["required"] = new List<object> { "name", "why", "keep" };
                    tool["description"] = "Edits the open video. Each field that you give replaces that side of the edit as a whole, what you do not give stays as it is. So a correction needs only the field that "
                        + "changes, but there the complete list. If something in it is not right, nothing is changed and the answer says what. The answer also lists which part of the recording is where in the video.";
                    tools.Add(tool);
                    tools.Add(clip);
                }
                else tools.Add(tool);
            }
            return tools;
        }

        /// <summary>What a model has to know before it begins: how to go about it here, and what makes an edit good.</summary>
        public static string Rules()
        {
            const string Craft = "What makes an edit good";
            string all = Resources.Text("claude.instructions.txt").Replace("\r\n", "\n");
            return Resources.Text("claude.panel.txt").Replace("\r\n", "\n").TrimEnd() + "\n\n" + all.Substring(all.IndexOf(Craft, StringComparison.Ordinal)).TrimEnd() + "\n";
        }

        Recording The(Project p)
        {
            return new Recording { Project = p, Folder = folder, Events = events };
        }

        /// <summary>Everything that can be told about the recording. It is listened to first, which takes a while.</summary>
        public string Read(Action<double> progress, CancellationToken cancel)
        {
            string own = EditPlan.OwnOnes();
            return reader.Read(The(Draft), new Arguments(new Dictionary<string, object>()), (done, what) => progress(done), cancel)
                + (own.Length > 0 ? "\nCharacters that the user has drawn, for the field character: " + own + "\n" : "");
        }

        /// <summary>How it is edited now</summary>
        public string Edit()
        {
            return Digest.Edit(Draft, events);
        }

        public static Doing Of(string tool)
        {
            return tool == "look" ? Doing.Looking : tool == "edit_recording" ? Doing.Editing : tool == "make_clip" ? Doing.Clipping : Doing.Listening;
        }

        /// <summary>The user has covered something, or changed that, since these pictures were begun: a sheet of many takes seconds.</summary>
        public bool IsOutdated(Outcome outcome)
        {
            return outcome.Covers != null && !Json.Same(outcome.Covers, covers());
        }

        /// <summary>Does what a model wants to have done. What is wrong with it the model is told, so that it can do better.</summary>
        public Outcome Do(Call call, Action<double> progress, CancellationToken cancel)
        {
            Outcome outcome = new Outcome { Id = call.Id };
            try
            {
                if (call.Fields == null) throw new UserException("The fields of this call are not JSON, so nothing was done.");
                // Some give them out of habit. There is only one recording, and it has its name.
                Dictionary<string, object> fields = new Dictionary<string, object>(call.Fields);
                fields.Remove("recording");
                fields.Remove("new_version");
                if (call.Name != "make_clip") fields.Remove("name");
                Arguments a = new Arguments(fields);
                switch (call.Name)
                {
                    case "read_recording":
                        outcome.Words = reader.Read(The(Draft), a, (done, what) => progress(done), cancel);
                        break;
                    case "look":
                        int? number = a.Whole("clip", 1, MostNumbers);
                        if (number > Clips.Count) a.Complain("clip", "there is no clip " + number);
                        // A place that the user has covered since this wish began must not be in the picture either.
                        List<Mask> now = covers();
                        Project seen = Json.Copy(Draft);
                        Session.KeepCovered(seen, now, begun);
                        if (number.HasValue && number <= Clips.Count) seen = Clips[number.Value - 1].CoveredAs(seen);
                        string what1;
                        byte[] picture = reader.Look(The(seen), a, (done, what) => progress(done), cancel, out what1);
                        outcome.Words = (number.HasValue ? "Clip " + number + ". " : "") + what1;
                        outcome.Pictures.Add(picture);
                        outcome.Covers = now;
                        break;
                    case "edit_recording":
                        outcome.Words = Change(a, progress, cancel);
                        break;
                    case "make_clip":
                        outcome.Words = Propose(a, progress, cancel);
                        break;
                    default:
                        throw new UserException("There is no tool \"" + call.Name + "\".");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UserException e)
            {
                outcome.Words = e.Message;
                outcome.HasFailed = true;
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                // Not what the system says about it: that can have a path in it, and with it the name of the user.
                outcome.Words = "Something went wrong in Kadraj, so nothing was done.";
                outcome.HasFailed = true;
            }
            return outcome;
        }

        /// <summary>A copy of the edit with everything that was asked for; what it says about that goes into the notes.</summary>
        Project Edited(Arguments a, List<string> notes, List<Mask> now, Action<double> progress, CancellationToken cancel)
        {
            Project edited = Json.Copy(Draft);
            EditPlan plan = new EditPlan(edited, events, a);
            List<Guid> own = edited.Masks.FindAll(m => covered.Exists(c => Json.Same(c, m))).ConvertAll(m => m.Id);
            own = plan.Apply(own, () => reader.Voice(The(Draft), (done, what) => progress(done), cancel));
            cancel.ThrowIfCancellationRequested();
            notes.AddRange(plan.Notes);
            now.AddRange(edited.Masks.FindAll(m => own.Contains(m.Id)));
            return edited;
        }

        static string Notes(List<string> notes)
        {
            return notes.Count == 0 ? "" : "\nPlease note:\n- " + string.Join("\n- ", notes) + "\n";
        }

        string Change(Arguments a, Action<double> progress, CancellationToken cancel)
        {
            List<string> notes = new List<string>();
            List<Mask> now = new List<Mask>();
            Project edited = Edited(a, notes, now, progress, cancel);
            Draft = edited;
            covered = Json.Copy(now);
            HasChanged = true;
            return "The open video is changed.\n\n" + Edit() + Notes(notes);
        }

        string Propose(Arguments a, Action<double> progress, CancellationToken cancel)
        {
            string why = a.Text("why") ?? "";
            int? replaces = a.Whole("replaces", 1, MostNumbers);
            if (a.Text("name") == null) a.Complain("name", "is missing");
            if (!a.Has("keep")) a.Complain("keep", "is missing: which part of the recording is the clip?");
            if (replaces > Clips.Count) a.Complain("replaces", "there is no clip " + replaces);
            List<string> notes = new List<string>();
            Project edited = Edited(a, notes, new List<Mask>(), progress, cancel);
            if (edited.OutputDuration < ShortestClip) throw new UserException("This clip is shorter than a second, so it was not taken.");
            if (!replaces.HasValue && (proposed == MostClips || Clips.Count == MostNumbers))
                throw new UserException("There are " + proposed + " new clips already, more are not possible. With replaces one of them can be exchanged.");
            ClipIdea idea = new ClipIdea { Project = edited, Covered = Json.Copy(Draft.Masks), Why = why.Length > 200 ? why.Substring(0, 200).Trim() + "…" : why };
            int number = replaces ?? Clips.Count + 1;
            if (replaces.HasValue) Clips[number - 1] = idea;
            else
            {
                Clips.Add(idea);
                proposed++;
            }
            HasProposed = true;
            return "Clip " + number + " \"" + edited.Name + "\" is on the user's list.\n\n" + Digest.Edit(edited, events) + Notes(notes);
        }
    }
}
