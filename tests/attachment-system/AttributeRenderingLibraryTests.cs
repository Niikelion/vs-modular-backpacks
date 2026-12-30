using System;
using System.Collections.Generic;
using System.Linq;
using AttributeRenderingLibrary;
using ImmersiveBackpacks.compat;
using ImmersiveBackpacks.items;
using ImmersiveBackpacks.points;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AttributeRenderingLibrary
{
    // The library's own names: the compat finds them by reflection.
    public interface IShapeTexturesFromAttributes
    {
        Dictionary<string, CompositeShape> shapeByType { get; }
        Dictionary<string, Dictionary<string, CompositeTexture>> texturesByType { get; }
    }
}

internal static class AttributeRenderingLibraryTests
{
    private sealed class VariantBehavior(CollectibleObject item) : CollectibleBehavior(item), IShapeTexturesFromAttributes
    {
        public Dictionary<string, CompositeShape> shapeByType { get; init; }
        public Dictionary<string, Dictionary<string, CompositeTexture>> texturesByType { get; init; }
        public Dictionary<string, string[]> ShapeIgnoreElementsByType { get; init; }
        public Dictionary<string, string[]> ShapeSelectiveElementsCombineByType { get; init; }
    }

    internal static void Run()
    {
        var compat = new AttributeRenderingLibraryCompat();
        var api = Api();
        compat.Start(api);
        compat.Start(api);
        compat.StartClientSide(api);
        try
        {
            SettingsFollowTheVariant();
            WornShapeFollowsTheVariant(api);
            AttachedShapeWins(api);
            PosesMatchTheTesselator(api);
            BagBodyFollowsTheVariant();
            compat.Dispose();
            Assert(AttachmentCategories.Of(Quiver(("size", "large"))).SequenceEqual(["sack"]),
                "One side closing must not remove the other side's settings.");
        }
        finally { compat.Dispose(); }

        Assert(AttachmentCategories.Of(Quiver(("size", "large"))).SequenceEqual(["pouch"])
            && AttachmentComposer.StackShapeSources.Count == 0 && AttachmentStackTextures.Sources.Count == 0,
            "Nothing may stay registered after the world closes.");
        Console.WriteLine("Attribute Rendering Library checks passed.");
    }

    private static void SettingsFollowTheVariant()
    {
        Assert(AttachmentCategories.Of(Quiver()).SequenceEqual(["pouch"]), "A stack without variants has its item's settings.");
        Assert(AttachmentCategories.Of(Quiver(("size", "large"))).SequenceEqual(["sack"])
            && AttachmentCategories.Of(Quiver(("size", "small"))).SequenceEqual(["pouch"]),
            "Variants of one item must keep their own category.");
        Assert(AttachmentCategories.Of(Quiver(("size", "huge"), ("wood", "oak"))).SequenceEqual(["pack-oak"]),
            "A '::' key needs all its parts, and placeholders must be filled.");
        Assert(AttachmentCategories.Of(Quiver(("size", "huge"), ("wood", "ash"))).SequenceEqual(["pack-ash"]),
            "Filling placeholders must not change the item's own attributes.");
        Assert(AttachmentCategories.Of(Quiver(("size", "huge"))).SequenceEqual(["pouch"]), "A partial match is no match.");
        Assert(AttachmentTransform.ForItem(Quiver(("size", "large")), "placed").Scale == 0.5f
            && AttachmentMesh.ModelOrigin(Quiver(("size", "large"))).Y == 0.25f, "Placement must follow the variant.");
        Assert(AttachmentCategories.MayAttach(Quiver().Collectible)
            && !AttachmentCategories.MayAttach(new Item { Attributes = JsonObject.FromJson("""{ "x": { "y": 1 } }""") }),
            "Items with settings on some variants only must still be offered.");
    }

    private static void WornShapeFollowsTheVariant(ICoreAPI api)
    {
        var oak = Worn(api, Variant(("wood", "oak")));
        Assert(Names(oak).SequenceEqual(["body", "lid", "overlay0_strap"]), "The variant's model and overlay must be worn, "
            + "without the ignored parts; got " + string.Join(",", Names(oak)));
        Assert(oak.Textures["wood"].Path == "block/oak" && oak.Textures["overlay0_wood"].Path == "block/oak"
            && oak.Textures["metal"].Path == "own/metal", "The variant's textures must replace the shape's.");
        Assert(Names(Worn(api, Variant(("wood", "ash")))).SequenceEqual(["ash"]), "Another variant has another model.");
        Assert(Names(Worn(api, Variant(("wood", "gone")))).SequenceEqual(["default"]),
            "A variant without a model file must fall back to the item's.");
        Assert(Names(Worn(api, Variant())).SequenceEqual(["default"]), "A stack without variants is worn as its item.");
        Assert(Names(Worn(api, Variant(("part", "lid")))).SequenceEqual(["body", "lid"]),
            "Selected elements must hide the rest.");
    }

