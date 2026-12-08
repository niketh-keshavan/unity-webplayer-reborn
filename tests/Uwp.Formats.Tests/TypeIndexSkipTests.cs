#nullable enable

using System;
using System.Collections.Generic;
using Uwp.Runtime.Player;

namespace Uwp.Formats.Tests;

/// <summary>
/// Covers the script-type index skip path in SceneLoader without needing a real broken assembly: the key seam throws
/// TypeLoadException for one type, as reading Namespace of a nested type does when a shim field is missing.
/// </summary>
public class TypeIndexSkipTests
{
    [Fact]
    public void TypeWhoseKeyThrowsTypeLoadException_IsSkippedAndReported()
    {
        var index = new Dictionary<string, List<Type>>(StringComparer.Ordinal);
        var errors = new List<string>();
        Type broken = typeof(System.Text.StringBuilder);
        Type good = typeof(int);

        string KeyOf(Type t)
        {
            if (t == broken)
            {
                throw new TypeLoadException("Could not load type 'Outer+Nested' (missing shim field)");
            }

            return t.FullName!;
        }

        SceneLoader.AddTypeToIndex(index, broken, "Assembly-CSharp", errors, KeyOf);
        SceneLoader.AddTypeToIndex(index, good, "Assembly-CSharp", errors, KeyOf);

        Assert.False(index.ContainsKey(broken.FullName!), "the unresolvable type must not be indexed");
        Assert.True(index.ContainsKey("System.Int32"), "the rest of the assembly must still be indexed");
        Assert.Single(index);
        Assert.Single(errors);
        Assert.Equal("Assembly-CSharp: Could not load type 'Outer+Nested' (missing shim field)", errors[0]);
    }

    [Fact]
    public void TypesWithSameKey_AreGroupedUnderOneKey()
    {
        var index = new Dictionary<string, List<Type>>(StringComparer.Ordinal);
        var errors = new List<string>();

        SceneLoader.AddTypeToIndex(index, typeof(int), "A", errors, t => "same");
        SceneLoader.AddTypeToIndex(index, typeof(long), "A", errors, t => "same");

        Assert.Empty(errors);
        Assert.Equal(2, index["same"].Count);
    }
}
