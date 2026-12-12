using System;
using System.Runtime.InteropServices;

namespace Kadraj.Interop
{
    /// <summary>
    /// The parts of Direct3D 11 / DXGI that Kadraj uses, declared by hand (no third-party wrapper).
    /// Child objects (textures, views, shaders ...) are plain pointers that their owners release, because
    /// waiting for the garbage collector would keep gigabytes of video memory alive.
    ///
    /// Apartment rule: Direct3D 11 and Media Foundation objects have no COM proxies, so they may only be touched
    /// from MTA threads. The (STA) user interface thread talks to them through worker threads.
    /// </summary>
    static class D3D
    {
        public const int DriverHardware = 1, DriverWarp = 5;
        public const uint CreateBgra = 0x20, CreateVideo = 0x800;

        public const uint FormatRgba16Float = 10, FormatRgba8 = 28, FormatR32Float = 41, FormatRg8 = 49, FormatR8 = 61,
            FormatBgra8 = 87, FormatBgra8Typeless = 90, FormatBgra8Srgb = 91, FormatNv12 = 103, FormatP010 = 104,
            FormatR16 = 56, FormatRg16 = 35;

        public const uint BindConstant = 4, BindShader = 8, BindTarget = 0x20;
        public const uint UsageDefault = 0, UsageImmutable = 1, UsageDynamic = 2, UsageStaging = 3;
        public const uint CpuWrite = 0x10000, CpuRead = 0x20000;
        public const uint MiscGenerateMips = 1, MiscShared = 2;
        public const uint MapRead = 1, MapWrite = 2, MapWriteDiscard = 4;
        public const uint TriangleStrip = 5;
        public const uint DimensionTexture2D = 4, DimensionTexture2DArray = 5;

        public static readonly Guid IidTexture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        [DllImport("d3d11.dll", ExactSpelling = true)]
        public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
            int[] featureLevels, int featureLevelCount, uint sdkVersion,
            [MarshalAs(UnmanagedType.Interface)] out ID3D11Device device, out int featureLevel,
            [MarshalAs(UnmanagedType.Interface)] out ID3D11DeviceContext context);

        [DllImport("dxgi.dll", ExactSpelling = true, PreserveSig = false)]
        [return: MarshalAs(UnmanagedType.Interface)]
        public static extern IDXGIFactory1 CreateDXGIFactory1([MarshalAs(UnmanagedType.LPStruct)] Guid riid);

