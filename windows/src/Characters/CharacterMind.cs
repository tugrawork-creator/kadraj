using System;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>A pose, and where the character looks: the renderer knows where that is, seen from it.</summary>
    struct CharacterMoment
    {
        public CharacterPose Pose;
        /// <summary>What the eyes look at, as a place in the recording (0 ... 1 from the left and the top), and how much: 0 = at the viewer</summary>
        public double EyesX, EyesY, Eyes;
        /// <summary>The same for the head, which follows slowly</summary>
        public double HeadX, HeadY, Head;

        /// <summary>The pose of a character on a canvas, now that it is known where it and the recording are.</summary>
        /// <param name="screen">Null: only the character is seen, so there is nothing to look at but the viewer.</param>
        public CharacterPose Seen(Area? screen, Area card)
        {
            CharacterPose p = Pose;
            double x = 0, y = 0;
            Aim(screen, card, HeadX, HeadY, Head, ref x, ref y);
            p.Turn += x * 0.60;
            p.Nod += y * 0.55;
            x = y = 0;
            Aim(screen, card, EyesX, EyesY, Eyes, ref x, ref y);
            // The eyes sit in the head: they turn by what it does not.
            p.GazeX = Maths.Clamp(p.GazeX + (x - p.Turn) / 0.50, -1, 1);
            p.GazeY = Maths.Clamp(p.GazeY + (y - p.Nod * 0.7) / 0.45, -1, 1);
            return p;
        }

        /// <summary>The direction to a place in the recording (radians)</summary>
        static void Aim(Area? screen, Area card, double atX, double atY, double much, ref double x, ref double y)
        {
            if (!screen.HasValue || screen.Value.IsEmpty || card.IsEmpty) return;
            Vec to = screen.Value.Point(new Vec(atX, atY));
            double deep = Math.Max(card.Height * 1.6, screen.Value.Width * 0.75);
            x = Maths.Clamp(Math.Atan2(to.X - card.CenterX, deep), -0.62, 0.62) * much;
            y = Maths.Clamp(Math.Atan2(card.CenterY - to.Y, deep), -0.42, 0.42) * much;
        }
    }

    /// <summary>
    /// Makes a character live: it speaks with somebody's voice, looks at what they do, blinks, breathes, taps along when they
    /// click, and jumps when they shout. The same input always gives the same character, so a video looks like its preview.
    /// Takes sixty steps in a second. For one thread.
    /// </summary>
    sealed class CharacterMind
    {
        public const int Rate = VoiceEar.Rate;
        const double Step = 1.0 / Rate;

        /// <summary>Goes to a value and swings a little if it is not damped enough.</summary>
        struct Spring
        {
            public double At, Speed;

            public double To(double wanted, double frequency, double damping)
            {
                Speed += ((wanted - At) * frequency * frequency - 2 * damping * frequency * Speed) * Step;
                return At += Speed * Step;
            }
        }

        /// <summary>Numbers that look like chance and are always the same</summary>
        uint seed = 2463534242;
        double Chance()
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            return seed / 4294967296.0;
        }

        double Chance(double from, double to)
        {
            return from + (to - from) * Chance();
        }

        /// <summary>What it does when nobody clicks: the recording says nothing about the mouse, as with games.</summary>
        readonly bool isPlaying;
        double time;
        double open, wide, teeth, talk, beat, excited, happy, sleepy, sinceFlap, furthest;
        bool speaks;
        double silent, still, blink = -1, nextBlink = 2.5, nextEar = 5, earSide, ear, nextGesture = 7, gesture, gestureSide, nextTap = 1, sinceJump = 10, wasExcited;
        double lookUntil, lookX = 0.5, lookY = 0.45, wantedX = 0.5, wantedY = 0.45, nextGlance, eyesX = 0.5, eyesY = 0.45, eyes, headX = 0.5, headY = 0.45, head;
        bool looksAtViewer = true;
        Spring turn, nod, tilt, rise, lean, leftPaw, rightPaw;
        double leftTap = -1, rightTap = -1;
        double swayFrom, swayTo, swayAt = 1, bowFrom, bowTo, bowAt = 1;

        public CharacterMind(bool isPlaying)
        {
            this.isPlaying = isPlaying;
        }

        static double Towards(double at, double wanted, double seconds)
        {
            return at + (wanted - at) * (1 - Math.Exp(-Step / seconds));
        }

        static double Smooth(double u)
        {
            u = Maths.Clamp(u, 0, 1);
            return u * u * (3 - 2 * u);
        }

        /// <summary>A tap of a paw: up, and down onto the table. It lands TapBefore steps after it began.</summary>
        public const int TapBefore = 6;

        static double Tap(ref double at)
        {
            if (at < 0) return 0;
            double u = at / TapBefore;
            at++;
            if (u >= 1)
            {
                at = -1;
                return 0;
            }
            return Math.Sin(Math.PI * Math.Pow(u, 0.7)) * 0.42;
        }

        /// <param name="mouth">How the mouth is now, see VoiceScale</param>
        /// <param name="pointer">Where the mouse is (fractions of the recording); null = unknown</param>
        /// <param name="clicks">A mouse button goes down TapBefore steps from now.</param>
        /// <param name="keys">The same for a key.</param>
        public CharacterMoment Next(Mouth mouth, Vec? pointer, bool clicks, bool keys)
        {
            time += Step;
            CharacterMoment m = new CharacterMoment();

            // ---------------------------------------------------------------- The mouth: opens fast, closes a little slower
            open = Towards(open, mouth.Open, mouth.Open > open ? 0.018 : 0.030);
            wide = Towards(wide, mouth.IsVoice ? mouth.Wide : 0, 0.045);
            teeth = Towards(teeth, mouth.Teeth, 0.022);
            talk = Towards(talk, mouth.IsVoice ? 1 : 0, mouth.IsVoice ? 0.18 : 0.9);
            beat = Towards(beat, Math.Min(1.3, mouth.Loud), mouth.Loud > beat ? 0.05 : 0.13);
            double shout = mouth.IsVoice ? Maths.Clamp((mouth.Above - 8) / 7, 0, 1) : 0;
            excited = Towards(excited, shout, shout > excited ? 0.07 : 0.75);
            silent = mouth.IsVoice ? 0 : silent + Step;

            // It has shouted, and now it is glad.
            if (excited > 0.6) wasExcited = 1;
            else if (excited < 0.35 && wasExcited > 0)
            {
                happy = 1.9;
                wasExcited = 0;
            }
            happy = Math.Max(0, happy - Step);
            double glad = Smooth(happy / 0.35);

            // One that is only open or closed closes between syllables as well: where it would be much less open than just now.
            // It stays so for a moment, or it would flicker.
            sinceFlap += Step;
            furthest = speaks ? Math.Max(furthest, open) : Math.Min(furthest, open);
            if (speaks ? sinceFlap > 0.09 && (open < 0.12 || open < furthest * 0.6 && open < furthest - 0.08)
                : sinceFlap > 0.055 && open > 0.20 && open > furthest + 0.12)
            {
                speaks = !speaks;
                sinceFlap = 0;
                furthest = open;
            }
            m.Pose.Speaks = speaks ? 1 : 0;

            // ---------------------------------------------------------------- Asleep, where one can know that nobody is there
            bool isBusy = clicks || keys || pointer.HasValue && (Math.Abs(pointer.Value.X - lookX) > 0.02 || Math.Abs(pointer.Value.Y - lookY) > 0.02);
            still = isBusy || mouth.IsVoice ? 0 : still + Step;
            sleepy = Towards(sleepy, !isPlaying && still > 50 ? 1 : 0, still > 50 ? 2.5 : 0.15);

            // ---------------------------------------------------------------- Where it looks
            if (time >= lookUntil)
            {
                // Whoever begins to speak looks at the one they speak to, and then back at what they do.
                looksAtViewer = !looksAtViewer && Chance() < (talk > 0.4 ? 0.75 : 0.35);
                lookUntil = time + (looksAtViewer ? Chance(1.1, 2.8) : Chance(1.6, 4.5));
                if (Chance() < 0.45 && blink < 0) blink = 0;
            }
            if (pointer.HasValue)
            {
                lookX = pointer.Value.X;
                lookY = pointer.Value.Y;
            }
            else if (time >= nextGlance)
            {
                // Games: the middle is where things happen, with a look at a corner now and then.
                bool isCorner = Chance() < 0.18;
                wantedX = isCorner ? (Chance() < 0.5 ? 0.12 : 0.88) : Chance(0.30, 0.70);
                wantedY = isCorner ? (Chance() < 0.5 ? 0.12 : 0.88) : Chance(0.30, 0.62);
                nextGlance = time + (isCorner ? Chance(0.35, 0.8) : Chance(0.5, 1.8));
            }
            if (!pointer.HasValue)
            {
                lookX = wantedX;
                lookY = wantedY;
            }
            double toScreen = looksAtViewer || excited > 0.5 || sleepy > 0.5 ? 0 : 1;
            eyesX = Towards(eyesX, lookX, 0.045);
            eyesY = Towards(eyesY, lookY, 0.045);
            eyes = Towards(eyes, toScreen, 0.040);
            headX = Towards(headX, lookX, 0.30);
            headY = Towards(headY, lookY, 0.30);
            head = Towards(head, toScreen, 0.22);

            // ---------------------------------------------------------------- Eyelids
            if (blink < 0 && (nextBlink -= Step) <= 0) blink = 0;
            double lids = 0;
            if (blink >= 0)
            {
                blink += Step;
                lids = blink < 0.055 ? Smooth(blink / 0.055) : blink < 0.085 ? 1 : 1 - Smooth((blink - 0.085) / 0.11);
                if (blink > 0.2)
                {
                    blink = -1;
                    nextBlink = Chance() < 0.12 ? 0.12 : Chance(1.8, 5.5);
                }
            }
            double wonder = Smooth(excited * 1.2) * (1 - glad);
            lids = Math.Max(lids * (1 - wonder), Smooth(sleepy));

            // ---------------------------------------------------------------- The head sways, more so while it speaks
            swayAt += Step / (talk > 0.5 ? 0.85 : 1.9);
            if (swayAt >= 1)
            {
                swayAt = 0;
                swayFrom = swayTo;
                swayTo = Chance(-1, 1);
            }
            bowAt += Step / (talk > 0.5 ? 0.62 : 1.5);
            if (bowAt >= 1)
            {
                bowAt = 0;
                bowFrom = bowTo;
                bowTo = Chance(-1, 1);
            }
            double sway = swayFrom + (swayTo - swayFrom) * Smooth(swayAt), bow = bowFrom + (bowTo - bowFrom) * Smooth(bowAt), lively = 0.35 + 0.65 * talk;
            m.Pose.Turn = turn.To(sway * 0.085 * lively, 9, 0.8);
            m.Pose.Tilt = tilt.To(bow * 0.075 * lively + glad * 0.06, 8, 0.7);
            m.Pose.Nod = nod.To(-0.075 * Math.Min(1, beat) * talk + 0.035 * talk + 0.13 * wonder - 0.16 * sleepy + sway * bow * 0.03, 13, 0.62);
            m.Pose.Lean = lean.To(sway * 0.022 * lively, 5, 0.8);

            // ---------------------------------------------------------------- A shout makes it jump
            sinceJump += Step;
            if (wonder > 0.45 && sinceJump > 1.4)
            {
                sinceJump = 0;
                rise.Speed += 1.35;
            }
            m.Pose.Rise = Math.Max(-0.02, rise.To(beat * talk * 0.012, 15, 0.42));

            // ---------------------------------------------------------------- Paws
            if (clicks) rightTap = 0;
            if (keys) leftTap = 0;
            if (isPlaying && (nextTap -= Step) <= 0)
            {
                // One hand on the keys, the other one on the mouse
                if (Chance() < 0.7) leftTap = leftTap < 0 ? 0 : leftTap;
                else rightTap = rightTap < 0 ? 0 : rightTap;
                nextTap = Chance() < 0.55 ? Chance(0.14, 0.3) : Chance(0.5, 2.2);
            }
            if (talk > 0.6 && (nextGesture -= Step) <= 0)
            {
                gesture = Chance(0.7, 1.4);
                gestureSide = Chance() < 0.65 ? 1 : 0;
                nextGesture = Chance(5, 12);
            }
            gesture = Math.Max(0, gesture - Step);
            double wave = gesture > 0 ? 0.62 + 0.25 * beat : 0, both = wonder * 0.85;
            m.Pose.LeftPaw = Math.Max(0, leftPaw.To(Math.Max(both, gestureSide < 0.5 ? wave : 0), 14, 0.7)) + Tap(ref leftTap);
            m.Pose.RightPaw = Math.Max(0, rightPaw.To(Math.Max(both, gestureSide > 0.5 ? wave : 0), 14, 0.7)) + Tap(ref rightTap);

            // ---------------------------------------------------------------- Ears, breath, light
            if ((nextEar -= Step) <= 0)
            {
                nextEar = Chance(3, 10);
                ear = 0.22;
                earSide = Chance();
            }
            ear = Math.Max(0, ear - Step);
            double twitch = Math.Sin(Math.PI * ear / 0.22) * 0.8;
            m.Pose.LeftEar = (earSide < 0.6 ? twitch : 0) - 0.35 * wonder + 0.5 * sleepy;
            m.Pose.RightEar = (earSide >= 0.4 ? twitch : 0) - 0.35 * wonder + 0.5 * sleepy;
            m.Pose.Breath = 0.5 - 0.5 * Math.Cos(time * 2 * Math.PI / 3.6);
            m.Pose.Glow = Maths.Clamp(0.55 * Math.Min(1.2, beat) * talk + excited, 0, 1);

            m.Pose.Open = open;
            m.Pose.Wide = wide;
            m.Pose.Teeth = teeth;
            m.Pose.Smile = Maths.Clamp(0.28 + 0.75 * glad - 0.15 * talk - 0.3 * wonder, -1, 1);
            m.Pose.LeftLid = m.Pose.RightLid = lids;
            m.Pose.Laugh = glad * 0.95;
            m.Pose.Wonder = wonder;
            m.EyesX = eyesX;
            m.EyesY = eyesY;
            m.Eyes = eyes;
            m.HeadX = headX;
            m.HeadY = headY;
            m.Head = head;
            return m;
        }
    }
}
