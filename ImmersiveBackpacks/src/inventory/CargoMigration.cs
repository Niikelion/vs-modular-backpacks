#nullable enable
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>
/// Moves a bag's saved cargo once after an attached addon gained slots, since it is saved by slot number and
/// everything behind that addon would shift. Such addons name their old size in
/// <c>attributes.backpack.previousQuantitySlots</c>; a save is an old one when its slot count matches the old sizes.
/// </summary>
internal static class CargoMigration
{
    internal static void Held(ITreeAttribute stackAttributes, int baseSlots, IReadOnlyList<ItemStack?> addons)
    {
        if (BackpackSaveData.GetHeldSlots(stackAttributes) is not { } slots) return;
        if (NewSlots(slots.Count, baseSlots, addons) is not { } moved) return;

        var grown = new TreeAttribute();
        for (int i = 0; i < moved.count; i++) grown["slot-" + i] = new ItemstackAttribute(null);
        for (int i = 0; i < moved.to.Count; i++)
            if (slots["slot-" + i] is { } stored) grown["slot-" + moved.to[i]] = stored;
        BackpackSaveData.SetHeldSlots(stackAttributes, grown);
    }

    internal static void Placed(ITreeAttribute blockTree, int baseSlots, IReadOnlyList<ItemStack?> addons)
    {
        if (blockTree.GetTreeAttribute("inventory") is not { } inventory) return;
        if (NewSlots(inventory.GetInt("qslots"), baseSlots, addons) is not { } moved) return;

        var grown = new TreeAttribute();
        if (inventory.GetTreeAttribute("slots") is { } slots)
            for (int i = 0; i < moved.to.Count; i++)
                if (slots[i.ToString()] is { } stored) grown[moved.to[i].ToString()] = stored;
        inventory.SetInt("qslots", moved.count);
        inventory["slots"] = grown;
    }

    /// <summary>The new number of every saved slot, and the new count; null when the save is not an old one.</summary>
    private static (List<int> to, int count)? NewSlots(int saved, int baseSlots, IReadOnlyList<ItemStack?> addons)
    {
        var sizes = addons.Select(a => (old: OldSlotCount(a), now: BackpackSlotLayout.AddonSlotCount(a))).ToList();
        if (sizes.All(s => s.old == s.now) || saved != baseSlots + sizes.Sum(s => s.old)) return null;

        var to = Enumerable.Range(0, baseSlots).ToList();
        int next = baseSlots;
        foreach (var (old, now) in sizes)
        {
            to.AddRange(Enumerable.Range(next, old));
            next += now;
        }
        return (to, next);
    }

    private static int OldSlotCount(ItemStack? addon)
    {
        int now = BackpackSlotLayout.AddonSlotCount(addon);
        return addon?.ItemAttributes?["backpack"]["previousQuantitySlots"].AsInt(now) ?? now;
    }
}
