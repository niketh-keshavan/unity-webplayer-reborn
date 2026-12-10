using System.Collections.Generic;
using Uwp.Runtime.Player;
using Xunit;

namespace Uwp.Formats.Tests;

public sealed class ValueBinderIntegerTests
{
    private sealed class IntegerFields
    {
        public int Id = -1;
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(2147483647u)]
    [InlineData(2147483648u)]
    [InlineData(3765960459u)]
    [InlineData(uint.MaxValue)]
    public void UInt32BindsToInt32PreservingBits(uint raw)
    {
        var warnings = new List<string>();
        var binder = new ValueBinder(_ => null, (_, message) => warnings.Add(message));
        var target = new IntegerFields();

        Assert.True(binder.Set(target, nameof(IntegerFields.Id), raw));
        Assert.Equal(raw, unchecked((uint)target.Id));
        Assert.Empty(warnings);
    }

    [Fact]
    public void OtherOverflowingNumericConversionsRemainChecked()
    {
        var binder = new ValueBinder(_ => null, (_, _) => { });
        Assert.False(binder.TryConvert(2147483648d, typeof(int), out _));
        Assert.False(binder.TryConvert(4294967296UL, typeof(int), out _));
        Assert.False(binder.TryConvert(uint.MaxValue, typeof(short), out _));
    }
}
