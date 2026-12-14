using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>A part of a recording in which nothing happens, seconds of the recording.</summary>
    struct IdlePart
    {
        public double Start, End;
        public double Length { get { return End - Start; } }
    }

    /// <summary>
    /// What counts as "nothing happens": the mouse rests, nothing is clicked, nothing can be heard and the screen stays as
    /// it is. The same rules as on the Mac (IdleParts.swift).
    /// </summary>
    static class IdleRules
    {
        /// <summary>Shorter rests belong to every recording (seconds).</summary>
        public const double Shortest = 2;
        /// <summary>So much of a rest stays untouched where it borders on something.</summary>
        public const double Margin = 0.3;
        /// <summary>The length of one field of the tables: true = something happens.</summary>
        public const double Step = 0.05;
        /// <summary>Pictures are compared in this distance.</summary>
        public const double PictureStep = 0.5;
        /// <summary>The mouse has to move this far (points); nobody holds it quite still.</summary>
        const double Distance = 3;
        /// <summary>A click or a key has an effect for a moment.</summary>
        const double Effect = 0.3;
        /// <summary>Less than this of an idle part in a clip is not worth a cut.</summary>
        public const double Worth = 0.5;
        // Whoever speaks into a camera pauses more briefly than a screen rests, and only the voice tells where: the
        // picture of a camera never stands still. So there the pauses of the voice are the idle parts, see WordTimes.Pauses.
        /// <summary>
        /// The pauses that can be asked for, and the one that is asked for at first (seconds). Shorter ones are inside of
        /// sentences: whoever cuts them loses syllables.
        /// </summary>
        public const double TightestPause = 0.6, CalmestPause = 2, StandardPause = 0.8;
        /// <summary>Less than this of a pause in a clip is not worth a cut.</summary>
        public const double PauseWorth = 0.3;

        /// <summary>See Worth, for this recording.</summary>
        public static double WorthIn(Project p)
        {
            return p.Screen.IsCamera ? PauseWorth : Worth;
        }

        public static int Fields(double duration)
        {
            return Math.Max(1, (int)Math.Ceiling(duration / Step - 1e-9));
        }

        public static void Mark(bool[] busy, double from, double to)
        {
            if (!Maths.IsFinite(from + to) || to < 0 || from >= busy.Length * Step) return;
            int first = (int)Math.Floor(Math.Max(0, from) / Step + 1e-9), last = (int)Math.Min(busy.Length - 1, Math.Floor(to / Step - 1e-9));
            for (int i = first; i <= Math.Max(first, last) && i < busy.Length; i++) busy[i] = true;
        }

        /// <summary>Mouse and keys.</summary>
        public static bool[] Busy(RecordingEvents events, double duration)
        {
            bool[] busy = new bool[Fields(duration)];
            double width = events.CaptureWidth > 0 ? events.CaptureWidth : 1440, height = events.CaptureHeight > 0 ? events.CaptureHeight : 900, x = 0, y = 0;
            bool isPlaced = false;
            foreach (CursorSample s in events.Cursor)
            {
                // Outside of the recorded window nobody sees it.
                if (!(s.X >= 0 && s.X <= 1 && s.Y >= 0 && s.Y <= 1)) continue;
                double dx = (s.X - x) * width, dy = (s.Y - y) * height;
                if (isPlaced && dx * dx + dy * dy < Distance * Distance) continue;
                if (isPlaced) Mark(busy, s.T, s.T);
                isPlaced = true;
                x = s.X;
                y = s.Y;
            }
            foreach (ClickEvent c in events.Clicks) Mark(busy, c.T, c.T + Effect);
            foreach (KeyPress k in events.Keys) Mark(busy, k.T, k.T + Effect);
            return busy;
        }

        /// <param name="power">The mean square of each field</param>
        public static void AddSound(bool[] busy, float[] power)
        {
            double[] level = Array.ConvertAll(power, p => 10 * Math.Log10(p + 1e-10)), sorted = (double[])level.Clone();
            Array.Sort(sorted);
            // Every room and every microphone has a noise of its own: what is clearly above it counts.
            double limit = Maths.Clamp(sorted[sorted.Length / 10] + 12, -55, -35);
            for (int i = 0; i < Math.Min(busy.Length, level.Length); i++) if (level[i] > limit) busy[i] = true;
        }

        public static List<IdlePart> Rests(bool[] busy, double duration, double margin)
        {
            List<IdlePart> rests = new List<IdlePart>();
            for (int i = 0; i < busy.Length; i++)
            {
                if (busy[i]) continue;
                int end = i;
                while (end < busy.Length && !busy[end]) end++;
                IdlePart p = new IdlePart { Start = i * Step, End = end == busy.Length ? duration : end * Step };
                if (p.Length >= Shortest - 1e-9)
                {
                    if (i > 0) p.Start += margin;
                    if (end < busy.Length) p.End -= margin;
                    rests.Add(p);
                }
                i = end;
            }
            return rests;
        }

        /// <summary>What of the idle parts is in these clips.</summary>
        public static List<IdlePart> Within(List<Clip> clips, List<IdlePart> idle, double slowerThan, double worth = Worth)
        {
            List<IdlePart> found = new List<IdlePart>();
            foreach (Clip c in clips)
                foreach (IdlePart p in idle)
                {
                    IdlePart part = new IdlePart { Start = Math.Max(p.Start, c.SourceStart), End = Math.Min(p.End, c.SourceEnd) };
                    if (part.Length >= worth && c.Speed < slowerThan - 1e-6) found.Add(part);
                }
            return found;
        }

        /// <param name="speed">For the idle parts; 0 = they are taken out</param>
        public static List<Clip> Apply(List<Clip> clips, List<IdlePart> idle, double speed, double worth = Worth)
        {
            List<Clip> result = new List<Clip>();
            foreach (Clip c in clips)
            {
                double at = c.SourceStart;
                bool isFirst = true;
                foreach (IdlePart p in idle)
                {
                    double from = Math.Max(p.Start, at), to = Math.Min(p.End, c.SourceEnd);
                    if (to - from < worth || speed > 0 && c.Speed >= speed) continue;
                    // No crumbs that nobody could take hold of in the timeline.
                    if (from - at < EditorModel.ShortestClip) from = at;
                    if (c.SourceEnd - to < EditorModel.ShortestClip) to = c.SourceEnd;
                    if (from > at) Add(result, c, at, from, c.Speed, ref isFirst);
                    if (speed > 0) Add(result, c, from, to, speed, ref isFirst);
                    at = to;
                }
                if (c.SourceEnd - at > 1e-6) Add(result, c, at, c.SourceEnd, c.Speed, ref isFirst);
            }
            return result;
        }

        static void Add(List<Clip> clips, Clip from, double start, double end, double speed, ref bool isFirst)
        {
            Clip c = Json.Copy(from);
            if (!isFirst) c.Id = Guid.NewGuid();
            isFirst = false;
            c.SourceStart = start;
            c.SourceEnd = end;
            c.Speed = speed;
            clips.Add(c);
        }
    }

    /// <summary>
    /// Finds the idle parts of one recording. The sound and some pictures have to be read for that, so it begins only when
    /// somebody wants to know, on a thread of its own. All public members belong to the thread of the interface.
    /// </summary>
    sealed class IdleParts : IDisposable
    {
        const int Unknown = 0, Same = 1, Different = 2;
        /// <summary>Each picture is also compared with the one so many before: somebody may be writing slowly.</summary>
        const int Back = 4;

        readonly string folder;
        readonly RecordingEvents events;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        /// <summary>By what could be heard: 1 = the system, 2 = the microphone, 3 = both.</summary>
        readonly List<IdlePart>[] found = new List<IdlePart>[4];
        int wanted = -1;
        Thread thread;
        volatile bool closing;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        // For a recording in which only the voice counts
        /// <summary>What was heard of it. Null: nobody has listened yet, or nobody can be heard.</summary>
        WordTimes voice;
        bool hasListened;
        double pause = IdleRules.StandardPause;

        // Only for the thread that is looking.
        readonly float[][] power = new float[2][];
        byte[] pictures;

        /// <summary>The parts are known, or are not known any more.</summary>
        public event Action Changed;
        /// <summary>Null as long as they are looked for.</summary>
        public List<IdlePart> Parts { get; private set; }

        public IdleParts(string folder, RecordingEvents events)
        {
            this.folder = folder;
            this.events = events;
        }

        /// <summary>Begins to look, unless it is known already. Sound that is switched off does not count.</summary>
        /// <param name="shortestPause">For a recording of a camera alone: how long nobody has to speak (seconds)</param>
        public void Look(Project p, double shortestPause = IdleRules.StandardPause)
        {
            if (closing) return;
            int which = (p.Screen.HasSystemAudio && !p.Audio.SystemMuted && p.Audio.SystemVolume > 0 ? 1 : 0)
                | (p.HasMicAudio && !p.Audio.MicMuted && p.Audio.MicVolume > 0 ? 2 : 0);
            bool isVoiceOnly = p.Screen.IsCamera;
            if (which == wanted && (!isVoiceOnly || shortestPause == pause)) return;
            wanted = which;
            pause = shortestPause;
            Parts = isVoiceOnly ? Pauses() : found[which];
            if (Parts == null && thread == null) Begin(p);
            if (Changed != null) Changed();
        }

        /// <summary>Where nobody speaks. Null: nobody has listened yet.</summary>
        List<IdlePart> Pauses()
        {
            List<IdlePart> pauses = new List<IdlePart>();
            // A microphone that is switched off in the video says nothing, and without a voice nothing is known.
            if ((wanted & 2) == 0) return pauses;
            if (!hasListened) return null;
            if (voice != null) foreach (Passage s in voice.Pauses(pause)) pauses.Add(new IdlePart { Start = s.Start, End = s.End });
            return pauses;
        }

        void Begin(Project p)
        {
            int which = wanted;
            string screen = Path.Combine(folder, p.Screen.File), camera = p.Camera == null ? null : Path.Combine(folder, p.Camera.File);
            double duration = p.Duration;
            bool isVoiceOnly = p.Screen.IsCamera;
            thread = new Thread((ThreadStart)delegate
            {
                List<IdlePart> parts = new List<IdlePart>();
                WordTimes heard = null;
                try
                {
                    if (isVoiceOnly) heard = Hear(camera, duration);
                    else parts = Find(screen, camera, duration, which);
                }
                catch (Exception e)
                {
                    // Then there simply are none.
                    if (!closing && !(e is UserException)) CrashLog.Write(e);
                }
                dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                {
                    if (closing) return;
                    thread = null;
                    if (isVoiceOnly)
                    {
                        voice = heard;
                        hasListened = true;
                    }
                    else found[which] = parts;
                    Parts = isVoiceOnly ? Pauses() : found[wanted];
                    if (Parts == null) Begin(p);
                    else if (Changed != null) Changed();
                });
            });
            thread.Name = "Idle parts";
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Returns once the files are closed.</summary>
        public void Dispose()
        {
            closing = true;
            stop.Cancel();
            if (thread != null) thread.Join(5000);
        }

        /// <summary>Listens to the voice as the recognition of speech does. Null: nobody can be heard.</summary>
        WordTimes Hear(string path, double duration)
        {
            if (path == null) return null;
            List<Passage> whole = new List<Passage> { new Passage { Start = 0, End = duration } };
            using (SpeechSound sound = new SpeechSound(path, duration, whole))
            {
                WordTimes times = new WordTimes(sound.Listen(stop.Token, delegate { }), duration);
                return times.IsSilent ? null : times;
            }
        }

        List<IdlePart> Find(string screen, string camera, double duration, int which)
        {
            bool[] busy = IdleRules.Busy(events, duration);
            for (int i = 0; i < 2; i++)
            {
                if ((which & 1 << i) == 0) continue;
                if (power[i] == null) power[i] = Listen(i == 0 ? screen : camera, duration);
                if (power[i] != null) IdleRules.AddSound(busy, power[i]);
            }
            List<IdlePart> rests = IdleRules.Rests(busy, duration, 0);
            if (rests.Count == 0 || closing) return rests;
            Watch(screen, duration, rests);
            for (int i = 0; i < pictures.Length; i++)
                if (pictures[i] == Different) IdleRules.Mark(busy, i * IdleRules.PictureStep, (i + 1) * IdleRules.PictureStep);
            return IdleRules.Rests(busy, duration, IdleRules.Margin);
        }

        /// <summary>The mean square of each field; null = no sound.</summary>
        float[] Listen(string path, double duration)
        {
            using (AudioReader reader = path == null ? null : AudioReader.Open(path))
            {
                if (reader == null) return null;
                float[] result = new float[IdleRules.Fields(duration)];
                const int frames = (int)(AudioReader.Rate * IdleRules.Step);
                float[] buffer = new float[frames * 2];
                for (int i = 0; i < result.Length && !closing; i++)
                {
                    reader.Read((long)i * frames, buffer, 0, frames);
                    double sum = 0;
                    foreach (float s in buffer) sum += s * s;
                    result[i] = (float)(sum / buffer.Length);
                }
                return result;
            }
        }

        /// <summary>Compares the pictures of the rests. Recordings have few of them where nothing moves.</summary>
        void Watch(string path, double duration, List<IdlePart> rests)
        {
            if (pictures == null) pictures = new byte[(int)Math.Ceiling(duration / IdleRules.PictureStep)];
            using (Gpu gpu = new Gpu())
            using (VideoReader reader = new VideoReader(gpu, path))
            using (Resampler resampler = new Resampler(gpu))
            {
                int longest = Math.Max(reader.Width, reader.Height), w, h;
                // Small enough to be quick, large enough for a single letter.
                double scale = Math.Min(1, Maths.Clamp(longest / 3.0, 640, 1280) / Math.Max(1, longest));
                w = Math.Max(2, (int)Math.Round(reader.Width * scale));
                h = Math.Max(2, (int)Math.Round(reader.Height * scale));
                using (Surface canvas = gpu.CreateCanvas(w, h))
                {
                    foreach (IdlePart rest in rests)
                    {
                        int first = (int)Math.Ceiling(rest.Start / IdleRules.PictureStep - 1e-6), end = (int)Math.Floor(rest.End / IdleRules.PictureStep + 1e-6);
                        // What is known from an earlier search need not be looked at again.
                        while (first < end && pictures[first] != Unknown) first++;
                        while (end > first && pictures[end - 1] != Unknown) end--;
                        List<byte[]> last = new List<byte[]>();
                        double lastTime = -1;
                        for (int i = first; i <= end && first < end && !closing; i++)
                        {
                            VideoPicture p = reader.At(Math.Min(i * IdleRules.PictureStep, duration));
                            if (p == null) return;
                            byte[] now = last.Count > 0 && p.Time == lastTime ? last[last.Count - 1] : null;
                            if (now == null)
                            {
                                resampler.Draw(p, canvas);
                                now = gpu.ReadPixels(canvas);
                            }
                            lastTime = p.Time;
                            if (last.Count > 0)
                            {
                                if (pictures[i - 1] != Different) pictures[i - 1] = IsDifferent(last[last.Count - 1], now, w) ? (byte)Different : (byte)Same;
                                if (last.Count == Back && IsDifferent(last[0], now, w) && !AnyDifferent(i - Back, i))
                                    for (int k = i - Back; k < i; k++) pictures[k] = Different;
                            }
                            last.Add(now);
                            if (last.Count > Back) last.RemoveAt(0);
                        }
                    }
                }
            }
        }

        bool AnyDifferent(int from, int to)
        {
            for (int i = from; i < to; i++) if (pictures[i] == Different) return true;
            return false;
        }

        /// <summary>A few letters are a difference; the blinking cursor of a text field and the noise of the encoder are not.</summary>
        static bool IsDifferent(byte[] a, byte[] b, int width)
        {
            const int enough = 20, visible = 14 * 4, narrow = 6, low = 48;
            if (ReferenceEquals(a, b)) return false;
            int count = 0, left = int.MaxValue, right = -1, top = -1;
            for (int i = 0; i + 3 < a.Length; i += 4)
            {
                if (Math.Abs(a[i] + 2 * a[i + 1] + a[i + 2] - b[i] - 2 * b[i + 1] - b[i + 2]) <= visible) continue;
                int x = i / 4 % width, y = i / 4 / width;
                count++;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                if (top < 0) top = y;
                if (count > enough && (right - left >= narrow || y - top >= low)) return true;
            }
            return false;
        }
    }
}
