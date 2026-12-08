#nullable enable

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using Uwp.Cli;
using Uwp.Formats.Managed;

namespace Uwp.Formats.Tests;

/// <summary>
/// Tests for <see cref="ApiAuditor"/> and the <c>uwp api-audit</c> command, using a synthetic
/// managed assembly emitted in-process with <see cref="MetadataBuilder"/>.
/// </summary>
public class ApiAuditTests
{
    private const string GameAssemblyName = "Assembly-CSharp";

    /// <summary>
    /// Emits a minimal managed DLL that:
    /// references UnityEngine (AssemblyRef), mscorlib 2.0.0.0, uses TypeRefs UnityEngine.MonoBehaviour,
    /// UnityEngine.Debug and UnityEngine.Component, defines Game.PlayerController : MonoBehaviour and
    /// Game.Derived : Game.PlayerController, and calls Debug::Log(string), Component::get_transform().
    /// </summary>
    private static byte[] BuildSyntheticGameAssembly()
    {
        var mb = new MetadataBuilder();

        mb.AddModule(0, mb.GetOrAddString("Assembly-CSharp.dll"), mb.GetOrAddGuid(Guid.NewGuid()), default, default);
        mb.AddAssembly(
            mb.GetOrAddString(GameAssemblyName),
            new Version(0, 0, 0, 0),
            default,
            default,
            default,
            AssemblyHashAlgorithm.None);

        AssemblyReferenceHandle mscorlib = mb.AddAssemblyReference(
            mb.GetOrAddString("mscorlib"),
            new Version(2, 0, 0, 0),
            default,
            mb.GetOrAddBlob(ImmutableArray.Create<byte>(0xB7, 0x7A, 0x5C, 0x56, 0x19, 0x34, 0xE0, 0x89)),
            default,
            default);

        AssemblyReferenceHandle unityEngine = mb.AddAssemblyReference(
            mb.GetOrAddString("UnityEngine"),
            new Version(0, 0, 0, 0),
            default,
            default,
            default,
            default);

        TypeReferenceHandle systemObject = mb.AddTypeReference(
            mscorlib,
            mb.GetOrAddString("System"),
            mb.GetOrAddString("Object"));

        TypeReferenceHandle monoBehaviour = mb.AddTypeReference(
            unityEngine,
            mb.GetOrAddString("UnityEngine"),
            mb.GetOrAddString("MonoBehaviour"));

        TypeReferenceHandle component = mb.AddTypeReference(
            unityEngine,
            mb.GetOrAddString("UnityEngine"),
            mb.GetOrAddString("Component"));

        TypeReferenceHandle debug = mb.AddTypeReference(
            unityEngine,
            mb.GetOrAddString("UnityEngine"),
            mb.GetOrAddString("Debug"));

        // Game.PlayerController : UnityEngine.MonoBehaviour
        TypeDefinitionHandle playerController = mb.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            mb.GetOrAddString("Game"),
            mb.GetOrAddString("PlayerController"),
            baseType: monoBehaviour,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        // Game.Derived : Game.PlayerController (second-level inheritance, resolved by TypeDef base)
        mb.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            mb.GetOrAddString("Game"),
            mb.GetOrAddString("Derived"),
            baseType: playerController,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        // A plain (non-MonoBehaviour) class: Game.Helper : System.Object
        mb.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            mb.GetOrAddString("Game"),
            mb.GetOrAddString("Helper"),
            baseType: systemObject,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        // Debug.Log(string) -> arity 1
        var logSig = new BlobBuilder();
        new BlobEncoder(logSig)
            .MethodSignature()
            .Parameters(1, ret => ret.Void(), pars => pars.AddParameter().Type().String());
        mb.AddMemberReference(debug, mb.GetOrAddString("Log"), mb.GetOrAddBlob(logSig));

        // Debug.LogWarning(string) -> arity 1 (second member on same type, to check grouping)
        var warnSig = new BlobBuilder();
        new BlobEncoder(warnSig)
            .MethodSignature()
            .Parameters(1, ret => ret.Void(), pars => pars.AddParameter().Type().String());
        mb.AddMemberReference(debug, mb.GetOrAddString("LogWarning"), mb.GetOrAddBlob(warnSig));

        // Component.get_transform() -> arity 0
        var getTransformSig = new BlobBuilder();
        new BlobEncoder(getTransformSig)
            .MethodSignature()
            .Parameters(0, ret => ret.Type().Type(component, isValueType: false), pars => { });
        mb.AddMemberReference(component, mb.GetOrAddString("get_transform"), mb.GetOrAddBlob(getTransformSig));

        var metadataRoot = new MetadataRootBuilder(mb);
        var peBuilder = new ManagedPEBuilder(
            new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
            metadataRoot,
            new BlobBuilder());

        var output = new BlobBuilder();
        peBuilder.Serialize(output);
        return output.ToArray();
    }

