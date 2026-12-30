#nullable enable
using System;
using System.Reflection;
using ImmersiveBackpacks.behaviours;
using ImmersiveBackpacks.inventory;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>Pack crates: one kind of item per crate, worn, placed or on their own.</summary>
internal static class SingleItemBagTests
{
    private static readonly Item stone = Plain(501, "stone"), ore = Plain(502, "ore");

    public static void Run()
    {
        TestTagRegistry.Install();
        PlacedCratesKeepToThemselves();
        WornCratesKeepToThemselves();
        CrateOnItsOwn();
        BundlesMixWithinOneKind();
        OldBundlesGrow();
        CargoBehindAGrownAddonStaysPut();
        Console.WriteLine("Single-item crate checks passed.");
    }

    // Slots: 0 the bag's own, 1-2 the first crate, 3-4 the second.
    private static BackpackSlotLayout.SlotSpec[] TwoCrates()
        => BackpackSlotLayout.Build(null, 1, [new ItemStack(Crate()), null!, new ItemStack(Crate())]);

    private static void PlacedCratesKeepToThemselves()
    {
        var specs = TwoCrates();
        CheckTwoCrates(new InventoryGeneric(specs.Length, "crates-1", null,
            (id, inv) => BackpackSlotLayout.CreateDialogSlot(inv, specs[id])));
    }

    private static void WornCratesKeepToThemselves()
    {
        var specs = TwoCrates();
        CheckTwoCrates(new InventoryGeneric(specs.Length, "crates-1", null,
            (id, inv) => BackpackSlotLayout.CreateBagSlot(inv, 0, id, specs[id])));
    }

    private static void CheckTwoCrates(InventoryBase inv)
    {
        inv[0].Itemstack = new ItemStack(ore);
        Assert(Fits(inv[1], stone) && Fits(inv[1], ore), "An empty crate takes anything.");
        inv[2].Itemstack = new ItemStack(stone);
        Assert(Fits(inv[1], stone) && !Fits(inv[1], ore), "A crate takes only what it already holds.");
        Assert(inv[2].CanHold(new DummySlot(new ItemStack(ore))), "Its only stack can be swapped for something else.");
        Assert(Fits(inv[3], ore) && inv[0].CanHold(new DummySlot(new ItemStack(stone))), "A crate must not limit other slots.");
        inv[2].Itemstack = null;
        Assert(Fits(inv[1], ore), "An emptied crate takes anything again.");
    }

    private static void CrateOnItsOwn()
    {
        var stack = new ItemStack(Crate());
        var bag = stack.Collectible.GetCollectibleInterface<IHeldBag>();
        // The same inventory with two of these bags in it, as on a player.
        var inv = new InventoryGeneric(4, "bags-1", null,
            (id, self) => bag.GetOrCreateSlots(stack.Clone(), self, id / 2, null)[id % 2]);
        inv[0].Itemstack = new ItemStack(stone);
        Assert(inv[0].HexBackgroundColor == "#a67c52", "A crate keeps its slot colour.");
        Assert(Fits(inv[1], stone) && !Fits(inv[1], ore) && Fits(inv[2], ore), "Each worn crate has its own kind of item.");

        var world = InterfaceProxy<IWorldAccessor>.Create((method, _) => method.Name == "GetItem"
            ? stone
            : InterfaceProxy<IWorldAccessor>.Default(method.ReturnType));
        bag.GetOrCreateSlots(stack, inv, 0, world);
        bag.Store(stack, (ItemSlotBagContent)inv[0]);
        var reloaded = bag.GetOrCreateSlots(stack, inv, 0, world);
        Assert(reloaded.Count == 2 && reloaded[0].Itemstack?.Collectible == stone, "A crate must keep its cargo.");
    }

    private static void BundlesMixWithinOneKind()
    {
        Item red = Tagged(511, "cloth-red", "cloth"), blue = Tagged(512, "cloth-blue", "cloth"), bone = Tagged(513, "bone", "bones");
        var specs = BackpackSlotLayout.Build(null, 1, [new ItemStack(Bundle())]);
        foreach (var inv in new[]
        {
            new InventoryGeneric(specs.Length, "bundle-1", null, (id, self) => BackpackSlotLayout.CreateDialogSlot(self, specs[id])),
            new InventoryGeneric(specs.Length, "bundle-1", null, (id, self) => BackpackSlotLayout.CreateBagSlot(self, 0, id, specs[id]))
        })
        {
            Assert(Fits(inv[1], red) && Fits(inv[1], bone) && !Fits(inv[1], stone), "An empty bundle takes its kinds only.");
            inv[2].Itemstack = new ItemStack(red);
            Assert(Fits(inv[1], blue) && !Fits(inv[1], bone), "A bundle mixes within one kind only.");
            Assert(inv[2].CanHold(new DummySlot(new ItemStack(bone))), "Its only stack can be swapped for another kind.");
        }
    }

