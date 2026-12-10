using System;
using UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

public sealed class CameraOcclusionTests
{
    [Fact]
    public void UseOcclusionCullingDefaultsToTrueAndIsWritable()
    {
        var go = new GameObject("Occlusion culling test camera");
        try
        {
            Camera camera = go.AddComponent<Camera>();
            var property = typeof(Camera).GetProperty("useOcclusionCulling", typeof(bool));
            Assert.NotNull(property);
            Assert.True(Assert.IsType<bool>(property.GetValue(camera)));
            property.SetValue(camera, false);
            Assert.False(Assert.IsType<bool>(property.GetValue(camera)));
            property.SetValue(camera, true);
            Assert.True(Assert.IsType<bool>(property.GetValue(camera)));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Fact]
    public void CollisionDetectionMode2DExposesLegacyNoneName()
    {
        Assert.True(Enum.TryParse("None", out CollisionDetectionMode2D none));
        Assert.Equal(0, (int)none);
        Assert.Equal(0, (int)CollisionDetectionMode2D.Discrete);
        Assert.Equal(1, (int)CollisionDetectionMode2D.Continuous);
    }
}
