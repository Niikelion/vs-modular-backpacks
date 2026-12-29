# Addons in C#

> [!WARNING]
> **The core attachment API is moving to a separate utility mod in the near future.** Addons built
> against 2.0 will then need at least a new reference, a new dependency and a rebuild. If
> [JSON alone](custom-addons.md) is enough for your addon, use that.

Write code when an addon has to decide for itself what it holds, how it looks or what a click does.

## Set up the project

1. Take `ImmersiveModularBackpacks.dll` out of the mod's zip.
2. Reference it without shipping it:

   ```xml
   <Reference Include="ImmersiveModularBackpacks">
       <HintPath>lib/ImmersiveModularBackpacks.dll</HintPath>
       <Private>false</Private>
   </Reference>
   ```

3. Add `"immersivemodularbackpacks": "2.0.0"` to `dependencies` in `modinfo.json`.

Use only the `ImmersiveModularBackpacks.Attachments` namespace. The `ImmersiveBackpacks` namespaces are
internal and can change in any version.

## How it works

- Everything attached is a **node** (`IAttachment`): a stack, the points it offers, and what is on them.
- An item without code gets a plain node. To supply your own, implement `IAttachmentBuilder` on the item, the block or
  one of its behaviours.
- Nodes are rebuilt from the stack often, for drawing and for clicks. Keep nothing in fields that cannot be read
  back from the stack.

## Example: a hook that holds food

The hook has one slot. Right-click it with food in hand to hang the food up, and with an empty hand to take it back.
The example's mod id is `foodhook`.

```csharp
#nullable enable
using System.Collections.Generic;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace FoodHook;

public class FoodHookModSystem : ModSystem
{
    public override void Start(ICoreAPI api)
        => api.RegisterCollectibleBehaviorClass("FoodHook", typeof(FoodHookBehavior));
}

public class FoodHookBehavior(CollectibleObject collObj) : CollectibleBehavior(collObj), IAttachmentBuilder
{
    public IAttachment Build(ItemStack stack, IWorldAccessor world) => new FoodHookNode(stack, world);
}

public class FoodHookNode(ItemStack stack, IWorldAccessor world) : AttachmentBase(stack)
{
    // The backpack keeps the contents, and hands them over inside the stack.
    private readonly ItemStack?[] contents =
        stack.Collectible.GetCollectibleInterface<IHeldBag>()?.GetContents(stack, world) ?? [];

    private IReadOnlyList<FoodPoint>? points;

    private IReadOnlyList<FoodPoint> FoodPoints => points ??= SlotDataLoader
        .Load(world.Api, Stack.Collectible, Stack.Collectible.Attributes["foodHook"]["points"])
        .Select(slot => new FoodPoint(slot)).ToList();

    public override IReadOnlyList<IAttachmentPoint> Points => FoodPoints;

    public override IAttachment? GetAttached(string pointCode)
    {
        for (int i = 0; i < FoodPoints.Count && i < contents.Length; i++)
            if (FoodPoints[i].Code == pointCode)
                return AttachmentFactory.For(contents[i], world, FoodPoints[i]);
        return null;
    }
}

/// <summary>Takes one food item from the player's hand, and gives it back to an empty one.</summary>
public class FoodPoint(SlotData slot)
    : AttachmentPointBase(slot.Code, slot.Box, slot.Transform, slot.Origin, slot.Mirror, slot.Virtual, slot.Slots, slot.Tags),
        IAttachmentPointInteraction
{
    private static readonly Vec4f color = new(0.4f, 0.8f, 0.3f, 0.6f);

    public override bool Accepts(IAttachment attachment) => IsFood(attachment.Stack);

    public bool IsInteractionActive(in AttachmentPointInteractionContext context)
        => context.ActiveSlot.Empty
            ? !context.ContentSlot.Empty
            : context.ContentSlot.Empty && IsFood(context.ActiveSlot.Itemstack);

    public Vec4f GetInteractionColor(in AttachmentPointInteractionContext context) => color;

    public string GetInteractionHelpCode(in AttachmentPointInteractionContext context)
        => context.ActiveSlot.Empty ? "foodhook:take" : "foodhook:hang";

    public AttachmentPointInteractionResult OnInteract(in AttachmentPointInteractionContext context)
    {
        if (!IsInteractionActive(context)) return AttachmentPointInteractionResult.Pass;

        var (from, to) = context.ActiveSlot.Empty
            ? (context.ContentSlot, context.ActiveSlot)
            : (context.ActiveSlot, context.ContentSlot);
        return from.TryPutInto(context.World, to) > 0
            ? AttachmentPointInteractionResult.Changed
            : AttachmentPointInteractionResult.Handled;
    }

    private static bool IsFood(ItemStack stack) => stack.Collectible.NutritionProps != null;
}
```