    private static void OldBundlesGrow()
    {
        var stack = new ItemStack(Bundle());
        BackpackSaveData.SetHeldSlots(stack.Attributes, Saved("slot-", 2, (1, stone)));
        var bag = stack.Collectible.GetCollectibleInterface<IHeldBag>();
        var slots = bag.GetOrCreateSlots(stack, new InventoryGeneric(4, "old-1", null), 0, WorldOf(stone));
        Assert(slots.Count == 4 && slots.TrueForAll(s => s != null), "An old bundle must grow to the new size.");
        Assert(slots[0].Empty && slots[1].Itemstack?.Collectible == stone, "Its cargo must stay in place.");
    }

    // One slot of the bag's own, a bundle grown from two slots to four, then a crate of two.
    private static void CargoBehindAGrownAddonStaysPut()
    {
        ItemStack?[] addons = [new(Bundle()), null, new(Crate())];
        (int, Item)[] old = [(0, ore), (2, stone), (3, ore), (4, stone)];
        var held = new TreeAttribute();
        BackpackSaveData.SetHeldSlots(held, Saved("slot-", 5, old));
        var placed = new TreeAttribute();
        placed["inventory"] = Inventory(5, Saved("", 5, old));

        for (int pass = 0; pass < 2; pass++) // the second one must change nothing
        {
            CargoMigration.Held(held, 1, addons);
            CargoMigration.Placed(placed, 1, addons);
            var inventory = placed.GetTreeAttribute("inventory");
            Assert(BackpackSaveData.GetHeldSlots(held)!.Count == 7 && inventory.GetInt("qslots") == 7, "The saved size must grow.");
            CheckMoved(BackpackSaveData.GetHeldSlots(held)!, "slot-");
            CheckMoved(inventory.GetTreeAttribute("slots"), "");
        }

        var unknown = new TreeAttribute();
        BackpackSaveData.SetHeldSlots(unknown, Saved("slot-", 3, (2, stone)));
        CargoMigration.Held(unknown, 1, addons);
        Assert(BackpackSaveData.GetHeldSlots(unknown)!.Count == 3, "A save of another size must be left alone.");
    }

    private static void CheckMoved(ITreeAttribute slots, string prefix)
    {
        for (int i = 0; i < 7; i++)
        {
            int expected = i switch { 0 or 5 => ore.Id, 2 or 6 => stone.Id, _ => 0 };
            Assert((slots.GetItemstack(prefix + i)?.Id ?? 0) == expected, $"Cargo ended up in the wrong slot ({prefix}{i}).");
        }
    }

    private static TreeAttribute Saved(string prefix, int count, params (int slot, Item item)[] cargo)
    {
        var slots = new TreeAttribute();
        for (int i = 0; i < count; i++) slots[prefix + i] = new ItemstackAttribute(null);
        foreach (var (slot, item) in cargo) slots[prefix + slot] = new ItemstackAttribute(new ItemStack(item));
        return slots;
    }

    private static TreeAttribute Inventory(int size, TreeAttribute slots)
    {
        var tree = new TreeAttribute();
        tree.SetInt("qslots", size);
        tree["slots"] = slots;
        return tree;
    }

    private static IWorldAccessor WorldOf(Item item) => InterfaceProxy<IWorldAccessor>.Create((method, _)
        => method.Name == "GetItem" ? item : InterfaceProxy<IWorldAccessor>.Default(method.ReturnType));

    private static Item Tagged(int id, string code, string tag)
    {
        var item = Plain(id, code);
        item.Tags = SingleItemBagBehavior.ReadTag(tag);
        return item;
    }

    private static Item Bundle()
    {
        var item = Plain(510, "bundle");
        item.Attributes = new JsonObject(JObject.Parse(
            """{ "backpack": { "quantitySlots": 4, "previousQuantitySlots": 2 } }"""));
        var behavior = new SingleItemBagBehavior(item);
        behavior.Initialize(new JsonObject(JObject.Parse("""{ "tags": [ "cloth", "bones" ], "mixWithinTag": true }""")));
        item.CollectibleBehaviors = [behavior];
        return item;
    }

    private static bool Fits(ItemSlot slot, Item item)
    {
        var source = new DummySlot(new ItemStack(item));
        bool fits = slot.CanTakeFrom(source);
        if (slot.Empty) Assert(fits == slot.CanHold(source), "Clicking and shift-clicking must agree.");
        return fits;
    }

    private static Item Crate()
    {
        var item = Plain(503, "crate");
        item.Attributes = new JsonObject(JObject.Parse("""{ "backpack": { "quantitySlots": 2, "slotBgColor": "#a67c52" } }"""));
        var behavior = new SingleItemBagBehavior(item);
        behavior.Initialize(new JsonObject(new JObject()));
        item.CollectibleBehaviors = [behavior];
        return item;
    }

    private static Item Plain(int id, string code)
    {
        var item = new Item { ItemId = id, Code = new AssetLocation("fixture", code) };
        typeof(CollectibleObject).GetField("api", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(item, TestContext.Create().Api);
        return item;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
