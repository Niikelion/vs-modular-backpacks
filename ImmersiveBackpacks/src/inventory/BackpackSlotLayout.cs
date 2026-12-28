using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>Builds the shared placed and worn cargo layout from vanilla bag contracts.</summary>
public static class BackpackSlotLayout
{
    public const int DefaultStorageFlags = 189;

    public record SlotSpec(EnumItemStorageFlags Flags, TagSet Tags, string Color);

    /// <summary>Who owns one slot of a bag's cargo.</summary>
    /// <param name="PointCode">The attachment point whose addon adds the slot; null for one of the bag's own
    /// (base) slots.</param>
    /// <param name="LocalIndex">The slot's index within its owner: within the addon's slots, or among the base
    /// slots.</param>
    /// <param name="Addon">The addon at that point; null for a base slot.</param>
    public readonly record struct SlotOwner(string PointCode, int LocalIndex, ItemStack Addon);

    /// <summary>The owner of a cargo slot, or null when the index is outside the layout.</summary>
    /// <param name="pointCodes">Every attachment point of the bag, in layout order.</param>
    /// <param name="addonsByPoint">The addon at each of those points, null where there is none.</param>
    public static SlotOwner? Locate(int baseSlots, IReadOnlyList<string> pointCodes,
        IReadOnlyList<ItemStack> addonsByPoint, int slotIndex)
    {
        if (slotIndex < 0) return null;
        if (slotIndex < baseSlots) return new(null, slotIndex, null);

        var ranges = AddonRanges(baseSlots, addonsByPoint);
        for (int i = 0; i < ranges.Length && i < pointCodes.Count; i++)
        {
            var (offset, count) = ranges[i];
            if (slotIndex >= offset && slotIndex < offset + count)
                return new(pointCodes[i], slotIndex - offset, addonsByPoint[i]);
        }
        return null;
    }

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
            var perSlot = AddonSlotSpecs(stack, count);
            if (perSlot != null) list.AddRange(perSlot);
            else
            {
                var spec = AddonSpec(stack);
                for (int i = 0; i < count; i++) list.Add(spec);
            }
        }
        return list.ToArray();
    }

    // A module's own per-slot specs, or null to give every slot the single IHeldBag spec. A result of the wrong
    // length is ignored rather than trusted: the slot count is what the cargo layout is built from.
    private static SlotSpec[] AddonSlotSpecs(ItemStack stack, int count)
    {
        var specs = stack.Collectible.GetCollectibleInterface<IModuleSlotSpecs>()?.GetSlotSpecs(stack);
        return specs != null && specs.Length == count ? specs : null;
    }

    public static ItemSlotBagContent CreateBagSlot(InventoryBase inv, int bagIndex, int slotIndex, SlotSpec spec)
        => new(inv, bagIndex, slotIndex, spec.Flags)
        {
            CanStoreTags = spec.Tags,
            HexBackgroundColor = spec.Color
        };

    public static ItemSlotSurvival CreateDialogSlot(InventoryBase inv, SlotSpec spec)
        => new(inv)
        {
            StorageType = spec.Flags,
            CanStoreTags = spec.Tags,
            HexBackgroundColor = spec.Color
        };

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
