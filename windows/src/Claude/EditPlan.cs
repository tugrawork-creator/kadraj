using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kadraj.Characters;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Claude
{
    /// <summary>
    /// Carries out what Claude wants to change in a project. The same rules hold as for somebody who does it by hand in the
    /// editor: nothing can come out of this that could not be made there, too.
    /// </summary>
    sealed class EditPlan
    {
        /// <summary>A cut this close to the border of a word was meant to be there (seconds).</summary>
        const double Beside = 0.02;
        /// <summary>Less than this is only a flash (seconds of the video).</summary>
        const double Flash = 1;

        static readonly string[] Views = { "corner", "beside", "full", "hidden" };
        static readonly LayoutKind[] Kinds = { LayoutKind.Bubble, LayoutKind.Split, LayoutKind.Camera, LayoutKind.Screen };
        static readonly string[] Corners = { "top left", "top right", "bottom left", "bottom right" };
        static readonly string[] Sides = { "left", "right", "top", "bottom" };
        public static readonly string[] Shapes = { "as recorded", "16:9", "9:16", "1:1", "4:3", "4:5" };

        readonly Project project;
        readonly RecordingEvents events;
        readonly Arguments wanted;
        /// <summary>What became different from what was asked for, and what is worth a second look.</summary>
        public readonly List<string> Notes = new List<string>();

        /// <param name="project">A copy that may be changed</param>
        public EditPlan(Project project, RecordingEvents events, Arguments wanted)
        {
            this.project = project;
            this.events = events;
            this.wanted = wanted;
        }

        /// <summary>Throws a UserException that names everything that is not right; then the project is of no use any more.</summary>
        /// <param name="own">The areas that Claude has covered before. They give way to new ones, those of the user never do.</param>
        /// <param name="voice">Listens to the microphone; null = nobody can be heard</param>
        /// <returns>The areas that Claude has covered now</returns>
        public List<Guid> Apply(List<Guid> own, Func<WordTimes> voice)
        {
            Project before = Json.Copy(project);
            string name = wanted.Text("name");
            if (name != null) project.Name = name.Length > 160 ? name.Substring(0, 160).Trim() : name;
            // The shape first: it decides on which side of the screen there is room for a camera.
            ReadShape();
            ReadFrame();
            ReadCharacter();
            ReadFace();
            ReadCamera();
            ReadCameraParts();
            ReadFill(before);
            ReadClips(voice);
            ReadZooms();
            ReadPointer();
            ReadSubtitles();
            ReadSound();
            own = ReadHidden(own);
            wanted.Check();
            EditorModel.Normalize(project, before);
            Warn();
            return own;
        }

        static string Say(double number, int digits = 2)
        {
            return Arguments.Say(number, digits);
        }

        // ------------------------------------------------------------------ The picture

        void ReadShape()
        {
            Area area;
            Arguments crop = wanted.Object("crop");
            if (crop != null && crop.Rectangle(EditorModel.SmallestCrop, out area))
                Arrangement.SetCrop(project, area.Width > 0.9995 && area.Height > 0.9995 ? null : area.ToCrop());
            int shape = wanted.Choice("shape", Shapes);
            if (shape >= 0) Arrangement.SetAspect(project, (AspectRatio)shape);
        }

        /// <summary>Last of what belongs to the picture: how much room there is depends on all the rest.</summary>
        void ReadFill(Project before)
        {
            if (wanted.Flag("fill") != true) return;
            if (Arrangement.PlaceAspect(project) == null)
            {
                Notes.Add("fill changes nothing here: a video with the shape \"as recorded\" has the shape of what is seen of the recording.");
                return;
            }
            // What filled the old place is cut anew for this one, and not cut once more.
            Arrangement.KeepFilled(project, before);
            project.Crop = Arrangement.CropToCanvas(project) ?? project.Crop;
        }

        void ReadFrame()
        {
            Arguments frame = wanted.Object("frame");
            if (frame == null) return;
            StyleSettings style = project.Style;
            double? margin = frame.Number("margin", 0, 0.3), radius = frame.Number("corner_radius", 0, 60), shadow = frame.Number("shadow", 0, 1);
            if (margin.HasValue) style.Padding = margin.Value;
            // Round corners at the edge of the video would let the background through.
            if (radius.HasValue) style.CornerRadius = radius.Value;
            else if (margin.HasValue && margin.Value == 0) style.CornerRadius = 0;
            if (shadow.HasValue) style.ShadowOpacity = shadow.Value;
            string background = frame.Text("background");
            uint colour;
            if (background == null) return;
            if (background.Equals("none", StringComparison.OrdinalIgnoreCase)) style.Background.Kind = BackgroundKind.None;
            else if (background.Equals("blur", StringComparison.OrdinalIgnoreCase)) style.Background.Kind = BackgroundKind.Video;
            else if (background.Length == 7 && background[0] == '#' && uint.TryParse(background.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out colour))
            {
                style.Background.Kind = BackgroundKind.Solid;
                style.Background.Solid = Rgba.Hex(colour);
            }
            else frame.Complain("background", "has to be a colour like \"#1E1E2E\", \"none\" or \"blur\"");
        }

        // ------------------------------------------------------------------ The camera

        const string Nobody = "none";

        /// <summary>
        /// Those that the user has drawn have no words of their own: "own", "own 2" ... in the order of their list. So many of
        /// them can be chosen here, and what is said about the tool is the same for everybody.
        /// </summary>
        const int MostOwn = 9;

        /// <summary>Everybody whom Kadraj brings along, each in all of their looks</summary>
        static IEnumerable<CharacterStyle> Everybody()
        {
            foreach (CharacterKind kind in Cast.All)
                for (int i = 0; i < Cast.Of(kind).Looks.Length; i++) yield return new CharacterStyle { Kind = kind, Look = i };
        }

        /// <summary>What "character" can be</summary>
        public static string[] Characters()
        {
            return new[] { Nobody }.Concat(Everybody().Select(Cast.Word)).Concat(Enumerable.Range(0, MostOwn).Select(OwnWord)).ToArray();
        }

        static string OwnWord(int place)
        {
            return place == 0 ? "own" : "own " + (place + 1);
        }

        /// <summary>"cat is grey, cat 2 is ginger"</summary>
        public static string DescribeCharacters()
        {
            return string.Join(", ", Everybody().Select(c => Cast.Word(c) + " is " + Cast.LookOf(c).Word));
        }

        /// <summary>What "character" would have to be for this one. If the user has removed it from their list there is no word for it.</summary>
        public static string WordOf(CharacterStyle who)
        {
            if (who.Own == null) return Cast.Word(who);
            int place = OwnCharacters.All().FindIndex(c => c.Own.Id == who.Own.Id);
            return (place >= 0 && place < MostOwn ? OwnWord(place) : "one that the user has drawn") + " \"" + who.Own.Name + "\"";
        }

        /// <summary>Those that the user has drawn: own "Fox", own 2 "Me". Empty: none.</summary>
        public static string OwnOnes()
        {
            return string.Join(", ", OwnCharacters.All().Take(MostOwn).Select(WordOf));
        }

        void ReadCharacter()
        {
            int chosen = wanted.Choice("character", Characters()), own = chosen - 1 - Everybody().Count();
            bool? hasCard = wanted.Flag("character_card");
            CharacterStyle drawn = own >= 0 ? OwnCharacters.All().ElementAtOrDefault(own) : null;
            if (own >= 0 && drawn == null)
            {
                string all = OwnOnes();
                wanted.Complain("character", all.Length > 0 ? "the user has only these characters of their own: " + all
                    : "the user has no character of their own yet. They can make one from their pictures in the editor of Kadraj, on the page of the camera");
                return;
            }
            if (chosen >= 0 && project.Screen.IsCamera)
            {
                wanted.Complain("character", "this recording is one of the camera alone, there is no place for somebody else");
                return;
            }
            if (chosen >= 0)
            {
                CharacterStyle who = chosen == 0 ? null : drawn ?? Everybody().ElementAt(chosen - 1);
                // The user has decided that for their own ones.
                if (who != null && drawn == null) who.HasCard = Cast.HasCardAfter(project.Character);
                Cast.Put(project, who);
                if (who != null && !project.HasMicAudio) Notes.Add("There is no microphone in this recording, so the character does not speak. It only looks around.");
            }
            if (!hasCard.HasValue) return;
            if (project.Character != null) project.Character.HasCard = hasCard.Value;
            else wanted.Complain("character_card", "there is no character in this video, say with character who it is");
        }

        /// <summary>Where the face is in a recording that shows it together with everything else.</summary>
        void ReadFace()
        {
            Arguments face = wanted.Object("face");
            Area area;
            if (face == null || !face.Rectangle(EditorModel.SmallestCrop, out area)) return;
            if (project.HasCameraFilm) wanted.Complain("face", "the camera has a picture of its own in this recording, camera says how it is seen");
            else if (project.Screen.IsCamera) wanted.Complain("face", "this recording is one of the camera alone");
            else if (project.Character != null) wanted.Complain("face", "a character stands in for the camera, so the face would not be seen. character \"none\" takes it away");
            else
            {
                project.Face = area.ToCrop();
                if (!project.CameraStyle.Visible && !wanted.Has("camera") && !wanted.Has("camera_parts")) Notes.Add("The face counts as the camera now, but the camera is hidden. Say with camera how it is seen.");
            }
        }

        bool HasCamera(string field)
        {
            if (project.HasCameraVideo) return true;
            wanted.Complain(field, "there is no camera picture in this recording" + (project.Screen.IsCamera ? "" : ". If a face is seen in the recording itself, say with face where"));
            return false;
        }

        void ReadCamera()
        {
            Arguments camera = wanted.Object("camera");
            if (camera == null || !HasCamera("camera")) return;
            CameraStyle style = project.CameraStyle;
            ReadPlacement(camera, style);
            int shape = camera.Choice("shape", "circle", "rounded", "square");
            if (shape >= 0) style.Shape = (CameraShape)shape;
            style.Mirror = camera.Flag("mirrored") ?? style.Mirror;
            if (!project.ShowsCameraFilm && camera.Has("mirrored")) Notes.Add((project.Character != null ? "A character is" : "The face is a part of the recording and is") + " never mirrored, so mirrored changes nothing.");
            style.Transition = camera.Number("transition", 0, 2) ?? style.Transition;
        }

        void ReadCameraParts()
        {
            List<Arguments> parts = wanted.Objects("camera_parts");
            if (parts == null || parts.Count > 0 && !HasCamera("camera_parts")) return;
            project.Layouts.Clear();
            foreach (Arguments a in parts)
            {
                double from, to;
                bool isRight = a.Part(project.Duration, EditorModel.ShortestLayout, out from, out to);
                // What is not said is as in the rest of the video.
                LayoutPart part = Arrangement.Like(project.CameraStyle, LayoutKind.Bubble, IsWide);
                part.Start = from;
                part.End = to;
                if (!a.Has("view")) a.Complain("view", "is missing");
                ReadPlacement(a, part);
                if (isRight) project.Layouts.Add(part);
            }
        }

        bool IsWide { get { return Arrangement.IsWide(project); } }

        void ReadPlacement(Arguments a, IPlacement at)
        {
            int view = a.Choice("view", Views), corner = a.Choice("corner", Corners), side = a.Choice("side", Sides);
            if (view >= 0) Arrangement.Become(at, Kinds[view], IsWide);
            if (corner >= 0)
            {
                at.Corner = (ScreenCorner)corner;
                at.Place = null;
            }
            Arguments place = a.Object("place");
            if (place != null)
            {
                double? x = place.Number("x", 0, 1, true), y = place.Number("y", 0, 1, true);
                at.Place = new BubblePlace { X = x ?? 0.5, Y = y ?? 0.5 };
                at.Corner = at.Place.NearestCorner;
            }
            at.Size = a.Number("size", 0.1, 0.6) ?? at.Size;
            at.Share = a.Number("share", Arrangement.SmallestShare, Arrangement.LargestShare) ?? at.Share;
            if (side < 0) return;
            at.Side = (CameraSide)side;
            Arrangement.Turn(at, IsWide);
            if (at.Side != (CameraSide)side)
                Notes.Add("The video is " + (IsWide ? "wide" : "tall") + ", so the camera lies on the " + Sides[(int)at.Side] + " side instead of the " + Sides[side] + " side.");
        }

        // ------------------------------------------------------------------ Cuts

        void ReadClips(Func<WordTimes> voice)
        {
            List<Arguments> keep = wanted.Objects("keep");
            if (keep != null)
            {
                List<Clip> clips = new List<Clip>();
                bool isRight = true;
                foreach (Arguments a in keep)
                {
                    double from, to, speed = a.Number("speed", EditorModel.SlowestSpeed, EditorModel.FastestSpeed) ?? 1;
                    isRight &= a.Part(project.Duration, EditorModel.ShortestClip, out from, out to);
                    if (!isRight) continue;
                    Clip clip = new Clip { SourceStart = BesideWord(from), SourceEnd = BesideWord(to), Speed = speed };
                    if (clip.SourceEnd - clip.SourceStart > 0.001) clips.Add(clip);
                    else Notes.Add("The part from " + Say(from) + " to " + Say(to) + " was only a piece of a word and is left out.");
                }
                if (clips.Count > 0) project.Clips = InOrder(clips);
                else if (isRight) wanted.Complain("keep", "nothing would be left of the video" + (keep.Count > 0 ? ", there are only pieces of words in these parts" : ""));
            }
            double? pause = wanted.Number("cut_pauses", IdleRules.TightestPause, 5);
            if (!pause.HasValue) return;
            WordTimes heard = voice();
            if (heard == null)
            {
                wanted.Complain("cut_pauses", "nobody can be heard in this recording, so there are no pauses to cut");
                return;
            }
            List<IdlePart> pauses = heard.Pauses(pause.Value).ConvertAll(delegate(Passage s) { return new IdlePart { Start = s.Start, End = s.End }; });
            double length = project.OutputDuration;
            List<Clip> left = IdleRules.Apply(project.Clips, pauses, 0, IdleRules.PauseWorth);
            if (left.Count == 0) wanted.Complain("cut_pauses", "nothing would be left: nobody speaks in what is kept");
            else project.Clips = left;
            Notes.Add("Pauses: " + Say(length - project.OutputDuration, 1) + " s were cut out.");
        }

        /// <summary>A cut inside of a word goes to that side of it where it loses least.</summary>
        double BesideWord(double at)
        {
            SpokenText spoken = events.Spoken;
            int i = spoken == null ? -1 : spoken.ItemAt(at);
            if (i < 0 || spoken.Items[i].IsPause) return at;
            int word = spoken.Items[i].Word;
            Passage around = Digest.Around(spoken, word);
            if (at - around.Start < Beside || around.End - at < Beside) return at;
            double better = at <= spoken.Words[word].Middle ? around.Start : around.End;
            Notes.Add("The cut at " + Say(at) + " was inside of the word \"" + spoken.Words[word].Text + "\" and is at " + Say(better) + " now.");
            return better;
        }

        List<Clip> InOrder(List<Clip> clips)
        {
            clips.Sort(delegate(Clip a, Clip b) { return a.SourceStart.CompareTo(b.SourceStart); });
            List<Clip> result = new List<Clip>();
            foreach (Clip c in clips)
            {
                Clip last = result.Count > 0 ? result[result.Count - 1] : null;
                if (last == null || c.SourceStart > last.SourceEnd + 0.001)
                {
                    result.Add(c);
                    continue;
                }
                bool overlaps = c.SourceStart < last.SourceEnd - 0.001;
                if (c.Speed == last.Speed) last.SourceEnd = Math.Max(last.SourceEnd, c.SourceEnd);
                else if (overlaps) wanted.Complain("keep", "the parts that begin at " + Say(last.SourceStart) + " and " + Say(c.SourceStart) + " overlap and have different speeds");
                else result.Add(c);
                if (overlaps) Notes.Add("Parts of keep overlapped at " + Say(c.SourceStart) + ". They are one part now.");
            }
            return result;
        }

        // ------------------------------------------------------------------ Zooms, pointer, text, sound

        bool HasPointer { get { return project.Screen.HasPointer && events.Cursor.Count > 0; } }

        void ReadZooms()
        {
            List<Arguments> zooms = wanted.Objects("zooms");
            if (zooms == null) return;
            project.Zooms.Clear();
            foreach (Arguments a in zooms)
            {
                double from, to;
                bool isRight = a.Part(project.Duration, EditorModel.ShortestZoom, out from, out to);
                double? scale = a.Number("scale", EditorModel.SmallestScale, EditorModel.LargestScale, true), x = a.Number("x", 0, 1), y = a.Number("y", 0, 1);
                if (a.Has("x") != a.Has("y")) a.Complain("", "x and y belong together");
                else if (!a.Has("x") && !HasPointer) a.Complain("", "x and y are missing, and this recording has no mouse pointer that could be followed");
                Zoom zoom = new Zoom { Start = from, End = to, Scale = scale ?? 2 };
                if (x.HasValue && y.HasValue) zoom.Focus = ZoomFocus.At(x.Value, y.Value);
                if (isRight) project.Zooms.Add(zoom);
            }
        }

        void ReadPointer()
        {
            Arguments pointer = wanted.Object("pointer");
            if (pointer != null)
            {
                CursorStyle style = project.CursorStyle;
                style.Visible = pointer.Flag("visible") ?? style.Visible;
                style.Size = pointer.Number("size", 0.5, 4) ?? style.Size;
                style.ShowClicks = pointer.Flag("shows_clicks") ?? style.ShowClicks;
                style.HideWhenIdle = pointer.Flag("hides_when_still") ?? style.HideWhenIdle;
                if (!HasPointer) Notes.Add("This recording has no mouse pointer of its own, so the settings for it change nothing.");
            }
            project.KeyStyle.Visible = wanted.Flag("shortcuts") ?? project.KeyStyle.Visible;
        }

        void ReadSubtitles()
        {
            Arguments subtitles = wanted.Object("subtitles");
            if (subtitles == null) return;
            SubtitleStyle style = project.Subtitles;
            bool? visible = subtitles.Flag("visible");
            // One of the looks that Kadraj brings along. What is said beside it counts more than what the look has.
            int design = subtitles.Choice("style", SubtitleDesign.All.Select(d => d.Id).ToArray());
            if (design >= 0) SubtitleDesign.All[design].ApplyTo(style);
            int look = subtitles.Choice("look", "box", "outline"), length = subtitles.Choice("length", "two lines", "one line", "few words"),
                position = subtitles.Choice("position", "bottom", "middle", "top");
            style.Visible = visible ?? true;
            if (look >= 0) style.Look = (SubtitleLook)look;
            if (length >= 0) style.Length = (SubtitleLength)length;
            if (position >= 0) style.Position = (SubtitlePosition)position;
            style.Size = subtitles.Number("size", 0.5, 2) ?? style.Size;
            if (style.Visible && events.Spoken == null) subtitles.Complain("", Digest.NoText);
        }

        void ReadSound()
        {
            Arguments sound = wanted.Object("sound");
            if (sound == null) return;
            AudioSettings audio = project.Audio;
            const double most = AudioSettings.Loudest;
            double? microphone = sound.Number("microphone", 0, most), computer = sound.Number("computer", 0, most);
            if (microphone.HasValue) SetVolume(microphone.Value, ref audio.MicVolume, ref audio.MicMuted);
            if (computer.HasValue) SetVolume(computer.Value, ref audio.SystemVolume, ref audio.SystemMuted);
            if (computer.HasValue && project.Screen.IsFilm) Notes.Add("This is a ready video with one sound, which microphone sets. computer changes nothing.");
        }

        /// <summary>What is switched off keeps its volume, for whoever switches it on again.</summary>
        static void SetVolume(double wanted, ref double volume, ref bool isMuted)
        {
            isMuted = wanted <= 0;
            if (!isMuted) volume = wanted;
        }

        // ------------------------------------------------------------------ What nobody shall read

        List<Guid> ReadHidden(List<Guid> own)
        {
            List<Arguments> areas = wanted.Objects("hide");
            if (areas == null) return own;
            project.Masks.RemoveAll(delegate(Mask m) { return own.Contains(m.Id); });
            own = new List<Guid>();
            foreach (Arguments a in areas)
            {
                double from, to;
                Area area;
                bool isRight = a.Part(project.Duration, EditorModel.ShortestMask, out from, out to) & a.Rectangle(EditorModel.SmallestPart, out area);
                int how = a.Choice("how", "blur", "pixelate", "cover");
                Mask mask = new Mask { Start = from, End = to, X = area.Left, Y = area.Top, Width = area.Width, Height = area.Height, Kind = how < 0 ? MaskKind.Blur : (MaskKind)how };
                if (!isRight) continue;
                project.Masks.Add(mask);
                own.Add(mask.Id);
            }
            return own;
        }

        // ------------------------------------------------------------------ A second look

        /// <summary>Seconds of the video that a part of the recording has.</summary>
        static double Played(Project p, double from, double to)
        {
            double sum = 0;
            foreach (Clip c in p.Clips) sum += Math.Max(0, Math.Min(to, c.SourceEnd) - Math.Max(from, c.SourceStart)) / Math.Max(c.Speed, 0.01);
            return sum;
        }

        void Warn()
        {
            if (wanted.Has("keep") || wanted.Has("camera_parts"))
                foreach (LayoutPart part in project.Layouts)
                {
                    double played = Played(project, part.Start, part.End);
                    string what = "The camera's place from " + Say(part.Start) + " to " + Say(part.End);
                    if (played <= 0.001) Notes.Add(what + " is never seen: that part was cut out.");
                    else if (played < Flash) Notes.Add(what + " is seen for only " + Say(played, 1) + " s in the video. That looks like a flash.");
                }
            if (wanted.Has("keep") || wanted.Has("zooms") || wanted.Has("camera_parts"))
                foreach (Zoom zoom in project.Zooms)
                {
                    string what = "The zoom from " + Say(zoom.Start) + " to " + Say(zoom.End);
                    LayoutPart part = project.HasCameraVideo ? LayoutTimeline.PartAt(project, (zoom.Start + zoom.End) / 2) : null;
                    IPlacement at = part ?? (IPlacement)project.CameraStyle;
                    if (Played(project, zoom.Start, zoom.End) <= 0.001) Notes.Add(what + " is never seen: that part was cut out.");
                    else if (project.HasCameraVideo && at.Kind == LayoutKind.Camera) Notes.Add(what + " enlarges the camera: only the camera is seen there.");
                }
            if (wanted.Has("keep") && !wanted.Has("cut_pauses"))
                foreach (Clip c in project.Clips)
                    if (c.OutputDuration < Flash) Notes.Add("The part from " + Say(c.SourceStart) + " to " + Say(c.SourceEnd) + " is only " + Say(c.OutputDuration, 1) + " s long in the video.");
        }
    }
}
