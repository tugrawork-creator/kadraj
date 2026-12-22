using System.Collections.Generic;
using System.Diagnostics;
using Kadraj.Design;

namespace Kadraj.Interop
{
    /// <summary>
    /// What Kadraj opens outside of itself: folders, films, pages in the browser and in the settings of Windows, the Claude app. All
    /// of it goes through here. A test must not do that: somebody may be working on this computer.
    /// </summary>
    static class Outside
    {
        /// <summary>What a test would have opened</summary>
        public static readonly List<string> Opened = new List<string>();

        /// <param name="what">A file, a folder or an address. Whatever the user has for it opens it; Win32Exception if there is nothing.</param>
        public static void Open(string what)
        {
            Open(new ProcessStartInfo(what));
        }

        public static void Open(ProcessStartInfo program)
        {
            if (KadrajWindow.IsTest)
            {
                Opened.Add((program.FileName + " " + program.Arguments).Trim());
                return;
            }
            // Null if a program that is already running has taken it.
            using (Process.Start(program)) { }
        }
    }
}
