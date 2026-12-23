using System;
using System.Collections.Generic;
using Kadraj.Capture;
using Kadraj.Direction;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Live
{
    /// <summary>
    /// Directs a stream: listens to the voice and to the game, watches how busy the mouse is, and tells in time which look comes
    /// next. The recording gets the same looks as parts of its video, where they can be changed or thrown away.
    /// </summary>
    sealed class LiveDirector
    {
        /// <summary>So far a stream that is directed is behind the screen at least (seconds): a shout is known by then, and most of a word is, too.</summary>
        public const double Behind = 1;
        /// <summary>The next picture may be drawn already.</summary>
        const double Slowness = 0.02;

        readonly object gate = new object();
        readonly ReactionListener listener;
        readonly LiveSounds sounds;
        readonly Queue<HeardStep> heard = new Queue<HeardStep>();
        readonly DirectorRules rules;
        readonly IPlacement look;
        readonly bool isWide;
        double lastClick = -1, lastMove = -1, shown;
        CursorSample pointer;
        bool isOff;

        /// <param name="look">What the recording looks like while nothing is directed</param>
        /// <param name="voice">What is known about the voice from earlier</param>
        /// <param name="sounds">What the user has switched off there does not count, either; may be null</param>
        public LiveDirector(Project look, VoiceLevel voice, bool knowsMouse, LiveSounds sounds)
        {
            this.look = look.CameraStyle;
            this.sounds = sounds;
            isWide = Arrangement.IsWide(look);
            rules = new DirectorRules(knowsMouse);
            listener = new ReactionListener(30, voice);
            listener.Judged = delegate(HeardStep h)
            {
                lock (heard) heard.Enqueue(h);
            };
        }

        /// <summary>The user would rather have their own look for a while. On the thread of the pictures.</summary>
        public bool IsOff { get { return isOff; } set { isOff = value; } }

        /// <summary>How loud the user speaks, as far as that was heard.</summary>
        public VoiceLevel Voice { get { return listener.Voice; } }

        public Shot Now { get { lock (gate) return rules.Now; } }

        /// <summary>On a thread of the sound.</summary>
        public void HearComputer(float[] samples, int frames, int channels, long position)
        {
            listener.HearComputer(samples, frames, channels, position);
        }

        /// <summary>On a thread of the sound. Whom nobody hears nobody has to see, either.</summary>
        public void HearMicrophone(float[] samples, int frames, int channels, long position)
        {
            if (sounds != null && sounds.IsMicrophoneOff) samples = new float[frames * channels];
            listener.HearMicrophone(samples, frames, channels, position);
        }

        /// <summary>Goes on with what was heard meanwhile. On the thread of the pictures.</summary>
        /// <param name="piece">What the mouse did in the last seconds, up to now; its times are from "start"</param>
        /// <param name="now">The second of the recording that is sent next</param>
        public void Follow(RecordingEvents piece, double start, double now)
        {
            lock (gate)
            {
                shown = now;
                foreach (ClickEvent c in piece.Clicks)
                {
                    if (c.T + start <= lastClick) continue;
                    lastClick = c.T + start;
                    rules.Click(lastClick);
                }
                foreach (CursorSample s in piece.Cursor)
                {
                    if (s.T + start <= lastMove) continue;
                    if (lastMove >= 0) rules.Move(s.T + start, Math.Sqrt((s.X - pointer.X) * (s.X - pointer.X) + (s.Y - pointer.Y) * (s.Y - pointer.Y)));
                    lastMove = s.T + start;
                    pointer = s;
                }
                HeardStep[] steps;
                lock (heard)
                {
                    steps = heard.ToArray();
                    heard.Clear();
                }
                if (isOff) rules.Rest(now + Slowness);
                else foreach (HeardStep h in steps) rules.Next(h, now + Slowness);
            }
        }

        /// <summary>Puts the looks into the project of a piece that begins at "start" and takes "duration" seconds.</summary>
        public void AddTo(Project p, double start, double duration)
        {
            lock (gate) Give(rules.Parts(look, isWide, start, start + duration + 1), p, start);
        }

        /// <summary>Everything that was directed until now, in seconds of the recording. Any thread.</summary>
        public List<LayoutPart> Parts()
        {
            lock (gate) return rules.Parts(look, isWide, 0, shown);
        }

        /// <summary>Puts parts of a recording into the project of a piece of it that begins at "start".</summary>
        public static void Give(IEnumerable<LayoutPart> parts, Project p, double start)
        {
            foreach (LayoutPart part in parts)
            {
                LayoutPart own = Json.Copy(part);
                own.Start -= start;
                own.End -= start;
                p.Layouts.Add(own);
            }
        }

        /// <summary>The same for a piece that is saved: nothing reaches beyond it. The parts stay as they are, other pieces may have them, too.</summary>
        public static void Keep(IEnumerable<LayoutPart> parts, Project p, double start)
        {
            foreach (LayoutPart part in parts)
            {
                LayoutPart own = Json.Copy(part);
                own.Start = Math.Max(0, part.Start - start);
                own.End = Math.Min(p.Duration, part.End - start);
                // Shorter than that it would only flash (EditorModel.ShortestLayout).
                if (own.End - own.Start >= 0.3) p.Layouts.Add(own);
            }
        }
    }
}
