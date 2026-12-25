using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Kadraj.App;
using Kadraj.Characters;

namespace Kadraj.Models
{
    // The same data as Sources/Kadraj/Models/Project.swift, field by field: the field names are the keys of project.json.

    /// <summary>sRGB colour.</summary>
    struct Rgba
    {
        public double R, G, B, A;

        public Rgba(double r, double g, double b, double a = 1)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public static Rgba Hex(uint hex, double alpha = 1)
        {
            return new Rgba((hex >> 16 & 0xFF) / 255.0, (hex >> 8 & 0xFF) / 255.0, (hex & 0xFF) / 255.0, alpha);
        }

        public static readonly Rgba White = new Rgba(1, 1, 1);
        public static readonly Rgba Black = new Rgba(0, 0, 0);
    }

    /// <summary>
    /// A kept piece of the source recording. All times are SOURCE seconds
    /// (0 = the moment recording started, shared by screen, camera and events).
    /// </summary>
    sealed class Clip : Model
    {
        public Guid Id = Guid.NewGuid();
        public double SourceStart, SourceEnd;
        /// <summary>Playback speed: 0.25 ... 4.</summary>
        public double Speed = 1;

        public double SourceDuration { get { return Math.Max(0, SourceEnd - SourceStart); } }
        public double OutputDuration { get { return SourceDuration / Math.Max(Speed, 0.01); } }
    }

    /// <summary>The zoom follows the cursor, or stays on a point (normalized screen position, origin TOP-LEFT).</summary>
    struct ZoomFocus : IJsonValue
    {
        public bool Manual;
        public double X, Y;

        public static ZoomFocus At(double x, double y)
        {
            ZoomFocus f = new ZoomFocus();
            f.Manual = true;
            f.X = x;
            f.Y = y;
            return f;
        }

        // The way Swift writes enums with values: {"followCursor":{}} or {"manual":{"x":0.5,"y":0.5}}.
        public object ToJson()
        {
            Dictionary<string, object> outer = new Dictionary<string, object>(), inner = new Dictionary<string, object>();
            if (Manual)
            {
                inner["x"] = X;
                inner["y"] = Y;
            }
            outer[Manual ? "manual" : "followCursor"] = inner;
            return outer;
        }

        public bool FromJson(object json)
        {
            Dictionary<string, object> outer = json as Dictionary<string, object>;
            if (outer == null) return false;
            if (outer.ContainsKey("followCursor")) return true;
            object value, x, y;
            if (!outer.TryGetValue("manual", out value)) return false;
            Dictionary<string, object> inner = value as Dictionary<string, object>;
            if (inner == null || !inner.TryGetValue("x", out x) || !inner.TryGetValue("y", out y) || !(x is double) || !(y is double)) return false;
            Manual = true;
            X = (double)x;
            Y = (double)y;
            return true;
        }
    }

    /// <summary>Zoom region. Times are SOURCE seconds, so cuts and speed changes don't move zooms.</summary>
    sealed class Zoom : Model
    {
        public Guid Id = Guid.NewGuid();
        [Required] public double Start, End;
        /// <summary>2 = twice as large (1.1 ... 5).</summary>
        public double Scale = 2;
        public ZoomFocus Focus;
        /// <summary>Made by auto zoom (making auto zooms again replaces only these).</summary>
        public bool IsAuto;
    }

    enum AspectRatio { Auto, Landscape16x9, Portrait9x16, Square, Standard4x3, Portrait4x5 }

    /// <summary>Video: the recording itself, enlarged and blurred. Earlier versions show a gradient instead.</summary>
    enum BackgroundKind { Gradient, Solid, Image, Video, None }

    sealed class BackgroundStyle : Model
    {
        public BackgroundKind Kind = BackgroundKind.Gradient;
        /// <summary>Index into Backgrounds.All</summary>
        public int GradientIndex;
        public Rgba Solid = Rgba.Hex(0x1E1E2E);
        /// <summary>Absolute path of the user's own picture (Kind == Image).</summary>
        public string ImagePath;
        /// <summary>Blur of that picture, reference pixels (0 ... 60).</summary>
        public double ImageBlur;
        /// <summary>Blur of the recording as a background (Kind == Video), reference pixels (10 ... 60, null = usual).</summary>
        public double? VideoBlur;
        public const double UsualVideoBlur = 40;
        /// <summary>Film grain over the background, 0 ... 1 (null = none).</summary>
        public double? Grain;
    }

    /// <summary>
    /// "Reference pixels" (ref px) = pixels on a canvas whose SHORT side is 1080.
    /// The renderer multiplies them by (canvas short side / 1080).
    /// </summary>
    sealed class StyleSettings : Model
    {
        public BackgroundStyle Background = new BackgroundStyle();
        public AspectRatio Aspect = AspectRatio.Auto;
        /// <summary>Space around the screen, fraction of the canvas short side (0 ... 0.3).</summary>
        public double Padding = 0.08;
        /// <summary>Corner radius of the screen, ref px (0 ... 60).</summary>
        public double CornerRadius = 16;
        public double ShadowOpacity = 0.5;
        /// <summary>ref px, 0 ... 100</summary>
        public double ShadowRadius = 40;
    }

    enum CameraShape { Circle, RoundedRect, Square }

    enum ScreenCorner { TopLeft, TopRight, BottomLeft, BottomRight }

    /// <summary>
    /// How screen and camera share the picture. Bubble: the camera lies over the screen. Split: side by side, or one above
    /// the other. Camera and Screen: only one of them.
    /// </summary>
    enum LayoutKind { Bubble, Split, Camera, Screen }

    /// <summary>Where the camera is when it lies beside the screen.</summary>
    enum CameraSide { Left, Right, Top, Bottom }

