using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Shield;

namespace Kadraj.Capture
{
    /// <summary>
    /// What each program plays, beside the film that has all of it: game, voices and music in files of their own, so that one
    /// of them can be made quieter or left out later. A program that never makes a sound gets no file, and what goes wrong
    /// here costs the recording nothing but this. Windows can do it from version 2004 on.
    /// </summary>
    sealed class ProgramSounds : IDisposable
    {
        const long Second = RecordingClock.Second;
        const int Block = AudioEncoder.BlockLength;
        /// <summary>So many programs are listened to at once, and so many files are made.</summary>
        const int Most = 12;
        /// <summary>
        /// Softer than any sound (-80 dB), louder than the hiss that silence becomes on its way through 16 bits or a decoder:
        /// a program that says nothing gets no file for that.
        /// </summary>
        const float Audible = 1e-4f;
        const int BitRate = 160000;

        /// <summary>A program that can be heard. Its process may end and begin again.</summary>
        sealed class Voice
        {
            public string Key, Name, File;
            /// <summary>See Programs.KeyOf</summary>
            public string Program;
            /// <summary>Belongs to one capture at a time; held while its samples are taken.</summary>
            public MovieFile Movie;
            /// <summary>Of the recording, when the file begins: at a block of sound.</summary>
            public long Start;
            /// <summary>When it was heard last.</summary>
            public long Heard;
            public bool HasFailed;
            /// <summary>So many want everything to stay, see Hold.</summary>
            public int Holds;
        }

        sealed class Ear
        {
            public uint Process;
            public Voice Voice;
            public SoundCapture Capture;
        }

        readonly string folder;
        readonly RecordingClock clock;
        readonly Keeping keeping;
        readonly Func<List<Program>> who;
        readonly List<Ear> ears = new List<Ear>();
        readonly List<Voice> voices = new List<Voice>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        /// <summary>Windows cannot do it, or did not want to several times.</summary>
        volatile int failures;
        /// <summary>What Windows plays on.</summary>
        string device;
        /// <summary>Guarded by voices</summary>
        int holds;
        volatile bool isOver;

        /// <summary>
        /// Everything that is heard while the recording runs: a thing that stands for the source, the program (Programs.KeyOf), its
        /// name, samples, frames, their time in the recording, and whether they are more than silence. On the threads of the sound.
        /// </summary>
        public Action<object, string, string, float[], int, long, bool> Listener;

        /// <summary>Windows does not tell the programs apart, or not any more.</summary>
        public bool HasFailed { get { return failures >= 3; } }

        /// <summary>For tests, whose sounds nobody is to hear: they are made louder here.</summary>
        internal static float Gain = 1;
        /// <summary>For tests: files in place of programs</summary>
        internal static Func<uint, SoundCapture.Receiver, SoundCapture> Open = SoundCapture.OfProgram;

        /// <summary>A process that has opened the sound device.</summary>
        internal struct Program
        {
            public uint Process;
            public string Key, Name;
        }

