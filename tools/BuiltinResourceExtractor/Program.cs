using Uwp.Tools.BuiltinResources;

// Dev-only: builds src/Uwp.Runtime/Builtins/BuiltinResourceTable.Generated.cs from the external built-in PPtrs that
// the bundle corpus contains and the matching descriptors in a local folder of reference built-in resource files.
// Nothing here is referenced by a shipped project, and the player never reads those files.
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: BuiltinResourceExtractor <reference-folder> <bundle-folder> [--out <table.cs>] [--report <directory>]");
    return 1;
}

string? output = Option("--out");
string? report = Option("--report");
var result = Extractor.Run(args[0], args[1], Console.Error);
if (output is not null)
{
    File.WriteAllText(output, result.Code);
}

if (report is not null)
{
    Directory.CreateDirectory(report);
    File.WriteAllText(Path.Combine(report, "references.json"), result.ReferencesJson);
    File.WriteAllText(Path.Combine(report, "inventory.json"), result.InventoryJson);
    File.WriteAllText(Path.Combine(report, "summary.txt"), result.Summary);
}

Console.WriteLine(result.Summary);
return 0;

string? Option(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
