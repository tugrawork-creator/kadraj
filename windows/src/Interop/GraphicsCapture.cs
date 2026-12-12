using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using Kadraj.App;

namespace Kadraj.Interop
{
    /// <summary>The bridges between Windows.Graphics.Capture and Direct3D 11 that have no type of their own in .NET.</summary>
    static class GraphicsCapture
    {
        static readonly Guid ItemId = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");

        [DllImport("d3d11.dll", ExactSpelling = true)]
        static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr device);

        public static GraphicsCaptureItem ForMonitor(IntPtr monitor)
        {
            return Item(delegate(IGraphicsCaptureItemInterop f, out IntPtr p) { return f.CreateForMonitor(monitor, ItemId, out p); });
        }

        public static GraphicsCaptureItem ForWindow(IntPtr window)
        {
            try
            {
                return Item(delegate(IGraphicsCaptureItemInterop f, out IntPtr p) { return f.CreateForWindow(window, ItemId, out p); });
            }
            catch (COMException e)
            {
                const int refused = unchecked((int)0x80070057);
                if (e.ErrorCode != refused || !Desktop.IsWindow(window)) throw;
                throw new UserException(Text.Get("Windows bu pencerenin kaydedilmesine izin vermiyor. Onun yerine bütün ekranı kaydedebilirsin."));
            }
        }

        delegate int Creator(IGraphicsCaptureItemInterop factory, out IntPtr item);

        static GraphicsCaptureItem Item(Creator create)
        {
            IGraphicsCaptureItemInterop factory = (IGraphicsCaptureItemInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            IntPtr pointer;
            MF.Check(create(factory, out pointer));
            try
            {
                return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(pointer);
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }

        /// <summary>Our Direct3D device in the form that Windows.Graphics wants.</summary>
        public static IDirect3DDevice Wrap(ID3D11Device device)
        {
            IntPtr dxgi = Marshal.GetComInterfaceForObject(device, typeof(IDXGIDevice));
            IntPtr pointer = IntPtr.Zero;
            try
            {
                MF.Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out pointer));
                return (IDirect3DDevice)Marshal.GetObjectForIUnknown(pointer);
            }
            finally
            {
                Marshal.Release(dxgi);
                D3D.Release(ref pointer);
            }
        }

        /// <summary>The texture of a captured picture. The caller releases it.</summary>
        public static IntPtr TextureOf(IDirect3DSurface surface)
        {
            return ((IDirect3DDxgiInterfaceAccess)(object)surface).GetInterface(D3D.IidTexture2D);
        }
    }

    [ComImport, Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr item);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr item);
    }

    [ComImport, Guid("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface([MarshalAs(UnmanagedType.LPStruct)] Guid iid);
    }
}
