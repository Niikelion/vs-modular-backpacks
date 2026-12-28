#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ImmersiveBackpacks.blocks;
using ImmersiveBackpacks.inventory;
using ImmersiveBackpacks.points;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

/// <summary>What the attachment API promises other mods: bad config, bad meshes and throwing addons stay contained.</summary>
internal static class ApiRobustnessTests
{
    public static void Run()
    {
        LoaderSkipsBadPointsAndSaysWhy();
        LoaderFollowsTheShapeItIsGiven();
        RegistryPairsLifecycleCalls();
        RoutingTreatsVirtualPointsAsOneWithTheirMembers();
        BrokenAttachmentsDoNotStopTheirSiblings();
        BrokenBuilderFallsBackToAPlainItem();
        MeshesAreCheckedBeforeTheEngineSeesThem();
        SpoilageDoesNotCountAsACargoChange();
        StackTexturesFollowTheStack();
        SwappedCargoLeavesNothingBehind();
        OldArrayTransformsStillWork();
        BadPointTransformKeepsThePoint();
        BrokenAddonDoesNotStopAiming();
        BagAddonKeepsWhatItWrites();
        Console.WriteLine("Attachment API robustness checks passed.");
    }

    private static void LoaderSkipsBadPointsAndSaysWhy()
    {
        var (api, warnings) = LoggingApi();
        var item = ItemWith("""
            [ { "code": "a", "hitbox": [0,0,0,1,1,1] },
              { "code": "a", "hitbox": [0,0,0,1,1,1] },
              { "hitbox": [0,0,0,1,1,1] },
              { "code": "nowhere" },
              { "code": "b", "hitbox": [0,0,0,1,1,1] },
              { "code": "span", "virtual": true, "slots": ["a","b"], "hitbox": [0,0,0,1,1,1] },
              { "code": "bad-span", "virtual": true, "slots": ["a","nowhere"], "hitbox": [0,0,0,1,1,1] },
              { "code": "nested-span", "virtual": true, "slots": ["span"], "hitbox": [0,0,0,1,1,1] } ]
            """);
        var points = item.Attributes["points"];

        var slots = SlotDataLoader.Load(api, item, points);
        Assert(slots.Select(s => s.Code).SequenceEqual(["a", "b", "span"]), "Only valid points may be loaded.");
        Assert(warnings.Count == 5, $"Each skipped point must be reported, got: {string.Join(" | ", warnings)}");

        var moved = SlotDataLoader.Load(api, item, points, additionalTransform: new() { Scale = 2f });
        Assert(moved[0].Transform.Scale == 2f, "The additional transform must apply.");
        Assert(SlotDataLoader.Load(api, item, item.Attributes["points"])[0].Transform.Scale == 1f,
            "An additional transform must not leak into the cached points.");
        slots[0] = default;
        Assert(SlotDataLoader.Load(api, item, points)[0].Code == "a", "Callers must not be able to edit the cache.");
        Assert(warnings.Count == 5, "A repeated load must not repeat its warnings.");
        Assert(SlotDataLoader.Load(api, item, null).Length == 0, "Missing config means no points.");
    }

    private static void LoaderFollowsTheShapeItIsGiven()
    {
        var item = ItemWith("""[ { "code": "a" } ]""");
        foreach (float size in new[] { 1f, 2f })
        {
            var shape = new Shape
            {
                Elements = [new ShapeElement { Name = "root", From = [0, 0, 0], To = [0, 0, 0], ScaleX = size, ScaleY = size, ScaleZ = size,
                    Children = [new ShapeElement { Name = "slot_a", From = [4, 4, 4], To = [6, 6, 6], RotationOrigin = [4, 4, 4] }] }]
            };
            var slot = SlotDataLoader.Load(null, item, item.Attributes["points"], shape, "worn").Single();
            Assert(Math.Abs(slot.Origin.X - size * 0.25f) < 1e-4f, "A rescaled worn shape must move its points.");
        }
    }

