using System;
using System.Collections.Generic;
using System.Linq;

namespace Kadraj.Live
{
    /// <summary>
    /// What the viewers hear: the user's microphone, and which programs. The recording has all of it nevertheless, so that music
    /// that nobody may stream can still be played. Any thread; a change counts from the next sound on.
    ///
    /// As long as nothing is left out, the stream gets what the computer plays as a whole. Otherwise it gets the programs one by
    /// one (ProgramSounds), and only those that may be heard: a program that nobody has met yet is silent rather than heard by
    /// mistake for a moment, and Windows' own signals are missing.
    /// </summary>
    sealed class LiveSounds
    {
        /// <summary>In place of a program: the computer as a whole, where Windows does not tell its programs apart.</summary>
        public const string Everything = "";

        /// <summary>A program for the list.</summary>
        public sealed class Heard
        {
            /// <summary>See Programs.KeyOf</summary>
            public string Key, Name;
            /// <summary>It has made a sound in this recording.</summary>
            public bool Plays;
        }

        readonly object gate = new object();
        readonly List<Heard> all = new List<Heard>();
        volatile HashSet<string> quiet;
        volatile bool isMicrophoneOff, cannotSeparate;
        volatile int version;

        /// <param name="left">Whom the user has left out of earlier streams</param>
        public LiveSounds(IEnumerable<Heard> left = null)
        {
            if (left != null) foreach (Heard h in left) all.Add(new Heard { Key = h.Key, Name = h.Name });
            quiet = new HashSet<string>(all.Select(h => h.Key));
        }

        /// <summary>The viewers do not hear the user. Every stream begins without that.</summary>
        public bool IsMicrophoneOff
        {
            get { return isMicrophoneOff; }
            set
            {
                isMicrophoneOff = value;
                version++;
            }
        }

        /// <summary>Somebody is left out.</summary>
        public bool IsApart { get { return quiet.Count > 0; } }

        /// <summary>
        /// Windows does not tell the programs apart, or not any more. Whoever wanted to leave one out gets none of them into the
        /// stream then: silence can be noticed and changed, music that was heard cannot be taken back.
        /// </summary>
        public bool CannotSeparate
        {
            get { return cannotSeparate; }
            set
            {
                if (cannotSeparate == value) return;
                cannotSeparate = value;
                version++;
            }
        }

        /// <summary>The viewers hear nothing of the computer, although the user wanted that only of some programs.</summary>
        public bool IsSilent { get { return cannotSeparate && IsApart && !quiet.Contains(Everything); } }

        /// <summary>Whether a program is heard when they are sent one by one.</summary>
        public bool Hears(string key)
        {
            HashSet<string> q = quiet;
            return !cannotSeparate && !q.Contains(Everything) && !q.Contains(key);
        }

        /// <summary>Whether its switch is on.</summary>
        public bool Allows(string key)
        {
            return key == Everything ? !IsApart : !quiet.Contains(key);
        }

        public void Set(string key, bool isHeard)
        {
            lock (gate)
            {
                HashSet<string> next = isHeard && key == Everything ? new HashSet<string>() : new HashSet<string>(quiet);
                if (isHeard) next.Remove(key);
                else next.Add(key);
                quiet = next;
                version++;
            }
        }

        /// <summary>A program has made a sound.</summary>
        public void Meet(string key, string name)
        {
            lock (gate)
            {
                Heard h = all.Find(x => x.Key == key);
                if (h == null) all.Add(h = new Heard { Key = key });
                if (h.Plays) return;
                h.Name = name;
                h.Plays = true;
                version++;
            }
        }

        /// <summary>Those that play, and those that were left out before.</summary>
        public Heard[] All
        {
            get { lock (gate) return all.Select(h => new Heard { Key = h.Key, Name = h.Name, Plays = h.Plays }).ToArray(); }
        }

        /// <summary>Changes with everything that a list of them shows.</summary>
        public int Version { get { return version; } }
    }
}