    private static void AttachedShapeWins(ICoreAPI api)
    {
        var stack = Variant(("wood", "oak"));
        stack.Item.Attributes = JsonObject.FromJson("""{ "immersiveBackpackAttachment": { "attachedShape": { "base": "test:rolled" } } }""");
        var rolled = Worn(api, stack);
        Assert(Names(rolled).SequenceEqual(["rolled"]) && rolled.Textures["wood"].Path == "block/oak",
            "A declared attached shape must win, in the variant's textures.");
    }

    private static void PosesMatchTheTesselator(ICoreAPI api)
    {
        var look = new CompositeShape { Base = "test:sash", Scale = 0.5f, rotateX = 30, rotateY = 40, rotateZ = 50, offsetX = 0.1f, offsetY = 0.2f, offsetZ = 0.3f };
        var element = Worn(api, Variant(look, ("wood", "posed"))).Elements.Single();
        element.WalkRecursive(e => Assert(e.StepParentName == null, "A body-worn model must stay on the bag."));
        var matrix = Mat4f.Create();
        for (var e = element; e != null; e = e.Children?.FirstOrDefault()) matrix = Mat4f.Mul(Mat4f.Create(), matrix, Local(e));
        float[] actual = Point(matrix, [0.25f, 0.5f, 0.75f]);

        // The engine scales around the floor's centre, then turns around the block's, then moves.
        float[] p = [0.5f + (0.25f - 0.5f) * 0.5f, 0.25f, 0.5f + (0.75f - 0.5f) * 0.5f];
        var turn = Mat4f.Create();
        Mat4f.RotateXYZ(turn, 30 * D2R, 40 * D2R, 50 * D2R);
        p = Point(turn, [p[0] - 0.5f, p[1] - 0.5f, p[2] - 0.5f]);
        float[] expected = [p[0] + 0.6f, p[1] + 0.7f, p[2] + 0.8f];
        Assert(actual.Zip(expected).All(v => MathF.Abs(v.First - v.Second) < 1e-4f),
            $"A posed variant must sit where the placed one does: {string.Join(" ", expected)} / {string.Join(" ", actual)}");
    }

    private static void BagBodyFollowsTheVariant()
    {
        var oak = Variant(("wood", "oak"));
        var worn = new Shape { Textures = new() { ["wood"] = "own/wood", ["metal"] = "own/metal" } };
        ItemImmersiveBag.ApplyOwnTextures(oak, worn);
        Assert(worn.Textures["wood"].Path == "block/oak" && worn.Textures["metal"].Path == "own/metal",
            "A worn bag must show its own variant's textures.");

        var bag = new Item { ItemId = 22, Code = new AssetLocation("test:bag") };
        bag.CollectibleBehaviors = [new MeshBehavior(bag)];
        Assert(ItemImmersiveBag.LookKey(With(new ItemStack(bag), [("wood", "oak")]))
            != ItemImmersiveBag.LookKey(With(new ItemStack(bag), [("wood", "ash")])),
            "Two variants of a bag must not share a cached mesh.");
        Assert(ItemImmersiveBag.LookKey(new ItemStack(new Item { ItemId = 23, Code = new AssetLocation("test:plain") })) == "",
            "A bag without variants has no look of its own.");
    }