    private static byte[] BuildBundleWith(params (string name, byte[] data)[] files) =>
        SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2019.4.40f1",
            "2019.4.40f1_rev",
            files.Select(f => (f.name, f.data, 0u)).ToArray());

    // ---------------------------------------------------------------------
    // ApiAuditor (library)
    // ---------------------------------------------------------------------

    [Fact]
    public void Audit_SyntheticAssembly_FindsUnityEngineTypesAndMembers()
    {
        byte[] dll = BuildSyntheticGameAssembly();

        ApiAuditReport report = ApiAuditor.Audit(new[] { (GameAssemblyName + ".dll", dll) });

        Assert.Equal(new[] { GameAssemblyName + ".dll" }, report.AuditedAssemblies);
        Assert.Empty(report.SkippedAssemblies);

        ApiTypeUsage debug = Assert.Single(report.UnityEngineTypes, t => t.FullName == "UnityEngine.Debug");
        Assert.Equal("UnityEngine", debug.Assembly);
        Assert.Collection(
            debug.Members,
            m =>
            {
                Assert.Equal("Log", m.Name);
                Assert.Equal("method", m.Kind);
                Assert.Equal(1, m.Arity);
                Assert.Equal(new[] { GameAssemblyName + ".dll" }, m.UsedBy);
            },
            m =>
            {
                Assert.Equal("LogWarning", m.Name);
                Assert.Equal(1, m.Arity);
            });

        ApiTypeUsage component = Assert.Single(report.UnityEngineTypes, t => t.FullName == "UnityEngine.Component");
        ApiMemberUsage getTransform = Assert.Single(component.Members);
        Assert.Equal("get_transform", getTransform.Name);
        Assert.Equal(0, getTransform.Arity);

        Assert.Contains(report.UnityEngineTypes, t => t.FullName == "UnityEngine.MonoBehaviour");
    }

    [Fact]
    public void Audit_SyntheticAssembly_ListsReferencedAssemblyVersions()
    {
        byte[] dll = BuildSyntheticGameAssembly();

        ApiAuditReport report = ApiAuditor.Audit(new[] { (GameAssemblyName + ".dll", dll) });

        AssemblyReferenceInfo mscorlib = Assert.Single(report.ReferencedAssemblies, a => a.Name == "mscorlib");
        Assert.Equal("2.0.0.0", mscorlib.Version);
        Assert.Contains(GameAssemblyName + ".dll", mscorlib.UsedBy);
        Assert.Contains(report.ReferencedAssemblies, a => a.Name == "UnityEngine");
    }

    [Fact]
    public void Audit_SyntheticAssembly_DetectsMonoBehaviourDerivedTypesThroughChains()
    {
        byte[] dll = BuildSyntheticGameAssembly();

        ApiAuditReport report = ApiAuditor.Audit(new[] { (GameAssemblyName + ".dll", dll) });

        Assert.Equal(
            new[] { "Game.Derived", "Game.PlayerController" },
            report.MonoBehaviourTypes);
        Assert.DoesNotContain("Game.Helper", report.MonoBehaviourTypes);
    }

    [Fact]
    public void Audit_InvalidEntries_AreSkippedNotThrown()
    {
        byte[] dll = BuildSyntheticGameAssembly();
        byte[] garbage = Encoding.ASCII.GetBytes(new string('x', 256));
        byte[] tiny = new byte[8];

        ApiAuditReport report = ApiAuditor.Audit(new[]
        {
            ("Garbage.dll", garbage),
            ("Tiny.dll", tiny),
            (GameAssemblyName + ".dll", dll),
        });

        Assert.Equal(new[] { GameAssemblyName + ".dll" }, report.AuditedAssemblies);
        Assert.Equal(2, report.SkippedAssemblies.Count);
        Assert.Contains(report.SkippedAssemblies, s => s.StartsWith("Garbage.dll", StringComparison.Ordinal));
        Assert.Contains(report.SkippedAssemblies, s => s.StartsWith("Tiny.dll", StringComparison.Ordinal));
    }

    [Fact]
    public void Audit_NoAssemblies_ReturnsEmptyReport()
    {
        ApiAuditReport report = ApiAuditor.Audit(Array.Empty<(string, byte[])>());

        Assert.Empty(report.AuditedAssemblies);
        Assert.Empty(report.UnityEngineTypes);
        Assert.Empty(report.MonoBehaviourTypes);
    }

    // ---------------------------------------------------------------------
    // uwp api-audit (CLI)
    // ---------------------------------------------------------------------

    private static (int ExitCode, string Stdout, string Stderr) Invoke(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = CliApp.Run(args, stdout, stderr);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private static string WriteTempBundle(string directory, byte[] bytes)
    {
        string path = Path.Combine(directory, "game.unity3d");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Cli_ApiAudit_TextOutput_ReportsEmbeddedDllUsage()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith(
                ("mainData", new byte[] { 1, 2, 3 }),
                ("Managed/" + GameAssemblyName + ".dll", BuildSyntheticGameAssembly()));
            string bundlePath = WriteTempBundle(directory, bundle);

            var (exitCode, stdout, stderr) = Invoke("api-audit", bundlePath);

            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, stderr);
            Assert.Contains("UnityEngine.Debug", stdout);
            Assert.Contains("Log/1", stdout);
            Assert.Contains("get_transform/0", stdout);
            Assert.Contains("Game.PlayerController", stdout);
            Assert.Contains("mscorlib 2.0.0.0", stdout);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_JsonOutput_IsParseableAndContainsMembers()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly()));
            string bundlePath = WriteTempBundle(directory, bundle);

            var (exitCode, stdout, stderr) = Invoke("api-audit", bundlePath, "--json");

            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, stderr);
            using var doc = System.Text.Json.JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            Assert.Contains("UnityEngine.Debug", stdout);
            Assert.Equal(System.Text.Json.JsonValueKind.Array, root.GetProperty("UnityEngineTypes").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Array, root.GetProperty("MonoBehaviourTypes").ValueKind);
            Assert.Contains("Game.PlayerController", stdout);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownFlag_AppendsTableSection()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly()));
            string bundlePath = WriteTempBundle(directory, bundle);
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header\n");

            var (exitCode, _, stderr) = Invoke("api-audit", bundlePath, "--markdown", markdownPath);

            Assert.Equal(0, exitCode);
            Assert.Contains("Updated", stderr);
            string text = File.ReadAllText(markdownPath);
            Assert.StartsWith("# Existing header", text);
            Assert.Contains("| Type | Member | Used by bundles | Shim status |", text);
            Assert.Contains("| UnityEngine.Debug | Log/1 |", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownRerun_ReplacesSectionInsteadOfDuplicating()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly()));
            string bundlePath = WriteTempBundle(directory, bundle);
            string otherPath = Path.Combine(directory, "other.unity3d");
            File.WriteAllBytes(otherPath, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header\n");

            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            Assert.Equal(0, Invoke("api-audit", otherPath, "--markdown", markdownPath).ExitCode);
            string afterFirstRuns = File.ReadAllText(markdownPath);

            var (exitCode, _, stderr) = Invoke("api-audit", bundlePath, "--markdown", markdownPath);
            Assert.Equal(0, exitCode);
            Assert.Contains("Updated", stderr);

            string text = File.ReadAllText(markdownPath);
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:begin file=\"game.unity3d\" sha256=\""));
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:end file=\"game.unity3d\" -->"));
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:begin file=\"other.unity3d\""));
            Assert.Equal(CountOccurrences(afterFirstRuns, "| UnityEngine.Debug | Log/1 |"),
                CountOccurrences(text, "| UnityEngine.Debug | Log/1 |"));
            Assert.StartsWith("# Existing header", text);
            Assert.Equal(afterFirstRuns.Length, text.Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownRerunAfterBundleChange_ReplacesShaAndSection()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string bundlePath = WriteTempBundle(directory, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            string otherPath = Path.Combine(directory, "other.unity3d");
            File.WriteAllBytes(otherPath, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header\n");

            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            Assert.Equal(0, Invoke("api-audit", otherPath, "--markdown", markdownPath).ExitCode);
            string beforeChange = File.ReadAllText(markdownPath);
            string oldSha = ExtractShaPrefix(beforeChange, "game.unity3d");
            string otherSection = ExtractSection(beforeChange, "other.unity3d");

            // Modify the bundle bytes so its sha256 changes, then re-run.
            File.WriteAllBytes(bundlePath, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);

            string text = File.ReadAllText(markdownPath);
            string newSha = ExtractShaPrefix(text, "game.unity3d");
            Assert.NotEqual(oldSha, newSha);
            Assert.DoesNotContain(oldSha, text);
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:begin file=\"game.unity3d\""));
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:end file=\"game.unity3d\" -->"));
            Assert.Equal(1, CountOccurrences(text, "## game.unity3d ("));
            Assert.Equal(otherSection, ExtractSection(text, "other.unity3d"));
            Assert.StartsWith("# Existing header", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownCrlfFile_RerunIsIdempotentAndKeepsCrlf()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string bundlePath = WriteTempBundle(directory, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header\r\n\r\nIntro line.\r\n");

            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            string afterFirst = File.ReadAllText(markdownPath);
            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            string text = File.ReadAllText(markdownPath);

            Assert.Equal(afterFirst, text);
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:begin file=\"game.unity3d\""));
            Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:end file=\"game.unity3d\" -->"));
            Assert.StartsWith("# Existing header\r\n\r\nIntro line.\r\n\r\n<!-- uwp-api-audit:begin", text);
            Assert.DoesNotContain("\r\n\r\n\r\n", text);
            Assert.Equal(0, CountOccurrences(text.Replace("\r\n", string.Empty), "\n"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownWithoutTrailingNewline_SeparatesSectionWithBlankLine()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string bundlePath = WriteTempBundle(directory, BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header");

            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            string first = File.ReadAllText(markdownPath);
            Assert.StartsWith("# Existing header\n\n<!-- uwp-api-audit:begin file=\"game.unity3d\"", first);

            Assert.Equal(0, Invoke("api-audit", bundlePath, "--markdown", markdownPath).ExitCode);
            Assert.Equal(first, File.ReadAllText(markdownPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ApiAudit_MarkdownMultipleBundles_PreservesOrderAcrossRerun()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-apiaudit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string markdownPath = Path.Combine(directory, "api-coverage.md");
            File.WriteAllText(markdownPath, "# Existing header\n");
            string[] names = { "a.unity3d", "b.unity3d", "c.unity3d" };
            var paths = new string[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                paths[i] = Path.Combine(directory, names[i]);
                File.WriteAllBytes(paths[i], BuildBundleWith((GameAssemblyName + ".dll", BuildSyntheticGameAssembly())));
                Assert.Equal(0, Invoke("api-audit", paths[i], "--markdown", markdownPath).ExitCode);
            }

            // Re-run the first bundle; it must be replaced in place, not moved to the end.
            Assert.Equal(0, Invoke("api-audit", paths[0], "--markdown", markdownPath).ExitCode);

            string text = File.ReadAllText(markdownPath);
            int posA = text.IndexOf("file=\"a.unity3d\"", StringComparison.Ordinal);
            int posB = text.IndexOf("file=\"b.unity3d\"", StringComparison.Ordinal);
            int posC = text.IndexOf("file=\"c.unity3d\"", StringComparison.Ordinal);
            Assert.True(posA >= 0 && posA < posB && posB < posC);
            foreach (string name in names)
            {
                Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:begin file=\"" + name + "\""));
                Assert.Equal(1, CountOccurrences(text, "<!-- uwp-api-audit:end file=\"" + name + "\" -->"));
            }
            Assert.StartsWith("# Existing header", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string ExtractShaPrefix(string text, string bundleName)
    {
        string marker = "<!-- uwp-api-audit:begin file=\"" + bundleName + "\" sha256=\"";
        int start = text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int end = text.IndexOf('"', start);
        return text[start..end];
    }

    private static string ExtractSection(string text, string bundleName)
    {
        int start = text.IndexOf("<!-- uwp-api-audit:begin file=\"" + bundleName + "\"", StringComparison.Ordinal);
        int end = text.IndexOf("<!-- uwp-api-audit:end file=\"" + bundleName + "\" -->", start, StringComparison.Ordinal);
        return text[start..end];
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void Cli_ApiAudit_MissingBundleArgument_ReturnsOne()
    {
        var (exitCode, stdout, stderr) = Invoke("api-audit");

        Assert.Equal(1, exitCode);
        Assert.Contains("api-audit requires", stderr);
        Assert.Equal(string.Empty, stdout);
    }
}
