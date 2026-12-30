using System;
using System.Collections.Generic;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using ImmersiveBackpacks.points;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

/// <summary>Hanging attachments swing on a moving wearer, and look the same as before on a still one.</summary>
internal static class SwingTests
{
    public static void Run()
    {
        SettingsPickTheAngle();
        RiggingKeepsTheRestingPose();
        HingesGetTheirOwnJoints();
        ModelsStopTheSwing();
        LoadsSwingOnTheirRope();
        SacksStayOnTheirRope();
        CarriedToolsDoNotMoveTheHinge();
        LoadStaysCloseToItsRope();
        OneAxisStaysOneAxis();
        FallingLifts();
        PendulumStaysWithinItsLimits();
        PendulumSettles();
        TeleportingDoesNotKick();
        PhysicsTicksDoNotJerk();
        AnglesReachTheDirection();
    }

    private static void SettingsPickTheAngle()
    {
        var sack = Stack("""{ "immersiveBackpackAttachment": { "swing": 5, "swingByPointTag": { "hanging": 18 } } }""");
        var hanging = new CategoryAttachmentPoint("a", [], new Cuboidf(), tags: ["left", "hanging"]);
        var plain = new CategoryAttachmentPoint("b", [], new Cuboidf());
        Assert(AttachmentSwing.DegreesFor(sack, hanging) == 18, "A point tag must pick the angle.");
        Assert(AttachmentSwing.DegreesFor(sack, plain) == 5, "Other points must use the item's angle.");
        Assert(AttachmentSwing.DegreesFor(Stack("{}"), hanging) == 0, "Attachments must be fixed by default.");
    }

    private static void RiggingKeepsTheRestingPose()
    {
        var before = Corners(Bag().Elements);
        var bag = Bag();
        AttachmentSwing.Rig(bag);
        var after = Corners(bag.Elements);
        Assert(Hinges(bag.Elements).Count == 2, "Both the lantern and the tool in the holder need a hinge.");
        Assert(before.Count == after.Count, "Rigging must not add or drop geometry.");
        for (int i = 0; i < before.Count; i++)
            Assert(before[i].DistanceTo(after[i]) < 1e-4f, $"Rigging moved corner {i}: {before[i]} to {after[i]}.");

        var still = new Shape { Elements = [Box("body", [0, 0, 0], [8, 16, 8])] };
        AttachmentSwing.Rig(still);
        Assert(still.Animations == null, "A bag with nothing to swing must stay as it was.");
    }

    private static void HingesGetTheirOwnJoints()
    {
        var bag = Bag();
        AttachmentSwing.Rig(bag);
        bag.SubclassForStepParenting("bag-");

        var torso = Box("UpperTorso", [0, 0, 0], [8, 8, 8]);
        var player = new Shape
        {
            Elements = [torso],
            Animations =
            [
                new Animation
                {
                    Code = "walk", Name = "walk", QuantityFrames = 10,
                    KeyFrames = [new AnimationKeyFrame { Frame = 0, Elements = new() { ["UpperTorso"] = new() { RotationX = 1 } } }]
                }
            ],
            TextureSizes = [], Textures = []
        };
        player.StepParentShape(bag, "bag", "player", null, (_, _) => { });
        player.InitForAnimations(null, "player");

        var hinges = Hinges(player.Elements);
        Assert(hinges.Count == 2, "Hinges must survive the game's prefixing.");
        Assert(hinges.Select(h => h.JointId).Append(torso.JointId).Distinct().Count() == 3, "Every hinge needs a joint of its own.");
        Assert(hinges.All(h => h.Children[0].JointId == h.JointId), "The attachment must move with its hinge.");
        Assert(AttachmentSwing.SwingHinge.Decode(hinges[0].Name) is { MaxDegrees: 25, Length: > 0.2f and < 0.3f },
            "A hinge must keep its settings in its name.");
    }

