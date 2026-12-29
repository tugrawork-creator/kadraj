using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Capture;

namespace Kadraj.Interop
{
    /// <summary>The parts of the Windows sound interface (WASAPI) that Kadraj uses.</summary>
    static class CoreAudio
    {
        public const int Render = 0, Capture = 1;
        public const uint Loopback = 0x20000, EventCallback = 0x40000, AutoConvert = 0x80000000, GoodQuality = 0x08000000;
        public const uint FlagDiscontinuity = 1, FlagSilent = 2, FlagTimestampError = 4;
        public const int DeviceInvalidated = unchecked((int)0x88890004), ServiceNotRunning = unchecked((int)0x88890010),
            BufferEmpty = 0x08890001, AccessDenied = unchecked((int)0x80070005), NotFound = unchecked((int)0x80070490);

        public static IMMDeviceEnumerator Enumerator()
        {
            return (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("bcde0395-e52f-467c-8e3d-c4579291692e")));
        }

        /// <summary>48 kHz floating point: what everything in Kadraj works with. Windows converts for every device.</summary>
        public static WaveFormat Format(int channels)
        {
            WaveFormat f = new WaveFormat();
            f.Tag = 3;
            f.Channels = (ushort)channels;
            f.Rate = 48000;
            f.BitsPerSample = 32;
            f.BlockAlign = (ushort)(channels * 4);
            f.BytesPerSecond = (uint)(48000 * channels * 4);
            return f;
        }

        /// <summary>The same with more channels than two, in the order that the mask says.</summary>
        public static WaveFormat Format(int channels, uint mask)
        {
            WaveFormat f = Format(channels);
            f.Tag = 0xFFFE;
            f.ExtraSize = 22;
            f.ValidBits = 32;
            f.Mask = mask;
            f.Kind = new Guid("00000003-0000-0010-8000-00aa00389b71");
            return f;
        }

        public static string DefaultId()
        {
            IMMDeviceEnumerator all = Enumerator();
            try
            {
                return DefaultId(all, Render);
            }
            finally
            {
                MF.Free(all);
            }
        }

        /// <summary>The identification of the device that Windows uses by default; null = there is none.</summary>
        /// <param name="role">0: for everything, 2: for communication</param>
        public static string DefaultId(IMMDeviceEnumerator all, int flow, int role = 0)
        {
            IMMDevice device;
            if (all.GetDefaultAudioEndpoint(flow, role, out device) < 0) return null;
            try
            {
                string id;
                return device.GetId(out id) >= 0 ? id : null;
            }
            finally
            {
                MF.Free(device);
            }
        }

        /// <summary>The channels of the device itself.</summary>
        public static int Channels(IAudioClient client)
        {
            uint mask;
            return Channels(client, out mask);
        }

        /// <param name="mask">Where they stand, as Windows says it; 0 = not known</param>
        public static int Channels(IAudioClient client, out uint mask)
        {
            mask = 0;
            IntPtr format;
            if (client.GetMixFormat(out format) < 0) return 2;
            int channels = Marshal.ReadInt16(format, 2);
            if ((ushort)Marshal.ReadInt16(format, 0) == 0xFFFE && Marshal.ReadInt16(format, 16) >= 22) mask = (uint)Marshal.ReadInt32(format, 20);
            Marshal.FreeCoTaskMem(format);
            return channels;
        }

        /// <summary>Those of the device that Windows plays on by default. The sound of a program does not say itself how many it has.</summary>
        public static int DefaultChannels(IMMDeviceEnumerator all, out uint mask)
        {
            mask = 0;
            IMMDevice device = null;
            object client = null;
            try
            {
                if (all.GetDefaultAudioEndpoint(Render, 0, out device) < 0 || device.Activate(typeof(IAudioClient).GUID, 23, IntPtr.Zero, out client) < 0) return 2;
                return Channels((IAudioClient)client, out mask);
            }
            finally
            {
                MF.Free(client);
                MF.Free(device);
            }
        }

        public static string NameOf(IMMDevice device)
        {
            return TextOf(device, "a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        }

        static string TextOf(IMMDevice device, string set, uint id)
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(0, out store) < 0) return "";
            PropertyKey key = new PropertyKey();
            key.Set = new Guid(set);
            key.Id = id;
            PropVariant value;
            string name = "";
            if (store.GetValue(ref key, out value) >= 0)
            {
                if (value.Kind == 31 && value.Pointer != IntPtr.Zero) name = Marshal.PtrToStringUni(value.Pointer);
                value.Clear();
            }
            MF.Free(store);
            return name;
        }

