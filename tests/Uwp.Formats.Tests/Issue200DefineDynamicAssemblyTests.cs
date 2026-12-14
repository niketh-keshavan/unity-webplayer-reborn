#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Uwp.Cli;
using Uwp.Runtime.Hosting;
using Xunit;
using MethodAttributes = Mono.Cecil.MethodAttributes;
using TypeAttributes = Mono.Cecil.TypeAttributes;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #200: A Dance of Fire and Ice calls <c>AppDomain.DefineDynamicAssembly</c>, which .NET Core removed.
/// <see cref="BindingRewriter"/> retargets the call to <see cref="BclCompat.DefineDynamicAssembly"/>, which forwards
/// to <c>AssemblyBuilder.DefineDynamicAssembly</c>. The unit cases emit a game assembly in-process with Mono.Cecil;
/// the bundle case is skipped when testdata/ lacks the game.
/// </summary>
[Collection("PlayerLoop")] // headless runs share static runtime state
public class Issue200DefineDynamicAssemblyTests
{
    private const string GameEntry = "Managed/DynamicGame.dll";
    private const string AdofaiBundle = "uploads.ungrounded.net__alternate__791000__791693_alternate_13998_r15.zip__ADanceofFireAndIce.unity3d";

    /// <summary>
    /// Emits <c>DynamicGame.dll</c> with a <c>Game.Data</c> type and three call sites on the removed member:
    /// <list type="bullet">
    /// <item><c>Game.Dynamic.Define()</c>: <c>AppDomain::DefineDynamicAssembly(AssemblyName, AssemblyBuilderAccess)</c>.</item>
    /// <item><c>Game.Dynamic.DefineSave()</c>: the same call with <c>AssemblyBuilderAccess.Save</c> (2), which this runtime cannot honor.</item>
    /// <item><c>Game.Dynamic.DefineWithEvidence()</c>: the three-argument overload with an <c>Evidence</c> argument to discard.</item>
    /// </list>
    /// All call <c>AppDomain.CurrentDomain</c>, as the game does.
    /// </summary>
    private static byte[] BuildGame()
    {
        var asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("DynamicGame", new Version(1, 0, 0, 0)), "DynamicGame", ModuleKind.Dll);
        ModuleDefinition mod = asm.MainModule;
        TypeSystem ts = mod.TypeSystem;

        var data = new TypeDefinition("Game", "Data", TypeAttributes.Public | TypeAttributes.Class, ts.Object);
        mod.Types.Add(data);

        var appDomain = new TypeReference("System", "AppDomain", mod, ts.CoreLibrary);
        var assemblyNameType = new TypeReference("System.Reflection", "AssemblyName", mod, ts.CoreLibrary);
        var accessType = new TypeReference("System.Reflection.Emit", "AssemblyBuilderAccess", mod, ts.CoreLibrary);
        var assemblerType = new TypeReference("System.Reflection.Emit", "AssemblyBuilder", mod, ts.CoreLibrary);
        var evidenceType = new TypeReference("System.Security.Policy", "Evidence", mod, ts.CoreLibrary);

        var getCurrentDomain = new MethodReference("get_CurrentDomain", appDomain, appDomain) { HasThis = false };
        var assemblyNameCtor = new MethodReference(".ctor", ts.Void, assemblyNameType) { HasThis = true };
        assemblyNameCtor.Parameters.Add(new ParameterDefinition(ts.String));

        MethodReference DefineRef(bool withEvidence)
        {
            var define = new MethodReference("DefineDynamicAssembly", assemblerType, appDomain) { HasThis = true };
            define.Parameters.Add(new ParameterDefinition(assemblyNameType));
            define.Parameters.Add(new ParameterDefinition(accessType));
            if (withEvidence)
            {
                define.Parameters.Add(new ParameterDefinition(evidenceType));
            }

            return define;
        }

        var dynamic = new TypeDefinition("Game", "Dynamic", TypeAttributes.Public | TypeAttributes.Class, ts.Object);
        mod.Types.Add(dynamic);

