using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Kadraj.Interop;
using Kadraj.Media;

namespace Kadraj.Rendering
{
    /// <summary>A picture in video memory with the views that are needed of it.</summary>
    sealed class Surface : IDisposable
    {
        public readonly int Width, Height;
        public readonly uint Format;
        public IntPtr Texture;
        /// <summary>For reading. Linear light for sRGB surfaces; Raw gives the stored values instead.</summary>
        public IntPtr View, Raw;
        /// <summary>For drawing into.</summary>
        public IntPtr Target;

        public Surface(int width, int height, uint format)
        {
            Width = width;
            Height = height;
            Format = format;
        }

        public void Dispose()
        {
            D3D.Release(ref View);
            D3D.Release(ref Raw);
            D3D.Release(ref Target);
            D3D.Release(ref Texture);
        }
    }

    /// <summary>One decoded video picture: luma and chroma planes of an NV12 or P010 texture of our own.</summary>
    sealed class VideoPicture : IDisposable
    {
        public readonly int Width, Height;
        public IntPtr Texture, Luma, Chroma;
        /// <summary>Source seconds of this picture. In a film that was cut the first one may have begun before 0.</summary>
        public double Time = double.NaN;
        public bool IsEmpty { get { return double.IsNaN(Time); } }
        /// <summary>Visible size, upright: decoders round the stored size up to whole blocks.</summary>
        public int VisibleWidth, VisibleHeight;
        public Looks Looks = new Looks();
        public ColorMatrix Matrix = ColorMatrix.Bt709;

        /// <summary>The chroma plane when it is a texture of its own (software decoding).</summary>
        public IntPtr ChromaTexture;

        /// <summary>P010: 10 bits, stored in 16, instead of 8</summary>
        public readonly bool IsWide;

        /// <summary>Only with targets: what FrameRenderer.ToNv12 draws into.</summary>
        public IntPtr LumaTarget, ChromaTarget;

        /// <param name="split">Two textures that are filled from main memory, instead of one for both planes</param>
        /// <param name="targets">Split, and drawn into on the graphics card (a live picture of the screen)</param>
        public VideoPicture(Gpu gpu, int width, int height, bool split = false, bool wide = false, bool targets = false)
        {
            if (targets) split = true;
            uint bind = targets ? D3D.BindShader | D3D.BindTarget : D3D.BindShader;
            Width = VisibleWidth = width;
            Height = VisibleHeight = height;
            IsWide = wide;
            uint luma = wide ? D3D.FormatR16 : D3D.FormatR8, chroma = wide ? D3D.FormatRg16 : D3D.FormatRg8;
            TextureDesc d = new TextureDesc(width, height, split ? luma : wide ? D3D.FormatP010 : D3D.FormatNv12, bind);
            Texture = gpu.CreateTexture(ref d, IntPtr.Zero);
            Luma = gpu.CreateView(Texture, luma);
            if (split)
            {
                d = new TextureDesc(width / 2, height / 2, chroma, bind);
                ChromaTexture = gpu.CreateTexture(ref d, IntPtr.Zero);
            }
            Chroma = gpu.CreateView(split ? ChromaTexture : Texture, chroma);
            if (targets)
            {
                LumaTarget = gpu.CreateTarget(Texture, luma);
                ChromaTarget = gpu.CreateTarget(ChromaTexture, chroma);
            }
        }

        /// <summary>Fills a split picture with rows from main memory.</summary>
        public void Upload(Gpu gpu, IntPtr luma, IntPtr chroma, int pitch)
        {
            lock (gpu.Sync)
            {
                gpu.Context.UpdateSubresource(Texture, 0, IntPtr.Zero, luma, (uint)pitch, 0);
                gpu.Context.UpdateSubresource(ChromaTexture, 0, IntPtr.Zero, chroma, (uint)pitch, 0);
            }
        }

        public void Dispose()
        {
            D3D.Release(ref LumaTarget);
            D3D.Release(ref ChromaTarget);
            D3D.Release(ref Luma);
            D3D.Release(ref Chroma);
            D3D.Release(ref ChromaTexture);
            D3D.Release(ref Texture);
        }
    }

    /// <summary>How the YCbCr values of a video become RGB.</summary>
    struct ColorMatrix
    {
        public bool Bt601, Bt2020, FullRange;