        // ------------------------------------------------------------------ The sound of one program

        /// <summary>Windows says that it is done, on any thread.</summary>
        sealed class Activation : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public int Result = -1;
            public object Client;

            public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
            {
                int hr = operation.GetActivateResult(out Result, out Client);
                if (hr < 0) Result = hr;
                Done.Set();
                return 0;
            }
        }

        [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, IntPtr parameters,
            IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

        /// <summary>Opens what a process and those it has started play. MTA threads. Error of Windows below 0.</summary>
        public static int ActivateProgram(uint process, out object client)
        {
            const short blob = 65;
            const int processLoopback = 1, includeTree = 0, size = 12;
            client = null;
            // PROPVARIANT with a BLOB, and behind it the AUDIOCLIENT_ACTIVATION_PARAMS
            int head = 8 + 2 * IntPtr.Size;
            IntPtr memory = Marshal.AllocCoTaskMem(head + size);
            IActivateAudioInterfaceAsyncOperation operation = null;
            try
            {
                for (int i = 0; i < head + size; i++) Marshal.WriteByte(memory, i, 0);
                Marshal.WriteInt16(memory, 0, blob);
                Marshal.WriteInt32(memory, 8, size);
                Marshal.WriteIntPtr(memory, 8 + IntPtr.Size, IntPtr.Add(memory, head));
                Marshal.WriteInt32(memory, head, processLoopback);
                Marshal.WriteInt32(memory, head + 4, (int)process);
                Marshal.WriteInt32(memory, head + 8, includeTree);
                Activation done = new Activation();
                int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", typeof(IAudioClient).GUID, memory, done, out operation);
                if (hr < 0) return hr;
                if (!done.Done.WaitOne(5000))
                {
                    // Windows may still read it.
                    memory = IntPtr.Zero;
                    return unchecked((int)0x800705B4);
                }
                client = done.Client;
                return done.Result < 0 ? done.Result : client is IAudioClient ? 0 : -1;
            }
            finally
            {
                MF.Free(operation);
                if (memory != IntPtr.Zero) Marshal.FreeCoTaskMem(memory);
            }
        }

        /// <summary>The processes that have opened an output that is heard (OtherOutputs), whether or not they play now. MTA threads.</summary>
        public static List<uint> PlayingProcesses()
        {
            List<uint> result = new List<uint>(OtherOutputs.Look().Players);
            ForSessions((process, session) => { if (!result.Contains(process) && !OtherOutputs.IsVoice(process)) result.Add(process); });
            return result;
        }

        internal static void ForSessions(Action<uint, IAudioSessionControl2> action)
        {
            IMMDeviceEnumerator all = Enumerator();
            IMMDevice device = null;
            try
            {
                if (all.GetDefaultAudioEndpoint(Render, 0, out device) >= 0) ForSessions(device, (process, state, session) => action(process, session));
            }
            finally
            {
                MF.Free(device);
                MF.Free(all);
            }
        }

        /// <summary>Everything that Windows can play on right now, and who has opened it. MTA threads.</summary>
        /// <param name="first">The one that is used by default; null = there is none</param>
        /// <param name="forChats">The one for communication</param>
        public static List<OtherOutputs.Output> Outputs(out string first, out string forChats)
        {
            const uint active = 1;
            List<OtherOutputs.Output> result = new List<OtherOutputs.Output>();
            IMMDeviceEnumerator all = Enumerator();
            IMMDeviceCollection devices = null;
            try
            {
                first = DefaultId(all, Render);
                forChats = DefaultId(all, Render, 2);
                uint count;
                if (all.EnumAudioEndpoints(Render, active, out devices) < 0 || devices.GetCount(out count) < 0) return result;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device;
                    if (devices.Item(i, out device) < 0) continue;
                    try
                    {
                        OtherOutputs.Output o = new OtherOutputs.Output();
                        if (device.GetId(out o.Id) < 0) continue;
                        o.Name = TextOf(device, "a45c254e-df1c-4efd-8020-67d146a850e0", 2);
                        o.Bus = TextOf(device, "a45c254e-df1c-4efd-8020-67d146a850e0", 24);
                        o.Card = TextOf(device, "026e516e-b814-414b-83cd-856d6fef4822", 2);
                        ForSessions(device, delegate(uint process, int state, IAudioSessionControl2 session)
                        {
                            bool isPlaying;
                            o.Players.TryGetValue(process, out isPlaying);
                            o.Players[process] = isPlaying || state == 1;
                        });
                        result.Add(o);
                    }
                    finally
                    {
                        MF.Free(device);
                    }
                }
                return result;
            }
            finally
            {
                MF.Free(devices);
                MF.Free(all);
            }
        }

        static void ForSessions(IMMDevice device, Action<uint, int, IAudioSessionControl2> action)
        {
            object manager = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                if (device.Activate(typeof(IAudioSessionManager2).GUID, 23, IntPtr.Zero, out manager) < 0) return;
                int count;
                if (((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions) < 0 || sessions.GetCount(out count) < 0) return;
                for (int i = 0; i < count; i++)
                {
                    object session;
                    if (sessions.GetSession(i, out session) < 0) continue;
                    IAudioSessionControl2 s = session as IAudioSessionControl2;
                    int state;
                    uint process;
                    const int expired = 2;
                    // The sounds of Windows itself come from no program.
                    if (s != null && s.GetState(out state) >= 0 && state != expired && s.IsSystemSoundsSession() != 0 && s.GetProcessId(out process) >= 0 && process != 0)
                        action(process, state, s);
                    MF.Free(session);
                }
            }
            finally
            {
                MF.Free(sessions);
                MF.Free(manager);
            }
        }

        [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);

        [DllImport("avrt.dll", ExactSpelling = true)]
        static extern bool AvRevertMmThreadCharacteristics(IntPtr task);

        /// <summary>Lets the calling thread run before ordinary ones, so that no sound is lost.</summary>
        /// <returns>For LowerPriority. Windows does not take it back by itself when the thread ends.</returns>
        public static IntPtr RaisePriority()
        {
            uint index = 0;
            return AvSetMmThreadCharacteristics("Audio", ref index);
        }

        /// <summary>On the same thread, when it has nothing to do with sound any more.</summary>
        public static void LowerPriority(IntPtr raised)
        {
            if (raised != IntPtr.Zero) AvRevertMmThreadCharacteristics(raised);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
        /// <summary>Only with an ExtraSize</summary>
        public ushort ValidBits;
        public uint Mask;
        public Guid Kind;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Set;
        public uint Id;
    }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, [MarshalAs(UnmanagedType.Interface)] out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, [MarshalAs(UnmanagedType.Interface)] out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Interface)] out IMMDevice device);
    }

    [ComImport, Guid("0bd7a1be-7a1a-44db-8397-cc5392387b5e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, [MarshalAs(UnmanagedType.Interface)] out IMMDevice device);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPStruct)] Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int OpenPropertyStore(uint access, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void _VtblGap1_2();
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long bufferDuration, long period, ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        void _VtblGap1_1();
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long usual, out long least);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService([MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject
    {
    }

    [ComImport, Guid("41d949ab-9862-444a-80f6-c261334da5eb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("72a22d78-cde4-431d-b8cc-843a71199b6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object value);
    }

    [ComImport, Guid("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void _VtblGap1_2();
        [PreserveSig] int GetSessionEnumerator([MarshalAs(UnmanagedType.Interface)] out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("e2f5bb11-0570-40ca-acdd-3aa01277dee8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void _VtblGap1_10();
        [PreserveSig] int GetProcessId(out uint process);
        /// <summary>0: yes, 1: no</summary>
        [PreserveSig] int IsSystemSoundsSession();
        /// <summary>1: Windows does not make it quieter while somebody is on the phone.</summary>
        [PreserveSig] int SetDuckingPreference(int optOut);
    }

    [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long devicePosition, out long time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("f294acfc-3146-4483-a7bf-addca7c260e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    /// <summary>What the user has set for a device in the sound settings of Windows.</summary>
    [ComImport, Guid("5cdf2c82-841e-4546-9722-0cf74078229a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void _VtblGap1_6();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        void _VtblGap2_5();
        [PreserveSig] int GetMute(out int isMuted);
    }

    [ComImport, Guid("cd63314f-3fba-4a1b-812c-ef96358728e7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClock
    {
        [PreserveSig] int GetFrequency(out long frequency);
        [PreserveSig] int GetPosition(out long position, out long time);
    }
}
