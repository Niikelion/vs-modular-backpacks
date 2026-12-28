using Vintagestory.API.Common;

namespace ImmersiveBackpacks.inventory;

/// <summary>
/// Optional, on a module's collectible (its class or a behavior): the spec of each slot the module adds, in local
/// slot order, for a module whose slots are not all alike (four food slots and one ice slot, say). Modules without
/// it keep vanilla's single <see cref="IHeldBag"/> spec for all their slots.
/// </summary>
/// <remarks>
/// Keep the specs stable for a given stack. Items already in a module stay where they are when its specs change,
/// possibly in a slot that no longer accepts them: they can still be taken out, but not put back.
/// </remarks>
public interface IModuleSlotSpecs
{
    /// <returns>One spec per slot. When the result is null, or its length differs from
    /// <see cref="IHeldBag.GetQuantitySlots"/>, the module falls back to the single spec.</returns>
    BackpackSlotLayout.SlotSpec[] GetSlotSpecs(ItemStack moduleStack);
}
