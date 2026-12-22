using System;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>What a character does in the course of time.</summary>
    abstract class CharacterMotion
    {
        /// <param name="time">Seconds of the recording</param>
        public abstract CharacterMoment At(double time);

        /// <summary>That of the recording, for Cast.Of. Null: there is none yet.</summary>
        public string Folder { get; private set; }

        /// <summary>
        /// That of a recording. If nobody has done so yet it has to be listened to first, which takes a second for some minutes.
        /// Without a voice it still looks, blinks and taps. MTA threads.
        /// </summary>
        public static CharacterMotion Of(Project p, RecordingEvents events, string folder, CancellationToken cancel)
        {
            CharacterMotion motion = events.Motion;
            if (motion != null) return motion;
            VoiceTrack voice = null;
            try
            {
                if (p.HasMicAudio) voice = VoiceTrack.Of(Path.Combine(folder, p.Camera.File), p.Duration, cancel);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                // The picture does not have to fail because of the sound.
                CrashLog.Write(e);
            }
            return events.Motion = new RecordedMotion(voice, events, p.Screen.HasPointer, p.Duration) { Folder = folder };
        }
    }

    /// <summary>
    /// That of a whole recording, worked out once: so every moment can be seen at once, and looks the same in the preview and
    /// in the finished video. Immutable.
    /// </summary>
    sealed class RecordedMotion : CharacterMotion
    {
        /// <summary>The mouth is this much earlier than the sound (steps): lips move before one hears something.</summary>
        const int Early = 2;
        /// <summary>One byte each: a moment has this many of them.</summary>
        const int Channels = 26;

        readonly sbyte[] data;
        readonly int count;

        /// <param name="voice">Null: nothing was recorded of it.</param>
        /// <param name="hasPointer">The recording knows where the mouse was.</param>
        public RecordedMotion(VoiceTrack voice, RecordingEvents events, bool hasPointer, double duration)
        {
            count = (int)Math.Min(86400.0 * CharacterMind.Rate, Math.Max(0, duration) * CharacterMind.Rate) + 2;
            data = new sbyte[count * Channels];
            VoiceStep[] steps = voice == null ? new VoiceStep[0] : voice.Steps;
            VoiceScale scale = new VoiceScale(steps);
            CharacterMind mind = new CharacterMind(!hasPointer);
            int click = 0, key = 0, sample = 0;
            for (int i = 0; i < count; i++)
            {
                double now = (double)i / CharacterMind.Rate, soon = now + (double)CharacterMind.TapBefore / CharacterMind.Rate;
                Mouth mouth = i + Early < steps.Length ? scale.Of(steps[i + Early]) : new Mouth();
                bool clicks = false, keys = false;
                for (; click < events.Clicks.Count && events.Clicks[click].T <= soon; click++) clicks = true;
                for (; key < events.Keys.Count && events.Keys[key].T <= soon; key++) keys = true;
                Vec? pointer = null;
                if (hasPointer && events.Cursor.Count > 0)
                {
                    while (sample + 1 < events.Cursor.Count && events.Cursor[sample + 1].T <= now) sample++;
                    pointer = new Vec(events.Cursor[sample].X, events.Cursor[sample].Y).Clamp01();
                }
                Write(i * Channels, mind.Next(mouth, pointer, clicks, keys));
            }
        }

        static sbyte Pack(double value, double most)
        {
            return (sbyte)Math.Round(Maths.Clamp(value / most, -1, 1) * 127);
        }

        // Small angles need the whole range of a byte: that is why every channel has a largest value of its own.
        static readonly float[] Most = { 1, 1, 1, 1, 1, 1, 1, 1, 0.3f, 0.4f, 0.3f, 1, 1, 1.6f, 1.6f, 0.2f, 1, 0.1f, 1, 1, 1, 1, 1, 1, 1, 1 };

        void Write(int at, CharacterMoment m)
        {
            CharacterPose p = m.Pose;
            double[] v = { p.Open, p.Wide, p.Teeth, p.Smile, p.LeftLid, p.RightLid, p.Laugh, p.Wonder, p.Turn, p.Nod, p.Tilt, p.LeftEar, p.RightEar, p.LeftPaw, p.RightPaw,
                p.Rise, p.Breath, p.Lean, p.Glow, m.EyesX, m.EyesY, m.Eyes, m.HeadX, m.HeadY, m.Head, p.Speaks };
            for (int i = 0; i < v.Length; i++) data[at + i] = Pack(v[i], Most[i]);
        }

        public override CharacterMoment At(double time)
        {
            double x = Maths.Clamp(Maths.IsFinite(time) ? time * CharacterMind.Rate : 0, 0, count - 1);
            int a = (int)x, b = Math.Min(count - 1, a + 1);
            float u = (float)(x - a);
            float[] v = new float[Channels];
            for (int i = 0; i < Channels; i++) v[i] = (data[a * Channels + i] * (1 - u) + data[b * Channels + i] * u) / 127 * Most[i];
            CharacterMoment m = new CharacterMoment();
            m.Pose = new CharacterPose
            {
                Open = v[0], Wide = v[1], Teeth = v[2], Smile = v[3], LeftLid = v[4], RightLid = v[5], Laugh = v[6], Wonder = v[7], Turn = v[8], Nod = v[9], Tilt = v[10],
                LeftEar = v[11], RightEar = v[12], LeftPaw = v[13], RightPaw = v[14], Rise = v[15], Breath = v[16], Lean = v[17], Glow = v[18], Speaks = v[25]
            };
            m.EyesX = v[19];
            m.EyesY = v[20];
            m.Eyes = v[21];
            m.HeadX = v[22];
            m.HeadY = v[23];
            m.Head = v[24];
            return m;
        }
    }
}
