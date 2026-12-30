#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// How far each hinge of a wearer can swing in every direction before its attachment presses into anything else:
/// the bag, its other attachments, the wearer. Measured once per change of gear, on the resting pose.
/// </summary>
internal sealed class SwingClearance
{
    public const int Directions = 12;
    private const float StepDegrees = 2.5f;

    // What already touches or overlaps at rest may do so, and a little more: half a texture pixel.
    private const float Tolerance = 1 / 32f;

    private readonly record struct Box(Vector3 Centre, Vector3 X, Vector3 Y, Vector3 Z, float Reach)
    {
        public Box Turned(Vector3 pivot, Quaternion by) => new(Vector3.Transform(Centre - pivot, by) + pivot,
            Vector3.Transform(X, by), Vector3.Transform(Y, by), Vector3.Transform(Z, by), Reach);

        public Vector3 Side(int i) => i switch { 0 => X, 1 => Y, _ => Z };
    }

    private readonly List<(Box box, ShapeElement[] hinges)> boxes = [];    // hinges from the outside in
    private readonly Dictionary<ShapeElement, Vector3> pivots = [];

    public SwingClearance(IEnumerable<ShapeElement> roots)
    {
        foreach (var root in roots) Collect(root, Mat4f.Create(), []);
    }

    /// <summary>Largest angle in degrees per direction, evenly spread around the model's vertical axis from +x to +z.</summary>
    /// <param name="axis">The only axis it turns around, if any. The first direction is then where that turns down to.</param>
    public float[] Measure(ShapeElement hinge, float maxDegrees, Vector3? axis = null)
    {
        var limits = Enumerable.Repeat(maxDegrees, Directions).ToArray();
        if (!pivots.TryGetValue(hinge, out var pivot)) return limits;

        // A part never collides with what it hangs from.
        var own = boxes.Where(b => b.hinges.Contains(hinge)).Select(b => b.box).ToArray();
        var outermost = boxes.FirstOrDefault(b => b.hinges.Contains(hinge)).hinges?[0];
        if (own.Length == 0) return limits;
        float reach = own.Max(b => (b.Centre - pivot).Length() + b.Reach);
        var others = boxes.Where(b => b.hinges.FirstOrDefault() != outermost && (b.box.Centre - pivot).Length() < reach + b.box.Reach)
            .Select(b => b.box).ToArray();
        var allowed = new float[own.Length, others.Length];
        for (int a = 0; a < own.Length; a++)
            for (int b = 0; b < others.Length; b++)
                allowed[a, b] = Math.Max(0, Depth(own[a], others[b])) + Tolerance;

        if (axis is { } single)
        {
            float forward = Free(single), back = Free(-single);
            for (int i = 0; i < Directions; i++) limits[i] = i < Directions / 4 || i > Directions * 3 / 4 ? forward : back;
            return limits;
        }

        for (int i = 0; i < Directions; i++)
        {
            float direction = i * GameMath.TWOPI / Directions;
            limits[i] = Free(new(-MathF.Sin(direction), 0, MathF.Cos(direction)));    // turns down towards the direction
        }
        return limits;

        float Free(Vector3 around)
        {
            for (float angle = Math.Min(StepDegrees, maxDegrees), free = 0; ; free = angle, angle = Math.Min(angle + StepDegrees, maxDegrees))
            {
                if (Collides(own, others, allowed, pivot, Quaternion.CreateFromAxisAngle(around, angle * GameMath.DEG2RAD))) return free;
                if (angle >= maxDegrees) return maxDegrees;
            }
        }
    }

    private static bool Collides(Box[] own, Box[] others, float[,] allowed, Vector3 pivot, Quaternion turn)
    {
        for (int a = 0; a < own.Length; a++)
        {
            var turned = own[a].Turned(pivot, turn);
            for (int b = 0; b < others.Length; b++)
                if (Depth(turned, others[b]) > allowed[a, b]) return true;
        }
        return false;
    }

    private void Collect(ShapeElement element, float[] parent, ShapeElement[] hinges)
    {
        var m = Mat4f.Mul(Mat4f.Create(), parent, element.GetLocalTransformMatrix(0));
        if (AttachmentSwing.SwingHinge.Decode(element.Name) != null)
        {
            hinges = [.. hinges, element];
            pivots[element] = new(m[12], m[13], m[14]);
        }
        if (element is { From: { } from, To: { } to } && element.FacesResolved?.Any(face => face is { Enabled: true }) == true)
        {
            var half = new Vector3((float)(to[0] - from[0]) / 32, (float)(to[1] - from[1]) / 32, (float)(to[2] - from[2]) / 32);
            Vector3 x = new Vector3(m[0], m[1], m[2]) * half.X, y = new Vector3(m[4], m[5], m[6]) * half.Y, z = new Vector3(m[8], m[9], m[10]) * half.Z;
            boxes.Add((new(new Vector3(m[12], m[13], m[14]) + x + y + z, x, y, z, (x + y + z).Length()), hinges));
        }
        foreach (var child in element.Children ?? []) Collect(child, m, hinges);
    }

    // Separating axes: how deep two boxes are in each other, negative when apart.
    private static float Depth(in Box a, in Box b)
    {
        var between = b.Centre - a.Centre;
        float depth = a.Reach + b.Reach - between.Length();
        if (depth < 0) return depth;

        for (int i = 0; i < 3; i++)
        {
            Test(a.Side(i), a, b, ref depth);
            Test(b.Side(i), a, b, ref depth);
            for (int j = 0; j < 3 && depth >= 0; j++) Test(Vector3.Cross(a.Side(i), b.Side(j)), a, b, ref depth);
            if (depth < 0) return depth;
        }
        return depth;

        void Test(Vector3 axis, in Box one, in Box two, ref float least)
        {
            float size = axis.Length();
            if (size < 1e-7f) return;
            float overlap = (Extent(one, axis) + Extent(two, axis) - Math.Abs(Vector3.Dot(between, axis))) / size;
            if (overlap < least) least = overlap;
        }
    }

    private static float Extent(in Box box, Vector3 axis)
        => Math.Abs(Vector3.Dot(box.X, axis)) + Math.Abs(Vector3.Dot(box.Y, axis)) + Math.Abs(Vector3.Dot(box.Z, axis));
}
