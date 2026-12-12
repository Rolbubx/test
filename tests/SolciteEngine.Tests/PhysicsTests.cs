using OpenTK.Mathematics;
using SolciteEngine.Core;
using SolciteEngine.Scripting;
using SolciteEngine.Utils;

namespace SolciteEngine.Tests;

/// <summary>The rigid-body physics (Bepu): bodies fall, rest, stack, bounce, trigger and are pushed from scripts. No window needed.</summary>
public sealed class PhysicsTests
{
    private const float Frame = 1f / 60f;

    static PhysicsTests() => Mesh.Headless = true;   // no graphics context here: meshes keep only their CPU data

    // ---- helpers -----------------------------------------------------------------------------------

    private static Scene NewScene() => new() { Simulate = true };

    /// <summary>A big flat slab whose top is at y = 0.</summary>
    private static GameObject Floor(Scene scene, CollisionMode mode = CollisionMode.Box)
    {
        var floor = new GameObject(Primitives.Cube(1f), 0f, -0.5f, 0f) { Name = "Floor", Collision = mode };
        floor.Scale = new Vector3(40f, 1f, 40f);
        scene.Add(floor);
        return floor;
    }

    private static (GameObject obj, Rigidbody body) Crate(Scene scene, Vector3 position, CollisionMode mode = CollisionMode.Box,
        Action<Rigidbody>? configure = null)
    {
        var obj = new GameObject(Primitives.Cube(1f), position) { Name = "Crate", Collision = mode };
        var body = obj.AddScript<Rigidbody>();
        configure?.Invoke(body);
        scene.Add(obj);
        return (obj, body);
    }

    private static void Run(Scene scene, float seconds, float dt = Frame)
    {
        int frames = (int)MathF.Round(seconds / dt);
        for (int i = 0; i < frames; i++) scene.Update(dt);
    }

    private sealed class Recorder : Script
    {
        public readonly List<string> Events = new();
        public override void OnCollisionEnter(GameObject other, Vector3 normal) => Events.Add("enter:" + other.Name);
        public override void OnCollisionExit(GameObject other) => Events.Add("exit:" + other.Name);
        public override void OnTriggerEnter(GameObject other) => Events.Add("trigger-enter:" + other.Name);
        public override void OnTriggerExit(GameObject other) => Events.Add("trigger-exit:" + other.Name);
    }

    private sealed class FixedCounter : Script
    {
        public int Calls;
        public float Total;
        public override void OnFixedUpdate(float fixedDeltaTime) { Calls++; Total += fixedDeltaTime; }
    }

    // ---- falling and resting -----------------------------------------------------------------------

