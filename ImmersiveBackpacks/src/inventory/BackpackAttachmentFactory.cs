#nullable enable
using System.Collections.Generic;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.inventory;

/// <summary>
/// Builds attachment views whose host-owned cargo is projected back through <see cref="IHeldBag"/>. Such a node
/// works on a copy of its stack; a live host brings its changes back with <see cref="SaveState"/>.
/// </summary>
internal static class BackpackAttachmentFactory
{
    public static IAttachment? For(ItemStack? stack, IWorldAccessor world,
        IReadOnlyList<ItemStack?>? ownedCargo, IAttachmentPoint? attachmentPoint = null)
    {
        if (stack?.Collectible?.GetCollectibleInterface<IHeldBag>() is not { } bag)
            return AttachmentFactory.For(stack, world, attachmentPoint);

        var hydrated = stack.Clone();
        var slots = new TreeAttribute();
        int count = bag.GetQuantitySlots(hydrated);
        for (int i = 0; i < count; i++)
            slots[$"slot-{i}"] = new ItemstackAttribute(
                i < (ownedCargo?.Count ?? 0) ? ownedCargo![i]?.Clone() : null);
        BackpackSaveData.SetHeldSlots(hydrated.Attributes, slots);

        return AttachmentFactory.For(hydrated, world, attachmentPoint);
    }

    /// <summary>Copies what a node wrote to its own stack onto the host's stack, except the cargo the host owns.</summary>
    public static void SaveState(IAttachment node, ItemStack hosted)
    {
        if (ReferenceEquals(node.Stack, hosted)) return;

        var attributes = node.Stack.Attributes.Clone();
        if (attributes.GetTreeAttribute(BackpackSaveData.BackpackKey) is { } backpack)
        {
            backpack.RemoveAttribute(BackpackSaveData.SlotsKey);
            if (backpack.Count == 0) attributes.RemoveAttribute(BackpackSaveData.BackpackKey);
        }
        hosted.Attributes = attributes;
    }
}
