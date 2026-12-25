using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Kadraj.App;

namespace Kadraj.Speech
{
    /// <summary>
    /// The ear in a process of its own ("Kadraj --listen"): it takes some hundred megabytes, and all of them are given back when
    /// it ends. It works with a low priority, so nobody's game gets slower, and if it should break down the editor goes on.
    /// It gets sound through its standard input and answers with words; it reads its model and nothing else.
    /// </summary>
    sealed class Listener : IDisposable
    {
        public const string Command = "--listen";
        /// <summary>Longer pieces are a mistake (samples).</summary>
        const int Most = 60 * Ear.Rate;

        readonly Process process;
        readonly BinaryWriter to;
        readonly BinaryReader from;
        readonly CancellationTokenRegistration stop;

        /// <param name="folder">That of the model</param>
        public Listener(string folder, CancellationToken cancel)
        {
            process = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, Command + " \"" + folder + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
            });
            to = new BinaryWriter(process.StandardInput.BaseStream);
            from = new BinaryReader(process.StandardOutput.BaseStream, Encoding.UTF8);
            stop = cancel.Register(Kill);
            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (InvalidOperationException) { }       // it has ended already, and Listen tells about that
            catch (System.ComponentModel.Win32Exception) { }
        }

        /// <summary>Throws an IOException if the other one is not there any more.</summary>
        public List<EarWord> Listen(float[] samples)
        {
            byte[] raw = new byte[samples.Length * 4];
            Buffer.BlockCopy(samples, 0, raw, 0, raw.Length);
            to.Write(samples.Length);
            to.Write(raw);
            to.Flush();
            List<EarWord> words = new List<EarWord>();
            for (int count = from.ReadInt32(); count > 0; count--) words.Add(new EarWord { Text = from.ReadString(), Start = from.ReadDouble(), End = from.ReadDouble() });
            return words;
        }

        void Kill()
        {
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }        // it is ending just now
        }

        /// <summary>It ends as soon as it hears nothing more.</summary>
        public void Dispose()
        {
            stop.Dispose();
            try
            {
                to.Close();
            }
            catch (IOException) { }
            if (!process.WaitForExit(3000)) Kill();
            from.Close();
            process.Dispose();
        }

        // ------------------------------------------------------------------ The other process

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern uint SetErrorMode(uint mode);

        /// <summary>For an MTA thread. Ends when nobody asks any more.</summary>
        public static int Run(string folder)
        {
            // If it breaks down nobody shall see a window about that.
            SetErrorMode(3);
            try
            {
                using (BinaryReader input = new BinaryReader(Console.OpenStandardInput()))
                using (BinaryWriter output = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput()), Encoding.UTF8))
                using (Ear ear = new Ear(folder))
                {
                    while (true)
                    {
                        int count;
                        try
                        {
                            count = input.ReadInt32();
                        }
                        catch (EndOfStreamException)
                        {
                            return 0;
                        }
                        if (count < 0 || count > Most) return 1;
                        byte[] raw = input.ReadBytes(count * 4);
                        if (raw.Length < count * 4) return 0;
                        float[] samples = new float[count];
                        Buffer.BlockCopy(raw, 0, samples, 0, raw.Length);
                        List<EarWord> words = ear.Listen(samples);
                        output.Write(words.Count);
                        foreach (EarWord w in words)
                        {
                            output.Write(w.Text);
                            output.Write(w.Start);
                            output.Write(w.End);
                        }
                        output.Flush();
                    }
                }
            }
            catch (IOException)
            {
                return 1;       // the other one has gone
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                return 1;
            }
        }
    }
}
