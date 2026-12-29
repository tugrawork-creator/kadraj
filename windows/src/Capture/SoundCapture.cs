using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;

namespace Kadraj.Capture
{
    /// <summary>A microphone or camera of this computer.</summary>
    sealed class CaptureDevice
    {
        /// <summary>The same after every restart.</summary>
        public string Id = "";
        public string Name = "";
    }

    /// <summary>
    /// Listens to a microphone, or to everything that the computer plays. Delivers 48 kHz floating point samples on a
    /// thread of its own.
    /// </summary>
    sealed class SoundCapture : IDisposable
    {
        /// <param name="time">When the first sample sounded (<see cref="RecordingClock.Now"/>)</param>
        /// <param name="jumped">Something is missing before it</param>
        public delegate void Receiver(float[] samples, int frames, long time, bool jumped);

        /// <summary>For tests: what the computer plays, as if it were a microphone.</summary>
        public const string LoopbackId = "loopback";

        readonly string id;
        /// <summary>The process whose sound this is, together with those it has started; 0: a device</summary>
        readonly uint program;
        /// <summary>What is played on this device, not what it hears</summary>
        readonly bool isOutput;
        readonly Receiver receiver;
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false), opened = new ManualResetEvent(false);
        readonly AutoResetEvent filled = new AutoResetEvent(false);
        float[] samples = new float[4800], all = new float[0];
        /// <summary>null: Windows makes as many channels as are wanted.</summary>
        Surround surround;
        /// <summary>The driver has refused to give all of its channels.</summary>
        bool wantsTwo;
        int failure;
        long lastArrival;
        float peak;

        public int Channels { get; private set; }

