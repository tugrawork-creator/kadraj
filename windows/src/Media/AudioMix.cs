using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Media
{
    /// <summary>
    /// The sound of the edited video: system sound and microphone, cut, sped up (at the same pitch) and mixed. When one of the
    /// programs is to be louder or quieter than it was, their own sounds take the place of the system sound. Stereo, 48 kHz.
    /// MTA threads, one at a time; the volumes may change at any moment.
    /// </summary>
    sealed class AudioMix : IDisposable
    {
        public const int Rate = AudioReader.Rate;
        /// <summary>Frames over which the sound fades at a cut, so that it does not click.</summary>
        const int Fade = 144;

        readonly string folder;
        /// <summary>For the list, and for what is read.</summary>
        readonly object sync = new object();
        readonly List<Source> sources = new List<Source>();
        /// <summary>They are only opened when they are needed.</summary>
        bool hasPrograms;
        TimeMap.Entry[] entries = new TimeMap.Entry[0];
        long[] starts = new long[1];
        int entry;
        long position;
        float[] piece = new float[0];

        sealed class Source
        {
            public AudioReader Reader;
            public TimeStretch Stretch;
            public bool IsMicrophone;
            /// <summary>Which program this is, by its place in the project; -1: none</summary>
            public int Program = -1;
            /// <summary>Frames of the recording before it begins</summary>
            public double Offset;
            public volatile float Target;
            public float Volume = -1;
        }

        public AudioMix(Project project, string folder)
        {
            this.folder = folder;
            // A video from elsewhere has its one sound in the same file, and that comes as the second.
            if (!project.Screen.IsFilm) AddSource(Path.Combine(folder, project.Screen.File), false);
            if (project.HasMicAudio) AddSource(Path.Combine(folder, project.Camera.File), true);
            SetVolumes(project);
            SetClips(project.TimeMap);
        }

        void AddSource(string path, bool isMicrophone)
        {
            AudioReader reader = AudioReader.Open(path);
            if (reader != null) sources.Add(new Source { Reader = reader, Stretch = new TimeStretch(reader), IsMicrophone = isMicrophone });
        }

        void AddPrograms(Project p)
        {
            hasPrograms = true;
            List<Source> all = new List<Source>();
            for (int i = 0; i < p.Sounds.Count; i++)
            {
                AudioReader reader = null;
                try
                {
                    reader = AudioReader.Open(Path.Combine(folder, p.Sounds[i].File));
                }
                catch (Exception e)
                {
                    // One damaged file must not cost the others their sound.
                    CrashLog.Write(e);
                }
                if (reader != null) all.Add(new Source { Reader = reader, Stretch = new TimeStretch(reader), Program = i, Offset = p.Sounds[i].Start * Rate, Volume = 0 });
            }
            lock (sync)
            {
                foreach (Source s in all) StartEntry(s);
                sources.AddRange(all);
            }
        }

        public void Dispose()
        {
            foreach (Source s in sources) s.Reader.Dispose();
            sources.Clear();
        }

        /// <summary>False if none of the files has any sound.</summary>
        public bool HasSound { get { return sources.Count > 0; } }

        /// <summary>1 if everything audible was recorded in mono.</summary>
        public int Channels
        {
            get { return sources.Exists(delegate(Source s) { return s.Reader.SourceChannels != 1; }) ? 2 : 1; }
        }

        /// <summary>Length of the edited video in frames.</summary>
        public long Length { get { return starts[starts.Length - 1]; } }

        public void SetVolumes(Project p)
        {
            AudioSettings a = p.Audio;
            bool isOwn = p.HasOwnMix;
            if (isOwn && !hasPrograms) AddPrograms(p);
            // If none of their files is there any more, the film's sound is better than none.
            isOwn &= sources.Exists(s => s.Program >= 0);
            foreach (Source s in sources)
            {
                double volume = s.IsMicrophone ? (a.MicMuted ? 0 : a.MicVolume) : a.SystemMuted || isOwn != s.Program >= 0 ? 0 : a.SystemVolume;
                if (s.Program >= 0 && volume > 0)
                {
                    ProgramSound own = s.Program < p.Sounds.Count ? p.Sounds[s.Program] : null;
                    volume = own == null || own.Muted ? 0 : volume * Math.Max(0, own.Volume);
                }
                s.Target = (float)Math.Max(0, Math.Min(AudioSettings.Loudest, volume));
            }
        }

        /// <summary>New cuts. Call Seek afterwards.</summary>
        public void SetClips(TimeMap map)
        {
            lock (sync) SetEntries(map);
            Seek(0);
        }

        void SetEntries(TimeMap map)
        {
            entries = map.Entries;
            starts = new long[entries.Length + 1];
            for (int i = 0; i < entries.Length; i++) starts[i + 1] = (long)Math.Round(entries[i].OutputEnd * Rate);
        }

        /// <param name="frame">Place in the edited video, frames</param>
        public void Seek(long frame)
        {
            lock (sync)
            {
                position = Math.Max(0, frame);
                entry = 0;
                while (entry < entries.Length && position >= starts[entry + 1]) entry++;
                StartEntry();
                foreach (Source s in sources) s.Volume = -1;
            }
        }

        void StartEntry()
        {
            foreach (Source s in sources) StartEntry(s);
        }

        void StartEntry(Source s)
        {
            if (entry >= entries.Length) return;
            Clip clip = entries[entry].Clip;
            s.Stretch.Start(clip.SourceStart * Rate + (position - starts[entry]) * clip.Speed - s.Offset, clip.Speed);
        }

        /// <summary>The next frames; silence after the end.</summary>
        public void Read(float[] buffer, int frames)
        {
            lock (sync) ReadNext(buffer, frames);
        }

        void ReadNext(float[] buffer, int frames)
        {
            Array.Clear(buffer, 0, frames * 2);
            int done = 0;
            while (done < frames && entry < entries.Length)
            {
                int count = (int)Math.Min(frames - done, starts[entry + 1] - position);
                if (count > 0)
                {
                    if (piece.Length < count * 2) piece = new float[count * 2];
                    foreach (Source s in sources)
                    {
                        float target = s.Target;
                        if (s.Volume < 0) s.Volume = target;
                        if (s.Volume == 0 && target == 0)
                        {
                            s.Stretch.Skip(count);
                            continue;
                        }
                        s.Stretch.Read(piece, count);
                        FadeAtCuts(count);
                        // Changes of the volume slide over this piece instead of jumping.
                        float volume = s.Volume, step = (target - volume) / count;
                        for (int i = 0; i < count; i++, volume += step)
                        {
                            buffer[(done + i) * 2] += piece[i * 2] * volume;
                            buffer[(done + i) * 2 + 1] += piece[i * 2 + 1] * volume;
                        }
                        s.Volume = target;
                    }
                    done += count;
                    position += count;
                }
                if (position < starts[entry + 1]) continue;
                entry++;
                StartEntry();
            }
            for (int i = 0; i < done * 2; i++) buffer[i] = Limit(buffer[i]);
        }

        void FadeAtCuts(int count)
        {
            long length = starts[entry + 1] - starts[entry], at = position - starts[entry];
            bool cutBefore = entry > 0 && !Continues(entries[entry - 1].Clip, entries[entry].Clip);
            bool cutAfter = entry + 1 < entries.Length && !Continues(entries[entry].Clip, entries[entry + 1].Clip);
            if (cutBefore && at < Fade)
                for (int i = 0; i < count && at + i < Fade; i++) Scale(i, (at + i) / (float)Fade);
            if (cutAfter && at + count > length - Fade)
                for (int i = (int)Math.Max(0, length - Fade - at); i < count; i++) Scale(i, (length - at - i) / (float)Fade);
        }

        static bool Continues(Clip a, Clip b)
        {
            return Math.Abs(a.SourceEnd - b.SourceStart) < 0.0005 && a.Speed == b.Speed;
        }

        void Scale(int frame, float k)
        {
            piece[frame * 2] *= k;
            piece[frame * 2 + 1] *= k;
        }

        /// <summary>
        /// Two loud sources together, or one that was raised, can go over the top: bends the loudest parts instead of cutting
        /// them off.
        /// </summary>
        internal static float Limit(float v)
        {
            const float knee = 0.85f;
            float a = Math.Abs(v);
            if (a <= knee) return v;
            a = knee + (1 - knee) * (1 - 1 / (1 + (a - knee) / (1 - knee)));
            return v < 0 ? -a : a;
        }
    }

    /// <summary>
    /// Plays a reader faster or slower without changing the pitch: overlapping pieces are put together anew, each taken
    /// from the place nearby where it fits best to the one before (WSOLA).
    /// </summary>
    sealed class TimeStretch
    {
        const int Half = 720, Window = Half * 2, Search = 480, Coarse = 6;
        static readonly float[] Fading = MakeFading();

        readonly AudioReader reader;
        double source, speed = 1;
        long read;
        readonly float[] tail = new float[Half * 2], expected = new float[Half * 2], area = new float[(Window + 2 * Search) * 2], ready = new float[Half * 2];
        int readyAt = Half;
        bool first;

        public TimeStretch(AudioReader reader)
        {
            this.reader = reader;
        }

        static float[] MakeFading()
        {
            float[] f = new float[Half];
            for (int i = 0; i < Half; i++) f[i] = (float)(0.5 - 0.5 * Math.Cos(Math.PI * (i + 0.5) / Half));
            return f;
        }

        /// <param name="from">Frame of the source</param>
        public void Start(double from, double speed)
        {
            this.speed = speed;
            source = from;
            read = (long)Math.Round(from);
            readyAt = Half;
            first = true;
        }

        public void Skip(int frames)
        {
            if (speed == 1) read += frames;
            else Start(source + (frames - (Half - readyAt)) * speed, speed);
        }

        public void Read(float[] buffer, int frames)
        {
            if (speed == 1)
            {
                reader.Read(read, buffer, 0, frames);
                read += frames;
                return;
            }
            int done = 0;
            while (done < frames)
            {
                if (readyAt == Half) MakeNext();
                int count = Math.Min(frames - done, Half - readyAt);
                Array.Copy(ready, readyAt * 2, buffer, done * 2, count * 2);
                readyAt += count;
                done += count;
            }
        }

        void MakeNext()
        {
            readyAt = 0;
            long center = (long)Math.Round(source);
            source += Half * speed;
            int best = Search;
            reader.Read(center - Search, area, 0, Window + 2 * Search);
            if (first)
            {
                first = false;
                Array.Copy(area, best * 2, ready, 0, Half * 2);
            }
            else
            {
                best = BestMatch();
                for (int i = 0; i < Half; i++)
                {
                    float k = Fading[i];
                    ready[i * 2] = tail[i * 2] * (1 - k) + area[(best + i) * 2] * k;
                    ready[i * 2 + 1] = tail[i * 2 + 1] * (1 - k) + area[(best + i) * 2 + 1] * k;
                }
            }
            // What would follow naturally: faded out under the next piece, and the pattern to look for.
            Array.Copy(area, (best + Half) * 2, tail, 0, Half * 2);
            Array.Copy(tail, expected, Half * 2);
        }

        int BestMatch()
        {
            int best = Search;
            double highest = double.NegativeInfinity;
            for (int o = 0; o <= 2 * Search; o += Coarse) Compare(o, 4, ref best, ref highest);
            int rough = best;
            highest = double.NegativeInfinity;
            for (int o = Math.Max(0, rough - Coarse); o <= Math.Min(2 * Search, rough + Coarse); o++) Compare(o, 1, ref best, ref highest);
            return best;
        }

        void Compare(int offset, int step, ref int best, ref double highest)
        {
            double product = 0, energy = 1e-6;
            for (int i = 0; i < Half; i += step)
            {
                float e = expected[i * 2] + expected[i * 2 + 1], a = area[(offset + i) * 2] + area[(offset + i) * 2 + 1];
                product += e * a;
                energy += a * a;
            }
            double score = product / Math.Sqrt(energy);
            if (score <= highest) return;
            highest = score;
            best = offset;
        }
    }
}
