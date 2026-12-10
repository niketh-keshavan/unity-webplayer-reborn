using System.Reflection;
using System.Text.RegularExpressions;

namespace Uwp.ApiGen;

internal sealed class TypePlan(ApiType type, bool existing)
{
    public ApiType Type { get; } = type;
    public bool Existing { get; } = existing;
    public Dictionary<string, (Method Method, long Rank)> Methods { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Field> Fields { get; } = new(StringComparer.Ordinal);
}

internal sealed class Surface
{
    private readonly RuntimeApi[] versions;
    private readonly Dictionary<string, ApiType> shim;
    internal SortedDictionary<string, TypePlan> Plans { get; } = new(StringComparer.Ordinal);
    internal SortedSet<string> Missing { get; } = new(StringComparer.Ordinal);
    internal SortedSet<string> Conflicts { get; } = new(StringComparer.Ordinal);
    internal SortedSet<string> GetterStubs { get; } = new(StringComparer.Ordinal);
    internal SortedDictionary<string, string[]> Presence { get; } = new(StringComparer.Ordinal);

    internal Surface(IEnumerable<RuntimeApi> versions, Dictionary<string, ApiType> shim)
    {
        this.versions = versions.OrderByDescending(v => v.Rank).ThenBy(v => v.Version, StringComparer.Ordinal).ToArray();
        this.shim = shim.Where(e => !e.Value.Generated).ToDictionary(StringComparer.Ordinal);
    }

    internal void Build(References refs)
    {
        foreach (string name in refs.Types) Include(name);
        foreach (var (id, rank) in refs.Members.OrderByDescending(m => m.Value).ThenBy(m => m.Key.Type, StringComparer.Ordinal).ThenBy(m => m.Key.Key, StringComparer.Ordinal))
        {
            var (name, field, key) = id;
            var inShim = Ancestors(shim, name, key.Contains(" .ctor`", StringComparison.Ordinal)).ToArray();
            if (field ? inShim.Any(t => t.Fields.Any(f => f.Key == key && !f.Stub)) :
                inShim.Any(t => t.Methods.Any(m => m.Key == key && !m.Stub))) continue;
            var seen = new List<string>();
            bool found = false;
            foreach (var version in versions)
            {
                foreach (var owner in Ancestors(version.Types, name, key.Contains(" .ctor`", StringComparison.Ordinal)))
                {
                    Field? f = field ? owner.Fields.FirstOrDefault(f => f.Visible && f.Key == key) : null;
                    Method? m = field ? null : owner.Methods.FirstOrDefault(m => m.Visible && m.Key == key);
                    if (f is null && m is null) continue;
                    seen.Add(version.Version);
                    if (!found)
                    {
                        if (f is not null) AddField(owner.Name, f);
                        if (m is not null) AddMethod(owner.Name, m, rank);
                        found = true;
                    }
                    break;
                }
            }
            if (found) Presence[$"{name}::{key}"] = seen.Distinct().ToArray();
            else Missing.Add($"{name}::{key}");
        }
        foreach (var plan in Plans.Values)
        foreach (var (method, _) in plan.Methods.Values)
            if (!plan.Type.Interface && method.Name.StartsWith("get_", StringComparison.Ordinal) && method.Parameters.Length == 0)
                GetterStubs.Add($"{plan.Type.Name}.{method.Name[4..]}");
    }

    private TypePlan? Include(string name)
    {
        if (Plans.TryGetValue(name, out var cached)) return cached;
        var candidates = versions.Where(v => v.Types.TryGetValue(name, out var original) && original.Visible).ToArray();
        bool existing = shim.TryGetValue(name, out var handwritten);
        if (candidates.Length != 0) Presence[name] = candidates.Select(v => v.Version).Distinct().ToArray();
        var shape = handwritten ?? candidates.FirstOrDefault()?.Types[name];
        if (shape is null)
        {
            Missing.Add(name);
            return null;
        }
        var plan = new TypePlan(shape, existing);
        Plans.Add(name, plan);
        if (shape.Parent is not null) Include(shape.Parent);
        if (!existing)
        {
            if (shape.Base is not null) IncludeDependencies(shape.Base);
            foreach (var g in shape.Generics)
                foreach (string constraint in g.Constraints) IncludeDependencies(constraint);
            // Newly declared interfaces and delegates need their complete contract, not only the IL callers' subset.
            if (shape.Interface || shape.Delegate)
                foreach (Method m in shape.Methods.Where(m => m.Visible && (shape.Interface || m.Name == "Invoke")))
                    AddMethod(name, m, 0);
        }
        foreach (var version in candidates)
            foreach (Field field in version.Types[name].Fields.Where(f => f.Visible &&
                (f.Value is not null || (shape.Struct && !f.Flags.HasFlag(FieldAttributes.Static)))))
                AddField(name, field);
        return plan;
    }

    private void IncludeDependencies(string signature)
    {
        foreach (Match match in Regex.Matches(signature, @"[\w.+]+(?:`\d+)?"))
        {
            string name = match.Value;
            if (!shim.ContainsKey(name) && versions.Any(v => v.Types.ContainsKey(name))) Include(name);
        }
    }

