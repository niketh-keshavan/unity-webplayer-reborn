#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Uwp.Runtime.Hosting;

/// <summary>
/// Runtime helpers that game assemblies are rewritten to call by <see cref="BindingRewriter"/>. They stand in for
/// members that .NET Core does not provide (or provides only as runtime stubs that throw
/// <see cref="PlatformNotSupportedException"/>). Game code never references this type directly; it is reached only
/// through the rewritten call sites and stubs, and the load context resolves the <c>Uwp.Runtime</c> assembly name to
/// this assembly.
/// </summary>
public static class BclCompat
{
    private static readonly object Gate = new();
    private static readonly List<string> UnresolvedNatives = new();
    private static readonly ConditionalWeakTable<object, string> ApplicationBases = new();
    private static int _beginInvokeCalls;
    private static int _unresolvedNativeCalls;
    private static int _dynamicAssemblyCalls;

    /// <summary>Number of delegate <c>BeginInvoke</c> calls executed through <see cref="BeginInvoke"/>.</summary>
    public static int BeginInvokeCalls => Volatile.Read(ref _beginInvokeCalls);

    /// <summary>Number of dynamic assemblies defined through <see cref="DefineDynamicAssembly"/>.</summary>
    public static int DynamicAssemblyCalls => Volatile.Read(ref _dynamicAssemblyCalls);

    /// <summary>Number of calls that reached a managed stub for an unresolved <c>__Internal</c> P/Invoke.</summary>
    public static int UnresolvedNativeCalls => Volatile.Read(ref _unresolvedNativeCalls);

    /// <summary>Distinct <c>library!entry</c> names of <c>__Internal</c> P/Invokes that were called, in first-call order.</summary>
    public static IReadOnlyList<string> UnresolvedNativeEntries
    {
        get
        {
            lock (Gate)
            {
                return UnresolvedNatives.ToArray();
            }
        }
    }

    /// <summary>
    /// Replacement for <c>Delegate.BeginInvoke</c>. Runs the delegate synchronously and returns an already-completed
    /// <see cref="IAsyncResult"/>; the callback, if any, is invoked before returning, as the completion of a
    /// synchronous operation.
    /// </summary>
    public static IAsyncResult BeginInvoke(Delegate target, object?[] args, AsyncCallback? callback, object? state)
    {
        ThrowIfReceiverNull(target);
        Interlocked.Increment(ref _beginInvokeCalls);

        object? result = null;
        Exception? error = null;
        try
        {
            result = target.DynamicInvoke(args);
        }
        catch (System.Reflection.TargetInvocationException ex)
        {
            error = ex.InnerException ?? ex;
        }
        catch (Exception ex)
        {
            error = ex;
        }

        var completed = new CompletedAsyncResult(target, state, result, error);
        callback?.Invoke(completed);
        return completed;
    }

    /// <summary>Replacement for <c>Delegate.EndInvoke</c>: returns the stored result or rethrows the stored exception.</summary>
    public static object? EndInvoke(Delegate target, IAsyncResult asyncResult)
    {
        ThrowIfReceiverNull(target);
        ArgumentNullException.ThrowIfNull(asyncResult);
        if (asyncResult is not CompletedAsyncResult completed || !ReferenceEquals(completed.Target, target))
        {
            throw new ArgumentException("The IAsyncResult was not produced by this delegate's BeginInvoke.", nameof(asyncResult));
        }

        completed.DisposeWaitHandle();

        if (completed.Error is not null)
        {
            ExceptionDispatchInfo.Throw(completed.Error);
        }

        return completed.Result;
    }

    /// <summary>Replacement for <c>AppDomainSetup.set_ApplicationBase</c>; the value is kept per setup object.</summary>
    public static void SetApplicationBase(object setup, string? value)
    {
        ThrowIfReceiverNull(setup);
        if (value is null)
        {
            ApplicationBases.Remove(setup);
        }
        else
        {
            ApplicationBases.AddOrUpdate(setup, value);
        }
    }

    /// <summary>Replacement for <c>AppDomainSetup.get_ApplicationBase</c>.</summary>
    public static string? GetApplicationBase(object setup)
    {
        ThrowIfReceiverNull(setup);
        return ApplicationBases.TryGetValue(setup, out string? value) ? value : null;
    }

    /// <summary>
    /// Replacement for <c>AppDomain.CreateDomain(string, Evidence, AppDomainSetup)</c>, which .NET Core removed. The
    /// call site binds; executing it throws, because the Unity Web Player has no second application domain to offer.
    /// </summary>
    public static AppDomain CreateDomain(string? friendlyName, object? evidence, object? setup) =>
        throw new PlatformNotSupportedException(
            $"AppDomain.CreateDomain('{friendlyName}') is not available on this runtime (.NET 10 has no secondary application domains).");

