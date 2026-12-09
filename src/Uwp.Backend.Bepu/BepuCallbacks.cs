// Bepu v2 callbacks used by BepuPhysicsBackend. Both are structs because Bepu specialises on them.
// The backend is single-threaded (no IThreadDispatcher), so the callbacks may touch backend state.
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;

namespace Uwp.Backend.Bepu
{
    /// <summary>Pair filter, contact recorder and material source. Decisions live in BepuPhysicsBackend.</summary>
    internal struct BepuNarrowPhase : INarrowPhaseCallbacks
    {
        public BepuPhysicsBackend Backend;

        public void Initialize(Simulation simulation)
        {
        }

        public bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin)
        {
            return Backend.AllowPair(a, b);
        }

        public bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB)
        {
            return Backend.AllowPair(pair.A, pair.B, childIndexA, childIndexB);
        }

        public bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold,
                                                        out PairMaterialProperties pairMaterial)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            // Pair-level manifold: offsets are relative to the collidable's pose (Bepu's nonconvex reduction
            // moves compound child offsets into parent space before this callback). Contacts are recorded once
            // here, attributed to the child collider nearest each contact point.
            return Backend.ConfigureManifoldPair(pair, ref manifold, out pairMaterial);
        }

        public bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB,
                                             ref ConvexContactManifold manifold)
        {
            PairMaterialProperties material;
            return Backend.ConfigureManifold(pair, childIndexA, childIndexB, ref manifold, out material);
        }

        public void OnChildPairCompleted(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB,
                                         ref ConvexContactManifold manifold)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Integrator hook. Gravity, damping and per-body useGravity are applied by the backend before
    /// each step (see BepuPhysicsBackend.Step), so Bepu's own pose integration runs with zero gravity and
    /// no damping. Velocities are therefore left untouched here.</summary>
    internal struct BepuPoseIntegrator : IPoseIntegratorCallbacks
    {
        public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public bool AllowSubstepsForUnconstrainedBodies => false;
        public bool IntegrateVelocityForKinematics => false;

        public void Initialize(Simulation simulation)
        {
        }

        public void PrepareForIntegration(float dt)
        {
        }

        public void IntegrateVelocity(System.Numerics.Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation,
                                      BodyInertiaWide localInertia, System.Numerics.Vector<int> integrationMask,
                                      int workerIndex, System.Numerics.Vector<float> dt, ref BodyVelocityWide velocity)
        {
        }
    }
}
