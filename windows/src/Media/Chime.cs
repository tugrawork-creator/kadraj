using System;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Design;

namespace Kadraj.Media
{
    /// <summary>
    /// Tells the ears of somebody who plays in full screen what the sign in the corner tells the eyes: one short knock, or
    /// two when something is wrong. Quiet enough not to be in the way.
    /// </summary>
    static class Chime
    {
        const int Rate = 48000;
        /// <summary>For the automatic tests: gets to know it, and nothing is heard.</summary>
        internal static Action<bool> Instead;
        static int busy;

        public static void Good() { Play(true); }
        public static void Bad() { Play(false); }

        static void Play(bool isGood)
        {
            Action<bool> instead = Instead;
            if (instead != null) instead(isGood);
            if (instead != null || KadrajWindow.IsTest) return;
            // Two at once would only be noise.
            if (Interlocked.Exchange(ref busy, 1) != 0) return;
            float[] sound = Samples(isGood);
            Thread thread = new Thread(delegate()
            {
                try
                {
                    int at = 0;
                    using (SoundOutput output = new SoundOutput(delegate(float[] to, int frames)
                    {
                        for (int i = 0; i < frames * 2; i++) to[i] = at < sound.Length ? sound[at++] : 0;
                    }))
                        if (output.WaitUntilOpen(2000)) Thread.Sleep(sound.Length / 2 * 1000 / Rate + 150);
                }
                catch (Exception e)
                {
                    App.CrashLog.Write(e);
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }
            });
            thread.IsBackground = true;
            thread.Name = "Chime";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Left and right in turns.</summary>
        internal static float[] Samples(bool isGood)
        {
            double[] pitches = isGood ? new double[] { 1320 } : new double[] { 440, 330 };
            const double each = 0.17;
            float[] samples = new float[(int)(each * pitches.Length * Rate) * 2];
            for (int n = 0; n < pitches.Length; n++)
                for (int i = 0; i < (int)(each * Rate); i++)
                {
                    double t = i / (double)Rate, swell = Math.Min(1, t / 0.004), end = Math.Min(1, (each - t) / 0.02);
                    double s = 0.16 * swell * end * Math.Exp(-t * 26) * (Math.Sin(2 * Math.PI * pitches[n] * t) + 0.3 * Math.Sin(4 * Math.PI * pitches[n] * t));
                    int at = (n * (int)(each * Rate) + i) * 2;
                    samples[at] = samples[at + 1] = (float)s;
                }
            return samples;
        }
    }
}
