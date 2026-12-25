using System;
using System.Runtime.CompilerServices;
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
            for (int tries = 1; ; tries++)
            {
                try
                {
                    return Item(delegate(IGraphicsCaptureItemInterop f, out IntPtr p) { return f.CreateForWindow(window, ItemId, out p); });
                }
                catch (COMException e)
                {
                    const int refused = unchecked((int)0x80070057);
                    if (e.ErrorCode != refused || !Desktop.IsWindow(window)) throw;
                    // Some windows are always refused, but also one that has appeared only just now.
                    if (tries > 10) throw new UserException(Text.Get("Windows bu pencerenin kaydedilmesine izin vermiyor. Onun yerine bütün ekranı kaydedebilirsin."));
                }
                System.Threading.Thread.Sleep(50);
            }
        }

        /// <summary>The process of the window manager in this session (0: unknown). Another one than before: it has crashed since.</summary>
        public static int Painter()
        {
            int found = PainterByWindow();
            return found != 0 ? found : PainterByName();
        }

        /// <summary>
        /// It has a window in every session, which nobody sees. Without that Windows has to list all processes there are, and a
        /// recording that begins, or goes on after a display was away, would wait for it: up to a quarter of a second.
        /// </summary>
        internal static int PainterByWindow()
        {
            IntPtr window = Desktop.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Dwm", null);
            uint process = window == IntPtr.Zero ? 0 : Desktop.ProcessOf(window);
            if (process == 0) return 0;
            // Anybody may call a window that. Windows does not tell everybody about its own process, but about others it does.
            string program = Desktop.ProgramOf(process);
            return program == null || program.EndsWith("\\dwm.exe", StringComparison.OrdinalIgnoreCase) ? (int)process : 0;
        }

        internal static int PainterByName()
        {
            int own;
            using (System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess()) own = me.SessionId;
            int found = 0;
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("dwm"))
                using (p)
                {
                    try
                    {
                        if (p.SessionId == own) found = p.Id;
                    }
                    catch (InvalidOperationException) { }       // it ends right now
                }
            return found;
        }

        /// <summary>
        /// Windows 11 draws a yellow frame around what is being captured. It leaves that out if one has asked before; the
        /// answer comes at once, out of the privacy settings. Returns the answer, or null where there is nothing to ask for.
        /// </summary>
        public static string HideBorder(GraphicsCaptureSession session)
        {
            if (!Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Graphics.Capture.GraphicsCaptureAccess")
                || !Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired")) return null;
            try
            {
                return CaptureWithoutBorder(session);
            }
            catch (UnauthorizedAccessException e) { return e.Message; }         // then the frame stays, nothing worse
            catch (COMException e) { return e.Message; }
        }

        /// <summary>The answer, once it was yes. Asking takes 20 milliseconds, and a screenshot has not got them.</summary>
        static volatile string permission;

        /// <summary>On its own, because Windows 10 does not know the names in it: .NET looks them up when a method begins.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static string CaptureWithoutBorder(GraphicsCaptureSession session)
        {
            if (permission != null)
            {
                if (session != null) session.IsBorderRequired = false;
                return permission;
            }
            Windows.Foundation.IAsyncOperation<Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus> answer =
                GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
            for (int i = 0; i < 200 && answer.Status == Windows.Foundation.AsyncStatus.Started; i++) System.Threading.Thread.Sleep(10);
            if (session != null) session.IsBorderRequired = false;
            if (answer.Status != Windows.Foundation.AsyncStatus.Completed) return answer.Status.ToString();
            Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus status = answer.GetResults();
            if (status == Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed) permission = status.ToString();
            return status.ToString();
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

        public static TextureDesc Describe(IDirect3DSurface surface)
        {
            IntPtr texture = TextureOf(surface);
            try
            {
                TextureDesc d;
                ((ID3D11Texture2D)Marshal.GetObjectForIUnknown(texture)).GetDesc(out d);
                return d;
            }
            finally
            {
                Marshal.Release(texture);
            }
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
