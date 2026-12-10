using System.Threading.Tasks;
using UnityEngine;
using Xunit;

namespace UnityEngine.Tests;

public class StubHitsTests
{
    private static int first;
    private static int second;

    [Fact]
    public void CountsEachStubBodyOncePerRunAcrossThreads()
    {
        using (var run = StubHits.Begin())
        {
            Parallel.For(0, 100, _ => StubHits.Record("Probe.Method", ref first));
            StubHits.Record("Probe.Method", ref second);
            Assert.Equal(2, run.Counts()["Probe.Method"]);
        }

        using var next = StubHits.Begin();
        Assert.Empty(next.Counts());
        StubHits.Record("Probe.Method", ref first);
        Assert.Equal(1, next.Counts()["Probe.Method"]);
    }
}
