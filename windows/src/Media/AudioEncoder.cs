using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;

namespace Kadraj.Media
{
    /// <summary>Compresses sound (48 kHz) to AAC. Not thread safe; everything happens inside Write.</summary>
    sealed class AudioEncoder : IDisposable
    {
        public const int Rate = 48000, BlockLength = 1024;
        /// <summary>
        /// So many samples lie in front of the first real one. Other AAC encoders begin with one or two blocks of their
        /// own, this one does not (measured with --media-test and with ffmpeg).
        /// </summary>
        public const int Priming = 0;

        readonly int channels;
        readonly Action<byte[], long> output;
        readonly short[] block;
        int filled;
        long blocksIn, blocksOut;
        IMFTransform transform;
        TransformOutputInfo outputInfo;

        /// <param name="output">Packets with the number of their first sample</param>
        public AudioEncoder(int channels, int bitRate, Action<byte[], long> output)
        {
            this.channels = channels;
            this.output = output;
            block = new short[BlockLength * channels];
            MF.Start();
            transform = (IMFTransform)Activator.CreateInstance(Type.GetTypeFromCLSID(MF.AacEncoder));

            IMFMediaType raw = Describe(MF.Pcm);
            raw.SetUINT32(MF.BlockAlign, (uint)channels * 2);
            raw.SetUINT32(MF.BytesPerSecond, (uint)(Rate * channels * 2));
            MF.Check(transform.SetInputType(0, raw, 0));
            MF.Free(raw);
            // The encoder of Windows knows 96, 128, 160 and 192 kbit/s.
            IMFMediaType compressed = Describe(MF.Aac);
            compressed.SetUINT32(MF.BytesPerSecond, (uint)(Math.Max(96, Math.Min(192, (bitRate / 1000 + 16) / 32 * 32)) * 1000 / 8));
            MF.Check(transform.SetOutputType(0, compressed, 0));
            MF.Free(compressed);
            MF.Check(transform.GetOutputStreamInfo(0, out outputInfo));
            MF.Check(transform.ProcessMessage(MF.MessageBeginStreaming, IntPtr.Zero));
            MF.Check(transform.ProcessMessage(MF.MessageStartOfStream, IntPtr.Zero));
        }

        IMFMediaType Describe(Guid subtype)
        {
            IMFMediaType t = MF.MediaType(MF.Audio, subtype);
            t.SetUINT32(MF.BitsPerSample, 16);
            t.SetUINT32(MF.SampleRate, Rate);
            t.SetUINT32(MF.Channels, (uint)channels);
            return t;
        }

        /// <summary>AudioSpecificConfig: AAC LC, 48 kHz.</summary>
        public byte[] Configuration
        {
            get { return new byte[] { 0x11, (byte)(0x80 | channels << 3) }; }
        }

        public void Write(float[] samples, int frames)
        {
            int count = frames * channels;
            for (int i = 0; i < count; i++)
            {
                float v = samples[i] * 32767;
                block[filled++] = v >= 32767 ? short.MaxValue : v <= -32768 ? short.MinValue : float.IsNaN(v) ? (short)0 : (short)Math.Round(v);
                if (filled == block.Length) Encode();
            }
        }

        public void Finish()
        {
            if (filled > 0)
            {
                Array.Clear(block, filled, block.Length - filled);
                Encode();
            }
            // Decoders only give a block once they have its successor.
            Array.Clear(block, 0, block.Length);
            Encode();
            MF.Check(transform.ProcessMessage(MF.MessageDrain, IntPtr.Zero));
            while (Collect()) { }
        }

        void Encode()
        {
            filled = 0;
            IMFMediaBuffer buffer;
            MF.MFCreateMemoryBuffer((uint)block.Length * 2, out buffer);
            IntPtr data;
            uint most, length;
            buffer.Lock(out data, out most, out length);
            Marshal.Copy(block, 0, data, block.Length);
            buffer.Unlock();
            buffer.SetCurrentLength((uint)block.Length * 2);
            IMFSample sample;
            MF.MFCreateSample(out sample);
            sample.AddBuffer(buffer);
            MF.Free(buffer);
            sample.SetSampleTime((long)(blocksIn * BlockLength * MF.Second / Rate));
            sample.SetSampleDuration((long)(BlockLength * MF.Second / Rate));
            blocksIn++;
            try
            {
                int hr = transform.ProcessInput(0, sample, 0);
                if (hr == MF.NotAccepting)
                {
                    while (Collect()) { }
                    hr = transform.ProcessInput(0, sample, 0);
                }
                MF.Check(hr);
            }
            finally
            {
                MF.Free(sample);
            }
            while (Collect()) { }
        }

        bool Collect()
        {
            IMFSample sample;
            IMFMediaBuffer buffer;
            MF.MFCreateSample(out sample);
            MF.MFCreateMemoryBuffer(Math.Max(outputInfo.Size, 8192), out buffer);
            sample.AddBuffer(buffer);
            TransformOutput o = new TransformOutput();
            o.Sample = Marshal.GetIUnknownForObject(sample);
            try
            {
                uint status;
                int hr = transform.ProcessOutput(0, 1, ref o, out status);
                if (hr == MF.NeedMoreInput) return false;
                MF.Check(hr);
                IntPtr data;
                uint most, length;
                buffer.Lock(out data, out most, out length);
                byte[] packet = new byte[length];
                Marshal.Copy(data, packet, 0, (int)length);
                buffer.Unlock();
                if (length > 0) output(packet, blocksOut++ * BlockLength);
                return true;
            }
            finally
            {
                if (o.Events != IntPtr.Zero) Marshal.Release(o.Events);
                Marshal.Release(o.Sample);
                MF.Free(buffer);
                MF.Free(sample);
            }
        }

        public void Dispose()
        {
            MF.Free(transform);
            transform = null;
        }
    }
}