    /// <summary>
    /// A place for the bubble that is none of the corners, in the room that the margin leaves: 0 = left or top, 1 = right
    /// or bottom.
    /// </summary>
    sealed class BubblePlace : Model
    {
        public double X = 0.5, Y = 0.5;

        /// <summary>For versions that know nothing else.</summary>
        public ScreenCorner NearestCorner
        {
            get { return Y < 0.5 ? (X < 0.5 ? ScreenCorner.TopLeft : ScreenCorner.TopRight) : (X < 0.5 ? ScreenCorner.BottomLeft : ScreenCorner.BottomRight); }
        }

        /// <summary>
        /// Kadraj 2.0 changes the corner and leaves the place alone, which it does not know. Then the corner is what was
        /// chosen last.
        /// </summary>
        public static BubblePlace With(ScreenCorner corner, BubblePlace place)
        {
            return place != null && place.NearestCorner == corner ? place : null;
        }
    }

    /// <summary>What the look of the camera and a part of the video with a layout of its own have in common.</summary>
    interface IPlacement
    {
        LayoutKind Kind { get; set; }
        CameraSide Side { get; set; }
        double Share { get; set; }
        double Size { get; set; }
        ScreenCorner Corner { get; set; }
        BubblePlace Place { get; set; }
    }

    sealed class CameraStyle : Model, IPlacement
    {
        /// <summary>False: only the screen.</summary>
        public bool Visible = true;
        public LayoutKind Layout = LayoutKind.Bubble;
        public CameraShape Shape = CameraShape.Circle;
        /// <summary>Size of the (square) bubble, fraction of the canvas short side (0.1 ... 0.6).</summary>
        public double Size = 0.24;
        public ScreenCorner Corner = ScreenCorner.BottomRight;
        /// <summary>Null: in the corner. Otherwise Corner is the nearest one, for versions that know nothing else.</summary>
        public BubblePlace Place;
        /// <summary>Distance from the canvas edges, fraction of the canvas short side (0 ... 0.15).</summary>
        public double Margin = 0.04;
        public bool Mirror = true;
        /// <summary>ref px, 0 ... 20</summary>
        public double BorderWidth;
        public Rgba BorderColor = Rgba.White;
        public bool Shadow = true;
        /// <summary>For RoundedRect: corner radius as a fraction of the size (0 ... 0.5).</summary>
        public double Roundness = 0.22;
        public CameraSide Side = CameraSide.Right;
        /// <summary>Beside the screen: the camera's part of the width or height (0.2 ... 0.6).</summary>
        public double Share = 0.3;
        /// <summary>How long one layout takes to become the next, seconds (0 ... 2).</summary>
        public double Transition = 0.6;

        public override void WasRead()
        {
            Place = BubblePlace.With(Corner, Place);
        }

        LayoutKind IPlacement.Kind
        {
            get { return Visible ? Layout : LayoutKind.Screen; }
            set
            {
                Visible = value != LayoutKind.Screen;
                if (Visible) Layout = value;
            }
        }

        CameraSide IPlacement.Side { get { return Side; } set { Side = value; } }
        double IPlacement.Share { get { return Share; } set { Share = value; } }
        double IPlacement.Size { get { return Size; } set { Size = value; } }
        ScreenCorner IPlacement.Corner { get { return Corner; } set { Corner = value; } }
        BubblePlace IPlacement.Place { get { return Place; } set { Place = value; } }
    }

    /// <summary>
    /// A part of the video in which screen and camera are laid out differently. Times are SOURCE seconds. Shape, border
    /// and so on are those of the camera's style.
    /// </summary>
    sealed class LayoutPart : Model, IPlacement
    {
        public Guid Id = Guid.NewGuid();
        [Required] public double Start, End;
        public LayoutKind Layout = LayoutKind.Bubble;
        public CameraSide Side = CameraSide.Right;
        public double Share = 0.3;
        public double Size = 0.24;
        public ScreenCorner Corner = ScreenCorner.BottomRight;
        public BubblePlace Place;
        /// <summary>Chosen by the director (directing again replaces only these).</summary>
        public bool IsAuto;

        public override void WasRead()
        {
            Place = BubblePlace.With(Corner, Place);
        }

        LayoutKind IPlacement.Kind { get { return Layout; } set { Layout = value; } }
        CameraSide IPlacement.Side { get { return Side; } set { Side = value; } }
        double IPlacement.Share { get { return Share; } set { Share = value; } }
        double IPlacement.Size { get { return Size; } set { Size = value; } }
        ScreenCorner IPlacement.Corner { get { return Corner; } set { Corner = value; } }
        BubblePlace IPlacement.Place { get { return Place; } set { Place = value; } }
    }

    /// <summary>The characters that there are, see Cast.</summary>
    enum CharacterKind { Cat, Fox, Robot, Frog, Ghost, Skull }

    /// <summary>
    /// A character in place of the camera. It speaks with the voice of the recording and looks at what the mouse does. Nothing
    /// of it was recorded, so it can join any recording, and leave it again.
    /// </summary>
    sealed class CharacterStyle : Model
    {
        public CharacterKind Kind = CharacterKind.Cat;
        /// <summary>Which of its colours, from 0</summary>
        public int Look;
        /// <summary>
        /// It looks out of a card in its colours. Without one it stands in front of the recording where a camera would be a
        /// bubble. In a place of its own, beside the recording, it always has one.
        /// </summary>
        public bool HasCard = true;
        /// <summary>One of the user's own. Then Kind means nothing. Null: one of those that Kadraj brings along.</summary>
        public OwnPictures Own;
    }

    /// <summary>When a picture of the user's own character is seen: its place in OwnPictures.Files.</summary>
    enum OwnFace { Quiet, Speaking, Blinking, SpeakingBlinking, Shouting }

