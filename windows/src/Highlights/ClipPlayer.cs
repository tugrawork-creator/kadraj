using System;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>Plays the clip that is looked at. The thread of the interface.</summary>
    sealed class ClipPlayer
    {
        readonly PreviewPlayer preview;
        int run;

        /// <summary>Another place in the clip</summary>
        public event Action Moved;
        /// <summary>It plays or rests, or it is another clip.</summary>
        public event Action Changed;

        /// <summary>Null: there is nothing to be played.</summary>
        public Project Clip { get; private set; }
        /// <summary>In the clip (seconds)</summary>
        public double Time { get; private set; }
        public bool IsPlaying { get; private set; }
        public double Duration { get { return Clip == null ? 0 : Clip.OutputDuration; } }

        public ClipPlayer(PreviewPlayer preview)
        {
            this.preview = preview;
            preview.Shown += delegate(int of, double time)
            {
                // Pictures from before the last jump must not pull it back.
                if (!IsPlaying || of != run) return;
                Time = Math.Min(time, Duration);
                Raise(Moved);
            };
            preview.Ended += delegate(int of, double time)
            {
                if (!IsPlaying || of != run) return;
                Go(Math.Min(time, Duration), false);
            };
        }

        static void Raise(Action e)
        {
            if (e != null) e();
        }

        void Go(double time, bool plays)
        {
            Time = Maths.IsFinite(time) ? Maths.Clamp(time, 0, Duration) : 0;
            IsPlaying = plays && Clip != null;
            run++;
            if (Clip != null) preview.Show(Clip, Time, IsPlaying, run);
            Raise(Moved);
            Raise(Changed);
        }

        public void Show(Project clip, double time, bool plays)
        {
            // The preview would go on with the last one, and nobody could stop it.
            if (clip == null) Pause();
            Clip = clip;
            Go(time, plays);
        }

        public void Seek(double time)
        {
            Go(time, IsPlaying);
        }

        public void Play()
        {
            if (Clip == null || IsPlaying) return;
            Go(Time >= Duration - 0.05 ? 0 : Time, true);
        }

        public void Pause()
        {
            if (IsPlaying) Go(Time, false);
        }

        public void Toggle()
        {
            if (IsPlaying) Pause();
            else Play();
        }
    }
}