    private void AddField(string owner, Field field)
    {
        var plan = Include(owner);
        if (plan is null || plan.Fields.ContainsKey(field.Name)) return;
        if (plan.Existing && plan.Type.Fields.Any(f => f.Name == field.Name && !f.Stub))
        {
            var hand = plan.Type.Fields.First(f => f.Name == field.Name && !f.Stub);
            if (hand.Key != field.Key || (field.Value is not null && field.Value != hand.Value))
                Conflicts.Add($"{owner}.{field.Name}: kept hand-written field ({hand.Key}, {hand.Value}); runtime has ({field.Key}, {field.Value})");
            return;
        }
        if ((plan.Existing && plan.Type.Enum) || plan.Type.Methods.Any(m => !m.Stub && IsProperty(m) && m.Name[4..] == field.Name && plan.Existing))
        {
            Conflicts.Add($"{owner}.{field.Name}: cannot extend hand-written enum or replace hand-written property");
            return;
        }
        plan.Fields.Add(field.Name, field);
        IncludeDependencies(field.Type);
    }

    private void AddMethod(string owner, Method method, long rank)
    {
        var plan = Include(owner);
        if (plan is null || plan.Type.Enum || plan.Type.Delegate && plan.Existing) return;
        // A struct field and a property cannot share a name. Prefer the newest era's field shape;
        // the older property overload is reported rather than emitted.
        string memberName = IsProperty(method) ? method.Name[4..] : method.Name;
        if (plan.Fields.ContainsKey(memberName))
        {
            Conflicts.Add($"{owner}: kept field {memberName}; cannot add property {method.Key}");
            return;
        }
        // C# does not overload on return type, staticness, or accessor kind alone.
        if (plan.Existing)
        {
            var hand = plan.Type.Methods.FirstOrDefault(m => !m.Stub && (m.Slot == method.Slot ||
                (IsProperty(m) && IsProperty(method) && PropertySlot(m) == PropertySlot(method))));
            if (hand is not null)
            {
                if (hand.Key != method.Key)
                    Conflicts.Add($"{owner}: kept hand-written {hand.Key}; cannot add {method.Key}");
                return;
            }
            string sourceName = IsProperty(method) ? method.Name[4..] : method.Name;
            if (plan.Type.Fields.Any(f => !f.Stub && f.Name == sourceName) ||
                plan.Type.Methods.Any(m => !m.Stub && (IsProperty(m) ? m.Name[4..] : m.Name) == sourceName && IsProperty(m) != IsProperty(method)))
            {
                Conflicts.Add($"{owner}: hand-written member occupies name for {method.Key}");
                return;
            }
        }
        if (plan.Type.Static && !method.Static)
        {
            Conflicts.Add($"{owner}: hand-written type is static; cannot add {method.Key}");
            return;
        }
        if (plan.Methods.TryGetValue(method.Slot, out var selected))
        {
            if (method.Key != selected.Method.Key)
                Conflicts.Add($"{owner}: kept {selected.Method.Key}; cannot add {method.Key}");
            return;
        }
        if (method.Type.EndsWith('&') || (method.Flags.HasFlag(MethodAttributes.SpecialName) &&
            method.Name[0] != '.' && !IsProperty(method) && !Emitter.SupportsOperator(method.Name)))
        {
            Missing.Add($"{owner}::{method.Key} (not emitted: unsupported CLR declaration)");
            return;
        }
        plan.Methods.Add(method.Slot, (method, rank));
        IncludeDependencies(method.Type);
        foreach (var parameter in method.Parameters) IncludeDependencies(parameter.Type);
        foreach (var g in method.Generics)
            foreach (string constraint in g.Constraints) IncludeDependencies(constraint);
    }

    internal static bool IsProperty(Method m) => m.Flags.HasFlag(MethodAttributes.SpecialName) &&
        (m.Name.StartsWith("get_", StringComparison.Ordinal) || m.Name.StartsWith("set_", StringComparison.Ordinal));

    /// <summary>True when another generated type in the union surface derives from <paramref name="name"/>.</summary>
    internal bool HasDerived(string name) => Plans.Values.Any(p => p.Type.Base == name);

    /// <summary>
    /// Returns an explicit <c>: base(...)</c> initializer when <paramref name="baseName"/>'s hand-written
    /// declaration has no accessible parameterless constructor (the stubs never run, they only need to compile).
    /// </summary>
    internal string BaseInitializer(string? baseName)
    {
        if (baseName is null || baseName == "System.Object" || !Plans.TryGetValue(baseName, out var plan))
            return "";
        if (!plan.Existing)
            return ""; // Generated types always declare a parameterless constructor.
        Method[] constructors = plan.Type.Methods
            .Where(m => m.Name == ".ctor" && (m.Flags & MethodAttributes.MemberAccessMask) != MethodAttributes.Private)
            .ToArray();
        if (constructors.Length == 0 || constructors.Any(c => c.Parameters.Length == 0))
            return "";
        Method best = constructors.OrderBy(c => c.Parameters.Length).ThenBy(c => c.Key, StringComparer.Ordinal).First();
        return $" : base({string.Join(", ", best.Parameters.Select(p => "default(" + Signatures.CSharp(p.Type.TrimEnd('&')) + ")"))})";
    }

    internal static string PropertySlot(Method m) => $"{m.Name[4..]}({string.Join(",", PropertyIndices(m).Select(p => p.Type))})";
    internal static IEnumerable<Parameter> PropertyIndices(Method m) => m.Name.StartsWith("get_", StringComparison.Ordinal)
        ? m.Parameters : m.Parameters.SkipLast(1);

    private static IEnumerable<ApiType> Ancestors(Dictionary<string, ApiType> types, string name, bool direct)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (string? cur = name; cur is not null && visited.Add(cur) && types.TryGetValue(cur, out var type); cur = type.Base)
        {
            yield return type;
            if (direct) yield break;
        }
    }
}