    /// <summary>
    /// The pictures of a character that the user has brought along. They lie beside the films of the recording, so it is
    /// complete by itself; see OwnCharacters.
    /// </summary>
    sealed class OwnPictures : Model
    {
        public const int Faces = 5;
        /// <summary>For looking them up in a folder. Not everything that is found this way IsName.</summary>
        public const string Pattern = Begin + "*" + End;
        const string Begin = "character-", End = ".png";
        const int Digits = 32, LongestName = 40;

        /// <summary>The same character in the list of the user's own</summary>
        public Guid Id;
        public string Name = "";
        /// <summary>One for each OwnFace. Empty: there is none, and another one does for it.</summary>
        public List<string> Files = new List<string>(new string[] { "", "", "", "", "" });
        /// <summary>It looks the other way.</summary>
        public bool IsFlipped;

        /// <summary>A picture is named after what is in it.</summary>
        public static string NameOf(byte[] hash)
        {
            return Begin + BitConverter.ToString(hash).Replace("-", "").Substring(0, Digits).ToLowerInvariant() + End;
        }

        /// <summary>Only names that Kadraj has given itself. Any other one comes from a damaged or prepared file, and is never opened.</summary>
        public static bool IsName(string name)
        {
            if (name == null || name.Length != Begin.Length + Digits + End.Length || !name.StartsWith(Begin, StringComparison.Ordinal) || !name.EndsWith(End, StringComparison.Ordinal)) return false;
            for (int i = Begin.Length; i < Begin.Length + Digits; i++) if ("0123456789abcdef".IndexOf(name[i]) < 0) return false;
            return true;
        }

        public string this[OwnFace face]
        {
            get { return Files[(int)face]; }
            set { Files[(int)face] = value ?? ""; }
        }

        public bool IsEmpty { get { return Files.TrueForAll(string.IsNullOrEmpty); } }

        /// <summary>A name that fits everywhere</summary>
        public static string Short(string name)
        {
            return name.Length <= LongestName ? name : name.Substring(0, LongestName).TrimEnd();
        }

        public override void WasRead()
        {
            Name = Short(Name);
            for (int i = 0; i < Files.Count; i++) if (!IsName(Files[i])) Files[i] = "";
            while (Files.Count < Faces) Files.Add("");
            if (Files.Count > Faces) Files.RemoveRange(Faces, Files.Count - Faces);
        }
    }

    sealed class CursorStyle : Model
    {
        public bool Visible = true;
        public double Size = 1.6;
        /// <summary>0 = raw movement, 1 = very smooth and slow.</summary>
        public double Smoothing = 0.6;
        public bool ShowClicks = true;
        public Rgba ClickColor = new Rgba(0.25, 0.55, 1, 0.55);
        public bool HideWhenIdle;
        /// <summary>Seconds without movement before hiding.</summary>
        public double IdleDelay = 2;
    }

    /// <summary>The part of the recording that is shown, in fractions of it (origin TOP-LEFT).</summary>
    sealed class Crop : Model
    {
        public double X, Y, Width = 1, Height = 1;
    }

    /// <summary>Cover: one plain colour, so that nothing at all is left of what is below.</summary>
    enum MaskKind { Blur, Pixelate, Cover }

    /// <summary>Who has made a mask, if it was not the user. Shield: a stream did not show this either.</summary>
    enum MaskOrigin { Shield, Finder }

    /// <summary>
    /// Makes an area of the recording unreadable for some time. Position in fractions of the whole recording, times are
    /// SOURCE seconds.
    /// </summary>
    sealed class Mask : Model
    {
        public Guid Id = Guid.NewGuid();
        [Required] public double Start, End;
        [Required] public double X, Y, Width, Height;
        public MaskKind Kind = MaskKind.Blur;
        /// <summary>0 ... 1</summary>
        public double Strength = 0.5;
        /// <summary>null: the user. Hardly more than a handful of those, but of the others there may be hundreds.</summary>
        public MaskOrigin? Origin;

        /// <summary>One plain colour over each of these places. What nobody has read is only blurred: most of it is harmless.</summary>
        public static List<Mask> Over(IEnumerable<HiddenPlace> places, MaskOrigin origin)
        {
            List<Mask> all = new List<Mask>();
            foreach (HiddenPlace h in places)
                all.Add(new Mask
                {
                    Start = h.Start, End = h.End, X = h.X, Y = h.Y, Width = h.Width, Height = h.Height, Origin = origin,
                    Kind = h.Kind == HiddenKind.Unread ? MaskKind.Blur : MaskKind.Cover, Strength = h.Kind == HiddenKind.Unread ? 1 : 0.5
                });
            return all;
        }
    }

    /// <summary>Keyboard shortcuts shown over the video.</summary>
    sealed class KeyStyle : Model
    {
        public bool Visible = true;
        /// <summary>0.5 ... 2</summary>
        public double Size = 1;
    }

    /// <summary>Box: white on a dark plate. Outline: letters with a dark edge, directly on the picture.</summary>
    enum SubtitleLook { Box, Outline }

    /// <summary>How much is shown at once.</summary>
    enum SubtitleLength { TwoLines, OneLine, FewWords }

    enum SubtitlePosition { Bottom, Middle, Top }

    /// <summary>
    /// How the word that is being said stands out. Colour: by its colour alone. Box: a plate goes from word to word. Fill: the
    /// colour runs through the letters, and stays. Alone: nothing but this word is there. Typed: what comes after it is not
    /// there yet.
    /// </summary>
    enum SpokenLook { Colour, Box, Fill, Alone, Typed }

    /// <summary>What moves. Pop and Jump: the word that is being said. Appear and Slide: whatever has just come.</summary>
    enum SubtitleMotion { None, Pop, Jump, Appear, Slide }