    /// <summary>
    /// Replacement for the instance method <c>AppDomain.DoCallBack(CrossAppDomainDelegate)</c>, removed in .NET Core.
    /// Binds at prepare time; executing it throws.
    /// </summary>
    public static void DoCallBack(AppDomain domain, CrossAppDomainDelegate callBackDelegate)
    {
        ThrowIfReceiverNull(domain);
        throw new PlatformNotSupportedException("AppDomain.DoCallBack is not available on this runtime.");
    }

    /// <summary>
    /// Replacement for <c>AppDomain.DefineDynamicAssembly(AssemblyName, AssemblyBuilderAccess)</c>, which .NET Core
    /// removed. The current domain has no meaning to Reflection.Emit on this runtime, so the receiver is ignored and
    /// the assembly is defined as collectible: game assemblies are loaded into a collectible load context, and a
    /// non-collectible dynamic assembly may not reference their types. <c>Save</c> and <c>RunAndSave</c> (2 and 3)
    /// require saving, which this runtime does not support, so they map to the same collectible path.
    /// </summary>
    public static AssemblyBuilder DefineDynamicAssembly(AppDomain domain, AssemblyName name, AssemblyBuilderAccess access)
    {
        ThrowIfReceiverNull(domain);
        ArgumentNullException.ThrowIfNull(name);
        Interlocked.Increment(ref _dynamicAssemblyCalls);

        return AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.RunAndCollect);
    }

    /// <summary>
    /// Replacement for the removed <c>AssemblyBuilder.DefineDynamicModule(string, bool)</c> overload. .NET Core keeps
    /// only <c>DefineDynamicModule(string)</c>; symbol emission is not supported, so the flag is ignored.
    /// </summary>
    public static ModuleBuilder DefineDynamicModule(AssemblyBuilder builder, string name, bool emitSymbolInfo)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(name);
        return builder.DefineDynamicModule(name);
    }

    /// <summary>
    /// Replacement for the removed <c>AssemblyBuilder.DefineDynamicModule(string, string)</c> overload. The file name
    /// is irrelevant without saving, so only the module name is used.
    /// </summary>
    public static ModuleBuilder DefineDynamicModule(AssemblyBuilder builder, string name, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(name);
        return builder.DefineDynamicModule(name);
    }

    /// <summary>
    /// Managed stub body for a rewritten <c>__Internal</c> P/Invoke. Records the call and returns; the caller receives
    /// the default value of the declared return type. No native code runs.
    /// </summary>
    public static void UnresolvedNative(string library, string entry)
    {
        Interlocked.Increment(ref _unresolvedNativeCalls);
        string key = library + "!" + entry;
        lock (Gate)
        {
            if (!UnresolvedNatives.Contains(key))
            {
                UnresolvedNatives.Add(key);
            }
        }
    }

    private static void ThrowIfReceiverNull(object? receiver)
    {
        if (receiver is null)
        {
            throw new NullReferenceException("Object reference not set to an instance of an object.");
        }
    }

    private sealed class CompletedAsyncResult : IAsyncResult
    {
        private ManualResetEvent? _wait;

        public CompletedAsyncResult(Delegate target, object? state, object? result, Exception? error)
        {
            Target = target;
            AsyncState = state;
            Result = result;
            Error = error;
        }

        public Delegate Target { get; }

        public object? AsyncState { get; }

        public WaitHandle AsyncWaitHandle
        {
            get
            {
                ManualResetEvent? existing = Volatile.Read(ref _wait);
                if (existing is not null)
                {
                    return existing;
                }

                var created = new ManualResetEvent(initialState: true);
                ManualResetEvent? prior = Interlocked.CompareExchange(ref _wait, created, null);
                if (prior is not null)
                {
                    created.Dispose();
                    return prior;
                }

                return created;
            }
        }

        public bool CompletedSynchronously => true;

        public bool IsCompleted => true;

        public object? Result { get; }

        public Exception? Error { get; }

        public void DisposeWaitHandle()
        {
            Interlocked.Exchange(ref _wait, null)?.Dispose();
        }
    }
}

/// <summary>
/// Stand-in for <c>System.CrossAppDomainDelegate</c>, which .NET Core removed. Game code that names the mscorlib type is
/// retargeted to this one by <see cref="BindingRewriter"/>.
/// </summary>
public delegate void CrossAppDomainDelegate();
