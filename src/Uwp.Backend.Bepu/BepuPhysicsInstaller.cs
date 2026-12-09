// Public entry point for hosts (uwp play / run-headless). PhysicsRuntime is internal to the UnityEngine shim,
// so the host installs the Bepu backend through this class.
using System;
using UnityEngine;

namespace Uwp.Backend.Bepu
{
    public static class BepuPhysicsInstaller
    {
        /// <summary>Replaces the shim's physics backend with the BepuPhysics v2 backend. Call before the player boots.
        /// Not installing it keeps the built-in kinematic query backend. A Bepu backend installed by an earlier call
        /// is disposed first, so installing twice does not leak a Simulation and its BufferPool.</summary>
        public static void Install()
        {
            (PhysicsRuntime.Backend as IDisposable)?.Dispose();
            PhysicsRuntime.Backend = new BepuPhysicsBackend();
        }
    }
}
