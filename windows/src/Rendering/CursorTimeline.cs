using System;
using System.Collections.Generic;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    struct Vec
    {
        public double X, Y;

        public Vec(double x, double y)
        {
            X = x;
            Y = y;
        }

        public static Vec Lerp(Vec a, Vec b, double u)
        {
            return new Vec(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u);
        }

        public Vec Clamp01()
        {
            return new Vec(Maths.Clamp(X, 0, 1), Maths.Clamp(Y, 0, 1));
        }
    }

    static class Maths
    {
        public static double Clamp(double value, double low, double high)
        {
            return value < low ? low : value > high ? high : value;
        }

        public static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>value clamped, or the fallback when it is not a number.</summary>
        public static double Sane(double value, double low, double high, double fallback)
        {
            return IsFinite(value) ? Clamp(value, low, high) : fallback;
        }

        /// <summary>Rounds half away from zero, like Swift.</summary>
        public static double Round(double value)
        {
            return Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }

    struct Ripple
    {
        public Vec Position;
        /// <summary>0 ... 1</summary>
        public double Progress;
    }

    struct CursorState
    {
        /// <summary>Smoothed position, normalized screen coordinates (TOP-LEFT origin).</summary>
        public Vec Position;
        /// <summary>0 ... 1 (fades when idle or outside the recorded area).</summary>
        public double Opacity;
        /// <summary>1, briefly less right after a click (the cursor is pressed down).</summary>
        public double PressScale;
        public List<Ripple> Ripples;
    }

    /// <summary>
    /// A smoothed cursor path (spring-damped, ~120 Hz table) made from the raw samples once; then read only, from any
    /// thread. The numbers match Sources/Kadraj/Rendering/CursorEngine.swift: the same project must look the same on
    /// both systems.
    /// </summary>
    sealed class CursorTimeline
    {
        const double TableRate = 120;
        /// <summary>Very long recordings get a proportionally lower rate.</summary>
        const int MaxTableSamples = 1000000;
        /// <summary>Spring stiffness (angular frequency, rad/s) at smoothing 0 and 1.</summary>
        const double OmegaRaw = 90, OmegaSmooth = 5;
        /// <summary>Much slower spring for the camera (zooms that follow the cursor).</summary>
        const double OmegaCamera = 5;
        const double RippleDuration = 0.5, PressDuration = 0.15, PressDepth = 0.15;
        const double IdleFadeOut = 0.3, IdleFadeIn = 0.18;
        /// <summary>Movement below this many points between two samples is no activity.</summary>
        const double MovementThreshold = 0.75;
        /// <summary>Normalized distance over which the cursor fades after it left the recorded area.</summary>
        const double EdgeFadeDistance = 0.025;

        readonly bool hasCursor, showClicks, hideWhenIdle;
        readonly double duration, rate, idleDelay;
        readonly Vec[] path, cameraPath;
        readonly double[] clickTimes, idleStarts, idleEnds;
        readonly Vec[] clickPoints;

        public CursorTimeline(RecordingEvents events, CursorStyle style, double length)
        {
            List<CursorSample> samples = new List<CursorSample>(events.Cursor);
            List<ClickEvent> clicks = new List<ClickEvent>(events.Clicks);
            samples.RemoveAll(delegate(CursorSample s) { return !Maths.IsFinite(s.T + s.X + s.Y); });
            clicks.RemoveAll(delegate(ClickEvent c) { return !Maths.IsFinite(c.T + c.X + c.Y); });
            StableSort(samples, delegate(CursorSample s) { return s.T; });
            StableSort(clicks, delegate(ClickEvent c) { return c.T; });

            double span = Maths.IsFinite(length) ? Math.Max(0, length) : 0;
            if (span <= 0 && samples.Count > 0) span = Math.Max(0, samples[samples.Count - 1].T);
            duration = span;
            int count = (int)Math.Min(MaxTableSamples, Math.Max(2, Math.Ceiling(span * TableRate) + 1));
            rate = span > 1e-3 ? (count - 1) / span : TableRate;

            hasCursor = samples.Count > 0;
            showClicks = style.ShowClicks;
            hideWhenIdle = style.HideWhenIdle;
            idleDelay = Maths.IsFinite(style.IdleDelay) ? Math.Max(0, style.IdleDelay) : 2;
            clickTimes = new double[clicks.Count];
            clickPoints = new Vec[clicks.Count];
            for (int i = 0; i < clicks.Count; i++)
            {
                clickTimes[i] = clicks[i].T;
                clickPoints[i] = new Vec(clicks[i].X, clicks[i].Y);
            }
            if (!hasCursor)
            {
                path = cameraPath = new[] { new Vec(0.5, 0.5), new Vec(0.5, 0.5) };
                idleStarts = idleEnds = new double[0];
                return;
            }

            // 1) A uniform table by linear interpolation of the samples.
            Vec[] raw = new Vec[count];
            double step = 1 / rate;
            for (int i = 0, j = 0; i < count; i++)
            {
                double t = i * step;
                while (j + 1 < samples.Count && samples[j + 1].T <= t) j++;
                CursorSample a = samples[j];
                raw[i] = new Vec(a.X, a.Y);
                if (t <= a.T || j + 1 >= samples.Count) continue;
                CursorSample b = samples[j + 1];
                raw[i] = Vec.Lerp(raw[i], new Vec(b.X, b.Y), b.T - a.T > 1e-9 ? (t - a.T) / (b.T - a.T) : 1);
            }

            // 2) Critically damped springs over the table. The camera's runs forward and then backward (no lag): it is
            //    smooth without trailing behind the action, because the whole recording is known in advance.
            double smoothing = Maths.Sane(style.Smoothing, 0, 1, 0.6);
            double omega = OmegaRaw * Math.Pow(OmegaSmooth / OmegaRaw, smoothing);
            path = Spring(raw, omega, step);
            cameraPath = Spring(raw, Math.Min(OmegaCamera, omega), step);
            Array.Reverse(cameraPath);
            cameraPath = Spring(cameraPath, Math.Min(OmegaCamera, omega), step);
            Array.Reverse(cameraPath);

            // 3) Gaps without movement or clicks that are longer than the idle delay. The last one never ends.
            List<double> activity = new List<double> { 0 };
            double w = events.CaptureWidth > 0 ? events.CaptureWidth : 1440, h = events.CaptureHeight > 0 ? events.CaptureHeight : 900;
            for (int k = 1; k < samples.Count; k++)
            {
                double dx = (samples[k].X - samples[k - 1].X) * w, dy = (samples[k].Y - samples[k - 1].Y) * h;
                if (dx * dx + dy * dy <= MovementThreshold * MovementThreshold) continue;
                activity.Add(samples[k - 1].T);
                activity.Add(samples[k].T);
            }
            activity.AddRange(clickTimes);
            activity.Sort();
            List<double> starts = new List<double>(), ends = new List<double>();
            for (int k = 0; k < activity.Count; k++)
            {
                double end = k + 1 < activity.Count ? activity[k + 1] : double.PositiveInfinity;
                if (end - activity[k] <= idleDelay) continue;
                starts.Add(activity[k]);
                ends.Add(end);
            }
            idleStarts = starts.ToArray();
            idleEnds = ends.ToArray();
        }

        public CursorState StateAt(double t)
        {
            if (!Maths.IsFinite(t)) t = 0;
            CursorState state = new CursorState();
            state.Ripples = RipplesAt(t);
            state.PressScale = PressAt(t);
            state.Position = Sample(path, t);
            if (!hasCursor) return state;
            double opacity = hideWhenIdle ? IdleOpacity(t) : 1;
            Vec p = state.Position;
            double outside = Math.Max(Math.Max(0, Math.Max(-p.X, p.X - 1)), Math.Max(-p.Y, p.Y - 1));
            if (outside > 0) opacity *= 1 - Math.Min(1, outside / EdgeFadeDistance);
            state.Opacity = Maths.Clamp(opacity, 0, 1);
            return state;
        }

        /// <summary>The very smooth, camera-like path, for zooms that follow the cursor.</summary>
        public Vec CameraPosition(double t)
        {
            return Sample(cameraPath, Maths.IsFinite(t) ? t : 0);
        }

        Vec Sample(Vec[] table, double t)
        {
            double f = Maths.Clamp(t, 0, duration) * rate;
            int i0 = Math.Min((int)f, table.Length - 1), i1 = Math.Min(i0 + 1, table.Length - 1);
            return Vec.Lerp(table[i0], table[i1], f - i0);
        }

        /// <summary>Index of the first element that is greater than x.</summary>
        static int UpperBound(double[] values, double x)
        {
            int low = 0, high = values.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (values[middle] <= x) low = middle + 1; else high = middle;
            }
            return low;
        }

        double IdleOpacity(double t)
        {
            int k = UpperBound(idleStarts, t) - 1;
            if (k < 0 || t >= idleEnds[k]) return 1;
            double fadeOut = 1 - Maths.Clamp((t - (idleStarts[k] + idleDelay)) / IdleFadeOut, 0, 1);
            double fadeIn = double.IsInfinity(idleEnds[k]) ? 0 : Maths.Clamp((t - (idleEnds[k] - IdleFadeIn)) / IdleFadeIn, 0, 1);
            return Math.Max(fadeOut, fadeIn);
        }

        double PressAt(double t)
        {
            double scale = 1;
            for (int k = UpperBound(clickTimes, t) - 1; k >= 0; k--)
            {
                double u = (t - clickTimes[k]) / PressDuration;
                if (u >= 1) break;
                // Fast press (the first 30 %), softer release.
                double amount;
                if (u < 0.3)
                {
                    double v = 1 - u / 0.3;
                    amount = 1 - v * v * v;
                }
                else
                {
                    double x = Maths.Clamp((u - 0.3) / 0.7, 0, 1);
                    amount = 1 - x * x * (3 - 2 * x);
                }
                scale = Math.Min(scale, 1 - PressDepth * amount);
            }
            return scale;
        }

        List<Ripple> RipplesAt(double t)
        {
            List<Ripple> list = new List<Ripple>();
            if (!showClicks) return list;
            for (int k = UpperBound(clickTimes, t - RippleDuration); k < clickTimes.Length && clickTimes[k] <= t; k++)
            {
                Ripple r = new Ripple();
                r.Position = clickPoints[k];
                r.Progress = (t - clickTimes[k]) / RippleDuration;
                if (r.Progress >= 0 && r.Progress < 1) list.Add(r);
            }
            return list;
        }

        /// <summary>Exact per-step solution of a critically damped spring that follows the input.</summary>
        public static Vec[] Spring(Vec[] input, double omega, double dt)
        {
            Vec[] output = new Vec[input.Length];
            if (input.Length == 0) return output;
            double x = input[0].X, y = input[0].Y, vx = 0, vy = 0, decay = Math.Exp(-omega * dt);
            for (int i = 0; i < input.Length; i++)
            {
                double ex = x - input[i].X, ey = y - input[i].Y;
                double ax = vx + omega * ex, ay = vy + omega * ey;
                x = input[i].X + (ex + ax * dt) * decay;
                y = input[i].Y + (ey + ay * dt) * decay;
                vx = (vx - omega * ax * dt) * decay;
                vy = (vy - omega * ay * dt) * decay;
                output[i] = new Vec(x, y);
            }
            return output;
        }

        static void StableSort<T>(List<T> list, Converter<T, double> key)
        {
            bool sorted = true;
            for (int i = 1; i < list.Count && sorted; i++) sorted = key(list[i - 1]) <= key(list[i]);
            if (sorted) return;
            T[] items = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.OrderBy(list, delegate(T item) { return key(item); }));
            list.Clear();
            list.AddRange(items);
        }
    }
}
