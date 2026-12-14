using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Export;
using Kadraj.Models;

namespace Kadraj.Claude
{
    /// <summary>
    /// Exports that go on by themselves. Programs that ask for something do not wait forever, so after a while they are
    /// told how far it is, and can ask again.
    /// </summary>
    sealed class Exports : IDisposable
    {
        /// <summary>Most programs give up after a minute (milliseconds).</summary>
        const int Patience = 45000;

        sealed class Job
        {
            public readonly CancellationTokenSource Cancel = new CancellationTokenSource();
            public Thread Thread;
            public volatile string Path, Problem;
            public double Progress;
            /// <summary>How many requests wait for it.</summary>
            public int Waiting;

            public bool IsDone { get { return Path != null || Problem != null; } }
        }

        readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>();
        /// <summary>The files that were promised to an export, in capital letters.</summary>
        readonly HashSet<string> taken = new HashSet<string>();

        /// <summary>A file that does not exist yet, and that none of the other exports is going to write.</summary>
        string FreeFile(string name, string extension)
        {
            string folder = Destination.Folder, path = Path.Combine(folder, name + extension);
            for (int i = 2; File.Exists(path) || taken.Contains(path.ToUpperInvariant()); i++) path = Path.Combine(folder, name + " (" + i + ")" + extension);
            taken.Add(path.ToUpperInvariant());
            return path;
        }

        /// <summary>Waits for the file, or tells how far it is. The same project and name mean the same export.</summary>
        /// <param name="project">With the wanted size, pictures per second and format in its export settings</param>
        public string Run(Project project, RecordingEvents events, string folder, string name, Action<double, string> progress, CancellationToken cancel)
        {
            string key = Versions.PrintOf(project) + name;
            Job job;
            lock (jobs)
            {
                // What has failed, or whose file is gone, is done anew.
                if (jobs.TryGetValue(key, out job) && (job.Problem != null || job.Path != null && !File.Exists(job.Path))) job = null;
                if (job == null)
                {
                    jobs[key] = job = new Job();
                    string destination = FreeFile(ExportPanel.FileName(name), project.Export.Format == ExportFormat.Gif ? ".gif" : ".mp4");
                    Begin(job, project, events, folder, destination);
                }
                job.Waiting++;
            }
            try
            {
                for (Stopwatch waited = Stopwatch.StartNew(); !job.IsDone && waited.ElapsedMilliseconds < Patience; Thread.Sleep(50))
                {
                    cancel.ThrowIfCancellationRequested();
                    progress(job.Progress, "Exporting");
                }
            }
            finally
            {
                // Nobody wants the file any more.
                lock (jobs) if (--job.Waiting == 0 && cancel.IsCancellationRequested) job.Cancel.Cancel();
            }
            if (job.Problem != null) throw new UserException(job.Problem);
            if (job.Path != null) return "The video is finished: " + job.Path + " (" + Arguments.Say(new FileInfo(job.Path).Length / 1e6, 1) + " MB)";
            return "Not finished yet: " + Arguments.Say(job.Progress * 100, 0) + " %. It goes on by itself. Call export_video again with the same arguments to go on waiting.";
        }

        static void Begin(Job job, Project project, RecordingEvents events, string folder, string destination)
        {
            job.Thread = new Thread(delegate()
            {
                try
                {
                    job.Path = Exporter.Run(project, events, folder, destination, delegate(double p) { job.Progress = p; }, job.Cancel.Token);
                }
                catch (OperationCanceledException)
                {
                    job.Problem = "The export was cancelled.";
                }
                catch (UserException e)
                {
                    job.Problem = e.Message;
                }
                catch (Exception e)
                {
                    CrashLog.Write(e);
                    job.Problem = "The export failed: " + e.Message;
                }
            });
            job.Thread.Name = "Export";
            job.Thread.SetApartmentState(ApartmentState.MTA);
            job.Thread.Start();
        }

        /// <summary>Ends what is under way. Returns once the unfinished files are gone, if that does not take too long.</summary>
        public void Dispose()
        {
            List<Job> all;
            lock (jobs) all = new List<Job>(jobs.Values);
            foreach (Job job in all) job.Cancel.Cancel();
            foreach (Job job in all) job.Thread.Join(4000);
        }
    }
}