    private static void RegistryPairsLifecycleCalls()
    {
        var log = new List<string>();
        var (api, warnings) = LoggingApi();
        var registry = new AttachmentRegistry(new Host());
        IAttachmentPoint[] points = [new LoggingPoint("p", log)];
        var item = ItemWith("[]");
        var first = new ItemStack(item);
        int built = 0;
        IAttachment Build(int _) => new LoggingNode(first, ++built, log);

        registry.Sync(api, points, [first], Build);
        registry.Sync(api, points, [first], Build);
        registry.Sync(api, points, [first.Clone()], Build);
        Assert(built == 1 && log.SequenceEqual(["node1+", "p+"]), "An unchanged occupant must be attached exactly once.");

        var changed = first.Clone();
        changed.Attributes.SetString("material", "gold");
        registry.Sync(api, points, [changed], Build);
        Assert(log.SequenceEqual(["node1+", "p+", "p-", "node1-", "node2+", "p+"]),
            "A changed occupant must detach the attached instance before the new one attaches.");
        Assert(registry.Get("p") is LoggingNode { Number: 2 }, "The live node must be retrievable.");

        registry.Clear(api);
        registry.Clear(api);
        Assert(log.TakeLast(2).SequenceEqual(["p-", "node2-"]) && log.Count == 8, "Clearing must detach once.");

        registry.Sync(api, points, [first], _ => new LoggingNode(first, 3, log, fail: true));
        Assert(registry.Get("p") != null && warnings.Count == 1, "A throwing hook must be reported, not propagated.");
    }

    private static void RoutingTreatsVirtualPointsAsOneWithTheirMembers()
    {
        var small = new ItemStack(Categorised("small"));
        var wide = new ItemStack(Categorised("wide"));
        IAttachmentPoint[] points =
        [
            new CategoryAttachmentPoint("span", ["wide"], new Cuboidf(), isVirtual: true, memberCodes: ["l", "r"]),
            new CategoryAttachmentPoint("l", ["small"], new Cuboidf()),
            new CategoryAttachmentPoint("r", ["small"], new Cuboidf())
        ];
        int Target(ItemStack?[] occupants, int at, ItemStack held)
            => AttachmentPointRouting.AttachTargetAt(points, occupants, at, new ItemAttachment(held));

        Assert(AttachmentPointRouting.PointForSelectionBox(points, 2, 1) == 2, "Virtual points must not take a selection box.");
        Assert(Target([null, null, null], 2, small) == 2 && Target([null, null, null], 2, wide) == 0,
            "The real point comes first, then its virtual point.");
        Assert(Target([null, small, null], 2, wide) == -1, "An occupied member must block the virtual point.");
        Assert(Target([wide, null, null], 1, small) == -1, "An occupied virtual point must block its members.");
        Assert(AttachmentPointRouting.OccupiedPointAt(points, [wide, null, null], 2) == 0, "Any member must reach the virtual occupant.");
        Assert(AttachmentPointRouting.AvailablePointsAt(points, [null, small, null], 2).Select(p => p.Code).SequenceEqual(["r"]),
            "A blocked virtual point must not be offered.");
    }

    private static void BrokenAttachmentsDoNotStopTheirSiblings()
    {
        var (api, warnings) = LoggingApi();
        var stack = new ItemStack(ItemWith("[]"));
        IAttachmentPoint[] points = [new CategoryAttachmentPoint("bad", [], new Cuboidf()), new CategoryAttachmentPoint("good", [], new Cuboidf())];
        var shape = new Shape { Elements = [new ShapeElement { Name = "bag" }] };

        AttachmentComposer.ComposeChildrenInto(api, shape, new FakeNode(stack, points,
            code => new FakeNode(stack, [], _ => null, broken: code == "bad")));
        Assert(shape.Elements.Length == 2, "The working attachment must still be drawn.");
        Assert(warnings.Count == 1 && warnings[0].Contains("bad"), "The broken attachment must be named in the log.");
    }

    private static void BrokenBuilderFallsBackToAPlainItem()
    {
        var (api, warnings) = LoggingApi();
        var world = InterfaceProxy<IWorldAccessor>.Create((method, _) =>
            method.Name == "get_Api" ? api : InterfaceProxy<IWorldAccessor>.Default(method.ReturnType));
        var node = AttachmentFactory.For(new ItemStack(new BrokenBuilderItem { ItemId = 9, Code = new("test:broken") }), world);
        Assert(node is ItemAttachment && warnings.Count == 1, "A throwing builder must degrade to a plain item.");
    }

    private static void MeshesAreCheckedBeforeTheEngineSeesThem()
    {
        MeshData Quads() => new(8, 12)
        {
            VerticesCount = 8, IndicesCount = 12, Indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7],
            TextureIds = [10, 20], TextureIndices = [1], TextureIndicesCount = 1
        };
        var repaired = AttachmentMeshNormalizer.CloneForComposition(Quads());
        Assert(repaired.TextureIndices.Take(2).SequenceEqual(new byte[] { 1, 0 }) && repaired.TextureIndicesCount == 2,
            "Faces without an atlas index must fall back to the first atlas.");
        Assert(repaired.SplitByTextureId().Sum(m => m.VerticesCount) == 8, "The engine must be able to split the repaired mesh.");

