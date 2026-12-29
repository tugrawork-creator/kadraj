using System;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.Media
{
    /// <summary>
    /// Plays sound (48 kHz, two channels) from the moment it is created, and knows which sample is heard right now.
    /// </summary>
    sealed class SoundOutput : IDisposable
    {
        const int Rate = 48000;

        readonly Action<float[], int> fill;
        readonly string id;
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false), opened = new ManualResetEvent(false);
        readonly object sync = new object();
        IAudioClock clock;
        long frequency, written;
        double heard;
        int failure;

        /// <param name="fill">Writes the next samples into the array (number of frames); on a thread of its own</param>
        /// <param name="id">The device to play on; null: the one that Windows uses by default</param>
        public SoundOutput(Action<float[], int> fill, string id = null)
        {
            this.fill = fill;
            this.id = id;
            thread = new Thread(Run);
            thread.Name = "Sound output";
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Error of the sound interface: 0 = none. Nothing is played (any more) if there is one.</summary>
        public int Failure { get { return failure; } }

        /// <summary>Waits until something is heard. False if there is no device.</summary>
        public bool WaitUntilOpen(int milliseconds)
        {
            return opened.WaitOne(milliseconds) && failure == 0;
        }

        /// <summary>Seconds of sound that have been heard so far. Never goes back. MTA threads.</summary>
        public double Heard
        {
            get
            {
                lock (sync)
                {
                    long position, time;
                    if (clock == null || clock.GetPosition(out position, out time) < 0 || position == 0) return heard;
                    double now = position / (double)frequency + Math.Max(0, RecordingClock.Now - time) / 1e7;
                    return heard = Math.Max(heard, Math.Min(now, written / (double)Rate));
                }
            }
        }

        void Run()
        {
            IntPtr raised = CoreAudio.RaisePriority();
            try
            {
                failure = Play();
            }
            catch (Exception e)
            {
                failure = e.HResult;
            }
            CoreAudio.LowerPriority(raised);
            opened.Set();
        }

        int Play()
        {
            IMMDeviceEnumerator all = CoreAudio.Enumerator();
            IMMDevice device = null;
            object client = null, output = null, time = null;
            AutoResetEvent wanted = new AutoResetEvent(false);
            try
            {
                int hr = id != null ? all.GetDevice(id, out device) : all.GetDefaultAudioEndpoint(CoreAudio.Render, 0, out device);
                if (hr >= 0) hr = device.Activate(typeof(IAudioClient).GUID, 23, IntPtr.Zero, out client);
                if (hr < 0) return hr;
                IAudioClient c = (IAudioClient)client;
                WaveFormat format = CoreAudio.Format(2);
                hr = c.Initialize(0, CoreAudio.EventCallback | CoreAudio.AutoConvert | CoreAudio.GoodQuality, 600000, 0, ref format, IntPtr.Zero);
                if (hr >= 0) hr = c.SetEventHandle(wanted.SafeWaitHandle.DangerousGetHandle());
                if (hr >= 0) hr = c.GetService(typeof(IAudioRenderClient).GUID, out output);
                if (hr >= 0) hr = c.GetService(typeof(IAudioClock).GUID, out time);
                if (hr < 0) return hr;
                uint size;
                c.GetBufferSize(out size);
                float[] samples = new float[size * 2];
                hr = Fill(c, (IAudioRenderClient)output, size, samples);
                if (hr >= 0) hr = c.Start();
                if (hr < 0) return hr;
                lock (sync)
                {
                    clock = (IAudioClock)time;
                    clock.GetFrequency(out frequency);
                }
                opened.Set();
                WaitHandle[] signals = { stop, wanted };
                while (true)
                {
                    int signal = WaitHandle.WaitAny(signals, 1000);
                    if (signal == 0) break;
                    hr = signal == 1 ? Fill(c, (IAudioRenderClient)output, size, samples) : CoreAudio.DeviceInvalidated;
                    if (hr < 0) return hr;
                }
                c.Stop();
                return 0;
            }
            finally
            {
                lock (sync) clock = null;
                MF.Free(time);
                MF.Free(output);
                MF.Free(client);
                MF.Free(device);
                MF.Free(all);
                wanted.Dispose();
            }
        }

        int Fill(IAudioClient client, IAudioRenderClient output, uint size, float[] samples)
        {
            uint waiting;
            int hr = client.GetCurrentPadding(out waiting);
            int frames = (int)(size - waiting);
            if (hr < 0 || frames <= 0) return hr;
            IntPtr data;
            hr = output.GetBuffer((uint)frames, out data);
            if (hr < 0) return hr;
            fill(samples, frames);
            Marshal.Copy(samples, 0, data, frames * 2);
            lock (sync) written += frames;
            return output.ReleaseBuffer((uint)frames, 0);
        }

        public void Dispose()
        {
            stop.Set();
            if (Thread.CurrentThread != thread) thread.Join(2000);
        }
    }
}
