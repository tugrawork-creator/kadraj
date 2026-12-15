using System;
using System.Collections.Generic;

namespace Kadraj.Capture
{
    /// <summary>
    /// The last part of one track of a running recording: compressed, and only in memory. The oldest goes as soon as it is
    /// older than wanted, or when there is no more room. Any thread.
    /// </summary>
    sealed class Backlog
    {
        /// <summary>Memory that many pieces share and that is used again and again: no work for the garbage collector.</summary>
        internal sealed class Block
        {
            public readonly byte[] Bytes;
            public int Filled;
            /// <summary>How many pieces in it are part of the backlog, and how many are being read.</summary>
            public int Users;

            public Block(int size)
            {
                Bytes = new byte[size];
            }
        }

        /// <summary>A compressed picture or a block of sound.</summary>
        public struct Piece
        {
            internal Block Block;
            public int Offset, Length;
            /// <summary>Grows from piece to piece. In what unit is up to the owner.</summary>
            public long Time;
            /// <summary>Does not need the pieces before it.</summary>
            public bool IsKey;

            public byte[] Bytes { get { return Block.Bytes; } }
        }

        readonly object sync = new object();
        readonly long length, most;
        readonly int blockSize;
        readonly Queue<Piece> pieces = new Queue<Piece>();
        /// <summary>The times of all key pieces but the one at the front. The backlog always begins with a key piece.</summary>
        readonly Queue<long> keys = new Queue<long>();
        readonly Stack<Block> free = new Stack<Block>();
        Block current;
        long bytes, newest = -1;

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

        public void Add(byte[] data, long time, bool isKey)
        {
            lock (sync)
            {
                newest = time;
                if (pieces.Count == 0 && !isKey) return;
                if (current == null || current.Filled + data.Length > current.Bytes.Length)
                {
                    Block full = current;
                    current = Room(data.Length);
                    if (full != null && full.Users == 0) Recycle(full);
                }
                Buffer.BlockCopy(data, 0, current.Bytes, current.Filled, data.Length);
                if (isKey && pieces.Count > 0) keys.Enqueue(time);
                pieces.Enqueue(new Piece { Block = current, Offset = current.Filled, Length = data.Length, Time = time, IsKey = isKey });
                current.Filled += data.Length;
                current.Users++;
                bytes += data.Length;
                while (keys.Count > 0 && (keys.Peek() <= time - length || bytes > most)) DropUntil(keys.Dequeue());
                // Without any key piece in it, it would grow for ever.
                if (bytes > most && pieces.Count > 1) DropUntil(long.MaxValue);
            }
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
            if (b.Bytes.Length == blockSize) free.Push(b);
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
    }
}
