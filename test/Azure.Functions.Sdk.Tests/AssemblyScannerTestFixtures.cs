// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

namespace Azure.Functions.Sdk.Tests;

internal static class AssemblyScannerTestFixtures
{
    private const string SampleTargetFramework = "netstandard2.0";

    private static readonly string TestOutputDirectory = Path.GetDirectoryName(GetAssemblyLocation())!;

    private static readonly string Configuration =
        Path.GetFileName(Path.GetDirectoryName(TestOutputDirectory))!;

    // Tests build to test/<Project>/bin/<Config>/<tfm>; fixtures use the same configuration.
    private static readonly string SampleExtensionsRoot = Path.GetFullPath(
        Path.Combine(TestOutputDirectory, "..", "..", "..", "..", "Resources", "AssemblyScanner"));

    public static string ExtensionPath(string projectName, string? assemblyName = null) => Path.Combine(
        SampleExtensionsRoot, projectName, "bin", Configuration, SampleTargetFramework, (assemblyName ?? projectName) + ".dll");

    public static string CopyExtension(string projectName, string directory, string? assemblyName = null)
    {
        string destination = Path.Combine(directory, (assemblyName ?? projectName) + ".dll");
        File.Copy(ExtensionPath(projectName, assemblyName), destination);
        return destination;
    }

    private static string GetAssemblyLocation()
    {
#if NET
        return typeof(AssemblyScannerTestFixtures).Assembly.Location;
#else
        // net472 shadow-copies the test assembly; CodeBase points back to its build output.
        Uri uri = new Uri(typeof(AssemblyScannerTestFixtures).Assembly.CodeBase!);
        return uri.LocalPath;
#endif
    }
}
