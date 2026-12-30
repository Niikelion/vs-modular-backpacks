#nullable enable
using System.Collections.Generic;
using System.Linq;
using ImmersiveBackpacks.inventory;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.behaviours;

/// <summary>
/// Vanilla's <c>HeldBag</c>, but all its slots hold the same item, like a crate. With <c>"mixWithinTag": true</c>
/// they hold any items that share one of the bag's <c>tags</c>, like a bundle.
/// </summary>
public class SingleItemBagBehavior(CollectibleObject collObj) : CollectibleBehaviorHeldBag(collObj), IHeldBag
{
    /// <summary>The bag's tags one by one, when its slots only have to share one; null for the same item.</summary>
    public IReadOnlyList<TagSet>? Kinds { get; internal set; }

    public override void Initialize(JsonObject properties)
    {
        base.Initialize(properties);
        if (properties["mixWithinTag"].AsBool())
            Kinds = [.. properties["tags"].AsArray<string>([]).Select(ReadTag)];
    }

    internal static TagSet ReadTag(string? tag)
        => CollectibleTagSetConverter.ProxyInstance.ReadJson(new JArray(tag ?? ""));

    // Vanilla's is not virtual; listing IHeldBag again makes this one the interface's.
    public new List<ItemSlotBagContent> GetOrCreateSlots(ItemStack bagstack, InventoryBase parentinv,
        int bagIndex, IWorldAccessor world)
    {
        AddMissingSlots(bagstack);
        return [.. base.GetOrCreateSlots(bagstack, parentinv, bagIndex, world).Select(slot => slot == null
            ? null!
            : new SingleItemBagSlot(parentinv, bagIndex, slot.SlotIndex, slot.StorageType, group: 0, Kinds)
            {
                CanStoreTags = slot.CanStoreTags,
                HexBackgroundColor = slot.HexBackgroundColor,
                Itemstack = slot.Itemstack
            })];
    }

    // Vanilla keeps the slot count a bag was made with, so one from before a size change would stay small.
    private void AddMissingSlots(ItemStack bagstack)
    {
        if (BackpackSaveData.GetHeldSlots(bagstack.Attributes) is not { } slots) return;
        for (int i = GetQuantitySlots(bagstack) - 1; i >= 0; i--)
            if (!slots.HasAttribute("slot-" + i)) slots["slot-" + i] = new ItemstackAttribute(null);
    }
}
