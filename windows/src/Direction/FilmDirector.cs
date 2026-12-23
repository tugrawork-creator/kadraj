using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Direction
{
    /// <summary>
    /// Directs a recording that is already there, by the same rules as a stream. It is listened to twice: first only for how
    /// loud this voice usually is, so that the first minute is not judged by less than the last one.
    /// </summary>
    static class FilmDirector
    {
        const int Rate = AudioReader.Rate, Block = 480;
        /// <summary>A film can wait longer than viewers: what is said is looked at from so far behind (seconds).</summary>
        const double Reach = 1.5;
        /// <summary>Nobody directs more than a day (seconds).</summary>
        const double Longest = 86400;
        /// <summary>What is shorter than this is not seen as a look of its own (seconds).</summary>
        public const double Shortest = 0.3;

        /// <summary>There is somebody to be seen and heard, and room for them to come forward.</summary>
        public static bool CanDirect(Project p)
        {
            return p.HasMicAudio && DirectorRules.CanDirect(p);
        }

        /// <summary>All looks for the whole recording, also for what was cut out. Takes a while; MTA threads.</summary>
        /// <param name="progress">How much of it is done, 0 ... 1</param>
        public static List<LayoutPart> Direct(Project p, RecordingEvents events, string folder, Action<double> progress, CancellationToken cancel)
        {
            double duration = p.Duration > 0 ? Math.Min(p.Duration, Longest) : 0;
            DirectorRules rules = new DirectorRules(p.Screen.HasPointer);
            using (AudioReader voice = AudioReader.Open(Path.Combine(folder, p.Camera.File)))
            using (AudioReader game = p.Screen.HasSystemAudio ? AudioReader.Open(Path.Combine(folder, p.Screen.File)) : null)
            {
                if (voice == null) return new List<LayoutPart>();
                ReactionListener first = new ReactionListener(30, new VoiceLevel());
                Listen(first, voice, game, duration, share => progress(share / 2), cancel);
                ReactionListener second = new ReactionListener(30, first.Voice);
                Queue<ClickEvent> clicks = new Queue<ClickEvent>(events.Clicks);
                int moved = 0;
                second.Judged = delegate(HeardStep h)
                {
                    double now = (h.At + 1) * DirectorRules.Step;
                    while (clicks.Count > 0 && clicks.Peek().T <= now) rules.Click(clicks.Dequeue().T);
                    for (; moved < events.Cursor.Count && events.Cursor[moved].T <= now; moved++)
                    {
                        if (moved == 0) continue;
                        CursorSample a = events.Cursor[moved - 1], b = events.Cursor[moved];
                        rules.Move(b.T, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
                    }
                    rules.Next(h, now - Reach);
                };
                Listen(second, voice, game, duration, share => progress(0.5 + share / 2), cancel);
            }
            List<LayoutPart> parts = rules.Parts(p.CameraStyle, Arrangement.IsWide(p), 0, p.Duration);
            parts.RemoveAll(l => l.End - l.Start < Shortest);
            return parts;
        }

        static void Listen(ReactionListener listener, AudioReader voice, AudioReader game, double duration, Action<double> progress, CancellationToken cancel)
        {
            float[] samples = new float[Block * 2];
            long frames = (long)(duration * Rate);
            for (long at = 0; at < frames; at += Block)
            {
                long position = at * RecordingClock.Second / Rate;
                if (game != null)
                {
                    game.Read(at, samples, 0, Block);
                    listener.HearComputer(samples, Block, 2, position);
                }
                voice.Read(at, samples, 0, Block);
                listener.HearMicrophone(samples, Block, 2, position);
                if (at % (Block * 50) != 0) continue;
                cancel.ThrowIfCancellationRequested();
                progress((double)at / frames);
            }
        }
    }
}
