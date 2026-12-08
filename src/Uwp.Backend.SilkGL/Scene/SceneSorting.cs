#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Uwp.Backend.SilkGL;

/// <summary>Ordering rules for cameras and draws. Pure logic, no GL.</summary>
public static class SceneSorting
{
    /// <summary>Enabled cameras on active GameObjects by ascending depth. Ties keep their input order (stable).</summary>
    public static List<Camera> SortCameras(IEnumerable<Camera> cameras)
    {
        return cameras
            .Where(c => c != null && c.enabled && c.gameObject != null && c.gameObject.activeInHierarchy)
            .OrderBy(c => c.depth)
            .ToList();
    }

    /// <summary>Opaque draws front-to-back (nearest first) to minimize overdraw.</summary>
    public static List<T> SortOpaque<T>(IEnumerable<T> items, Func<T, float> distance)
    {
        return items.OrderBy(distance).ToList();
    }

    /// <summary>Transparent draws back-to-front (farthest first) for correct blending.</summary>
    public static List<T> SortTransparent<T>(IEnumerable<T> items, Func<T, float> distance)
    {
        return items.OrderByDescending(distance).ToList();
    }
}
