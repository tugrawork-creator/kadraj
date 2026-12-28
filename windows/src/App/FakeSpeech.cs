using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.App
{
    /// <summary>
    /// Recognition for tests: a small server on this computer that has a model to fetch, and an ear that knows what is said in a
    /// recording of the tests. It is as inexact as a real one, and complains if the sound is not where it should be.
    /// </summary>
    sealed class FakeSpeech : IDisposable
    {
        public enum Mood
        {
            Good,
            /// <summary>The connection ends in the middle.</summary>
            Broken,
            /// <summary>As long as it should be, but something else</summary>
            Wrong,
            /// <summary>It is not there.</summary>
            Gone,
            /// <summary>It says that it is somewhere else.</summary>
            Elsewhere,
            /// <summary>It always begins at the beginning.</summary>
            Stubborn,
            /// <summary>It never comes to an end.</summary>
            Slow
        }

        public sealed class Asked
        {
            public string Path, Agent;
            /// <summary>The first byte that was wanted</summary>
            public long From;
        }

        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly List<Asked> asked = new List<Asked>();
        readonly ManualResetEvent over = new ManualResetEvent(false);
        readonly byte[] packed;
        volatile TcpClient open;

        public Mood Mode;
        /// <summary>What is said in the recording, and when</summary>
        public List<SpokenWord> Words = new List<SpokenWord>();
        /// <summary>How inexact it is this time</summary>
        public int Seed = 4;
        /// <summary>It waits for this before it answers.</summary>
        public ManualResetEvent Until;
        /// <summary>It breaks down at this piece (0 = the first).</summary>
        public int BreaksAt = -1;
        /// <summary>How many pieces it has heard, and how many words were not in their sound</summary>
        public int Pieces, Silent;

        public FakeSpeech(params string[] languages)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS"))) throw new InvalidOperationException("KADRAJ_SETTINGS yok");
            packed = Pack();
            SpeechModel.Pretend(languages.Select(l => SpeechModel.Made(l, packed)).ToArray());
            SpeechModel.DeleteAll();
            Recognizer.Instead = Hear;
            listener.Start();
            listener.BeginAcceptTcpClient(Accept, null);
            Environment.SetEnvironmentVariable(SpeechModel.Variable, "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/");
        }

        public void Dispose()
        {
            over.Set();
            listener.Stop();
        }

        /// <summary>The connection that is open breaks off, as if the network had gone.</summary>
        public void Hang()
        {
            TcpClient c = open;
            c.LingerState = new LingerOption(true, 0);
            c.Client.Close();
        }

        public List<Asked> All { get { lock (asked) return new List<Asked>(asked); } }

        /// <summary>The files of a model, and two that nobody has asked for.</summary>
        static byte[] Pack()
        {
            Random r = new Random(5);
            using (MemoryStream all = new MemoryStream())
            {
                using (ZipArchive zip = new ZipArchive(all, ZipArchiveMode.Create, true))
                    foreach (string name in SpeechModel.Files.Concat(new[] { "fazla.exe", "../disari.txt" }))
                        using (Stream s = zip.CreateEntry(name).Open())
                        {
                            byte[] some = new byte[200000];
                            r.NextBytes(some);
                            s.Write(some, 0, some.Length);
                        }
                return all.ToArray();
            }
        }

        // ------------------------------------------------------------------ The server

        void Accept(IAsyncResult result)
        {
            TcpClient client;
            try
            {
                client = listener.EndAcceptTcpClient(result);
                listener.BeginAcceptTcpClient(Accept, null);
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            open = client;
            using (client)
                try
                {
                    using (NetworkStream s = client.GetStream()) Answer(s);
                }
                catch (IOException) { }                 // whoever asked has gone
                catch (ObjectDisposedException) { }
        }

        void Answer(Stream s)
        {
            Asked a = new Asked();
            StreamReader reader = new StreamReader(s, Encoding.ASCII);
            string line = reader.ReadLine();
            if (line == null) return;
            a.Path = line.Split(' ')[1];
            while (!string.IsNullOrEmpty(line = reader.ReadLine()))
            {
                if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) a.From = long.Parse(line.Substring(13).TrimEnd('-'));
                if (line.StartsWith("User-Agent: ", StringComparison.OrdinalIgnoreCase)) a.Agent = line.Substring(12);
            }
            lock (asked) asked.Add(a);
            if (Mode == Mood.Gone || Mode == Mood.Elsewhere)
            {
                Head(s, Mode == Mood.Gone ? "404 Not Found" : "302 Found\r\nLocation: http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/baska.zip", 0);
                return;
            }
            byte[] all = Mode == Mood.Wrong ? packed.Reverse().ToArray() : packed;
            int from = Mode == Mood.Stubborn ? 0 : (int)a.From, until = Mode == Mood.Broken || Mode == Mood.Slow ? Math.Min(all.Length, from + 300000) : all.Length;
            Head(s, from > 0 ? "206 Partial Content\r\nContent-Range: bytes " + from + "-" + (all.Length - 1) + "/" + all.Length : "200 OK", all.Length - from);
            if (Mode == Mood.Slow)
            {
                int half = (until - from) / 2;
                s.Write(all, from, half);
                over.WaitOne(300);
                s.Write(all, from + half, until - from - half);
                over.WaitOne(20000);
            }
            else s.Write(all, from, until - from);
        }

        static void Head(Stream s, string status, int length)
        {
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/octet-stream\r\nContent-Length: " + length + "\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
        }

        // ------------------------------------------------------------------ The ear

        List<EarWord> Hear(Tape tape, float[] samples, CancellationToken cancel)
        {
            int piece = Pieces++;
            ManualResetEvent until = Until;
            if (until != null) WaitHandle.WaitAny(new[] { until, cancel.WaitHandle }, 60000);
            cancel.ThrowIfCancellationRequested();
            if (piece == BreaksAt) throw new IOException("the other process has gone");
            List<SpokenWord> heard = SpeechTest.Recording.Heard(Words, Seed);
            List<EarWord> words = new List<EarWord>();
            // So much silence is before what is on the tape.
            double before = (samples.Length / (double)Ear.Rate - tape.Length * SpeechSound.Step) / 2;
            for (int i = 0; i < Words.Count; i++)
                foreach (Tape.Piece p in tape.Pieces)
                {
                    double start = p.Start * SpeechSound.Step, middle = Words[i].Middle;
                    if (middle < start || middle >= start + p.Count * SpeechSound.Step) continue;
                    double shift = before + p.At * SpeechSound.Step - start;
                    double loud = 0;
                    for (int k = (int)((Words[i].Start + shift) * Ear.Rate); k < (Words[i].End + shift) * Ear.Rate && k < samples.Length; k++) if (k >= 0) loud = Math.Max(loud, Math.Abs(samples[k]));
                    if (loud < 0.1) Silent++;
                    words.Add(new EarWord { Text = Words[i].Text, Start = Math.Max(0, heard[i].Start + shift), End = heard[i].End + shift });
                }
            return words;
        }
    }
}
