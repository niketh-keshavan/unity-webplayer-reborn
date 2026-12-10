using UnityEngine;
using Xunit;

namespace UnityEngine.Tests;

public class TrailSimulationTests
{
    [Fact]
    public void TrailSamplesDistanceAndExpiresWorldSpacePoints()
    {
        var go = new GameObject("trail-simulation-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 1f;
            trail.minVertexDistance = 0.5f;
            ParticleRuntime.Tick(0.25f);
            go.transform.position = new Vector3(0.25f, 0, 0);
            ParticleRuntime.Tick(0.25f);
            Assert.Single(trail.Points);
            go.transform.position = Vector3.right;
            ParticleRuntime.Tick(0.25f);
            Assert.Equal(2, trail.Points.Count);
            ParticleRuntime.Tick(0.625f);
            Assert.Equal(Vector3.right, Assert.Single(trail.Points).Position);
        }
        finally { Object.DestroyImmediate(go); }
    }
}