    /// <summary>What is said, written over the video. There is nothing to see without a transcript.</summary>
    sealed class SubtitleStyle : Model
    {
        public bool Visible;
        public SubtitleLook Look = SubtitleLook.Box;
        public SubtitleLength Length = SubtitleLength.TwoLines;
        public SubtitlePosition Position = SubtitlePosition.Bottom;
        /// <summary>0.5 ... 2</summary>
        public double Size = 1;
        public Rgba TextColor = Rgba.White;
        /// <summary>The word that is being said has a colour of its own.</summary>
        public bool HighlightsWord = true;
        public Rgba HighlightColor = Rgba.Hex(0xFFD60A);

        // Since 3.0. Null: as it was before, and nothing is written down. An older Kadraj, which does not know these, shows
        // what is above. None of them changes how the words are divided into lines, nor the file for YouTube.

        /// <summary>The name of a family: one of ours (SubtitleFont) or one of this computer. Null: that of Windows.</summary>
        public string Font;
        /// <summary>100 ... 900; without it as heavy as the look wants it</summary>
        public int? Weight;
        public bool? Italic;
        /// <summary>Everything in capital letters</summary>
        public bool? Capitals;
        /// <summary>How thick the edge of the letters is, for each pixel that they are high: 0 ... 0.4</summary>
        public double? Edge;
        public Rgba? EdgeColor;
        /// <summary>A hard shadow at the lower right, for each pixel that the letters are high: 0 ... 0.2</summary>
        public double? Shadow;
        public Rgba? ShadowColor;
        /// <summary>The plate behind the lines (SubtitleLook.Box)</summary>
        public Rgba? BoxColor;
        public SpokenLook? Spoken;
        public SubtitleMotion? Motion;
    }

    /// <summary>
    /// Another text for one recognized word: the one that begins at this time and was read like this. If the recording is
    /// transcribed anew and the word is another one, the correction means nothing any more.
    /// </summary>
    sealed class Correction : Model
    {
        /// <summary>SOURCE seconds</summary>
        [Required] public double Start;
        [Required] public string Was = "";
        /// <summary>May be several words. Empty: it is not shown.</summary>
        [Required] public string Text = "";

        public override void WasRead()
        {
            Was = Transcript.Clean(Was);        // as the words are
        }
    }

    sealed class ZoomSettings : Model
    {
        /// <summary>Length of the zoom-in and zoom-out animation, seconds (0.2 ... 2).</summary>
        public double TransitionDuration = 0.8;
        /// <summary>Scale of new zooms.</summary>
        public double DefaultScale = 2;
    }

    sealed class AudioSettings : Model
    {
        /// <summary>As loud as a sound can be made: 12 dB more. A game is often that much quieter than the voice of who plays it.</summary>
        public const double Loudest = 4;
        /// <summary>0 ... Loudest; 1 = as recorded.</summary>
        public double SystemVolume = 1, MicVolume = 1;
        public bool SystemMuted, MicMuted;
    }

    enum ExportFormat { Mp4H264, Mp4HEVC, Gif }

    enum ExportQuality { Hd720, Fhd1080, Qhd1440, Uhd2160 }

    sealed class ExportSettings : Model
    {
        public ExportFormat Format = ExportFormat.Mp4H264;
        public ExportQuality Quality = ExportQuality.Fhd1080;
        /// <summary>30 or 60 (GIF always uses 15).</summary>
        public int Fps = 60;
        /// <summary>
        /// The file may have at most so many megabytes, as chat programs want it. Kadraj then chooses the size of the picture
        /// itself. 0 = no matter; a GIF does not care.
        /// </summary>
        public int SizeLimit;
        /// <summary>The subtitles also as a file of their own (.srt) beside the video.</summary>
        public bool SubtitleFile;
    }

    sealed class ScreenSource : Model
    {
        public string File = "screen.mov";
        public int PixelWidth, PixelHeight;
        /// <summary>Pixels per point of the recorded display (2 = 200 %).</summary>
        public double Scale = 2;
        /// <summary>"display", "window", "camera" for a recording of the camera alone, or "film" for a video from elsewhere</summary>
        public string Kind = "display";
        public string Title = "";
        public bool HasSystemAudio = true;

        /// <summary>It was recorded as a game: the pointer and the keys were left alone, so there is nothing of them to show.</summary>
        public bool Game;
        /// <summary>Only for the library: the last seconds of a game, kept while it went on; and what was streamed as it was recorded.</summary>
        public bool Clip, Live;

        public const string WindowKind = "window", CameraKind = "camera", FilmKind = "film";
        /// <summary>The video is what a camera has seen: there is no pointer in it, no click and no key.</summary>
        public bool IsCamera { get { return Kind == CameraKind; } }
        /// <summary>A video that was not recorded with Kadraj. Nothing is known but picture and sound, which lie in one file.</summary>
        public bool IsFilm { get { return Kind == FilmKind; } }
        /// <summary>A picture without a second one beside it, and with one sound.</summary>
        public bool IsAlone { get { return IsCamera || IsFilm; } }
        /// <summary>The recording knows where the mouse was.</summary>
        public bool HasPointer { get { return !IsAlone && !Game; } }
    }

    /// <summary>Camera picture and / or microphone: both live in this one file.</summary>
    sealed class CameraSource : Model
    {
        public string File = "camera.mov";
        public bool HasVideo = true, HasAudio = true;
        public int PixelWidth, PixelHeight;
    }

    /// <summary>What one program has played while the screen was recorded, in a file of its own.</summary>
    sealed class ProgramSound : Model
    {
        /// <summary>So many are played at once.</summary>
        public const int Most = 12;
        /// <summary>Whose the sounds of a running recording are, until project.json says it.</summary>
        const string ListName = "sounds.json";

        [Required] public string File = "";
        /// <summary>Of the program</summary>
        public string Name = "";
        /// <summary>Second of the recording in which the file begins: before, the program was silent.</summary>
        public double Start;
        /// <summary>0 ... AudioSettings.Loudest; 1 = as recorded.</summary>
        public double Volume = 1;
        public bool Muted;