    private static void ModelsStopTheSwing()
    {
        var bag = Bag();
        AttachmentSwing.Rig(bag);
        var lantern = Hinges(bag.Elements).Single(h => h.Name.StartsWith("ibhinge0"));
        float[] free = new SwingClearance(bag.Elements).Measure(lantern, 25);
        // The lantern hangs just off the bag, which is on its +x side.
        Assert(free[SwingClearance.Directions / 2] == 25, "Nothing is in the way on the outside.");
        Assert(free[0] is > 0 and < 25, $"The bag must stop it after a little, got {free[0]}.");
        Assert(free.All(limit => limit <= 25), "The setting stays the upper limit.");

        // Swung as far as allowed it may only press in by the tolerance.
        var corners = Corners([lantern]);
        float hang = corners.Max(c => c.Y) - corners.Min(c => c.Y), gap = -corners.Max(c => c.X);
        Assert(MathF.Sin(free[0] * GameMath.DEG2RAD) * hang < gap + 0.1f, "It must stop at the bag.");

        bag.Elements = [.. bag.Elements, Box("wall", [-20, 0, -8], [-3.7, 16, 16])];
        Assert(new SwingClearance(bag.Elements).Measure(lantern, 25)[SwingClearance.Directions / 2] < 20,
            "Anything else worn there must stop it too.");
        Assert(new SwingClearance(Bag().Elements).Measure(lantern, 25).All(limit => limit == 25), "Unknown hinges are only limited by their setting.");
    }

    private static void LoadsSwingOnTheirRope()
    {
        var lantern = new Shape { Elements = [Box("glass", [5, 0, 5], [11, 10, 11])], TextureSizes = [], Textures = [] };
        var before = Corners(lantern.Elements);
        var part = Wrapper("swing_14", [8, 10, 8], 1, [0, 0, 0]);
        part.From = [0, 0, 0];
        AttachmentComposer.HangFrom(new Shape
        {
            Elements = [Box("rope", [7, 10, 7], [9, 19, 9]), part], TextureSizes = [], Textures = new() { ["rope"] = new("game:rope") }
        }, lantern);
        Assert(lantern.Textures.ContainsKey("hanger_rope"), "The rope must bring its texture.");
        Assert(before.All(c => Corners(lantern.Elements).Any(d => d.DistanceTo(c) < 1e-4f)), "A rope must not move the lantern.");

        var bag = new Shape { Elements = [Wrapper("ib0_addon-swing=18", [0, 0, 0], 0.4, [0, 90, 0], lantern.Elements)] };
        var resting = Corners(bag.Elements);
        AttachmentSwing.Rig(bag);
        var hinges = Hinges(bag.Elements);
        Assert(hinges.Count == 2, $"The rope and the lantern need a hinge each, got {hinges.Count}.");
        var after = Corners(bag.Elements);
        Assert(resting.Zip(after).All(p => p.First.DistanceTo(p.Second) < 1e-4f), "Rigging must not move a hanging lantern.");
        Assert(AttachmentSwing.SwingHinge.Decode(hinges[0].Name)?.MaxDegrees == 18
            && AttachmentSwing.SwingHinge.Decode(hinges[1].Name)?.MaxDegrees == 14, "The rope swings first, then the lantern on it.");
        Assert(new SwingClearance(bag.Elements).Measure(hinges[1], 32).All(limit => limit == 32), "A lantern must not collide with its rope.");
    }

    // The game turns joints around their inverse resting transform, which it reads through the parents.
    private static void SacksStayOnTheirRope()
    {
        var floor = Box("floor", [0, 0, 0], [4, 7, 4]);
        var part = Wrapper("swing_12", [2, 7, 2], 1, [0, 0, 0], floor);
        part.From = [0, 0, 0];
        var root = Wrapper("hanging", [6, 0, 5], 1, [0, 90, 0], Box("rope", [0, 6, 0], [6, 9, 1]), part);
        foreach (var element in new[] { floor, part }.Concat(root.Children)) element.ParentElement = null;    // as loaded
        var bag = new Shape { Elements = [Wrapper("ib0_addon-swing=18", [3, 4, 5], 0.45, [0, 30, 0], root)] };
        AttachmentSwing.Rig(bag);
        foreach (var hinge in Hinges(bag.Elements))
        {
            float[] product = Mat4f.Mul(Mat4f.Create(), hinge.GetInverseModelMatrix(), World(bag.Elements, hinge));
            Assert(product.Zip(Mat4f.Create()).All(p => MathF.Abs(p.First - p.Second) < 1e-3f), $"{hinge.Name} does not know its place.");
        }
        Assert(Hinges(bag.Elements).Count == 2, "The rope and the sack need a hinge each.");
    }

    private static float[] World(ShapeElement[] elements, ShapeElement wanted, float[] parent = null)
    {
        foreach (var element in elements ?? [])
        {
            var matrix = Mat4f.Mul(Mat4f.Create(), parent ?? Mat4f.Create(), element.GetLocalTransformMatrix(0));
            if (element == wanted) return matrix;
            if (World(element.Children, wanted, matrix) is { } found) return found;
        }
        return null;
    }

