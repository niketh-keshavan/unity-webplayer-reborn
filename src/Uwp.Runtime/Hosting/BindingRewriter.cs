#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Uwp.Runtime.Hosting;

/// <summary>What <see cref="BindingRewriter.Rewrite"/> changed in one assembly.</summary>
/// <param name="DelegateMembersRemoved">Delegate <c>BeginInvoke</c>/<c>EndInvoke</c> definitions removed from their delegate types.</param>
/// <param name="DelegateCallSitesRewritten">Call sites of those members retargeted to <see cref="BclCompat"/>.</param>
/// <param name="AppDomainCallSitesRewritten"><c>AppDomainSetup</c> accessor call sites retargeted to <see cref="BclCompat"/>.</param>
/// <param name="NativeImportsStubbed"><c>__Internal</c> P/Invokes replaced by managed stubs (<c>library!entry</c>).</param>
/// <param name="UnsupportedSites">Delegate call sites left unchanged because a signature could not be lowered.</param>
/// <param name="TypeRedirects">Type references retargeted to a <see cref="BclCompat"/> type (for example CrossAppDomainDelegate).</param>
/// <param name="DynamicModuleCallSitesRewritten">Removed <c>AssemblyBuilder.DefineDynamicModule</c> overload call sites retargeted to <see cref="BclCompat"/>.</param>
public sealed record BindingRewriteReport(
    int DelegateMembersRemoved,
    int DelegateCallSitesRewritten,
    int AppDomainCallSitesRewritten,
    IReadOnlyList<string> NativeImportsStubbed,
    int UnsupportedSites,
    int TypeRedirects = 0,
    int DynamicModuleCallSitesRewritten = 0)
{
    /// <summary>True when the assembly was changed.</summary>
    public bool Changed =>
        DelegateMembersRemoved + DelegateCallSitesRewritten + AppDomainCallSitesRewritten + TypeRedirects +
        DynamicModuleCallSitesRewritten + NativeImportsStubbed.Count > 0;

    /// <summary>One-line description for the resolution log.</summary>
    public string Summary =>
        $"removed {DelegateMembersRemoved} delegate BeginInvoke/EndInvoke definitions; " +
        $"retargeted {DelegateCallSitesRewritten} delegate call sites, {AppDomainCallSitesRewritten} AppDomain call sites, " +
        $"{DynamicModuleCallSitesRewritten} dynamic-module call sites and {TypeRedirects} type references; " +
        $"stubbed {NativeImportsStubbed.Count} __Internal P/Invokes; " +
        $"{UnsupportedSites} unsupported sites left unchanged";
}

/// <summary>
/// Type facts gathered from every bundle assembly before rewriting, so call sites can be lowered without resolving
/// assemblies that are not on disk. Facts are keyed by assembly name and full type name so same-named types in
/// different bundle assemblies do not collide; types outside the bundle fall back to the host framework and shim.
/// </summary>
public sealed class BindingTypeIndex
{
    private readonly HashSet<string> _indexedAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<TypeKey> _delegates = new();
    private readonly Dictionary<TypeKey, bool> _valueTypes = new();

