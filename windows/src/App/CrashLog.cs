using System;
using System.IO;

namespace Kadraj.App
{
    /// <summary>
    /// Notes unexpected errors in %LOCALAPPDATA%\Kadraj\log.txt, so that they can be looked into. Nothing is sent
    /// anywhere, and nothing about recordings is in it. Tests have their own, beside their settings.
    /// </summary>
    static class CrashLog
    {
        const int MaximumBytes = 500000;
        /// <summary>One run of Kadraj writes no more than this, whatever goes wrong again and again.</summary>
        const int MaximumEntries = 100;
        static readonly object sync = new object();
        static int count;

        public static string FileName
        {
            get
            {
                string settings = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
                return Path.Combine(!string.IsNullOrEmpty(settings) ? Path.GetDirectoryName(Path.GetFullPath(settings))
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadraj"), "log.txt");
            }
        }

        /// <summary>From any thread.</summary>
        public static void Write(Exception e)
        {
            lock (sync)
            {
                if (++count > MaximumEntries) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                    FileInfo f = new FileInfo(FileName);
                    if (f.Exists && f.Length > MaximumBytes) f.Delete();
                    File.AppendAllText(FileName, DateTime.Now.ToString("s") + " Kadraj " + UpdateChecker.CurrentVersion + ", Windows " + Environment.OSVersion.Version + "\r\n" + e + "\r\n\r\n");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
