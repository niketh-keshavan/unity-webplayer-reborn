using System.Text.Json;

namespace Uwp.ApiGen;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 5)
        {
            Console.Error.WriteLine("Usage: Uwp.ApiGen <runtime-dir> <bundle-dir> <shim-dll> <generated-dir> <report.json>");
            return 1;
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
        var runtime = Directory.EnumerateFiles(root, "UnityEngine.dll", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path => RuntimeApi.Read(path, root)).ToArray();
        if (runtime.Length == 0)
        {
            Console.Error.WriteLine("No UnityEngine.dll files found in the runtime folder.");
            return 1;
        }
        var refs = References.ReadBundles(args[1]);
        if (refs.Bundles == 0)
        {
            Console.Error.WriteLine("No .unity3d bundles found.");
            return 1;
        }
        try
        {
            Generate(runtime, refs, args[2], args[3], args[4]);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        return 0;
    }

    internal static void Generate(RuntimeApi[] runtime, References refs, string shimPath, string output, string reportPath)
    {
        var shim = AssemblyMetadata.Read(shimPath, out _);
        if (shim.ContainsKey("UnityEngine.__UwpGeneratedApi"))
        {
            throw new InvalidOperationException(
                "The shim assembly already contains generated API. Rebuild it with -p:UwpSkipGeneratedApi=true before running the generator.");
        }
        var surface = new Surface(runtime, shim);
        surface.Build(refs);
        var emitter = new Emitter(surface);
        var report = new
        {
            RuntimeImages = runtime.Length,
            Versions = runtime.OrderBy(v => v.Rank).ThenBy(v => v.Version, StringComparer.Ordinal).Select(v => v.Version).Distinct(),
            refs.Bundles,
            TypeRefs = refs.Types.Count,
            MemberRefs = refs.Members.Count,
            NewTypes = surface.Plans.Values.Count(p => !p.Existing),
            GeneratedMethods = surface.Plans.Values.Sum(p => p.Methods.Count),
            GeneratedFields = surface.Plans.Values.Sum(p => p.Fields.Count),
            PartialTypes = emitter.PartialTypes(),
            GetterStubsToReview = surface.GetterStubs,
            surface.Conflicts,
            surface.Missing,
            refs.Skipped,
            surface.Presence,
        };
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "EraSurface.Generated.cs"), emitter.Emit());
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine($"{refs.Bundles} bundles, {runtime.Length} runtime images, {report.NewTypes} new types, {report.GeneratedMethods} method/accessor declarations, {report.GeneratedFields} field/constant declarations.");
        Console.WriteLine($"{surface.Missing.Count} unmatched references, {surface.Conflicts.Count} conflicts, {surface.GetterStubs.Count} getters to review. Detailed results: {reportPath}");
    }
}