    /// <summary>Indexes the type definitions of the given CLI images. Images that cannot be read are skipped.</summary>
    public static BindingTypeIndex FromImages(IEnumerable<byte[]> images)
    {
        ArgumentNullException.ThrowIfNull(images);
        var index = new BindingTypeIndex();
        foreach (byte[] data in images)
        {
            try
            {
                using var stream = new MemoryStream(data, writable: false);
                using AssemblyDefinition asm = AssemblyDefinition.ReadAssembly(stream, new ReaderParameters { InMemory = true, ReadSymbols = false });
                string assemblyName = asm.Name.Name;
                index._indexedAssemblies.Add(assemblyName);
                foreach (TypeDefinition type in asm.MainModule.GetTypes())
                {
                    index.Add(assemblyName, type);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Not indexable; the rewriter leaves it unchanged as well.
            }
        }

        return index;
    }

    /// <summary>True if <paramref name="type"/> is a delegate type declared in an indexed bundle assembly or the host framework/shim.</summary>
    public bool IsDelegate(TypeReference type)
    {
        ArgumentNullException.ThrowIfNull(type);
        TypeReference element = UnwrapGeneric(type);
        string assemblyName = GetAssemblyName(element);
        if (_indexedAssemblies.Contains(assemblyName))
        {
            return _delegates.Contains(new TypeKey(assemblyName, element.FullName));
        }

        return HostIsDelegate(element.FullName);
    }

    /// <summary>True if <paramref name="fullName"/> is a delegate type in any indexed image or the host framework/shim.</summary>
    public bool IsDelegate(string fullName)
    {
        foreach (TypeKey key in _delegates)
        {
            if (string.Equals(key.FullName, fullName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return HostIsDelegate(fullName);
    }

    /// <summary>Value-type test keyed by assembly and full name: indexed bundle types first, then host framework and shim; null if unknown.</summary>
    public bool? IsValueType(TypeReference type)
    {
        ArgumentNullException.ThrowIfNull(type);
        TypeReference element = UnwrapGeneric(type);
        string assemblyName = GetAssemblyName(element);
        if (_indexedAssemblies.Contains(assemblyName))
        {
            return _valueTypes.TryGetValue(new TypeKey(assemblyName, element.FullName), out bool known) ? known : null;
        }

        return HostIsValueType(element.FullName);
    }

    /// <summary>Value-type test by full name: indexed bundle types first, then the host framework and the shim; null if unknown.</summary>
    public bool? IsValueType(string fullName)
    {
        foreach (KeyValuePair<TypeKey, bool> entry in _valueTypes)
        {
            if (string.Equals(entry.Key.FullName, fullName, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return HostIsValueType(fullName);
    }

    internal static string GetAssemblyName(TypeReference type)
    {
        TypeReference current = type;
        while (current is TypeSpecification spec)
        {
            current = spec.ElementType;
        }

        while (current.DeclaringType is not null)
        {
            current = current.DeclaringType;
        }

        return current.Scope switch
        {
            AssemblyNameReference anr => anr.Name,
            ModuleDefinition md => md.Assembly?.Name.Name ?? md.Name,
            ModuleReference mr => mr.Name,
            _ => string.Empty,
        };
    }

    private static TypeReference UnwrapGeneric(TypeReference type) =>
        type is GenericInstanceType generic ? generic.ElementType : type;

    private void Add(string assemblyName, TypeDefinition type)
    {
        var key = new TypeKey(assemblyName, type.FullName);
        bool isValue = type.IsValueType || type.BaseType?.FullName is "System.ValueType" or "System.Enum";
        _valueTypes[key] = isValue;
        if (type.BaseType?.FullName == "System.MulticastDelegate")
        {
            _delegates.Add(key);
        }
    }

    private static bool HostIsDelegate(string fullName)
    {
        Type? type = ResolveHostType(fullName);
        return type is not null && type.BaseType == typeof(MulticastDelegate);
    }

    private static bool? HostIsValueType(string fullName) => ResolveHostType(fullName)?.IsValueType;

    private static Type? ResolveHostType(string fullName)
    {
        string clr = fullName.Replace('/', '+');
        foreach (System.Reflection.Assembly host in new[]
                 {
                     typeof(object).Assembly,
                     typeof(BindingTypeIndex).Assembly,
                     typeof(UnityEngine.Object).Assembly,
                 })
        {
            Type? type = host.GetType(clr, throwOnError: false);
            if (type is not null)
            {
                return type;
            }
        }

        foreach (System.Reflection.Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = loaded.GetName().Name;
            if (name is null || (!name.StartsWith("System.", StringComparison.Ordinal) && name != "System"))
            {
                continue;
            }

            Type? type = loaded.GetType(clr, throwOnError: false);
            if (type is not null)
            {
                return type;
            }
        }

        return null;
    }

    private readonly struct TypeKey : IEquatable<TypeKey>
    {
        public TypeKey(string assemblyName, string fullName)
        {
            AssemblyName = assemblyName;
            FullName = fullName;
        }

        public string AssemblyName { get; }

        public string FullName { get; }

        public bool Equals(TypeKey other) =>
            StringComparer.OrdinalIgnoreCase.Equals(AssemblyName, other.AssemblyName) &&
            StringComparer.Ordinal.Equals(FullName, other.FullName);

        public override bool Equals(object? obj) => obj is TypeKey other && Equals(other);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            hc.Add(AssemblyName, StringComparer.OrdinalIgnoreCase);
            hc.Add(FullName, StringComparer.Ordinal);
            return hc.ToHashCode();
        }
    }
}

/// <summary>
/// Load-time IL rewriting for the binding gaps between the game's .NET Framework-era BCL usage and .NET 10:
/// <list type="bullet">
/// <item>Delegate <c>BeginInvoke</c>/<c>EndInvoke</c> are runtime-implemented stubs that throw
/// <see cref="PlatformNotSupportedException"/> and cannot carry an IL body (the CLR rejects one). Their definitions are
/// removed from bundle delegate types when no unsupported references remain, and call sites (including framework
/// delegates) are retargeted to <see cref="BclCompat.BeginInvoke"/> / <see cref="BclCompat.EndInvoke"/>.</item>
/// <item><c>AppDomainSetup.get/set_ApplicationBase</c> and <c>AppDomain.CreateDomain</c>/<c>DoCallBack</c> call sites
/// are retargeted to <see cref="BclCompat"/>, and <c>System.CrossAppDomainDelegate</c> references are redirected.</item>
/// <item><c>AppDomain.DefineDynamicAssembly</c> call sites are retargeted to <see cref="BclCompat.DefineDynamicAssembly"/>,
/// and the removed <c>AssemblyBuilder.DefineDynamicModule(string, bool|string)</c> overloads to
/// <see cref="BclCompat.DefineDynamicModule(AssemblyBuilder, string, bool)"/>.</item>
/// <item><c>__Internal</c> P/Invokes become managed stubs that record the call, zero <c>out</c> parameters, and return
/// the default value.</item>
/// </list>
/// Only the bytes given are changed; the bundle itself is never written.
/// </summary>
public static class BindingRewriter
{
    private const string AsyncCallbackName = "System.AsyncCallback";
    private const string AsyncResultName = "System.IAsyncResult";
    private const string ObjectName = "System.Object";
    private const string VoidName = "System.Void";

    /// <summary>
    /// Returns the rewritten image, or the original bytes when nothing needed changing. <paramref name="report"/>
    /// describes the changes.
    /// </summary>
    public static byte[] Rewrite(byte[] image, BindingTypeIndex index, out BindingRewriteReport report)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(index);

        using var input = new MemoryStream(image, writable: false);
        using AssemblyDefinition asm = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { InMemory = true, ReadSymbols = false });
        ModuleDefinition module = asm.MainModule;
        string currentAssembly = asm.Name.Name;

        int removed = 0;
        int delegateSites = 0;
        int appDomainSites = 0;
        int dynamicModules = 0;
        int unsupported = 0;
        int redirects = 0;
        var stubbed = new List<string>();
        var preservedDelegateMembers = new HashSet<MemberKey>();

        var types = new List<TypeDefinition>(module.GetTypes());

        // Redirect removed BCL type references across all declarations, signatures, locals, EH clauses, and IL operands.
        RedirectCompatTypes(module, types, ref redirects);

        // Call sites first: Cecil clears DeclaringType on a method removed from its type, and call-site lowering
        // needs the declaring delegate type of each BeginInvoke/EndInvoke reference. Any unsupported call or
        // non-call reference records its target so the removal pass preserves that method definition.
        foreach (TypeDefinition type in types)
        {
            foreach (MethodDefinition method in type.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                RewriteCallSites(
                    module,
                    method,
                    index,
                    preservedDelegateMembers,
                    ref delegateSites,
                    ref appDomainSites,
                    ref dynamicModules,
                    ref unsupported);
            }
        }

        foreach (TypeDefinition type in types)
        {
            if (!index.IsDelegate(type))
            {
                continue;
            }

            for (int i = type.Methods.Count - 1; i >= 0; i--)
            {
                string name = type.Methods[i].Name;
                if (name is "BeginInvoke" or "EndInvoke" &&
                    !preservedDelegateMembers.Contains(new MemberKey(currentAssembly, type.FullName, name)))
                {
                    type.Methods.RemoveAt(i);
                    removed++;
                }
            }
        }

        foreach (TypeDefinition type in types)
        {
            foreach (MethodDefinition method in type.Methods)
            {
                if (method.IsPInvokeImpl && method.PInvokeInfo?.Module?.Name == "__Internal")
                {
                    stubbed.Add(StubNativeImport(module, method));
                }
            }
        }

        report = new BindingRewriteReport(removed, delegateSites, appDomainSites, stubbed, unsupported, redirects, dynamicModules);
        if (!report.Changed)
        {
            return image;
        }

        using var output = new MemoryStream();
        asm.Write(output);
        return output.ToArray();
    }

    /// <summary>
    /// Mapping of removed BCL types to their compat stand-ins. A matching TypeReference is retargeted in place, so every
    /// member and signature in the module that names it follows.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Type> RemovedTypes = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["System.CrossAppDomainDelegate"] = typeof(CrossAppDomainDelegate),
    };

    private static void RedirectCompatTypes(ModuleDefinition module, IReadOnlyList<TypeDefinition> types, ref int redirects)
    {
        foreach (TypeDefinition type in types)
        {
            RedirectType(module, type.BaseType, ref redirects);
            foreach (InterfaceImplementation iface in type.Interfaces)
            {
                RedirectType(module, iface.InterfaceType, ref redirects);
            }

            RedirectGenericParameters(module, type.GenericParameters, ref redirects);

            foreach (FieldDefinition field in type.Fields)
            {
                RedirectType(module, field.FieldType, ref redirects);
            }

            foreach (PropertyDefinition prop in type.Properties)
            {
                RedirectType(module, prop.PropertyType, ref redirects);
                foreach (ParameterDefinition p in prop.Parameters)
                {
                    RedirectType(module, p.ParameterType, ref redirects);
                }
            }

            foreach (EventDefinition ev in type.Events)
            {
                RedirectType(module, ev.EventType, ref redirects);
            }

            foreach (MethodDefinition method in type.Methods)
            {
                RedirectType(module, method.ReturnType, ref redirects);
                foreach (ParameterDefinition p in method.Parameters)
                {
                    RedirectType(module, p.ParameterType, ref redirects);
                }

                RedirectGenericParameters(module, method.GenericParameters, ref redirects);

                if (!method.HasBody)
                {
                    continue;
                }

                foreach (VariableDefinition variable in method.Body.Variables)
                {
                    RedirectType(module, variable.VariableType, ref redirects);
                }

                foreach (ExceptionHandler eh in method.Body.ExceptionHandlers)
                {
                    RedirectType(module, eh.CatchType, ref redirects);
                }

                foreach (Instruction ins in method.Body.Instructions)
                {
                    switch (ins.Operand)
                    {
                        case TypeReference tr:
                            RedirectType(module, tr, ref redirects);
                            break;
                        case MethodReference mr:
                            RedirectMethodReference(module, mr, ref redirects);
                            break;
                        case FieldReference fr:
                            RedirectType(module, fr.DeclaringType, ref redirects);
                            RedirectType(module, fr.FieldType, ref redirects);
                            break;
                        case CallSite cs:
                            RedirectType(module, cs.ReturnType, ref redirects);
                            foreach (ParameterDefinition p in cs.Parameters)
                            {
                                RedirectType(module, p.ParameterType, ref redirects);
                            }

                            break;
                    }
                }
            }
        }
    }

    private static void RedirectGenericParameters(ModuleDefinition module, Mono.Collections.Generic.Collection<GenericParameter> parameters, ref int redirects)
    {
        foreach (GenericParameter gp in parameters)
        {
            foreach (GenericParameterConstraint constraint in gp.Constraints)
            {
                RedirectType(module, constraint.ConstraintType, ref redirects);
            }
        }
    }

    private static void RedirectMethodReference(ModuleDefinition module, MethodReference mr, ref int redirects)
    {
        RedirectType(module, mr.DeclaringType, ref redirects);
        RedirectType(module, mr.ReturnType, ref redirects);
        foreach (ParameterDefinition p in mr.Parameters)
        {
            RedirectType(module, p.ParameterType, ref redirects);
        }

        if (mr is GenericInstanceMethod gim)
        {
            foreach (TypeReference arg in gim.GenericArguments)
            {
                RedirectType(module, arg, ref redirects);
            }
        }
    }

    private static void RedirectType(ModuleDefinition module, TypeReference? type, ref int redirects)
    {
        if (type is null)
        {
            return;
        }

        if (type is FunctionPointerType fpt)
        {
            RedirectType(module, fpt.ReturnType, ref redirects);
            foreach (ParameterDefinition p in fpt.Parameters)
            {
                RedirectType(module, p.ParameterType, ref redirects);
            }

            return;
        }

        if (type is GenericInstanceType git)
        {
            RedirectType(module, git.ElementType, ref redirects);
            foreach (TypeReference arg in git.GenericArguments)
            {
                RedirectType(module, arg, ref redirects);
            }

            return;
        }

        if (type is OptionalModifierType opt)
        {
            RedirectType(module, opt.ModifierType, ref redirects);
            RedirectType(module, opt.ElementType, ref redirects);
            return;
        }

        if (type is RequiredModifierType req)
        {
            RedirectType(module, req.ModifierType, ref redirects);
            RedirectType(module, req.ElementType, ref redirects);
            return;
        }

        if (type is TypeSpecification spec)
        {
            RedirectType(module, spec.ElementType, ref redirects);
            return;
        }

        if (type is TypeDefinition || !RemovedTypes.TryGetValue(type.FullName, out Type? target))
        {
            return;
        }

        TypeReference imported = module.ImportReference(target);
        type.Namespace = imported.Namespace;
        type.Name = imported.Name;
        type.Scope = imported.Scope;
        redirects++;
    }

    private static void RewriteCallSites(
        ModuleDefinition module,
        MethodDefinition method,
        BindingTypeIndex index,
        HashSet<MemberKey> preservedDelegateMembers,
        ref int delegateSites,
        ref int appDomainSites,
        ref int dynamicModules,
        ref int unsupported)
    {
        ILProcessor il = method.Body.GetILProcessor();
        bool bodyModified = false;

        foreach (Instruction ins in method.Body.Instructions.ToArray())
        {
            if (ins.Operand is not MethodReference mr)
            {
                continue;
            }

            bool isCall = ins.OpCode == OpCodes.Call || ins.OpCode == OpCodes.Callvirt;
            string declaring = mr.DeclaringType is GenericInstanceType generic ? generic.ElementType.FullName : mr.DeclaringType.FullName;

            if (mr.Name is "BeginInvoke" or "EndInvoke" && index.IsDelegate(mr.DeclaringType))
            {
                if (!isCall)
                {
                    // Non-call reference (e.g. ldftn/ldvirtftn): leave untouched and preserve the member definition.
                    unsupported++;
                    preservedDelegateMembers.Add(new MemberKey(BindingTypeIndex.GetAssemblyName(mr.DeclaringType), declaring, mr.Name));
                    continue;
                }

                bool ok = mr.Name == "BeginInvoke"
                    ? RewriteBeginInvoke(module, method, il, ins, mr, index)
                    : RewriteEndInvoke(module, il, ins, mr, index);
                if (ok)
                {
                    delegateSites++;
                    bodyModified = true;
                }
                else
                {
                    unsupported++;
                    preservedDelegateMembers.Add(new MemberKey(BindingTypeIndex.GetAssemblyName(mr.DeclaringType), declaring, mr.Name));
                }

                continue;
            }

            if (!isCall)
            {
                continue;
            }

            if (declaring == "System.AppDomainSetup" && mr.Name is "set_ApplicationBase" or "get_ApplicationBase")
            {
                System.Reflection.MethodInfo target = typeof(BclCompat).GetMethod(mr.Name == "set_ApplicationBase" ? nameof(BclCompat.SetApplicationBase) : nameof(BclCompat.GetApplicationBase))!;
                ins.OpCode = OpCodes.Call;
                ins.Operand = module.ImportReference(target);
                appDomainSites++;
            }
            else if (declaring == "System.AppDomain" && mr.Name == nameof(BclCompat.CreateDomain) && mr.Parameters.Count == 3)
            {
                // Same stack shape (string, reference, reference) -> AppDomain; the stub throws when executed.
                ins.OpCode = OpCodes.Call;
                ins.Operand = module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.CreateDomain))!);
                appDomainSites++;
            }
            else if (declaring == "System.AppDomain" && mr.Name == nameof(BclCompat.DoCallBack) && mr.Parameters.Count == 1)
            {
                // Instance receiver plus one delegate argument maps onto the static (AppDomain, delegate) stub.
                ins.OpCode = OpCodes.Call;
                ins.Operand = module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.DoCallBack))!);
                appDomainSites++;
            }
            else if (declaring == "System.AppDomain" && mr.Name == nameof(BclCompat.DefineDynamicAssembly))
            {
                // .NET Core removed AppDomain.DefineDynamicAssembly. Every overload starts with (AssemblyName,
                // AssemblyBuilderAccess) and only the leading pair is meaningful on this runtime; retarget to the
                // static helper and discard any trailing legacy arguments (Evidence, PermissionSet, directory, ...)
                // that are already on the stack above the receiver.
                if (mr.Parameters.Count >= 2 &&
                    mr.Parameters[0].ParameterType.FullName == "System.Reflection.AssemblyName" &&
                    mr.Parameters[1].ParameterType.FullName == "System.Reflection.Emit.AssemblyBuilderAccess")
                {
                    for (int i = 2; i < mr.Parameters.Count; i++)
                    {
                        il.InsertBefore(ins, il.Create(OpCodes.Pop));
                    }

                    ins.OpCode = OpCodes.Call;
                    ins.Operand = module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.DefineDynamicAssembly))!);
                    appDomainSites++;
                    bodyModified = true;
                }
            }
            else if (declaring == "System.Reflection.Emit.AssemblyBuilder" && mr.Name == nameof(BclCompat.DefineDynamicModule))
            {
                // .NET Core keeps only DefineDynamicModule(string). The (string, bool) and (string, string) overloads
                // are retargeted to a helper that ignores the removed symbol/file-name argument.
                System.Reflection.MethodInfo? target = null;
                if (mr.Parameters.Count == 2 &&
                    mr.Parameters[0].ParameterType.FullName == "System.String")
                {
                    string second = mr.Parameters[1].ParameterType.FullName;
                    if (second == "System.Boolean")
                    {
                        target = typeof(BclCompat).GetMethod(nameof(BclCompat.DefineDynamicModule), new[] { typeof(System.Reflection.Emit.AssemblyBuilder), typeof(string), typeof(bool) });
                    }
                    else if (second == "System.String")
                    {
                        target = typeof(BclCompat).GetMethod(nameof(BclCompat.DefineDynamicModule), new[] { typeof(System.Reflection.Emit.AssemblyBuilder), typeof(string), typeof(string) });
                    }
                }

                if (target is not null)
                {
                    ins.OpCode = OpCodes.Call;
                    ins.Operand = module.ImportReference(target);
                    dynamicModules++;
                    bodyModified = true;
                }
            }
        }

        if (bodyModified)
        {
            ExpandShortBranches(method.Body);
            method.Body.MaxStackSize = Math.Min(ushort.MaxValue, Math.Max(method.Body.MaxStackSize + 4, 8));
        }
    }

    /// <summary>
    /// Lowers <c>callvirt D::BeginInvoke(p1..pn, AsyncCallback, object)</c> to
    /// <c>BclCompat.BeginInvoke(D, object[]{p1..pn}, cb, state)</c>. Mutates <paramref name="ins"/> in place to be the
    /// first instruction of the sequence and inserts the rest after it, so any branch target or exception-handler
    /// boundary pointing to <paramref name="ins"/> or <c>ins.Next</c> stays valid.
    /// </summary>
    private static bool RewriteBeginInvoke(ModuleDefinition module, MethodDefinition method, ILProcessor il, Instruction ins, MethodReference mr, BindingTypeIndex index)
    {
        var ps = mr.Parameters;
        if (ps.Count < 2)
        {
            return false;
        }

        int n = ps.Count - 2;
        if (ps[n].ParameterType.FullName != AsyncCallbackName || ps[n + 1].ParameterType.FullName != ObjectName)
        {
            return false;
        }

        var resolvedTypes = new TypeReference[n];
        var boxed = new bool[n];
        for (int i = 0; i < n; i++)
        {
            TypeReference paramType = ResolveTypeParameter(ps[i].ParameterType, mr.DeclaringType);
            bool? isValue = ParameterIsValueType(paramType, index);
            if (isValue is null)
            {
                return false;
            }

            resolvedTypes[i] = paramType;
            boxed[i] = isValue.Value;
        }

        MethodBody body = method.Body;
        body.InitLocals = true;
        var stateVar = new VariableDefinition(module.TypeSystem.Object);
        var callbackVar = new VariableDefinition(module.ImportReference(typeof(AsyncCallback)));
        body.Variables.Add(stateVar);
        body.Variables.Add(callbackVar);
        var argVars = new VariableDefinition[n];
        for (int i = 0; i < n; i++)
        {
            argVars[i] = new VariableDefinition(resolvedTypes[i]);
            body.Variables.Add(argVars[i]);
        }

        // Mutate the original call instruction in place to be the first instruction of the lowered sequence so that
        // existing branches and EH boundaries targeting `ins` enter at the start of the sequence.
        ins.OpCode = OpCodes.Stloc;
        ins.Operand = stateVar;
        Instruction cursor = ins;

        InsertAfter(il, ref cursor, il.Create(OpCodes.Stloc, callbackVar));
        for (int i = n - 1; i >= 0; i--)
        {
            InsertAfter(il, ref cursor, il.Create(OpCodes.Stloc, argVars[i]));
        }

        InsertAfter(il, ref cursor, il.Create(OpCodes.Ldc_I4, n));
        InsertAfter(il, ref cursor, il.Create(OpCodes.Newarr, module.TypeSystem.Object));
        for (int i = 0; i < n; i++)
        {
            InsertAfter(il, ref cursor, il.Create(OpCodes.Dup));
            InsertAfter(il, ref cursor, il.Create(OpCodes.Ldc_I4, i));
            InsertAfter(il, ref cursor, il.Create(OpCodes.Ldloc, argVars[i]));
            if (boxed[i])
            {
                InsertAfter(il, ref cursor, il.Create(OpCodes.Box, resolvedTypes[i]));
            }

            InsertAfter(il, ref cursor, il.Create(OpCodes.Stelem_Ref));
        }

        InsertAfter(il, ref cursor, il.Create(OpCodes.Ldloc, callbackVar));
        InsertAfter(il, ref cursor, il.Create(OpCodes.Ldloc, stateVar));
        InsertAfter(il, ref cursor, il.Create(OpCodes.Call, module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.BeginInvoke))!)));
        return true;
    }

    /// <summary>
    /// Lowers <c>callvirt D::EndInvoke(IAsyncResult)</c> to <c>BclCompat.EndInvoke(D, IAsyncResult)</c> and converts the
    /// returned object to the declared return type (or pops it for void). Rejects signatures with extra <c>ref</c>/<c>out</c>
    /// parameters so their stack shape is never corrupted.
    /// </summary>
    private static bool RewriteEndInvoke(ModuleDefinition module, ILProcessor il, Instruction ins, MethodReference mr, BindingTypeIndex index)
    {
        if (mr.Parameters.Count != 1 || mr.Parameters[0].ParameterType.FullName != AsyncResultName)
        {
            return false;
        }

        TypeReference ret = ResolveTypeParameter(mr.ReturnType, mr.DeclaringType);
        bool? retIsValue = null;
        bool needsConversion = ret.FullName is not (VoidName or ObjectName);
        if (needsConversion)
        {
            retIsValue = ParameterIsValueType(ret, index);
            if (retIsValue is null)
            {
                return false;
            }
        }

        ins.OpCode = OpCodes.Call;
        ins.Operand = module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.EndInvoke))!);

        if (ret.FullName == VoidName)
        {
            il.InsertAfter(ins, il.Create(OpCodes.Pop));
        }
        else if (needsConversion)
        {
            il.InsertAfter(ins, retIsValue!.Value
                ? il.Create(OpCodes.Unbox_Any, ret)
                : il.Create(OpCodes.Castclass, ret));
        }

        return true;
    }

    private static TypeReference ResolveTypeParameter(TypeReference type, TypeReference declaringType)
    {
        if (type is GenericParameter gp &&
            gp.Type == GenericParameterType.Type &&
            declaringType is GenericInstanceType git &&
            gp.Position < git.GenericArguments.Count)
        {
            return git.GenericArguments[gp.Position];
        }

        return type;
    }

    private static bool? ParameterIsValueType(TypeReference type, BindingTypeIndex index)
    {
        if (type.IsByReference || type.IsPointer || type.IsGenericParameter)
        {
            return null;
        }

        if (type is ArrayType)
        {
            return false;
        }

        return index.IsValueType(type);
    }

    private static void InsertAfter(ILProcessor il, ref Instruction cursor, Instruction next)
    {
        il.InsertAfter(cursor, next);
        cursor = next;
    }

    private static void ExpandShortBranches(MethodBody body)
    {
        foreach (Instruction ins in body.Instructions)
        {
            if (ins.OpCode == OpCodes.Br_S)
            {
                ins.OpCode = OpCodes.Br;
            }
            else if (ins.OpCode == OpCodes.Brfalse_S)
            {
                ins.OpCode = OpCodes.Brfalse;
            }
            else if (ins.OpCode == OpCodes.Brtrue_S)
            {
                ins.OpCode = OpCodes.Brtrue;
            }
            else if (ins.OpCode == OpCodes.Beq_S)
            {
                ins.OpCode = OpCodes.Beq;
            }
            else if (ins.OpCode == OpCodes.Bge_S)
            {
                ins.OpCode = OpCodes.Bge;
            }
            else if (ins.OpCode == OpCodes.Bge_Un_S)
            {
                ins.OpCode = OpCodes.Bge_Un;
            }
            else if (ins.OpCode == OpCodes.Bgt_S)
            {
                ins.OpCode = OpCodes.Bgt;
            }
            else if (ins.OpCode == OpCodes.Bgt_Un_S)
            {
                ins.OpCode = OpCodes.Bgt_Un;
            }
            else if (ins.OpCode == OpCodes.Ble_S)
            {
                ins.OpCode = OpCodes.Ble;
            }
            else if (ins.OpCode == OpCodes.Ble_Un_S)
            {
                ins.OpCode = OpCodes.Ble_Un;
            }
            else if (ins.OpCode == OpCodes.Blt_S)
            {
                ins.OpCode = OpCodes.Blt;
            }
            else if (ins.OpCode == OpCodes.Blt_Un_S)
            {
                ins.OpCode = OpCodes.Blt_Un;
            }
            else if (ins.OpCode == OpCodes.Bne_Un_S)
            {
                ins.OpCode = OpCodes.Bne_Un;
            }
            else if (ins.OpCode == OpCodes.Leave_S)
            {
                ins.OpCode = OpCodes.Leave;
            }
        }
    }

    /// <summary>
    /// Replaces a <c>__Internal</c> P/Invoke with a managed stub that calls <see cref="BclCompat.UnresolvedNative"/>,
    /// zeroes any <c>out</c> parameters, and returns the default value of the declared return type. Returns the
    /// <c>library!entry</c> name.
    /// </summary>
    private static string StubNativeImport(ModuleDefinition module, MethodDefinition method)
    {
        string entry = method.PInvokeInfo?.EntryPoint ?? method.Name;
        method.PInvokeInfo = null;
        method.IsPInvokeImpl = false;
        method.ImplAttributes = MethodImplAttributes.IL | MethodImplAttributes.Managed;
        method.Body = new MethodBody(method) { InitLocals = true };

        ILProcessor il = method.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldstr, "__Internal"));
        il.Append(il.Create(OpCodes.Ldstr, entry));
        il.Append(il.Create(OpCodes.Call, module.ImportReference(typeof(BclCompat).GetMethod(nameof(BclCompat.UnresolvedNative))!)));

        foreach (ParameterDefinition p in method.Parameters)
        {
            if (!p.IsOut || p.ParameterType is not ByReferenceType byRef)
            {
                continue;
            }

            il.Append(il.Create(OpCodes.Ldarg, p));
            TypeReference elem = byRef.ElementType;
            if (elem.IsPointer)
            {
                il.Append(il.Create(OpCodes.Ldc_I4_0));
                il.Append(il.Create(OpCodes.Conv_U));
                il.Append(il.Create(OpCodes.Stind_I));
            }
            else
            {
                il.Append(il.Create(OpCodes.Initobj, elem));
            }
        }

        if (method.ReturnType.FullName == VoidName)
        {
            il.Append(il.Create(OpCodes.Ret));
        }
        else if (method.ReturnType.IsPointer)
        {
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Conv_U));
            il.Append(il.Create(OpCodes.Ret));
        }
        else
        {
            var local = new VariableDefinition(method.ReturnType);
            method.Body.Variables.Add(local);
            il.Append(il.Create(OpCodes.Ldloca_S, local));
            il.Append(il.Create(OpCodes.Initobj, method.ReturnType));
            il.Append(il.Create(OpCodes.Ldloc, local));
            il.Append(il.Create(OpCodes.Ret));
        }

        return "__Internal!" + entry;
    }

    private readonly struct MemberKey : IEquatable<MemberKey>
    {
        public MemberKey(string assemblyName, string typeFullName, string methodName)
        {
            AssemblyName = assemblyName;
            TypeFullName = typeFullName;
            MethodName = methodName;
        }

        public string AssemblyName { get; }

        public string TypeFullName { get; }

        public string MethodName { get; }

        public bool Equals(MemberKey other) =>
            StringComparer.OrdinalIgnoreCase.Equals(AssemblyName, other.AssemblyName) &&
            StringComparer.Ordinal.Equals(TypeFullName, other.TypeFullName) &&
            StringComparer.Ordinal.Equals(MethodName, other.MethodName);

        public override bool Equals(object? obj) => obj is MemberKey other && Equals(other);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            hc.Add(AssemblyName, StringComparer.OrdinalIgnoreCase);
            hc.Add(TypeFullName, StringComparer.Ordinal);
            hc.Add(MethodName, StringComparer.Ordinal);
            return hc.ToHashCode();
        }
    }
}
