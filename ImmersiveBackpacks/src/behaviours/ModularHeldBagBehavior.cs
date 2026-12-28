using System.Collections.Generic;
using ImmersiveBackpacks.inventory;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.behaviours;

/// <summary>
/// Vanilla's <c>HeldBag</c>, with slots that need not all be alike, declared in JSON. The item lists its slots in
/// groups under <c>immersiveBackpackSlots</c>, and the same specs apply whether the module is attached to a backpack
/// or worn on its own in a bag slot:
/// <code>
/// "behaviors": [ { "name": "ImmersiveModularHeldBag" } ],
/// "attributes": {
///   "immersiveBackpackSlots": [
///     { "count": 4, "storageFlags": 1, "tags": [ "food" ], "color": "#c8a06e" },
///     { "count": 1, "tags": [ "ice" ], "color": "#9fd0ff" }
///   ]
/// }
/// </code>
/// <c>storageFlags</c> defaults to <see cref="BackpackSlotLayout.DefaultStorageFlags"/>, <c>tags</c> to none (any
/// item) and <c>color</c> to the default slot colour. Without <c>immersiveBackpackSlots</c> it behaves exactly like
/// <c>HeldBag</c>. A module whose layout varies per stack implements <see cref="IModuleSlotSpecs"/> itself instead.
/// </summary>
public class ModularHeldBagBehavior(CollectibleObject collObj)
    : CollectibleBehaviorHeldBag(collObj), IHeldBag, IModuleSlotSpecs
{
    public const string SlotsAttribute = "immersiveBackpackSlots";

    // Null when the item declares no groups: every call then falls through to plain HeldBag.
    private BackpackSlotLayout.SlotSpec[] specs;

    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        specs = ReadGroups(api, collObj.Attributes?[SlotsAttribute]);
    }

    public BackpackSlotLayout.SlotSpec[] GetSlotSpecs(ItemStack moduleStack) => specs;

    public override int GetQuantitySlots(ItemStack bagstack)
        => specs?.Length ?? base.GetQuantitySlots(bagstack);

    // Callers that only know vanilla's single spec get the first group's.
    public override EnumItemStorageFlags GetStorageFlags(ItemStack bagstack)
        => specs is { Length: > 0 } ? specs[0].Flags : base.GetStorageFlags(bagstack);

    public override TagSet GetStorageTags(ItemStack bagStack)
        => specs is { Length: > 0 } ? specs[0].Tags : base.GetStorageTags(bagStack);

    public override string GetSlotBgColor(ItemStack bagstack)
        => specs is { Length: > 0 } ? specs[0].Color : base.GetSlotBgColor(bagstack);

    // Re-implemented (IHeldBag is listed again above), because vanilla's version is not virtual and gives every
    // slot the same spec. Same storage layout as vanilla: backpack -> slots -> slot-{i}.
    public new List<ItemSlotBagContent> GetOrCreateSlots(ItemStack bagstack, InventoryBase parentinv, int bagIndex,
        IWorldAccessor world)
    {
        if (specs == null) return base.GetOrCreateSlots(bagstack, parentinv, bagIndex, world);

        var backpack = bagstack.Attributes.GetTreeAttribute(BackpackSaveData.BackpackKey);
        if (backpack == null) bagstack.Attributes[BackpackSaveData.BackpackKey] = backpack = new TreeAttribute();
        var slotsTree = backpack.GetTreeAttribute(BackpackSaveData.SlotsKey);
        if (slotsTree == null) backpack[BackpackSaveData.SlotsKey] = slotsTree = new TreeAttribute();

        var slots = new List<ItemSlotBagContent>(specs.Length);
        for (int i = 0; i < specs.Length; i++)
        {
            var slot = BackpackSlotLayout.CreateBagSlot(parentinv, bagIndex, i, specs[i]);
            string key = "slot-" + i;
            if (slotsTree[key] is ItemstackAttribute { value: { } stored })
            {
                slot.Itemstack = stored;
                slot.Itemstack.ResolveBlockOrItem(world);
            }
            else
            {
                slotsTree[key] = new ItemstackAttribute(null);
            }
            slots.Add(slot);
        }
        return slots;
    }

    private BackpackSlotLayout.SlotSpec[] ReadGroups(ICoreAPI api, JsonObject groups)
    {
        if (groups is not { Exists: true } || !groups.IsArray()) return null;

        var result = new List<BackpackSlotLayout.SlotSpec>();
        foreach (var group in groups.AsArray())
        {
            int count = group["count"].AsInt(1);
            if (count <= 0) continue;

            var flags = (EnumItemStorageFlags)group["storageFlags"].AsInt(BackpackSlotLayout.DefaultStorageFlags);
            var tagsToken = group["tags"].Token;
            var tags = tagsToken == null ? TagSet.Empty : CollectibleTagSetConverter.ProxyInstance.ReadJson(tagsToken);
            var spec = new BackpackSlotLayout.SlotSpec(flags, tags, group["color"].AsString());
            for (int i = 0; i < count; i++) result.Add(spec);
        }

        if (result.Count > 0) return [.. result];
        api.Logger.Warning("{0} declares {1} without any slots; it falls back to backpack.quantitySlots.",
            collObj.Code, SlotsAttribute);
        return null;
    }
}
