using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Kadraj.Speech;

/// <summary>dene.exe &lt;folder of the model&gt; &lt;folder with *.f32&gt; &lt;out.txt&gt;</summary>
static class Dene
{
    static int Main(string[] a)
    {
        try
        {
            Stopwatch w = Stopwatch.StartNew();
            Ear ear = new Ear(Path.GetFullPath(a[0]));
            Console.WriteLine("ready " + w.ElapsedMilliseconds + " ms");
            List<string> lines = new List<string>();
            double seconds = 0;
            w.Restart();
            foreach (string f in Directory.GetFiles(a[1], "*.f32").OrderBy(x => x, StringComparer.Ordinal))
            {
                byte[] b = File.ReadAllBytes(f);
                float[] x = new float[b.Length / 4];
                Buffer.BlockCopy(b, 0, x, 0, b.Length);
                seconds += x.Length / 16000.0;
                List<EarWord> heard = ear.Listen(x);
                lines.Add(Path.GetFileNameWithoutExtension(f) + "\t" + string.Join(" ", heard.Select(h => h.Text)) + "\t" + string.Join(" ", heard.Select(h => h.Start.ToString("0.00", CultureInfo.InvariantCulture))));
            }
            Console.WriteLine(seconds.ToString("0") + " s of sound in " + (w.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s = " + (seconds * 1000 / w.ElapsedMilliseconds).ToString("0.0") + " times as fast, memory " + Process.GetCurrentProcess().PeakWorkingSet64 / 1000000 + " MB");
            File.WriteAllLines(a[2], lines, new UTF8Encoding(false));
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
    }
}