    private static void CarriedToolsDoNotMoveTheHinge()
    {
        float Top(params ShapeElement[] tools)
        {
            var bag = new Shape { Elements = [Wrapper("ib0_addon-swing=7", [0, 0, 0], 1, [0, 0, 0], [Box("strap", [0, 0, 0], [2, 7, 2]), .. tools])] };
            AttachmentSwing.Rig(bag);
            Assert(Hinges(bag.Elements).Count == 1, "A strap's tool must be fixed to it.");
            return (float)Hinges(bag.Elements)[0].From[1];
        }
        Assert(Top() == 7 && Top(Wrapper("ib0_ib0_addon", [0, 3, 0], 1, [0, 0, 0], Box("axe", [0, 0, 0], [2, 12, 2]))) == 7,
            "A strap must turn at its own top, whatever is in it.");
    }

    private static void LoadStaysCloseToItsRope()
    {
        SwingPendulum rope = Pendulum(18), load = Pendulum(32);
        float widest = 0;
        for (int i = 0; i < 2000; i++)
        {
            var at = new Vec3d(Math.Sin(i * 0.05) * 2, 0, Math.Cos(i * 0.03));
            rope.Update(at, Mat4f.Create(), 0.016f);
            load.Update(at, Mat4f.Create(), 0.016f, rope, 6);
            widest = Math.Max(widest, MathF.Acos(Math.Clamp(rope.Direction.Dot(load.Direction), -1, 1)) * GameMath.RAD2DEG);
        }
        Assert(widest < 6.1f, $"The load may only tilt a little against its rope, got {widest}.");
        for (int i = 0; i < 400; i++)
        {
            rope.Update(new Vec3d(), Mat4f.Create(), 0.016f);
            load.Update(new Vec3d(), Mat4f.Create(), 0.016f, rope, 6);
        }
        Assert(load.Direction.Y < -0.9999f, "Both must hang still again.");
    }

    private static void OneAxisStaysOneAxis()
    {
        var marker = Wrapper("ib0_swing_axis_x", [0, 0, 0], 1, [0, 0, 0]);
        var strap = Box("ib0_strap", [-4, 0, -2], [4, 1, 2]);
        strap.Children = [marker];
        marker.RotationOrigin = [4, 0, 2];
        var bag = new Shape
        {
            Elements = [Box("bag", [-8, 0, -8], [0, 16, 8]), Wrapper("ib0_addon-swing=8", [1, 8, 0], 0.5, [0, 0, 90], strap)]
        };
        AttachmentSwing.Rig(bag);
        var hinge = Hinges(bag.Elements).Single();
        Assert(AttachmentSwing.SwingHinge.Decode(hinge.Name) is { MaxDegrees: 8, Axis: { } axis } && MathF.Abs(axis.Y) > 0.999f,
            $"The strap's length must be its axis, got {hinge.Name}.");
        Assert(Math.Abs(hinge.From[0] - 1) < 1e-3 && Math.Abs(hinge.From[2]) < 1e-3, "The axis must run along the strap's back.");

        // Upright: gravity does nothing, a spring brings it back.
        var pendulum = new SwingPendulum([.. Enumerable.Repeat(8f, SwingClearance.Directions)], 0.15f,
            new(1, 0, 0), new(0, 0, 1), new(0, -1, 0), true, 20);
        float widest = 0;
        for (int i = 0; i < 2000; i++)
        {
            pendulum.Update(new Vec3d(Math.Sin(i * 0.05), Math.Cos(i * 0.3), Math.Cos(i * 0.04) * 3), Mat4f.Create(), 0.016f);
            Assert(MathF.Abs(pendulum.Direction.Y) < 1e-4f, "It must not leave its axis.");
            widest = Math.Max(widest, MathF.Abs(pendulum.Direction.Z));
        }
        Assert(widest > 0.05f && widest < 0.14f, $"It must still move a little, got {widest}.");
        for (int i = 0; i < 200; i++) pendulum.Update(new Vec3d(), Mat4f.Create(), 0.016f);
        Assert(pendulum.Direction.X > 0.9999f, "It must close again.");
    }