        sealed class Listing : Model
        {
            public List<ProgramSound> Sounds = new List<ProgramSound>();
        }

        public static void Save(string folder, List<ProgramSound> all)
        {
            System.IO.File.WriteAllText(Path.Combine(folder, ListName), Json.Write(Json.From(new Listing { Sounds = all })));
        }

        /// <summary>Those of a recording that was cut off.</summary>
        public static List<ProgramSound> Load(string folder)
        {
            try
            {
                string path = Path.Combine(folder, ListName);
                if (System.IO.File.Exists(path)) return Json.To<Listing>(Json.Parse(System.IO.File.ReadAllText(path))).Sounds.FindAll(s => Project.IsFileName(s.File));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return new List<ProgramSound>();
        }

        /// <summary>A single program is what the film has anyway: its file goes. Then the list is no longer needed.</summary>
        public static List<ProgramSound> Worth(string folder, List<ProgramSound> all)
        {
            if (all.Count == 1) Remove(folder, all[0]);
            return all.Count > 1 ? all : new List<ProgramSound>();
        }

        public static void Remove(string folder, ProgramSound s)
        {
            Delete(Path.Combine(folder, s.File));
            Delete(Path.Combine(folder, s.File) + ".index");
        }

        /// <summary>What only an unfinished recording needs.</summary>
        public static void RemoveLeftovers(string folder)
        {
            foreach (ProgramSound s in Load(folder)) Delete(Path.Combine(folder, s.File) + ".index");
            Delete(Path.Combine(folder, ListName));
        }

        static void Delete(string path)
        {
            try
            {
                System.IO.File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    sealed class Project : Model
    {
        public const string FileName = "project.json", EventsFileName = "events.json", TranscriptFileName = "transcript.json", ThumbnailFileName = "thumbnail.jpg";
        /// <summary>Seconds. Nobody records for longer than a week: anything beyond is a damaged file.</summary>
        public const double LongestDuration = 7 * 86400;

        /// <summary>Layout of project.json, for a later version that has to tell old files apart.</summary>
        public int FormatVersion = 1;
        [Required] public Guid Id = Guid.NewGuid();
        public string Name = "";
        public Timestamp CreatedAt;
        /// <summary>Length of the source recording, seconds.</summary>
        [Required] public double Duration;
        [Required] public ScreenSource Screen = new ScreenSource();
        public CameraSource Camera;
        /// <summary>
        /// What each program has played, if that is known. The sound of the screen's film has all of them together, and that is
        /// what one hears as long as none of them was changed.
        /// </summary>
        public List<ProgramSound> Sounds = new List<ProgramSound>();
        public List<Clip> Clips = new List<Clip>();
        public List<Zoom> Zooms = new List<Zoom>();
        public List<Mask> Masks = new List<Mask>();
        /// <summary>Everywhere else the layout is that of CameraStyle.</summary>
        public List<LayoutPart> Layouts = new List<LayoutPart>();
        /// <summary>Null: everything is shown.</summary>
        public Crop Crop;
        /// <summary>
        /// Where the face is in a film that already has the camera in its picture, as streams do. It takes the place of a
        /// camera that has a film of its own. Null: there is none, or nobody has said where.
        /// </summary>
        public Crop Face;
        /// <summary>Is seen where the camera would be. Null: nobody, a camera shows what it has recorded.</summary>
        public CharacterStyle Character;
        public StyleSettings Style = new StyleSettings();
        public CameraStyle CameraStyle = new CameraStyle();
        public CursorStyle CursorStyle = new CursorStyle();
        public KeyStyle KeyStyle = new KeyStyle();
        public SubtitleStyle Subtitles = new SubtitleStyle();
        /// <summary>What was heard wrongly. The text itself is in transcript.json.</summary>
        public List<Correction> Corrections = new List<Correction>();
        /// <summary>Title, description and chapters. Null: nobody has asked for any.</summary>
        public VideoTexts VideoTexts;
        public ZoomSettings ZoomSettings = new ZoomSettings();
        public AudioSettings Audio = new AudioSettings();
        public ExportSettings Export = new ExportSettings();

        public static Project New(string name, double duration, ScreenSource screen, CameraSource camera)
        {
            Project p = new Project();
            p.Name = name;
            p.CreatedAt = Timestamp.Now;
            p.Duration = duration;
            p.Screen = screen;
            p.Camera = camera;
            p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = duration });
            return p;
        }

        /// <summary>There is a camera to be shown: with a film of its own, at a known place in the film of the screen, or a character instead of it.</summary>
        public bool HasCameraVideo { get { return HasCameraFilm || Face != null || Character != null; } }
        public bool HasCameraFilm { get { return Camera != null && Camera.HasVideo; } }
        /// <summary>The film of the camera is what one sees, and not a character in its place.</summary>
        public bool ShowsCameraFilm { get { return HasCameraFilm && Character == null; } }
        /// <summary>A character without a card</summary>
        public bool IsCutOut { get { return Character != null && !Character.HasCard; } }
        /// <summary>The user's own character</summary>
        public bool HasOwnCharacter { get { return Character != null && Character.Own != null; } }
        /// <summary>The camera that one sees is a part of the screen's film.</summary>
        public bool IsFaceInFilm { get { return Face != null && !HasCameraFilm && Character == null; } }
        /// <summary>One of the programs is louder, quieter or not heard at all: then their own sounds are played.</summary>
        public bool HasOwnMix { get { return Sounds.Exists(s => s.Muted || s.Volume != 1); } }
        public bool HasMicAudio { get { return Camera != null && Camera.HasAudio; } }
        public TimeMap TimeMap { get { return new TimeMap(Clips); } }

        public double OutputDuration
        {
            get
            {
                double sum = 0;
                foreach (Clip c in Clips) sum += c.OutputDuration;
                return sum;
            }
        }

        public string ToText()
        {
            return Json.Write(Json.From(this));
        }

        /// <summary>
        /// Null when the file cannot be used: without an id, a length and a screen recording there is nothing to show;
        /// everything else has a default.
        /// </summary>
        public static Project FromText(string text)
        {
            Project p;
            try
            {
                p = Json.To<Project>(Json.Parse(text));
            }
            catch (FormatException)
            {
                return null;
            }
            if (p == null || !IsTime(p.Duration) || !IsFileName(p.Screen.File)) return null;
            if (p.Camera != null && !IsFileName(p.Camera.File)) return null;
            p.Sounds.RemoveAll(s => !IsFileName(s.File) || !IsTime(s.Start));
            if (p.Sounds.Count > ProgramSound.Most) p.Sounds.RemoveRange(ProgramSound.Most, p.Sounds.Count - ProgramSound.Most);
            bool any = false;
            foreach (Clip c in p.Clips)
            {
                if (!IsTime(c.SourceStart) || !IsTime(c.SourceEnd)) return null;
                any |= c.SourceDuration > 0;
            }
            if (!any)
            {
                p.Clips.Clear();
                p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = p.Duration });
            }
            if (p.Name.Length == 0) p.Name = Text.Get("Adsız Kayıt");
            // Kadraj 2.6 did not note this. But it gave a clip a name with the date.
            p.Screen.Clip |= p.Screen.Game && OldClip.IsMatch(p.Name);
            return p;
        }

