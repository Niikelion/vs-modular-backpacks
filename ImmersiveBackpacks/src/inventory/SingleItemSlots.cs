#nullable enable
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ImmersiveBackpacks.inventory;

/// <summary>A slot of a crate: every filled slot sharing its bag and group holds the same item.</summary>
internal interface ISingleItemSlot
{
    int Group { get; }
    int BagIndex { get; }
}

internal static class SingleItemRule
{
    // Siblings are looked up each time: inventories recreate their slots on load.
    internal static bool Allows<T>(T slot, ItemSlot? source) where T : ItemSlot, ISingleItemSlot
    {
        if (source?.Itemstack is not { } incoming || slot.Inventory is not { } inventory) return true;
        var world = inventory.Api?.World;
        return inventory.All(other => other == slot || other is not ISingleItemSlot sibling
            || sibling.Group != slot.Group || sibling.BagIndex != slot.BagIndex || other.Empty
            || other.Itemstack.Equals(world, incoming, GlobalConstants.IgnoredStackAttributes));
    }
}

internal sealed class SingleItemBagSlot(InventoryBase inventory, int bagIndex, int slotIndex,
    EnumItemStorageFlags flags, int group) : ItemSlotBagContent(inventory, bagIndex, slotIndex, flags), ISingleItemSlot
{
    public int Group => group;
    int ISingleItemSlot.BagIndex => BagIndex;

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanTakeFrom(sourceSlot, priority);

    public override bool CanHold(ItemSlot sourceSlot)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanHold(sourceSlot);
}

internal sealed class SingleItemDialogSlot(InventoryBase inventory, int group) : ItemSlotSurvival(inventory), ISingleItemSlot
{
    public int Group => group;
    public int BagIndex => -1;

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanTakeFrom(sourceSlot, priority);

    public override bool CanHold(ItemSlot sourceSlot)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanHold(sourceSlot);
}
