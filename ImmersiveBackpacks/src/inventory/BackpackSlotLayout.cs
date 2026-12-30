using System;
using System.Collections.Generic;
using System.Linq;
using ImmersiveBackpacks.behaviours;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>Builds the shared placed and worn cargo layout from vanilla bag contracts.</summary>
public static class BackpackSlotLayout
{
    public const int DefaultStorageFlags = 189;

    /// <param name="SingleItemGroup">First slot of the crate this slot belongs to; -1 outside of one.</param>
    /// <param name="Kinds">Tags of which the group's items share one, instead of being the same item.</param>
    public record SlotSpec(EnumItemStorageFlags Flags, TagSet Tags, string Color, int SingleItemGroup = -1,
        IReadOnlyList<TagSet> Kinds = null);

    public static int AddonSlotCount(ItemStack stack)
        => stack?.Collectible?.GetCollectibleInterface<IHeldBag>()?.GetQuantitySlots(stack) ?? 0;

    public static (int offset, int count)[] AddonRanges(int baseSlots, IReadOnlyList<ItemStack> addonStacks)
    {
        int n = addonStacks?.Count ?? 0;
        var ranges = new (int, int)[n];
        int off = baseSlots;
        for (int i = 0; i < n; i++)
        {
            int count = AddonSlotCount(addonStacks![i]);
            ranges[i] = (off, count);
            off += count;
        }
        return ranges;
    }

    public static SlotSpec BaseSpec(JsonObject bagAttributes)
    {
        var config = bagAttributes?["backpack"];
        return new(
            (EnumItemStorageFlags)(config?["storageFlags"].AsInt(DefaultStorageFlags) ?? DefaultStorageFlags),
            TagSet.Empty,
            config?["slotBgColor"].AsString());
    }

    public static SlotSpec AddonSpec(ItemStack stack)
    {
        var bag = stack?.Collectible?.GetCollectibleInterface<IHeldBag>();
        return bag == null
            ? new((EnumItemStorageFlags)DefaultStorageFlags, TagSet.Empty, null)
            : new(bag.GetStorageFlags(stack), bag.GetStorageTags(stack), bag.GetSlotBgColor(stack));
    }

    public static SlotSpec[] Build(JsonObject bagAttributes, int baseSlots, IReadOnlyList<ItemStack> addonStacks)
    {
        var list = new List<SlotSpec>(baseSlots);
        var baseSpec = BaseSpec(bagAttributes);
        for (int i = 0; i < baseSlots; i++) list.Add(baseSpec);

        if (addonStacks == null) return list.ToArray();

        foreach (var stack in addonStacks)
        {
            int count = AddonSlotCount(stack);
            if (count <= 0) continue;
            var spec = AddonSpec(stack);
            if (stack.Collectible.GetCollectibleInterface<IHeldBag>() is SingleItemBagBehavior single)
                spec = spec with { SingleItemGroup = list.Count, Kinds = single.Kinds };
            for (int i = 0; i < count; i++) list.Add(spec);
        }
        return list.ToArray();
    }

    public static ItemSlotBagContent CreateBagSlot(InventoryBase inv, int bagIndex, int slotIndex, SlotSpec spec)
    {
        var slot = spec.SingleItemGroup < 0
            ? new ItemSlotBagContent(inv, bagIndex, slotIndex, spec.Flags)
            : new SingleItemBagSlot(inv, bagIndex, slotIndex, spec.Flags, spec.SingleItemGroup, spec.Kinds);
        slot.CanStoreTags = spec.Tags;
        slot.HexBackgroundColor = spec.Color;
        return slot;
    }

    public static ItemSlotSurvival CreateDialogSlot(InventoryBase inv, SlotSpec spec)
    {
        var slot = spec.SingleItemGroup < 0
            ? new ItemSlotSurvival(inv)
            : new SingleItemDialogSlot(inv, spec.SingleItemGroup, spec.Kinds);
        slot.StorageType = spec.Flags;
        slot.CanStoreTags = spec.Tags;
        slot.HexBackgroundColor = spec.Color;
        return slot;
    }

    // Skips temperature and spoilage: they drift constantly and would rebuild models for nothing.
    public static int CargoHash(ITreeAttribute slots)
    {
        if (slots == null) return 0;
        int hash = 17;
        for (int i = 0; slots.HasAttribute("slot-" + i); i++)
            hash = hash * 31 + StackHash((slots["slot-" + i] as ItemstackAttribute)?.value);
        return hash;
    }

    // Vanilla's own stack hash stops ignoring at nested stacks, so a meal spoiling inside a crock would show.
    private static int StackHash(ItemStack stack)
        => stack == null ? 0 : HashCode.Combine(stack.Class, stack.Id, TreeHash(stack.Attributes));

    private static int TreeHash(ITreeAttribute tree)
    {
        int hash = 0;
        if (tree == null) return hash;
        foreach (var (key, value) in tree)
        {
            if (GlobalConstants.IgnoredStackAttributes.Contains(key)) continue;
            hash ^= HashCode.Combine(key, value switch
            {
                ItemstackAttribute nested => StackHash(nested.value),
                ITreeAttribute child => TreeHash(child),
                _ => value?.GetHashCode() ?? 0
            });
        }
        return hash;
    }
}
