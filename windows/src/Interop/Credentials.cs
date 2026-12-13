using System;
using System.Runtime.InteropServices;

namespace Kadraj.Interop
{
    /// <summary>
    /// Windows' store for passwords ("Credential Manager"): encrypted, for this user on this computer only.
    /// </summary>
    static class Credentials
    {
        const int Generic = 1, ThisComputer = 2, NotFound = 1168;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Credential
        {
            public int Flags, Type;
            public string Target, Comment;
            public long LastWritten;
            public int Size;
            public IntPtr Data;
            public int Persist, AttributeCount;
            public IntPtr Attributes;
            public string Alias, UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref Credential credential, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, int type, int flags);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        static extern void CredFree(IntPtr credential);

        /// <summary>Throws Win32Exception.</summary>
        public static void Write(string target, string user, string secret)
        {
            byte[] data = System.Text.Encoding.UTF8.GetBytes(secret);
            GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                Credential c = new Credential { Type = Generic, Target = target, UserName = user, Persist = ThisComputer, Size = data.Length, Data = pin.AddrOfPinnedObject() };
                if (!CredWrite(ref c, 0)) throw new System.ComponentModel.Win32Exception();
            }
            finally
            {
                Array.Clear(data, 0, data.Length);
                pin.Free();
            }
        }

        /// <summary>Null when there is nothing under this name.</summary>
        public static string Read(string target)
        {
            IntPtr p;
            if (!CredRead(target, Generic, 0, out p)) return null;
            try
            {
                Credential c = (Credential)Marshal.PtrToStructure(p, typeof(Credential));
                byte[] data = new byte[c.Size];
                if (c.Size > 0) Marshal.Copy(c.Data, data, 0, c.Size);
                return System.Text.Encoding.UTF8.GetString(data);
            }
            finally
            {
                CredFree(p);
            }
        }

        /// <summary>False if it is still there.</summary>
        public static bool Delete(string target)
        {
            return CredDelete(target, Generic, 0) || Marshal.GetLastWin32Error() == NotFound;
        }
    }
}