        [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
        public static extern int D3DCompile(byte[] source, IntPtr length, string name, IntPtr defines, IntPtr include,
            string entryPoint, string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);

        /// <summary>Releases a child object and clears the field that held it.</summary>
        public static void Release(ref IntPtr pointer)
        {
            IntPtr p = pointer;
            pointer = IntPtr.Zero;
            if (p != IntPtr.Zero) Marshal.Release(p);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TextureDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;

        public TextureDesc(int width, int height, uint format, uint bind)
        {
            Width = (uint)width;
            Height = (uint)height;
            MipLevels = 1;
            ArraySize = 1;
            Format = format;
            SampleCount = 1;
            SampleQuality = 0;
            Usage = D3D.UsageDefault;
            BindFlags = bind;
            CpuAccess = 0;
            Misc = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ShaderViewDesc
    {
        public uint Format, Dimension, MostDetailedMip, MipLevels, FirstArraySlice, ArraySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TargetViewDesc
    {
        public uint Format, Dimension, MipSlice, FirstArraySlice, ArraySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BufferDesc
    {
        public uint ByteWidth, Usage, BindFlags, CpuAccess, Misc, StructureStride;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SubresourceData
    {
        public IntPtr Data;
        public uint RowPitch, SlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MappedSubresource
    {
        public IntPtr Data;
        public uint RowPitch, DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SamplerDesc
    {
        public uint Filter, AddressU, AddressV, AddressW;
        public float MipLodBias;
        public uint MaxAnisotropy, Comparison;
        public float Border0, Border1, Border2, Border3, MinLod, MaxLod;
    }

    /// <summary>D3D11_BLEND_DESC with one described target (the other seven stay zero = no blending).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 8 + 8 * 32)]
    struct BlendDesc
    {
        public int AlphaToCoverage, Independent;
        public int Enable, Source, Destination, Operation, SourceAlpha, DestinationAlpha, OperationAlpha;
        public byte WriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RasterizerDesc
    {
        public int FillMode, CullMode, FrontCounterClockwise, DepthBias;
        public float DepthBiasClamp, SlopeScaledDepthBias;
        public int DepthClip, Scissor, Multisample, AntialiasedLine;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct QueryDesc
    {
        public uint Query, Misc;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Viewport
    {
        public float X, Y, Width, Height, MinDepth, MaxDepth;

        public Viewport(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            MinDepth = 0;
            MaxDepth = 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Box
    {
        public uint Left, Top, Front, Right, Bottom, Back;
    }

    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Device
    {
        IntPtr CreateBuffer(ref BufferDesc desc, IntPtr initialData);
        void _VtblGap1_1();
        [PreserveSig] int CreateTexture2D(ref TextureDesc desc, IntPtr initialData, out IntPtr texture);
        void _VtblGap2_1();
        IntPtr CreateShaderResourceView(IntPtr resource, ref ShaderViewDesc desc);
        void _VtblGap3_1();
        IntPtr CreateRenderTargetView(IntPtr resource, ref TargetViewDesc desc);
        void _VtblGap4_2();
        IntPtr CreateVertexShader(IntPtr code, IntPtr length, IntPtr linkage);
        void _VtblGap5_2();
        IntPtr CreatePixelShader(IntPtr code, IntPtr length, IntPtr linkage);
        void _VtblGap6_4();
        IntPtr CreateBlendState(ref BlendDesc desc);
        void _VtblGap7_1();
        IntPtr CreateRasterizerState(ref RasterizerDesc desc);
        IntPtr CreateSamplerState(ref SamplerDesc desc);
        IntPtr CreateQuery(ref QueryDesc desc);
        void _VtblGap8_3();
        IntPtr OpenSharedResource(IntPtr handle, [MarshalAs(UnmanagedType.LPStruct)] Guid riid);
        [PreserveSig] int CheckFormatSupport(uint format, out uint support);
        void _VtblGap9_7();
        [PreserveSig] int GetFeatureLevel();
        [PreserveSig] uint GetCreationFlags();
        [PreserveSig] int GetDeviceRemovedReason();
    }

    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11DeviceContext
    {
        void _VtblGap1_4();
        [PreserveSig] void VSSetConstantBuffers(uint slot, uint count, ref IntPtr buffers);
        [PreserveSig] void PSSetShaderResources(uint slot, uint count, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] views);
        [PreserveSig] void PSSetShader(IntPtr shader, IntPtr instances, uint count);
        [PreserveSig] void PSSetSamplers(uint slot, uint count, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] samplers);
        [PreserveSig] void VSSetShader(IntPtr shader, IntPtr instances, uint count);
        void _VtblGap2_1();
        [PreserveSig] void Draw(uint vertexCount, uint start);
        [PreserveSig] int Map(IntPtr resource, uint subresource, uint mapType, uint flags, out MappedSubresource mapped);
        [PreserveSig] void Unmap(IntPtr resource, uint subresource);
        [PreserveSig] void PSSetConstantBuffers(uint slot, uint count, ref IntPtr buffers);
        void _VtblGap3_7();
        [PreserveSig] void IASetPrimitiveTopology(uint topology);
        void _VtblGap4_2();
        [PreserveSig] void Begin(IntPtr query);
        [PreserveSig] void End(IntPtr query);
        [PreserveSig] int GetData(IntPtr query, out int data, uint size, uint flags);
        void _VtblGap5_3();
        [PreserveSig] void OMSetRenderTargets(uint count, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] targets, IntPtr depth);
        void _VtblGap6_1();
        [PreserveSig] void OMSetBlendState(IntPtr state, [In, MarshalAs(UnmanagedType.LPArray)] float[] factor, uint sampleMask);
        void _VtblGap7_7();
        [PreserveSig] void RSSetState(IntPtr state);
        [PreserveSig] void RSSetViewports(uint count, ref Viewport viewport);
        [PreserveSig] void RSSetScissorRects(uint count, ref RectI rect);
        [PreserveSig] void CopySubresourceRegion(IntPtr destination, uint destinationSubresource, uint x, uint y, uint z,
            IntPtr source, uint sourceSubresource, ref Box box);
        [PreserveSig] void CopyResource(IntPtr destination, IntPtr source);
        [PreserveSig] void UpdateSubresource(IntPtr destination, uint subresource, IntPtr box, IntPtr data, uint rowPitch, uint depthPitch);
        void _VtblGap8_1();
        [PreserveSig] void ClearRenderTargetView(IntPtr target, [In, MarshalAs(UnmanagedType.LPArray)] float[] color);
        void _VtblGap9_3();
        [PreserveSig] void GenerateMips(IntPtr view);
        void _VtblGap10_55();
        [PreserveSig] void ClearState();
        [PreserveSig] void Flush();
    }

    [ComImport, Guid("9b7e4e00-342c-4106-a19f-4f2704f689f0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Multithread
    {
        [PreserveSig] void Enter();
        [PreserveSig] void Leave();
        [PreserveSig] int SetMultithreadProtected(int protect);
        [PreserveSig] int GetMultithreadProtected();
    }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Texture2D
    {
        void _VtblGap1_7();
        [PreserveSig] void GetDesc(out TextureDesc desc);
    }

    [ComImport, Guid("035f3ab4-482e-4e50-b41f-8a7f8bd8960b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIResource
    {
        void _VtblGap1_5();
        IntPtr GetSharedHandle();
    }

    [ComImport, Guid("8ba5fb08-5195-40e2-ac58-0d989c3a0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] IntPtr GetBufferSize();
    }

    [ComImport, Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIDevice
    {
        void _VtblGap1_4();
        [return: MarshalAs(UnmanagedType.Interface)] IDXGIAdapter1 GetAdapter();
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        void _VtblGap1_9();
        [PreserveSig] int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1 adapter);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public IntPtr VideoMemory, SystemMemory, SharedMemory;
        public long Luid;
        public uint Flags;
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter1
    {
        void _VtblGap1_4();
        [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
        void _VtblGap2_2();
        void GetDesc1(out AdapterDesc desc);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RectI
    {
        public int Left, Top, Right, Bottom;

        public RectI(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }
}
