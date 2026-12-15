using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Kadraj.Capture
{
    /// <summary>
    /// The last part of one track of a running recording: compressed, and only in memory. The oldest goes as soon as it is
    /// older than wanted, or when there is no more room. Any thread.
    /// </summary>
    sealed class Backlog : IDisposable
    {
        /// <summary>
        /// Memory that many pieces share and that is used again and again. It comes from Windows and goes back there at
        /// once: the garbage collector would take its time, and the game beside it needs all there is.
        /// </summary>
        internal sealed class Block
        {
            public readonly int Size;
            public int Filled;
            /// <summary>How many pieces in it are part of the backlog, and how many are being read.</summary>
            public int Users;
            IntPtr start;

            public Block(int size)
            {
                Size = size;
                start = Marshal.AllocHGlobal(size);
            }

            ~Block()
            {
                Free();
            }

            public IntPtr At(int offset)
            {
                return IntPtr.Add(start, offset);
            }

            public void Free()
            {
                if (start == IntPtr.Zero) return;
                Marshal.FreeHGlobal(start);
                start = IntPtr.Zero;
                GC.SuppressFinalize(this);
            }
        }

        /// <summary>A compressed picture or a block of sound.</summary>
        public struct Piece
        {
            internal Block Block;
            internal int Offset;
            public int Length;
            /// <summary>Grows from piece to piece. In what unit is up to the owner.</summary>
            public long Time;
            /// <summary>Does not need the pieces before it.</summary>
            public bool IsKey;

            /// <summary>Only between Take and Release.</summary>
            public void CopyTo(byte[] to)
            {
                Marshal.Copy(Block.At(Offset), to, 0, Length);
            }
        }

        /// <summary>So many blocks wait for what comes next. Windows gets the others back.</summary>
        const int MostFree = 8;

        readonly object sync = new object();
        readonly long length, most;
        readonly int blockSize;
        readonly Queue<Piece> pieces = new Queue<Piece>();
        /// <summary>The times of all key pieces but the one at the front. The backlog always begins with a key piece.</summary>
        readonly Queue<long> keys = new Queue<long>();
        readonly Stack<Block> free = new Stack<Block>();
        Block current;
        long bytes, newest = -1;
        /// <summary>How many want everything to stay, see Hold.</summary>
        int holders;
        bool closed;

        /// <param name="length">How much is kept, in the unit of the times. It is a little more: from one key piece to the next.</param>
        /// <param name="most">Bytes</param>
        public Backlog(long length, long most, int blockSize)
        {
            this.length = length;
            this.most = most;
            this.blockSize = blockSize;
        }

        /// <summary>The time of the last piece; -1 = there was none yet.</summary>
        public long Newest { get { lock (sync) return newest; } }

        /// <summary>How much of it there is, in the unit of the times.</summary>
        public long Span { get { lock (sync) return pieces.Count > 0 ? newest - pieces.Peek().Time : 0; } }

        /// <param name="size">How much of the data counts; the rest of it is something else.</param>
        public void Add(byte[] data, int size, long time, bool isKey)
        {
            lock (sync)
            {
                if (closed) return;
                newest = time;
                if (pieces.Count == 0 && !isKey) return;
                if (current == null || current.Filled + size > current.Size)
                {
                    Block full = current;
                    current = Room(size);
                    if (full != null && full.Users == 0) Recycle(full);
                }
                Marshal.Copy(data, 0, current.At(current.Filled), size);
                if (isKey && pieces.Count > 0) keys.Enqueue(time);
                pieces.Enqueue(new Piece { Block = current, Offset = current.Filled, Length = size, Time = time, IsKey = isKey });
                current.Filled += size;
                current.Users++;
                bytes += size;
                // Held: nothing goes because of its age. But a disk that does not answer must not cost all memory.
                long limit = holders > 0 ? 2 * most : most;
                while (keys.Count > 0 && (holders == 0 && keys.Peek() <= time - length || bytes > limit)) DropUntil(keys.Dequeue());
                // Without any key piece in it, it would grow for ever.
                if (bytes > limit && pieces.Count > 1) DropUntil(long.MaxValue);
            }
        }

        /// <summary>
        /// Everything stays until LetGo, even if it gets too old or too much meanwhile: somebody is going to take it, but
        /// cannot do it yet. Several can want that at the same time.
        /// </summary>
        public void Hold()
        {
            lock (sync) holders++;
        }

        public void LetGo()
        {
            lock (sync) holders--;
        }

        Block Room(int size)
        {
            if (free.Count > 0 && size <= blockSize) return free.Pop();
            try
            {
                return new Block(Math.Max(blockSize, size));
            }
            catch (OutOfMemoryException)
            {
                // A large game needs all there is. Better fewer seconds than none: the oldest make room.
                while (free.Count == 0 && keys.Count > 0) DropUntil(keys.Dequeue());
                if (free.Count == 0 || size > blockSize) throw;
                return free.Pop();
            }
        }

        void DropUntil(long time)
        {
            while (pieces.Count > 0 && pieces.Peek().Time < time)
            {
                Piece p = pieces.Dequeue();
                bytes -= p.Length;
                Leave(p.Block);
            }
        }

        void Leave(Block b)
        {
            if (--b.Users == 0 && b != current) Recycle(b);
        }

        void Recycle(Block b)
        {
            b.Filled = 0;
            if (closed || b.Size != blockSize || free.Count >= MostFree) b.Free();
            else free.Push(b);
        }

        /// <summary>The time of the last key piece at or before a moment; of the first one if all come later; -1 = there is nothing.</summary>
        public long KeyBefore(long time)
        {
            lock (sync)
            {
                if (pieces.Count == 0) return -1;
                long found = pieces.Peek().Time;
                foreach (long k in keys)
                {
                    if (k > time) break;
                    found = k;
                }
                return found;
            }
        }

        /// <summary>
        /// The pieces from the first key piece at or after a moment until before another. They stay where they are until
        /// Release, while the backlog goes on.
        /// </summary>
        public List<Piece> Take(long from, long until)
        {
            List<Piece> taken = new List<Piece>();
            lock (sync)
                foreach (Piece p in pieces)
                {
                    if (p.Time >= until) break;
                    if (taken.Count == 0 && (p.Time < from || !p.IsKey)) continue;
                    p.Block.Users++;
                    taken.Add(p);
                }
            return taken;
        }

        public void Release(List<Piece> taken)
        {
            lock (sync) foreach (Piece p in taken) Leave(p.Block);
            taken.Clear();
        }

        /// <summary>Windows gets all of the memory back at once. What somebody still reads follows when they release it.</summary>
        public void Dispose()
        {
            lock (sync)
            {
                if (closed) return;
                closed = true;
                Block last = current;
                current = null;
                if (last != null && last.Users == 0) last.Free();
                DropUntil(long.MaxValue);
                keys.Clear();
                while (free.Count > 0) free.Pop().Free();
            }
        }
    }
}