    private static void FallingLifts()
    {
        float[] limits = [2, 2, 8, 32, 32, 32, 32, 32, 32, 32, 8, 2];    // the bag is on the +x side
        var pendulum = new SwingPendulum(limits, 0.35f, new(0, -1, 0), new(1, 0, 0), new(0, 0, 1), usualDegrees: 18);
        float Tilt() => MathF.Asin(-pendulum.Direction.X) * GameMath.RAD2DEG;
        double y = 0, speed = 6.5;
        float rising = 0, falling = 0;
        for (int i = 0; y >= 0; i++, speed -= 0.2)
        {
            pendulum.Update(new Vec3d(0, y, 0), Mat4f.Create(), 1 / 60f);
            y += speed / 60;
            if (speed > 0) rising = Math.Max(rising, Tilt()); else falling = Math.Max(falling, Tilt());
        }
        Assert(rising < 2, $"Going up must not lift it, got {rising}.");
        Assert(falling is > 20 and < 32.5f, $"A jump must lift it away from the bag as it comes down, got {falling}.");
        for (int i = 0; i < 120; i++) pendulum.Update(new Vec3d(), Mat4f.Create(), 1 / 60f);
        Assert(MathF.Abs(Tilt()) < 1, "It must drop back after landing.");
    }

    private static SwingPendulum Pendulum(float degrees, Vec3f down = null)
        => new([.. Enumerable.Repeat(degrees, SwingClearance.Directions)], 0.3f, down ?? new(0, -1, 0), new(1, 0, 0), new(0, 0, 1));

    private static void PendulumStaysWithinItsLimits()
    {
        var outward = new Vec3f(-1, 0, 0);
        float[] limits = [2, 2, 25, 25, 25, 25, 25, 25, 25, 25, 25, 2];
        var pendulum = new SwingPendulum(limits, 0.3f, new(0, -1, 0), new(1, 0, 0), new(0, 0, 1));
        var frame = Mat4f.Create();
        var random = new Random(1);
        var at = new Vec3d();
        float widest = 0;
        for (int i = 0; i < 4000; i++)
        {
            // Sprinting back and forth with stairs in between, at an uneven frame rate.
            float dt = 0.004f + (float)random.NextDouble() * 0.03f;
            at.X += (i / 200 % 2 == 0 ? 7 : -7) * dt;
            if (i % 90 == 0) at.Y += i % 180 == 0 ? 1 : -1;
            pendulum.Update(at, frame, dt);

            var d = pendulum.Direction;
            float angle = MathF.Acos(Math.Clamp(-d.Y, -1, 1)) * GameMath.RAD2DEG;
            widest = Math.Max(widest, angle);
            Assert(angle < 25.1f, $"The swing passed its limit: {angle}.");
            Assert(d.Dot(outward) > -MathF.Sin(3.1f * GameMath.DEG2RAD), "It must not swing into the bag.");
        }
        Assert(widest > 10, $"Sprinting must be visible, got {widest} degrees.");
    }

    private static void PendulumSettles()
    {
        foreach (float dt in new[] { 1 / 20f, 1 / 60f, 1 / 240f })
        {
            var pendulum = Pendulum(25);
            var at = new Vec3d();
            for (float t = 0; t < 1; t += dt) pendulum.Update(at.Add(5 * dt, 0, 0), Mat4f.Create(), dt);
            float moving = pendulum.Direction.X;
            for (float t = 0; t < 6; t += dt) pendulum.Update(at, Mat4f.Create(), dt);
            Assert(MathF.Abs(moving) > 0.01f, "It must react to movement.");
            Assert(pendulum.Direction.Y < -0.9999f, $"It must hang still again at {dt}: {pendulum.Direction}.");
        }
    }

    private static void TeleportingDoesNotKick()
    {
        var pendulum = Pendulum(25);
        for (int i = 0; i < 100; i++) pendulum.Update(i < 50 ? new Vec3d() : new Vec3d(500, 20, 0), Mat4f.Create(), 0.016f);
        Assert(pendulum.Direction.Y < -0.9999f, "A teleport must not swing anything.");
    }

    private static void PhysicsTicksDoNotJerk()
    {
        // The player moves at 60 ticks a second, whatever the frame rate.
        foreach (float fps in new[] { 45f, 72f, 144f, 240f })
        {
            var position = new SmoothedPosition(new Vec3d());
            var pendulum = Pendulum(25);
            float least = 90, most = -90;
            for (int i = 0; i < fps * 8; i++)
            {
                position.Update(new Vec3d(Math.Floor(i / fps * 60) / 60 * 6.7, 0, 0), 1 / fps);
                pendulum.Update(position.Value, Mat4f.Create(), 1 / fps);
                if (i < fps * 6) continue;
                float angle = MathF.Asin(-pendulum.Direction.X) * GameMath.RAD2DEG;
                least = Math.Min(least, angle);
                most = Math.Max(most, angle);
            }
            Assert(least > 8 && most < 20, $"A steady run must trail a little at {fps} fps, got {least} to {most} degrees.");
            Assert(most - least < 3, $"A steady run must not shake at {fps} fps, got {least} to {most} degrees.");
        }
    }

