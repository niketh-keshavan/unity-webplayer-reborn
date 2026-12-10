#nullable enable

using System.Reflection;

namespace Uwp.Runtime.Hosting;

/// <summary>
/// Stand-ins for the script runtime libraries Unity ships beside its players: <c>Boo.Lang</c> 2.0.0.0 and
/// <c>UnityScript.Lang</c> 1.0.0.0. They cover only the members the bundled games reference. Used when a bundle needs one
/// of them and does not ship its own copy.
/// </summary>
public static class LangStubs
{
    /// <summary>Simple name of the Boo runtime stub; game MemberRefs bind to it.</summary>
    public const string BooLangName = "Boo.Lang";

    /// <summary>Simple name of the UnityScript runtime stub; game MemberRefs bind to it.</summary>
    public const string UnityScriptLangName = "UnityScript.Lang";

    /// <summary>The Boo.Lang stub assembly (shared from the default context).</summary>
    public static Assembly BooLang { get; } = typeof(Boo.Lang.DuckTypedAttribute).Assembly;

    /// <summary>The UnityScript.Lang stub assembly (shared from the default context).</summary>
    public static Assembly UnityScriptLang { get; } = typeof(UnityScript.Lang.Array).Assembly;

    /// <summary>Returns the stub for an exact simple name, or null when the name is not a stubbed runtime library.</summary>
    public static Assembly? Find(string simpleName) => simpleName switch
    {
        BooLangName => BooLang,
        UnityScriptLangName => UnityScriptLang,
        _ => null,
    };
}
