using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ImmersiveBackpacks;

public static class BackpackLight
{
    /// <summary>
    /// Public contract: a bool attribute on an attached light's stack. While true, the light stays attached but
    /// gives no light, worn, held or placed. After setting it on a placed bag's addon, call
    /// <c>BlockEntityImmersiveBackpack.OnAttachmentInvalidated</c> to relight the block. It is removed when the
    /// addon is taken off with shift + right-click, so a loose light keeps stacking with others.
    /// </summary>
    public const string LightOffAttribute = "immersiveBackpackLightOff";

    public static bool IsLightOff(ItemStack stack) => stack?.Attributes?.GetBool(LightOffAttribute) == true;

    /// <summary>
    /// Brightest light (HSV, by value/brightness) emitted by any of the given addon stacks, or null if
    /// none emit light. Shared by the placed block (Block.GetLightHsv) and the worn-bag entity behavior.
    /// Addons switched off with <see cref="LightOffAttribute"/> are skipped.
    /// </summary>
    public static byte[] Brightest(IEnumerable<ItemStack> addonStacks, IBlockAccessor blockAccessor)
    {
        if (addonStacks == null) return null;

        byte[] best = null;
        foreach (var stack in addonStacks)
        {
            if (stack?.Collectible == null || IsLightOff(stack)) continue;
            var light = stack.Collectible.GetLightHsv(blockAccessor, null, stack);
            if (light != null && light[2] > 0 && (best == null || light[2] > best[2]))
                best = light;
        }
        return best;
    }
}
