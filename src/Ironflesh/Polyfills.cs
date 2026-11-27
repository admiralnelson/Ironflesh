// Compiler support types that .NET Framework 4.7.2 lacks, so modern C# features compile without
// shipping an extra DLL. Add more here (e.g. RequiredMemberAttribute) when a feature needs one.

namespace System.Runtime.CompilerServices
{
    // Enables `init` accessors and `record` types.
    internal static class IsExternalInit;
}
