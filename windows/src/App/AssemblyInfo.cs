using System.Reflection;
using System.Resources;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("Kadraj")]
[assembly: AssemblyProduct("Kadraj")]
[assembly: AssemblyDescription("Kadraj")]
[assembly: AssemblyCopyright("MIT")]
[assembly: AssemblyVersion("2.3.0.0")]
[assembly: AssemblyFileVersion("2.3.0.0")]
[assembly: AssemblyInformationalVersion("2.3.0")]
[assembly: NeutralResourcesLanguage("tr")]
[assembly: ComVisible(false)]
// Never a library that somebody has put beside Kadraj.exe, in the downloads folder for example.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
// Without it WPF behaves as it did in 2010: blurred on a second display with another scale, for example.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
