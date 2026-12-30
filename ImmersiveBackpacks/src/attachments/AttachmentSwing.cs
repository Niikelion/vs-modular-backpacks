#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>Optional facet: occupants of this point swing on a moving wearer.</summary>
public interface ISwingingAttachmentPoint
{
    /// <summary>Largest angle in degrees; 0 leaves it to the occupant's own setting.</summary>
    float Swing { get; }
}

/// <summary>
/// Hangs swinging attachments of a worn shape on hinge elements, which <see cref="AttachmentSwingSystem"/> turns
/// while the wearer moves. A hinge is a joint of its own, so it needs a name in one of the wearer's animations.
/// </summary>
public static partial class AttachmentSwing
{
    private const string Mark = "addon-swing=";
    private const string HingePrefix = "ibhinge";
    private const string ConfigKey = "immersiveBackpackAttachment";

    // Joints exist only for elements some animation names. One match is enough, player models differ in what they have.
    private static readonly string[] carrierAnimations = ["walk", "idle", "idle1", "sprint"];

    // Some GPUs are limited to a few dozen joints, where running out makes the whole wearer invisible.
    private const int MinJointBudget = 100;

    /// <summary>Largest swing in degrees of an attachment at a point, 0 when it is fixed.</summary>
    public static float DegreesFor(ItemStack? stack, IAttachmentPoint point)
    {
        if (point is ISwingingAttachmentPoint { Swing: > 0 } swinging) return swinging.Swing;
        var config = AttachmentAttributes.Read(stack, ConfigKey);
        if (!config.Exists) return 0;
        var byTag = config["swingByPointTag"];
        var tags = (point as ITaggedAttachmentPoint)?.Tags ?? [];
        return (tags.Select(tag => byTag[tag]).FirstOrDefault(value => value.Exists) ?? config["swing"]).AsFloat();
    }

    internal static string WrapperName(float degrees)
        => degrees > 0 ? Mark + degrees.ToString(CultureInfo.InvariantCulture) : "addon";

    // A part of a swinging attachment's model that also swings on the rest of it, about its rotation origin.
    [GeneratedRegex(@"(?:^|_)swing_(\d+(?:\.\d+)?)$")]
    private static partial Regex PartName();

    [GeneratedRegex("(?:^|_)swing_axis_([xyz])$")]
    private static partial Regex AxisName();

    internal static float PartDegrees(string? name)
        => name != null && PartName().Match(name) is { Success: true } match
            ? float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
            : 0;

    /// <summary>
    /// Puts a hinge above every swinging attachment of a composed worn shape. Call it once, on the whole shape, before
    /// <see cref="Shape.SubclassForStepParenting"/> if you call that too. Without this they are drawn fixed.
    /// </summary>
    public static void Rig(Shape? shape)
    {
        if (shape?.Elements == null || Vintagestory.API.Config.GlobalConstants.MaxAnimatedElements < MinJointBudget) return;

        var names = new List<string>();
        shape.Elements = RigAll(shape.Elements, Mat4f.Create(), names, false);
        if (names.Count == 0) return;

        shape.Animations = [.. shape.Animations ?? [], .. carrierAnimations.Select(code => new Animation
        {
            Code = code,
            Name = code,
            QuantityFrames = 1,
            KeyFrames =
            [
                new AnimationKeyFrame
                {
                    Frame = 0,
                    Elements = names.ToDictionary(name => name, _ => new AnimationKeyFrameElement())
                }
            ]
        })];
    }

    private static ShapeElement[] RigAll(ShapeElement[] elements, float[] parent, List<string> names, bool swinging)
    {
        var result = (ShapeElement[])elements.Clone();
        for (int i = 0; i < result.Length; i++)
        {
            var element = result[i];
            float degrees = WrapperDegrees(element.Name), part = degrees > 0 || !swinging ? 0 : PartDegrees(element.Name);
            // Joints find their resting place through their parents, which loaded shapes don't have yet.
            foreach (var child in element.Children ?? []) child.ParentElement = element;
            if (element.Children is { Length: > 0 })
                element.Children = RigAll(element.Children, Mul(parent, element), names,
                    degrees > 0 || swinging && !IsWrapper(element.Name));

            if (degrees <= 0 && part <= 0) continue;
            if (Hang(element, parent, Math.Max(degrees, part), part > 0, names.Count) is not { } hinge) continue;
            names.Add(hinge.Name!);
            result[i] = hinge;
        }
        return result;
    }

    private static float WrapperDegrees(string? name)
    {
        int mark = name?.IndexOf(Mark, StringComparison.Ordinal) ?? -1;
        return mark >= 0 && float.TryParse(name![(mark + Mark.Length)..], NumberStyles.Float, CultureInfo.InvariantCulture,
            out float degrees) ? degrees : 0;
    }

    // An empty swing_axis_x, _y or _z element in the attachment's own model: it only turns around that line.
    private static (Vec3f pivot, Vec3f axis)? OwnAxis(ShapeElement element, float[] parent)
    {
        foreach (var child in element.Children ?? [])
        {
            if (IsWrapper(child.Name)) continue;
            var matrix = Mul(parent, child);
            if (AxisName().Match(child.Name ?? "") is { Success: true } match && child is { From: { } from, RotationOrigin: { } origin })
            {
                int column = "xyz".IndexOf(match.Groups[1].Value[0]) * 4;
                return (Transform(matrix, new((float)(origin[0] - from[0]) / 16, (float)(origin[1] - from[1]) / 16, (float)(origin[2] - from[2]) / 16)),
                    new Vec3f(matrix[column], matrix[column + 1], matrix[column + 2]).Normalize());
            }
            if (OwnAxis(child, matrix) is { } found) return found;
        }
        return null;
    }

