using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

[assembly: AssemblyCompany("MabiSense")]
[assembly: AssemblyConfiguration("Release")]
#if MABISENSE_PREVIEW
[assembly: AssemblyVersion("0.17.0.0")]
[assembly: AssemblyFileVersion("0.17.0.0")]
[assembly: AssemblyInformationalVersion("0.17.0")]
#else
[assembly: AssemblyFileVersion("0.16.2.0")]
[assembly: AssemblyInformationalVersion("0.16.2")]
[assembly: AssemblyVersion("0.16.2.0")]
#endif
[assembly: AssemblyProduct("MabiSense")]
[assembly: AssemblyTitle("MabiSense")]
[assembly: TargetPlatform("Windows10.0.22000.0")]
[assembly: SupportedOSPlatform("Windows10.0.19041.0")]
[assembly: InternalsVisibleTo("Checks")]
