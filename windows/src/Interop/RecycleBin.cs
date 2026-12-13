using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Kadraj.Interop
{
    /// <summary>
    /// The recycle bin of Windows. What it cannot take, because there is none on a network drive or because it is too
    /// small, Windows would delete for good without a word. Here it stays where it is.
    /// </summary>
    static class RecycleBin
    {
        /// <summary>
        /// Only for tests, which use a library of their own: their leftovers do not belong in the user's recycle bin; and as if
        /// there was none.
        /// </summary>
        public static bool IsBypassed, IsMissing;

        /// <summary>Whether a folder or a file could be brought back after it was deleted.</summary>
        public static bool Takes(string folder)
        {
            return !IsOnStick(folder) && SizeOf(folder) <= Capacity(folder) && Run(folder, true);
        }

        /// <summary>Moves a folder or a file there, without asking. False if it is still where it was.</summary>
        public static bool Move(string folder)
        {
            if (IsMissing) return false;
            if (IsBypassed)
            {
                if (File.Exists(folder)) File.Delete(folder);
                else Directory.Delete(folder, true);
                return true;
            }
            return Takes(folder) && Run(folder, false);
        }

        /// <summary>USB sticks and memory cards have no bin.</summary>
        static bool IsOnStick(string folder)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(folder));
            return root.Length == 3 && new DriveInfo(root).DriveType == DriveType.Removable;
        }

        // ------------------------------------------------------------------ Size

        static long SizeOf(string folder)
        {
            long size = 0;
            try
            {
                if (File.Exists(folder)) return new FileInfo(folder).Length;
                foreach (FileInfo f in new DirectoryInfo(folder).GetFiles("*", SearchOption.AllDirectories)) size += f.Length;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return size;
        }

        /// <summary>In bytes. Windows does not tell in advance that something is larger.</summary>
        static long Capacity(string folder)
        {
            const long megabyte = 1 << 20, gigabyte = 1 << 30;
            string path = SettingsOf(folder);
            using (RegistryKey key = path != null ? Registry.CurrentUser.OpenSubKey(path) : null)
            {
                object limit = key != null ? key.GetValue("MaxCapacity") : null, isOff = key != null ? key.GetValue("NukeOnDelete") : null;
                if (isOff is int && (int)isOff != 0) return -1;
                if (limit is int) return (uint)(int)limit * megabyte;
            }
            // What Windows begins with: a tenth of the first 40 GB of the drive and a twentieth of the rest.
            long total = Desktop.DriveSize(Path.GetPathRoot(Path.GetFullPath(folder)));
            return total < 0 ? long.MaxValue : Math.Min(total, 40 * gigabyte) / 10 + Math.Max(0, total - 40 * gigabyte) / 20;
        }

        /// <summary>Where Windows keeps what the user has chosen for the bin of this drive; null = there is none.</summary>
        internal static string SettingsOf(string folder)
        {
            StringBuilder volume = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(Path.GetFullPath(folder)), volume, volume.Capacity)) return null;
            string name = volume.ToString();            // \\?\Volume{...}\
            return @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + name.Substring(name.IndexOf('{')).TrimEnd('\\');
        }

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder volume, int length);

        // ------------------------------------------------------------------ Windows' own file operations

        static bool Run(string folder, bool onlyAsks)
        {
            bool isFine = false;
            Thread thread = new Thread(delegate() { isFine = Perform(folder, onlyAsks); });
            thread.SetApartmentState(ApartmentState.STA);       // IFileOperation knows nothing else
            thread.Start();
            thread.Join();
            return isFine;
        }

        static bool Perform(string folder, bool onlyAsks)
        {
            IShellItem item;
            if (SHCreateItemFromParsingName(Path.GetFullPath(folder), IntPtr.Zero, typeof(IShellItem).GUID, out item) < 0) return false;
            IFileOperation operation = (IFileOperation)new FileOperation();
            try
            {
                const uint silent = 4, noConfirmation = 0x10, allowUndo = 0x40, noErrors = 0x400, recycle = 0x80000;
                Watcher watcher = new Watcher(onlyAsks);
                if (operation.SetOperationFlags(silent | noConfirmation | allowUndo | noErrors | recycle) < 0 || operation.DeleteItem(item, watcher) < 0) return false;
                int result = operation.PerformOperations();
                return onlyAsks ? watcher.CanRecycle : result >= 0 && watcher.HasRecycled;
            }
            finally
            {
                Marshal.ReleaseComObject(operation);
                Marshal.ReleaseComObject(item);
            }
        }

        /// <summary>Hears what Windows is about to do with the folder, and stops it if that would be for good.</summary>
        sealed class Watcher : IFileOperationProgressSink
        {
            readonly bool onlyAsks;
            public bool CanRecycle, HasRecycled;

            public Watcher(bool onlyAsks)
            {
                this.onlyAsks = onlyAsks;
            }

            public int PreDeleteItem(uint flags, IntPtr item)
            {
                const uint recycleIfPossible = 0x80;
                const int abort = unchecked((int)0x80004004);
                CanRecycle = (flags & recycleIfPossible) != 0;
                return CanRecycle && !onlyAsks ? 0 : abort;
            }

            public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr inBin)
            {
                HasRecycled = result >= 0 && inBin != IntPtr.Zero;
                return 0;
            }

            public int StartOperations() { return 0; }
            public int FinishOperations(int result) { return 0; }
            public int PreRenameItem(uint flags, IntPtr item, IntPtr name) { return 0; }
            public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr made) { return 0; }
            public int PreMoveItem(uint flags, IntPtr item, IntPtr to, IntPtr name) { return 0; }
            public int PostMoveItem(uint flags, IntPtr item, IntPtr to, IntPtr name, int result, IntPtr made) { return 0; }
            public int PreCopyItem(uint flags, IntPtr item, IntPtr to, IntPtr name) { return 0; }
            public int PostCopyItem(uint flags, IntPtr item, IntPtr to, IntPtr name, int result, IntPtr made) { return 0; }
            public int PreNewItem(uint flags, IntPtr to, IntPtr name) { return 0; }
            public int PostNewItem(uint flags, IntPtr to, IntPtr name, IntPtr template, uint attributes, int result, IntPtr made) { return 0; }
            public int UpdateProgress(uint total, uint done) { return 0; }
            public int ResetTimer() { return 0; }
            public int PauseTimer() { return 0; }
            public int ResumeTimer() { return 0; }
        }

        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IShellItem item);

        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
        class FileOperation { }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void _VtblGap1_2();
            [PreserveSig] int SetOperationFlags(uint flags);
            void _VtblGap2_12();
            [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink sink);
            void _VtblGap3_2();
            [PreserveSig] int PerformOperations();
        }

        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
            [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr made);
            [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr to, IntPtr name);
            [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr to, IntPtr name, int result, IntPtr made);
            [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr to, IntPtr name);
            [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr to, IntPtr name, int result, IntPtr made);
            [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
            [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr inBin);
            [PreserveSig] int PreNewItem(uint flags, IntPtr to, IntPtr name);
            [PreserveSig] int PostNewItem(uint flags, IntPtr to, IntPtr name, IntPtr template, uint attributes, int result, IntPtr made);
            [PreserveSig] int UpdateProgress(uint total, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }
    }
}