    private static bool IsWrapper(string? name)
        => name != null && (name.EndsWith("addon", StringComparison.Ordinal) || name.Contains(Mark, StringComparison.Ordinal));

    // An attachment hangs from the middle of whatever is at its own top, whatever it carries. A part says where.
    private static ShapeElement? Hang(ShapeElement attachment, float[] parent, float degrees, bool part, int number)
    {
        var corners = new List<Vec3f>();
        Visit(attachment, parent, corners, false);
        if (corners.Count == 0) Visit(attachment, parent, corners, true);
        if (corners.Count == 0) return null;

        var all = new Bounds();
        foreach (var corner in corners) all.Add(corner);
        var top = new Bounds();
        foreach (var corner in corners)
            if (corner.Y >= all.Max.Y - (all.Max.Y - all.Min.Y) * 0.15f) top.Add(corner);

        var inverse = Mat4f.Invert(Mat4f.Create(), parent);
        if (inverse == null) return null;
        var pivot = Transform(inverse, new Vec3f((top.Min.X + top.Max.X) / 2, all.Max.Y, (top.Min.Z + top.Max.Z) / 2));
        // Relative to the parent, which is the hinge's frame.
        var fixedAxis = part ? null : OwnAxis(attachment, attachment.GetLocalTransformMatrix(0));
        if (fixedAxis != null) pivot = fixedAxis.Value.pivot;
        double[] origin = part && attachment.RotationOrigin is { Length: >= 3 } own
            ? [.. own]
            : [pivot.X * 16, pivot.Y * 16, pivot.Z * 16];

        var hinge = new ShapeElement
        {
            Name = new SwingHinge(degrees, Math.Max(0.05f, all.Max.Y - all.Min.Y), fixedAxis?.axis).Encode(number),
            From = [.. origin],
            To = [.. origin],
            RotationOrigin = [.. origin],
            StepParentName = attachment.StepParentName,
            ParentElement = attachment.ParentElement,
            Children = [attachment],
            FacesResolved = new ShapeElementFace[6]
        };
        attachment.StepParentName = null;
        attachment.ParentElement = hinge;
        for (int i = 0; i < 3; i++)
        {
            attachment.From![i] -= origin[i];
            attachment.To![i] -= origin[i];
            attachment.RotationOrigin![i] -= origin[i];
        }
        return hinge;
    }

    private static void Visit(ShapeElement element, float[] parent, List<Vec3f> corners, bool carried)
    {
        var matrix = Mul(parent, element);
        if (element is { From: { } from, To: { } to } && element.FacesResolved?.Any(face => face is { Enabled: true }) == true)
            for (int i = 0; i < 8; i++)
                corners.Add(Transform(matrix, new Vec3f(
                    (i & 1) == 0 ? 0 : (float)(to[0] - from[0]) / 16,
                    (i & 2) == 0 ? 0 : (float)(to[1] - from[1]) / 16,
                    (i & 4) == 0 ? 0 : (float)(to[2] - from[2]) / 16)));
        foreach (var child in element.Children ?? [])
            if (carried || !IsWrapper(child.Name)) Visit(child, matrix, corners, carried);
    }

    private static float[] Mul(float[] parent, ShapeElement element)
        => Mat4f.Mul(Mat4f.Create(), parent, element.GetLocalTransformMatrix(0));

    private static Vec3f Transform(float[] m, Vec3f p) => new(
        m[0] * p.X + m[4] * p.Y + m[8] * p.Z + m[12],
        m[1] * p.X + m[5] * p.Y + m[9] * p.Z + m[13],
        m[2] * p.X + m[6] * p.Y + m[10] * p.Z + m[14]);

    /// <summary>A hinge's settings, kept in its element name: the only thing that survives the game's shape cloning
    /// and texture prefixing.</summary>
    internal readonly record struct SwingHinge(float MaxDegrees, float Length, Vec3f? Axis = null)
    {
        public string Encode(int number) => string.Create(CultureInfo.InvariantCulture,
            $"{HingePrefix}{number}|{MaxDegrees}|{Length:0.###}")
            + (Axis == null ? "" : string.Create(CultureInfo.InvariantCulture, $"|{Axis.X:0.####}|{Axis.Y:0.####}|{Axis.Z:0.####}"));

        public static SwingHinge? Decode(string? name)
        {
            int start = name?.IndexOf(HingePrefix, StringComparison.Ordinal) ?? -1;
            if (start < 0) return null;
            var parts = name![start..].Split('|');
            if (parts.Length is not (3 or 6) || !Read(1, out float degrees) || !Read(2, out float length)) return null;
            if (parts.Length == 3) return new(degrees, length);
            return Read(3, out float x) && Read(4, out float y) && Read(5, out float z)
                ? new(degrees, length, new(x, y, z))
                : null;

            bool Read(int i, out float value)
                => float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }

    private sealed class Bounds
    {
        public readonly Vec3f Min = new(float.MaxValue, float.MaxValue, float.MaxValue);
        public readonly Vec3f Max = new(float.MinValue, float.MinValue, float.MinValue);

        public void Add(Vec3f p)
        {
            Min.Set(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y), Math.Min(Min.Z, p.Z));
            Max.Set(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y), Math.Max(Max.Z, p.Z));
        }
    }
}
