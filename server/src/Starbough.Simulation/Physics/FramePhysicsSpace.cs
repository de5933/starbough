using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
using Starbough.Simulation.Content;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Physics;

/// <summary>Whether the frame's apparent gravity acts on a body.</summary>
public enum GravityMode : byte
{
    Full,
    None,
}

/// <summary>Result of a ray cast against a physics space.</summary>
public readonly record struct RayHit(double Distance, Vector3d Normal);

/// <summary>
/// One BepuPhysics simulation for one walkable frame, in that frame's local coordinates (single precision is
/// fine here: distances stay within a few hundred metres). Apparent gravity is applied per body, per substep,
/// from a <see cref="GravityField"/> evaluated at the body's own position and velocity, so centrifugal,
/// Coriolis and real gravity all come from the same model as everything else.
/// </summary>
public sealed class FramePhysicsSpace : IDisposable
{
    private readonly BufferPool _pool = new();
    private readonly PhysicsState _state = new();
    private readonly Dictionary<(float, float), TypedIndex> _capsules = [];

    public FramePhysicsSpace(IEnumerable<OrientedBox> staticColliders, IEnumerable<ColliderMesh>? meshColliders = null, int substeps = 4)
    {
        Simulation = BepuPhysics.Simulation.Create(
            _pool,
            new NarrowPhaseCallbacks(_state),
            new PoseIntegratorCallbacks(_state),
            new SolveDescription(velocityIterationCount: 4, substepCount: substeps));

        foreach (var box in staticColliders)
        {
            var shape = Simulation.Shapes.Add(new Box((float)(2 * box.HalfExtents.X), (float)(2 * box.HalfExtents.Y), (float)(2 * box.HalfExtents.Z)));
            Simulation.Statics.Add(new StaticDescription(ToFloat(box.Centre), ToFloat(box.Orientation), shape));
        }

        foreach (var mesh in meshColliders ?? [])
        {
            if (mesh.TriangleCount == 0)
            {
                continue;
            }

            // Bepu's mesh triangles collide on one side only: the side from which they wind clockwise. Content winds
            // counter-clockwise seen from outside (the glTF convention), so swap two corners.
            _pool.Take<Triangle>(mesh.TriangleCount, out var triangles);
            for (var i = 0; i < mesh.TriangleCount; i++)
            {
                var (a, b, c) = mesh.Triangle(i);
                triangles[i] = new Triangle(ToFloat(a), ToFloat(c), ToFloat(b));
            }

            var shape = Simulation.Shapes.Add(new Mesh(triangles, Vector3.One, _pool));
            Simulation.Statics.Add(new StaticDescription(Vector3.Zero, Quaternion.Identity, shape));
        }
    }

    public BepuPhysics.Simulation Simulation { get; }

    /// <summary>The field used for the next step. Set once per tick (it may change with time).</summary>
    public GravityField? Gravity
    {
        get => _state.Field;
        set => _state.Field = value;
    }

    public BodyHandle AddSphere(Vector3d position, Vector3d velocity, double radius, double mass)
    {
        var sphere = new Sphere((float)radius);
        var description = BodyDescription.CreateDynamic(
            new RigidPose(ToFloat(position)),
            new BodyVelocity(ToFloat(velocity)),
            sphere.ComputeInertia((float)mass),
            new CollidableDescription(Simulation.Shapes.Add(sphere), ContinuousDetection.Passive),
            new BodyActivityDescription(0.0001f));
        return Simulation.Bodies.Add(description);
    }

    public BodyHandle AddBox(Vector3d position, Quaterniond orientation, Vector3d velocity, Vector3d size, double mass, Vector3d angularVelocity = default)
    {
        var box = new Box((float)size.X, (float)size.Y, (float)size.Z);
        var description = BodyDescription.CreateDynamic(
            new RigidPose(ToFloat(position), ToFloat(orientation)),
            new BodyVelocity(ToFloat(velocity), ToFloat(angularVelocity)),
            box.ComputeInertia((float)mass),
            new CollidableDescription(Simulation.Shapes.Add(box), ContinuousDetection.Passive),
            new BodyActivityDescription(0.0001f));
        return Simulation.Bodies.Add(description);
    }

