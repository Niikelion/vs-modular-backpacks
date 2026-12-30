#nullable enable
using System;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Follows an entity's position without its stutter: that moves in physics ticks, so it stands still in some frames
/// and a swing would be jerked by it. Covers the same distance, a moment later.
/// </summary>
internal sealed class SmoothedPosition(Vec3d start)
{
    private const float Lag = 0.05f;    // seconds, in each of two passes
    private const double MaxJump = 2;   // further than this in a frame is a teleport

    private Vec3d last = start.Clone();
    private Vec3d once = new(), twice = new();

    public Vec3d Value { get; private set; } = start.Clone();

    public void Update(Vec3d position, float dt)
    {
        if (dt <= 0) return;
        var move = position.SubCopy(last);
        last = position.Clone();
        if (move.Length() > MaxJump)
        {
            Value = position.Clone();
            once = new();
            twice = new();
            return;
        }
        double share = 1 - Math.Exp(-dt / Lag);
        once += (move / dt - once) * share;
        twice += (once - twice) * share;
        Value += twice * dt;
    }
}
