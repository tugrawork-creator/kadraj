using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;
using Microsoft.Win32.SafeHandles;
using STATSTG = System.Runtime.InteropServices.ComTypes.STATSTG;

namespace Kadraj.Media
{
    /// <summary>
    /// An MP4 or MOV file whose edit lists Windows does not get to see. They say at which of its samples a track begins, and
    /// every version of Windows makes something else of that: one ignores it, one follows it, one shifts everything the
    /// other way. Mp4Info knows what they say, and the readers do the rest themselves.
    /// </summary>
    sealed class FilmStream : IByteSource, IDisposable
    {
        const int EndOfFile = 38, NotThere = unchecked((int)0x80004001), Failed = unchecked((int)0x80004005);

        readonly FileStream file;
        /// <summary>Instead of a file: the whole film</summary>
        readonly byte[] bytes;
        readonly SafeFileHandle handle;
        readonly List<KeyValuePair<long, byte[]>> changes;
        readonly long length;
        long place;
        bool isClosed;

        FilmStream(string path, List<KeyValuePair<long, byte[]>> changes)
        {
            this.changes = changes;
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            handle = file.SafeFileHandle;
            length = file.Length;
        }

        FilmStream(byte[] film, List<KeyValuePair<long, byte[]>> changes)
        {
            this.changes = changes;
            bytes = film;
            length = film.Length;
        }

        /// <summary>Opens any film or sound file. Returns what Windows says about it.</summary>
        /// <param name="stream">Has to be disposed after the reader; null = there is none</param>
        /// <param name="film">Instead of the path: the film itself</param>
        public static int Open(string path, Mp4Info info, IMFAttributes attributes, out IMFSourceReader reader, out FilmStream stream, byte[] film = null)
        {
            stream = null;
            if (film == null && info.Changes.Count == 0) return MF.MFCreateSourceReaderFromURL(path, attributes, out reader);
            reader = null;
            object bytes = null;
            int result;
            try
            {
                stream = film != null ? new FilmStream(film, info.Changes) : new FilmStream(path, info.Changes);
                result = MF.MFCreateMFByteStreamOnStream(stream, out bytes);
                if (result >= 0)
                {
                    ((IMFAttributes)bytes).SetString(MF.ContentType, "video/mp4");
                    result = MF.MFCreateSourceReaderFromByteStream((IMFByteStream)bytes, attributes, out reader);
                }
            }
            catch (IOException e)
            {
                result = Marshal.GetHRForException(e);
            }
            catch (UnauthorizedAccessException e)
            {
                result = Marshal.GetHRForException(e);
            }
            MF.Free(bytes);
            if (result < 0 && stream != null)
            {
                stream.Dispose();
                stream = null;
            }
            return result;
        }

        /// <summary>From now on nothing holds the file any more.</summary>
        public void Dispose()
        {
            lock (changes)
            {
                isClosed = true;
                if (file != null) file.Dispose();
            }
        }

        // On threads of Media Foundation

        unsafe int IByteSource.Read(IntPtr to, int count, IntPtr read)
        {
            int done = 0;
            lock (changes)
            {
                if (isClosed) return Failed;
                if (bytes != null)
                {
                    done = (int)Math.Max(0, Math.Min(count, length - place));
                    if (done > 0) Marshal.Copy(bytes, (int)place, to, done);
                }
                else if (place < length && count > 0)
                {
                    NativeOverlapped at = new NativeOverlapped();
                    at.OffsetLow = (int)place;
                    at.OffsetHigh = (int)(place >> 32);
                    if (!ReadFile(handle, to, count, out done, ref at))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error != EndOfFile) return unchecked((int)0x80070000) | error;
                    }
                }
                foreach (KeyValuePair<long, byte[]> change in changes)
                {
                    for (int i = 0; i < change.Value.Length; i++)
                    {
                        long at = change.Key + i - place;
                        if (at >= 0 && at < done) ((byte*)to)[at] = change.Value[i];
                    }
                }
                place += done;
            }
            if (read != IntPtr.Zero) Marshal.WriteInt32(read, done);
            return 0;
        }

        int IByteSource.Seek(long move, int origin, IntPtr to)
        {
            lock (changes)
            {
                long target = move + (origin == 1 ? place : origin == 2 ? length : 0);
                if (target < 0) return Failed;
                place = target;
                if (to != IntPtr.Zero) Marshal.WriteInt64(to, place);
            }
            return 0;
        }

        int IByteSource.Stat(out STATSTG about, int flags)
        {
            about = new STATSTG();
            about.type = 2;
            about.cbSize = length;
            return 0;
        }

        int IByteSource.Write(IntPtr from, int count, IntPtr written) { return NotThere; }
        int IByteSource.SetSize(long size) { return NotThere; }
        int IByteSource.CopyTo(IntPtr stream, long count, IntPtr read, IntPtr written) { return NotThere; }
        int IByteSource.Commit(int flags) { return 0; }
        int IByteSource.Revert() { return NotThere; }
        int IByteSource.LockRegion(long at, long count, int kind) { return NotThere; }
        int IByteSource.UnlockRegion(long at, long count, int kind) { return NotThere; }

        int IByteSource.Clone(out IntPtr stream)
        {
            stream = IntPtr.Zero;
            return NotThere;
        }

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ReadFile(SafeFileHandle file, IntPtr to, int count, out int done, ref NativeOverlapped at);
    }
}