        void AddDefine(string name, int accessValue, bool withEvidence)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, assemblerType);
            dynamic.Methods.Add(method);
            method.Body = new MethodBody(method);
            ILProcessor il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Call, getCurrentDomain);
            il.Emit(OpCodes.Ldstr, "Probe");
            il.Emit(OpCodes.Newobj, assemblyNameCtor);
            il.Emit(OpCodes.Ldc_I4, accessValue);
            if (withEvidence)
            {
                il.Emit(OpCodes.Ldnull);
            }

            il.Emit(OpCodes.Callvirt, DefineRef(withEvidence));
            il.Emit(OpCodes.Ret);
        }

        AddDefine("Define", 1, withEvidence: false);          // AssemblyBuilderAccess.Run
        AddDefine("DefineSave", 2, withEvidence: false);      // AssemblyBuilderAccess.Save, unsupported on .NET Core
        AddDefine("DefineWithEvidence", 1, withEvidence: true);

        var moduleBuilderType = new TypeReference("System.Reflection.Emit", "ModuleBuilder", mod, ts.CoreLibrary);
        MethodReference ModuleRef(bool withFileName)
        {
            var defineModule = new MethodReference("DefineDynamicModule", moduleBuilderType, assemblerType) { HasThis = true };
            defineModule.Parameters.Add(new ParameterDefinition(ts.String));
            defineModule.Parameters.Add(new ParameterDefinition(withFileName ? ts.String : ts.Boolean));
            return defineModule;
        }

        void AddDefineModule(string name, bool withFileName)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, moduleBuilderType);
            dynamic.Methods.Add(method);
            method.Body = new MethodBody(method);
            ILProcessor il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Call, dynamic.Methods.Single(m => m.Name == "Define"));
            il.Emit(OpCodes.Ldstr, "Probe");
            if (withFileName)
            {
                il.Emit(OpCodes.Ldstr, "Probe.mod");
            }
            else
            {
                il.Emit(OpCodes.Ldc_I4_1); // emitSymbolInfo
            }

            il.Emit(OpCodes.Callvirt, ModuleRef(withFileName));
            il.Emit(OpCodes.Ret);
        }

        AddDefineModule("DefineModule", withFileName: false);
        AddDefineModule("DefineModuleWithFile", withFileName: true);

        using var stream = new MemoryStream();
        asm.Write(stream);
        return stream.ToArray();
    }

    // ---------------------------------------------------------------------
    // Rewriter and helper
    // ---------------------------------------------------------------------

    [Fact]
    public void Rewrite_RetargetsEveryDefineDynamicAssemblyOverloadToBclCompat()
    {
        byte[] bytes = BuildGame();

        BindingRewriter.Rewrite(bytes, BindingTypeIndex.FromImages(new[] { bytes }), out BindingRewriteReport report);

        Assert.Equal(3, report.AppDomainCallSitesRewritten);
        Assert.Equal(2, report.DynamicModuleCallSitesRewritten);
        Assert.True(report.Changed);
    }

    [Fact]
    public void RewrittenGame_PreparesWithNoFailures()
    {
        var alc = new GameAssemblyLoadContext(new[] { (GameEntry, BuildGame()) });

        PrepareReport report = ShimBindingChecker.CheckPrepared(alc.GameAssemblies);

        Assert.Empty(report.Failures);
    }

    // ---------------------------------------------------------------------
    // The emitted dynamic code runs, including against the collectible game assembly
    // ---------------------------------------------------------------------

    [Fact]
    public void RewrittenDefine_ReturnsUsableAssemblyBuilderWhoseEmittedCodeRuns()
    {
        var alc = new GameAssemblyLoadContext(new[] { (GameEntry, BuildGame()) });
        System.Reflection.Assembly game = alc.GameAssemblies.Single();
        int before = BclCompat.DynamicAssemblyCalls;

        var builder = (System.Reflection.Emit.AssemblyBuilder)game.GetType("Game.Dynamic")!
            .GetMethod("Define")!.Invoke(null, Array.Empty<object>())!;

        Assert.NotNull(builder);
        Assert.Equal(before + 1, BclCompat.DynamicAssemblyCalls);

        // Emit a type that references a type declared by the collectible game assembly. A non-collectible dynamic
        // assembly cannot reference it, so this is the exact constraint that broke the game before the fix.
        System.Reflection.Emit.ModuleBuilder module = builder.DefineDynamicModule("Probe");
        System.Reflection.Emit.TypeBuilder type = module.DefineType("Probe.Proxy", System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Class);
        type.DefineField("Value", game.GetType("Game.Data")!, System.Reflection.FieldAttributes.Public);
        System.Reflection.Emit.MethodBuilder answer = type.DefineMethod(
            "Answer",
            System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static,
            typeof(int),
            Type.EmptyTypes);
        System.Reflection.Emit.ILGenerator il = answer.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4, 42);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);

        Type proxy = type.CreateType()!;

        Assert.Equal(42, proxy.GetMethod("Answer")!.Invoke(null, Array.Empty<object>()));
        Assert.Equal(game.GetType("Game.Data"), proxy.GetField("Value")!.FieldType);
    }

    [Fact]
    public void RewrittenDefineSave_MapsToACollectibleRunningAssembly()
    {
        var alc = new GameAssemblyLoadContext(new[] { (GameEntry, BuildGame()) });
        System.Reflection.Assembly game = alc.GameAssemblies.Single();

        var builder = (System.Reflection.Emit.AssemblyBuilder)game.GetType("Game.Dynamic")!
            .GetMethod("DefineSave")!.Invoke(null, Array.Empty<object>())!;

        System.Reflection.Emit.ModuleBuilder module = builder.DefineDynamicModule("Probe");
        System.Reflection.Emit.TypeBuilder type = module.DefineType("Probe.Save", System.Reflection.TypeAttributes.Public);
        Type created = type.CreateType()!;

        Assert.Equal("Probe.Save", created.FullName);
    }

    [Fact]
    public void RewrittenDefineWithEvidence_DropsTheRemovedArgumentAndReturnsABuilder()
    {
        var alc = new GameAssemblyLoadContext(new[] { (GameEntry, BuildGame()) });
        System.Reflection.Assembly game = alc.GameAssemblies.Single();

        var builder = (System.Reflection.Emit.AssemblyBuilder)game.GetType("Game.Dynamic")!
            .GetMethod("DefineWithEvidence")!.Invoke(null, Array.Empty<object>())!;

        Assert.NotNull(builder.DefineDynamicModule("Probe"));
    }

    [Fact]
    public void RewrittenDefineDynamicModuleOverloads_MapToTheSingleModuleOverload()
    {
        var alc = new GameAssemblyLoadContext(new[] { (GameEntry, BuildGame()) });
        System.Reflection.Assembly game = alc.GameAssemblies.Single();

        var withSymbols = (System.Reflection.Emit.ModuleBuilder)game.GetType("Game.Dynamic")!
            .GetMethod("DefineModule")!.Invoke(null, Array.Empty<object>())!;
        var withFileName = (System.Reflection.Emit.ModuleBuilder)game.GetType("Game.Dynamic")!
            .GetMethod("DefineModuleWithFile")!.Invoke(null, Array.Empty<object>())!;

        Assert.Equal("Probe.Symbols", withSymbols.DefineType("Probe.Symbols", System.Reflection.TypeAttributes.Public).CreateType()!.FullName);
        Assert.Equal("Probe.File", withFileName.DefineType("Probe.File", System.Reflection.TypeAttributes.Public).CreateType()!.FullName);
    }

    // ---------------------------------------------------------------------
    // Real bundle
    // ---------------------------------------------------------------------

    [SkippableFact]
    public void Adofai_DefineDynamicAssemblyMissingMethodBucketIsGone()
    {
        string path = TestBundles.Require(AdofaiBundle);

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "300", "--json" }, stdout, stderr);
        Assert.Equal(0, exit);

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement report = doc.RootElement.GetProperty("Report");
        Assert.Equal(300, report.GetProperty("FramesCompleted").GetInt32());

        foreach (JsonElement bucket in report.GetProperty("Exceptions").EnumerateArray())
        {
            string type = bucket.TryGetProperty("ExceptionType", out JsonElement t) ? t.GetString() ?? string.Empty : string.Empty;
            string message = bucket.TryGetProperty("Message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
            string frame = bucket.TryGetProperty("GameFrame", out JsonElement f) ? f.GetString() ?? string.Empty : string.Empty;

            Assert.False(type.Contains("MissingMethod", StringComparison.Ordinal),
                $"MissingMethodException bucket remains: {frame}: {message}");
            Assert.False(message.Contains("DefineDynamicAssembly", StringComparison.Ordinal),
                $"DefineDynamicAssembly failure remains: {frame}: {message}");
            Assert.False(message.Contains("non-collectible assembly may not reference a collectible assembly", StringComparison.Ordinal),
                $"collectible-reference failure remains: {frame}: {message}");
        }
    }
}
