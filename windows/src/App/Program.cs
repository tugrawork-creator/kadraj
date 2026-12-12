using System;
using System.Threading;

namespace Kadraj.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] arguments)
        {
            if (arguments.Length > 0 && arguments[0].StartsWith("--ui-")) return DevTools.Run(arguments);
            if (arguments.Length > 0 && arguments[0].StartsWith("--"))
            {
                // The graphics and media parts live on threads of the multithreaded apartment.
                int code = 1;
                Thread worker = new Thread(delegate() { code = DevTools.Run(arguments); });
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                worker.Join();
                return code;
            }
            return KadrajApp.Run();
        }
    }
}