The item is a normal [addon](custom-addons.md#make-a-new-addon) with the new behaviour and its own list of points:

```json
{
	"code": "foodhook",
	"class": "Item",
	"maxstacksize": 1,
	"storageFlags": 3,
	"creativeinventory": { "general": [ "*" ] },
	"shape": { "base": "foodhook:item/foodhook" },
	"behaviors": [
		{ "name": "HeldBag" },
		{ "name": "FoodHook" }
	],
	"attributes": {
		"backpack": { "quantitySlots": 1 },
		"foodHook": {
			"points": [ { "code": "food_0" } ]
		},
		"immersiveBackpackAttachment": { "category": "pouch" },
		"immersiveAttachedTransform": { "scale": 0.5 }
	}
}
```

Its shape needs a marker called `slot_food_0`, like [the points of a bag](custom-backpacks.md#3-mark-the-points-in-the-shape).
The name and the two help texts go in `assets/foodhook/lang/en.json`:

```json
{
	"item-foodhook": "Food Hook",
	"hang": "Hang food",
	"take": "Take food"
}
```

Things to know:

- The first point uses the item's first slot, the second point the second slot, and so on. A point beyond the last slot
  cannot be clicked.
- `Accepts` and `OnInteract` only cover clicks on the point. Players can still move other items in through the
  backpack's window. To limit that too, set `tags` on `HeldBag`.
- `OnInteract` runs on the server, and the colour and help text on the client. The rest runs on both sides, and often, so
  keep it fast.

## State and live updates

A placed bag also keeps one lasting node per addon. It calls `OnAttached` when the addon is attached or loaded, and
`OnDetached` when it is taken off or unloaded. Start and stop timers there.

- After changing the node's `Stack.Attributes`, call `Invalidate()`. The bag then saves the stack and redraws.
- Change saved state on the server only.
- `Host` is only set on that lasting node. It is null when worn, in hand and in the inventory, and on the short-lived
  nodes that a placed bag builds for drawing and clicks. On those, `Invalidate()` does nothing and changes to `Stack` are
  lost.

## Change how it looks

| To... | Use |
|---|---|
| supply a finished mesh for the placed and held bag | `IAttachmentMeshSource` on the node. The worn bag uses the shape instead, see the next row. |
| pick a worn shape per stack | `AttachmentComposer.StackShapeSources`. Not used when the addon has an `attachedShape`. |
| pick textures per stack | `AttachmentStackTextures.Sources` |
| read attachment settings from the stack | `AttachmentAttributes.AddSource` |
| react to the point it is on | `IAttachmentPointContextReceiver` on the node, and `ITaggedAttachmentPoint` for its tags |

- If the look on a placed bag depends on anything besides the stack, override `AppendOwnRenderState` and add it.
  Otherwise the old look stays.
- The held and worn bag are only redrawn when the saved stacks change. Keep whatever matters there in the stack.
- Remove what you added to these lists in your mod system's `Dispose`.

The [Attribute Rendering Library support](../ImmersiveBackpacks/src/compat/AttributeRenderingLibraryCompat.cs) uses
`StackShapeSources`, `AttachmentStackTextures.Sources` and `AddSource`.

## Attach things to something else

To let players attach items to your own block:

1. Implement `IAttachmentHost` on the block entity.
2. Load its points with `SlotDataLoader`.
3. Decide what a click means with `AttachmentPointRouting`.
4. Keep the lasting nodes in an `AttachmentRegistry`: `Sync` after every change, `Clear` on unload.
5. Draw with `AttachmentComposer.ComposeMesh`, or `MeshFor` and `PlacementMatrix` for each addon.

This is the part most affected by the move to a separate mod, so consider waiting for it.
