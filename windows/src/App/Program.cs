using System;
using System.Threading;
using Kadraj.Claude;
using Kadraj.Speech;

namespace Kadraj.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] arguments)
        {
            // Windows looks for some of its own DLLs next to the program first: a Kadraj started in Downloads must not load
            // one that a web site left there. From here on, a DLL named without a folder comes from System32 only. (The few
            // that Windows and .NET load before this line cannot be helped from inside the program.)
            try
            {
                Kadraj.Interop.Desktop.SetDefaultDllDirectories(Kadraj.Interop.Desktop.SearchSystem32);
            }
            catch (EntryPointNotFoundException)
            {
                // Windows 7 without its update: Requirements tells that this Windows is too old.
            }
            bool isForClaude = arguments.Length > 0 && arguments[0] == McpServer.Command;
            if (!isForClaude && (arguments.Length == 0 || !arguments[0].StartsWith("--"))) return KadrajApp.Run(null);
            if (arguments[0] == Setup.StartedByCommand) return KadrajApp.Run(arguments.Length > 1 ? arguments[1] : null);
            if (arguments[0] == Setup.UninstallCommand) return Setup.Uninstall();
            int code = 1;
            if (arguments[0].StartsWith("--ui-")) code = DevTools.Run(arguments);
            else
            {
                // The graphics and media parts live on threads of the multithreaded apartment.
                Thread worker = new Thread(delegate() { code = isForClaude ? McpServer.Run() : arguments[0] == Listener.Command && arguments.Length == 2 ? Listener.Run(arguments[1]) : DevTools.Run(arguments); });
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                worker.Join();
            }
            // A test that failed may have left windows and threads behind.
            Environment.Exit(code);
            return code;
        }
    }
}
