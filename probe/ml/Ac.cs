using System;
using System.Collections.Generic;
using System.Diagnostics;
using Windows.AI.MachineLearning;

/// <summary>Whether the Windows of this machine opens a model at all.</summary>
static class Ac
{
    static int Main(string[] a)
    {
        foreach (string file in a)
        {
            try
            {
                Stopwatch w = Stopwatch.StartNew();
                LearningModel m = LearningModel.LoadFromFilePath(System.IO.Path.GetFullPath(file));
                Console.WriteLine(file + ": read, " + w.ElapsedMilliseconds + " ms");
                foreach (ILearningModelFeatureDescriptor d in m.InputFeatures) Console.WriteLine("   in " + d.Name + " " + d.Kind);
                foreach (ILearningModelFeatureDescriptor d in m.OutputFeatures) Console.WriteLine("   out " + d.Name + " " + d.Kind);
                LearningModelSession s = new LearningModelSession(m, new LearningModelDevice(LearningModelDeviceKind.Cpu));
                Console.WriteLine("   ready, " + w.ElapsedMilliseconds + " ms");
            }
            catch (Exception e) { Console.WriteLine(file + ": " + e.GetType().Name + " " + e.HResult.ToString("x") + " " + e.Message.Trim()); }
        }
        return 0;
    }
}