    /// <summary>
    /// A box moved by script, not by forces (a sliding door): infinitely massive, it pushes what it meets and nothing
    /// pushes it. Move it with <see cref="SetVelocity"/> and <see cref="SetPosition"/>.
    /// </summary>
    public BodyHandle AddKinematicBox(Vector3d position, Quaterniond orientation, Vector3d size)
    {
        var box = new Box((float)size.X, (float)size.Y, (float)size.Z);
        var description = BodyDescription.CreateKinematic(
            new RigidPose(ToFloat(position), ToFloat(orientation)),
            new CollidableDescription(Simulation.Shapes.Add(box), ContinuousDetection.Passive),
            new BodyActivityDescription(0.01f));
        return Simulation.Bodies.Add(description);
    }

    /// <summary>
    /// An upright capsule that never sleeps, never tips (infinite inertia) and has no contact friction:
    /// the character controller drives its velocity directly.
    /// </summary>
    public BodyHandle AddCharacter(Vector3d position, Quaterniond orientation, double radius, double length, double mass)
    {
        var capsule = new Capsule((float)radius, (float)length);
        var inertia = new BodyInertia { InverseMass = 1f / (float)mass };
        var description = BodyDescription.CreateDynamic(
            new RigidPose(ToFloat(position), ToFloat(orientation)),
            inertia,
            new CollidableDescription(Simulation.Shapes.Add(capsule), ContinuousDetection.Passive),
            new BodyActivityDescription(-1));
        var handle = Simulation.Bodies.Add(description);
        _state.Frictionless.Add(handle);
        return handle;
    }

    /// <summary>Swaps a character's capsule for one of a different length (crouching), keeping its pose.</summary>
    public void SetCapsule(BodyHandle handle, double radius, double length)
    {
        var key = ((float)radius, (float)length);
        if (!_capsules.TryGetValue(key, out var shape))
        {
            shape = Simulation.Shapes.Add(new Capsule(key.Item1, key.Item2));
            _capsules[key] = shape;
        }

        Simulation.Bodies[handle].SetShape(shape);
    }

    public void SetPosition(BodyHandle handle, Vector3d position) =>
        Simulation.Bodies[handle].Pose.Position = ToFloat(position);

    /// <summary>Removes a body, and its shape unless that is a shared (cached) capsule.</summary>
    public void Remove(BodyHandle handle)
    {
        var shape = Simulation.Bodies[handle].Collidable.Shape;
        _state.Frictionless.Remove(handle);
        _state.Modes.Remove(handle);
        Simulation.Bodies.Remove(handle);
        if (!_capsules.ContainsValue(shape))
        {
            Simulation.Shapes.Remove(shape);
        }
    }

    public GravityMode GetGravityMode(BodyHandle handle) =>
        _state.Modes.TryGetValue(handle, out var mode) ? mode : GravityMode.Full;

    /// <summary>Wakes a sleeping body, e.g. because the frame's apparent gravity changed under it.</summary>
    public void Wake(BodyHandle handle)
    {
        var body = Simulation.Bodies[handle];
        if (!body.Awake)
        {
            body.Awake = true;
        }
    }

    public void SetGravityMode(BodyHandle handle, GravityMode mode)
    {
        if (mode == GravityMode.Full)
        {
            _state.Modes.Remove(handle);
        }
        else
        {
            _state.Modes[handle] = mode;
        }
    }

    public BodyReference Body(BodyHandle handle) => Simulation.Bodies[handle];

    public (Vector3d Position, Vector3d Velocity, Quaterniond Orientation) GetState(BodyHandle handle)
    {
        var body = Simulation.Bodies[handle];
        var o = body.Pose.Orientation;
        return (ToDouble(body.Pose.Position), ToDouble(body.Velocity.Linear), new Quaterniond(o.X, o.Y, o.Z, o.W));
    }

    public Vector3d GetAngularVelocity(BodyHandle handle) => ToDouble(Simulation.Bodies[handle].Velocity.Angular);

    public void SetAngularVelocity(BodyHandle handle, Vector3d angularVelocity)
    {
        Wake(handle);
        Simulation.Bodies[handle].Velocity.Angular = ToFloat(angularVelocity);
    }

    public void SetVelocity(BodyHandle handle, Vector3d velocity)
    {
        var body = Simulation.Bodies[handle];
        body.Velocity.Linear = ToFloat(velocity);
        body.Velocity.Angular = Vector3.Zero;
        if (!body.Awake)
        {
            body.Awake = true;
        }
    }

    public void SetOrientation(BodyHandle handle, Quaterniond orientation) =>
        Simulation.Bodies[handle].Pose.Orientation = ToFloat(orientation);

    public void Step(double dt) => Simulation.Timestep((float)dt);

