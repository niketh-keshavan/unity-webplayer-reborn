using UnityEngine;
using UnityEngine.Internal;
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
            Assert.Equal(1, trail.PointCount);
            go.transform.position = Vector3.right;
            ParticleRuntime.Tick(0.25f);
            Assert.Equal(2, trail.PointCount);
            ParticleRuntime.Tick(0.625f);
            Assert.Equal(1, trail.PointCount);
            Assert.Equal(Vector3.right, trail.Points[0].Position);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Fact]
    public void InfiniteTimeKeepsPointsAndKeepsSampling()
    {
        var go = new GameObject("trail-infinite-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = float.PositiveInfinity;
            trail.minVertexDistance = 0.5f;
            ParticleRuntime.Tick(0.1f);
            go.transform.position = Vector3.right;
            ParticleRuntime.Tick(0.1f);
            Assert.Equal(2, trail.PointCount);

            ParticleRuntime.Tick(1000f);
            Assert.Equal(2, trail.PointCount);

            go.transform.position = Vector3.right * 2;
            ParticleRuntime.Tick(0.1f);
            Assert.Equal(3, trail.PointCount);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Fact]
    public void ExpiryKeepsTheNewestPointsWhenTheBacklogCompacts()
    {
        var go = new GameObject("trail-compact-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.5f;
            trail.minVertexDistance = 0.01f;
            for (int i = 1; i <= 200; i++)
            {
                go.transform.position = new Vector3(i * 0.1f, 0, 0);
                ParticleRuntime.Tick(0.01f);
            }

            Assert.InRange(trail.PointCount, 49, 52);
            Assert.Equal(new Vector3(20f, 0, 0), trail.Points[trail.PointCount - 1].Position);
            Assert.InRange(trail.Points[0].Position.x, 14.9f, 15.1f);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Fact]
    public void AutodestructDestroysAStationaryTrailAfterItsTime()
    {
        var go = new GameObject("trail-autodestruct-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.5f;
            trail.autodestruct = true;
            ParticleRuntime.Tick(0.25f); // one sample, then the object stays still
            Assert.Equal(1, trail.PointCount);
            Assert.False(go.m_IsDestroyed);

            ParticleRuntime.Tick(0.3f);
            Assert.False(go.m_IsDestroyed);

            ParticleRuntime.Tick(0.3f);
            Assert.Equal(0, trail.PointCount);
            Scheduler.Tick(0f); // runs the destroy queue
            Assert.True(go.m_IsDestroyed);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Fact]
    public void AutodestructDestroysANeverMovedObjectAfterItsTime()
    {
        var go = new GameObject("trail-autodestruct-still-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.5f;
            trail.autodestruct = true;
            ParticleRuntime.Tick(0.5f);
            Assert.Equal(1, trail.PointCount);
            Assert.False(go.m_IsDestroyed);

            ParticleRuntime.Tick(0.5f);
            Assert.Equal(0, trail.PointCount);
            Scheduler.Tick(0f);
            Assert.True(go.m_IsDestroyed);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Fact]
    public void AutodestructKeepsAMovingTrailAlive()
    {
        var go = new GameObject("trail-autodestruct-moving-test");
        try
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.5f;
            trail.minVertexDistance = 0.1f;
            trail.autodestruct = true;
            for (int i = 1; i <= 10; i++)
            {
                go.transform.position = new Vector3(i, 0, 0);
                ParticleRuntime.Tick(0.2f);
            }

            Assert.False(go.m_IsDestroyed);
            Assert.True(trail.PointCount > 1);
        }
        finally { Object.DestroyImmediate(go); }
    }
}