        static readonly Regex OldClip = new Regex(@"^(Klip|Clip) \d{1,2} \S+ \d{4} \d\d\.\d\d\.\d\d$");

        static bool IsTime(double t)
        {
            return t >= 0 && t <= LongestDuration;
        }

        /// <summary>
        /// Recordings lie directly in the project folder. A name that leads out of it can only come from a damaged or
        /// prepared project: never open such a file.
        /// </summary>
        public static bool IsFileName(string name)
        {
            return !string.IsNullOrEmpty(name) && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
    }

    /// <summary>A date as Swift stores it: seconds since 2001-01-01 UTC.</summary>
    struct Timestamp : IJsonValue
    {
        static readonly DateTime Epoch = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public double Seconds;

        public static Timestamp Now
        {
            get
            {
                return From(DateTime.UtcNow);
            }
        }

        public static Timestamp From(DateTime utc)
        {
            Timestamp t = new Timestamp();
            t.Seconds = (utc - Epoch).TotalSeconds;
            return t;
        }

        public DateTime Local { get { return Epoch.AddSeconds(Seconds).ToLocalTime(); } }

        public object ToJson()
        {
            return Seconds;
        }

        public bool FromJson(object json)
        {
            if (!(json is double) || !(Math.Abs((double)json) < 3e10)) return false;
            Seconds = (double)json;
            return true;
        }
    }

    /// <summary>
    /// OUTPUT time = time in the edited video (after cuts and speed changes).
    /// SOURCE time = time in the original recording.
    /// </summary>
    sealed class TimeMap
    {
        public struct Entry
        {
            public Clip Clip;
            public double OutputStart, OutputEnd;
        }

        /// <summary>Sums of times end up a little beside the picture at a cut, which belongs to the next clip. The same as on the Mac.</summary>
        const double Rounding = 0.5 / 60000;

        public readonly Entry[] Entries;
        public readonly double OutputDuration;

        public TimeMap(List<Clip> clips)
        {
            List<Entry> list = new List<Entry>();
            double t = 0;
            foreach (Clip c in clips)
            {
                if (c.SourceDuration <= 0) continue;
                Entry e = new Entry();
                e.Clip = c;
                e.OutputStart = t;
                t += c.OutputDuration;
                e.OutputEnd = t;
                list.Add(e);
            }
            Entries = list.ToArray();
            OutputDuration = t;
        }

        /// <summary>The entry that contains output time t (clamped to the ends), -1 without entries.</summary>
        public int IndexAt(double t)
        {
            for (int i = 0; i < Entries.Length; i++) if (t < Entries[i].OutputEnd - Rounding) return i;
            return Entries.Length - 1;
        }

        /// <summary>Source time shown at output time t (clamped).</summary>
        public double SourceTime(double t)
        {
            int i = IndexAt(t);
            return i < 0 ? 0 : SourceTime(Entries[i], t);
        }

        static double SourceTime(Entry e, double t)
        {
            double local = Math.Min(Math.Max(t - e.OutputStart, 0), e.Clip.OutputDuration);
            return e.Clip.SourceStart + local * e.Clip.Speed;
        }

        /// <summary>Like SourceTime, but exactly between two clips the END of the earlier one (right for the end of a range).</summary>
        public double SourceEndTime(double t)
        {
            foreach (Entry e in Entries) if (t <= e.OutputEnd + 1e-9) return SourceTime(e, t);
            return Entries.Length == 0 ? 0 : Entries[Entries.Length - 1].Clip.SourceEnd;
        }

        /// <summary>Output time at which source time s is shown; null if s was cut out.</summary>
        public double? OutputTime(double s)
        {
            foreach (Entry e in Entries)
                if (s >= e.Clip.SourceStart && s <= e.Clip.SourceEnd) return e.OutputStart + (s - e.Clip.SourceStart) / e.Clip.Speed;
            return null;
        }

        /// <summary>Output time for source time s; times that were cut out snap to the nearest kept edge.</summary>
        public double NearestOutputTime(double s)
        {
            double? exact = OutputTime(s);
            if (exact.HasValue) return exact.Value;
            double best = 0, distance = double.PositiveInfinity;
            foreach (Entry e in Entries)
            {
                double d = Math.Abs(s - e.Clip.SourceStart);
                if (d < distance) { distance = d; best = e.OutputStart; }
                d = Math.Abs(s - e.Clip.SourceEnd);
                if (d < distance) { distance = d; best = e.OutputEnd; }
            }
            return best;
        }
    }

