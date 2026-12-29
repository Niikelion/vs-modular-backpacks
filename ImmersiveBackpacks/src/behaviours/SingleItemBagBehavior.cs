#nullable enable
using System.Collections.Generic;
using System.Linq;
using ImmersiveBackpacks.inventory;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.behaviours;

/// <summary>Vanilla's <c>HeldBag</c>, but all its slots hold the same item, like a crate.</summary>
public class SingleItemBagBehavior(CollectibleObject collObj) : CollectibleBehaviorHeldBag(collObj), IHeldBag
{
    // Vanilla's is not virtual; listing IHeldBag again makes this one the interface's.
    public new List<ItemSlotBagContent> GetOrCreateSlots(ItemStack bagstack, InventoryBase parentinv,
        int bagIndex, IWorldAccessor world)
        => [.. base.GetOrCreateSlots(bagstack, parentinv, bagIndex, world).Select(slot => slot == null
            ? null!
            : new SingleItemBagSlot(parentinv, bagIndex, slot.SlotIndex, slot.StorageType, group: 0)
            {
                CanStoreTags = slot.CanStoreTags,
                HexBackgroundColor = slot.HexBackgroundColor,
                Itemstack = slot.Itemstack
            })];
}
