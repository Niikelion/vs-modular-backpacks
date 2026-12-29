#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace ImmersiveBackpacks.compat;

/// <summary>
/// Attribute Rendering Library keeps an item's variants on the stack. Placed and held bags draw them through its
/// <c>IContainedMeshSource</c>; this adds the worn shape, the textures of our own attached shapes, and attachment
/// settings per variant, written the library's way under <c>attributes.ARL_attributes</c>.
/// Its data is read by name, so there is no dependency on the library.
/// </summary>
public class AttributeRenderingLibraryCompat : ModSystem
{
    private const string VariantTree = "types";
    private const string TypedAttributes = "ARL_attributes";
    private const string VariantInterface = "AttributeRenderingLibrary.IShapeTexturesFromAttributes";

    private bool client;

    public override bool ShouldLoad(ICoreAPI api) => api.ModLoader.IsModEnabled("attributerenderinglibrary");

    public override void Start(ICoreAPI api) => AttachmentAttributes.AddSource(TypedAttribute);

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = true;
        AttachmentComposer.StackShapeSources.Add(VariantShape);
        AttachmentStackTextures.Sources.Add(VariantTextures);
    }

    public override void Dispose()
    {
        AttachmentAttributes.RemoveSource(TypedAttribute);
        if (!client) return;
        AttachmentComposer.StackShapeSources.Remove(VariantShape);
        AttachmentStackTextures.Sources.Remove(VariantTextures);
    }

    // ---- settings ----

    private static JsonObject? TypedAttribute(ItemStack stack, string key)
    {
        if (stack.Collectible?.Attributes?[TypedAttributes][key].Token is not JObject byType) return null;
        var variants = VariantsOf(stack);
        var match = byType.Properties().FirstOrDefault(p => Matches(p.Name, variants));
        if (match == null) return null;

        var value = new JsonObject(match.Value.DeepClone());
        foreach (var (code, state) in variants) value.FillPlaceHolder(code, state);
        return value;
    }

    // ---- looks ----

    private static Shape? VariantShape(ICoreAPI api, ItemStack stack)
    {
        if (VariantOwner(stack.Collectible) is not { } owner) return null;
        var variants = VariantsOf(stack);
        if (variants.Count == 0) return null;

        var look = Find<CompositeShape>(owner, "shapeByType", variants)
            ?? stack.Item?.Shape ?? stack.Block?.Shape;
        if (look?.Base == null) return null;
        string[]? selective = Elements("ShapeSelectiveElements", look.SelectiveElements);
        string[]? ignored = Elements("ShapeIgnoreElements", look.IgnoreElements);
        if (Load(look) is not { } shape) return null;
        shape.Elements = Posed(shape.Elements, look);

        int index = 0;
        foreach (var overlay in look.Overlays ?? [])
        {
            // The library also skips overlays a variant has no file for.
            if (overlay.Base == null || Load(overlay) is not { } layer) continue;
            AttachmentComposer.PrefixShape(layer, "overlay" + index++ + "_");
            shape.Elements = [.. shape.Elements, .. Posed(layer.Elements, overlay)];
            foreach (var (code, path) in layer.Textures) shape.Textures[code] = path;
            foreach (var (code, size) in layer.TextureSizes) shape.TextureSizes[code] = size;
        }
        return shape;

        Shape? Load(CompositeShape composite)
        {
            var loaded = AttachmentComposer.LoadShape(api, Fill(composite.Base.ToString(), variants),
                stack.Collectible!.Code.Domain);
            if (loaded?.Elements is not { Length: > 0 }) return null;
            loaded.Textures ??= new();
            loaded.TextureSizes ??= new();
            loaded.Elements = Visible(loaded.Elements, selective, ignored);
            AttachmentComposer.ApplyAddonTextures(stack, loaded);
            return loaded;
        }

        string[]? Elements(string name, string[]? own)
        {
            var lists = Find<string[]>(owner, name + "ByType", variants) is { } first
                ? [first]
                : FindAll<string[]>(owner, name + "CombineByType", variants).ToArray();
            return lists.Length == 0 && own == null
                ? null
                : [.. lists.SelectMany(l => l).Concat(own ?? []).Select(e => Fill(e, variants))];
        }
    }

    private static IReadOnlyDictionary<string, AssetLocation>? VariantTextures(ItemStack stack)
    {
        if (VariantOwner(stack.Collectible) is not { } owner) return null;
        var variants = VariantsOf(stack);
        return Find<Dictionary<string, CompositeTexture>>(owner, "texturesByType", variants)?
            .Where(t => t.Value?.Base != null)
            .ToDictionary(t => t.Key, t => new AssetLocation(t.Value.Base.Domain, Fill(t.Value.Base.Path, variants)));
    }

    // ---- the library's format ----

    private static List<(string code, string state)> VariantsOf(ItemStack stack)
        => stack.Attributes?.GetTreeAttribute(VariantTree) is { } tree
            ? [.. tree.Select(v => (v.Key, tree.GetAsString(v.Key) ?? ""))]
            : [];

    // Keys look like "metal-iron" or "metal-*::size-large", where every part has to match a variant.
    private static bool Matches(string key, List<(string code, string state)> variants)
        => key.Split("::").All(part => variants.Any(v => WildcardUtil.Match(part, v.code + "-" + v.state)));

    private static string Fill(string text, List<(string code, string state)> variants)
        => variants.Aggregate(text, (t, v) => t.Replace("{" + v.code + "}", v.state));

    private static object? VariantOwner(CollectibleObject? collectible)
        => collectible == null
            ? null
            : new object[] { collectible }.Concat(collectible.CollectibleBehaviors ?? [])
                .Concat((collectible as Block)?.BlockBehaviors ?? [])
                .FirstOrDefault(o => o.GetType().GetInterface(VariantInterface) != null);

    private static T? Find<T>(object owner, string property, List<(string code, string state)> variants) where T : class
        => FindAll<T>(owner, property, variants).FirstOrDefault();

    private static IEnumerable<T> FindAll<T>(object owner, string property, List<(string code, string state)> variants)
        where T : class
        => (owner.GetType().GetProperty(property)?.GetValue(owner) as Dictionary<string, T> ?? [])
            .Where(entry => entry.Value != null && Matches(entry.Key, variants))
            .Select(entry => entry.Value);

    // ---- what the tesselator does to a mesh, done to shape elements ----

    /// <summary>Applies selective and ignored elements by the tesselator's rules.</summary>
    private static ShapeElement[] Visible(ShapeElement[] elements, string[]? selective, string[]? ignored)
    {
        if (selective == null && ignored == null) return elements;
        var kept = new List<ShapeElement>();
        foreach (var element in elements)
        {
            string[]? inner = null;
            if (selective != null && !Selects(selective, element.Name, out inner)) continue;
            if (ignored != null && Selects(ignored, element.Name, out _)) continue;
            // Selecting an element also decides about its children, so ignored names no longer apply below it.
            if (element.Children != null) element.Children = Visible(element.Children, inner, inner == null ? ignored : null);
            kept.Add(element);
        }
        return [.. kept];
    }

    private static bool Selects(string[] paths, string? name, out string[] children)
    {
        children = [];
        name ??= "";
        foreach (string path in paths)
        {
            if (path == name) return true;
            if (path == "*" || path == name + "/*"
                || path.EndsWith('*') && name.StartsWith(path[..^1], StringComparison.Ordinal))
            {
                children = ["*"];
                return true;
            }
            if (!path.StartsWith(name + "/", StringComparison.Ordinal)) continue;
            children = [.. paths.Where(p => p.StartsWith(name + "/", StringComparison.Ordinal)).Select(p => p[(name.Length + 1)..])];
            return true;
        }
        return false;
    }

    private static ShapeElement[] Posed(ShapeElement[] elements, CompositeShape pose)
    {
        if (pose.Scale != 1f)
            elements = [Group(elements, [8, 0, 8], [0, 0, 0], new(), pose.Scale)];
        if (pose.rotateX != 0 || pose.rotateY != 0 || pose.rotateZ != 0 || pose.offsetX != 0 || pose.offsetY != 0 || pose.offsetZ != 0)
            elements = [Group(elements, [8, 8, 8], [pose.offsetX * 16, pose.offsetY * 16, pose.offsetZ * 16], pose.RotateXYZCopy, 1)];
        return elements;
    }

    private static ShapeElement Group(ShapeElement[] children, double[] pivot, double[] offset,
        Vintagestory.API.MathTools.Vec3f rotation, double scale)
    {
        var group = new ShapeElement
        {
            Name = "pose",
            From = offset,
            To = [.. offset],
            RotationOrigin = [pivot[0] + offset[0], pivot[1] + offset[1], pivot[2] + offset[2]],
            RotationX = rotation.X, RotationY = rotation.Y, RotationZ = rotation.Z,
            ScaleX = scale, ScaleY = scale, ScaleZ = scale,
            Children = children,
            FacesResolved = new ShapeElementFace[6]
        };
        foreach (var child in children)
        {
            child.ParentElement = group;
            // A body-worn model would leave the bag for that part of the wearer.
            child.StepParentName = null;
        }
        return group;
    }
}
