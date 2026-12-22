using System;
using System.Collections.Generic;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    struct ZoomState
    {
        /// <summary>1 = full view</summary>
        public double Scale;
        /// <summary>Point to center on, normalized screen coordinates (TOP-LEFT origin).</summary>
        public Vec Center;
    }

    /// <summary>
    /// The path of the virtual camera, computed once from the zoom segments; then read only, from any thread.
    /// The numbers match Sources/Kadraj/Rendering/ZoomEngine.swift.
    /// </summary>
    sealed class ZoomTimeline
    {
        const double TableRate = 60;
        const int MaxTableSamples = 600000;
        /// <summary>
        /// Spring of the focus point (rad/s), run forward and backward over each zoomed stretch: smooths pushes at the
        /// dead zone and jumps between segments without lagging behind the cursor.
        /// </summary>
        const double FocusOmega = 6;
        /// <summary>The camera stays put while the cursor is in this middle part of the zoomed view.</summary>
        const double DeadZone = 0.5;
        const double Epsilon = 1e-6;

        readonly double duration, rate;
        readonly double[] scales;
        readonly Vec[] centers;

        /// <param name="extentX">Width of the whole canvas in units of the (unzoomed) screen's width; extentY likewise.
        /// The dead zone is a part of what is visible, and that includes the background around the screen.</param>
        public ZoomTimeline(List<Zoom> zooms, ZoomSettings settings, CursorTimeline cursor, double length,
            double extentX = 1, double extentY = 1)
        {
            duration = Maths.IsFinite(length) ? Math.Max(0, length) : 0;
            double transition = Maths.Sane(settings.TransitionDuration, 0.05, 5, 0.8);
            extentX = Maths.Sane(extentX, 1, 50, 1);
            extentY = Maths.Sane(extentY, 1, 50, 1);

            List<Zoom> segments = new List<Zoom>();
            foreach (Zoom z in zooms)
            {
                if (!Maths.IsFinite(z.Start + z.End + z.Scale) || z.End <= z.Start) continue;
                Zoom s = new Zoom { Start = z.Start, End = z.End, Scale = Maths.Clamp(z.Scale, 1, 10) };
                if (z.Focus.Manual && Maths.IsFinite(z.Focus.X + z.Focus.Y))
                    s.Focus = ZoomFocus.At(Maths.Clamp(z.Focus.X, 0, 1), Maths.Clamp(z.Focus.Y, 0, 1));
                int at = segments.Count;
                while (at > 0 && segments[at - 1].Start > s.Start) at--;
                segments.Insert(at, s);
            }

            int count = (int)Math.Min(MaxTableSamples, Math.Max(2, Math.Ceiling(duration * TableRate) + 1));
            rate = duration > 1e-3 ? (count - 1) / duration : TableRate;
            double dt = 1 / rate;

            // Not zoomed: the center does not matter; it stays on the cursor.
            scales = new double[count];
            centers = new Vec[count];
            for (int i = 0; i < count; i++)
            {
                scales[i] = 1;
                centers[i] = cursor.CameraPosition(i * dt).Clamp01();
            }
            if (segments.Count == 0) return;

            // 1) Scale = the largest of the overlapping segments; remember which one that is.
            int[] dominant = new int[count];
            for (int i = 0, first = 0; i < count; i++)
            {
                double t = i * dt, scale = 1;
                dominant[i] = -1;
                while (first < segments.Count && segments[first].End <= t) first++;
                for (int k = first; k < segments.Count && segments[k].Start < t; k++)
                {
                    Zoom z = segments[k];
                    if (t >= z.End) continue;
                    double s = 1 + (z.Scale - 1) * Weight(t, z.Start, z.End, transition);
                    if (s <= scale + 1e-12) continue;
                    scale = s;
                    dominant[i] = k;
                }
                scales[i] = scale;
            }

            // 2) Each zoomed stretch: a path that moves only at the dead zone, then smoothed.
            for (int i = 0; i < count; )
            {
                int j = i;
                while (j < count && scales[j] > 1 + Epsilon && dominant[j] >= 0) j++;
                if (j == i) { i++; continue; }

                Vec[] anchors = new Vec[j - i];
                for (int n = i; n < j; n++)
                {
                    Zoom z = segments[dominant[n]];
                    if (z.Focus.Manual)
                    {
                        anchors[n - i] = new Vec(z.Focus.X, z.Focus.Y);
                        continue;
                    }
                    // While zooming in, aim at where the cursor will be once zoomed in.
                    double rampEnd = Math.Min(z.Start + transition, (z.Start + z.End) / 2);
                    Vec target = cursor.CameraPosition(Math.Max(n * dt, rampEnd)).Clamp01();
                    if (n == i)
                    {
                        anchors[0] = target;
                        continue;
                    }
                    Vec a = anchors[n - i - 1];
                    a.X = Push(a.X, target.X, DeadZone * 0.5 * extentX / z.Scale);
                    a.Y = Push(a.Y, target.Y, DeadZone * 0.5 * extentY / z.Scale);
                    anchors[n - i] = a.Clamp01();
                }
                if (anchors.Length > 2)
                {
                    for (int pass = 0; pass < 2; pass++)
                    {
                        anchors = CursorTimeline.Spring(anchors, FocusOmega, dt);
                        Array.Reverse(anchors);
                    }
                }
                for (int n = i; n < j; n++) centers[n] = anchors[n - i].Clamp01();
                i = j;
            }
        }

        /// <summary>t in SOURCE seconds.</summary>
        public ZoomState StateAt(double t)
        {
            double f = (Maths.IsFinite(t) ? Maths.Clamp(t, 0, duration) : 0) * rate;
            int i0 = Math.Min((int)f, scales.Length - 1), i1 = Math.Min(i0 + 1, scales.Length - 1);
            double u = f - i0;
            ZoomState state = new ZoomState();
            state.Scale = Math.Max(1, scales[i0] + (scales[i1] - scales[i0]) * u);
            state.Center = Vec.Lerp(centers[i0], centers[i1], u);
            return state;
        }

        /// <summary>Eases in over the transition and out again at the end; short segments stay below 1.</summary>
        static double Weight(double t, double start, double end, double transition)
        {
            double x = Maths.Clamp(Math.Min((t - start) / transition, (end - t) / transition), 0, 1);
            return x * x * x * (x * (x * 6 - 15) + 10);
        }

        static double Push(double anchor, double p, double half)
        {
            return p > anchor + half ? p - half : p < anchor - half ? p + half : anchor;
        }
    }

    /// <summary>Makes zoom segments from the clicks of a recording.</summary>
    static class AutoZoom
    {
        /// <summary>Clicks closer together than this belong to the same group.</summary>
        const double ClusterGap = 2.5;
        const double LeadIn = 0.6, HoldAfter = 1.8, MinLength = 2, MergeGap = 1, IgnoreFirst = 0.3;

        struct Span
        {
            public double Start, End;
        }

        public static List<Zoom> Generate(RecordingEvents events, double duration, double scale)
        {
            List<Zoom> zooms = new List<Zoom>();
            if (!Maths.IsFinite(duration) || duration <= 0) return zooms;
            scale = Maths.Sane(scale, 1.1, 5, 2);
            List<double> times = new List<double>();
            foreach (ClickEvent c in events.Clicks)
            {
                // Clicks beside the recorded area (second monitor, another window) have nothing to zoom to, and what is covered is nothing to look at.
                if (events.Hidden.Exists(delegate(HiddenPlace h) { return h.Kind == HiddenKind.Window && h.Contains(c.T, c.X, c.Y); })) continue;
                if (c.Button == 0 && c.T >= IgnoreFirst && c.T <= duration && c.X >= 0 && c.X <= 1 && c.Y >= 0 && c.Y <= 1) times.Add(c.T);
            }
            times.Sort();

            // 1) Groups of clicks.
            List<Span> clusters = new List<Span>();
            foreach (double t in times)
            {
                Span s = new Span { Start = t, End = t };
                if (clusters.Count > 0 && t - clusters[clusters.Count - 1].End < ClusterGap)
                {
                    s.Start = clusters[clusters.Count - 1].Start;
                    clusters.RemoveAt(clusters.Count - 1);
                }
                clusters.Add(s);
            }

            // 2) With some time around them and a minimum length; 3) joined where the pause between two is short.
            List<Span> merged = new List<Span>();
            foreach (Span c in clusters)
            {
                Span r = new Span { Start = Math.Max(0, c.Start - LeadIn), End = Math.Min(duration, c.End + HoldAfter) };
                if (r.End - r.Start < MinLength)
                {
                    r.End = Math.Min(duration, r.Start + MinLength);
                    if (r.End - r.Start < MinLength) r.Start = Math.Max(0, r.End - MinLength);
                }
                if (r.End - r.Start < 0.25) continue;
                if (merged.Count > 0 && r.Start - merged[merged.Count - 1].End < MergeGap)
                {
                    Span last = merged[merged.Count - 1];
                    merged.RemoveAt(merged.Count - 1);
                    r.Start = last.Start;
                    r.End = Math.Max(last.End, r.End);
                }
                merged.Add(r);
            }
            foreach (Span s in merged) zooms.Add(new Zoom { Start = s.Start, End = s.End, Scale = scale, IsAuto = true });
            return zooms;
        }
    }
}