        var wrong = Quads();
        wrong.TextureIndices = [7, 1];
        wrong.TextureIndicesCount = 2;
        Assert(AttachmentMeshNormalizer.CloneForComposition(wrong).TextureIndices[0] == 0, "Unknown atlas indices must be replaced.");

        var truncated = Quads();
        truncated.Uv = new float[4];
        try { AttachmentMeshNormalizer.CloneForComposition(truncated); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("A mesh with missing vertex data must be refused.");
    }

    private static void SpoilageDoesNotCountAsACargoChange()
    {
        var item = ItemWith("[]");
        TreeAttribute Cargo(Action<ItemStack> edit)
        {
            var stack = new ItemStack(item);
            edit(stack);
            return new TreeAttribute { ["slot-0"] = new ItemstackAttribute(stack) };
        }
        int plain = BackpackSlotLayout.CargoHash(Cargo(_ => { }));
        Assert(plain == BackpackSlotLayout.CargoHash(Cargo(s => s.Attributes["transitionstate"] = new TreeAttribute { ["hours"] = new FloatAttribute(3) })),
            "Spoilage must not look like a cargo change.");
        TreeAttribute Crock(float hours, string meal) => Cargo(s =>
        {
            var food = new ItemStack(item);
            food.Attributes.SetString("meal", meal);
            food.Attributes["transitionstate"] = new TreeAttribute { ["hours"] = new FloatAttribute(hours) };
            s.Attributes["contents"] = new TreeAttribute { ["0"] = new ItemstackAttribute(food) };
        });
        Assert(BackpackSlotLayout.CargoHash(Crock(1, "stew")) == BackpackSlotLayout.CargoHash(Crock(9, "stew")),
            "Spoilage inside a carried container must not look like a cargo change.");
        Assert(BackpackSlotLayout.CargoHash(Crock(1, "stew")) != BackpackSlotLayout.CargoHash(Crock(1, "soup")),
            "Different container contents must be a cargo change.");
        Assert(plain != BackpackSlotLayout.CargoHash(Cargo(s => s.Attributes.SetString("metal", "iron"))),
            "A different item look must be a cargo change.");
    }

    // Combat Overhaul replaces the shield class, so the materials have to come from the item's own JSON.
    private static void StackTexturesFollowTheStack()
    {
        var shield = new Item
        {
            ItemId = 7, Code = new AssetLocation("game:shield-woodmetal"),
            Attributes = JsonObject.FromJson("""
                { "variantGroups": { "metal": ["iron"], "wood": ["oak"], "deco": ["none"] },
                  "textures": { "{metal}-generic-none": { "rim": "sheet/{metal}1" },
                                "{metal}-{wood}-none": { "front": "debarked/{wood}", "rim": "sheet/{metal}1" } } }
                """)
        };
        IReadOnlyDictionary<string, AssetLocation> Look(params (string key, string value)[] attributes)
        {
            var stack = new ItemStack(shield);
            foreach (var (key, value) in attributes) stack.Attributes.SetString(key, value);
            return AttachmentStackTextures.For(stack);
        }
        var oak = Look(("metal", "iron"), ("wood", "oak"), ("deco", "none"));
        Assert(oak["front"].Path == "debarked/oak" && oak["rim"].Path == "sheet/iron1", "A shield must show its own materials.");
        Assert(Look(("metal", "iron"), ("deco", "none")) is { Count: 1 } plain && plain["rim"].Path == "sheet/iron1",
            "A shield without a wood is the generic one.");
        Assert(Look(("metal", "iron"), ("deco", "odd")).Count == 0 && AttachmentStackTextures.For(new ItemStack(ItemWith("[]"))).Count == 0,
            "Unknown looks and plain items keep their default textures.");
    }