    private static void AnglesReachTheDirection()
    {
        var down = new Vec3f(0.3f, -0.8f, 0.5f).Normalize();
        var side = down.Cross(new Vec3f(0, 0, 1)).Normalize();
        var pendulum = new SwingPendulum([.. Enumerable.Repeat(40f, SwingClearance.Directions)], 0.3f, down, side, down.Cross(side));
        for (int i = 0; i < 20; i++) pendulum.Update(new Vec3d(i * 0.05, 0, i * 0.08), Mat4f.Create(), 0.016f);
        float[] a = SwingPendulum.Degrees(pendulum.Turn());
        var m = Mat4f.Create();
        Mat4f.RotateByXYZ(m, a[0] * GameMath.DEG2RAD, a[1] * GameMath.DEG2RAD, a[2] * GameMath.DEG2RAD);
        var reached = Transform(m, down);
        Assert(pendulum.Direction.Dot(down) < 0.9999f, "The test needs a swing.");
        Assert(reached.DistanceTo(pendulum.Direction) < 1e-3f, $"The angles give {reached} instead of {pendulum.Direction}.");
    }

    // A bag with a lantern on its back, and a turned, half size holder on its side with a tool in it.
    private static Shape Bag()
    {
        var lantern = Wrapper("ib0_addon-swing=25", [-2, 12, 4], 0.4, [0, 20, 0], Box("ib0_glass", [-3, -9, -3], [3, 0, 3]));
        var tool = Wrapper("ib1_ib0_addon-swing=8", [2, 1, 0], 0.7, [0, 180, 0], Box("ib1_ib0_axe", [0, 0, -1], [14, 1, 1]));
        var holder = Wrapper("addon", [4, 10, 9], 0.5, [0, 0, 90], Box("ib1_strap", [-2, 0, -2], [6, 1, 2]), tool);
        foreach (var wrapper in new[] { lantern, holder }) wrapper.StepParentName = "UpperTorso";
        var body = Box("body", [0, 0, 0], [8, 16, 8]);
        body.StepParentName = "UpperTorso";
        return new Shape { Elements = [body, lantern, holder], TextureSizes = [], Textures = [] };
    }

    private static ShapeElement Wrapper(string name, double[] at, double scale, double[] turn, params ShapeElement[] children)
    {
        var element = new ShapeElement
        {
            Name = name, From = [.. at], To = [.. at], RotationOrigin = [.. at], FacesResolved = new ShapeElementFace[6],
            RotationX = turn[0], RotationY = turn[1], RotationZ = turn[2], ScaleX = scale, ScaleY = scale, ScaleZ = scale,
            Children = children
        };
        foreach (var child in children) child.ParentElement = element;
        return element;
    }

    private static ShapeElement Box(string name, double[] from, double[] to) => new()
    {
        Name = name, From = from, To = to, RotationOrigin = [0, 0, 0],
        FacesResolved = [new ShapeElementFace { Enabled = true, Texture = "t" }, null, null, null, null, null]
    };

    private static List<ShapeElement> Hinges(ShapeElement[] elements)
    {
        var found = new List<ShapeElement>();
        foreach (var element in elements)
            element.WalkRecursive(e => { if (AttachmentSwing.SwingHinge.Decode(e.Name) != null) found.Add(e); });
        return found;
    }

    private static List<Vec3f> Corners(ShapeElement[] elements)
    {
        var found = new List<Vec3f>();
        void Walk(ShapeElement element, float[] parent)
        {
            var matrix = Mat4f.Mul(Mat4f.Create(), parent, element.GetLocalTransformMatrix(0));
            if (element.FacesResolved.Any(f => f != null))
            {
                found.Add(Transform(matrix, new Vec3f()));
                found.Add(Transform(matrix, new Vec3f((float)(element.To[0] - element.From[0]) / 16,
                    (float)(element.To[1] - element.From[1]) / 16, (float)(element.To[2] - element.From[2]) / 16)));
            }
            foreach (var child in element.Children ?? []) Walk(child, matrix);
        }
        foreach (var element in elements) Walk(element, Mat4f.Create());
        return found;
    }

    private static Vec3f Transform(float[] m, Vec3f p) => new(
        m[0] * p.X + m[4] * p.Y + m[8] * p.Z + m[12],
        m[1] * p.X + m[5] * p.Y + m[9] * p.Z + m[13],
        m[2] * p.X + m[6] * p.Y + m[10] * p.Z + m[14]);

    private static ItemStack Stack(string attributes)
        => new(new Item { ItemId = 31, Code = new AssetLocation("test:sack"), Attributes = JsonObject.FromJson(attributes) });

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
