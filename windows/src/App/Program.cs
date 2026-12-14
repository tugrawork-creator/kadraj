using System;
using System.Threading;
using Kadraj.Claude;

namespace Kadraj.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] arguments)
        {
            bool isForClaude = arguments.Length > 0 && arguments[0] == McpServer.Command;
            if (!isForClaude && (arguments.Length == 0 || !arguments[0].StartsWith("--"))) return KadrajApp.Run(null);
            if (arguments[0] == Setup.StartedByCommand) return KadrajApp.Run(arguments.Length > 1 ? arguments[1] : null);
            if (arguments[0] == Setup.UninstallCommand) return Setup.Uninstall();
            int code = 1;
            if (arguments[0].StartsWith("--ui-")) code = DevTools.Run(arguments);
            else
            {
                // The graphics and media parts live on threads of the multithreaded apartment.
                Thread worker = new Thread(delegate() { code = isForClaude ? McpServer.Run() : DevTools.Run(arguments); });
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
