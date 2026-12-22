using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kadraj.Design;

namespace Kadraj.App
{
    /// <summary>
    /// What Kadraj needs from Windows, looked up before anything else. The "N" editions come without Media Foundation:
    /// without it nothing can be recorded or played, until the user has added it.
    /// </summary>
    static class Requirements
    {
        /// <summary>Version 2004, the first one that can leave the cursor out of a recording.</summary>
        const int MinimumBuild = 19041;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);

        static bool HasMediaFoundation
        {
            get
            {
                const uint onlySystemFolder = 0x800;
                foreach (string file in new[] { "mfplat.dll", "mfreadwrite.dll", "mf.dll" })
                    if (LoadLibraryExW(file, IntPtr.Zero, onlySystemFolder) == IntPtr.Zero) return false;
                return true;
            }
        }

        /// <summary>False = the user knows now what is missing, and Kadraj has nothing left to do.</summary>
        public static bool AreMet()
        {
            if (Environment.OSVersion.Version.Build < MinimumBuild)
            {
                TellAboutWindows();
                return false;
            }
            if (HasMediaFoundation) return true;
            if (WantsMediaFoundation())
            {
                try
                {
                    Process.Start("ms-settings:optionalfeatures");
                }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return false;
        }

        public static void TellAboutWindows()
        {
            KadrajApp.Create();
            Dialog.Present(null, Text.Get("Kadraj bu Windows'ta çalışmaz"), Welcome.AboutWindows, new[] { Text.Get("Tamam") });
        }

        public static bool WantsMediaFoundation()
        {
            KadrajApp.Create();
            return Dialog.Present(null, Text.Get("Windows'un video parçaları eksik"), Welcome.AboutMedia, new[] { Text.Get("Windows Ayarları"), Text.Get("Kapat") }) == 0;
        }
    }
}
