using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Kadraj.App
{
    /// <summary>
    /// Kadraj as it comes from the Microsoft Store: in a package that Windows installs, updates and removes, so Kadraj leaves
    /// all of that alone there. It is the very same Kadraj.exe, which has to find out at run time where it was started from.
    ///
    /// Windows leads what such a program writes into AppData to a folder of the package. Kadraj does not notice it, but other
    /// programs look in vain for a file where Kadraj says that it is. What is meant for them belongs into TemporaryFolder.
    /// </summary>
    static class StorePackage
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetCurrentPackagePath(ref int length, StringBuilder path);

        delegate int Question(ref int length, StringBuilder answer);

        /// <summary>For the automatic tests: the name of a package that Kadraj is to believe itself in.</summary>
        internal static string Pretended;

        static readonly string family = Find();

        /// <summary>The name of the package, the same in every version of it; null if this Kadraj is not from the Store.</summary>
        public static string Family { get { return Pretended ?? family; } }
        public static bool IsOurs { get { return Family != null; } }

        /// <summary>
        /// A program that was started by one from the Store counts as a part of that package: the Claude app comes from there and
        /// starts "Kadraj mcp". It is our package only if this file lies in it.
        /// </summary>
        static string Find()
        {
            try
            {
                string name = Ask(GetCurrentPackageFamilyName), folder = Ask(GetCurrentPackagePath);
                if (name == null || folder == null) return null;
                string own = Path.GetFullPath(Setup.OwnFile);
                return own.StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? name : null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;            // Windows 7; Requirements tells that it is too old
            }
        }

        static string Ask(Question question)
        {
            const int enough = 0, tooShort = 122;
            int length = 0;
            if (question(ref length, null) != tooShort) return null;        // it is in no package
            StringBuilder answer = new StringBuilder(length);
            return question(ref length, answer) == enough ? answer.ToString() : null;
        }

        /// <summary>
        /// How other programs start the Kadraj of the Store, below the local AppData folder. Its own file moves to another folder
        /// with every update. Windows puts this one there, and whoever wants can switch it off in the settings of Windows.
        /// </summary>
        public const string Alias = @"Microsoft\WindowsApps\Kadraj.exe";

        static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        public static string AliasFile { get { return Path.Combine(Local, Alias); } }

        /// <summary>For files that other programs are to find. Windows empties it when it needs room.</summary>
        public static string TemporaryFolder
        {
            get { return family == null ? Path.GetTempPath() : Path.Combine(Local, "Packages", family, "TempState"); }
        }
    }
}