    /// <summary>Cursor position, normalized to the recorded area: (0,0) = TOP-LEFT. Outside 0 ... 1 beside that area.</summary>
    struct CursorSample
    {
        [Required] public double T, X, Y;
    }

    /// <summary>Mouse button press. 0 = left, 1 = right, 2 = other.</summary>
    struct ClickEvent
    {
        [Required] public double T, X, Y;
        public int Button;
    }

    /// <summary>A pressed keyboard shortcut, one text per key: "Ctrl", "Shift", "K".</summary>
    sealed class KeyPress : Model
    {
        [Required] public double T;
        [Required] public List<string> Keys = new List<string>();
    }

    /// <summary>Why something is hidden: a window that the user has not allowed, a text that was read and is private, or one that nobody had read in time.</summary>
    enum HiddenKind { Window, Text, Unread }

    /// <summary>Something on the screen that is not to be seen. Position in fractions of the whole recording, times in SOURCE seconds.</summary>
    struct HiddenPlace
    {
        /// <summary>Longer than any recording</summary>
        public const double Forever = 1000000;
        [Required] public double Start, End, X, Y, Width, Height;
        public HiddenKind Kind;

        public bool Contains(double t, double x, double y)
        {
            return t >= Start && t < End && x >= X && x < X + Width && y >= Y && y < Y + Height;
        }
    }

    /// <summary>Everything recorded besides the media files (events.json). Times are SOURCE seconds, sorted.</summary>
    sealed class RecordingEvents : Model
    {
        /// <summary>Size of the recorded area in points; 0 = unknown, the renderer then goes by the size of the video.</summary>
        public double CaptureWidth, CaptureHeight;
        public List<CursorSample> Cursor = new List<CursorSample>();
        public List<ClickEvent> Clicks = new List<ClickEvent>();
        public List<KeyPress> Keys = new List<KeyPress>();
        /// <summary>The moments that the user marked while recording, to find them again when editing.</summary>
        public List<double> Marks = new List<double>();
        /// <summary>The moments in which the user got loud, where Kadraj has listened for that while recording.</summary>
        public List<double> Reactions = new List<double>();
        /// <summary>How many messages came in the chat of the stream, for every ChatStep seconds. Nothing of who wrote or what.</summary>
        public List<int> Chat = new List<int>();
        public const double ChatStep = 2;
        /// <summary>What a stream did not show of the screen meanwhile (ShieldNotes).</summary>
        public List<HiddenPlace> Hidden = new List<HiddenPlace>();
        /// <summary>
        /// What was to be hidden after this moment nobody has noted. 0: there was no stream with a shield, or nothing of it is known.
        /// HiddenPlace.Forever: nothing is missing.
        /// </summary>
        public double ShieldedUntil;
        /// <summary>What is said; null if nobody had it written down. It has a file of its own and may come later.</summary>
        [Transient] public volatile SpokenText Spoken;
        /// <summary>There is a text, but its file could not be opened.</summary>
        [Transient] public bool IsTextBusy;
        /// <summary>What a character does in this recording; null as long as nobody has listened to the voice for it.</summary>
        [Transient] public volatile CharacterMotion Motion;

        /// <summary>What there is to find again: the marks and the reactions, in order.</summary>
        public List<double> Moments
        {
            get
            {
                List<double> all = new List<double>(Marks);
                all.AddRange(Reactions);
                all.Sort();
                return all;
            }
        }

        /// <summary>Everything that the folder of a recording has besides the project.</summary>
        public static RecordingEvents Of(Project p, string folder)
        {
            RecordingEvents e = Load(Path.Combine(folder, Project.EventsFileName));
            e.LoadText(p, folder);
            return e;
        }

        public void LoadText(Project p, string folder)
        {
            Transcript t = Transcript.Load(Path.Combine(folder, Project.TranscriptFileName), out IsTextBusy);
            if (t != null) Spoken = new SpokenText(t, p.Duration);
        }

        public static RecordingEvents Load(string path)
        {
            try
            {
                RecordingEvents e = Json.To<RecordingEvents>(Json.Parse(File.ReadAllText(path)));
                if (e != null) return e;
            }
            catch (FormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new RecordingEvents();
        }

        public void Save(string path)
        {
            Files.WriteSafely(path, Json.Write(Json.From(this), false));
        }
    }

    static class Files
    {
        /// <summary>Writes beside the file and swaps, so that a crash, a full disk or a power cut never leaves half a file.</summary>
        public static void WriteSafely(string path, string text)
        {
            string temporary = path + ".tmp";
            byte[] data = new System.Text.UTF8Encoding(false).GetBytes(text);
            using (FileStream f = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);      // otherwise the new name may reach the disk before the contents
            }
            Move(temporary, path);
        }

