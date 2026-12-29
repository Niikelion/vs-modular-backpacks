#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Bakes an owner's attachment-point config into <see cref="SlotData"/>. Geometry comes from the shape's
/// <c>slot_&lt;code&gt;</c> marker, else from the point's <c>hitbox</c>; a point with neither is skipped.
/// </summary>
public static class SlotDataLoader
{
    private readonly record struct CacheKey(JToken? Points, string? Shape, string Context);

    private static readonly ConditionalWeakTable<ICoreAPI, ConcurrentDictionary<CacheKey, SlotData[]>> caches = new();

    /// <summary>
    /// Loads points using the markers of a shape asset (by default the shape the collectible attaches with).
    /// Cached per game session, since hosts ask for points every frame; treat the geometry as read-only.
    /// </summary>
    /// <param name="points">The JSON array of points.</param>
    /// <param name="context">Which per-point transform applies: <c>placed</c> or <c>worn</c>.</param>
    /// <param name="additionalTransform">Applied to every occupant, after the point's own transform.</param>
    public static SlotData[] Load(ICoreAPI? api, CollectibleObject collectible, JsonObject? points,
        string? shapeBasePath = null, string context = "placed", AttachmentTransform? additionalTransform = null)
    {
        if (points is not { Exists: true }) return [];
        shapeBasePath ??= ShapeBase(collectible);

        var baked = Baked(api, collectible, points, shapeBasePath, context);
        return additionalTransform == null
            ? [.. baked]
            : [.. baked.Select(s => s with { Transform = s.Transform.CombinedWith(additionalTransform) })];
    }

    /// <summary>Loads points using the markers of an already loaded shape, e.g. one rescaled to its wearer.</summary>
    public static SlotData[] Load(ICoreAPI? api, CollectibleObject collectible, JsonObject? points,
        Shape shape, string context)
        => points is not { Exists: true }
            ? []
            : Bake(api, collectible, points, AttachmentMesh.ReadSlots(shape), context);

    private static SlotData[] Baked(ICoreAPI? api, CollectibleObject collectible, JsonObject points,
        string? shapeBasePath, string context)
    {
        if (api == null) return Bake(api, collectible, points, new(), context);

        var cache = caches.GetOrCreateValue(api);
        var key = new CacheKey(points.Token, shapeBasePath, context);
        if (cache.TryGetValue(key, out var cached)) return cached;

        var shape = AttachmentComposer.LoadShape(api, shapeBasePath, collectible.Code.Domain);
        var baked = Bake(api, collectible, points, AttachmentMesh.ReadSlots(shape), context);
        // A shape that is not available yet may load later, so only a final answer is kept.
        if (shape != null || string.IsNullOrEmpty(shapeBasePath)) cache[key] = baked;
        return baked;
    }

    private static SlotData[] Bake(ICoreAPI? api, CollectibleObject collectible, JsonObject points,
        Dictionary<string, AttachmentMesh.SlotMarker> markers, string context)
    {
        var result = new List<SlotData>();
        var codes = new HashSet<string>();
        foreach (var config in points.AsArray() ?? [])
        {
            string? code = config["code"].AsString();
            if (string.IsNullOrEmpty(code))
            {
                Skip(api, collectible, "<unnamed>", "it has no code");
                continue;
            }

            Cuboidf box;
            Vec3f origin;
            AttachmentTransform transform;
            if (markers.TryGetValue(code, out var marker))
            {
                box = Scale(marker.Box);
                origin = marker.Origin / 16f;
                transform = AttachmentTransform.FromRotation(marker.Rotation)
                    .CombinedWith(ReadTransform(api, collectible, code, config[context]));
            }
            else
            {
                if (ParseHitbox(config["hitbox"]) is not { } parsedBox)
                {
                    Skip(api, collectible, code, $"the {context} shape has no slot_{code} marker and it has no hitbox");
                    continue;
                }
                box = parsedBox;
                origin = box.Center.ToVec3f();
                transform = ReadTransform(api, collectible, code, config[context]);
            }

            // Occupants are saved by point code, so a repeated code would load the same item twice.
            if (!codes.Add(code))
            {
                Skip(api, collectible, code, "its code is already used");
                continue;
            }

            result.Add(new(
                code,
                box,
                origin,
                transform,
                ParseMirror(Strings(config["mirror"])),
                config["virtual"].AsBool(),
                Strings(config["slots"]),
                Strings(config["tags"]),
                config
            ));
        }
        return ValidateVirtuals(api, collectible, result);
    }

    // The point stays without its transform: dropping it would lose the addon saved there.
    private static AttachmentTransform ReadTransform(ICoreAPI? api, CollectibleObject collectible, string code, JsonObject config)
    {
        try { return AttachmentTransform.FromModelTransform(config); }
        catch (Exception e)
        {
            AttachmentLog.WarnOnce(api, $"Ignoring the transform of attachment point {code} on {collectible.Code}: {e.Message}");
            return new();
        }
    }

    private static string? ShapeBase(CollectibleObject collectible)
    {
        var shape = AttachmentMesh.AttachedShapeComposite(collectible.Attributes?["immersiveBackpackAttachment"], collectible.Code?.Domain ?? "game")
            ?? (collectible as Item)?.Shape
            ?? (collectible as Block)?.Shape;
        return shape?.Base?.ToString();
    }

    private static Cuboidf Scale(Cuboidf box)
        => new(box.X1 / 16f, box.Y1 / 16f, box.Z1 / 16f,
            box.X2 / 16f, box.Y2 / 16f, box.Z2 / 16f);

    private static Cuboidf? ParseHitbox(JsonObject value)
    {
        float[]? coordinates = value.AsArray<float>();
        return coordinates is { Length: >= 6 }
            ? new Cuboidf(coordinates[0], coordinates[1], coordinates[2],
                coordinates[3], coordinates[4], coordinates[5])
            : null;
    }

    private static AttachmentMirror ParseMirror(string[] axes)
    {
        var mirror = AttachmentMirror.None;
        foreach (string axis in axes)
            mirror |= axis.ToLowerInvariant() switch
            {
                "x" => AttachmentMirror.X,
                "y" => AttachmentMirror.Y,
                "z" => AttachmentMirror.Z,
                _ => AttachmentMirror.None
            };
        return mirror;
    }

    private static SlotData[] ValidateVirtuals(ICoreAPI? api, CollectibleObject collectible, List<SlotData> slots)
    {
        var real = slots.Where(s => !s.Virtual).Select(s => s.Code).ToHashSet();
        var valid = new List<SlotData>(slots.Count);
        foreach (var slot in slots)
        {
            if (!slot.Virtual || slot.Slots.Length > 0 && slot.Slots.All(real.Contains)) valid.Add(slot);
            else Skip(api, collectible, slot.Code, "a virtual point's slots must be existing real points");
        }
        return [.. valid];
    }

    private static void Skip(ICoreAPI? api, CollectibleObject collectible, string code, string reason)
        => AttachmentLog.WarnOnce(api, $"Skipping attachment point {code} on {collectible.Code}: {reason}.");

    private static string[] Strings(JsonObject value)
        => [.. (value.AsArray<string?>() ?? []).OfType<string>()];
}
