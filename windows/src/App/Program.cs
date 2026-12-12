using System;
using System.Threading;

namespace Kadraj.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] arguments)
        {
            if (arguments.Length == 0 || !arguments[0].StartsWith("--")) return KadrajApp.Run();
            int code = 1;
            if (arguments[0].StartsWith("--ui-")) code = DevTools.Run(arguments);
            else
            {
                // The graphics and media parts live on threads of the multithreaded apartment.
                Thread worker = new Thread(delegate() { code = DevTools.Run(arguments); });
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