        /// <summary>As WriteSafely, unless the file no longer has the old text, as File.ReadAllText reads it: then nothing
        /// is written, and the answer is false. What takes time comes first, and the file is looked at again right before
        /// each try. Whoever writes it with InTurn does not come in between.</summary>
        public static bool WriteIfStill(string path, string text, string old)
        {
            const uint replace = 1, copyAllowed = 2, writeThrough = 8;
            const int denied = 5, inUse = 32, pause = 30;
            // Not the name that WriteSafely uses: an editor may be saving the same file.
            string temporary = path + ".claude";
            byte[] data = new System.Text.UTF8Encoding(false).GetBytes(text);
            using (FileStream f = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            for (int patience = 300; ; patience -= pause)
            {
                int error = 0;
                bool isStill = false, isDone = false;
                InTurn(path, delegate
                {
                    isStill = TextOf(path) == old;
                    if (isStill) isDone = MoveFileEx(temporary, path, replace | copyAllowed | writeThrough);
                    if (!isDone) error = Marshal.GetLastWin32Error();
                });
                if (isDone) return true;
                if (!isStill) break;
                // Somebody is reading it, and may write it next.
                if (patience > 0 && (error == denied || error == inUse))
                {
                    System.Threading.Thread.Sleep(pause);
                    continue;
                }
                File.Delete(temporary);
                string message = new System.ComponentModel.Win32Exception(error).Message;
                if (error == denied) throw new UnauthorizedAccessException(message);
                throw new IOException(message);
            }
            File.Delete(temporary);
            return false;
        }

        /// <summary>
        /// One after the other, also when another Kadraj wants to write the same file: the one of Claude and the one with the
        /// editor are two. Nobody waits for long, and without a turn it is done all the same.
        /// </summary>
        public static void InTurn(string path, Action write)
        {
            string name;
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                name = "Local\\Kadraj-" + BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())), 0, 16).Replace("-", "");
            System.Threading.Mutex turn = null;
            bool isMine = false;
            try
            {
                turn = new System.Threading.Mutex(false, name);
                isMine = turn.WaitOne(1000);
            }
            catch (System.Threading.AbandonedMutexException)
            {
                isMine = true;      // the other one has ended in the middle of it
            }
            catch (UnauthorizedAccessException) { }     // it belongs to a Kadraj that runs as administrator
            catch (IOException) { }
            catch (System.Threading.WaitHandleCannotBeOpenedException) { }
            try
            {
                write();
            }
            finally
            {
                if (isMine) turn.ReleaseMutex();
                if (turn != null) turn.Dispose();
            }
        }

        /// <summary>As File.ReadAllText; null if it cannot be read.</summary>
        static string TextOf(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>Puts a file in its final place, where it may replace an older one, in a single step.</summary>
        /// <param name="patience">Milliseconds. A virus scanner or a backup may be looking at the old file, but not for long.</param>
        /// <param name="mayReplace">Otherwise an IOException says that there is such a file.</param>
        public static void Move(string from, string to, int patience = 300, bool mayReplace = true)
        {
            const uint replace = 1, copyAllowed = 2, writeThrough = 8;
            const int denied = 5, inUse = 32, pause = 30;
            int error;
            while (true)
            {
                if (MoveFileEx(from, to, (mayReplace ? replace : 0) | copyAllowed | writeThrough)) return;
                error = Marshal.GetLastWin32Error();
                if (patience <= 0 || error != denied && error != inUse) break;
                System.Threading.Thread.Sleep(pause);
                patience -= pause;
            }
            string message = new System.ComponentModel.Win32Exception(error).Message;
            if (error == denied) throw new UnauthorizedAccessException(message);
            throw new IOException(message);
        }

        [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct FindData
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Tag, Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string ShortName;
        }

        [DllImport("kernel32.dll", EntryPoint = "FindFirstFileW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern IntPtr FindFirstFile(string path, out FindData found);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool FindClose(IntPtr search);

        /// <summary>
        /// A name that leads somewhere else: a junction or a symbolic link. What a cloud keeps in step has a mark of that kind as
        /// well, but it is where it seems to be.
        /// </summary>
        public static bool IsLink(string path)
        {
            const uint reparsePoint = 0x400, isSurrogate = 0x20000000;
            FindData found;
            IntPtr search = FindFirstFile(path, out found);
            if (search == new IntPtr(-1)) return false;
            FindClose(search);
            return (found.Attributes & reparsePoint) != 0 && (found.Tag & isSurrogate) != 0;
        }

        /// <summary>
        /// Makes a folder inside of another one that may come from somebody else. If there is a link with this name, it goes, and
        /// what it leads to stays as it is: otherwise things would be written and deleted there.
        /// </summary>
        public static void CreateFolder(string path)
        {
            if (IsLink(path)) Directory.Delete(path);
            Directory.CreateDirectory(path);
        }

        /// <summary>Gives a file a second name. False if the disk cannot do that; GetLastWin32Error tells why.</summary>
        public static bool Link(string file, string second)
        {
            return CreateHardLink(second, file, IntPtr.Zero);
        }

        /// <summary>Only for tests: a disk that takes its time, milliseconds for every piece.</summary>
        internal static int CopyDelay;

        /// <summary>Copies a large file. Nothing is left of the copy if it is cancelled or fails.</summary>
        /// <param name="done">0 ... 1</param>
        public static void Copy(string from, string to, System.Threading.CancellationToken cancel, Action<double> done)
        {
            const uint failIfExists = 1, goOn = 0, stop = 1;
            CopyProgress progress = delegate(long size, long copied, long streamSize, long streamCopied, uint stream, uint reason, IntPtr source, IntPtr target, IntPtr data)
            {
                if (CopyDelay > 0) System.Threading.Thread.Sleep(CopyDelay);
                if (cancel.IsCancellationRequested) return stop;
                if (size > 0) done(copied / (double)size);
                return goOn;
            };
            int cancelled = 0;
            bool worked = CopyFileEx(from, to, progress, IntPtr.Zero, ref cancelled, failIfExists);
            int error = Marshal.GetLastWin32Error();
            GC.KeepAlive(progress);
            if (worked) return;
            cancel.ThrowIfCancellationRequested();
            throw new IOException(new System.ComponentModel.Win32Exception(error).Message, unchecked((int)0x80070000) | error);
        }

        delegate uint CopyProgress(long size, long copied, long streamSize, long streamCopied, uint stream, uint reason, IntPtr source, IntPtr target, IntPtr data);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = false)]
        static extern bool MoveFileEx(string from, string to, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateHardLink(string name, string existing, IntPtr security);

        [DllImport("kernel32.dll", EntryPoint = "CopyFileExW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CopyFileEx(string from, string to, CopyProgress progress, IntPtr data, ref int cancel, uint flags);
    }
}
