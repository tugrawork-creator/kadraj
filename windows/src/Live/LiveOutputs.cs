using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Media;

namespace Kadraj.Live
{
    /// <summary>How the stream to one service goes.</summary>
    sealed class LivePart
    {
        /// <summary>Of the service, for the user.</summary>
        public string Name = "";
        public LiveState State;
        public string Problem;
        /// <summary>So many pictures did not go out in time.</summary>
        public int Dropped;
    }

    /// <summary>
    /// One stream for several services at once: the pictures are drawn and encoded once, and everybody gets the same. Each has a
    /// connection of its own, so one that is slow, refuses the key or goes away leaves the others alone.
    /// </summary>
    sealed class LiveOutputs : IDisposable
    {
        readonly string[] names;
        readonly LiveOutput[] outputs;

        /// <param name="targets">Checked: their addresses can be read (RtmpAddress.Parse throws FormatException).</param>
        public LiveOutputs(IList<LiveTarget> targets, LiveSettings settings, byte[] audioConfiguration)
        {
            RtmpAddress[] addresses = targets.Select(t => RtmpAddress.Parse(t.Url)).ToArray();
            names = targets.Select(t => t.Name).ToArray();
            outputs = new LiveOutput[addresses.Length];
            for (int i = 0; i < outputs.Length; i++) outputs[i] = new LiveOutput(addresses[i], targets[i].Key, settings, audioConfiguration);
        }

        public void AddVideo(Packet p)
        {
            foreach (LiveOutput o in outputs) o.AddVideo(p);
        }

        public void AddAudio(byte[] data, long firstSample)
        {
            foreach (LiveOutput o in outputs) o.AddAudio(data, firstSample);
        }

        /// <summary>
        /// One of them needs a key picture to go on. One that is not connected has to wait: key pictures cost much, and the others
        /// would get worse pictures for as long as it cannot be reached.
        /// </summary>
        public bool WantsKey { get { return outputs.Any(o => o.State == LiveState.Live && o.WantsKey); } }
        public long BytesSent { get { return outputs.Sum(o => o.BytesSent); } }
        /// <summary>Of the service that misses the most</summary>
        public int DroppedPictures { get { return outputs.Max(o => o.DroppedPictures); } }
        /// <summary>How far the slowest lags behind the encoders, ms.</summary>
        public long Behind { get { return outputs.Max(o => o.Behind); } }
        public int Reconnects { get { return outputs.Sum(o => o.Reconnects); } }
        /// <summary>At least one service took the stream at least once.</summary>
        public bool Began { get { return outputs.Any(o => o.Began); } }
        public LiveState State { get { return Of(outputs.Select(o => o.State)); } }

        public LivePart[] Parts
        {
            get
            {
                LivePart[] all = new LivePart[outputs.Length];
                for (int i = 0; i < all.Length; i++) all[i] = new LivePart { Name = names[i], State = outputs[i].State, Problem = outputs[i].Problem, Dropped = outputs[i].DroppedPictures };
                return all;
            }
        }

        /// <summary>What is wrong, with the name of the service if there are several; null: nothing.</summary>
        public string Problem { get { return Told(outputs.Select(o => o.Problem)); } }

        /// <summary>Which of them did not go on to the end, or did not begin; null: all went well.</summary>
        public string Failure
        {
            get { return Told(outputs.Select(o => o.State == LiveState.Failed || !o.Began ? o.Problem ?? (o.Began ? null : Text.Get("Servise bağlanılamadı.")) : null)); }
        }

        /// <summary>Somebody has it to the end, although others may not.</summary>
        public bool GoesOn { get { return outputs.Any(o => o.State != LiveState.Failed && o.Began); } }

        string Told(IEnumerable<string> problems)
        {
            string[] all = problems.Select((p, i) => p == null ? null : outputs.Length == 1 ? p : names[i] + ": " + p).Where(p => p != null).ToArray();
            return all.Length == 0 ? null : string.Join("\n", all);
        }

        /// <summary>On air as long as anybody has it.</summary>
        public static LiveState Of(IEnumerable<LiveState> states)
        {
            LiveState[] all = states.ToArray();
            foreach (LiveState s in new[] { LiveState.Live, LiveState.Reconnecting, LiveState.Connecting, LiveState.Ended }) if (Array.IndexOf(all, s) >= 0) return s;
            return LiveState.Failed;
        }

        /// <summary>Says goodbye to all of them at the same time: each may take a few seconds.</summary>
        public void Finish()
        {
            Task.WaitAll(outputs.Where(o => o != null).Select(o => Task.Run((Action)o.Finish)).ToArray());
        }

        public void Dispose()
        {
            Finish();
        }
    }
}