    [Fact]
    public void Crate_FallsAndComesToRestOnTheGround()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, body) = Crate(scene, new Vector3(0f, 5f, 0f));

        Run(scene, 4f);

        Assert.InRange(crate.Position.Y, 0.47f, 0.53f);   // half a metre: its bottom touches y = 0
        Assert.True(body.Velocity.Length < 0.05f);
        Assert.InRange(MathF.Abs(crate.Position.X) + MathF.Abs(crate.Position.Z), 0f, 0.15f);
    }

    [Fact]
    public void FreeFall_FollowsGravity()
    {
        var scene = NewScene();
        var (crate, body) = Crate(scene, new Vector3(0f, 100f, 0f), configure: b => b.Drag = 0f);

        Run(scene, 1f);

        // v = g t, y = y0 - g t² / 2. The body starts in the first frame and the first step comes in the next one,
        // so 59 of the 60 steps ran: a hair under 9.81 m/s and 4.9 m.
        Assert.InRange(body.Velocity.Y, -9.9f, -9.55f);
        Assert.InRange(crate.Position.Y, 94.8f, 95.4f);
    }

    [Fact]
    public void WithoutGravity_ABodyStaysPut()
    {
        var scene = NewScene();
        var (crate, _) = Crate(scene, new Vector3(0f, 3f, 0f), configure: b => b.UseGravity = false);
        Run(scene, 2f);
        Assert.Equal(3f, crate.Position.Y, 3);
    }

    [Fact]
    public void SceneGravity_CanPointAnywhere()
    {
        var scene = NewScene();
        scene.Gravity = new Vector3(5f, 0f, 0f);
        var (crate, _) = Crate(scene, new Vector3(0f, 3f, 0f), configure: b => b.Drag = 0f);
        Run(scene, 1f);
        Assert.True(crate.Position.X > 2f);
        Assert.Equal(3f, crate.Position.Y, 2);
    }

    [Fact]
    public void ThreeCratesStacked_StayStacked()
    {
        var scene = NewScene();
        Floor(scene);
        var crates = new[]
        {
            Crate(scene, new Vector3(0f, 0.5f, 0f)).obj,
            Crate(scene, new Vector3(0f, 1.52f, 0f)).obj,
            Crate(scene, new Vector3(0f, 2.54f, 0f)).obj,
        };

        Run(scene, 5f);

        for (int i = 0; i < 3; i++)
        {
            Assert.InRange(crates[i].Position.Y, 0.5f + i - 0.06f, 0.5f + i + 0.08f);
            Assert.InRange(MathF.Abs(crates[i].Position.X), 0f, 0.05f);
        }
    }

    [Fact]
    public void RestingBody_FallsAsleep()
    {
        var scene = NewScene();
        Floor(scene);
        var (_, body) = Crate(scene, new Vector3(0f, 0.6f, 0f));
        Run(scene, 5f);
        Assert.True(body.IsSleeping);
    }

    // ---- shapes --------------------------------------------------------------------------------------

    [Fact]
    public void Sphere_RestsOnItsRadius()
    {
        var scene = NewScene();
        Floor(scene);
        var ball = new GameObject(Primitives.Sphere(0.5f), 0f, 3f, 0f) { Collision = CollisionMode.Sphere };
        ball.AddScript<Rigidbody>();
        scene.Add(ball);

        Run(scene, 4f);

        Assert.InRange(ball.Position.Y, 0.48f, 0.53f);
    }

    [Fact]
    public void Capsule_StandsUpright()
    {
        var scene = NewScene();
        Floor(scene);
        var capsule = new GameObject(Primitives.Capsule(0.35f, 1.8f), 0f, 3f, 0f) { Collision = CollisionMode.Capsule };
        capsule.AddScript<Rigidbody>(new Rigidbody { LockRotation = true });
        scene.Add(capsule);

        Run(scene, 4f);

        Assert.InRange(capsule.Position.Y, 0.85f, 0.95f);   // half of 1.8 m
        Assert.True(MathF.Abs(capsule.Up.Y) > 0.999f);
    }

    [Fact]
    public void MeshCollider_OnAMovingBody_ActsAsItsConvexHull()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, _) = Crate(scene, new Vector3(0f, 3f, 0f), CollisionMode.Mesh);

        Run(scene, 4f);

        Assert.InRange(crate.Position.Y, 0.46f, 0.54f);
    }

    [Fact]
    public void StaticTriangleMesh_StopsFallingBodies()
    {
        var scene = NewScene();
        Floor(scene, CollisionMode.Mesh);
        var (crate, _) = Crate(scene, new Vector3(2f, 4f, -3f));

        Run(scene, 4f);

        Assert.InRange(crate.Position.Y, 0.46f, 0.54f);
    }

    [Fact]
    public void ScaledAndRotatedStatics_AreRespected()
    {
        var scene = NewScene();
        // A wall: 1 m thick slab, scaled 10 x 4 x 1 and turned 90 degrees, so it spans z in [-5, 5] at x = 10
        var wall = new GameObject(Primitives.Cube(1f), 10f, 2f, 0f) { Collision = CollisionMode.Mesh };
        wall.Scale = new Vector3(10f, 4f, 1f);
        wall.EulerAngles = new Vector3(0f, 90f, 0f);
        scene.Add(wall);
        var (crate, body) = Crate(scene, new Vector3(5f, 2f, 0f), configure: b => { b.UseGravity = false; b.Drag = 0f; });
        Run(scene, Frame * 2);   // the body starts

        body.Velocity = new Vector3(6f, 0f, 0f);
        float furthest = 0f;
        for (int i = 0; i < 120; i++)
        {
            scene.Update(Frame);
            furthest = MathF.Max(furthest, crate.Position.X);
        }

        // It reached the wall's face (x = 9.5) with its own half-width to spare, and never got through
        Assert.InRange(furthest, 8.9f, 9.1f);
    }

    // ---- bounce, friction -----------------------------------------------------------------------------

    [Fact]
    public void Bounciness_SendsTheBallBackUp()
    {
        var scene = NewScene();
        Floor(scene);
        var ball = new GameObject(Primitives.Sphere(0.5f), 0f, 5.5f, 0f) { Collision = CollisionMode.Sphere };
        ball.AddScript(new Rigidbody { Bounciness = 0.8f, Drag = 0f });
        scene.Add(ball);

        float landed = float.MaxValue, peak = 0f;
        bool bounced = false;
        for (int i = 0; i < 240; i++)
        {
            scene.Update(Frame);
            float y = ball.Position.Y;
            landed = MathF.Min(landed, y);
            if (landed < 0.6f && !bounced && y > 0.6f) bounced = true;
            if (bounced) peak = MathF.Max(peak, y);
        }

        Assert.True(bounced);
        // Fell 5 m: it left at 0.8 of its speed, so it rises to about 0.8² of the height (3.2 m above the 0.5 rest height)
        Assert.InRange(peak, 2.6f, 4.2f);
    }

    [Fact]
    public void WithoutBounciness_ABallDoesNotBounce()
    {
        var scene = NewScene();
        Floor(scene);
        var ball = new GameObject(Primitives.Sphere(0.5f), 0f, 5.5f, 0f) { Collision = CollisionMode.Sphere };
        ball.AddScript(new Rigidbody { Drag = 0f });
        scene.Add(ball);

        float peakAfterLanding = 0f;
        bool landed = false;
        for (int i = 0; i < 240; i++)
        {
            scene.Update(Frame);
            if (ball.Position.Y < 0.55f) landed = true;
            else if (landed) peakAfterLanding = MathF.Max(peakAfterLanding, ball.Position.Y);
        }
        Assert.True(landed);
        Assert.True(peakAfterLanding < 0.8f, $"it rose to {peakAfterLanding}");
    }

    [Fact]
    public void Friction_DecidesHowFarACrateSlides()
    {
        float Slide(float friction)
        {
            var scene = NewScene();
            Floor(scene);
            var (crate, body) = Crate(scene, new Vector3(0f, 0.5f, 0f), configure: b => b.Friction = friction);
            Run(scene, 0.2f);
            body.Velocity = new Vector3(8f, 0f, 0f);
            Run(scene, 3f);
            return crate.Position.X;
        }

        float ice = Slide(0.02f), rubber = Slide(1f);
        Assert.True(ice > rubber + 5f, $"ice {ice}, rubber {rubber}");
    }

    // ---- pushing -------------------------------------------------------------------------------------

    [Fact]
    public void AddForce_VelocityChange_SetsTheSpeed()
    {
        var scene = NewScene();
        var (_, body) = Crate(scene, new Vector3(0f, 10f, 0f), configure: b => { b.UseGravity = false; b.Drag = 0f; b.Mass = 7f; });
        Run(scene, Frame * 2);

        body.AddForce(new Vector3(3f, 0f, 0f), ForceMode.VelocityChange);
        Run(scene, Frame);

        Assert.Equal(3f, body.Velocity.X, 2);
    }

    [Fact]
    public void AddForce_Impulse_DependsOnMass()
    {
        var scene = NewScene();
        var (_, light) = Crate(scene, new Vector3(0f, 10f, 0f), configure: b => { b.UseGravity = false; b.Drag = 0f; b.Mass = 1f; });
        var (_, heavy) = Crate(scene, new Vector3(5f, 10f, 0f), configure: b => { b.UseGravity = false; b.Drag = 0f; b.Mass = 10f; });
        Run(scene, Frame * 2);

        light.AddForce(Vector3.UnitX * 10f, ForceMode.Impulse);
        heavy.AddForce(Vector3.UnitX * 10f, ForceMode.Impulse);

        Assert.Equal(10f, light.Velocity.X, 2);
        Assert.Equal(1f, heavy.Velocity.X, 2);
    }

    [Fact]
    public void AddForce_Force_AcceleratesOverTime()
    {
        var scene = NewScene();
        var (_, body) = Crate(scene, new Vector3(0f, 10f, 0f), configure: b => { b.UseGravity = false; b.Drag = 0f; b.Mass = 2f; });
        Run(scene, Frame * 2);

        for (int i = 0; i < 60; i++)
        {
            body.AddForce(new Vector3(4f, 0f, 0f));   // 4 N on 2 kg = 2 m/s²
            scene.Update(Frame);
        }
        Assert.InRange(body.Velocity.X, 1.9f, 2.1f);
    }

    [Fact]
    public void AddTorque_SpinsTheBody()
    {
        var scene = NewScene();
        var (crate, body) = Crate(scene, new Vector3(0f, 10f, 0f), configure: b => { b.UseGravity = false; b.AngularDrag = 0f; });
        Run(scene, Frame * 2);

        body.AddTorque(Vector3.UnitY * 2f, ForceMode.VelocityChange);
        Run(scene, 0.5f);

        Assert.True(body.AngularVelocity.Y > 1.5f);
        Assert.True(MathF.Abs(crate.EulerAngles.Y) > 10f);
    }

    [Fact]
    public void FixedUpdate_RunsAtAFixedRate_WhateverTheFrameRate()
    {
        var scene = NewScene();
        var (crate, _) = Crate(scene, new Vector3(0f, 10f, 0f));
        var counter = crate.AddScript<FixedCounter>();

        Run(scene, 2f, dt: 1f / 144f);

        Assert.InRange(counter.Calls, 118, 121);   // 2 s at 60 Hz
        Assert.Equal(PhysicsWorldFixed, counter.Total / counter.Calls, 5);
    }

    private const float PhysicsWorldFixed = 1f / 60f;

    [Fact]
    public void MovementIsInterpolated_OnAFasterScreen()
    {
        var scene = NewScene();
        var (crate, _) = Crate(scene, new Vector3(0f, 100f, 0f));
        Run(scene, 0.2f, dt: 1f / 144f);

        // At 144 fps against a 60 Hz simulation, y must change on (nearly) every frame instead of in steps
        int changes = 0;
        float last = crate.Position.Y;
        for (int i = 0; i < 100; i++)
        {
            scene.Update(1f / 144f);
            if (MathF.Abs(crate.Position.Y - last) > 1e-5f) changes++;
            last = crate.Position.Y;
        }
        Assert.True(changes >= 98, $"{changes} of 100 frames moved");
    }

    // ---- scripts and the transform -------------------------------------------------------------------

    [Fact]
    public void MovingTheTransform_TeleportsTheBody()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, body) = Crate(scene, new Vector3(0f, 0.5f, 0f), configure: b => b.UseGravity = false);
        Run(scene, 0.5f);

        crate.Position = new Vector3(12f, 4f, -7f);
        Run(scene, 0.5f);

        Assert.InRange(crate.Position.X, 11.9f, 12.1f);
        Assert.InRange(crate.Position.Y, 3.9f, 4.1f);
        Assert.InRange(crate.Position.Z, -7.1f, -6.9f);
        Assert.True(body.Velocity.Length < 0.1f);
    }

    [Fact]
    public void ABodyWithAnOffCentreModel_KeepsItsOriginInPlace()
    {
        var scene = NewScene();
        Floor(scene);
        // A box whose geometry hangs 1 m below the object's origin
        var mesh = Primitives.Cube(1f);
        for (int i = 0; i < mesh.Vertices.Length; i++) mesh.Vertices[i].Position.Y -= 1f;
        mesh.RecalculateBounds();
        var obj = new GameObject(mesh, 0f, 4f, 0f) { Collision = CollisionMode.Box };
        obj.AddScript<Rigidbody>();
        scene.Add(obj);

        Run(scene, 4f);

        // The box's centre rests 0.5 m up, so the origin (1 m above the centre) is at 1.5 m
        Assert.InRange(obj.Position.Y, 1.45f, 1.55f);
    }

    [Fact]
    public void ChildOfAMovedParent_KeepsItsWorldPose()
    {
        var scene = NewScene();
        Floor(scene);
        var parent = new GameObject(Primitives.Cube(0.1f), 100f, 50f, 100f) { Collision = CollisionMode.None };
        scene.Add(parent);
        var crate = new GameObject(Primitives.Cube(1f), 0f, 0f, 0f) { Collision = CollisionMode.Box };
        crate.AddScript<Rigidbody>();
        parent.AddChild(crate);
        crate.Position = new Vector3(-100f, -46f, -100f);   // world (0, 4, 0)

        Run(scene, 4f);

        Assert.InRange(crate.WorldPosition.Y, 0.46f, 0.54f);
        Assert.InRange(crate.WorldPosition.X, -0.05f, 0.05f);
    }

    // ---- events ---------------------------------------------------------------------------------------

    [Fact]
    public void CollisionEnter_AndExit_AreReported_OnBothObjects()
    {
        var scene = NewScene();
        var floor = Floor(scene);
        var floorRecorder = floor.AddScript<Recorder>();
        var (crate, _) = Crate(scene, new Vector3(0f, 2f, 0f));
        var recorder = crate.AddScript<Recorder>();
        Run(scene, 2f);

        Assert.Contains("enter:Floor", recorder.Events);
        Assert.Contains("enter:Crate", floorRecorder.Events);   // statics hear about it too (they have a script)
        Assert.Equal(1, recorder.Events.Count(e => e == "enter:Floor"));

        crate.Position = new Vector3(0f, 8f, 0f);               // lifted away
        Run(scene, 0.1f);
        Assert.Contains("exit:Floor", recorder.Events);
    }

    [Fact]
    public void OnCollisionHook_OfTheObject_IsCalled()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, _) = Crate(scene, new Vector3(0f, 2f, 0f));
        GameObject? touched = null;
        Vector3 normal = default;
        crate.OnCollision = (_, other, n) => { touched = other; normal = n; };

        Run(scene, 2f);

        Assert.Equal("Floor", touched?.Name);
        Assert.True(MathF.Abs(normal.Y) > 0.9f);
    }

    [Fact]
    public void Trigger_SensesBodies_WithoutStoppingThem()
    {
        var scene = NewScene();
        Floor(scene);
        var zone = new GameObject(Primitives.Cube(1f), 0f, 3f, 0f) { Name = "Zone", Collision = CollisionMode.Box };
        zone.Scale = new Vector3(4f, 2f, 4f);
        zone.AddScript(new Rigidbody { IsTrigger = true });
        var zoneRecorder = zone.AddScript<Recorder>();
        scene.Add(zone);
        var (crate, _) = Crate(scene, new Vector3(0f, 8f, 0f));

        Run(scene, 3f);

        Assert.Contains("trigger-enter:Crate", zoneRecorder.Events);
        Assert.Contains("trigger-exit:Crate", zoneRecorder.Events);
        Assert.InRange(crate.Position.Y, 0.46f, 0.54f);   // it fell through the zone and landed on the floor
        Assert.DoesNotContain(zoneRecorder.Events, e => e.StartsWith("enter:"));
    }

    // ---- kinematic bodies -------------------------------------------------------------------------------

    [Fact]
    public void KinematicPlatform_CarriesABody()
    {
        var scene = NewScene();
        var platform = new GameObject(Primitives.Cube(1f), 0f, -0.5f, 0f) { Name = "Lift", Collision = CollisionMode.Box };
        platform.Scale = new Vector3(6f, 1f, 6f);
        platform.AddScript(new Rigidbody { IsKinematic = true, Friction = 1f });
        scene.Add(platform);
        var (crate, _) = Crate(scene, new Vector3(0f, 0.6f, 0f), configure: b => b.Friction = 1f);
        Run(scene, 1f);

        for (int i = 0; i < 120; i++)
        {
            platform.Position += new Vector3(0f, 2f * Frame, 0f);   // up at 2 m/s
            scene.Update(Frame);
        }

        Assert.InRange(platform.Position.Y, 3.4f, 3.6f);
        Assert.InRange(crate.Position.Y, platform.Position.Y + 0.9f, platform.Position.Y + 1.1f);   // on top: half the lift + half the crate
    }

    [Fact]
    public void KinematicBody_PushesCratesAside_ButIsNeverPushed()
    {
        var scene = NewScene();
        Floor(scene);
        var pusher = new GameObject(Primitives.Cube(1f), -5f, 0.5f, 0f) { Name = "Pusher", Collision = CollisionMode.Box };
        pusher.AddScript(new Rigidbody { IsKinematic = true });
        scene.Add(pusher);
        var (crate, _) = Crate(scene, new Vector3(0f, 0.5f, 0f));
        Run(scene, 0.5f);

        for (int i = 0; i < 180; i++)
        {
            pusher.Position += new Vector3(4f * Frame, 0f, 0f);
            scene.Update(Frame);
        }

        Assert.True(crate.Position.X > 2f, $"the crate was pushed to {crate.Position.X}");
        Assert.InRange(pusher.Position.X, 6.9f, 7.1f);   // it went exactly where it was told
    }

    // ---- settings, saves and prefabs ----------------------------------------------------------------------

    [Fact]
    public void Inspector_ShowsTheSettings_ButNotTheRuntimeState()
    {
        var names = ParameterAccess.Describe(new Rigidbody()).Select(p => p.Name).ToList();

        foreach (var setting in new[] { "Mass", "Drag", "AngularDrag", "Friction", "Bounciness", "UseGravity", "IsKinematic", "IsTrigger", "LockRotation", "FastMoving" })
            Assert.Contains(setting, names);
        foreach (var runtime in new[] { "Velocity", "AngularVelocity", "IsSleeping", "IsSimulated" })
            Assert.DoesNotContain(runtime, names);
    }

    [Fact]
    public void Clone_KeepsTheRigidbodySettings()
    {
        var obj = new GameObject(Primitives.Cube(1f), 0f, 0f, 0f);
        obj.AddScript(new Rigidbody { Mass = 12f, Bounciness = 0.7f, IsKinematic = true, Friction = 0.1f });

        var copy = obj.Clone().GetScript<Rigidbody>()!;

        Assert.Equal(12f, copy.Mass);
        Assert.Equal(0.7f, copy.Bounciness);
        Assert.True(copy.IsKinematic);
        Assert.Equal(0.1f, copy.Friction);
    }

    [Fact]
    public void Collision_CapsuleMode_SurvivesPrefabNames()
    {
        Assert.True(Enum.TryParse<CollisionMode>("Capsule", true, out var mode));
        Assert.Equal(CollisionMode.Capsule, mode);
    }

    // ---- queries and lifecycle ------------------------------------------------------------------------------

    [Fact]
    public void Raycast_HitsBodiesAndTheStaticWorld()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, _) = Crate(scene, new Vector3(0f, 0.5f, 0f));
        Run(scene, 0.5f);

        Assert.True(scene.Physics!.Raycast(new Vector3(0f, 10f, 0f), -Vector3.UnitY, 50f, out var hit));
        Assert.Same(crate, hit.Object);
        Assert.Equal(9f, hit.Distance, 1);
        Assert.True(hit.Normal.Y > 0.9f);

        Assert.True(scene.Physics.Raycast(new Vector3(8f, 10f, 0f), -Vector3.UnitY, 50f, out hit));
        Assert.Equal("Floor", hit.Object.Name);
        Assert.Equal(10f, hit.Distance, 1);

        Assert.False(scene.Physics.Raycast(new Vector3(0f, 10f, 0f), Vector3.UnitY, 50f, out _));
    }

    [Fact]
    public void Raycast_CanIgnoreTheShooter_AndSkipsTriggers()
    {
        var scene = NewScene();
        Floor(scene);
        var (shooter, _) = Crate(scene, new Vector3(0f, 0.5f, 0f));
        var zone = new GameObject(Primitives.Cube(1f), 0f, 5f, 0f) { Name = "Zone", Collision = CollisionMode.Box };
        zone.Scale = new Vector3(4f, 1f, 4f);
        zone.AddScript(new Rigidbody { IsTrigger = true });
        scene.Add(zone);
        Run(scene, 0.5f);

        // From above, straight down: the zone is invisible to rays, so the first thing is the crate, then (ignoring it) the floor
        Assert.True(scene.PhysicsRaycast(new Vector3(0f, 10f, 0f), -Vector3.UnitY, 50f, out var hit));
        Assert.Same(shooter, hit.Object);
        Assert.True(scene.PhysicsRaycast(new Vector3(0f, 10f, 0f), -Vector3.UnitY, 50f, out hit, ignore: shooter));
        Assert.Equal("Floor", hit.Object.Name);
    }

    [Fact]
    public void SphereCast_StopsWhereTheSphereTouches()
    {
        var scene = NewScene();
        Floor(scene);
        Crate(scene, new Vector3(0f, 0.5f, 0f));
        Run(scene, 0.5f);

        // A 0.25 m sphere dropped from y = 5 onto the crate's top (y = 1): its centre stops at 1.25, 3.75 m down
        Assert.True(scene.PhysicsSphereCast(new Vector3(0f, 5f, 0f), 0.25f, -Vector3.UnitY, 20f, out var hit));
        Assert.Equal(3.75f, hit.Distance, 1);
        Assert.True(hit.Normal.Y > 0.9f);

        // Wide enough to clip the crate's edge, which a thin ray at the same spot misses
        Assert.False(scene.PhysicsRaycast(new Vector3(0.7f, 5f, 0f), -Vector3.UnitY, 3f, out _));
        Assert.True(scene.PhysicsSphereCast(new Vector3(0.7f, 5f, 0f), 0.4f, -Vector3.UnitY, 3.9f, out hit));
        Assert.Equal("Crate", hit.Object.Name);

        Assert.False(scene.PhysicsSphereCast(new Vector3(0f, 5f, 0f), 0.25f, Vector3.UnitY, 20f, out _));
    }

    [Fact]
    public void OverlapSphere_UsesTheRealShapes()
    {
        var scene = NewScene();
        Floor(scene);
        var (near, _) = Crate(scene, new Vector3(0f, 0.5f, 0f));
        var (far, _) = Crate(scene, new Vector3(6f, 0.5f, 0f));
        Run(scene, 0.5f);

        var around = scene.PhysicsOverlapSphere(new Vector3(1.2f, 0.5f, 0f), 0.8f);
        Assert.Contains(near, around);
        Assert.DoesNotContain(far, around);

        // On top of the crate's corner, outside its round bounding sphere but inside the box
        var corner = scene.PhysicsOverlapSphere(new Vector3(0.9f, 1.2f, 0.9f), 0.3f);
        Assert.DoesNotContain(near, corner);
    }

    [Fact]
    public void RemovingTheLastBody_ReleasesTheWorld()
    {
        var scene = NewScene();
        Floor(scene);
        var (crate, _) = Crate(scene, new Vector3(0f, 2f, 0f));
        Run(scene, 0.2f);
        Assert.NotNull(scene.Physics);

        crate.Destroy();

        Assert.Null(scene.Physics);
        Run(scene, 0.2f);   // and the scene keeps running
    }

    [Fact]
    public void DestroyedAndDisabledBodies_LeaveTheSimulation()
    {
        var scene = NewScene();
        Floor(scene);
        var (a, _) = Crate(scene, new Vector3(-3f, 2f, 0f));
        var (b, _) = Crate(scene, new Vector3(3f, 2f, 0f));
        Run(scene, 0.1f);
        Assert.Equal(2, scene.Physics!.BodyCount);

        a.Destroy();
        Run(scene, 0.1f);
        Assert.Equal(1, scene.Physics!.BodyCount);
        Assert.False(b.IsDestroyed);
    }

    [Fact]
    public void SpawningACrateWhileRunning_JoinsTheSimulation()
    {
        var scene = NewScene();
        Floor(scene);
        Crate(scene, new Vector3(5f, 2f, 0f));
        Run(scene, 0.5f);

        var (late, _) = Crate(scene, new Vector3(0f, 6f, 0f));
        Run(scene, 3f);

        Assert.InRange(late.Position.Y, 0.46f, 0.54f);
    }

    [Fact]
    public void ManyBodies_StayStableAndFast()
    {
        var scene = NewScene();
        Floor(scene);
        var crates = new List<GameObject>();
        for (int i = 0; i < 120; i++)
            crates.Add(Crate(scene, new Vector3(i % 6 * 1.2f - 3f, 0.5f + (i / 36) * 1.1f, (i / 6 % 6) * 1.2f - 3f)).obj);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Run(scene, 3f);
        watch.Stop();

        Assert.All(crates, c => Assert.InRange(c.Position.Y, 0.3f, 4f));
        Assert.True(watch.Elapsed.TotalSeconds < 6, $"3 s of 120 crates took {watch.Elapsed.TotalSeconds:0.0} s");
    }
}