    // Moving viewers across needs a real IPlayer, so that half is covered in game (attachment.test.ts).
    private static void SwappedCargoLeavesNothingBehind()
    {
        var api = InterfaceProxy<ICoreAPI>.Create((method, _) => method.Name == "get_Side"
            ? EnumAppSide.Server
            : InterfaceProxy<ICoreAPI>.Default(method.ReturnType));
        var backpack = new BlockEntityImmersiveBackpack { Api = api };
        var old = backpack.Inventory;
        var cargo = new ItemStack(ItemWith("[]"));
        old[0].Itemstack = cargo;
        var next = new InventoryGeneric(2, null, null);
        next[1].Itemstack = cargo;

        typeof(BlockEntityImmersiveBackpack).GetMethod("SwapCargo", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(backpack, [next]);
        Assert(old[0].Empty && backpack.Inventory[1].Itemstack == cargo,
            "The old inventory must not keep a second reference to the cargo.");
    }

    private static void OldArrayTransformsStillWork()
    {
        var old = AttachmentTransform.FromModelTransform(JsonObject.FromJson(
            """{ "scale": 0.5, "offset": [1, 2, 3], "rotation": [0, 90, 0] }"""));
        Assert(old is { Scale: 0.5f, Offset: [1f, 2f, 3f], Rotation: [0f, 90f, 0f] }, "The 1.7 array form must be read.");
        var partial = AttachmentTransform.FromModelTransform(JsonObject.FromJson("""{ "rotation": [0, 90, 0] }"""));
        Assert(partial is { Scale: 1f, Offset: [0f, 0f, 0f], Rotation: [0f, 90f, 0f] }, "A partial array form must get defaults.");
    }

    private static void BadPointTransformKeepsThePoint()
    {
        var (api, warnings) = LoggingApi();
        var item = ItemWith("""[ { "code": "a", "hitbox": [0,0,0,1,1,1], "placed": { "rotation": "sideways" } } ]""");
        Assert(SlotDataLoader.Load(api, item, item.Attributes["points"]).Single().Transform.Scale == 1f && warnings.Count == 1,
            "A point must survive an unreadable transform, or the addon saved there is lost.");
        Assert(new ToolStorageAttachmentPoint(new("a", new(), new(), new(), default, false, [], [],
            JsonObject.FromJson("""{ "interactionColor": "#fff" }"""))).GetInteractionColor(default) != null,
            "A bad colour must give the default one.");
    }

    private static (BlockEntityImmersiveBackpack bag, TestContext context) PlacedBagWith(Item addon)
    {
        var context = TestContext.Create();
        var bag = context.NewBlockEntity();
        bag.InitForTest(context, new ItemStack(addon));
        return (bag, context);
    }

    private static void BrokenAddonDoesNotStopAiming()
    {
        var brokenPoints = new NodeBagItem((stack, _) => new FakeNode(stack, null!, _ => null));
        Assert(PlacedBagWith(brokenPoints).bag.InteractionTargets().Count == 0, "An addon with broken points has no targets.");

        var brokenInteraction = new NodeBagItem((stack, _) => new FakeNode(stack, [new BrokenPoint()], _ => null));
        var (bag, _) = PlacedBagWith(brokenInteraction);
        var target = bag.InteractionTargets().Single();
        var context = bag.InteractionContext(target, new DummySlot());
        Assert(!bag.IsActive(target, context) && bag.InteractionColor(target, context) == null
            && bag.InteractionHelpCode(target, context) == null, "A throwing interaction must count as inactive.");
        Assert(bag.HasInteractiveAttachmentContentAt(0), "Its box must still claim the click.");
    }

    private static void BagAddonKeepsWhatItWrites()
    {
        StatefulNode? live = null;
        var (bag, _) = PlacedBagWith(new NodeBagItem((stack, _) => live = new StatefulNode(stack)));
        live = null;
        typeof(BlockEntityImmersiveBackpack).GetMethod("SyncLiveNodes", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(bag, []);
        live!.Write(5);

        var saved = new TreeAttribute();
        bag.ToTreeAttributes(saved);
        var stack = BackpackSaveData.GetAddons(saved)!.GetItemstack("left");
        Assert(stack.Attributes.GetInt("charge") == 5, "State written by a bag addon must be saved.");
        Assert(!stack.Attributes.HasAttribute(BackpackSaveData.BackpackKey), "The cargo must stay with the bag, or it is saved twice.");
    }

    private static void InitForTest(this BlockEntityImmersiveBackpack bag, TestContext context, ItemStack addon)
    {
        bag.Api = context.Api;
        bag.InitFromItemStack(new ItemStack(context.Bag), initializeInventory: false);
        bag.AttachedItems[0] = addon;
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(BlockEntityImmersiveBackpack);
        var layout = type.GetMethod("Layout", hidden)!.Invoke(bag, []);
        type.GetField("cargoInv", hidden)!.SetValue(bag, type.GetMethod("NewCargoInv", hidden)!.Invoke(bag, [layout, false]));
    }

    private static (ICoreAPI api, List<string> warnings) LoggingApi()
    {
        var warnings = new List<string>();
        var logger = InterfaceProxy<ILogger>.Create((method, args) =>
        {
            if (method.Name == "Warning") warnings.Add(string.Format((string)args![0]!, args.ElementAtOrDefault(1) as object[] ?? []));
            return InterfaceProxy<ILogger>.Default(method.ReturnType);
        });
        IWorldAccessor world = InterfaceProxy<IWorldAccessor>.Create((method, _) => InterfaceProxy<IWorldAccessor>.Default(method.ReturnType));
        return (InterfaceProxy<ICoreAPI>.Create((method, _) => method.Name switch
        {
            "get_Logger" => logger,
            "get_World" => world,
            _ => InterfaceProxy<ICoreAPI>.Default(method.ReturnType)
        }), warnings);
    }

    private static Item ItemWith(string points) => new()
    {
        ItemId = 5, Code = new AssetLocation("test:item"), Attributes = JsonObject.FromJson($$"""{ "points": {{points}} }""")
    };

    private static Item Categorised(string category) => new()
    {
        ItemId = 6, Code = new AssetLocation("test", category),
        Attributes = JsonObject.FromJson($$"""{ "immersiveBackpackAttachment": { "category": "{{category}}" } }""")
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Host : IAttachmentHost
    {
        public void OnAttachmentInvalidated(IAttachment source) { }
    }

    private sealed class LoggingPoint(string code, List<string> log) : AttachmentPointBase(code, new Cuboidf())
    {
        public override bool Accepts(IAttachment attachment) => true;
        public override void OnAttached(IAttachment child, IAttachmentHost host) => log.Add(Code + "+");
        public override void OnDetached() => log.Add(Code + "-");
    }

    private sealed class LoggingNode(ItemStack stack, int number, List<string> log, bool fail = false) : AttachmentBase(stack)
    {
        public int Number => number;
        public override IReadOnlyList<IAttachmentPoint> Points => [];
        public override IAttachment? GetAttached(string pointCode) => null;
        public override void OnAttached(IAttachmentHost host)
        {
            if (fail) throw new InvalidOperationException("broken addon {0}");
            log.Add($"node{number}+");
        }
        public override void OnDetached() => log.Add($"node{number}-");
    }

    private sealed class FakeNode(ItemStack stack, IReadOnlyList<IAttachmentPoint> points,
        System.Func<string, IAttachment?> children, bool broken = false) : IAttachment
    {
        public ItemStack Stack => stack;
        public ulong RenderKey => 0;
        public IReadOnlyList<IAttachmentPoint> Points => points;
        public IAttachment? GetAttached(string pointCode) => children(pointCode);
        public void OnAttached(IAttachmentHost host) { }
        public void OnDetached() { }
        public Shape GetShape(ICoreAPI api) => broken
            ? throw new InvalidOperationException("no shape")
            : new() { Elements = [new ShapeElement { Name = "addon", From = [0, 0, 0], To = [1, 1, 1] }] };
    }

    private sealed class StatefulNode(ItemStack stack) : AttachmentBase(stack)
    {
        public override IReadOnlyList<IAttachmentPoint> Points => [];
        public override IAttachment? GetAttached(string pointCode) => null;
        public void Write(int charge)
        {
            Stack.Attributes.SetInt("charge", charge);
            Invalidate();
        }
    }

    private sealed class BrokenPoint() : AttachmentPointBase("bad", new Cuboidf()), IAttachmentPointInteraction
    {
        public override bool Accepts(IAttachment attachment) => throw new InvalidOperationException();
        public bool IsInteractionActive(in AttachmentPointInteractionContext context) => throw new InvalidOperationException();
        public Vec4f GetInteractionColor(in AttachmentPointInteractionContext context) => throw new InvalidOperationException();
        public string GetInteractionHelpCode(in AttachmentPointInteractionContext context) => throw new InvalidOperationException();
        public AttachmentPointInteractionResult OnInteract(in AttachmentPointInteractionContext context) => throw new InvalidOperationException();
    }

    private sealed class NodeBagItem(System.Func<ItemStack, IWorldAccessor, IAttachment> build)
        : TestHeldBagItem(203, "node-bag"), IAttachmentBuilder
    {
        public IAttachment Build(ItemStack stack, IWorldAccessor world) => build(stack, world);
    }

    private sealed class BrokenBuilderItem : Item, IAttachmentBuilder
    {
        public IAttachment Build(ItemStack stack, IWorldAccessor world) => throw new InvalidOperationException("no node");
    }
}
