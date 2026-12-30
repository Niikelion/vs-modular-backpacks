# Custom addons

> [!WARNING]
> **The core attachment API is moving to a separate utility mod in the near future.** This guide is for
> Modular Backpacks 2.0. Settings may change with the move.

An addon is any item or block with a category. No code is needed.

- [Make an existing item fit](#make-an-existing-item-fit)
- [Make a new addon](#make-a-new-addon)
- [Categories](#categories)
- [Position it](#position-it)
- [Hold tools](#hold-tools)
- [Add a new category](#add-a-new-category)
- [All settings](#all-settings)
- [When it does not work](#when-it-does-not-work)

## Make an existing item fit

Patch a category and a size onto it. This is how Modular Backpacks makes the vanilla mining bag fit:

```json
[
	{
		"op": "add",
		"path": "/attributes/immersiveBackpackAttachment",
		"value": { "category": "sack" },
		"file": "game:itemtypes/wearable/bag/miningbag.json"
	},
	{
		"op": "add",
		"path": "/attributes/immersiveAttachedTransform",
		"value": { "scale": 0.45 },
		"file": "game:itemtypes/wearable/bag/miningbag.json"
	}
]
```

- If the file has no `attributes` yet, use `"op": "addmerge"` on `/attributes` instead.
- If the item comes from another mod, add `"dependsOn": [ { "modid": "thatmod" } ]` to each patch.
- Both settings can differ per variant: use `immersiveBackpackAttachmentByType` and
  `immersiveAttachedTransformByType`, like any other attribute.

In the game: place a bag with **Shift + right-click**, then **Shift + right-click** one of its points with the item in
hand. The same click with an addon already there takes it off.

## Make a new addon

The full example is [`case.json`](example/modularbackpacksexample/assets/modularbackpacksexample/itemtypes/case.json),
a case with two slots. These are the parts that matter:

```json
{
	"code": "case",
	"class": "Item",
	"maxstacksize": 1,
	"storageFlags": 3,
	"creativeinventory": { "general": [ "*" ] },
	"shape": { "base": "modularbackpacksexample:item/case" },
	"behaviors": [
		{ "name": "HeldBag" }
	],
	"attributes": {
		"backpack": { "quantitySlots": 2 },
		"immersiveBackpackAttachment": { "category": "pouch" },
		"immersiveAttachedTransform": {
			"translation": { "x": 0, "y": 0, "z": -0.1 },
			"scale": 0.5
		}
	}
}
```

- `HeldBag` and `backpack.quantitySlots` are vanilla. They give the item its own slots, which are added to
  the bag it is attached to. Leave both out for an addon without storage.
- `storageFlags: 3` lets players also wear it in a bag slot or carry it as a normal item.
- To limit what goes in, set the vanilla `storageFlags` in `backpack`, or `tags` on `HeldBag`. The limits also apply on
  the bag. `slotBgColor` in `backpack` sets the slot colour.
- An item or block that gives off light also lights the bag, both placed and worn.
- In `modinfo.json`, add `"immersivemodularbackpacks": "2.0.0"` to `dependencies`.

Two behaviours from this mod work on any item with slots:

| Behaviour | What it does |
|---|---|
| `ImmersiveSingleItemBag` | Replaces `HeldBag`. All slots hold the same item, like a crate. From 2.1, with `"mixWithinTag": true` they hold any items that share one of its `tags`, like a bundle. |
| `ImmersiveEmptyBagShape` | Shows another model while the item is empty: `"properties": { "shape": { "base": "mymod:item/empty" } }`. From 2.1, `shapesByTag` adds a model per tag of the first item inside. List it before `GroundStoredHeldBag`. |

[`pack.json`](../ImmersiveBackpacks/assets/immersivemodularbackpacks/itemtypes/pack.json) uses both.

## Categories

`category` is one word, or a list such as `[ "pouch", "sack" ]`. These exist in 2.0, with the number of points that
accept each one:

| Category | Standard backpack | Sturdy backpack | Backpack frame |
|---|---|---|---|
| `pouch` | 4 | 6 | 2 |
| `sack` | - | 2 | 2 |
| `toolstrap` | 2 | 3 | 3 |
| `light` | 1 | 1 | 2 |
| `shield` | 1 | 1 | - |
| `bedroll` | - | 2 | 1 |
| `widepouch` | 1, covers 2 pouches | 1, covers 2 pouches | - |
| `pack` | - | - | 3 |
| `largepack` | - | - | 2, each covers 2 packs |

- Points share space. For example, the light and shield points are the same one.
- Players can turn off `light` points with the world setting `immersivebackpacksLightSlots`. That covers
  only these three bags. For your own, copy the patch for the frame from
  [`backpack-frame-lights.json`](../ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/backpack-frame-lights.json).
- `twohanded` fits a tool strap and `handtool` a tool roll. See [Hold tools](#hold-tools).

## Position it

The addon's **origin** is placed on the point. By default that is the bottom centre of the block, `[0.5, 0, 0.5]`, so
a model that stands in the middle of its block needs no change. For any other model, set the spot that should touch
the bag:

```json
"immersiveBackpackAttachment": { "category": "shield", "origin": [ 0.06, 0.06, 0.2 ] }
```

Then `immersiveAttachedTransform` moves, turns and scales it:

- It is a normal model transform with `translation`, `rotation`, `origin` and `scale`. `scale` is one number.
- `translation` is in blocks, along the addon's own axes, and is scaled with it: at `scale` 0.5, a `translation` of
  0.1 moves it 0.05 blocks.
- On a pouch point, `+z` points away from the bag. The case above uses `-0.1` to sit against it.
- Points on the right mirror `translation` and `rotation`, so one transform fits both sides.
- `origin` here is only the pivot for `rotation` and `scale`. Unlike in vanilla, it is `0, 0, 0` when left out.

**Tune it in the game:**

1. Attach the addon to a placed bag.
2. Hold another one of the same item.
3. Run `.tfedit` (with a dot) and open the **Immersive attachment** tab, the last one in the list. The game cuts the list
   off there, so click the thin strip below **In firepit**.
4. If your transform has no `origin`, set Origin X, Y and Z to `0` first. The editor starts them at `0.5`, which moves
   the addon.
5. Change the values. The attached addon follows.
6. Press **Copy inner JSON** and paste it into `immersiveAttachedTransform`, including the `origin`.

To correct only one view, add a transform called `placed` or `worn` inside `immersiveBackpackAttachment`. It is
applied on top of the shared one. `placed` is also used for the bag in hand and in the inventory.

**Use another model while attached** with `attachedShape`. The hay bed uses it to look rolled up:

```json
"immersiveBackpackAttachment": {
	"category": "bedroll",
	"attachedShape": { "base": "block/hay/strawbed-inventory" }
}
```

`attachedShapeByPointTag` does the same only on points with a given tag. Sacks use the tag `hanging` to hang by a rope
from the frame. The tags in 2.0 are `left`, `right` and `hanging`.

## Hold tools

**Make a tool fit a tool strap or tool roll.** It needs `twohanded` or `handtool` as its category, which
the point checks, and the same word as an item tag, which the slot checks:

```json
[
	{
		"op": "addmerge",
		"path": "/attributes",
		"value": { "immersiveBackpackAttachment": { "category": "handtool", "origin": [ 0.24, 0.04, 0.5 ] } },
		"file": "mymod:itemtypes/tool/mytool.json"
	},
	{
		"op": "addmerge",
		"path": "/tags",
		"value": [ "handtool" ],
		"file": "mymod:itemtypes/tool/mytool.json"
	}
]
```

For a tool roll, set `origin` to the end of the handle: that is where the tool hangs from. The tool has to extend
along `+x` from there. If it does not, turn it with `immersiveAttachedTransform`.

**Make your own tool holder.** Start from
[`toolroll.json`](../ImmersiveBackpacks/assets/immersivemodularbackpacks/itemtypes/toolroll.json):

1. Give it `HeldBag`, with `tags` for what it takes, and `ImmersiveToolstrapAttachment`.
2. Set `backpack.quantitySlots` to the number of tools.
3. List one point per slot under `immersiveBackpack.attachmentPoints`, named `tool_0`, `tool_1` and so on, with the
   same word in `categories` as in `tags`: `{ "code": "tool_0", "categories": [ "handtool" ] }`. The number is the slot
   the tool is kept in, so keep them in order.
4. Model it lying along the `x` axis. On the side of a bag, its `+x` end points up.
5. Add a [marker](custom-backpacks.md#3-mark-the-points-in-the-shape) for each point: `slot_tool_0`, `slot_tool_1`. The
   tool's `origin` goes on the marker's `rotationOrigin`. Turn the marker by `180` on `y` to let the tool hang down.
6. Set its category to `toolstrap`.

`interactionColor` on a point is its outline colour. `toolTransform` in `immersiveBackpackAttachment` moves all tools
at once, and `toolTransformByPointTag` does so when the holder is on a bag point with a given tag.

## Add a new category

Any word works as a category, but some point has to accept it. This adds `quiver` to the light and shield point of the
standard backpack:

```json
[
	{
		"op": "add",
		"path": "/attributes/immersiveBackpackByType/*-normal/attachmentPoints/4/categories/-",
		"value": "quiver",
		"file": "game:itemtypes/wearable/bag/backpack.json"
	}
]
```

- `4` is the position of the point in the list, counted from 0. See
  [`vanilla-backpack.json`](../ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/vanilla-backpack.json)
  for the order. It can change between versions.
- Your mod must depend on `immersivemodularbackpacks`, or its patch may run before the points exist.
- Start the word with your mod's name if other mods should not share it.

## All settings

Inside `attributes.immersiveBackpackAttachment`:

| Setting | Meaning |
|---|---|
| `category` | One word or a list. The only required setting. |
| `origin` | `[x, y, z]` in blocks: the spot on the model that goes on the point. Default `[0.5, 0, 0.5]`. |
| `attachedShape` | Another model while attached. |
| `attachedShapeByPointTag` | Another model on points with a tag: `{ "hanging": { "base": "..." } }`. |
| `placed`, `worn` | Extra transform for one view. |
| `swing` | How far it swings on a moving wearer, in degrees. Lanterns use `25`. Without it the addon is fixed. |
| `swingByPointTag` | Another swing on points with a tag: `{ "hanging": 18 }`. |
| `hangerByPointTag` | A second model it hangs from on points with a tag, such as a rope: `{ "hanging": { "base": "..." } }`. |
| `toolTransform`, `toolTransformByPointTag` | Tool holders only: transform for the tools they hold. |
| `toolSwing` | Tool holders only: how far their tools swing, in degrees. |

A swinging addon turns at the middle of its top. To let a part swing on the rest, such as a sack on its rope, put that part
in an element without faces named `swing_<degrees>`. It turns around that element's `rotationOrigin`. In a hanger model,
the addon itself goes into that element. An empty element named `swing_axis_x`, `_y` or `_z` limits the whole addon to
turning around that axis through its `rotationOrigin`, like a door.

Directly in `attributes`: `immersiveAttachedTransform`, the transform for every view and the one `.tfedit` changes.

Items that use Attribute Rendering Library can set both per variant under `attributes.ARL_attributes`:

```json
"ARL_attributes": {
	"immersiveBackpackAttachment": {
		"metal-iron": { "category": "pouch" }
	}
}
```

## When it does not work

| Problem | Check |
|---|---|
| The point's outline is red instead of green with the addon in hand | The category matches one the point accepts, and the point and those it shares space with are free. |
| It attaches, but cannot be seen | `scale` is not too small (most addons use about 0.5), and `client-main.log` has no errors about the shape. |
| It floats or sinks in | `origin` is the spot that touches the bag. Then tune it with `.tfedit`. |
| A tool is refused by a tool strap | It has the item tag as well as the category. See [Hold tools](#hold-tools). |
| Your patch changes nothing | `server-main.log` has no patch errors. |
