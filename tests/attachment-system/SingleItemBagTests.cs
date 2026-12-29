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
        PlacedCratesKeepToThemselves();
        WornCratesKeepToThemselves();
        CrateOnItsOwn();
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
