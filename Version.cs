// The version number of both programs. Must match the GitHub release tag (v2.5 -> 2.5.0.0).
using System.Reflection;
[assembly: AssemblyVersion("2.5.0.0")]
[assembly: AssemblyFileVersion("2.5.0.0")]
#if AI
[assembly: AssemblyProduct("Mechanic Shop AI")]
[assembly: AssemblyTitle("Mechanic Shop AI")]
#else
[assembly: AssemblyProduct("Mechanic Shop")]
[assembly: AssemblyTitle("Mechanic Shop")]
#endif
