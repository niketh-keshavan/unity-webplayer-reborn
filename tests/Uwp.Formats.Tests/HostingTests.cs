#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using Uwp.Cli;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Hosting;

namespace Uwp.Formats.Tests;

/// <summary>
/// Tests for <see cref="GameAssemblyLoadContext"/>, <see cref="ShimBindingChecker"/> and <c>uwp shim-check</c>.
/// Most cases use a synthetic game assembly emitted in-process; real-bundle cases are skipped when testdata/ is absent.
/// </summary>
public class HostingTests
{
    private const string GameName = "Game";
    private static readonly ImmutableArray<byte> MscorlibPublicKeyToken =
        ImmutableArray.Create<byte>(0xB7, 0x7A, 0x5C, 0x56, 0x19, 0x34, 0xE0, 0x89);

    /// <summary>
    /// Emits a managed DLL named <paramref name="asmName"/> that references mscorlib 2.0.0.0 and UnityEngine, and defines
    /// <c>Game.Probe : UnityEngine.Object</c> with:
    /// <list type="bullet">
    /// <item><c>Ok()</c>: returns.</item>
    /// <item><c>Tick()</c>: calls <c>UnityEngine.Object::NoSuchThing()</c> (a missing shim member) when <paramref name="includeMissingCall"/>.</item>
    /// <item><c>Label()</c>: returns <c>string</c> (null), which forces the mscorlib 2.0.0.0 reference to be resolved.</item>
    /// </list>
    /// MemberRefs: <c>UnityEngine.Object::ToString()</c> (inherited from System.Object, should bind),
    /// <c>UnityEngine.Object::NoSuchMember()</c> (should not bind). TypeRefs include <c>UnityEngine.NoSuchType</c>.
    /// </summary>
    private static byte[] BuildProbeAssembly(string asmName, bool includeMissingCall = true)
    {
        var mb = new MetadataBuilder();
        mb.AddModule(0, mb.GetOrAddString(asmName + ".dll"), mb.GetOrAddGuid(Guid.NewGuid()), default, default);
        mb.AddAssembly(mb.GetOrAddString(asmName), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);

        AssemblyReferenceHandle mscorlib = mb.AddAssemblyReference(
            mb.GetOrAddString("mscorlib"),
            new Version(2, 0, 0, 0),
            default,
            mb.GetOrAddBlob(MscorlibPublicKeyToken),
            default,
            default);

        AssemblyReferenceHandle unity = mb.AddAssemblyReference(
            mb.GetOrAddString("UnityEngine"),
            new Version(0, 0, 0, 0),
            default,
            default,
            default,
            default);

        TypeReferenceHandle systemObject = mb.AddTypeReference(mscorlib, mb.GetOrAddString("System"), mb.GetOrAddString("Object"));
        TypeReferenceHandle systemString = mb.AddTypeReference(mscorlib, mb.GetOrAddString("System"), mb.GetOrAddString("String"));
        TypeReferenceHandle unityObject = mb.AddTypeReference(unity, mb.GetOrAddString("UnityEngine"), mb.GetOrAddString("Object"));
        mb.AddTypeReference(unity, mb.GetOrAddString("UnityEngine"), mb.GetOrAddString("NoSuchType"));

        BlobHandle voidInstance = MethodSig(mb, instance: true, ret: r => r.Void());
        BlobHandle stringInstance = MethodSig(mb, instance: true, ret: r => r.Type().String());

        MemberReferenceHandle noSuchThing = mb.AddMemberReference(unityObject, mb.GetOrAddString("NoSuchThing"), voidInstance);
        mb.AddMemberReference(unityObject, mb.GetOrAddString("ToString"), stringInstance);
        mb.AddMemberReference(unityObject, mb.GetOrAddString("NoSuchMember"), voidInstance);

        // Method bodies (IL). Ok and Label are valid; Tick optionally calls the missing member.
        var ilStream = new BlobBuilder();
        var bodies = new MethodBodyStreamEncoder(ilStream);

        var okIl = new InstructionEncoder(new BlobBuilder());
        okIl.OpCode(ILOpCode.Ret);
        int okBody = bodies.AddMethodBody(okIl);

        var tickIl = new InstructionEncoder(new BlobBuilder());
        if (includeMissingCall)
        {
            tickIl.OpCode(ILOpCode.Ldarg_0);
            tickIl.Call(noSuchThing);
        }

        tickIl.OpCode(ILOpCode.Ret);
        int tickBody = bodies.AddMethodBody(tickIl);

        var labelIl = new InstructionEncoder(new BlobBuilder());
        labelIl.OpCode(ILOpCode.Ldnull);
        labelIl.OpCode(ILOpCode.Ret);
        int labelBody = bodies.AddMethodBody(labelIl);

        // TypeDef row 1 must be the <Module> pseudo-type; without it the runtime hides the first real type.
        mb.AddTypeDefinition(
            default,
            default,
            mb.GetOrAddString("<Module>"),
            baseType: default,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        mb.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Class,
            mb.GetOrAddString("Game"),
            mb.GetOrAddString("Probe"),
            baseType: unityObject,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        const MethodAttributes attrs = MethodAttributes.Public | MethodAttributes.HideBySig;
        mb.AddMethodDefinition(attrs, MethodImplAttributes.IL, mb.GetOrAddString("Ok"), voidInstance, okBody, MetadataTokens.ParameterHandle(1));
        mb.AddMethodDefinition(attrs, MethodImplAttributes.IL, mb.GetOrAddString("Tick"), voidInstance, tickBody, MetadataTokens.ParameterHandle(1));
        mb.AddMethodDefinition(attrs, MethodImplAttributes.IL, mb.GetOrAddString("Label"), stringInstance, labelBody, MetadataTokens.ParameterHandle(1));

        _ = systemObject;
        _ = systemString;

        var root = new MetadataRootBuilder(mb);
        var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll), root, ilStream);
        var output = new BlobBuilder();
        pe.Serialize(output);
        return output.ToArray();
    }

    /// <summary>
    /// Emits a managed DLL that only references <c>UnityEngine.UI</c>: TypeRefs <c>Button</c> and <c>NoSuchWidget</c>, and
    /// MemberRefs <c>Button::get_interactable()</c> (inherited from Selectable) and <c>Button::NoSuchWidgetMember()</c>.
    /// </summary>
    private static byte[] BuildUiProbeAssembly()
    {
        var mb = new MetadataBuilder();
        mb.AddModule(0, mb.GetOrAddString("UiProbe.dll"), mb.GetOrAddGuid(Guid.NewGuid()), default, default);
        mb.AddAssembly(mb.GetOrAddString("UiProbe"), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);

        AssemblyReferenceHandle ui = mb.AddAssemblyReference(
            mb.GetOrAddString("UnityEngine.UI"), new Version(1, 0, 0, 0), default, default, default, default);

        TypeReferenceHandle button = mb.AddTypeReference(ui, mb.GetOrAddString("UnityEngine.UI"), mb.GetOrAddString("Button"));
        mb.AddTypeReference(ui, mb.GetOrAddString("UnityEngine.UI"), mb.GetOrAddString("NoSuchWidget"));

        BlobHandle boolInstance = MethodSig(mb, instance: true, ret: r => r.Type().Boolean());
        mb.AddMemberReference(button, mb.GetOrAddString("get_interactable"), boolInstance);
        mb.AddMemberReference(button, mb.GetOrAddString("NoSuchWidgetMember"), boolInstance);

        mb.AddTypeDefinition(
            default,
            default,
            mb.GetOrAddString("<Module>"),
            baseType: default,
            fieldList: MetadataTokens.FieldDefinitionHandle(1),
            methodList: MetadataTokens.MethodDefinitionHandle(1));

        var root = new MetadataRootBuilder(mb);
        var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll), root, new BlobBuilder());
        var output = new BlobBuilder();
        pe.Serialize(output);
        return output.ToArray();
    }

    private static BlobHandle MethodSig(MetadataBuilder mb, bool instance, Action<ReturnTypeEncoder> ret)
    {
        var blob = new BlobBuilder();
        new BlobEncoder(blob)
            .MethodSignature(isInstanceMethod: instance)
            .Parameters(0, ret, p => { });
        return mb.GetOrAddBlob(blob);
    }

    private static byte[] BuildBundleWith(params (string name, byte[] data)[] files) =>
        SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2019.4.40f1",
            "2019.4.40f1_rev",
            files.Select(f => (f.name, f.data, 0u)).ToArray());

    // ---------------------------------------------------------------------
    // GameAssemblyLoadContext: resolution policy
    // ---------------------------------------------------------------------

    [Fact]
    public void Alc_AppliesDenylistAndBindsSharedShimAndHostBcl()
    {
        byte[] game = BuildProbeAssembly(GameName);
        var alc = new GameAssemblyLoadContext(new (string, byte[])[]
        {
            ("Managed/Game.dll", game),
            ("Managed/mscorlib.dll", Array.Empty<byte>()),      // denied by file name; bytes never parsed
            ("Managed/UnityEngine.dll", Array.Empty<byte>()),   // denied by file name; bytes never parsed
            ("Managed/Boo.Lang.dll", Encoding.ASCII.GetBytes(new string('x', 256))), // not a CLI image
        });

        Assembly[] assemblies = alc.GameAssemblies.ToArray();
        Assert.Equal(new[] { GameName }, assemblies.Select(a => a.GetName().Name));

        Type probe = assemblies[0].GetType("Game.Probe")!;
        Assert.Same(typeof(UnityEngine.Object), probe.BaseType);             // shim shared from default context
        Assert.Same(typeof(UnityEngine.Object).Assembly, probe.BaseType!.Assembly);
        Assert.Same(typeof(string), probe.GetMethod("Label")!.ReturnType);   // mscorlib 2.0.0.0 -> host

        IReadOnlyList<AssemblyResolution> log = alc.ResolutionLog;
        Assert.Contains(log, r => r.Decision == AssemblyResolutionDecision.BundleDenied && r.Requested == "Managed/mscorlib.dll");
        Assert.Contains(log, r => r.Decision == AssemblyResolutionDecision.BundleDenied && r.Requested == "Managed/UnityEngine.dll");
        Assert.Contains(log, r => r.Decision == AssemblyResolutionDecision.SkippedNotManaged && r.Requested == "Managed/Boo.Lang.dll");
        Assert.Contains(log, r => r.Decision == AssemblyResolutionDecision.ShimAlias);
        Assert.Contains(log, r => r.Decision == AssemblyResolutionDecision.HostBcl && r.Requested.StartsWith("mscorlib, Version=2.0.0.0", StringComparison.Ordinal));
        Assert.DoesNotContain(assemblies, a => a.GetName().Name == "mscorlib");
    }

    [Fact]
    public void Alc_UnityEngineUi_BindsToUiShimAndIsDeniedFromBundle()
    {
        Assert.True(GameAssemblyLoadContext.IsDeniedEntryPath("Managed/UnityEngine.UI.dll"));

        var alc = new GameAssemblyLoadContext(new (string, byte[])[]
        {
            ("Managed/UnityEngine.UI.dll", Array.Empty<byte>()), // denied by file name; bytes never parsed
        });

        Assembly ui = alc.LoadFromAssemblyName(new AssemblyName("UnityEngine.UI, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"));

        Assert.Same(GameAssemblyLoadContext.UiShimAssembly, ui);
        Assert.Same(typeof(UnityEngine.UI.Graphic).Assembly, ui);
        Assert.NotSame(GameAssemblyLoadContext.ShimAssembly, ui);
        Assert.Contains(alc.ResolutionLog, r =>
            r.Decision == AssemblyResolutionDecision.ShimAlias && r.Requested.StartsWith("UnityEngine.UI,", StringComparison.Ordinal));
    }

    [Fact]
    public void Alc_UnshippedUnityEngineName_IsNotAliasedToTheShim()
    {
        var alc = new GameAssemblyLoadContext(Array.Empty<(string, byte[])>());

        Assert.Throws<FileNotFoundException>(() => alc.LoadFromAssemblyName(new AssemblyName("UnityEngine.Cloud.Analytics")));
        Assert.Contains(alc.ResolutionLog, r =>
            r.Decision == AssemblyResolutionDecision.NotFound && r.Requested.StartsWith("UnityEngine.Cloud.Analytics,", StringComparison.Ordinal));
    }

    [Fact]
    public void Alc_SpacedFileName_LoadsByInternalAssemblyName()
    {
        byte[] firstPass = BuildProbeAssembly("Assembly-CSharp-firstpass");
        var alc = new GameAssemblyLoadContext(new[] { ("Managed/Assembly - CSharp - first pass.dll", firstPass) });

        Assembly asm = alc.LoadFromAssemblyName(new AssemblyName("Assembly-CSharp-firstpass"));

        Assert.Equal("Assembly-CSharp-firstpass", asm.GetName().Name);
        Assert.Contains(alc.ResolutionLog, r =>
            r.Decision == AssemblyResolutionDecision.BundleLoaded && r.Reason.Contains("Assembly - CSharp - first pass.dll", StringComparison.Ordinal));

        // A request that only matches the file name is refused: the runtime needs the exact assembly name back.
        Assert.Throws<FileNotFoundException>(() => alc.LoadFromAssemblyName(new AssemblyName("Assembly - CSharp - first pass")));
        Assert.Contains(alc.ResolutionLog, r => r.Decision == AssemblyResolutionDecision.NameMismatch);
    }

    [Fact]
    public void Alc_UnknownAssembly_IsLoggedAsNotFound()
    {
        var alc = new GameAssemblyLoadContext(Array.Empty<(string, byte[])>());

        Assert.Throws<FileNotFoundException>(() => alc.LoadFromAssemblyName(new AssemblyName("NoSuchAssembly")));
        Assert.Contains(alc.ResolutionLog, r => r.Decision == AssemblyResolutionDecision.NotFound && r.Requested.StartsWith("NoSuchAssembly", StringComparison.Ordinal));
    }

    [Fact]
    public void Alc_FindMonoBehaviourTypes_FindsNoneInProbeAssembly()
    {
        var alc = new GameAssemblyLoadContext(new[] { ("Managed/Game.dll", BuildProbeAssembly(GameName)) });

        // Probe derives from UnityEngine.Object, not MonoBehaviour.
        Assert.Empty(alc.FindMonoBehaviourTypes());
    }

    // ---------------------------------------------------------------------
    // ShimBindingChecker: metadata comparison
    // ---------------------------------------------------------------------

    [Fact]
    public void CheckMetadata_ReportsMissingTypeAndMemberAndBindsInheritedMembers()
    {
        byte[] game = BuildProbeAssembly(GameName);

        ShimBindingReport report = ShimBindingChecker.CheckMetadata(new[] { ("Managed/Game.dll", game) });

        Assert.Equal(1, report.Counts.ScannedAssemblies);
        Assert.Equal(2, report.Counts.UnityTypeRefs);      // UnityEngine.Object, UnityEngine.NoSuchType
        Assert.Equal(1, report.Counts.MissingTypeRefs);
        Assert.Equal(3, report.Counts.UnityMemberRefs);    // ToString, NoSuchMember, NoSuchThing
        Assert.Equal(1, report.Counts.ResolvedMemberRefs); // ToString via System.Object
        Assert.Equal(2, report.Counts.MissingMemberRefs);

        MissingTypeFinding missingType = Assert.Single(report.MissingTypes);
        Assert.Equal("UnityEngine.NoSuchType", missingType.TypeName);

        MissingMemberFinding noSuch = Assert.Single(report.MissingMembers, m => m.Name == "NoSuchMember");
        Assert.Equal("method", noSuch.Kind);
        Assert.Equal("instance System.Void UnityEngine.Object::NoSuchMember()", noSuch.Signature);
        Assert.Equal(new[] { GameName }, noSuch.UsedBy);

        Assert.DoesNotContain(report.MissingMembers, m => m.Name == "ToString");
        Assert.Empty(report.Errors);
    }

    [Fact]
    public void CheckMetadata_ResolvesUnityEngineUiRefsAgainstUiShim()
    {
        ShimBindingReport report = ShimBindingChecker.CheckMetadata(new[] { ("Managed/UiProbe.dll", BuildUiProbeAssembly()) });

        Assert.Equal(2, report.Counts.UnityTypeRefs);       // UnityEngine.UI.Button, UnityEngine.UI.NoSuchWidget
        Assert.Equal(1, report.Counts.MissingTypeRefs);
        Assert.Equal(2, report.Counts.UnityMemberRefs);
        Assert.Equal(1, report.Counts.ResolvedMemberRefs);  // get_interactable, inherited from Selectable
        Assert.Equal(1, report.Counts.MissingMemberRefs);

        Assert.Equal("UnityEngine.UI.NoSuchWidget", Assert.Single(report.MissingTypes).TypeName);
        Assert.Equal("NoSuchWidgetMember", Assert.Single(report.MissingMembers).Name);
        Assert.Empty(report.Errors);
    }

    [Fact]
    public void CheckMetadata_InvalidImage_IsReportedNotThrown()
    {
        ShimBindingReport report = ShimBindingChecker.CheckMetadata(new[]
        {
            ("Managed/Garbage.dll", Encoding.ASCII.GetBytes(new string('x', 256))),
            ("Managed/Game.dll", BuildProbeAssembly(GameName)),
        });

        Assert.Equal(1, report.Counts.ScannedAssemblies);
        Assert.Single(report.Errors);
    }

    // ---------------------------------------------------------------------
    // ShimBindingChecker: runtime ground truth (PrepareMethod)
    // ---------------------------------------------------------------------

    [Fact]
    public void CheckPrepared_FlagsMethodWithMissingMemberAndPassesValidMethods()
    {
        var alc = new GameAssemblyLoadContext(new[] { ("Managed/Game.dll", BuildProbeAssembly(GameName)) });

        PrepareReport prepare = ShimBindingChecker.CheckPrepared(alc.GameAssemblies);

        PrepareFailure failure = Assert.Single(prepare.Failures);
        Assert.Equal("Game.Probe", failure.TypeName);
        Assert.Contains("Tick", failure.Member, StringComparison.Ordinal);
        Assert.Equal("MissingMethodException", failure.ExceptionType);
        Assert.Equal("shim-missing", failure.Category);
        Assert.True(prepare.MethodsPrepared >= 2, $"expected Ok and Label to prepare, got {prepare.MethodsPrepared}");
    }

    [Fact]
    public void CheckPrepared_CleanAssembly_HasNoFailures()
    {
        var alc = new GameAssemblyLoadContext(new[] { ("Managed/Game.dll", BuildProbeAssembly(GameName, includeMissingCall: false)) });

        PrepareReport prepare = ShimBindingChecker.CheckPrepared(alc.GameAssemblies);

        Assert.Empty(prepare.Failures);
    }

    // ---------------------------------------------------------------------
    // uwp shim-check (CLI)
    // ---------------------------------------------------------------------

    [Fact]
    public void Cli_ShimCheck_JsonOutput_ContainsBindingAndPrepareSections()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-shimcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith(
                ("mainData", new byte[] { 1, 2, 3 }),
                ("Managed/" + GameName + ".dll", BuildProbeAssembly(GameName)));
            string bundlePath = Path.Combine(directory, "game.unity3d");
            File.WriteAllBytes(bundlePath, bundle);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "shim-check", bundlePath, "--json" }, stdout, stderr);

            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.True(root.GetProperty("ResolutionLog").GetArrayLength() > 0);
            Assert.Contains("NoSuchMember", stdout.ToString());
            JsonElement binding = root.GetProperty("Binding");
            Assert.True(binding.GetProperty("MissingMembers").GetArrayLength() >= 1);
            Assert.True(root.GetProperty("Prepare").GetProperty("MethodsFailed").GetInt32() >= 1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ShimCheck_TextOutput_GroupsMissingMembersByType()
    {
        string directory = Path.Combine(Path.GetTempPath(), "uwp-shimcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            byte[] bundle = BuildBundleWith(("Managed/" + GameName + ".dll", BuildProbeAssembly(GameName)));
            string bundlePath = Path.Combine(directory, "game.unity3d");
            File.WriteAllBytes(bundlePath, bundle);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "shim-check", bundlePath }, stdout, stderr);

            Assert.Equal(0, exit);
            string text = stdout.ToString();
            Assert.Contains("Missing types (1):", text);
            Assert.Contains("UnityEngine.NoSuchType", text);
            Assert.Contains("UnityEngine.Object  (2 refs)", text);
            Assert.Contains("Runtime binding", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Cli_ShimCheck_MissingArgument_ReturnsOne()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int exit = CliApp.Run(new[] { "shim-check" }, stdout, stderr);

        Assert.Equal(1, exit);
        Assert.Contains("requires a <bundle.unity3d>", stderr.ToString());
    }

    // ---------------------------------------------------------------------
    // Real bundles (skipped when testdata/ is absent)
    // ---------------------------------------------------------------------

    [SkippableTheory]
    [InlineData("funkypotato.com__gamez__adventure-capitalist-in-space.unity3d")]   // ships UnityEngine.UI.dll (#84)
    [InlineData("pdl.warnerbros.com__wbol__us__manfromuncle__3dgame__game.unity3d")] // ships UnityEngine.UI.dll (#84)
    public void RealBundle_UiBundles_HaveNoMissingUnityEngineUiMembers(string bundle)
    {
        string path = TestBundles.Require(bundle);

        var entries = new List<(string Name, byte[] Data)>();
        foreach ((string name, byte[] bytes) in TestBundles.Cached(path).Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            byte[] data = GameAssemblyLoadContext.IsDeniedEntryPath(name) ? Array.Empty<byte>() : bytes;
            entries.Add((name, data));
        }

        ShimCheckResult result = ShimBindingChecker.Run(entries);

        static bool IsUiName(string name) =>
            name.StartsWith("UnityEngine.UI.", StringComparison.Ordinal) || name.StartsWith("UnityEngine.EventSystems.", StringComparison.Ordinal);

        Assert.DoesNotContain(result.Binding.MissingTypes, t => IsUiName(t.TypeName));
        Assert.DoesNotContain(result.Binding.MissingMembers, m => IsUiName(m.TypeName));
        Assert.DoesNotContain(result.ResolutionLog, r =>
            r.Requested.StartsWith("UnityEngine.UI,", StringComparison.Ordinal) && r.Decision == AssemblyResolutionDecision.NotFound);
        Assert.DoesNotContain(result.ResolutionLog, r =>
            r.Decision == AssemblyResolutionDecision.BundleLoaded && r.Reason.Contains("UnityEngine.UI.dll", StringComparison.Ordinal));
    }

    [SkippableTheory]
    [InlineData("tropical-skiing.unity3d")]          // ships Unity's own UnityEngine.dll and mscorlib.dll
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    public void RealBundle_ShimCheck_DeniesBundledRuntimeAndLoadsGameAssemblies(string bundle)
    {
        string path = TestBundles.Require(bundle);

        var entries = new List<(string Name, byte[] Data)>();
        foreach ((string name, byte[] bytes) in TestBundles.Cached(path).Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            byte[] data = GameAssemblyLoadContext.IsDeniedEntryPath(name) ? Array.Empty<byte>() : bytes;
            entries.Add((name, data));
        }

        ShimCheckResult result = ShimBindingChecker.Run(entries);

        Assert.NotEmpty(result.LoadedAssemblies);
        Assert.Equal(result.LoadedAssemblies.Count, result.Binding.Counts.ScannedAssemblies);
        Assert.DoesNotContain(result.ResolutionLog, r =>
            r.Decision == AssemblyResolutionDecision.BundleLoaded &&
            (r.Reason.Contains("/UnityEngine.dll", StringComparison.Ordinal) || r.Reason.Contains("/mscorlib.dll", StringComparison.Ordinal)));
    }
}
