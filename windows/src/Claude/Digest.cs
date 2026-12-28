using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Kadraj.Characters;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Claude
{
    /// <summary>A recording as text: what Claude knows of it before it looks at any picture.</summary>
    static class Digest
    {
        public static string NoText { get { return "there is no text of what is said. The user can have it written down in Kadraj (\"" + App.Text.Get("Yazıya Dök") + "\")."; } }

        /// <summary>A pause of this length begins a new line: there is a good place for a cut (seconds).</summary>
        const double LinePause = 0.6;
        /// <summary>So much of the silence beside a word is needed for its quiet beginning and for its end to be heard (seconds).</summary>
        const double BeforeWord = 0.1, BehindWord = 0.2;
        /// <summary>In a part of at most this length every word has its time (seconds).</summary>
        const double EveryWord = 60;
        /// <summary>Two clicks that are this close are one double click (seconds, fraction of the recording).</summary>
        const double DoubleTime = 0.5, DoubleDistance = 0.01;
        /// <summary>The mouse rests if it stays this long within this distance.</summary>
        const double RestTime = 2, RestDistance = 0.015;
        /// <summary>More clicks or keys than this are only counted: in games there are hundreds.</summary>
        const int MostEvents = 150;
        const int MostRests = 40, Fields = 60;
        /// <summary>At least so many clicks, each this soon after the one before and about as far from the first, are told in one line (seconds, fraction of the recording).</summary>
        const int Burst = 4;
        const double BurstTime = 3, BurstDistance = 0.05;
        /// <summary>Games hold the mouse in the middle. That says nothing.</summary>
        const double Middle = 0.02;
        /// <summary>Between these somebody is said to speak. If there are too many, only longer pauses count (seconds).</summary>
        const double VoicePause = 0.8;
        /// <summary>Speech that is longer than this has to be cut somewhere in between: in a pause of at least this length, with this distance to the next one (seconds).</summary>
        const double LongSpeech = 8, ShortPause = 0.3, PauseDistance = 2;
        /// <summary>Two sounds that get loud within this time get loud together (seconds).</summary>
        const double Together = 2;
        /// <summary>Below this a voice is quiet, other sound is quiet, and nobody hears it any more (dB).</summary>
        const double QuietVoice = -26, Quiet = -38, HardlyAudible = -50;
        /// <summary>Answers that are longer than this come in parts (characters).</summary>
        const int Longest = 24000;

        struct Line
        {
            public double Time;
            public string Text;
        }

        static string Say(double number, int digits = 2)
        {
            return Arguments.Say(number, digits);
        }

        static string Place(double x, double y)
        {
            return Say(x, 3) + "," + Say(y, 3);
        }

        // ------------------------------------------------------------------ In one line

        /// <summary>The beginning of the id is enough to tell recordings apart, and easier to repeat.</summary>
        public static string IdOf(Guid id)
        {
            return id.ToString("N").Substring(0, 8);
        }

        /// <param name="original">For a version that Claude has made: what it was made from</param>
        public static string Card(Project p, Guid? original, bool hasText)
        {
            List<string> parts = new List<string> { p.CreatedAt.Local.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), Say(p.Duration, 1) + " s recorded" };
            if (Math.Abs(p.OutputDuration - p.Duration) > 0.1) parts.Add(Say(p.OutputDuration, 1) + " s in the video");
            parts.AddRange(Contents(p, hasText));
            if (original.HasValue) parts.Add("YOUR VERSION of " + IdOf(original.Value));
            return IdOf(p.Id) + " \"" + p.Name + "\": " + string.Join(", ", parts);
        }

        static List<string> Contents(Project p, bool hasText)
        {
            List<string> parts = new List<string>();
            string size = " " + p.Screen.PixelWidth + "x" + p.Screen.PixelHeight;
            parts.Add((p.Screen.IsFilm ? "ready video" : p.Screen.IsCamera ? "camera alone" : p.Screen.Game ? "game" : p.Screen.Kind == "window" ? "window" : "screen") + size);
            if (p.HasCameraFilm) parts.Add("camera");
            else if (p.Face != null) parts.Add("face inside of the picture");
            if (p.Character != null) parts.Add("a character (" + EditPlan.WordOf(p.Character) + ") in place of the camera");
            if (p.HasMicAudio) parts.Add(p.Screen.IsFilm ? "sound" : "microphone");
            if (p.Screen.HasSystemAudio) parts.Add("sound of the computer");
            parts.Add(hasText ? "text of what is said" : "no text");
            return parts;
        }

        // ------------------------------------------------------------------ What happens

        /// <param name="isPart">Only a part was asked for.</param>
        /// <param name="microphone">Null: there is none</param>
        /// <param name="computer">Its sound. Null: there is none</param>
        /// <param name="camera">Where a camera seems to be inside of the picture; null: nobody has looked, or there is none</param>
        public static string Write(Project p, RecordingEvents events, Guid? original, double from, double to, bool isPart, Listening microphone, Listening computer, Area? camera = null)
        {
            StringBuilder b = new StringBuilder();
            b.Append(Card(p, original, events.Spoken != null)).Append('\n');
            if (events.IsTextBusy) b.Append("Its text cannot be read at the moment, another program has the file.\n");
            List<Line> lines = new List<Line>();
            List<string> hints = new List<string>();
            WordTimes voice = events.Spoken == null ? VoiceOf(microphone, p) : null;
            if (events.Spoken != null) AddSentences(lines, p, events.Spoken, from, to, isPart && to - from <= EveryWord);
            else if (voice != null) AddVoice(hints, voice, p.Screen.IsFilm, p.Duration, from, to);
            AddMarks(lines, events, from, to);
            AddClicks(lines, hints, events, from, to);
            AddKeys(lines, hints, events, from, to);
            if (p.Screen.HasPointer && events.Clicks.Count <= MostEvents) AddRests(lines, events, from, to);
            List<Peak> loud = AddLoudness(hints, p.Screen.IsFilm ? "The sound of the video" : "The microphone", QuietVoice, microphone, from, to), others = AddLoudness(hints, "The sound of the computer", Quiet, computer, from, to);
            List<Peak> both = loud.FindAll(delegate(Peak a) { return others.Exists(delegate(Peak o) { return Math.Abs(o.Time - a.Time) < Together; }); });
            if (both.Count > 0) hints.Add("Both get louder together at: " + string.Join(", ", both.Select(b1 => Say(b1.Time, 1))) + ". Mostly something happens there.");
            if (camera.HasValue) hints.Add("A camera seems to be a part of the picture, with a face that stays in its place: " + Sides(camera.Value) + ". For a vertical clip with the face above, give that to face.");
            if (events.Spoken == null) hints.Add((p.HasMicAudio ? "T" + NoText.Substring(1) + " " : "") + "Use look to see what happens.");

            b.Append("\nWHAT HAPPENS").Append(isPart ? " from " + Say(from) + " to " + Say(to) : "").Append(" (seconds of the recording; places x,y as fractions, 0,0 = top left)\n");
            int budget = Longest;
            double? rest = null;
            foreach (Line line in lines.OrderBy(l => l.Time))
            {
                budget -= line.Text.Length + 1;
                if (budget < 0)
                {
                    rest = line.Time;
                    break;
                }
                b.Append(line.Text).Append('\n');
            }
            if (lines.Count == 0) b.Append("Nothing that could be told in words.\n");
            // Rounded up, the first of the rest would never be told.
            if (rest.HasValue) b.Append("... The rest: read_recording with from ").Append(Say(Math.Floor(rest.Value * 100) / 100)).Append('\n');
            foreach (string hint in hints) b.Append("\n").Append(hint).Append('\n');
            b.Append("\nHOW IT IS EDITED NOW\n").Append(Edit(p, events));
            return b.ToString();
        }

        /// <summary>A word with the silence that it needs. Cuts on these borders and anywhere outside of them lose nothing of it.</summary>
        public static Passage Around(SpokenText spoken, int word)
        {
            SpokenItem item = spoken.Items[spoken.Places[word]];
            return new Passage { Start = Math.Max(item.From, spoken.Words[word].Start - BeforeWord), End = Math.Min(item.To, spoken.Words[word].End + BehindWord) };
        }

        static void AddSentences(List<Line> lines, Project p, SpokenText spoken, double from, double to, bool isExact)
        {
            string[] texts = spoken.Texts(p.Corrections);
            for (int s = 0; s + 1 < spoken.Transcript.Firsts.Length; s++)
            {
                int end = spoken.Transcript.Firsts[s + 1];
                for (int first = spoken.Transcript.Firsts[s], last; first < end; first = last + 1)
                {
                    last = first;
                    while (last + 1 < end && Around(spoken, last + 1).Start - Around(spoken, last).End < LinePause) last++;
                    double start = Around(spoken, first).Start, stop = Around(spoken, last).End;
                    if (stop <= from || start >= to) continue;
                    List<string> words = new List<string>();
                    for (int i = first; i <= last; i++)
                        if (texts[i].Length > 0) words.Add(isExact ? "[" + Say(Around(spoken, i).Start) + "]" + texts[i] : texts[i]);
                    if (words.Count > 0) lines.Add(new Line { Time = start, Text = Say(start) + "-" + Say(stop) + " says: " + string.Join(" ", words) });
                }
            }
        }

        static void AddMarks(List<Line> lines, RecordingEvents events, double from, double to)
        {
            foreach (double t in events.Marks) if (t >= from && t <= to) lines.Add(new Line { Time = t, Text = Say(t) + " MARK: the user marked this moment while recording" });
            foreach (double t in events.Reactions) if (t >= from && t <= to) lines.Add(new Line { Time = t, Text = Say(t) + " REACTION: here the user began to shout or to laugh out loud, much louder than they usually speak" });
        }

        static void AddClicks(List<Line> lines, List<string> hints, RecordingEvents events, double from, double to)
        {
            List<ClickEvent> clicks = events.Clicks.FindAll(delegate(ClickEvent c) { return c.T >= from && c.T <= to && c.X >= 0 && c.X <= 1 && c.Y >= 0 && c.Y <= 1; });
            if (clicks.Count > MostEvents)
            {
                hints.Add(clicks.Count + " clicks, too many to list. " + Rate(clicks.ConvertAll(delegate(ClickEvent c) { return c.T; }), from, to));
                return;
            }
            for (int i = 0; i < clicks.Count; i++)
            {
                ClickEvent c = clicks[i];
                int last = i;
                while (last + 1 < clicks.Count && clicks[last + 1].T - clicks[last].T < BurstTime && Math.Abs(clicks[last + 1].X - c.X) < BurstDistance && Math.Abs(clicks[last + 1].Y - c.Y) < BurstDistance) last++;
                if (last - i + 1 >= Burst)
                {
                    int right = clicks.GetRange(i, last - i + 1).FindAll(delegate(ClickEvent each) { return each.Button == 1; }).Count;
                    lines.Add(new Line { Time = c.T, Text = Say(c.T) + "-" + Say(clicks[last].T) + " " + (last - i + 1) + " clicks around " + Place(c.X, c.Y) + (right > 0 ? ", " + right + " of them right" : "") });
                    i = last;
                    continue;
                }
                bool isDouble = i + 1 < clicks.Count && clicks[i + 1].Button == c.Button && clicks[i + 1].T - c.T < DoubleTime
                    && Math.Abs(clicks[i + 1].X - c.X) < DoubleDistance && Math.Abs(clicks[i + 1].Y - c.Y) < DoubleDistance;
                lines.Add(new Line { Time = c.T, Text = Say(c.T) + (isDouble ? " double click " : c.Button == 1 ? " right click " : c.Button == 0 ? " click " : " middle click ") + Place(c.X, c.Y) });
                if (isDouble) i++;
            }
        }

        static void AddKeys(List<Line> lines, List<string> hints, RecordingEvents events, double from, double to)
        {
            List<KeyPress> keys = events.Keys.FindAll(delegate(KeyPress k) { return k.T >= from && k.T <= to; });
            if (keys.Count > MostEvents) hints.Add(keys.Count + " keyboard shortcuts, too many to list. " + Rate(keys.ConvertAll(delegate(KeyPress k) { return k.T; }), from, to));
            else foreach (KeyPress k in keys) lines.Add(new Line { Time = k.T, Text = Say(k.T) + " keys " + string.Join("+", k.Keys) });
        }

        /// <summary>How many there are when, as far as it fits into one line.</summary>
        static string Rate(List<double> times, double from, double to)
        {
            double field = Math.Max(5, Math.Ceiling((to - from) / Fields));
            int[] counts = new int[(int)Math.Ceiling((to - from) / field) + 1];
            foreach (double t in times) counts[(int)((t - from) / field)]++;
            List<string> parts = new List<string>();
            for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) parts.Add(Say(from + i * field, 0) + ": " + counts[i]);
            return "How many begin in the " + Say(field, 0) + " s after each time: " + string.Join(", ", parts);
        }

        /// <summary>Where the mouse stays in one place, something is mostly being shown or talked about. The longest ones.</summary>
        static void AddRests(List<Line> lines, RecordingEvents events, double from, double to)
        {
            List<CursorSample> way = events.Cursor;
            List<KeyValuePair<double, Line>> rests = new List<KeyValuePair<double, Line>>();
            for (int i = 0; i < way.Count; )
            {
                int last = i;
                while (last + 1 < way.Count && Math.Abs(way[last + 1].X - way[i].X) < RestDistance && Math.Abs(way[last + 1].Y - way[i].Y) < RestDistance) last++;
                // The next sample belongs to the way away from there; until then it rested.
                double start = Math.Max(way[i].T, from), end = Math.Min(last + 1 < way.Count ? way[last + 1].T : way[last].T, to);
                bool isHeld = Math.Abs(way[i].X - 0.5) < Middle && Math.Abs(way[i].Y - 0.5) < Middle;
                if (end - start >= RestTime && !isHeld && way[i].X >= 0 && way[i].X <= 1 && way[i].Y >= 0 && way[i].Y <= 1)
                    rests.Add(new KeyValuePair<double, Line>(end - start, new Line { Time = start, Text = Say(start) + "-" + Say(end) + " mouse rests at " + Place(way[i].X, way[i].Y) }));
                i = last + 1;
            }
            foreach (KeyValuePair<double, Line> rest in rests.OrderByDescending(r => r.Key).Take(MostRests)) lines.Add(rest.Value);
        }

        /// <summary>When somebody speaks. Null: nobody can be heard, or not yet.</summary>
        public static WordTimes VoiceOf(Listening microphone, Project p)
        {
            WordTimes voice = microphone == null || !microphone.IsDone || microphone.Power == null ? null : new WordTimes(microphone.Power, p.Duration);
            return voice == null || voice.IsSilent ? null : voice;
        }

        /// <param name="isFilm">Its sound can be anything, not only a voice.</param>
        static void AddVoice(List<string> hints, WordTimes voice, bool isFilm, double duration, double from, double to)
        {
            List<Passage> whole = new List<Passage> { new Passage { Start = 0, End = duration } }, parts;
            double shortest = VoicePause;
            while (true)
            {
                parts = Passage.Without(whole, voice.Pauses(shortest)).FindAll(delegate(Passage p) { return p.End > from && p.Start < to; });
                if (parts.Count <= MostEvents || shortest > 60) break;
                shortest *= 2;
            }
            hints.Add((isFilm ? "Somebody speaks, or something else sounds, at: " : "Somebody speaks at: ") + (parts.Count == 0 ? "no time" : string.Join(", ", parts.Select(p => Say(p.Start, 1) + "-" + Say(p.End, 1)))));

            // The longest pauses are the best places for a cut.
            List<double> cuts = new List<double>();
            foreach (Passage pause in voice.Pauses(ShortPause).OrderByDescending(p => p.Length))
            {
                double middle = (pause.Start + pause.End) / 2;
                if (cuts.Count == MostEvents) break;
                if (middle > from && middle < to && parts.Exists(delegate(Passage p) { return p.Length > LongSpeech && pause.Start > p.Start && pause.End < p.End; })
                    && !cuts.Exists(delegate(double c) { return Math.Abs(c - middle) < PauseDistance; })) cuts.Add(middle);
            }
            cuts.Sort();
            if (cuts.Count > 0) hints.Add("Short pauses inside of the longer parts, where a cut loses no syllable either: " + string.Join(", ", cuts.Select(c => Say(c))));
        }

        /// <returns>The loudest moments</returns>
        static List<Peak> AddLoudness(List<string> hints, string what, double quiet, Listening sound, double from, double to)
        {
            if (sound == null) return new List<Peak>();
            Loudness loudness = sound.IsDone && sound.Power != null ? Hearing.Measure(sound.Power, from, to) : null;
            if (loudness == null)
            {
                hints.Add(what + (sound.IsDone ? sound.Power == null ? " cannot be read." : " is silent." : " is still being listened to (" + Say(sound.Progress * 100, 0) + " %). Call this again a little later to learn when it is loud and when somebody speaks."));
                return new List<Peak>();
            }
            string how = loudness.Usual < HardlyAudible ? ", which can hardly be heard" : loudness.Usual < quiet ? ", which is quiet" : "";
            hints.Add(what + " is usually at " + Say(loudness.Usual, 0) + " dB" + how + "."
                + (loudness.Peaks.Count == 0 ? "" : " Clearly louder at: " + string.Join(", ", loudness.Peaks.Select(p => Say(p.Time, 1) + " (+" + Say(p.Above, 0) + " dB)"))));
            return loudness.Peaks;
        }

        // ------------------------------------------------------------------ How it is edited

        static readonly string[] Views = { "corner", "beside", "full", "hidden" };

        static string StyleOf(SubtitleStyle s)
        {
            SubtitleDesign design = SubtitleDesign.All.Find(d => d.Matches(s));
            return design == null ? "" : "style " + design.Id + ", ";
        }

        static string NameOf(object value)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in value.ToString())
            {
                if (char.IsUpper(c) && b.Length > 0) b.Append(' ');
                b.Append(char.ToLowerInvariant(c));
            }
            return b.ToString();
        }

        static string Placement(IPlacement at)
        {
            string view = Views[(int)at.Kind];
            if (at.Kind == LayoutKind.Split) return view + " (" + NameOf(at.Side) + ", share " + Say(at.Share) + ")";
            if (at.Kind != LayoutKind.Bubble) return view;
            return view + " (" + (at.Place == null ? NameOf(at.Corner) : "place " + Place(at.Place.X, at.Place.Y)) + ", size " + Say(at.Size) + ")";
        }

        /// <summary>What of the recording lies under a camera that is seen over it, while nothing is enlarged.</summary>
        static string Covered(Project p, IPlacement at, int width, int height)
        {
            if (at.Kind != LayoutKind.Bubble) return "";
            Arrangement a = new Arrangement(p, at, width, height);
            if (!a.Screen.HasValue || !a.Camera.HasValue) return "";
            Area screen = a.Screen.Value, under = a.Camera.Value.Intersect(screen), crop = Scene.CropOf(p);
            if (under.Width <= 0 || under.Height <= 0) return ", covers nothing of the recording";
            return ", covers x " + Say(crop.Left + (under.Left - screen.Left) / screen.Width * crop.Width) + "-" + Say(crop.Left + (under.Right - screen.Left) / screen.Width * crop.Width)
                + ", y " + Say(crop.Top + (under.Top - screen.Top) / screen.Height * crop.Height) + "-" + Say(crop.Top + (under.Bottom - screen.Top) / screen.Height * crop.Height) + " of the recording";
        }

        static string Sides(Area a)
        {
            return "left " + Say(a.Left, 3) + ", top " + Say(a.Top, 3) + ", right " + Say(a.Right, 3) + ", bottom " + Say(a.Bottom, 3);
        }

        static double Size(Area? a)
        {
            return a.HasValue ? a.Value.Width * a.Value.Height : 0;
        }

        /// <summary>The whole edit, with the same words as the fields of edit_recording.</summary>
        public static string Edit(Project p, RecordingEvents events)
        {
            StringBuilder b = new StringBuilder();
            int width, height;
            Scene.CanvasSize(p, 1920, out width, out height);
            b.Append("Video: " + Say(p.OutputDuration, 1) + " s, shape " + EditPlan.Shapes[(int)p.Style.Aspect] + " (" + width + "x" + height + ")\n");
            TimeMap map = p.TimeMap;
            if (map.Entries.Length == 1 && map.Entries[0].Clip.SourceDuration >= p.Duration - 0.05 && map.Entries[0].Clip.Speed == 1) b.Append("keep: everything, nothing is cut\n");
            else
            {
                b.Append("keep: " + map.Entries.Length + " parts\n");
                for (int i = 0; i < map.Entries.Length && i < MostEvents; i++)
                {
                    TimeMap.Entry e = map.Entries[i];
                    b.Append("  " + Say(e.Clip.SourceStart) + "-" + Say(e.Clip.SourceEnd) + (e.Clip.Speed == 1 ? "" : " at speed " + Say(e.Clip.Speed)) + " -> in the video " + Say(e.OutputStart, 1) + "-" + Say(e.OutputEnd, 1) + "\n");
                }
                if (map.Entries.Length > MostEvents) b.Append("  ... and " + (map.Entries.Length - MostEvents) + " more\n");
            }
            if (p.Character != null) b.Append("character: " + EditPlan.WordOf(p.Character) + (p.IsCutOut ? ", without a card" : "") + (p.HasMicAudio ? ", speaks with the recorded voice\n" : ", does not speak: there is no microphone in this recording\n"));
            if (p.IsFaceInFilm) b.Append("face: " + Sides(Scene.FaceOf(p)) + " of the recording counts as the camera\n");
            if (p.HasCameraVideo)
            {
                b.Append("camera: " + Placement(p.CameraStyle) + ", " + (p.CameraStyle.Shape == CameraShape.RoundedRect ? "rounded" : NameOf(p.CameraStyle.Shape)) + Covered(p, p.CameraStyle, width, height) + "\n");
                if (p.Layouts.Count > 0) b.Append("camera_parts:\n");
                foreach (LayoutPart l in p.Layouts) b.Append("  " + Say(l.Start) + "-" + Say(l.End) + " " + Placement(l) + Covered(p, l, width, height) + (l.IsAuto ? " (made automatically)" : "") + "\n");
            }
            b.Append(p.Zooms.Count == 0 ? "zooms: none\n" : "zooms:\n");
            foreach (Zoom z in p.Zooms)
                b.Append("  " + Say(z.Start) + "-" + Say(z.End) + " scale " + Say(z.Scale) + (z.Focus.Manual ? " at " + Place(z.Focus.X, z.Focus.Y) : " follows the mouse") + (z.IsAuto ? " (made automatically)" : "") + "\n");
            Area crop = Scene.CropOf(p);
            if (p.Crop != null) b.Append("crop: " + Sides(crop) + (Arrangement.IsFilled(p) ? ", which fills its place in the video" : "") + "\n");
            b.Append("frame: margin " + Say(p.Style.Padding, 3) + ", corner_radius " + Say(p.Style.CornerRadius, 0) + ", background " + (p.Style.Background.Kind == BackgroundKind.Video ? "blur" : NameOf(p.Style.Background.Kind)) + "\n");
            Arrangement main = new Arrangement(p, p.CameraStyle, width, height);
            double seen = main.Kind == LayoutKind.Split ? Size(main.Screen) + Size(main.Camera) : main.Kind == LayoutKind.Camera ? Size(main.Camera) : Size(main.Screen);
            if (seen < 0.6 * width * height)
                b.Append("  " + (main.Kind == LayoutKind.Split ? "Recording and camera fill" : "The recording fills") + " only " + Say(seen / (width * (double)height) * 100, 0) + " % of the picture.\n");
            if (p.Screen.HasPointer) b.Append("pointer: " + (p.CursorStyle.Visible ? "visible, size " + Say(p.CursorStyle.Size) : "not visible") + "\n");
            if (events.Spoken != null) b.Append("subtitles: " + (p.Subtitles.Visible ? StyleOf(p.Subtitles) + NameOf(p.Subtitles.Look) + ", " + NameOf(p.Subtitles.Length) + ", " + NameOf(p.Subtitles.Position) : "off") + "\n");
            List<Mask> found = p.Masks.FindAll(m => m.Origin != null);
            if (found.Count > 0)
                b.Append("hidden: " + found.Count + (found.Count == 1 ? " place" : " places") + " between " + Say(found.Min(m => m.Start)) + " and " + Say(found.Max(m => m.End)) + ", covered by Kadraj because "
                    + (found.Exists(m => m.Origin == MaskOrigin.Shield) ? "a stream did not show them either" : "they looked private") + ". They stay covered; only the user can open them in the editor.\n");
            foreach (Mask m in p.Masks.FindAll(x => x.Origin == null))
                b.Append("hidden: " + Say(m.Start) + "-" + Say(m.End) + " " + NameOf(m.Kind) + " from " + Place(m.X, m.Y) + " to " + Place(m.X + m.Width, m.Y + m.Height) + "\n");
            List<string> sound = new List<string>();
            if (p.HasMicAudio) sound.Add("microphone " + (p.Audio.MicMuted ? "off" : Say(p.Audio.MicVolume)) + (p.Screen.IsFilm ? " (the whole sound of this video)" : ""));
            if (p.Screen.HasSystemAudio) sound.Add("computer " + (p.Audio.SystemMuted ? "off" : Say(p.Audio.SystemVolume)));
            b.Append("sound: " + (sound.Count == 0 ? "none" : string.Join(", ", sound)) + "\n");
            return b.ToString();
        }
    }
}
