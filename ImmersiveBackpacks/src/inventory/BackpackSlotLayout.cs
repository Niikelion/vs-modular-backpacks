using System;
using System.Collections.Generic;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>Builds the shared placed and worn cargo layout from vanilla bag contracts.</summary>
public static class BackpackSlotLayout
{
    public const int DefaultStorageFlags = 189;

    /// <param name="PointCode">Set only on a slot point's slot: the code of the point it shows. Such a slot holds
    /// the point's occupant, which is stored as an attachment, never as cargo.</param>
    public record SlotSpec(EnumItemStorageFlags Flags, TagSet Tags, string Color, string PointCode = null);

    /// <summary>Who owns one slot of a bag's cargo.</summary>
    /// <param name="PointCode">The attachment point whose addon adds the slot; null for one of the bag's own
    /// (base) slots.</param>
    /// <param name="LocalIndex">The slot's index within its owner: within the addon's slots, or among the base
    /// slots. Always 0 for a slot point's slot.</param>
    /// <param name="Addon">The addon at that point; null for a base slot, or for an empty slot point.</param>
    /// <param name="SlotPoint">Whether the slot is a slot point's, holding the point's occupant itself.</param>
    public readonly record struct SlotOwner(string PointCode, int LocalIndex, ItemStack Addon, bool SlotPoint = false);

    /// <summary>The owner of a cargo slot, or null when the index is outside the layout.</summary>
    /// <param name="pointCodes">Every attachment point of the bag, in layout order.</param>
    /// <param name="addonsByPoint">The addon at each of those points, null where there is none.</param>
    /// <param name="slotPointCodes">The codes of the bag's slot points, in the order of their slots, which come
    /// after every other slot.</param>
    public static SlotOwner? Locate(int baseSlots, IReadOnlyList<string> pointCodes,
        IReadOnlyList<ItemStack> addonsByPoint, int slotIndex, IReadOnlyList<string> slotPointCodes = null)
    {
        if (slotIndex < 0) return null;
        if (slotIndex < baseSlots) return new(null, slotIndex, null);

        var ranges = AddonRanges(baseSlots, addonsByPoint);
        int end = baseSlots;
        for (int i = 0; i < ranges.Length && i < pointCodes.Count; i++)
        {
            var (offset, count) = ranges[i];
            if (slotIndex >= offset && slotIndex < offset + count)
                return new(pointCodes[i], slotIndex - offset, addonsByPoint[i]);
            end = Math.Max(end, offset + count);
        }

        int k = slotIndex - end;
        if (slotPointCodes == null || k >= slotPointCodes.Count) return null;
        string code = slotPointCodes[k];
        int point = -1;
        for (int i = 0; i < pointCodes.Count; i++)
            if (pointCodes[i] == code) point = i;
        return new(code, 0, point >= 0 && point < addonsByPoint.Count ? addonsByPoint[point] : null, true);
    }

    /// <summary>
    /// The slots of a bag's slot points, in point order: one per point that declares <c>"slot"</c>. Such a slot
    /// shows the point's occupant, which stays an ordinary attachment. It takes one item, filtered by item tags:
    /// the point's categories unless <c>slot.tags</c> names others, so an addon needs that tag as well as its
    /// category. A slot point has to be a real point that no virtual point spans, and every category it accepts
    /// has to be one of addons without slots of their own: those never change the cargo layout.
    /// </summary>
    public static SlotSpec[] SlotPointSpecs(ICoreAPI api, CollectibleObject owner, IReadOnlyList<SlotData> points)
    {
        if (points == null || points.Count == 0) return [];

        var spanned = new HashSet<string>();
        foreach (var point in points)
            if (point.Virtual) spanned.UnionWith(point.Slots);

        var specs = new List<SlotSpec>();
        foreach (var point in points)
        {
            var slot = point.Config?["slot"];
            if (slot is not { Exists: true }) continue;
            if (point.Virtual || spanned.Contains(point.Code))
            {
                AttachmentLog.WarnOnce(api, $"Ignoring the slot of attachment point {point.Code} on {owner?.Code}: "
                    + "a slot point must be a real point that no virtual point spans.");
                continue;
            }

            var tagsToken = slot["tags"].Exists ? slot["tags"].Token : point.Config["categories"].Token;
            var tags = tagsToken == null ? TagSet.Empty : CollectibleTagSetConverter.ProxyInstance.ReadJson(tagsToken);
            if (tags.IsEmpty)
            {
                AttachmentLog.WarnOnce(api, $"Ignoring the slot of attachment point {point.Code} on {owner?.Code}: "
                    + "it has no categories or tags to filter by.");
                continue;
            }
            specs.Add(new((EnumItemStorageFlags)DefaultStorageFlags, tags, slot["color"].AsString(), point.Code));
        }
        return [.. specs];
    }

    /// <summary>The slots of a layout that are not slot points' slots: they come first.</summary>
    public static int RealSlotCount(IReadOnlyList<SlotSpec> layout)
    {
        int n = layout?.Count ?? 0;
        while (n > 0 && layout![n - 1].PointCode != null) n--;
        return n;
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

    /// <param name="slotPointSpecs">The bag's <see cref="SlotPointSpecs"/>. Their slots go after every other
    /// slot, so the indices of base and addon slots never depend on them.</param>
    public static SlotSpec[] Build(JsonObject bagAttributes, int baseSlots, IReadOnlyList<ItemStack> addonStacks,
        IReadOnlyList<SlotSpec> slotPointSpecs = null)
    {
        var list = new List<SlotSpec>(baseSlots);
        var baseSpec = BaseSpec(bagAttributes);
        for (int i = 0; i < baseSlots; i++) list.Add(baseSpec);

        foreach (var stack in addonStacks ?? [])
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

        if (slotPointSpecs != null) list.AddRange(slotPointSpecs);
        return list.ToArray();
    }

    // A module's own per-slot specs, or null to give every slot the single IHeldBag spec. A result of the wrong
    // length is ignored rather than trusted: the slot count is what the cargo layout is built from.
    private static SlotSpec[] AddonSlotSpecs(ItemStack stack, int count)
    {
        var specs = stack.Collectible.GetCollectibleInterface<IModuleSlotSpecs>()?.GetSlotSpecs(stack);
        return specs != null && specs.Length == count ? specs : null;
    }

    // A slot point's slot is the point itself, which takes one addon.
    public static ItemSlotBagContent CreateBagSlot(InventoryBase inv, int bagIndex, int slotIndex, SlotSpec spec)
    {
        var slot = new ItemSlotBagContent(inv, bagIndex, slotIndex, spec.Flags)
        {
            CanStoreTags = spec.Tags,
            HexBackgroundColor = spec.Color
        };
        if (spec.PointCode != null) slot.MaxSlotStackSize = 1;
        return slot;
    }

    public static ItemSlotSurvival CreateDialogSlot(InventoryBase inv, SlotSpec spec)
    {
        var slot = new ItemSlotSurvival(inv)
        {
            StorageType = spec.Flags,
            CanStoreTags = spec.Tags,
            HexBackgroundColor = spec.Color
        };
        if (spec.PointCode != null) slot.MaxSlotStackSize = 1;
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
