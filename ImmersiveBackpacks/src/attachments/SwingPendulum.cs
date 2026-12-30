#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>A weight on a rod below a moving pivot, in world space, kept within limits set in the hinge's own frame.</summary>
/// <param name="limits">Largest angle in degrees per direction, evenly spread from <paramref name="side"/> towards
/// <paramref name="front"/>. These two and <paramref name="down"/> are at right angles.</param>
/// <param name="oneAxis">Whether it only turns around <paramref name="front"/>.</param>
/// <param name="spring">Pull towards the resting direction in place of gravity, which cannot turn an upright axis.</param>
/// <param name="usualDegrees">Largest angle except in a fall, which allows <see cref="FallReach"/> times as much.</param>
internal sealed class SwingPendulum(float[] limits, float length, Vec3f down, Vec3f side, Vec3f front, bool oneAxis = false, float spring = 0,
    float usualDegrees = 90)
{
    private const float Gravity = 9.8f;
    private const float Step = 1 / 120f;
    private const float Damping = 6f;       // of the swing itself, per second
    private const float AirDrag = 0.4f;     // of the movement through the world, per second
    private const float MaxSpeed = 2.5f;      // relative to the pivot; stairs and landings would kick harder
    // A real fall is weightless and looks dead. This lifts the weight to the side where it has the most room.
    public const float FallReach = 1.8f;
    private const float Lift = 5f;          // per second of falling speed
    private const float SlowFall = 1f, FastFall = 4f;
    private const double MaxJump = 2;       // a pivot that moved further in a frame was teleported

    private readonly float[] maxSin = Array.ConvertAll(limits, degrees => MathF.Sin(degrees * GameMath.DEG2RAD));

    private readonly Vec3f open = spring > 0 ? new() : Open(limits, side, front);
    private float reach = 1;

    private Vec3d? lastPivot;
    private Vec3f direction = down.Clone();    // hinge frame
    private Vec3f velocity = new();            // world
    private Vec3f? carrierDirection;
    private float minCos, maxFromCarrier;

    /// <summary>Current direction of the rod in the hinge's frame.</summary>
    public Vec3f Direction => direction;

    /// <summary>Keeps swinging where another pendulum for the same hinge was, after a change of gear.</summary>
    public void ContinueFrom(SwingPendulum other)
    {
        lastPivot = other.lastPivot;
        direction = Limit(other.direction);
        velocity = other.velocity;
        reach = other.reach;
    }

    /// <param name="pivot">World position of the hinge.</param>
    /// <param name="frame">Rotation of the hinge's frame in the world, as the first three columns of a matrix.</param>
    /// <param name="dt">Seconds since the last call.</param>
    /// <param name="carrier">The pendulum this one hangs on, in the same frame. Its own limits still count from rest.</param>
    /// <param name="fromCarrier">Largest angle in degrees between the two.</param>
    public void Update(Vec3d pivot, float[] frame, float dt, SwingPendulum? carrier = null, float fromCarrier = 0)
    {
        carrierDirection = carrier?.direction;
        minCos = MathF.Cos(fromCarrier * GameMath.DEG2RAD);
        maxFromCarrier = MathF.Sin(fromCarrier * GameMath.DEG2RAD);
        if (dt <= 0) return;
        var move = lastPivot == null ? null : pivot.SubCopy(lastPivot);
        lastPivot = pivot.Clone();
        if (move == null || move.Length() > MaxJump)
        {
            direction = down.Clone();
            velocity = new();
            reach = 1;
            return;
        }

        var pivotVelocity = (move / dt).ToVec3f();
        var rod = Rotate(frame, direction) * length;
        float time = Math.Min(dt, 0.25f);
        int steps = Math.Max(1, (int)MathF.Ceiling(time / Step));
        float h = time / steps;
        var pull = spring > 0 ? Rotate(frame, down) * spring : new Vec3f(0, -Gravity, 0);
        float fall = Math.Max(0, -pivotVelocity.Y - SlowFall);
        pull += Rotate(frame, open) * (Lift * Math.Min(fall, FastFall));
        float wanted = 1 + (FallReach - 1) * Math.Min(1, fall / (FastFall - SlowFall));
        reach = wanted > reach ? wanted : GameMath.Lerp(wanted, reach, MathF.Exp(-6 * time));
        for (int i = 0; i < steps; i++)
        {
            var relative = velocity - pivotVelocity;
            relative *= MathF.Exp(-Damping * h);
            velocity = (pivotVelocity + relative) * (1 - AirDrag * h);
            velocity += pull * h;

            var from = rod;
            direction = Limit(RotateBack(frame, (rod + (velocity - pivotVelocity) * h).Normalize()));
            rod = Rotate(frame, direction) * length;

            relative = (rod - from) * (1 / h);
            float speed = relative.Length();
            if (speed > MaxSpeed) relative *= MaxSpeed / speed;
            velocity = pivotVelocity + relative;
        }
    }

    private Vec3f Limit(Vec3f d)
    {
        if (oneAxis) d = (d - front * d.Dot(front)).Normalize();
        float along = d.Dot(down);
        var sideways = d - down * along;
        if (along < 0 && sideways.Length() is > 1e-5f and var tipped) sideways *= 1 / tipped;

        float size = sideways.Length(), max = MaxSin(sideways);
        if (size > max) sideways *= max / size;
        var limited = down * MathF.Sqrt(1 - sideways.Dot(sideways)) + sideways;

        if (carrierDirection == null || limited.Dot(carrierDirection) >= minCos) return limited;
        var away = (limited - carrierDirection * limited.Dot(carrierDirection)).Normalize();
        return carrierDirection * minCos + away * maxFromCarrier;
    }

    private float MaxSin(Vec3f sideways)
    {
        float at = GameMath.Mod(MathF.Atan2(sideways.Dot(front), sideways.Dot(side)) / GameMath.TWOPI, 1) * maxSin.Length;
        int before = (int)at % maxSin.Length;
        return Math.Min(GameMath.Lerp(maxSin[before], maxSin[(before + 1) % maxSin.Length], at - (int)at),
            MathF.Sin(Math.Min(90, usualDegrees * reach) * GameMath.DEG2RAD));
    }

    // Away from what stops it, by how one-sided the limits are.
    private static Vec3f Open(float[] limits, Vec3f side, Vec3f front)
    {
        var sum = new Vec3f();
        for (int i = 0; i < limits.Length; i++)
        {
            float angle = i * GameMath.TWOPI / limits.Length;
            sum += (side * MathF.Cos(angle) + front * MathF.Sin(angle)) * limits[i];
        }
        return sum.Length() > limits.Max() * 0.5f ? sum.Normalize() : new();
    }

    private static Vec3f Rotate(float[] m, Vec3f v) => new(
        m[0] * v.X + m[4] * v.Y + m[8] * v.Z,
        m[1] * v.X + m[5] * v.Y + m[9] * v.Z,
        m[2] * v.X + m[6] * v.Y + m[10] * v.Z);

    private static Vec3f RotateBack(float[] m, Vec3f v) => new(
        m[0] * v.X + m[1] * v.Y + m[2] * v.Z,
        m[4] * v.X + m[5] * v.Y + m[6] * v.Z,
        m[8] * v.X + m[9] * v.Y + m[10] * v.Z);

    /// <summary>The shortest rotation from rest to the current direction.</summary>
    public Quaternion Turn()
    {
        var axis = down.Cross(direction);
        return Quaternion.Normalize(new(axis.X, axis.Y, axis.Z, 1 + down.Dot(direction)));
    }

    /// <summary>XYZ Euler angles in degrees, as shape elements use them.</summary>
    public static float[] Degrees(Quaternion turn)
    {
        var m = Matrix4x4.CreateFromQuaternion(turn);    // its rows are our columns
        return AttachmentTransform.ExtractEuler(
        [
            m.M11, m.M12, m.M13, 0,
            m.M21, m.M22, m.M23, 0,
            m.M31, m.M32, m.M33, 0,
            0, 0, 0, 1
        ]);
    }
}
