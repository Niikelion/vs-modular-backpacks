#nullable enable
using Vintagestory.API.Common;

namespace ImmersiveBackpacks.points;

/// <summary>
/// A plain right-click on a holder, a point that shows one item: hang the held item on it, take its item into an
/// empty hand, or exchange the two, the way vanilla's tool rack works. The holder's own slot decides what fits, so
/// any add-on that patches slot checks applies here too.
/// </summary>
internal static class HolderInteraction
{
    public enum Action
    {
        None,
        Put,
        Take,
        Swap
    }

    /// <summary>What a click would do. <paramref name="accepts"/> is the holder's own rule for the held item.</summary>
    public static Action Pending(ItemSlot activeSlot, ItemSlot contentSlot, System.Func<ItemStack, bool> accepts)
    {
        if (contentSlot.Empty)
            return !activeSlot.Empty && accepts(activeSlot.Itemstack) ? Action.Put : Action.None;
        if (activeSlot.Empty) return Action.Take;
        // A swap puts the whole held stack on the holder, so it has to be a single item.
        return activeSlot.StackSize == 1 && accepts(activeSlot.Itemstack) ? Action.Swap : Action.None;
    }

    /// <returns>Whether any item moved.</returns>
    public static bool Run(IWorldAccessor world, ItemSlot activeSlot, ItemSlot contentSlot, Action action)
        => action switch
        {
            Action.Put => activeSlot.TryPutInto(world, contentSlot, 1) > 0,
            Action.Take => contentSlot.TryPutInto(world, activeSlot, contentSlot.StackSize) > 0,
            Action.Swap => contentSlot.TryFlipWith(activeSlot),
            _ => false
        };

    public static string? HelpCode(Action action) => action switch
    {
        Action.Put => "immersivemodularbackpacks:store-item",
        Action.Take => "immersivemodularbackpacks:take-item",
        Action.Swap => "immersivemodularbackpacks:swap-item",
        _ => null
    };
}
