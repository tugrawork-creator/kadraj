using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kadraj.Media
{
    /// <summary>
    /// What a running recording has for the disk. That one can be busy for a second and more: with a game that loads, or with
    /// all that Windows has kept back for it. Neither the encoder nor the sound can wait for so long. So a thread of its own
    /// writes, in the order in which things come, and until then they lie in memory that comes from Windows and goes back
    /// there at once.
    /// </summary>
    sealed class DiskQueue
    {
        /// <summary>Some bytes of the film, and what the index says about them.</summary>
        sealed class Part
        {
            public IntPtr Film;
            public int Length;
            public byte[] Entry;
        }

        /// <summary>So many bytes may lie here. With more, whoever brings them waits after all: the game needs memory as well.</summary>
        const long Most = 200 << 20;

        /// <summary>For the automatic tests: comes before every part, and can take its time or throw as a full disk does.</summary>
        internal static Action Hindrance = delegate { };

        readonly Action<byte[], int> write;
        readonly Action<byte[]> note;
        readonly Queue<Part> parts = new Queue<Part>();
        readonly byte[] piece = new byte[1 << 20];
        readonly Thread thread;
        long bytes;
        bool isOver;
        Exception problem;

        /// <param name="write">Writes so many bytes into the film</param>
        /// <param name="note">Writes an entry into the index. Comes after the bytes that it is about</param>
        public DiskQueue(Action<byte[], int> write, Action<byte[]> note)
        {
            this.write = write;
            this.note = note;
            thread = new Thread(Work);
            thread.Name = "Disk";
            thread.IsBackground = true;
            // It has little to do, but a game may leave nothing for threads like all others.
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        /// <summary>Takes a copy. Throws what went wrong with an earlier part: nothing can follow that.</summary>
        /// <param name="entry">For the index; null = nothing</param>
        public void Add(byte[] film, int length, byte[] entry)
        {
            lock (parts)
            {
                while (bytes > Most && problem == null) Monitor.Wait(parts);
                Rethrow();
                Part p = new Part { Length = length, Entry = entry };
                if (length > 0)
                {
                    p.Film = Marshal.AllocHGlobal(length);
                    Marshal.Copy(film, 0, p.Film, length);
                }
                parts.Enqueue(p);
                bytes += length;
                Monitor.PulseAll(parts);
            }
        }

        /// <summary>Returns when everything is written. Throws what went wrong.</summary>
        public void Close()
        {
            lock (parts)
            {
                isOver = true;
                Monitor.PulseAll(parts);
            }
            thread.Join();
            lock (parts) Rethrow();
        }

        void Rethrow()
        {
            if (problem != null) throw new IOException(problem.Message, problem);
        }

        void Work()
        {
            while (true)
            {
                Part p;
                lock (parts)
                {
                    while (parts.Count == 0 && !isOver) Monitor.Wait(parts);
                    if (parts.Count == 0) return;
                    p = parts.Dequeue();
                }
                Exception e = problem == null ? Write(p) : null;
                if (p.Length > 0) Marshal.FreeHGlobal(p.Film);
                lock (parts)
                {
                    problem = problem ?? e;
                    bytes -= p.Length;
                    Monitor.PulseAll(parts);
                }
            }
        }

        Exception Write(Part p)
        {
            try
            {
                Hindrance();
                for (int at = 0; at < p.Length; at += piece.Length)
                {
                    int size = Math.Min(piece.Length, p.Length - at);
                    Marshal.Copy(IntPtr.Add(p.Film, at), piece, 0, size);
                    write(piece, size);
                }
                if (p.Entry != null) note(p.Entry);
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }
    }
}