        public static readonly ColorMatrix Bt709 = new ColorMatrix();

        /// <summary>luma gain, luma offset, Cr to red, Cb to blue / Cb to green, Cr to green</summary>
        public void Coefficients(out Float4 a, out Float4 b)
        {
            double kr = Bt601 ? 0.299 : Bt2020 ? 0.2627 : 0.2126, kb = Bt601 ? 0.114 : Bt2020 ? 0.0593 : 0.0722, kg = 1 - kr - kb;
            double luma = FullRange ? 1 : 255.0 / 219, chroma = FullRange ? 1 : 255.0 / 224;
            a = new Float4(luma, FullRange ? 0 : -16.0 / 219, 2 * (1 - kr) * chroma, 2 * (1 - kb) * chroma);
            b = new Float4(-2 * (1 - kb) * kb / kg * chroma, -2 * (1 - kr) * kr / kg * chroma, 0, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Float4
    {
        public float X, Y, Z, W;

        public Float4(double x, double y, double z, double w)
        {
            X = (float)x;
            Y = (float)y;
            Z = (float)z;
            W = (float)w;
        }
    }

    /// <summary>
    /// A Direct3D 11 device with Kadraj's shaders. MTA threads only. Drawing sequences hold <see cref="Sync"/>, because
    /// the device context remembers state between calls.
    /// </summary>
    sealed class Gpu : IDisposable
    {
        public readonly object Sync = new object();
        public readonly ID3D11Device Device;
        public readonly ID3D11DeviceContext Context;
        /// <summary>Lets Media Foundation decode and encode on this device.</summary>
        public readonly IMFDXGIDeviceManager Manager;
        public readonly string Name;
        /// <summary>Drawn by the processor because there is no usable graphics card (virtual machines).</summary>
        public readonly bool IsSoftware;
        /// <summary>The system's number for this graphics card.</summary>
        public readonly long Luid;

        IntPtr vertexShader, constants, opaque, blended, rasterizer, linearClamp, query;
        readonly Dictionary<string, IntPtr> pixelShaders = new Dictionary<string, IntPtr>();
        /// <summary>
        /// The shaders that have been translated already, for all devices of this program: every window has its own device, and
        /// to translate a shader takes longer than to draw a hundred pictures with it.
        /// </summary>
        static readonly Dictionary<string, Lazy<byte[]>> translated = new Dictionary<string, Lazy<byte[]>>();
        readonly IntPtr[] noViews = new IntPtr[2];
        readonly IntPtr[] oneTarget = new IntPtr[1];
        bool disposed;

        /// <summary>The graphics card, or the processor when there is none. KADRAJ_WARP=1 forces the processor (tests).</summary>
        public Gpu(bool forceSoftware = false)
        {
            forceSoftware |= Environment.GetEnvironmentVariable("KADRAJ_WARP") == "1";
            int level = 0, hr = -1;
            int[] levels = { 0xb100, 0xb000, 0xa100, 0xa000 };
            if (!forceSoftware)
            {
                hr = D3D.D3D11CreateDevice(IntPtr.Zero, D3D.DriverHardware, IntPtr.Zero, D3D.CreateBgra | D3D.CreateVideo, levels, levels.Length, 7, out Device, out level, out Context);
                if (hr < 0) hr = D3D.D3D11CreateDevice(IntPtr.Zero, D3D.DriverHardware, IntPtr.Zero, D3D.CreateBgra, levels, levels.Length, 7, out Device, out level, out Context);
            }
            if (hr >= 0 && !CanUseNv12(Device))
            {
                // Cards that cannot read NV12 pictures in shaders are older than Windows 10's minimum, or not cards at all.
                MF.Free(Context);
                MF.Free(Device);
                hr = -1;
            }
            if (hr < 0)
            {
                IsSoftware = true;
                MF.Check(D3D.D3D11CreateDevice(IntPtr.Zero, D3D.DriverWarp, IntPtr.Zero, D3D.CreateBgra, levels, levels.Length, 7, out Device, out level, out Context));
            }
            ((ID3D11Multithread)Context).SetMultithreadProtected(1);
            AdapterDesc desc;
            IDXGIAdapter1 adapter = ((IDXGIDevice)Device).GetAdapter();
            adapter.GetDesc1(out desc);
            Name = desc.Description;
            Luid = desc.Luid;
            // Windows offers its own drawing by the processor as if it were a card when there is none.
            const uint softwareAdapter = 2;
            IsSoftware |= (desc.Flags & softwareAdapter) != 0 || desc.VendorId == 0x1414 && desc.DeviceId == 0x8c;

            MF.Start();
            uint token;
            MF.MFCreateDXGIDeviceManager(out token, out Manager);
            Manager.ResetDevice(Device, token);

            CreateStates();
        }

        /// <summary>Everybody else comes first on the graphics card, above all the game that is being played. False: Windows did not want to.</summary>
        public bool Yield()
        {
            const int Last = -7;
            return ((IDXGIDevice)Device).SetGPUThreadPriority(Last) >= 0;
        }

        static bool CanUseNv12(ID3D11Device device)
        {
            uint support;
            const uint shaderSample = 0x200, renderTarget = 0x4000;
            return device.CheckFormatSupport(D3D.FormatNv12, out support) >= 0 && (support & (shaderSample | renderTarget)) == (shaderSample | renderTarget);
        }

        public void Dispose()
        {
            lock (Sync)
            {
                if (disposed) return;
                disposed = true;
                foreach (IntPtr shader in pixelShaders.Values) Marshal.Release(shader);
                pixelShaders.Clear();
                D3D.Release(ref vertexShader);
                D3D.Release(ref constants);
                D3D.Release(ref opaque);
                D3D.Release(ref blended);
                D3D.Release(ref rasterizer);
                D3D.Release(ref linearClamp);
                D3D.Release(ref query);
                Context.ClearState();
                Context.Flush();
                MF.Free(Manager);
                MF.Free(Context);
                MF.Free(Device);
            }
        }

        /// <summary>The driver was updated or crashed: this device is lost, a new one has to be made.</summary>
        public bool IsLost { get { return Device.GetDeviceRemovedReason() != 0; } }

        // ------------------------------------------------------------------ Resources

        public IntPtr CreateTexture(ref TextureDesc desc, IntPtr data)
        {
            IntPtr texture;
            int hr = Device.CreateTexture2D(ref desc, data, out texture);
            if (hr < 0) throw new COMException("CreateTexture2D " + desc.Width + "x" + desc.Height + " format " + desc.Format, hr);
            return texture;
        }

        public IntPtr CreateView(IntPtr texture, uint format, uint mips = 1)
        {
            ShaderViewDesc v = new ShaderViewDesc();
            v.Format = format;
            v.Dimension = D3D.DimensionTexture2D;
            v.MipLevels = mips;
            return Device.CreateShaderResourceView(texture, ref v);
        }

        public IntPtr CreateTarget(IntPtr texture, uint format)
        {
            TargetViewDesc t = new TargetViewDesc();
            t.Format = format;
            t.Dimension = D3D.DimensionTexture2D;
            return Device.CreateRenderTargetView(texture, ref t);
        }

        /// <summary>A canvas of 8 bit sRGB colours. Drawing into it and reading from it happens in linear light.</summary>
        /// <param name="hasCopies">With room for smaller and smaller copies, each half as large as the one before: GenerateMips(View) makes them.</param>
        public Surface CreateCanvas(int width, int height, bool hasCopies = false)
        {
            Surface s = new Surface(width, height, D3D.FormatBgra8Srgb);
            TextureDesc d = new TextureDesc(width, height, D3D.FormatBgra8Typeless, D3D.BindShader | D3D.BindTarget);
            if (hasCopies)
            {
                d.MipLevels = 0;
                d.Misc = D3D.MiscGenerateMips;
            }
            s.Texture = CreateTexture(ref d, IntPtr.Zero);
            s.View = CreateView(s.Texture, D3D.FormatBgra8Srgb, hasCopies ? uint.MaxValue : 1);
            s.Raw = CreateView(s.Texture, D3D.FormatBgra8);
            s.Target = CreateTarget(s.Texture, D3D.FormatBgra8Srgb);
            return s;
        }

        /// <summary>An intermediate surface with 16 bit floating point colours in linear light.</summary>
        public Surface CreateFloatSurface(int width, int height)
        {
            Surface s = new Surface(width, height, D3D.FormatRgba16Float);
            TextureDesc d = new TextureDesc(width, height, D3D.FormatRgba16Float, D3D.BindShader | D3D.BindTarget);
            s.Texture = CreateTexture(ref d, IntPtr.Zero);
            s.View = CreateView(s.Texture, D3D.FormatRgba16Float);
            s.Target = CreateTarget(s.Texture, D3D.FormatRgba16Float);
            return s;
        }

        /// <summary>Corners, or their numbers: what never changes.</summary>
        public IntPtr CreateBuffer(Array data, int size, uint bind)
        {
            GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            SubresourceData content = new SubresourceData();
            content.Data = pin.AddrOfPinnedObject();
            IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(SubresourceData)));
            try
            {
                Marshal.StructureToPtr(content, pointer, false);
                BufferDesc b = new BufferDesc();
                b.ByteWidth = (uint)size;
                b.Usage = D3D.UsageImmutable;
                b.BindFlags = bind;
                return Device.CreateBuffer(ref b, pointer);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
                pin.Free();
            }
        }

        /// <summary>A still picture: rows of sRGB BGRA bytes, premultiplied where it is transparent.</summary>
        public Surface CreatePicture(byte[] bgra, int width, int height)
        {
            return CreatePicture(new[] { bgra }, width, height);
        }

        /// <param name="sizes">The picture, and the same smaller and smaller: each half as large as the one before, rounded down.</param>
        public Surface CreatePicture(IList<byte[]> sizes, int width, int height)
        {
            List<GCHandle> pins = new List<GCHandle>();
            int size = Marshal.SizeOf(typeof(SubresourceData));
            IntPtr pointer = Marshal.AllocHGlobal(size * sizes.Count);
            try
            {
                for (int i = 0; i < sizes.Count; i++)
                {
                    int wide = Math.Max(1, width >> i), high = Math.Max(1, height >> i);
                    if (sizes[i].Length < wide * high * 4) throw new ArgumentException("Too few pixels");
                    GCHandle pin = GCHandle.Alloc(sizes[i], GCHandleType.Pinned);
                    pins.Add(pin);
                    Marshal.StructureToPtr(new SubresourceData { Data = pin.AddrOfPinnedObject(), RowPitch = (uint)wide * 4 }, IntPtr.Add(pointer, i * size), false);
                }
                Surface s = new Surface(width, height, D3D.FormatBgra8Srgb);
                TextureDesc d = new TextureDesc(width, height, D3D.FormatBgra8Typeless, D3D.BindShader);
                d.MipLevels = (uint)sizes.Count;
                d.Usage = D3D.UsageImmutable;
                s.Texture = CreateTexture(ref d, pointer);
                s.View = CreateView(s.Texture, D3D.FormatBgra8Srgb, (uint)sizes.Count);
                s.Raw = CreateView(s.Texture, D3D.FormatBgra8);
                return s;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
                foreach (GCHandle pin in pins) pin.Free();
            }
        }

        /// <summary>Copies a canvas into ordinary memory: rows of sRGB BGRA bytes.</summary>
        public byte[] ReadPixels(Surface canvas)
        {
            IntPtr staging = CreateStaging(canvas.Width, canvas.Height);
            try
            {
                return ReadPixels(canvas, staging);
            }
            finally
            {
                Marshal.Release(staging);
            }
        }

        /// <summary>The way out of the graphics card for canvases of this size. Whoever needs many of them keeps it: the card gives memory back late.</summary>
        public IntPtr CreateStaging(int width, int height)
        {
            TextureDesc d = new TextureDesc(width, height, D3D.FormatBgra8Typeless, 0) { Usage = D3D.UsageStaging, CpuAccess = D3D.CpuRead };
            return CreateTexture(ref d, IntPtr.Zero);
        }

        /// <param name="staging">From CreateStaging, in the size of the canvas</param>
        public byte[] ReadPixels(Surface canvas, IntPtr staging)
        {
            byte[] pixels = new byte[canvas.Width * canvas.Height * 4];
            lock (Sync)
            {
                Context.CopyResource(staging, canvas.Texture);
                MappedSubresource m;
                MF.Check(Context.Map(staging, 0, D3D.MapRead, 0, out m));
                for (int y = 0; y < canvas.Height; y++)
                    Marshal.Copy(IntPtr.Add(m.Data, (int)m.RowPitch * y), pixels, y * canvas.Width * 4, canvas.Width * 4);
                Context.Unmap(staging, 0);
            }
            return pixels;
        }

        // ------------------------------------------------------------------ Drawing

        unsafe void CreateStates()
        {
            vertexShader = Compile(DrawFile, "QuadVertex", "vs_4_0", delegate(IntPtr code, IntPtr length) { return Device.CreateVertexShader(code, length, IntPtr.Zero); });

            BufferDesc b = new BufferDesc();
            b.ByteWidth = (uint)sizeof(Constants);
            b.Usage = D3D.UsageDynamic;
            b.BindFlags = D3D.BindConstant;
            b.CpuAccess = D3D.CpuWrite;
            constants = Device.CreateBuffer(ref b, IntPtr.Zero);

            BlendDesc blend = new BlendDesc();
            blend.Source = blend.SourceAlpha = 2;              // one: colours are premultiplied
            blend.Destination = blend.DestinationAlpha = 1;    // zero
            blend.Operation = blend.OperationAlpha = 1;
            blend.WriteMask = 15;
            opaque = Device.CreateBlendState(ref blend);
            blend.Enable = 1;
            blend.Destination = blend.DestinationAlpha = 6;    // 1 - source alpha
            blended = Device.CreateBlendState(ref blend);

            RasterizerDesc r = new RasterizerDesc();
            r.FillMode = 3;
            r.CullMode = 1;
            r.DepthClip = 1;
            rasterizer = Device.CreateRasterizerState(ref r);

            SamplerDesc s = new SamplerDesc();
            s.Filter = 0x15;
            s.AddressU = s.AddressV = s.AddressW = 3;
            s.MaxAnisotropy = 1;
            s.Comparison = 1;
            s.MaxLod = float.MaxValue;
            linearClamp = Device.CreateSamplerState(ref s);

            QueryDesc q = new QueryDesc();
            query = Device.CreateQuery(ref q);
        }

        /// <summary>Makes something out of one of the program's shaders.</summary>
        /// <param name="file">See Resources</param>
        public static unsafe IntPtr Compile(string file, string entry, string target, Func<IntPtr, IntPtr, IntPtr> create)
        {
            byte[] bytes = Translated(file, entry, target);
            fixed (byte* p = bytes) return create((IntPtr)p, (IntPtr)bytes.Length);
        }

        /// <summary>One of the program's shaders as graphics cards want it. The first time that takes a moment.</summary>
        public static byte[] Translated(string file, string entry, string target)
        {
            string key = KeyOf(file, entry, target);
            Lazy<byte[]> code;
            lock (translated)
                if (!translated.TryGetValue(key, out code)) translated[key] = code = new Lazy<byte[]>(() => Translate(file, entry, target));
            try
            {
                return code.Value;
            }
            catch
            {
                // The next one may have more luck, for example with memory.
                lock (translated) translated.Remove(key);
                throw;
            }
        }

        /// <summary>One of the shaders for Draw, before somebody needs it who holds the graphics card.</summary>
        public static void Prepare(string entry)
        {
            Translated(DrawFile, entry, DrawTarget);
        }

        public static bool IsPrepared(string entry)
        {
            Lazy<byte[]> code;
            lock (translated) return translated.TryGetValue(KeyOf(DrawFile, entry, DrawTarget), out code) && code.IsValueCreated;
        }

        const string DrawFile = "Shaders.hlsl", DrawTarget = "ps_4_0";

        static string KeyOf(string file, string entry, string target)
        {
            return file + " " + entry + " " + target;
        }

        static byte[] Translate(string file, string entry, string target)
        {
            byte[] source = Resources.Bytes(file);
            IntPtr code, errors;
            const uint optimize = 1 << 15;
            int hr = D3D.D3DCompile(source, (IntPtr)source.Length, file, IntPtr.Zero, IntPtr.Zero, entry, target, optimize, 0, out code, out errors);
            string message = "";
            if (errors != IntPtr.Zero)
            {
                ID3DBlob blob = (ID3DBlob)Marshal.GetObjectForIUnknown(errors);
                message = Marshal.PtrToStringAnsi(blob.GetBufferPointer());
                MF.Free(blob);
                Marshal.Release(errors);
            }
            if (hr < 0) throw new InvalidOperationException(entry + ": " + message);
            ID3DBlob result = (ID3DBlob)Marshal.GetObjectForIUnknown(code);
            try
            {
                byte[] bytes = new byte[(int)result.GetBufferSize()];
                Marshal.Copy(result.GetBufferPointer(), bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                MF.Free(result);
                Marshal.Release(code);
            }
        }

        IntPtr PixelShader(string entry)
        {
            IntPtr shader;
            if (!pixelShaders.TryGetValue(entry, out shader))
                pixelShaders[entry] = shader = Compile(DrawFile, entry, DrawTarget, delegate(IntPtr code, IntPtr length) { return Device.CreatePixelShader(code, length, IntPtr.Zero); });
            return shader;
        }

        /// <summary>Everything drawn next goes into this target, until the next call.</summary>
        public void Begin(IntPtr target, int width, int height)
        {
            Context.PSSetShaderResources(0, 2, noViews);
            oneTarget[0] = target;
            Context.OMSetRenderTargets(1, oneTarget, IntPtr.Zero);
            Viewport v = new Viewport(0, 0, width, height);
            Context.RSSetViewports(1, ref v);
            Context.RSSetState(rasterizer);
            Context.IASetPrimitiveTopology(D3D.TriangleStrip);
            Context.VSSetShader(vertexShader, IntPtr.Zero, 0);
            Context.VSSetConstantBuffers(0, 1, ref constants);
            Context.PSSetConstantBuffers(0, 1, ref constants);
            Context.PSSetSamplers(0, 1, new[] { linearClamp });
        }

        /// <summary>Draws one rectangle with the given pixel shader. c.Canvas and c.Quad say where.</summary>
        public unsafe void Draw(string shader, ref Constants c, bool blend, IntPtr view0 = default(IntPtr), IntPtr view1 = default(IntPtr))
        {
            MappedSubresource m;
            MF.Check(Context.Map(constants, 0, D3D.MapWriteDiscard, 0, out m));
            *(Constants*)m.Data = c;
            Context.Unmap(constants, 0);
            Context.PSSetShader(PixelShader(shader), IntPtr.Zero, 0);
            Context.PSSetShaderResources(0, 2, new[] { view0, view1 });
            Context.OMSetBlendState(blend ? blended : opaque, null, 0xFFFFFFFF);
            Context.Draw(4, 0);
        }

        /// <summary>Lets go of the target, so that it can be read or handed on.</summary>
        public void End()
        {
            Context.PSSetShaderResources(0, 2, noViews);
            oneTarget[0] = IntPtr.Zero;
            Context.OMSetRenderTargets(1, oneTarget, IntPtr.Zero);
        }

        /// <summary>Waits until the graphics card has finished everything asked of it so far.</summary>
        public void Finish()
        {
            lock (Sync)
            {
                Context.End(query);
                Context.Flush();
                int done;
                int spins = 0;
                while (Context.GetData(query, out done, 4, 0) == 1)
                {
                    if (++spins < 50) System.Threading.Thread.SpinWait(200);
                    else System.Threading.Thread.Sleep(spins < 100 ? 0 : 1);
                }
            }
        }
    }

    /// <summary>The numbers every shader gets; what A ... F mean depends on the shader (see Shaders.hlsl).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Constants
    {
        /// <summary>1 / target width, 1 / target height, x and y of the target's first pixel on the canvas</summary>
        public Float4 Canvas;
        /// <summary>The rectangle to draw, canvas pixels: left, top, right, bottom</summary>
        public Float4 Quad;
        public Float4 A, B, C, D, E, F;

        public void SetCanvas(double width, double height, double left = 0, double top = 0)
        {
            Canvas = new Float4(1 / width, 1 / height, left, top);
        }
    }

    /// <summary>Files inside the program itself.</summary>
    static class Resources
    {
        public static Stream Open(string name)
        {
            Stream s = typeof(Resources).Assembly.GetManifestResourceStream(name);
            if (s == null) throw new FileNotFoundException(name);
            return s;
        }

        public static byte[] Bytes(string name)
        {
            using (Stream s = Open(name))
            using (MemoryStream m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        public static string Text(string name)
        {
            using (StreamReader r = new StreamReader(Open(name), Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}
