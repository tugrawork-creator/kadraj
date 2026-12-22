using System;
using System.Runtime.InteropServices;

namespace Kadraj.Interop
{
    /// <summary>The parts of Media Foundation that Kadraj uses. MTA threads only, see <see cref="D3D"/>.</summary>
    static class MF
    {
        public const int EndOfStreamFlag = 2, TypeChangedFlag = 0x20, NativeTypeChangedFlag = 0x10, ErrorFlag = 1, StreamTickFlag = 0x100;
        public const uint FirstVideoStream = 0xFFFFFFFC, FirstAudioStream = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE, MediaSource = 0xFFFFFFFF;
        public const int AllocatorEmpty = unchecked((int)0xC00D4A3E);
        public const int InvalidStreamNumber = unchecked((int)0xC00D36B3);
        public const int InvalidMediaType = unchecked((int)0xC00D36B4);
        public const int TopologyCodecNotFound = unchecked((int)0xC00D5212);
        /// <summary>Media Foundation times: 100 ns units.</summary>
        public const double Second = 10000000;

        // Attributes of media types
        public static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid AllSamplesIndependent = new Guid("c9173739-5e56-461c-b713-46fb995cb95f");
        public static readonly Guid AvgBitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        public static readonly Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        public static readonly Guid FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        public static readonly Guid PixelAspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        public static readonly Guid Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        public static readonly Guid DefaultStride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        public static readonly Guid YuvMatrix = new Guid("3e23d450-2c75-4d25-a00e-b91670d12327");
        public static readonly Guid Primaries = new Guid("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
        public static readonly Guid Transfer = new Guid("5fb0fce9-be5c-4935-a811-ec838f8eed93");
        public const uint TransferPq = 15, TransferHlg = 16;
        public static readonly Guid NominalRange = new Guid("c21b8ee5-b956-4071-8daf-325edf5cab11");
        public static readonly Guid ChromaSiting = new Guid("65df2370-c773-4c33-aa64-843e068efb0c");
        public static readonly Guid Profile = new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036");
        public static readonly Guid Level = new Guid("96f66574-11c5-4015-8666-bff516436da7");
        public static readonly Guid MaxKeyframeSpacing = new Guid("c16eb52b-73a1-476f-8d62-839d6a020652");
        public static readonly Guid MinimumAperture = new Guid("d7388766-18fe-48c6-a177-ee894867c8c4");
        public static readonly Guid Rotation = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1");
        public static readonly Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        public static readonly Guid ChannelMask = new Guid("55fb5765-644a-4caf-8479-938983bb1588");
        public static readonly Guid SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        public static readonly Guid BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static readonly Guid BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        public static readonly Guid BytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");

        public static readonly Guid Video = new Guid("73646976-0000-0010-8000-00aa00389b71");
        public static readonly Guid Audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
        public static readonly Guid Nv12 = FourCC("NV12");
        public static readonly Guid P010 = FourCC("P010");
        public static readonly Guid Yuy2 = FourCC("YUY2");
        public static readonly Guid Mjpg = FourCC("MJPG");
        public static readonly Guid H264 = FourCC("H264");
        public static readonly Guid Hevc = FourCC("HEVC");
        public static readonly Guid Argb32 = new Guid(21, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Rgb32 = new Guid(22, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Pcm = new Guid(1, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Float = new Guid(3, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Aac = new Guid(0x1610, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Flac = new Guid(0xF1AC, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);

        // Attributes of readers and writers
        public static readonly Guid HardwareTransforms = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
        public static readonly Guid D3DManager = new Guid("ec822da2-e1e9-4b29-a0d8-563c719f5269");
        public static readonly Guid VideoProcessing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        public static readonly Guid AdvancedVideoProcessing = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3");
        public static readonly Guid DisableThrottling = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
        public static readonly Guid ContainerType = new Guid("150ff23f-4abc-478b-ac4f-e1916fba1cca");
        public static readonly Guid ContainerMpeg4 = new Guid("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
        public static readonly Guid ContainerFragmentedMpeg4 = new Guid("9ba876f1-419f-4b77-a1e0-35959d9d4004");
        public static readonly Guid MoovBeforeMdat = new Guid("f672e3ac-e1e6-4f10-b5ec-5f3b30828816");
        public static readonly Guid LowLatency = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");
        public static readonly Guid Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        public static readonly Guid AllocatorBindFlags = new Guid("eacf97ad-065c-4408-bee3-fdcbfd128be2");
        public static readonly Guid AllocatorUsage = new Guid("e85fe442-2ca3-486e-a9c7-109dda609880");
        public static readonly Guid CleanPoint = new Guid("9cdf01d8-a0f0-43ba-b077-eaa06cbd728c");
        public static readonly Guid ContentType = new Guid("fc358289-3cb6-460c-a424-b6681260375a");
        public static readonly Guid DeviceTimestamp = new Guid("8f3e35e7-2dcd-4887-8622-2a58baa652b0");

        // Encoder settings (ICodecAPI), given to the sink writer as attributes
        public static readonly Guid RateControl = new Guid("1c0608e9-370c-4710-8a58-cb6181c42423");
        public static readonly Guid Quality = new Guid("fcbf57a3-7ea5-4b0c-9644-69b40c39c391");
        public static readonly Guid MeanBitrate = new Guid("f7222374-2144-4815-b550-a37f8e12ee52");
        public static readonly Guid MaxBitrate = new Guid("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
        public static readonly Guid GopSize = new Guid("95f31b26-95a4-41aa-9303-246a7fc6eef1");
        public static readonly Guid BFrames = new Guid("8d390aac-dc5c-4200-b57f-814d04babab2");
        public static readonly Guid QualityVsSpeed = new Guid("98332df8-03cd-476b-89fa-3f9e442dec9f");
        public static readonly Guid RealTime = new Guid("143a0ff6-a131-43da-b81e-98fbb8ec378e");

        // Encoders themselves (IMFTransform)
        public static readonly Guid ForceKeyframe = new Guid("398c1b98-8353-475a-9ef2-8f265d260345");
        public static readonly Guid TransformAsync = new Guid("f81a699a-649a-497d-8c73-29f8fed6ad7a");
        public static readonly Guid TransformAsyncUnlock = new Guid("e5666d6b-3422-4eb6-a421-da7db1f8e207");
        public static readonly Guid SequenceHeader = new Guid("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");
        public static readonly Guid DecodeTimestamp = new Guid("73a954d4-09e2-4861-befc-94bd97c08e6e");
        public static readonly Guid AdapterLuid = new Guid("1d39518c-e220-4da8-a07f-ba172552d6b1");
        public static readonly Guid UserData = new Guid("b6bc765f-4c3b-40a4-bd51-2535b66fe09d");
        public static readonly Guid AacPayloadType = new Guid("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
        public static readonly Guid AacEncoder = new Guid("93af0c51-2275-45d2-a35b-f2ba21caed00");
        public const uint MessageFlush = 0, MessageDrain = 1, MessageSetD3DManager = 2, MessageBeginStreaming = 0x10000000,
            MessageEndStreaming = 0x10000001, MessageStartOfStream = 0x10000003;
        public const uint EventError = 1, EventNeedInput = 601, EventHaveOutput = 602, EventDrainComplete = 603;
        public const int NeedMoreInput = unchecked((int)0xC00D6D72), NotAccepting = unchecked((int)0xC00D36B5),
            StreamChange = unchecked((int)0xC00D6D61);

        // Encoder search
        public static readonly Guid CategoryVideoEncoder = new Guid("f79eac7d-e545-4387-bdee-d647d7bde42a");
        public static readonly Guid FriendlyName = new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3");

        // Cameras
        public static readonly Guid DeviceSourceType = new Guid("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
        public static readonly Guid VideoCapture = new Guid("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
        public static readonly Guid DeviceName = new Guid("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
        public static readonly Guid DeviceLink = new Guid("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");
        public static readonly Guid AsyncCallback = new Guid("1e3dbeac-bb43-4c35-b507-cd644464c965");
        public const int DeviceInvalidated = unchecked((int)0xC00D3EA2), AccessDenied = unchecked((int)0x80070005);

        public static Guid FourCC(string code)
        {
            int value = code[0] | code[1] << 8 | code[2] << 16 | code[3] << 24;
            return new Guid(value, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        }

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void MFStartup(uint version, uint flags);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void MFCreateAttributes([MarshalAs(UnmanagedType.Interface)] out IMFAttributes attributes, uint size);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void MFCreateMediaType([MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        public static extern void MFCreateSample([MarshalAs(UnmanagedType.Interface)] out IMFSample sample);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        public static extern void MFCreateMemoryBuffer(uint length, [MarshalAs(UnmanagedType.Interface)] out IMFMediaBuffer buffer);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        public static extern void MFCreateDXGIDeviceManager(out uint token, [MarshalAs(UnmanagedType.Interface)] out IMFDXGIDeviceManager manager);

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        public static extern void MFCreateVideoSampleAllocatorEx([MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IMFVideoSampleAllocatorEx allocator);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        public static extern int MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr stream,
            IMFAttributes attributes, [MarshalAs(UnmanagedType.Interface)] out IMFSinkWriter writer);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        public static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url,
            IMFAttributes attributes, [MarshalAs(UnmanagedType.Interface)] out IMFSourceReader reader);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        public static extern int MFCreateSourceReaderFromByteStream([MarshalAs(UnmanagedType.Interface)] IMFByteStream bytes,
            IMFAttributes attributes, [MarshalAs(UnmanagedType.Interface)] out IMFSourceReader reader);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFCreateMFByteStreamOnStream([MarshalAs(UnmanagedType.Interface)] IByteSource stream,
            [MarshalAs(UnmanagedType.IUnknown)] out object bytes);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        public static extern int MFCreateSourceReaderFromMediaSource([MarshalAs(UnmanagedType.Interface)] IMFMediaSource source,
            IMFAttributes attributes, [MarshalAs(UnmanagedType.Interface)] out IMFSourceReader reader);

        [DllImport("mf.dll", ExactSpelling = true)]
        public static extern int MFEnumDeviceSources(IMFAttributes attributes, out IntPtr activates, out uint count);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFCreateSourceResolver([MarshalAs(UnmanagedType.Interface)] out IMFSourceResolver resolver);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFTEnumEx([MarshalAs(UnmanagedType.Struct)] Guid category, uint flags, IntPtr input,
            ref RegisterTypeInfo output, out IntPtr activates, out uint count);

        /// <summary>Like MFTEnumEx, for the encoders of one graphics card.</summary>
        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFTEnum2([MarshalAs(UnmanagedType.Struct)] Guid category, uint flags, IntPtr input,
            ref RegisterTypeInfo output, IMFAttributes attributes, out IntPtr activates, out uint count);

        static readonly object startLock = new object();
        static bool started;

        /// <summary>Starts Media Foundation once; it stays up until the process ends.</summary>
        public static void Start()
        {
            lock (startLock)
            {
                if (started) return;
                MFStartup(0x00020070, 0);
                started = true;
            }
        }

        public static IMFAttributes Attributes()
        {
            IMFAttributes a;
            MFCreateAttributes(out a, 8);
            return a;
        }

        public static IMFMediaType MediaType(Guid major, Guid subtype)
        {
            IMFMediaType t;
            MFCreateMediaType(out t);
            t.SetGUID(MajorType, major);
            t.SetGUID(Subtype, subtype);
            return t;
        }

        public static ulong Pack(int high, int low)
        {
            return (ulong)(uint)high << 32 | (uint)low;
        }

        /// <summary>
        /// Always a COMException. Left to itself, .NET makes an ArgumentException of one code, an UnauthorizedAccessException
        /// of the next, and nobody who waits for trouble with a device would think of all of them.
        /// </summary>
        public static void Check(int hr)
        {
            if (hr >= 0) return;
            Exception e = Marshal.GetExceptionForHR(hr);
            throw e as COMException ?? new COMException(e.Message, hr);
        }

        /// <summary>Whether it is Media Foundation itself that complains: about the file or its format, not about memory or the graphics card.</summary>
        public static bool IsAboutMedia(COMException e)
        {
            return (uint)e.ErrorCode >> 16 == 0xC00D;
        }

        /// <summary>Lets go of a COM object right away (null is fine).</summary>
        public static void Free(object o)
        {
            if (o != null) Marshal.ReleaseComObject(o);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RegisterTypeInfo
    {
        public Guid Major, Subtype;
    }

    /// <summary>PROPVARIANT / VARIANT for the few simple kinds that are needed here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort Kind;
        [FieldOffset(8)] public long Long;
        [FieldOffset(8)] public uint UInt;
        [FieldOffset(8)] public double Double;
        [FieldOffset(8)] public IntPtr Pointer;

        public static PropVariant FromUInt(uint value)
        {
            PropVariant v = new PropVariant();
            v.Kind = 19;
            v.UInt = value;
            return v;
        }

        public static PropVariant FromBool(bool value)
        {
            PropVariant v = new PropVariant();
            v.Kind = 11;
            v.UInt = value ? 0xFFFFu : 0;
            return v;
        }

        public static PropVariant FromLong(long value)
        {
            PropVariant v = new PropVariant();
            v.Kind = 20;
            v.Long = value;
            return v;
        }

        [DllImport("ole32.dll", ExactSpelling = true)]
        static extern int PropVariantClear(ref PropVariant value);

        public void Clear()
        {
            PropVariantClear(ref this);
        }
    }

    /// <summary>Only handed on</summary>
    [ComImport, Guid("ad4c1b00-4bf7-422f-9175-756693d9130d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFByteStream { }

    /// <summary>IStream, as it is seen by whoever implements it. That of .NET takes an array for everything that is read.</summary>
    [ComImport, Guid("0000000c-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IByteSource
    {
        [PreserveSig] int Read(IntPtr to, int count, IntPtr read);
        [PreserveSig] int Write(IntPtr from, int count, IntPtr written);
        [PreserveSig] int Seek(long move, int origin, IntPtr to);
        [PreserveSig] int SetSize(long size);
        [PreserveSig] int CopyTo(IntPtr stream, long count, IntPtr read, IntPtr written);
        [PreserveSig] int Commit(int flags);
        [PreserveSig] int Revert();
        [PreserveSig] int LockRegion(long at, long count, int kind);
        [PreserveSig] int UnlockRegion(long at, long count, int kind);
        [PreserveSig] int Stat(out System.Runtime.InteropServices.ComTypes.STATSTG about, int flags);
        [PreserveSig] int Clone(out IntPtr stream);
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        void _VtblGap1_4();
        [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
        void _VtblGap2_1();
        [PreserveSig] int GetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, out Guid value);
        void _VtblGap3_2();
        [PreserveSig] int GetAllocatedString([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPWStr)] out string value, out uint length);
        void _VtblGap4_7();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
        void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, ulong value);
        void _VtblGap5_1();
        void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid value);
        void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        void SetBlob([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPArray)] byte[] data, uint size);
        void SetUnknown([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        void _VtblGap7_4();
        void CopyAllItems(IMFAttributes destination);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void _VtblGap1_4();
        [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
        void _VtblGap2_1();
        [PreserveSig] int GetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, out Guid value);
        void _VtblGap3_3();
        [PreserveSig] int GetBlobSize([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint size);
        [PreserveSig] int GetBlob([MarshalAs(UnmanagedType.LPStruct)] Guid key, [Out, MarshalAs(UnmanagedType.LPArray)] byte[] buffer, uint size, out uint written);
        void _VtblGap4_2();
        void SetItem([MarshalAs(UnmanagedType.LPStruct)] Guid key, ref PropVariant value);
        [PreserveSig] int DeleteItem([MarshalAs(UnmanagedType.LPStruct)] Guid key);
        void _VtblGap5_1();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
        void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, ulong value);
        void _VtblGap6_1();
        void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid value);
        void _VtblGap7_1();
        void SetBlob([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPArray)] byte[] data, uint size);
        void _VtblGap8_5();
        void CopyAllItems(IMFAttributes destination);
        void _VtblGap9_5();
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void _VtblGap1_4();
        [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
        void _VtblGap2_26();
        [PreserveSig] int GetSampleTime(out long time);
        void SetSampleTime(long time);
        [PreserveSig] int GetSampleDuration(out long duration);
        void SetSampleDuration(long duration);
        void GetBufferCount(out uint count);
        void GetBufferByIndex(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFMediaBuffer buffer);
        void ConvertToContiguousBuffer([MarshalAs(UnmanagedType.Interface)] out IMFMediaBuffer buffer);
        void AddBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        void Lock(out IntPtr data, out uint maxLength, out uint currentLength);
        void Unlock();
        void GetCurrentLength(out uint length);
        void SetCurrentLength(uint length);
        void GetMaxLength(out uint length);
    }

    [ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMF2DBuffer
    {
        void Lock2D(out IntPtr scanline0, out int pitch);
        void Unlock2D();
        void _VtblGap1_2();
        void GetContiguousLength(out uint length);
    }

    [ComImport, Guid("e7174cfa-1c9e-48b1-8866-626226bfc258"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFDXGIBuffer
    {
        void GetResource([MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr resource);
        void GetSubresourceIndex(out uint index);
    }

    [ComImport, Guid("eb533d5d-2db6-40f8-97a9-494692014f07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFDXGIDeviceManager
    {
        void _VtblGap1_4();
        void ResetDevice([MarshalAs(UnmanagedType.IUnknown)] object device, uint token);
    }

    [ComImport, Guid("545b3a48-3283-4f62-866f-a62d8f598f9f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFVideoSampleAllocatorEx
    {
        void SetDirectXManager([MarshalAs(UnmanagedType.IUnknown)] object manager);
        void UninitializeSampleAllocator();
        void InitializeSampleAllocator(uint count, IMFMediaType type);
        [PreserveSig] int AllocateSample([MarshalAs(UnmanagedType.Interface)] out IMFSample sample);
        void InitializeSampleAllocatorEx(uint initial, uint maximum, IMFAttributes attributes, IMFMediaType type);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFMediaType target, out uint index);
        [PreserveSig] int SetInputMediaType(uint index, IMFMediaType input, IMFAttributes encoding);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(uint index, IMFSample sample);
        [PreserveSig] int SendStreamTick(uint index, long time);
        void _VtblGap1_1();
        [PreserveSig] int NotifyEndOfSegment(uint index);
        [PreserveSig] int Flush(uint index);
        [PreserveSig] int DoFinalize();
        [PreserveSig] int GetServiceForStream(uint index, [MarshalAs(UnmanagedType.LPStruct)] Guid service,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int GetStatistics(uint index, ref SinkWriterStatistics statistics);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SinkWriterStatistics
    {
        public uint Size;
        public long LastReceived, LastEncoded, LastProcessed, LastStreamTick, LastSinkRequest;
        public ulong Received, Encoded, Processed, StreamTicks;
        public uint ByteCountQueued;
        public ulong BytesProcessed;
        public uint OutstandingSinkRequests, AverageReceivedRate, AverageEncodedRate, AverageProcessedRate;
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint index, out int selected);
        [PreserveSig] int SetStreamSelection(uint index, int selected);
        [PreserveSig] int GetNativeMediaType(uint index, uint typeIndex, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(uint index, IntPtr reserved, IMFMediaType type);
        [PreserveSig] int SetCurrentPosition([MarshalAs(UnmanagedType.LPStruct)] Guid format, ref PropVariant position);
        [PreserveSig] int ReadSample(uint index, uint control, out uint actualIndex, out int flags, out long time,
            [MarshalAs(UnmanagedType.Interface)] out IMFSample sample);
        [PreserveSig] int Flush(uint index);
        [PreserveSig] int GetServiceForStream(uint index, [MarshalAs(UnmanagedType.LPStruct)] Guid service,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int GetPresentationAttribute(uint index, [MarshalAs(UnmanagedType.LPStruct)] Guid key, out PropVariant value);
    }

    /// <summary>IMFSourceReader as it is used when the samples come through a callback: nothing is returned.</summary>
    [ComImport, Guid("7b981cf0-560e-4116-9875-b099895f23d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReaderAsync
    {
        void _VtblGap1_2();
        [PreserveSig] int GetNativeMediaType(uint index, uint typeIndex, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(uint index, IntPtr reserved, IMFMediaType type);
        void _VtblGap2_1();
        [PreserveSig] int ReadSample(uint index, uint control, IntPtr actualIndex, IntPtr flags, IntPtr time, IntPtr sample);
        [PreserveSig] int Flush(uint index);
        void _VtblGap3_2();
        [PreserveSig] int SetNativeMediaType(uint index, IMFMediaType type, out uint flags);
    }

    [ComImport, Guid("deec8d99-fa1d-4d82-84c2-2c8969944867"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReaderCallback
    {
        [PreserveSig] int OnReadSample(int status, uint index, uint flags, long time, [MarshalAs(UnmanagedType.Interface)] IMFSample sample);
        [PreserveSig] int OnFlush(uint index);
        [PreserveSig] int OnEvent(uint index, IntPtr e);
    }

    [ComImport, Guid("fbe5a32d-a497-4b61-bb85-97b1a848a6e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceResolver
    {
        [PreserveSig] int CreateObjectFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, uint flags, IntPtr properties, out int kind, [MarshalAs(UnmanagedType.IUnknown)] out object source);
    }

    /// <summary>IMFMediaSource (only passed around, plus Shutdown).</summary>
    [ComImport, Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaSource
    {
        void _VtblGap1_9();
        [PreserveSig] int Shutdown();
    }

    [ComImport, Guid("7fee9e9a-4a89-47a6-899c-b6a53a70fb67"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFActivate
    {
        void _VtblGap1_4();
        [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        void _VtblGap2_5();
        [PreserveSig] int GetAllocatedString([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPWStr)] out string value, out uint length);
        void _VtblGap3_19();
        [PreserveSig] int ActivateObject([MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int ShutdownObject();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TransformOutputInfo
    {
        public uint Flags, Size, Alignment;
        public const uint ProvidesSamples = 0x100, CanProvideSamples = 0x200;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TransformOutput
    {
        public uint Stream;
        public IntPtr Sample;
        public uint Status;
        public IntPtr Events;
    }

    [ComImport, Guid("bf94c121-5b05-4e6f-8000-ba598961414d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFTransform
    {
        void _VtblGap1_4();
        [PreserveSig] int GetOutputStreamInfo(uint stream, out TransformOutputInfo info);
        [PreserveSig] int GetAttributes([MarshalAs(UnmanagedType.Interface)] out IMFAttributes attributes);
        void _VtblGap2_5();
        [PreserveSig] int GetOutputAvailableType(uint stream, uint index, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        [PreserveSig] int SetInputType(uint stream, IMFMediaType type, uint flags);
        [PreserveSig] int SetOutputType(uint stream, IMFMediaType type, uint flags);
        void _VtblGap3_1();
        [PreserveSig] int GetOutputCurrentType(uint stream, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType type);
        void _VtblGap4_4();
        [PreserveSig] int ProcessMessage(uint message, IntPtr parameter);
        [PreserveSig] int ProcessInput(uint stream, IMFSample sample, uint flags);
        [PreserveSig] int ProcessOutput(uint flags, uint count, ref TransformOutput output, out uint status);
    }

    [ComImport, Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICodecAPI
    {
        void _VtblGap1_6();
        [PreserveSig] int SetValue([MarshalAs(UnmanagedType.LPStruct)] Guid key, ref PropVariant value);
    }

    [ComImport, Guid("2cd0bd52-bcd5-4b89-b62c-eadc0c031e7d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaEventGenerator
    {
        [PreserveSig] int GetEvent(uint flags, [MarshalAs(UnmanagedType.Interface)] out IMFMediaEvent e);
    }

    [ComImport, Guid("df598932-f10c-4e39-bba2-c308f101daa3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaEvent
    {
        void _VtblGap1_30();
        [PreserveSig] int GetEventType(out uint type);
        void _VtblGap2_1();
        [PreserveSig] int GetStatus(out int status);
    }

    [ComImport, Guid("97ec2ea4-0e42-4937-97ac-9d6d328824e1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFShutdown
    {
        [PreserveSig] int Shutdown();
    }
}
