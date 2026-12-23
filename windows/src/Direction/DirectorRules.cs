using System;
using System.Collections.Generic;
using Kadraj.Capture;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Direction
{
    /// <summary>
    /// What the director shows. Usual: the look that the user has chosen, with the camera in its corner. Talk: a larger camera.
    /// Chat: the camera beside the screen. Shout: a camera that is larger still, for a moment.
    /// </summary>
    enum Shot { Usual, Talk, Chat, Shout }

    /// <summary>What was heard in a step of ReactionRules.Step.</summary>
    struct HeardStep
    {
        /// <summary>Which one it is, from the beginning of the recording</summary>
        public long At;
        public bool Speaks;
        /// <summary>The steps between which somebody shouts, as far as that is known; LoudFrom -1: nobody does.</summary>
        public long LoudFrom, LoudUntil;
        /// <summary>How loud the computer is (mean square)</summary>
        public double Computer;
    }

    /// <summary>
    /// Decides who is worth looking at: whoever speaks while the game is calm gets a larger camera, whoever goes on speaking
    /// while nothing happens comes beside the screen, a fight gets all of it back, and a shout brings the face forward. One rule
    /// for whatever is being played: it knows how loud things are and how busy the mouse is, not what is said, and not which
    /// game it is.
    ///
    /// What has been sent cannot be changed, so nothing begins before "earliest". Whoever is a second behind knows what comes and
    /// is there with the first word. Counts in seconds of the recording. For one thread.
    /// </summary>
    sealed class DirectorRules
    {
        public const double Step = ReactionRules.Step;

        sealed class Take
        {
            public Shot Shot;
            public double Start;
        }

        /// <summary>
        /// How long each one stays at least. A fight does not wait for that, nor does a shout: they wait until the last change is
        /// complete, and has been seen (Seen).
        /// </summary>
        static double Least(Shot shot)
        {
            switch (shot)
            {
                case Shot.Talk: return 3;
                case Shot.Chat: return 5;
                case Shot.Shout: return 2.2;
                default: return 3;
            }
        }

        const double Seen = 1.2;
        /// <summary>Somebody speaks when this much of the last Window seconds is voice; and no longer after so long without any.</summary>
        const double Window = 1.2, Enough = 0.6, Silence = 2.2;
        /// <summary>Before the first word, and after the last one</summary>
        const double Before = 0.3, After = 0.9;
        /// <summary>Who has spoken for so long, while nothing has happened for Calm, tells something.</summary>
        const double Tells = 8, Calm = 6;
        /// <summary>
        /// So much louder than usual is a game in which something happens (dB). What is not even as loud as Quietest never is, and
        /// what is below Audible is silence: that says nothing about how loud this game usually is. Some play very quietly.
        /// </summary>
        const double Livelier = 6, Quietest = -58, Audible = -70;
        /// <summary>
        /// A mouse that rests says little about a game: many hold it in the middle of the picture. So only a game that has been so
        /// much quieter than usual (dB) for Rests seconds makes room for somebody beside it: a lobby, a loading screen, a way home.
        /// As loud as usual again, it gets its room back.
        /// </summary>
        const double Quieter = 4, Rests = 3, Wakes = 1.5;
        /// <summary>So many clicks in so many seconds are a fight as well, and it lasts so long after the last sign of it.</summary>
        const int Clicks = 4;
        const double ClickWindow = 2, Fight = 2.5;
        /// <summary>A mouse that goes further than this in ClickWindow (parts of the picture's width) is at work.</summary>
        const double Moves = 0.15;

        readonly bool knowsMouse;
        readonly List<Take> takes = new List<Take> { new Take { Shot = Shot.Usual, Start = double.NegativeInfinity } };
        readonly Queue<bool> voices = new Queue<bool>();
        int voiced;
        readonly ReactionRules.Levels levels = new ReactionRules.Levels(120 / Step);
        double power;
        int lively;
        readonly Queue<double> clicks = new Queue<double>();
        readonly Queue<KeyValuePair<double, double>> ways = new Queue<KeyValuePair<double, double>>();
        double way;
        /// <summary>The computer has played something for a while: then that tells more than the mouse.</summary>
        bool isHeard;
        int played;
        double quietFrom = double.NaN, wokeAt = double.NaN;
        double spoke = double.NegativeInfinity, speaksFrom = double.NaN, fought = double.NegativeInfinity, fightFrom = double.NaN, worked = double.NegativeInfinity, first = double.NaN;

        /// <param name="knowsMouse">False: nobody watches the mouse, as in a game. Then only the sound tells whether something happens.</param>
        public DirectorRules(bool knowsMouse)
        {
            this.knowsMouse = knowsMouse;
        }

        public Shot Now { get { return takes[takes.Count - 1].Shot; } }

        /// <summary>The user has clicked.</summary>
        public void Click(double at)
        {
            clicks.Enqueue(at);
            worked = Math.Max(worked, at);
        }

        /// <summary>The mouse went so far (parts of the picture's width).</summary>
        public void Move(double at, double distance)
        {
            ways.Enqueue(new KeyValuePair<double, double>(at, distance));
            way += distance;
        }

        /// <summary>The next step. What the mouse did until then is already known.</summary>
        /// <param name="earliest">Before this second nothing can be changed any more.</param>
        public void Next(HeardStep h, double earliest)
        {
            double now = (h.At + 1) * Step;
            if (double.IsNaN(first)) first = now;
            Hear(h, now);
            Watch(now);
            bool speaks = !double.IsNaN(speaksFrom), fights = now - fought < Fight, shouts = h.LoudFrom >= 0 && now - (h.LoudUntil + 1) * Step < 1;

            Shot wanted = Shot.Usual;
            double from = speaks || double.IsInfinity(spoke) ? now : spoke + After;
            if (shouts)
            {
                wanted = Shot.Shout;
                from = h.LoudFrom * Step - Before / 2;
            }
            else if (fights) from = double.IsNaN(fightFrom) ? now : fightFrom;
            else if (speaks)
            {
                bool rests = isHeard ? now - quietFrom >= Rests : knowsMouse, wakes = isHeard && now - wokeAt >= Wakes;
                bool tells = now - speaksFrom >= Tells && now - fought >= Calm && now - worked >= Calm && rests && now - first >= Calm;
                // Whoever has begun to tell something is not left because the mouse was touched: a click or two are no fight.
                wanted = tells || Now == Shot.Chat && !wakes ? Shot.Chat : Shot.Talk;
                from = Now == Shot.Usual ? speaksFrom - Before : now;
            }
            if (wanted == Now) return;

            Take last = takes[takes.Count - 1];
            bool isUrgent = wanted == Shot.Shout || fights && Now != Shot.Shout;
            double at = Math.Max(Math.Max(from, earliest), last.Start + (isUrgent ? Seen : Least(last.Shot)));
            // Not yet; and when it is time, something else may be wanted.
            if (at > now) return;
            takes.Add(new Take { Shot = wanted, Start = Math.Max(0, at) });
        }

        void Hear(HeardStep h, double now)
        {
            // A shout alone is nothing that somebody tells. Whoever has spoken before goes on afterwards.
            bool speaks = h.Speaks && !(h.LoudFrom >= 0 && h.LoudUntil == h.At);
            if (h.Speaks && !speaks && speaksFrom >= h.LoudFrom * Step - Before)
            {
                speaksFrom = double.NaN;
                voices.Clear();
                voiced = 0;
            }
            voices.Enqueue(speaks);
            if (speaks) voiced++;
            if (voices.Count > Window / Step && voices.Dequeue()) voiced--;
            if (h.Speaks) spoke = now;
            if (voiced >= Window / Step * Enough)
            {
                if (double.IsNaN(speaksFrom))
                {
                    int i = 0;
                    foreach (bool v in voices)
                    {
                        if (v) break;
                        i++;
                    }
                    speaksFrom = now - (voices.Count - i) * Step;
                }
            }
            else if (now - spoke > Silence) speaksFrom = double.NaN;

            // A second of it: a single shot is no fight.
            power += (h.Computer - power) * Step;
            double level = 10 * Math.Log10(power + 1e-9);
            double usual = levels.At(0.5);
            bool isLively = isHeard && level > Quietest && level > usual + Livelier;
            if (!(isHeard && level < usual - Quieter)) quietFrom = double.NaN;
            else if (double.IsNaN(quietFrom)) quietFrom = now;
            if (level < usual - 1) wokeAt = double.NaN;
            else if (double.IsNaN(wokeAt)) wokeAt = now;
            if (level > Audible)
            {
                levels.Add(level);
                isHeard |= ++played * Step > 5;
            }
            lively = isLively ? lively + 1 : 0;
            if (lively * Step >= 0.5) FightAt(now, now - lively * Step);
        }

        void Watch(double now)
        {
            while (clicks.Count > 0 && clicks.Peek() < now - ClickWindow) clicks.Dequeue();
            if (clicks.Count >= Clicks) FightAt(now, clicks.Peek());
            while (ways.Count > 0 && ways.Peek().Key < now - ClickWindow) way -= ways.Dequeue().Value;
            if (ways.Count == 0) way = 0;
            if (way > Moves) worked = now;
            if (!knowsMouse) worked = double.NegativeInfinity;
        }

        void FightAt(double now, double from)
        {
            if (now - fought >= Fight) fightFrom = from;
            fought = now;
        }

        /// <summary>From here on nobody directs: the look that the user has chosen.</summary>
        public void Rest(double at)
        {
            if (Now != Shot.Usual) takes.Add(new Take { Shot = Shot.Usual, Start = Math.Max(at, takes[takes.Count - 1].Start + Step) });
        }

        /// <summary>What was decided, as parts of the video. What has not come to its end yet ends at "end".</summary>
        /// <param name="look">The look that the user has chosen, which is seen in between</param>
        /// <param name="since">Without those that ended before this second</param>
        public List<LayoutPart> Parts(IPlacement look, bool isWide, double since, double end)
        {
            List<LayoutPart> parts = new List<LayoutPart>();
            for (int i = 1; i < takes.Count; i++)
            {
                double until = i + 1 < takes.Count ? Math.Min(end, takes[i + 1].Start) : end;
                if (takes[i].Shot == Shot.Usual || until <= since || until <= takes[i].Start) continue;
                LayoutPart p = Of(takes[i].Shot, look, isWide);
                p.Start = takes[i].Start;
                p.End = until;
                parts.Add(p);
            }
            return parts;
        }

        /// <summary>Only a camera that lies over the screen can come forward and go back.</summary>
        public static bool CanDirect(Project p)
        {
            return p.HasCameraVideo && ((IPlacement)p.CameraStyle).Kind == LayoutKind.Bubble;
        }

        /// <summary>The user has given the camera another place or size: what was directed goes with it.</summary>
        public static void Follow(LayoutPart part, IPlacement old, IPlacement look, bool isWide)
        {
            Shot shot = part.Layout == LayoutKind.Split ? Shot.Chat : part.Size > (Of(Shot.Talk, old, isWide).Size + Of(Shot.Shout, old, isWide).Size) / 2 ? Shot.Shout : Shot.Talk;
            LayoutPart now = Of(shot, look, isWide);
            part.Side = now.Side;
            part.Size = now.Size;
            part.Corner = now.Corner;
            part.Place = now.Place;
        }

        /// <summary>The larger camera stays in its corner; beside the screen it is on the same side.</summary>
        static LayoutPart Of(Shot shot, IPlacement look, bool isWide)
        {
            LayoutPart p = Arrangement.Like(look, LayoutKind.Bubble, isWide);
            p.IsAuto = true;
            double size = Maths.Sane(look.Size, 0.05, 0.9, 0.24);
            if (shot == Shot.Talk) p.Size = Math.Max(size, Math.Min(0.4, size * 1.45));
            else if (shot == Shot.Shout) p.Size = Math.Max(size, Math.Min(0.56, size * 2.1));
            else
            {
                p.Side = Arrangement.PlaceOf(look).X < 0.5 ? CameraSide.Left : CameraSide.Right;
                p.Share = 0.34;
                p.Layout = LayoutKind.Split;
                Arrangement.Turn(p, isWide);
            }
            return p;
        }
    }
}
