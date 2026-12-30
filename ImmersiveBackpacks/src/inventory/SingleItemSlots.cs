#nullable enable
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>
/// A slot of a crate or bundle: every filled slot sharing its bag and group holds the same item, or with
/// <see cref="Kinds"/>, items sharing one of those tags.
/// </summary>
internal interface ISingleItemSlot
{
    int Group { get; }
    int BagIndex { get; }
    IReadOnlyList<TagSet>? Kinds { get; }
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
            || (slot.Kinds is { } kinds
                ? SameKind(kinds, other.Itemstack, incoming)
                : other.Itemstack.Equals(world, incoming, GlobalConstants.IgnoredStackAttributes)));
    }

    private static bool SameKind(IReadOnlyList<TagSet> kinds, ItemStack held, ItemStack incoming)
    {
        var heldTags = held.Collectible.GetTags(held);
        var incomingTags = incoming.Collectible.GetTags(incoming);
        return kinds.Any(kind => heldTags.Overlaps(kind) && incomingTags.Overlaps(kind));
    }
}

internal sealed class SingleItemBagSlot(InventoryBase inventory, int bagIndex, int slotIndex,
    EnumItemStorageFlags flags, int group, IReadOnlyList<TagSet>? kinds = null) : ItemSlotBagContent(inventory, bagIndex, slotIndex, flags), ISingleItemSlot
{
    public int Group => group;
    public IReadOnlyList<TagSet>? Kinds => kinds;
    int ISingleItemSlot.BagIndex => BagIndex;

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanTakeFrom(sourceSlot, priority);

    public override bool CanHold(ItemSlot sourceSlot)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanHold(sourceSlot);
}

internal sealed class SingleItemDialogSlot(InventoryBase inventory, int group, IReadOnlyList<TagSet>? kinds = null)
    : ItemSlotSurvival(inventory), ISingleItemSlot
{
    public int Group => group;
    public IReadOnlyList<TagSet>? Kinds => kinds;
    public int BagIndex => -1;

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanTakeFrom(sourceSlot, priority);

    public override bool CanHold(ItemSlot sourceSlot)
        => SingleItemRule.Allows(this, sourceSlot) && base.CanHold(sourceSlot);
}