    private sealed class MeshBehavior(CollectibleObject item) : CollectibleBehavior(item), IContainedMeshSource
    {
        public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos) => null;
        public string GetMeshCacheKey(ItemSlot slot) => slot.Itemstack.Attributes.GetTreeAttribute("types")?.GetString("wood");
    }

    private const float D2R = MathF.PI / 180;

    private static float[] Local(ShapeElement e)
    {
        float[] origin = [.. e.RotationOrigin.Select(v => (float)v / 16)];
        return new Matrixf().Identity().Translate(origin[0], origin[1], origin[2])
            .RotateX((float)e.RotationX * D2R).RotateY((float)e.RotationY * D2R).RotateZ((float)e.RotationZ * D2R)
            .Scale((float)e.ScaleX, (float)e.ScaleY, (float)e.ScaleZ)
            .Translate((float)e.From[0] / 16 - origin[0], (float)e.From[1] / 16 - origin[1], (float)e.From[2] / 16 - origin[2]).Values;
    }

    private static float[] Point(float[] m, float[] p) => [
        m[0] * p[0] + m[4] * p[1] + m[8] * p[2] + m[12],
        m[1] * p[0] + m[5] * p[1] + m[9] * p[2] + m[13],
        m[2] * p[0] + m[6] * p[1] + m[10] * p[2] + m[14]];

    private static Shape Worn(ICoreAPI api, ItemStack stack) => new ItemAttachment(stack).GetShape(api);

    private static List<string> Names(Shape shape)
    {
        var names = new List<string>();
        foreach (var root in shape.Elements) root.WalkRecursive(e => names.Add(e.Name));
        return names;
    }

    private static readonly Item quiver = new()
    {
        ItemId = 20, Code = new AssetLocation("test:quiver"),
        Attributes = JsonObject.FromJson("""
            { "immersiveBackpackAttachment": { "category": "pouch" },
              "ARL_attributes": { "immersiveBackpackAttachment": {
                "size-large": { "category": "sack", "origin": [0.5, 0.25, 0.5], "placed": { "scale": 0.5 } },
                "size-huge::wood-*": { "category": "pack-{wood}" } } } }
            """)
    };

    private static ItemStack Quiver(params (string, string)[] variants) => With(new ItemStack(quiver), variants);

    private static ItemStack Variant(params (string, string)[] variants) => Variant(null, variants);

    private static ItemStack Variant(CompositeShape posed, params (string, string)[] variants)
    {
        var item = new Item
        {
            ItemId = 21, Code = new AssetLocation("test:box"), Shape = new CompositeShape { Base = "test:default" },
            Textures = new Dictionary<string, CompositeTexture>()
        };
        item.CollectibleBehaviors =
        [
            new VariantBehavior(item)
            {
                shapeByType = new()
                {
                    ["wood-posed"] = posed,
                    ["wood-oak"] = new() { Base = "test:{wood}", Overlays = [new() { Base = "test:strap" }, new() { Base = "test:gone" }] },
                    ["wood-*"] = new() { Base = "test:{wood}" },
                    ["part-*"] = new() { Base = "test:oak" }
                },
                texturesByType = new() { ["wood-*"] = new() { ["wood"] = new(new AssetLocation("test:block/{wood}")) } },
                ShapeIgnoreElementsByType = new() { ["wood-*"] = ["latch"] },
                ShapeSelectiveElementsCombineByType = new() { ["part-*"] = ["body/{part}"] }
            }
        ];
        return With(new ItemStack(item), variants);
    }

    private static ItemStack With(ItemStack stack, (string code, string state)[] variants)
    {
        if (variants.Length == 0) return stack;
        var types = new TreeAttribute();
        foreach (var (code, state) in variants) types.SetString(code, state);
        stack.Attributes["types"] = types;
        return stack;
    }

    private static ShapeElement Element(string name, params ShapeElement[] children) => new()
    {
        Name = name, From = [0, 0, 0], To = [0, 0, 0], RotationOrigin = [0, 0, 0], FacesResolved = new ShapeElementFace[6],
        Children = children.Length == 0 ? null : children
    };

    private static ICoreClientAPI Api()
    {
        Shape Load(string path) => path switch
        {
            "test:shapes/default.json" => Of(Element("default")),
            "test:shapes/oak.json" => Of(Element("body", Element("lid")), Element("latch")),
            "test:shapes/ash.json" => Of(Element("ash")),
            "test:shapes/sash.json" => Of(Worn("sash")),
            "test:shapes/strap.json" => Of(Element("strap")),
            "test:shapes/rolled.json" => Of(Element("rolled")),
            _ => null
        };
        static ShapeElement Worn(string name)
        {
            var element = Element(name);
            element.StepParentName = "UpperTorso";
            return element;
        }
        static Shape Of(params ShapeElement[] elements) => new()
        {
            Elements = elements, Textures = new() { ["wood"] = "own/wood", ["metal"] = "own/metal" }
        };
        var assets = InterfaceProxy<IAssetManager>.Create((method, args) => method.Name == "TryGet" && Load(args![0]!.ToString()) is { } shape
            ? InterfaceProxy<IAsset>.Create((m, _) => m.Name == "ToObject" ? shape : InterfaceProxy<IAsset>.Default(m.ReturnType))
            : InterfaceProxy<IAssetManager>.Default(method.ReturnType));
        return InterfaceProxy<ICoreClientAPI>.Create((method, _) => method.Name switch
        {
            "get_Assets" => assets,
            "get_Side" => EnumAppSide.Client,
            _ => InterfaceProxy<ICoreClientAPI>.Default(method.ReturnType)
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
