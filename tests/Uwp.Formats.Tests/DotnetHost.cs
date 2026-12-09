#nullable enable

using System;
using System.IO;

namespace Uwp.Formats.Tests;

/// <summary>
/// Resolves the `dotnet` host used to run an assembly in a child process. Under `dotnet test` on Windows,
/// <see cref="Environment.ProcessPath"/> is testhost.exe, which cannot run a managed DLL as a host.
/// </summary>
internal static class DotnetHost
{
    /// <summary>
    /// Path to pass to <c>ProcessStartInfo</c> so that <c>&lt;host&gt; &lt;dll&gt; args...</c> runs the DLL:
    /// DOTNET_HOST_PATH when it points at an existing file; else the current process when it is the dotnet
    /// host; else <c>dotnet</c> resolved from PATH.
    /// </summary>
    public static string Resolve()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
            return fromEnv;

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath) &&
            string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            return processPath;

        return OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
    }
}
