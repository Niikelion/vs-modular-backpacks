#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Turns the hinges that <see cref="AttachmentSwing.Rig"/> made, for every player in view. It uses the pose offsets
/// the game turns the head with, so it adds to whatever animation plays.
/// </summary>
public class AttachmentSwingSystem : ModSystem, IRenderer
{
    private ICoreClientAPI capi = null!;
    private readonly Dictionary<long, Wearer> wearers = [];

    public double RenderOrder => 0.5;
    public int RenderRange => 1;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        api.Event.RegisterRenderer(this, EnumRenderStage.Before, "attachmentswing");
        api.Event.OnEntityDespawn += Forget;
    }

    private void Forget(Entity entity, EntityDespawnData reason) => wearers.Remove(entity.EntityId);

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (capi.IsGamePaused) return;
        foreach (var player in capi.World.AllOnlinePlayers)
        {
            if (player.Entity is not { } entity) continue;
            if (!wearers.TryGetValue(entity.EntityId, out var wearer)) wearers[entity.EntityId] = wearer = new(entity);
            wearer.Update(deltaTime);
        }
    }

    public override void Dispose()
    {
        if (capi == null) return;
        capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
        capi.Event.OnEntityDespawn -= Forget;
    }

    private sealed class Wearer(EntityPlayer entity)
    {
        // A hinge on another one swings in that one's frame. ToCarrier turns its own frame into it.
        private sealed record Hinge(string Name, ElementPose Pose, ElementPose Parent, SwingPendulum Pendulum,
            Hinge? Carrier, Quaternion ToCarrier, float MaxDegrees);

        private IAnimator? animator;
        private List<Hinge> hinges = [];
        private readonly SmoothedPosition position = new(entity.Pos.XYZ);

        public void Update(float dt)
        {
            position.Update(entity.Pos.XYZ, dt);

            // Every change of gear, and of camera mode for our own player, brings another animator.
            var current = entity.AnimManager?.Animator;
            if (!ReferenceEquals(current, animator))
            {
                animator = current;
                Bind();
                return;    // its poses are only calculated from the next frame on
            }

            if (hinges.Count == 0 || !entity.IsRendered && !entity.IsShadowRendered) return;

            // The rotation the wearer was last drawn with: turning, swimming, gliding and riding are all in it.
            if (entity.Properties.Client.Renderer is not EntityShapeRenderer { ModelMat: { } drawn }) return;
            float[] body = (float[])drawn.Clone();
            if (!Normalize(body)) return;

            foreach (var hinge in hinges)
            {
                float[] frame = Mat4f.Mul(Mat4f.Create(), body, (hinge.Carrier ?? hinge).Parent.AnimModelMatrix);
                if (!Normalize(frame)) continue;

                float[] own = hinge.Pose.AnimModelMatrix;
                float x = own[12] - 0.5f, y = own[13], z = own[14] - 0.5f;
                var pivot = new Vec3d(
                    position.Value.X + body[0] * x + body[4] * y + body[8] * z,
                    position.Value.Y + body[1] * x + body[5] * y + body[9] * z,
                    position.Value.Z + body[2] * x + body[6] * y + body[10] * z);

                hinge.Pendulum.Update(pivot, frame, dt, hinge.Carrier?.Pendulum, hinge.MaxDegrees);
                var turn = hinge.Pendulum.Turn();
                if (hinge.Carrier != null)
                    turn = Quaternion.Inverse(hinge.ToCarrier) * Quaternion.Inverse(hinge.Carrier.Pendulum.Turn())
                        * turn * hinge.ToCarrier;
                float[] degrees = SwingPendulum.Degrees(turn);
                hinge.Pose.degOffX = degrees[0];
                hinge.Pose.degOffY = degrees[1];
                hinge.Pose.degOffZ = degrees[2];
            }
        }

        private void Bind()
        {
            var known = new Dictionary<string, Hinge>();
            foreach (var hinge in hinges)
            {
                hinge.Pose.degOffX = hinge.Pose.degOffY = hinge.Pose.degOffZ = 0;
                known[hinge.Name] = hinge;
            }
            hinges = [];
            if (animator is not AnimatorBase { RootPoses: { } roots }) return;
            var clearance = new Lazy<SwingClearance>(() => new(roots.Select(root => root.ForElement)));
            foreach (var root in roots) Collect(root, known, clearance, null);
        }

        private void Collect(ElementPose parent, Dictionary<string, Hinge> known, Lazy<SwingClearance> clearance,
            Hinge? carrier)
        {
            foreach (var pose in parent.ChildElementPoses ?? [])
            {
                var hinge = AttachmentSwing.SwingHinge.Decode(pose.ForElement?.Name) is { } settings
                    ? Bind(settings, pose, parent, carrier, clearance.Value)
                    : null;
                if (hinge != null)
                {
                    if (known.TryGetValue(hinge.Name, out var old)) hinge.Pendulum.ContinueFrom(old.Pendulum);
                    hinges.Add(hinge);
                }
                Collect(pose, known, clearance, hinge ?? carrier);
            }
        }

        // The model stands upright at rest, so that pose says where down and the sides are for a hinge.
        private static Hinge? Bind(AttachmentSwing.SwingHinge settings, ElementPose pose, ElementPose parent, Hinge? carrier,
            SwingClearance clearance)
        {
            // Two are enough for a rope with something on it; the turns below only undo one.
            if (carrier?.Carrier != null) return null;
            var element = pose.ForElement;
            if (ToHinge(element) is not { } own || ToHinge((carrier?.Pose ?? pose).ForElement) is not { } frame) return null;

            Vector3 down = -Vector3.UnitY, side = Vector3.UnitX, front = Vector3.UnitZ;
            Vector3? axis = null;
            float length = settings.Length, spring = 0;
            if (settings.Axis is { } single)
            {
                front = Vector3.Normalize(Vector3.Transform(new(single.X, single.Y, single.Z), Quaternion.Inverse(own)));
                if (MathF.Abs(front.Y) > 0.7f)
                {
                    // Upright, like a door: something light that wants to point away from the wearer.
                    float[] at = element.GetInverseModelMatrix();
                    at = Mat4f.Invert(Mat4f.Create(), at) ?? at;
                    down = new(at[12] - 0.5f, 0, at[14] - 0.5f);
                    (length, spring) = (0.4f, 160);
                }
                side = Vector3.Cross(front, down);
                if (side.Length() < 1e-3f) return null;
                side = Vector3.Normalize(side);
                down = Vector3.Cross(side, front);
                axis = front;
            }

            float usual = settings.MaxDegrees + (carrier?.MaxDegrees ?? 0);
            var limits = clearance.Measure(element, axis == null ? Math.Min(80, usual * SwingPendulum.FallReach) : usual, axis);
            return new(element.Name!, pose, parent,
                new(limits, length, Along(down), Along(side), Along(front), axis != null, spring, usual),
                carrier, Quaternion.Normalize(frame * Quaternion.Inverse(own)), settings.MaxDegrees);

            Vec3f Along(Vector3 axis)
            {
                var turned = Vector3.Transform(axis, frame);
                return new(turned.X, turned.Y, turned.Z);
            }
        }

        // The rotation from the resting model to the hinge's own frame.
        private static Quaternion? ToHinge(ShapeElement element)
        {
            float[] m = (float[])(element.inverseModelTransform ?? element.GetInverseModelMatrix()).Clone();
            if (!Normalize(m)) return null;
            return Quaternion.CreateFromRotationMatrix(new(
                m[0], m[1], m[2], 0,
                m[4], m[5], m[6], 0,
                m[8], m[9], m[10], 0,
                0, 0, 0, 1));
        }

        // Leaves only the rotation. Scales are uniform here.
        private static bool Normalize(float[] m)
        {
            for (int column = 0; column < 12; column += 4)
            {
                float size = MathF.Sqrt(m[column] * m[column] + m[column + 1] * m[column + 1] + m[column + 2] * m[column + 2]);
                if (!(size > 1e-6f)) return false;
                for (int row = 0; row < 3; row++) m[column + row] /= size;
            }
            return true;
        }
    }
}