        SoundCapture(string id, int channels, Receiver receiver, uint program = 0, bool isOutput = false)
        {
            this.id = id;
            this.program = program;
            this.isOutput = isOutput;
            this.receiver = receiver;
            Channels = channels;
            lastArrival = RecordingClock.Now;
            thread = new Thread(Run);
            thread.Name = id == null || isOutput ? "System sound" : "Microphone";
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>What the computer plays. Follows when the user changes the output.</summary>
        public static SoundCapture Computer(Receiver receiver)
        {
            return new SoundCapture(null, 2, receiver);
        }

        /// <summary>
        /// What one program plays, on whatever device, together with those it has started. Silence while it is silent. Windows can
        /// do that from version 2004 on; before, and when the process may not be listened to, there is a Failure.
        /// </summary>
        public static SoundCapture OfProgram(uint process, Receiver receiver)
        {
            return new SoundCapture("program", 2, receiver, process);
        }

        /// <summary>What is played on one device, whether or not Windows uses it by default. Nothing comes while nobody plays there.</summary>
        public static SoundCapture Output(string id, Receiver receiver)
        {
            return new SoundCapture(id, 2, receiver, 0, true);
        }

        /// <param name="channels">See <see cref="ChannelsOf"/></param>
        public static SoundCapture Microphone(string id, int channels, Receiver receiver)
        {
            return new SoundCapture(id, channels, receiver);
        }

        volatile string listening;
        /// <summary>What it listens to right now (Windows' identification); null: nothing yet, or a program.</summary>
        public string Device { get { return listening; } }

        /// <summary>Error of the sound interface: 0 = none. A microphone with an error is gone for good.</summary>
        public int Failure { get { return failure; } }

        /// <summary>Waits until the device runs. False if it does not.</summary>
        public bool WaitUntilOpen(int milliseconds)
        {
            return opened.WaitOne(milliseconds) && failure == 0;
        }

        /// <summary>How long nothing has arrived (100 ns units).</summary>
        public long Quiet { get { return RecordingClock.Now - Interlocked.Read(ref lastArrival); } }

        /// <summary>The loudest sample since the last call, 0 ... 1.</summary>
        public float TakePeak()
        {
            return Interlocked.Exchange(ref peak, 0);
        }

        /// <summary>The default microphone first, then by name. MTA threads.</summary>
        public static List<CaptureDevice> Microphones()
        {
            List<CaptureDevice> result = new List<CaptureDevice>();
            IMMDeviceEnumerator all = CoreAudio.Enumerator();
            IMMDeviceCollection devices;
            const uint active = 1;
            string first = CoreAudio.DefaultId(all, CoreAudio.Capture);
            if (all.EnumAudioEndpoints(CoreAudio.Capture, active, out devices) >= 0)
            {
                uint count;
                devices.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device;
                    string id;
                    if (devices.Item(i, out device) < 0) continue;
                    if (device.GetId(out id) >= 0) result.Add(new CaptureDevice { Id = id, Name = CoreAudio.NameOf(device) });
                    MF.Free(device);
                }
                MF.Free(devices);
            }
            MF.Free(all);
            result.Sort(delegate(CaptureDevice a, CaptureDevice b)
            {
                if ((a.Id == first) != (b.Id == first)) return a.Id == first ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        /// <summary>1 for microphones with one channel, 2 for all others. MTA threads.</summary>
        public static int ChannelsOf(string id)
        {
            if (id == LoopbackId || PretendDevice.FileOf(id) != null) return 2;
            IMMDeviceEnumerator all = CoreAudio.Enumerator();
            IMMDevice device = null;
            object client = null;
            try
            {
                if (all.GetDevice(id, out device) < 0) return 1;
                if (device.Activate(typeof(IAudioClient).GUID, 23, IntPtr.Zero, out client) < 0) return 1;
                return CoreAudio.Channels((IAudioClient)client) == 1 ? 1 : 2;
            }
            finally
            {
                MF.Free(client);
                MF.Free(device);
                MF.Free(all);
            }
        }

        // ------------------------------------------------------------------ The thread

        void Run()
        {
            IntPtr raised = CoreAudio.RaisePriority();
            try
            {
                Work();
            }
            finally
            {
                CoreAudio.LowerPriority(raised);
            }
        }

        void Work()
        {
            while (true)
            {
                int result;
                try
                {
                    string voice = PretendDevice.FileOf(id);
                    result = voice != null ? Play(voice) : Listen();
                }
                catch (Exception e)
                {
                    result = e.HResult;
                }
                if (stop.WaitOne(0)) return;
                if (id != null)
                {
                    failure = result != 0 ? result : CoreAudio.DeviceInvalidated;
                    opened.Set();
                    return;
                }
                // Nothing to play on, or another output from now on.
                opened.Set();
                if (stop.WaitOne(result == 0 ? 0 : 500)) return;
            }
        }

        /// <summary>For the automatic tests: every microphone is switched off in Windows.</summary>
        internal static bool AllMuted;
        volatile bool isMuted;

        /// <summary>The user has switched this microphone off in the settings of Windows, or turned it down all the way: it runs, and only silence comes.</summary>
        public bool IsMuted { get { return isMuted || AllMuted; } }

        static bool Ask(IAudioEndpointVolume volume)
        {
            int mute;
            float level;
            return volume.GetMute(out mute) >= 0 && mute != 0 || volume.GetMasterVolumeLevelScalar(out level) >= 0 && level <= 0;
        }

        /// <summary>Until it is stopped, the device disappears or another one takes its place.</summary>
        int Listen()
        {
            IMMDeviceEnumerator all = CoreAudio.Enumerator();
            IMMDevice device = null;
            object client = null, capture = null, volume = null;
            try
            {
                bool usual = id == null || id == LoopbackId, computer = usual || isOutput || program != 0;
                int hr;
                string current = null;
                if (program != 0) hr = CoreAudio.ActivateProgram(program, out client);
                else
                {
                    hr = usual ? all.GetDefaultAudioEndpoint(CoreAudio.Render, 0, out device) : all.GetDevice(id, out device);
                    if (hr < 0) return hr;
                    device.GetId(out current);
                    hr = device.Activate(typeof(IAudioClient).GUID, 23, IntPtr.Zero, out client);
                }
                if (hr < 0) return hr;
                IAudioClient c = (IAudioClient)client;
                uint mask;
                int channels = program != 0 ? CoreAudio.DefaultChannels(all, out mask) : CoreAudio.Channels(c, out mask);
                surround = computer && !wantsTwo ? Surround.Of(channels, mask) : null;
                WaveFormat format = surround != null ? CoreAudio.Format(surround.Channels, surround.Mask) : CoreAudio.Format(Channels);
                uint flags = CoreAudio.EventCallback | CoreAudio.AutoConvert | CoreAudio.GoodQuality | (computer ? CoreAudio.Loopback : 0);
                // Read every few milliseconds. But when this computer has no time for that, so much of it waits without getting lost.
                hr = c.Initialize(0, flags, RecordingClock.Second, 0, ref format, IntPtr.Zero);
                if (hr < 0 && surround != null)
                {
                    // Quieter is better than nothing.
                    wantsTwo = true;
                    return Listen();
                }
                if (hr < 0) return hr;
                hr = c.SetEventHandle(filled.SafeWaitHandle.DangerousGetHandle());
                if (hr >= 0) hr = c.GetService(typeof(IAudioCaptureClient).GUID, out capture);
                if (hr >= 0) hr = c.Start();
                if (hr < 0) return hr;
                if (!computer && device.Activate(typeof(IAudioEndpointVolume).GUID, 23, IntPtr.Zero, out volume) >= 0) isMuted = Ask((IAudioEndpointVolume)volume);
                listening = current;
                opened.Set();
                try
                {
                    WaitHandle[] signals = { stop, filled };
                    long lastCheck = RecordingClock.Now;
                    while (WaitHandle.WaitAny(signals, 100) != 0)
                    {
                        hr = ReadAll((IAudioCaptureClient)capture);
                        if (hr < 0) return hr;
                        if (RecordingClock.Now - lastCheck < RecordingClock.Second) continue;
                        lastCheck = RecordingClock.Now;
                        if (volume != null) isMuted = Ask((IAudioEndpointVolume)volume);
                        if (id != null) continue;
                        if (CoreAudio.DefaultId(all, CoreAudio.Render) != current) return 0;
                    }
                }
                finally
                {
                    listening = null;
                    c.Stop();
                }
                return 0;
            }
            finally
            {
                MF.Free(capture);
                MF.Free(volume);
                MF.Free(client);
                MF.Free(device);
                MF.Free(all);
            }
        }

        int ReadAll(IAudioCaptureClient capture)
        {
            while (true)
            {
                IntPtr data;
                uint frames, flags;
                long position, time;
                int hr = capture.GetBuffer(out data, out frames, out flags, out position, out time);
                if (hr < 0) return hr;
                if (hr == CoreAudio.BufferEmpty || frames == 0) return 0;
                int count = (int)frames * Channels;
                if (samples.Length < count) samples = new float[count];
                if (surround != null && all.Length < frames * surround.Channels) all = new float[frames * surround.Channels];
                float loudest = 0;
                if ((flags & CoreAudio.FlagSilent) != 0) Array.Clear(samples, 0, count);
                else
                {
                    if (surround == null) Marshal.Copy(data, samples, 0, count);
                    else
                    {
                        Marshal.Copy(data, all, 0, (int)frames * surround.Channels);
                        surround.Fold(all, (int)frames, samples);
                    }
                    for (int i = 0; i < count; i++) loudest = Math.Max(loudest, Math.Abs(samples[i]));
                }
                capture.ReleaseBuffer(frames);
                long now = RecordingClock.Now;
                // Some drivers do not know the time.
                if ((flags & CoreAudio.FlagTimestampError) != 0 || time <= 0 || Math.Abs(now - time) > 2 * RecordingClock.Second)
                    time = now - (long)frames * RecordingClock.Second / 48000;
                Interlocked.Exchange(ref lastArrival, now);
                if (loudest > peak) peak = loudest;
                receiver(samples, (int)frames, time, (flags & CoreAudio.FlagDiscontinuity) != 0);
            }
        }

        int Play(string file)
        {
            const int frames = 480;
            using (Media.AudioReader reader = Media.AudioReader.Open(file))
            {
                if (reader == null) return CoreAudio.DeviceInvalidated;
                opened.Set();
                long began = RecordingClock.Now;
                for (long at = 0; ; at += frames)
                {
                    long time = began + at * RecordingClock.Second / 48000, early = time + frames * RecordingClock.Second / 48000 - RecordingClock.Now;
                    if (stop.WaitOne((int)Math.Max(0, early / 10000))) return 0;
                    reader.Read(at, samples, 0, frames);
                    for (int i = 0; i < frames * 2; i++) if (Math.Abs(samples[i]) > peak) peak = Math.Abs(samples[i]);
                    Interlocked.Exchange(ref lastArrival, RecordingClock.Now);
                    receiver(samples, frames, time, false);
                }
            }
        }

        public void Dispose()
        {
            stop.Set();
            if (Thread.CurrentThread != thread) thread.Join(2000);
        }
    }
}
