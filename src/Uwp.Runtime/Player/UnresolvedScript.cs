#nullable enable

using System.Collections.Generic;

namespace Uwp.Runtime.Player;

/// <summary>Why a MonoBehaviour's script could not be bound to a managed type.</summary>
public enum ScriptResolutionFailure
{
    /// <summary>
    /// <c>m_Script</c> is a null PPtr: the script was missing when the game was built. Unity skips these behaviours too
    /// ("The referenced script on this Behaviour is missing").
    /// </summary>
    MissingScriptReference,

    /// <summary><c>m_Script</c> points into a file the bundle does not ship, or at an object that is not a MonoScript.</summary>
    ScriptReferenceUnresolved,

    /// <summary>
    /// The bundle ships no managed assemblies at all (a streamed scene or asset bundle). Its scripts live in the
    /// player bundle that loads it; pass that bundle as the host.
    /// </summary>
    NoGameAssemblies,

    /// <summary>The MonoScript names an assembly the bundle (and host, if any) does not ship.</summary>
    AssemblyNotInBundle,

    /// <summary>The named assembly is in the bundle but failed to load; the detail carries the load error.</summary>
    AssemblyLoadFailed,

    /// <summary>The assembly loaded but defines no type with the MonoScript's namespace and class name.</summary>
    TypeNotFound,

    /// <summary>The assembly defines the type but the runtime could not load it (typically a missing reference).</summary>
    TypeLoadFailed,
}

/// <summary>
/// One script the loader could not bind, with the number of MonoBehaviours skipped because of it.
/// Reported per run in <c>run-headless --json</c> (<c>Report.UnresolvedScripts</c>).
/// </summary>
/// <param name="ClassName">MonoScript m_ClassName (empty when the reference itself did not resolve).</param>
/// <param name="Namespace">MonoScript m_Namespace.</param>
/// <param name="AssemblyName">MonoScript m_AssemblyName as stored (usually with <c>.dll</c>).</param>
/// <param name="Reason">Failure category.</param>
/// <param name="Detail">Human-readable cause: the load error, the missing reference or the unresolved file.</param>
/// <param name="Behaviours">MonoBehaviours skipped because of this script.</param>
public sealed record UnresolvedScript(
    string ClassName,
    string Namespace,
    string AssemblyName,
    ScriptResolutionFailure Reason,
    string Detail,
    int Behaviours)
{
    /// <summary>"Ns.Class (Assembly.dll)", or the detail when the script has no class name.</summary>
    public string Describe()
    {
        if (ClassName.Length == 0)
        {
            return Reason == ScriptResolutionFailure.MissingScriptReference ? "<no script>" : "<unresolved script>";
        }

        string name = Namespace.Length == 0 ? ClassName : Namespace + "." + ClassName;
        return $"{name} ({AssemblyName})";
    }
}

/// <summary>Optional companion to <see cref="ISceneLoader"/>: the scripts the loader could not bind so far.</summary>
public interface ISceneLoaderScriptDiagnostics
{
    /// <summary>Every unresolved script, in the order first seen, with skipped-behaviour counts.</summary>
    IReadOnlyList<UnresolvedScript> UnresolvedScripts { get; }
}