        /// <param name="folder">null: nothing is written, see keeping</param>
        /// <param name="who">For tests: who is listened to</param>
        public ProgramSounds(string folder, RecordingClock clock, Keeping keeping, Func<List<Program>> who = null)
        {
            this.folder = folder;
            this.clock = clock;
            this.keeping = keeping;
            this.who = who ?? new Roster().Now;
            thread = new Thread(Run) { IsBackground = true, Name = "Programs that play" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        void Run()
        {
            try
            {
                do Tend();
                while (!stop.WaitOne(500));
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        // ------------------------------------------------------------------ Who plays

        void Tend()
        {
            if (failures >= 3) return;
            // Another device may have other channels, see Surround: begin again, in the same files.
            string current = CoreAudio.DefaultId();
            if (current != device)
            {
                foreach (Ear e in ears) e.Capture.Dispose();
                ears.Clear();
                device = current;
            }
            List<Program> now = who();
            for (int i = ears.Count - 1; i >= 0; i--)
            {
                Ear e = ears[i];
                if (e.Capture.Failure == 0 && now.Exists(p => p.Process == e.Process)) continue;
                if (e.Capture.Failure != 0) failures++;
                ears.RemoveAt(i);
                e.Capture.Dispose();
            }
            foreach (Program p in now)
            {
                if (ears.Count >= Most || failures >= 3) break;
                if (ears.Exists(e => e.Process == p.Process)) continue;
                Voice voice;
                lock (voices)
                {
                    voice = voices.Find(v => v.Key == p.Key && !ears.Exists(e => e.Voice == v));
                    if (voice == null) voices.Add(voice = new Voice { Key = p.Key, Name = p.Name, Program = Programs.Meet(p.Key), Holds = holds });
                }
                ears.Add(new Ear { Process = p.Process, Voice = voice, Capture = Open(p.Process, (s, frames, time, jumped) => Hear(voice, s, frames, time, jumped)) });
            }
            lock (voices)
                foreach (Voice v in voices)
                    lock (v)
                        if (v.Movie != null && !v.HasFailed) Try(v, () => v.Movie.FillSilence(clock.Position(RecordingClock.Now) - v.Start));
        }

        /// <summary>
        /// Everybody who plays on the device that the film hears. This is asked twice a second, behind a game for hours: the long
        /// list of all processes is only read when somebody else plays, or when one of those who are listened to is gone.
        /// </summary>
        internal sealed class Roster
        {
            /// <summary>So many times the last answer is good at most: somebody between two others may be gone, and nobody would notice.</summary>
            internal const int Patience = 60;

            /// <summary>For tests</summary>
            internal Func<List<uint>> Playing = CoreAudio.PlayingProcesses;
            internal Func<Dictionary<uint, Desktop.ProcessEntry>> Running = Desktop.Processes;
            internal Func<uint, bool> IsGone = Desktop.IsGone;
            internal Func<uint, string> PathOf = Desktop.ProgramOf;
            readonly uint own = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            /// <summary>Who played when the answer was made; null: it is good for nothing.</summary>
            List<uint> before;
            List<Program> programs;
            int asked;

            public List<Program> Now()
            {
                List<uint> processes = Playing();
                bool isSame = before != null && processes.Count == before.Count && processes.TrueForAll(before.Contains);
                if (isSame && ++asked < Patience && !programs.Exists(p => IsGone(p.Process))) return programs;
                asked = 0;
                before = processes;
                if (processes.Count == 0) return programs = new List<Program>();
                Dictionary<uint, Desktop.ProcessEntry> running = Running();
                // Windows did not want to.
                if (running.Count == 0) before = null;
                return programs = Listened(processes, running, own, PathOf);
            }
        }

        /// <summary>
        /// Whom to listen to, so that everybody is heard and nobody twice: with a process one hears all those that it has
        /// started. Somebody who has started another one that plays (a launcher its game, a chat the browser with a link that was
        /// clicked in it) is heard without that one: only those of its processes that play themselves.
        /// </summary>
        /// <param name="processes">Those that play</param>
        /// <param name="pathOf">Where the program of a process lies; null: nobody knows</param>
        public static List<Program> Listened(List<uint> processes, Dictionary<uint, Desktop.ProcessEntry> running, uint own, Func<uint, string> pathOf)
        {
            List<Program> all = new List<Program>();
            Dictionary<uint, List<uint>> groups = new Dictionary<uint, List<uint>>();
            foreach (uint process in processes)
            {
                Desktop.ProcessEntry e;
                if (process == own || !running.TryGetValue(process, out e)) continue;
                // Many programs play from a process of their own: what belongs together begins with the first one of that name.
                uint first = process;
                for (int i = 0; i < 16; i++)
                {
                    Desktop.ProcessEntry above;
                    if (!running.TryGetValue(running[first].Parent, out above) || above.Name != e.Name || running[first].Parent == first) break;
                    first = running[first].Parent;
                }
                if (!groups.ContainsKey(first)) groups.Add(first, new List<uint>());
                groups[first].Add(process);
            }
            foreach (KeyValuePair<uint, List<uint>> group in groups)
            {
                uint first = group.Key;
                Func<uint, bool> isAboveOthers = p => groups.Keys.Any(other => other != first && IsBelow(running, other, p));
                List<uint> ears = new List<uint> { first };
                if (isAboveOthers(first))
                {
                    ears = group.Value.FindAll(p => !isAboveOthers(p));
                    ears.RemoveAll(p => ears.Exists(other => other != p && IsBelow(running, p, other)));
                }
                if (ears.Count == 0) continue;
                string path = pathOf(group.Value[0]), name = running[first].Name;
                foreach (uint ear in ears) all.Add(new Program { Process = ear, Key = path ?? name, Name = path != null ? CaptureSource.NameOfProgram(path) : Path.GetFileNameWithoutExtension(name) });
            }
            return all;
        }

        static bool IsBelow(Dictionary<uint, Desktop.ProcessEntry> running, uint process, uint above)
        {
            for (int i = 0; i < 32; i++)
            {
                Desktop.ProcessEntry e;
                if (!running.TryGetValue(process, out e) || e.Parent == process) return false;
                if (e.Parent == above) return true;
                process = e.Parent;
            }
            return false;
        }

        // ------------------------------------------------------------------ What they play

        /// <summary>On the thread of the capture.</summary>
        void Hear(Voice v, float[] samples, int frames, long time, bool jumped)
        {
            bool isRunning;
            long position = clock.Position(time, out isRunning);
            if (!isRunning || position < 0) return;
            if (Gain != 1) for (int i = 0; i < frames * 2; i++) samples[i] *= Gain;
            bool isAudible = false;
            for (int i = 0; i < frames * 2 && !isAudible; i++) isAudible = Math.Abs(samples[i]) > Audible;
            Action<object, string, string, float[], int, long, bool> listener = Listener;
            if (listener != null && !isOver) listener(v, v.Program, v.Name, samples, frames, position, isAudible);
            lock (v)
            {
                if (v.HasFailed || isOver || v.Movie == null && !isAudible) return;
                Try(v, delegate
                {
                    if (v.Movie == null) Begin(v, position);
                    if (v.Movie == null) return;
                    if (isAudible) v.Heard = position;
                    v.Movie.WriteSound(samples, 0, frames, position - v.Start, jumped);
                });
            }
        }

        void Begin(Voice v, long position)
        {
            v.Start = Frames(position) / Block * Block * 625 / 3;
            string path = null;
            if (folder != null)
            {
                lock (names)
                {
                    if (names.Count >= Most)
                    {
                        v.HasFailed = true;
                        return;
                    }
                    v.File = "sound-" + (names.Count + 1) + ".m4a";
                    names.Add(new ProgramSound { File = v.File, Name = v.Name, Start = v.Start / (double)Second });
                    // If the recording is cut off, somebody has to know whose sound that is.
                    ProgramSound.Save(folder, names);
                }
                path = Path.Combine(folder, v.File);
            }
            v.Movie = new MovieFile(path, null, null, 2, BitRate, keeping);
            for (int i = 0; i < v.Holds; i++) v.Movie.Hold();
        }

        readonly List<ProgramSound> names = new List<ProgramSound>();

        static long Frames(long time)
        {
            return time * 3 / 625;
        }

        static void Try(Voice v, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                v.HasFailed = true;
                CrashLog.Write(e);
            }
        }

        // ------------------------------------------------------------------ The last seconds

        public void Hold()
        {
            Hold(1, m => m.Hold());
        }

        public void LetGo()
        {
            Hold(-1, m => m.LetGo());
        }

        void Hold(int more, Action<MovieFile> action)
        {
            lock (voices)
            {
                holds += more;
                foreach (Voice v in voices)
                    lock (v)
                    {
                        v.Holds += more;
                        if (v.Movie != null) action(v.Movie);
                    }
            }
        }

        /// <summary>Makes files of what is kept, while the recording goes on. The film of the clip is made already, so nothing is waited for.</summary>
        /// <param name="from">See MovieFile.BeginningFor</param>
        public List<ProgramSound> Save(string to, long from, long until)
        {
            List<ProgramSound> made = new List<ProgramSound>();
            Voice[] all;
            lock (voices) all = voices.ToArray();
            foreach (Voice v in all)
            {
                MovieFile movie;
                lock (v)
                {
                    if (v.Movie == null || v.HasFailed || v.Heard < from || v.Start >= until || made.Count >= Most) continue;
                    movie = v.Movie;
                }
                try
                {
                    movie.WaitFor(until - v.Start, clock, v.Start);
                    long begin = Math.Max(Math.Max(0, from - v.Start), movie.EarliestSound);
                    if (begin >= until - v.Start) continue;
                    ProgramSound s = new ProgramSound { File = "sound-" + (made.Count + 1) + ".m4a", Name = v.Name, Start = (v.Start + begin - from) / (double)Second };
                    movie.Save(Path.Combine(to, s.File), begin, until - v.Start);
                    made.Add(s);
                }
                catch (Exception e)
                {
                    CrashLog.Write(e);
                }
            }
            return ProgramSound.Worth(to, made);
        }

        // ------------------------------------------------------------------ End

        /// <summary>Completes the files after the clock has been stopped, and says whose they are. Takes a moment.</summary>
        public List<ProgramSound> Finish()
        {
            StopListening();
            List<ProgramSound> made = new List<ProgramSound>();
            lock (voices)
                foreach (Voice v in voices)
                    lock (v)
                    {
                        if (v.Movie == null) continue;
                        Try(v, () => v.Movie.Finish(clock.Position(long.MaxValue) - v.Start));
                        ProgramSound s;
                        lock (names) s = names.Find(n => n.File == v.File);
                        if (s != null && !v.HasFailed) made.Add(s);
                        v.Movie.Dispose();
                        v.Movie = null;
                    }
            lock (names) foreach (ProgramSound s in names) if (!made.Contains(s)) ProgramSound.Remove(folder, s);
            return ProgramSound.Worth(folder, made);
        }

        void StopListening()
        {
            stop.Set();
            if (Thread.CurrentThread != thread) thread.Join(5000);
            foreach (Ear e in ears) e.Capture.Dispose();
            ears.Clear();
            lock (voices) isOver = true;
        }

        /// <summary>Without Finish before it, the files can still be recovered.</summary>
        public void Dispose()
        {
            StopListening();
            lock (voices)
                foreach (Voice v in voices)
                    lock (v)
                    {
                        if (v.Movie != null) v.Movie.Dispose();
                        v.Movie = null;
                    }
        }
    }
}
