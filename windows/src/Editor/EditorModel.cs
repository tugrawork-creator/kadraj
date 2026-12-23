using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Direction;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    enum PartKind { Clip, Zoom, Mask, Layout }

    /// <summary>Something in the timeline that can be selected.</summary>
    struct Part
    {
        public readonly PartKind Kind;
        public readonly Guid Id;

        public Part(PartKind kind, Guid id)
        {
            Kind = kind;
            Id = id;
        }

        public bool Is(PartKind kind, Guid id)
        {
            return Kind == kind && Id == id;
        }
    }

    /// <summary>
    /// The state of one editor and everything that can be done in it. A project is never changed in place: each edit
    /// makes a copy, the old one is what undo goes back to, and the preview can go on drawing it meanwhile.
    /// Thread of the interface.
    /// </summary>
    sealed partial class EditorModel
    {
        /// <summary>The arrow keys move by one of these per second.</summary>
        public const double StepRate = 30;
        public const double ShortestZoom = 0.3, ShortestClip = 0.1, ShortestMask = 0.1, ShortestLayout = 0.3, SmallestPart = 0.01, SmallestCrop = 0.05;
        public const double SlowestSpeed = 0.25, FastestSpeed = 4, SmallestScale = 1.1, LargestScale = 5;
        public const double NewZoomLength = 2, NewMaskLength = 3, NewLayoutLength = 4;
        const int UndoLevels = 200;
        /// <summary>Edits of the same name that follow each other faster than this are one step of undo.</summary>
        public const double Together = 0.6;

        sealed class Step
        {
            public string Name;
            public Project Project, Chosen;
            /// <summary>What it has changed about somebody in the user's own list; null: nothing.</summary>
            public OwnCharacters.Turn Turn;
        }

        public readonly string Folder;
        public readonly RecordingEvents Events;
        /// <summary>Where nothing happens in the recording.</summary>
        public readonly IdleParts Idle;
        /// <summary>Looks for what nobody else should read.</summary>
        public readonly PrivateSearch Privacy = new PrivateSearch();
        /// <summary>How long nobody has to speak for a pause of the voice (seconds), see IdleRules. No part of the project.</summary>
        public double ShortestPause = IdleRules.StandardPause;
        /// <summary>What is said in it.</summary>
        public readonly Transcription Speech;
        readonly List<Step> past = new List<Step>(), future = new List<Step>();
        readonly DispatcherTimer saving = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        string lastName;
        long lastChange;
        bool isDragging, isUnsaved, hasToldAboutSaving, isPlaying, isCropping, isChoosingFace;
        Part? selection;
        PreviewPlayer player;
        int run;
        /// <summary>The project in which somebody has chosen what is shown of the recording, see Arrangement.KeepFilled.</summary>
        Project chosen;

        public Project Project { get; private set; }
        public TimeMap Map { get; private set; }
        /// <summary>What the preview shows: not always the video as it will be.</summary>
        public Project Shown { get; private set; }
        /// <summary>The playhead, seconds of the edited video</summary>
        public double Time { get; private set; }
        /// <summary>The recording was deleted in the library: nothing is saved any more.</summary>
        public bool IsDeleted { get; private set; }

        /// <summary>The project is another one.</summary>
        public event Action Changed;
        /// <summary>Other things about the editor: selection, playing, cropping.</summary>
        public event Action StateChanged;
        /// <summary>The playhead moved.</summary>
        public event Action Moved;
        public event Action<Exception> SaveFailed;

        public EditorModel(Project project)
        {
            Folder = ProjectStore.Shared.FolderOf(project);
            Events = ProjectStore.Shared.EventsOf(project);
            Idle = new IdleParts(Folder, Events);
            Privacy.Found += CoverFound;
            Speech = new Transcription(this);
            Project = Json.Copy(project);
            Normalize(Project, project);
            chosen = Project;
            Map = Project.TimeMap;
            Shown = Project;
            saving.Tick += delegate { SaveNow(); };
        }

        static void Raise(Action e)
        {
            if (e != null) e();
        }

        static void Beep()
        {
            if (!Design.KadrajWindow.IsTest) System.Media.SystemSounds.Beep.Play();
        }

        // ------------------------------------------------------------------ What there is

        public double Duration { get { return Map.OutputDuration; } }

        /// <summary>The place in the recording that the preview shows: at the end of the video it is the last picture.</summary>
        public double ShownSource { get { return Map.SourceTime(Math.Min(Time, Math.Max(0, Duration - 0.001))); } }

        public Clip ClipOf(Guid id)
        {
            return Project.Clips.Find(delegate(Clip c) { return c.Id == id; });
        }

        public Zoom ZoomOf(Guid id)
        {
            return Project.Zooms.Find(delegate(Zoom z) { return z.Id == id; });
        }

        public Mask MaskOf(Guid id)
        {
            return Project.Masks.Find(delegate(Mask m) { return m.Id == id; });
        }

        // What the shield and the finder have covered is one thing in the timeline, however many places that are. It is chosen
        // like a part, and these stand for its id.
        static readonly Guid[] Groups = { new Guid("5C1E1D00-0000-4000-8000-000000000001"), new Guid("5C1E1D00-0000-4000-8000-000000000002") };

        public static Part GroupOf(MaskOrigin origin)
        {
            return new Part(PartKind.Mask, Groups[(int)origin]);
        }

        /// <summary>Whose group that is; null: it is a part of its own.</summary>
        public static MaskOrigin? OriginOf(Part part)
        {
            int i = part.Kind == PartKind.Mask ? Array.IndexOf(Groups, part.Id) : -1;
            return i < 0 ? (MaskOrigin?)null : (MaskOrigin)i;
        }

        public List<Mask> MasksBy(MaskOrigin origin)
        {
            return Project.Masks.FindAll(delegate(Mask m) { return m.Origin == origin; });
        }

        public LayoutPart LayoutOf(Guid id)
        {
            return Project.Layouts.Find(delegate(LayoutPart l) { return l.Id == id; });
        }

        public Part? Selection
        {
            get { return selection; }
            set
            {
                if (selection.HasValue == value.HasValue && (!value.HasValue || value.Value.Is(selection.Value.Kind, selection.Value.Id))) return;
                selection = value;
                if (value.HasValue) marked = null;
                Sync(false);
                Raise(StateChanged);
            }
        }

        public Clip SelectedClip { get { return selection.HasValue && selection.Value.Kind == PartKind.Clip ? ClipOf(selection.Value.Id) : null; } }
        public Zoom SelectedZoom { get { return selection.HasValue && selection.Value.Kind == PartKind.Zoom ? ZoomOf(selection.Value.Id) : null; } }
        public Mask SelectedMask { get { return selection.HasValue && selection.Value.Kind == PartKind.Mask ? MaskOf(selection.Value.Id) : null; } }
        /// <summary>Everything that the shield or the finder has covered is chosen at once.</summary>
        public MaskOrigin? SelectedGroup { get { return selection.HasValue ? OriginOf(selection.Value) : null; } }
        public LayoutPart SelectedLayout { get { return selection.HasValue && selection.Value.Kind == PartKind.Layout ? LayoutOf(selection.Value.Id) : null; } }

        /// <summary>The zoom whose fixed point is moved in the preview right now.</summary>
        public Zoom EditedFocus
        {
            get
            {
                Zoom z = isPlaying || isCropping ? null : SelectedZoom;
                return z != null && z.Focus.Manual ? z : null;
            }
        }

        /// <summary>The mask that is moved in the preview right now.</summary>
        public Mask EditedMask { get { return isPlaying || isCropping ? null : SelectedMask; } }

        /// <summary>Whose places can be clicked in the preview right now: with one of them chosen the others still can.</summary>
        public MaskOrigin? EditedGroup
        {
            get
            {
                if (isPlaying || isCropping) return null;
                Mask m = SelectedMask;
                return m != null ? m.Origin : SelectedGroup;
            }
        }

        // ------------------------------------------------------------------ Changing the project

        public bool CanUndo { get { return past.Count > 0; } }
        public bool CanRedo { get { return future.Count > 0; } }
        public string UndoTitle { get { return CanUndo ? Text.Format("Geri Al: %@", past[past.Count - 1].Name) : Text.Get("Geri Al"); } }
        public string RedoTitle { get { return CanRedo ? Text.Format("Yinele: %@", future[future.Count - 1].Name) : Text.Get("Yinele"); } }

        /// <summary>The only way to change the project.</summary>
        /// <param name="name">For undo</param>
        /// <param name="together">Several in a row make one step (sliders); false for actions that stand for themselves</param>
        /// <param name="turn">What has been changed in the user's own list with it. Only for an action that stands for itself.</param>
        public void Update(string name, Action<Project> change, bool together = true, OwnCharacters.Turn turn = null)
        {
            if (IsDeleted) return;
            Project old = Project, next = Json.Copy(old);
            change(next);
            MarkChangedZooms(next, old);
            MarkChangedMasks(next, old);
            KeepDirected(next, old);
            bool isChosen = !Json.Same(next.Crop, old.Crop);
            Normalize(next, old, chosen);
            if (Json.Same(next, old)) return;
            long now = RecordingClock.Now;
            bool continues = together && name == lastName && past.Count > 0 && (isDragging || now - lastChange < Together * 1e7);
            if (!continues)
            {
                past.Add(new Step { Name = name, Project = old, Chosen = chosen, Turn = turn });
                if (past.Count > UndoLevels) past.RemoveAt(0);
            }
            if (isChosen || !Arrangement.IsFilled(chosen)) chosen = next;
            future.Clear();
            lastName = together ? name : null;
            lastChange = now;
            Commit(next);
        }

        /// <summary>An automatic zoom that somebody changes is theirs from then on: making the automatic ones anew leaves it alone.</summary>
        static void MarkChangedZooms(Project next, Project old)
        {
            foreach (Zoom zoom in next.Zooms)
            {
                if (!zoom.IsAuto) continue;
                Zoom before = old.Zooms.Find(delegate(Zoom z) { return z.Id == zoom.Id; });
                if (before != null && !Json.Same(before, zoom)) zoom.IsAuto = false;
            }
        }

        /// <summary>A place that the shield has covered is the user's own as soon as they change it: it gets a bar of its own.</summary>
        static void MarkChangedMasks(Project next, Project old)
        {
            Dictionary<Guid, Mask> were = null;
            foreach (Mask mask in next.Masks)
            {
                if (mask.Origin == null) continue;
                if (were == null)
                {
                    were = new Dictionary<Guid, Mask>();
                    foreach (Mask m in old.Masks) were[m.Id] = m;
                }
                Mask before;
                if (were.TryGetValue(mask.Id, out before) && !Json.Same(before, mask)) mask.Origin = null;
            }
        }

        /// <summary>
        /// A look of the director is the user's own as soon as they change it. When they change the usual look, the others go with
        /// it; when the camera does not lie over the screen any more, there is nothing left to direct.
        /// </summary>
        static void KeepDirected(Project next, Project old)
        {
            if (!next.Layouts.Exists(l => l.IsAuto)) return;
            CameraStyle look = next.CameraStyle, before = old.CameraStyle;
            // Not when only the camera or the character is gone for now: another one may take its place.
            if (next.HasCameraVideo && ((IPlacement)before).Kind == LayoutKind.Bubble && ((IPlacement)look).Kind != LayoutKind.Bubble)
            {
                next.Layouts.RemoveAll(l => l.IsAuto);
                return;
            }
            bool isWide = Arrangement.IsWide(next), isSame = look.Size == before.Size && look.Corner == before.Corner && Json.Same(look.Place, before.Place);
            // With another shape of the picture all of them have been turned.
            if (isSame && isWide != Arrangement.IsWide(old)) return;
            foreach (LayoutPart part in next.Layouts)
            {
                if (!part.IsAuto) continue;
                LayoutPart was = old.Layouts.Find(l => l.Id == part.Id);
                if (was == null) continue;
                if (!isSame) DirectorRules.Follow(part, before, look, isWide);
                else if (!Json.Same(was, part)) part.IsAuto = false;
            }
        }

        /// <summary>From pressing the button of the mouse to letting go: however long that takes, it is one step.</summary>
        public void BeginDrag()
        {
            isDragging = true;
            lastName = null;
        }

        public void EndDrag()
        {
            isDragging = false;
            lastName = null;
        }

        /// <summary>Something is being changed with the mouse right now.</summary>
        public bool IsDragging { get { return isDragging; } }

        public void Undo()
        {
            Travel(past, future);
        }

        public void Redo()
        {
            Travel(future, past);
        }

        void Travel(List<Step> from, List<Step> to)
        {
            if (from.Count == 0 || IsDeleted) return;
            Step step = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Step back = new Step { Name = step.Name, Project = Project, Chosen = chosen, Turn = step.Turn };
            to.Add(back);
            chosen = step.Chosen;
            lastName = null;
            Project next = step.Project;
            if (next.Name != Project.Name && step.Name != RenameTitle)
            {
                // The name was changed in the library meanwhile. That is not a step of this editor.
                next = Json.Copy(next);
                next.Name = Project.Name;
            }
            Commit(next);
            if (step.Turn != null) OwnCharacters.Return(step.Turn, from == past, Folder);
        }

        void Commit(Project next)
        {
            bool moves = !Json.Same(next.Clips, Project.Clips);
            double source = Map.SourceTime(Time);
            Project = next;
            if (moves)
            {
                // The playhead stays on the picture where it was.
                Map = next.TimeMap;
                Time = Math.Min(Map.NearestOutputTime(source), Duration);
            }
            if (selection.HasValue && !Exists(selection.Value)) selection = null;
            isUnsaved = true;
            saving.Stop();
            saving.Start();
            Sync(moves);
            Raise(Changed);
            if (moves) Raise(Moved);
        }

        bool Exists(Part part)
        {
            switch (part.Kind)
            {
                case PartKind.Clip: return ClipOf(part.Id) != null;
                case PartKind.Zoom: return ZoomOf(part.Id) != null;
                case PartKind.Mask:
                    MaskOrigin? origin = OriginOf(part);
                    return origin.HasValue ? MasksBy(origin.Value).Count > 0 : MaskOf(part.Id) != null;
                default: return LayoutOf(part.Id) != null;
            }
        }

        /// <summary>Puts everything in order: nothing overlaps or lies outside of the recording, no clip is empty, and one is left.</summary>
        /// <param name="chosen">See Arrangement.KeepFilled</param>
        public static void Normalize(Project p, Project old, Project chosen = null)
        {
            double duration = Maths.IsFinite(p.Duration) ? Math.Max(0, p.Duration) : 0;
            List<Clip> sorted = new List<Clip>(p.Clips), clips = new List<Clip>();
            Sort(sorted, delegate(Clip a, Clip b) { return a.SourceStart.CompareTo(b.SourceStart); });
            foreach (Clip c in sorted)
            {
                if (!Maths.IsFinite(c.SourceStart + c.SourceEnd)) continue;
                c.Speed = Maths.Sane(c.Speed, SlowestSpeed, FastestSpeed, 1);
                c.SourceStart = Maths.Clamp(c.SourceStart, 0, duration);
                c.SourceEnd = Maths.Clamp(c.SourceEnd, 0, duration);
                if (clips.Count > 0) c.SourceStart = Math.Max(c.SourceStart, clips[clips.Count - 1].SourceEnd);
                if (c.SourceEnd - c.SourceStart > 0.001) clips.Add(c);
            }
            p.Clips = clips.Count > 0 ? clips : Json.Copy(old.Clips);

            p.Zooms.RemoveAll(delegate(Zoom z) { return !Maths.IsFinite(z.Start + z.End); });
            foreach (Zoom z in p.Zooms)
            {
                Range(ref z.Start, ref z.End, duration, ShortestZoom);
                z.Scale = Maths.Sane(z.Scale, SmallestScale, LargestScale, 2);
                if (z.Focus.Manual) z.Focus = ZoomFocus.At(Maths.Sane(z.Focus.X, 0, 1, 0.5), Maths.Sane(z.Focus.Y, 0, 1, 0.5));
            }
            Sort(p.Zooms, delegate(Zoom a, Zoom b) { return a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End); });

            p.Masks.RemoveAll(delegate(Mask m) { return !Maths.IsFinite(m.Start + m.End + m.X + m.Y + m.Width + m.Height); });
            foreach (Mask m in p.Masks)
            {
                Range(ref m.Start, ref m.End, duration, ShortestMask);
                m.Width = Maths.Clamp(m.Width, SmallestPart, 1);
                m.Height = Maths.Clamp(m.Height, SmallestPart, 1);
                m.X = Maths.Clamp(m.X, 0, 1 - m.Width);
                m.Y = Maths.Clamp(m.Y, 0, 1 - m.Height);
                m.Strength = Maths.Sane(m.Strength, 0, 1, 0.5);
            }
            Sort(p.Masks, delegate(Mask a, Mask b) { return a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End); });

            p.Layouts.RemoveAll(delegate(LayoutPart l) { return !Maths.IsFinite(l.Start + l.End); });
            foreach (LayoutPart l in p.Layouts) Range(ref l.Start, ref l.End, duration, ShortestLayout);
            p.Layouts = LayoutTimeline.InOrder(p.Layouts);

            if (p.Face != null) p.Face = Tidy(p.Face);
            Arrangement.KeepFilled(p, old, chosen);
            if (p.Crop != null)
            {
                p.Crop = Tidy(p.Crop);
                if (p.Crop.Width > 0.9995 && p.Crop.Height > 0.9995) p.Crop = null;
            }
            p.Subtitles.Size = Maths.Sane(p.Subtitles.Size, 0.5, 2, 1);
            if (p.Name.Trim().Length == 0) p.Name = old.Name;
        }

        static Crop Tidy(Crop crop)
        {
            Area a = Scene.AreaOf(crop);
            double w = Math.Max(a.Width, SmallestCrop), h = Math.Max(a.Height, SmallestCrop);
            return new Crop { X = Math.Min(a.Left, 1 - w), Y = Math.Min(a.Top, 1 - h), Width = w, Height = h, Extra = crop.Extra };
        }

        /// <summary>List.Sort may exchange equal ones; this does not.</summary>
        static void Sort<T>(List<T> list, Comparison<T> compare)
        {
            for (int i = 1; i < list.Count; i++)
            {
                T item = list[i];
                int at = i;
                while (at > 0 && compare(list[at - 1], item) > 0)
                {
                    list[at] = list[at - 1];
                    at--;
                }
                list[at] = item;
            }
        }

        static void Range(ref double start, ref double end, double duration, double shortest)
        {
            double a = Maths.Clamp(Math.Min(start, end), 0, duration), b = Maths.Clamp(Math.Max(start, end), 0, duration);
            shortest = Math.Min(shortest, duration);
            if (b - a < shortest - 1e-9)
            {
                b = a + shortest;
                if (b > duration)
                {
                    b = duration;
                    a = Math.Max(0, duration - shortest);
                }
            }
            start = a;
            end = b;
        }

        // ------------------------------------------------------------------ Name and file

        static string RenameTitle { get { return Text.Get("Yeniden Adlandır"); } }

        public void Rename(string name)
        {
            name = name.Trim();
            if (name.Length > 160) name = name.Substring(0, 160).Trim();
            if (name.Length > 0) Update(RenameTitle, delegate(Project p) { p.Name = name; }, false);
        }

        /// <summary>Somebody gave it another name in the library, which is saved already.</summary>
        public void WasRenamed(string name)
        {
            if (Project.Name == name) return;
            Project next = Json.Copy(Project);
            next.Name = name;
            Project = next;
            Raise(Changed);
        }

        public void WasDeleted()
        {
            IsDeleted = true;
            saving.Stop();
            Pause();
        }

        /// <summary>Null, or why it did not work. It is tried again with the next change and when the window is closed.</summary>
        public Exception SaveNow()
        {
            saving.Stop();
            if (!isUnsaved || IsDeleted) return null;
            Exception text = Speech.Save(), project = ProjectStore.Shared.Save(Project, Folder), problem = text ?? project;
            if (problem == null)
            {
                isUnsaved = hasToldAboutSaving = false;
                return null;
            }
            if (!hasToldAboutSaving)
            {
                hasToldAboutSaving = true;
                Action<Exception> e = SaveFailed;
                if (e != null) e(problem);
            }
            return problem;
        }

        // ------------------------------------------------------------------ Playing

        public bool IsPlaying { get { return isPlaying; } }

        /// <summary>From now on this one shows what the model says.</summary>
        public void Attach(PreviewPlayer preview)
        {
            player = preview;
            if (player == null) return;
            player.Shown += delegate(int of, double time)
            {
                // Pictures from before the last jump must not pull the playhead back.
                if (!isPlaying || of != run) return;
                Time = Math.Min(time, Duration);
                Raise(Moved);
            };
            player.Ended += delegate(int of, double time)
            {
                if (!isPlaying || of != run) return;
                isPlaying = false;
                Time = Math.Min(time, Duration);
                Sync(true);
                Raise(Moved);
                Raise(StateChanged);
            };
            Sync(true);
        }

        void Sync(bool restart)
        {
            if (restart) run++;
            Shown = ForPreview();
            if (player != null) player.Show(Shown, Time, isPlaying, run);
        }

        Project ForPreview()
        {
            if (isCropping)
            {
                // The whole recording and nothing else, so that its edges are the edges of the picture.
                Project p = Json.Copy(Project);
                p.Crop = p.Face = null;
                p.Zooms.Clear();
                p.Layouts.Clear();
                p.CameraStyle.Visible = false;
                p.KeyStyle.Visible = false;
                p.Subtitles.Visible = false;
                p.Style = new StyleSettings { Padding = 0, CornerRadius = 0, ShadowOpacity = 0 };
                p.Style.Background.Kind = BackgroundKind.None;
                return p;
            }
            if (EditedFocus == null && EditedMask == null && EditedGroup == null) return Project;
            Project without = Json.Copy(Project);
            without.Zooms.Clear();
            return without;
        }

        public void TogglePlay()
        {
            if (isPlaying) Pause();
            else Play();
        }

        public void Play()
        {
            if (Duration <= 0 || isPlaying || IsDeleted) return;
            isCropping = isChoosingFace = false;
            StopLooking();
            if (Time >= Duration - 0.5 / StepRate) Time = 0;
            isPlaying = true;
            Sync(true);
            Raise(Moved);
            Raise(StateChanged);
        }

        /// <summary>The playhead stays on the picture that was shown last.</summary>
        public void Pause()
        {
            if (!isPlaying) return;
            isPlaying = false;
            Sync(true);
            Raise(StateChanged);
        }

        public void Seek(double time)
        {
            time = Maths.IsFinite(time) ? Maths.Clamp(time, 0, Duration) : 0;
            if (time == Time && !isPlaying) return;
            Time = time;
            Sync(true);
            Raise(Moved);
        }

        public void StepBy(int frames)
        {
            Pause();
            double at = Time * StepRate;
            Seek((frames > 0 ? Math.Floor(at + 1e-6) + frames : Math.Ceiling(at - 1e-6) + frames) / StepRate);
        }

        // ------------------------------------------------------------------ Clips

        bool SplitPoint(out Clip clip, out double at)
        {
            int i = Map.IndexAt(Time);
            clip = i < 0 ? null : Map.Entries[i].Clip;
            at = Map.SourceTime(Time);
            return clip != null && at - clip.SourceStart >= ShortestClip && clip.SourceEnd - at >= ShortestClip;
        }

        public bool CanSplit
        {
            get
            {
                Clip clip;
                double at;
                return SplitPoint(out clip, out at);
            }
        }

        public void Split()
        {
            Clip clip;
            double at;
            if (!SplitPoint(out clip, out at))
            {
                Beep();
                return;
            }
            Update(Text.Get("Böl"), delegate(Project p)
            {
                int i = p.Clips.FindIndex(delegate(Clip c) { return c.Id == clip.Id; });
                Clip right = Json.Copy(p.Clips[i]);
                right.Id = Guid.NewGuid();
                right.SourceStart = at;
                p.Clips[i].SourceEnd = at;
                p.Clips.Insert(i + 1, right);
            }, false);
        }

        public void DeleteClip(Guid id)
        {
            if (ClipOf(id) == null) return;
            if (Project.Clips.Count < 2)
            {
                Beep();
                return;
            }
            Update(Text.Get("Klibi Sil"), delegate(Project p) { p.Clips.RemoveAll(delegate(Clip c) { return c.Id == id; }); }, false);
        }

        public void SetSpeed(Guid id, double speed)
        {
            Update(Text.Get("Hızı Değiştir"), delegate(Project p)
            {
                Clip clip = p.Clips.Find(delegate(Clip c) { return c.Id == id; });
                if (clip != null && Maths.IsFinite(speed)) clip.Speed = speed;
            });
        }

        /// <summary>New edges of a clip, seconds of the recording. Neighbours and the ends of the recording are the limit.</summary>
        public void Trim(Guid id, double start, double end)
        {
            int i = Project.Clips.FindIndex(delegate(Clip c) { return c.Id == id; });
            if (i < 0 || !Maths.IsFinite(start + end)) return;
            Clip clip = Project.Clips[i];
            double lower = i > 0 ? Project.Clips[i - 1].SourceEnd : 0, upper = i + 1 < Project.Clips.Count ? Project.Clips[i + 1].SourceStart : Project.Duration;
            if (Math.Abs(start - clip.SourceStart) > 1e-9) start = Math.Max(lower, Math.Min(start, clip.SourceEnd - ShortestClip));
            else start = clip.SourceStart;
            if (Math.Abs(end - clip.SourceEnd) > 1e-9) end = Math.Min(upper, Math.Max(end, start + ShortestClip));
            else end = clip.SourceEnd;
            if (end <= start) return;
            Update(Text.Get("Kırp"), delegate(Project p)
            {
                p.Clips[i].SourceStart = start;
                p.Clips[i].SourceEnd = end;
            });
        }

        /// <summary>What can still be done about the idle parts: those that the video has and that are slower than this.</summary>
        public List<IdlePart> IdleInVideo(double slowerThan = double.PositiveInfinity)
        {
            return Idle.Parts == null ? new List<IdlePart>() : IdleRules.Within(Project.Clips, Idle.Parts, slowerThan, IdleRules.WorthIn(Project));
        }

        public void SpeedUpIdle(double speed)
        {
            if (Idle.Parts == null) return;
            double worth = IdleRules.WorthIn(Project);
            Update(Text.Get(Project.Screen.IsAlone ? "Sessiz Bölümleri Hızlandır" : "Hareketsiz Bölümleri Hızlandır"),
                delegate(Project p) { p.Clips = IdleRules.Apply(p.Clips, Idle.Parts, speed, worth); }, false);
        }

        public void CutIdle()
        {
            if (Idle.Parts == null) return;
            double worth = IdleRules.WorthIn(Project);
            if (IdleRules.Apply(Project.Clips, Idle.Parts, 0, worth).Count == 0)
            {
                // Nothing would be left.
                Beep();
                return;
            }
            Update(Text.Get(Project.Screen.IsAlone ? "Sessiz Bölümleri Kes" : "Hareketsiz Bölümleri Kes"),
                delegate(Project p) { p.Clips = IdleRules.Apply(p.Clips, Idle.Parts, 0, worth); }, false);
        }

        // ------------------------------------------------------------------ Marked moments

        /// <summary>How much around a marked moment stays when the rest is cut (seconds of the recording). No part of the project.</summary>
        public double BeforeMark = 20, AfterMark = 10;

        /// <summary>The moments that were marked while recording, by hand or by a shout, and are still in the video, as seconds of the video, in order.</summary>
        public List<double> Marks
        {
            get
            {
                List<double> found = new List<double>();
                TimeMap map = Map;
                foreach (double t in Events.Moments)
                {
                    double? at = map.OutputTime(t);
                    if (at.HasValue) found.Add(at.Value);
                }
                found.Sort();
                return found;
            }
        }

        /// <summary>To the next marked moment (1) or to the one before (-1).</summary>
        public void SeekToMark(int direction)
        {
            double best = double.NaN;
            foreach (double t in Marks)
            {
                if (direction > 0 && t > Time + 0.01)
                {
                    best = t;
                    break;
                }
                if (direction < 0 && t < Time - 0.01) best = t;
            }
            if (Maths.IsFinite(best)) Seek(best);
            else Beep();
        }

        /// <summary>What of the recording is not near a marked moment; null if nothing is marked.</summary>
        List<IdlePart> RestBesideMarks()
        {
            List<double> marks = Events.Moments;
            if (marks.Count == 0) return null;
            List<IdlePart> rest = new List<IdlePart>();
            double kept = 0;        // up to here everything is decided
            foreach (double t in marks)
            {
                double from = Math.Max(0, t - BeforeMark), to = Math.Min(Project.Duration, t + AfterMark);
                if (from > kept) rest.Add(new IdlePart { Start = kept, End = from });
                kept = Math.Max(kept, to);
            }
            if (kept < Project.Duration) rest.Add(new IdlePart { Start = kept, End = Project.Duration });
            return rest;
        }

        /// <summary>The clips that are left when only the surroundings of the marked moments stay; null if nothing is marked.</summary>
        List<Clip> ClipsAroundMarks()
        {
            List<IdlePart> rest = RestBesideMarks();
            return rest == null ? null : IdleRules.Apply(Project.Clips, rest, 0, 1e-6);
        }

        /// <summary>How long the video would be then (seconds); the same as now if there is nothing to cut.</summary>
        public double DurationAroundMarks
        {
            get
            {
                List<Clip> clips = ClipsAroundMarks();
                if (clips == null) return Duration;
                double sum = 0;
                foreach (Clip c in clips) sum += c.OutputDuration;
                return sum;
            }
        }

        /// <summary>Something would be cut, and something would be left.</summary>
        public bool CanKeepAroundMarks
        {
            get
            {
                double left = DurationAroundMarks;
                return left > 0 && left < Duration - 0.01;
            }
        }

        /// <summary>Keeps what is around the marked moments and cuts the rest out of the video, in one step.</summary>
        public void KeepAroundMarks()
        {
            if (!CanKeepAroundMarks)
            {
                Beep();
                return;
            }
            List<IdlePart> rest = RestBesideMarks();
            Update(Text.Get("İşaretlerin Çevresini Tut"), delegate(Project p) { p.Clips = IdleRules.Apply(p.Clips, rest, 0, 1e-6); }, false);
        }

        // ------------------------------------------------------------------ The look

        public void Apply(SavedStyle look)
        {
            Update(Text.Get("Stili Uygula"), look.ApplyTo, false);
        }

        // ------------------------------------------------------------------ Zooms

        /// <summary>Where a new zoom would lie (seconds of the edited video), also for the hint in the timeline.</summary>
        public void NewZoomRange(double time, out double start, out double end)
        {
            NewRange(time, NewZoomLength, NewZoomLength, ShortestZoom, Project.Zooms, delegate(Zoom z) { return z.Start; }, delegate(Zoom z) { return z.End; }, out start, out end);
        }

        /// <summary>
        /// From there on; earlier only if there were less than <paramref name="kept"/> until the end of the video. Others of
        /// its kind are only covered if there is no room beside them.
        /// </summary>
        void NewRange<T>(double time, double length, double kept, double shortest, List<T> others, Func<T, double> startOf, Func<T, double> endOf, out double start, out double end)
        {
            double total = Duration;
            time = Maths.Clamp(time, 0, total);
            start = Math.Max(0, Math.Min(time, total - kept));
            end = Math.Min(start + length, total);
            double asked = Map.SourceTime(time), first = Map.SourceTime(start), last = Map.SourceEndTime(end);
            double previous = first, next = double.PositiveInfinity;
            foreach (T other in others)
            {
                if (startOf(other) > asked + 1e-6) next = Math.Min(next, startOf(other));
                else if (endOf(other) > asked + 1e-6) return;       // inside of another one
                else previous = Math.Max(previous, endOf(other));
            }
            if (Math.Min(next, last) - previous < shortest) return;
            if (previous > first) start = Map.NearestOutputTime(previous);
            if (next < last) end = Math.Max(start, Map.NearestOutputTime(next));
        }

        public void AddZoom(double time)
        {
            if (Duration <= 0) return;
            double start, end;
            NewZoomRange(time, out start, out end);
            Zoom zoom = new Zoom { Start = Map.SourceTime(start), End = Map.SourceEndTime(end), Scale = Project.ZoomSettings.DefaultScale };
            // Without a pointer to follow, the middle; in what a camera has seen a little above it, where faces are.
            if (!Project.Screen.HasPointer) zoom.Focus = ZoomFocus.At(0.5, Project.Screen.IsCamera ? 0.42 : 0.5);
            zoom.End = Math.Max(zoom.End, zoom.Start + ShortestZoom);
            Update(Text.Get("Zoom Ekle"), delegate(Project p) { p.Zooms.Add(zoom); }, false);
            if (ZoomOf(zoom.Id) != null) Selection = new Part(PartKind.Zoom, zoom.Id);
        }

        public void UpdateZoom(Guid id, Action<Zoom> change)
        {
            Update(Text.Get("Zoomu Düzenle"), delegate(Project p)
            {
                Zoom zoom = p.Zooms.Find(delegate(Zoom z) { return z.Id == id; });
                if (zoom != null) change(zoom);
            });
        }

        public void DeleteZoom(Guid id)
        {
            Update(Text.Get("Zoom'u Sil"), delegate(Project p) { p.Zooms.RemoveAll(delegate(Zoom z) { return z.Id == id; }); }, false);
        }

        /// <summary>Makes the automatic zooms anew; those made by hand stay and win where both are.</summary>
        public void RenewAutoZooms()
        {
            List<Zoom> made = AutoZoom.Generate(Events, Project.Duration, Project.ZoomSettings.DefaultScale);
            Update(Text.Get("Otomatik Zoomları Yenile"), delegate(Project p)
            {
                p.Zooms.RemoveAll(delegate(Zoom z) { return z.IsAuto; });
                made.RemoveAll(delegate(Zoom a) { return p.Zooms.Exists(delegate(Zoom m) { return m.Start < a.End && a.Start < m.End; }); });
                p.Zooms.AddRange(made);
            }, false);
        }

        public void RemoveAllZooms()
        {
            Update(Text.Get("Tüm Zoomları Kaldır"), delegate(Project p) { p.Zooms.Clear(); }, false);
        }

        /// <summary>Where the mouse was in the middle of a zoom; the middle of the picture if nobody knows.</summary>
        public ZoomFocus CursorAt(Zoom zoom)
        {
            double t = (zoom.Start + zoom.End) / 2;
            int low = 0, high = Events.Cursor.Count - 1;
            if (high < 0) return ZoomFocus.At(0.5, 0.5);
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Events.Cursor[middle].T < t) low = middle + 1;
                else high = middle;
            }
            CursorSample s = Events.Cursor[low];
            return ZoomFocus.At(Maths.Sane(s.X, 0, 1, 0.5), Maths.Sane(s.Y, 0, 1, 0.5));
        }

        // ------------------------------------------------------------------ Masks

        public void NewMaskRange(double time, out double start, out double end)
        {
            double length = Math.Min(NewMaskLength, Duration);
            start = Maths.Clamp(time, 0, Duration - length);
            end = start + length;
        }

        public void AddMask(double time)
        {
            if (Duration <= 0) return;
            double start, end;
            NewMaskRange(time, out start, out end);
            Area shown = Scene.CropOf(Project);
            // One picture earlier, as on the Mac: an export at 60 fps has one more between this one and the last that
            // somebody has looked at, and what they want to hide may already be on it.
            Mask mask = new Mask { Start = Map.SourceTime(Math.Max(0, start - 1 / StepRate)), End = Map.SourceEndTime(end) };
            mask.Width = shown.Width * 0.3;
            mask.Height = shown.Height * 0.2;
            mask.X = shown.CenterX - mask.Width / 2;
            mask.Y = shown.CenterY - mask.Height / 2;
            Update(Text.Get("Maske Ekle"), delegate(Project p) { p.Masks.Add(mask); }, false);
            if (MaskOf(mask.Id) != null) SelectMask(mask.Id);
        }

        /// <summary>Also brings the playhead to where the mask can be seen.</summary>
        public void SelectMask(Guid id)
        {
            Mask mask = MaskOf(id);
            if (mask == null) return;
            double source = Map.SourceTime(Time);
            if (!isPlaying && (source < mask.Start || source >= mask.End - 0.001))
                Seek(Math.Min(Map.NearestOutputTime(mask.Start) + 0.001, Duration));
            Selection = new Part(PartKind.Mask, id);
        }

        public void UpdateMask(Guid id, Action<Mask> change)
        {
            Update(Text.Get("Maskeyi Düzenle"), delegate(Project p)
            {
                Mask mask = p.Masks.Find(delegate(Mask m) { return m.Id == id; });
                if (mask != null) change(mask);
            });
        }

        public void DeleteMask(Guid id)
        {
            Update(Text.Get("Maskeyi Sil"), delegate(Project p) { p.Masks.RemoveAll(delegate(Mask m) { return m.Id == id; }); }, false);
        }

        /// <summary>Looks through the whole recording, also through what was cut out: it may come back.</summary>
        public void FindPrivate()
        {
            if (!Project.Screen.IsCamera) Privacy.Start(Folder, Project, Events);
        }

        /// <summary>
        /// In place of what the last search has covered. What the user has changed is theirs and stays (it has no origin any
        /// more), and nothing is covered twice.
        /// </summary>
        void CoverFound(List<HiddenPlace> places)
        {
            if (IsDeleted) return;
            const double near = 0.002, soon = 0.05;
            List<Mask> others = Project.Masks.FindAll(m => m.Origin != MaskOrigin.Finder);
            List<Mask> found = Mask.Over(places, MaskOrigin.Finder);
            found.RemoveAll(f => others.Exists(m => m.Start <= f.Start + soon && m.End >= f.End - soon && m.X <= f.X + near && m.Y <= f.Y + near
                && m.X + m.Width >= f.X + f.Width - near && m.Y + m.Height >= f.Y + f.Height - near));
            Privacy.Count = found.Count;
            if (found.Count == 0 && MasksBy(MaskOrigin.Finder).Count == 0) return;
            Update(Text.Get("Özel Bilgileri Bul"), delegate(Project p)
            {
                p.Masks.RemoveAll(m => m.Origin == MaskOrigin.Finder);
                p.Masks.AddRange(found);
            }, false);
        }

        /// <summary>What of it is covered in the picture that is shown.</summary>
        public List<Mask> HiddenNow(MaskOrigin origin)
        {
            double source = ShownSource;
            return Project.Masks.FindAll(delegate(Mask m) { return m.Origin == origin && source >= m.Start && source < m.End; });
        }

        /// <param name="start">There the playhead goes if nothing of it can be seen where it is (SOURCE seconds).</param>
        public void SelectGroup(MaskOrigin origin, double start)
        {
            if (!Exists(GroupOf(origin))) return;
            if (!isPlaying && HiddenNow(origin).Count == 0) Seek(Math.Min(Map.NearestOutputTime(start) + 0.001, Duration));
            Selection = GroupOf(origin);
        }

        /// <summary>Takes the covers away that the shield or the finder has made: all of them, or only those in the picture that is shown.</summary>
        public void Uncover(MaskOrigin origin, bool onlyNow)
        {
            HashSet<Guid> gone = new HashSet<Guid>();
            foreach (Mask m in onlyNow ? HiddenNow(origin) : MasksBy(origin)) gone.Add(m.Id);
            Update(Text.Get("Kapalı Yerleri Aç"), delegate(Project p) { p.Masks.RemoveAll(delegate(Mask m) { return gone.Contains(m.Id); }); }, false);
        }

        // ------------------------------------------------------------------ Layouts

        /// <summary>What the controls for the layout change: the selected part, or without one the look of all the rest.</summary>
        public IPlacement EditedLayout { get { return (IPlacement)SelectedLayout ?? Project.CameraStyle; } }

        public void ChangeLayout(string name, Action<IPlacement> change, bool together = true)
        {
            LayoutPart selected = SelectedLayout;
            Update(name, delegate(Project p)
            {
                IPlacement at = selected == null ? (IPlacement)p.CameraStyle : p.Layouts.Find(delegate(LayoutPart l) { return l.Id == selected.Id; });
                if (at != null) change(at);
            }, together);
        }

        public void NewLayoutRange(double time, out double start, out double end)
        {
            NewRange(time, NewLayoutLength, 1, ShortestLayout, Project.Layouts, delegate(LayoutPart l) { return l.Start; }, delegate(LayoutPart l) { return l.End; }, out start, out end);
        }

        /// <summary>It begins with something else than what is there now: beside the screen, or only the camera.</summary>
        public void AddLayout(double time)
        {
            if (Duration <= 0) return;
            if (!Project.HasCameraVideo)
            {
                Beep();
                return;
            }
            double start, end;
            NewLayoutRange(time, out start, out end);
            double from = Map.SourceTime(start);
            IPlacement now = (IPlacement)LayoutTimeline.PartAt(Project, from) ?? Project.CameraStyle;
            LayoutPart part = Arrangement.Like(now, now.Kind == LayoutKind.Split ? LayoutKind.Camera : LayoutKind.Split, Arrangement.IsWide(Project));
            part.Start = from;
            part.End = Math.Max(Map.SourceEndTime(end), from + ShortestLayout);
            Update(Text.Get("Görünüm Ekle"), delegate(Project p) { p.Layouts.Add(part); }, false);
            if (LayoutOf(part.Id) != null) SelectLayout(part.Id);
        }

        /// <summary>Also brings the playhead to where nothing moves any more.</summary>
        public void SelectLayout(Guid id)
        {
            LayoutPart part = LayoutOf(id);
            if (part == null) return;
            double start = Map.NearestOutputTime(part.Start), end = Map.NearestOutputTime(part.End);
            double complete = Math.Max(start, Math.Min(start + Maths.Sane(Project.CameraStyle.Transition, 0, 5, 0.6) + 0.001, end - 1 / StepRate));
            if (!isPlaying && (Time < complete || Time >= end)) Seek(complete);
            Selection = new Part(PartKind.Layout, id);
        }

        /// <summary>What is changed from now on is the layout that can be seen.</summary>
        public void SelectLayoutHere()
        {
            LayoutPart part = LayoutTimeline.PartAt(Project, ShownSource);
            if (part != null) Selection = new Part(PartKind.Layout, part.Id);
            else if (SelectedLayout != null) Selection = null;
        }

        public void UpdateLayout(Guid id, Action<LayoutPart> change)
        {
            Update(Text.Get("Görünümü Düzenle"), delegate(Project p)
            {
                LayoutPart part = p.Layouts.Find(delegate(LayoutPart l) { return l.Id == id; });
                if (part != null) change(part);
            });
        }

        public void DeleteLayout(Guid id)
        {
            Update(Text.Get("Görünümü Sil"), delegate(Project p) { p.Layouts.RemoveAll(delegate(LayoutPart l) { return l.Id == id; }); }, false);
        }

        // ------------------------------------------------------------------ The director

        /// <summary>What the director makes no longer than this beside a look of the user would only flicker (seconds).</summary>
        const double LeastDirected = 1;
        Job<List<LayoutPart>> directing;

        public bool IsDirecting { get { return directing != null; } }
        /// <summary>How far that is, 0 ... 1</summary>
        public double DirectingShare { get { return directing == null ? 0 : directing.Progress; } }
        /// <summary>What came of it the last time, if nothing did: in words for the user. Otherwise null.</summary>
        public string DirectingProblem { get; private set; }

        /// <summary>Listens to the recording and lets the camera come forward and go back. In place of what was directed before.</summary>
        public void Direct()
        {
            if (directing != null || IsDeleted || !FilmDirector.CanDirect(Project)) return;
            Project p = Project;
            DirectingProblem = null;
            directing = new Job<List<LayoutPart>>("Director", (cancel, tell) => FilmDirector.Direct(p, Events, Folder, share => tell(0, share), cancel), delegate(List<LayoutPart> parts, Exception problem)
            {
                directing = null;
                if (problem != null)
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    DirectingProblem = problem is UserException ? problem.Message : Text.Get("Kaydın sesi baştan sona okunamadı.");
                }
                else TakeDirected(parts, p.CameraStyle);
                Raise(StateChanged);
            });
            directing.Changed += delegate { Raise(StateChanged); };
            Raise(StateChanged);
        }

        /// <param name="look">The usual look that the director went by</param>
        void TakeDirected(List<LayoutPart> parts, CameraStyle look)
        {
            if (IsDeleted) return;
            // Meanwhile the camera may have gone somewhere else, or away.
            if (!FilmDirector.CanDirect(Project)) return;
            bool isWide = Arrangement.IsWide(Project);
            foreach (LayoutPart own in Project.Layouts) if (!own.IsAuto) parts = Beside(parts, own);
            if (parts.Count == 0) DirectingProblem = Text.Get("Öne çıkacak bir an bulunamadı: bu kayıtta çok az konuşulmuş ya da ses çok kısık.");
            if (parts.Count == 0 && !Project.Layouts.Exists(l => l.IsAuto)) return;
            Update(Text.Get("Kadraj Yönetsin"), delegate(Project p)
            {
                p.Layouts.RemoveAll(l => l.IsAuto);
                foreach (LayoutPart part in parts) DirectorRules.Follow(part, look, p.CameraStyle, isWide);
                p.Layouts.AddRange(parts);
            }, false);
        }

        /// <summary>What is left of them beside a look of the user.</summary>
        static List<LayoutPart> Beside(List<LayoutPart> parts, LayoutPart own)
        {
            List<LayoutPart> left = new List<LayoutPart>();
            foreach (LayoutPart part in parts)
            {
                if (part.End <= own.Start || part.Start >= own.End)
                {
                    left.Add(part);
                    continue;
                }
                LayoutPart after = Json.Copy(part);
                after.Id = Guid.NewGuid();
                after.Start = own.End;
                part.End = own.Start;
                if (part.End - part.Start >= LeastDirected) left.Add(part);
                if (after.End - after.Start >= LeastDirected) left.Add(after);
            }
            return left;
        }

        /// <param name="isClosing">It returns only when the films are closed: then their folder may go.</param>
        public void StopDirecting(bool isClosing = false)
        {
            if (directing == null) return;
            directing.Cancel();
            if (isClosing) directing.Wait(5000);
            directing = null;
            Raise(StateChanged);
        }

        public void RemoveDirected()
        {
            Update(Text.Get("Yönetmenin Görünümlerini Sil"), delegate(Project p) { p.Layouts.RemoveAll(l => l.IsAuto); }, false);
        }

        public void SetAspect(AspectRatio aspect)
        {
            Update(Text.Get("En boy oranı"), delegate(Project p) { Arrangement.SetAspect(p, aspect); }, false);
        }

        // ------------------------------------------------------------------ Crop

        /// <summary>The preview shows the whole recording and a frame on it: what is kept, or where the face is.</summary>
        public bool IsCropping
        {
            get { return isCropping; }
            set { Frame(value, false); }
        }

        /// <summary>The frame is for the face, in a film that shows it together with everything else.</summary>
        public bool IsChoosingFace
        {
            get { return isCropping && isChoosingFace; }
            set { Frame(value, value); }
        }

        void Frame(bool isShown, bool isFace)
        {
            if (isCropping == isShown && isChoosingFace == isFace) return;
            if (isShown) Pause();
            isCropping = isShown;
            isChoosingFace = isFace;
            StopLooking();
            Sync(false);
            Raise(StateChanged);
        }

        public void SetCrop(Area area)
        {
            Update(Text.Get("Görüntüyü Kırp"), delegate(Project p) { Arrangement.SetCrop(p, area.ToCrop()); });
        }

        /// <summary>What is shown has another shape than its place in the video, so there is room beside it.</summary>
        public bool CanCropToCanvas { get { return Arrangement.CropToCanvas(Project) != null; } }

        /// <summary>Cuts what is shown to the shape of its place, around its middle.</summary>
        public void CropToCanvas()
        {
            Crop crop = Arrangement.CropToCanvas(Project);
            if (crop == null) return;
            IsCropping = false;
            Update(Text.Get("Görüntüyü Kırp"), delegate(Project p) { Arrangement.SetCrop(p, crop); }, false);
        }

        public void RemoveCrop()
        {
            Update(Text.Get("Görüntüyü Kırp"), delegate(Project p) { Arrangement.SetCrop(p, null); }, false);
        }

        // ------------------------------------------------------------------ The face above, the game below

        public string StackTitle
        {
            get
            {
                bool isGame = !Project.Screen.HasPointer;
                return Project.Character != null ? Text.Get(isGame ? "Karakter Üstte, Oyun Altta" : "Karakter Üstte, Ekran Altta")
                    : Text.Get(isGame ? "Yüz Üstte, Oyun Altta" : "Yüz Üstte, Ekran Altta");
            }
        }

        /// <summary>
        /// An upright video with the camera above the screen. Where the face is in a film that shows both, the user says:
        /// then a frame comes first, which goes to the face by itself if one is found.
        /// </summary>
        public void StackFace()
        {
            // A frame that is open may be for something else.
            IsCropping = false;
            if (Project.Screen.IsCamera) Beep();
            else if (!Project.HasCameraVideo) IsChoosingFace = true;
            else Update(StackTitle, Arrangement.Stack, false);
        }

        Job<Crop> looking;

        public bool IsLookingForFace { get { return looking != null; } }
        /// <summary>Where the camera seems to be in the recording, while the frame for it is open. Null: not found, or not yet.</summary>
        public Area? FoundFace { get; private set; }

        /// <summary>Looks for the camera in what is left of the recording.</summary>
        public void LookForFace()
        {
            if (looking != null || IsDeleted) return;
            string film = Path.Combine(Folder, Project.Screen.File);
            List<double> moments = FaceFinder.Moments(Project);
            looking = new Job<Crop>("Face", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                Area? found = FaceFinder.Find(film, moments, cancel);
                return found.HasValue ? found.Value.ToCrop() : null;
            }, delegate(Crop found, Exception problem)
            {
                // Whatever went wrong: the user knows where it is.
                if (problem != null) CrashLog.Write(problem);
                looking = null;
                if (found != null) FoundFace = Scene.AreaOf(found);
                Raise(StateChanged);
            });
        }

        /// <param name="isClosing">It returns only when the film is closed: then its folder may go.</param>
        public void StopLooking(bool isClosing = false)
        {
            if (looking != null)
            {
                looking.Cancel();
                if (isClosing) looking.Wait(5000);
            }
            looking = null;
            FoundFace = null;
        }

        /// <summary>The first time, everything else follows from it.</summary>
        public void SetFace(Area area)
        {
            bool isFirst = !Project.HasCameraVideo;
            Update(isFirst ? StackTitle : Text.Get("Yüzün yeri"), delegate(Project p)
            {
                p.Face = area.ToCrop();
                if (isFirst) Arrangement.Stack(p);
            }, false);
        }

        public void RemoveFace()
        {
            Update(Text.Get("Yüzün yeri"), delegate(Project p)
            {
                p.Face = null;
                if (!p.HasCameraVideo) p.CameraStyle.Visible = false;
            }, false);
        }

        // ------------------------------------------------------------------ A character in place of the camera

        /// <param name="who">Null: the camera again, or nobody</param>
        /// <param name="turn">See Update</param>
        public void SetCharacter(CharacterStyle who, OwnCharacters.Turn turn = null)
        {
            Update(Text.Get("Karakter"), p => Cast.Put(p, who), false, turn);
        }

        /// <summary>The project is the same, but what is known about its character is not.</summary>
        public void ShowAgain()
        {
            Sync(false);
        }

        /// <summary>The editor is closed: the pictures of characters that were only tried go.</summary>
        public void LetCharactersGo()
        {
            // What could not be saved is still another one in the file, and that one needs its pictures.
            if (isUnsaved || IsDeleted) return;
            CharacterStyle who = Project.Character;
            OwnCharacters.Tidy(Folder, who == null || who.Own == null ? new List<string>() : who.Own.Files);
        }

        // ------------------------------------------------------------------ Selection

        public bool CanDelete
        {
            // What the shield has covered as a whole does not go with one key: whoever wants to show it is asked, see MaskPage.
            get { return marked.HasValue || selection.HasValue && !SelectedGroup.HasValue && Exists(selection.Value) && (selection.Value.Kind != PartKind.Clip || Project.Clips.Count > 1); }
        }

        public void DeleteSelection()
        {
            if (marked.HasValue) CutMarked();
            if (!selection.HasValue) return;
            Part part = selection.Value;
            if (part.Kind == PartKind.Clip) DeleteClip(part.Id);
            else if (part.Kind == PartKind.Zoom) DeleteZoom(part.Id);
            else if (part.Kind == PartKind.Mask) DeleteMask(part.Id);
            else DeleteLayout(part.Id);
        }

        /// <summary>Another beginning and end (SOURCE seconds) for anything but a clip.</summary>
        public void SetRange(Part part, double start, double end)
        {
            if (part.Kind == PartKind.Zoom)
                UpdateZoom(part.Id, delegate(Zoom z)
                {
                    z.Start = start;
                    z.End = end;
                });
            else if (part.Kind == PartKind.Mask)
                UpdateMask(part.Id, delegate(Mask m)
                {
                    m.Start = start;
                    m.End = end;
                });
            else if (part.Kind == PartKind.Layout)
                UpdateLayout(part.Id, delegate(LayoutPart l)
                {
                    l.Start = start;
                    l.End = end;
                });
        }
    }
}