    /// <summary>Nearest hit along a ray, ignoring the given bodies. Direction need not be normalised.</summary>
    public RayHit? RayCast(Vector3d origin, Vector3d direction, double maxDistance, params BodyHandle[] ignore)
    {
        var dir = direction.Normalized();
        var handler = new ClosestHit { Ignore = ignore, T = float.MaxValue };
        Simulation.RayCast(ToFloat(origin), ToFloat(dir), (float)maxDistance, _pool, ref handler);
        return handler.T < float.MaxValue ? new RayHit(handler.T, ToDouble(handler.Normal).Normalized()) : null;
    }

    public void Dispose()
    {
        Simulation.Dispose();
        _pool.Clear();
    }

    internal static Vector3 ToFloat(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
    internal static Quaternion ToFloat(Quaterniond q) => Quaternion.Normalize(new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W));
    internal static Vector3d ToDouble(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>State shared by the (struct) Bepu callbacks.</summary>
    private sealed class PhysicsState
    {
        public GravityField? Field;
        public readonly HashSet<BodyHandle> Frictionless = [];
        public readonly Dictionary<BodyHandle, GravityMode> Modes = [];
        public BepuPhysics.Simulation? Simulation;
    }

    private struct ClosestHit : IRayHitHandler
    {
        public BodyHandle[] Ignore;
        public float T;
        public Vector3 Normal;

        public readonly bool AllowTest(CollidableReference collidable) =>
            collidable.Mobility == CollidableMobility.Static || Array.IndexOf(Ignore, collidable.BodyHandle) < 0;

        public bool AllowTest(CollidableReference collidable, int childIndex) => true;

        public void OnRayHit(in RayData ray, ref float maximumT, float t, Vector3 normal, CollidableReference collidable, int childIndex)
        {
            if (t < T)
            {
                T = t;
                Normal = normal;
                maximumT = t;
            }
        }
    }

    private struct NarrowPhaseCallbacks(PhysicsState state) : INarrowPhaseCallbacks
    {
        public readonly void Initialize(BepuPhysics.Simulation simulation) { }

        public readonly bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin) =>
            a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;

        public readonly bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB) => true;

        public readonly bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties pairMaterial)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            var frictionless = IsFrictionless(pair.A) || IsFrictionless(pair.B);
            pairMaterial = new PairMaterialProperties(frictionless ? 0f : 0.8f, 2f, new SpringSettings(30, 1));
            return true;
        }

        public readonly bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold) => true;

        public readonly void Dispose() { }

        private readonly bool IsFrictionless(CollidableReference c) =>
            c.Mobility != CollidableMobility.Static && state.Frictionless.Contains(c.BodyHandle);
    }

    private struct PoseIntegratorCallbacks(PhysicsState state) : IPoseIntegratorCallbacks
    {
        public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public readonly bool AllowSubstepsForUnconstrainedBodies => true;
        public readonly bool IntegrateVelocityForKinematics => false;

        public readonly void Initialize(BepuPhysics.Simulation simulation) => state.Simulation = simulation;

        public readonly void PrepareForIntegration(float dt) { }

        public readonly void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation,
            BodyInertiaWide localInertia, Vector<int> integrationMask, int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
        {
            var field = state.Field;
            if (field is null)
            {
                return;
            }

            var indexToHandle = state.Simulation!.Bodies.ActiveSet.IndexToHandle;
            Span<float> dvx = stackalloc float[Vector<float>.Count];
            Span<float> dvy = stackalloc float[Vector<float>.Count];
            Span<float> dvz = stackalloc float[Vector<float>.Count];
            for (var lane = 0; lane < Vector<int>.Count; lane++)
            {
                if (integrationMask[lane] == 0)
                {
                    continue;
                }

                var handle = indexToHandle[bodyIndices[lane]];
                if (state.Modes.TryGetValue(handle, out var mode) && mode == GravityMode.None)
                {
                    continue;
                }

                var p = new Vector3d(position.X[lane], position.Y[lane], position.Z[lane]);
                var v = new Vector3d(velocity.Linear.X[lane], velocity.Linear.Y[lane], velocity.Linear.Z[lane]);
                var a = field.Evaluate(p, v).Total * dt[lane];
                dvx[lane] = (float)a.X;
                dvy[lane] = (float)a.Y;
                dvz[lane] = (float)a.Z;
            }

            velocity.Linear.X += new Vector<float>(dvx);
            velocity.Linear.Y += new Vector<float>(dvy);
            velocity.Linear.Z += new Vector<float>(dvz);
        }
    }
}
