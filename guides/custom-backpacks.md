# Custom backpacks

> [!WARNING]
> **The core attachment API is moving to a separate utility mod in the near future.** This guide is for
> Modular Backpacks 2.0. Settings may change with the move.

A backpack is an item with a list of points, two shapes and a small patch. No code is needed. The full example is in
[`example/modularbackpacksexample`](example/modularbackpacksexample): a canvas backpack with four slots, three pouch
points and a lantern point.

1. [Make the item](#1-make-the-item)
2. [List the points](#2-list-the-points)
3. [Mark the points in the shape](#3-mark-the-points-in-the-shape)
4. [Make the worn shape](#4-make-the-worn-shape)
5. [Register the placed block](#5-register-the-placed-block)
6. [Test it](#6-test-it)

## 1. Make the item

The parts that matter from
[`backpack.json`](example/modularbackpacksexample/assets/modularbackpacksexample/itemtypes/backpack.json). The full file
also has the transforms for the inventory, hand and ground:

```json
{
	"code": "backpack",
	"class": "ImmersiveBag",
	"variantgroups": [
		{ "code": "type", "states": [ "examplecanvas" ] }
	],
	"maxstacksize": 1,
	"storageFlags": 3,
	"creativeinventory": { "general": [ "*" ] },
	"shape": { "base": "modularbackpacksexample:item/canvaspack" },
	"behaviors": [
		{ "name": "ImmersiveBackpackPlacement" },
		{ "name": "GroundStorable", "properties": { "layout": "SingleCenter" } },
		{ "name": "HeldBag" },
		{ "name": "GroundStoredHeldBag", "properties": { "dialogTitleLangCode": "immersivemodularbackpacks:cargo-dialog-title" } }
	],
	"attributes": {
		"backpack": { "quantitySlots": 4 }
	}
}
```

- `class` must be `ImmersiveBag`.
- `ImmersiveBackpackPlacement` must come first.
- The variant group must be called `type`. Its state names the placed block in [step 5](#5-register-the-placed-block),
  and all mods share those names, so start it with your mod's name.
- `quantitySlots` is the bag's own storage, without addons. `0` works too.

## 2. List the points

In the same file:

```json
"attributes": {
	"immersiveBackpack": {
		"attachmentPoints": [
			{ "code": "left_pouch", "categories": [ "pouch" ], "tags": [ "left" ] },
			{ "code": "right_pouch", "categories": [ "pouch" ], "mirror": [ "x" ], "tags": [ "right" ] },
			{ "code": "front_pouch", "categories": [ "pouch", "sack" ] },
			{ "code": "lantern", "categories": [ "light" ] }
		]
	}
}
```

| Setting | Meaning |
|---|---|
| `code` | Name of the point. Required, and unique in the bag. |
| `categories` | What fits. See the [list of categories](custom-addons.md#categories). |
| `mirror` | Axes to flip the addon's own offset and rotation on, for points on the right: `x` for pouches, `z` for tool straps. The model itself is not mirrored. |
| `tags` | Words addons can react to. Use `left` and `right` on the sides, and `hanging` where sacks should hang by a rope. |
| `placed`, `worn` | Extra transform for the addon on this point, in one view. |
| `virtual`, `slots` | Makes one point out of several. See below. |
| `hitbox` | `[x1, y1, z1, x2, y2, z2]` in blocks, used when the shape has no marker. Prefer markers: a hitbox does not follow the worn bag. |

> [!CAUTION]
> Do not rename, remove or reorder points after a release. Addons are saved under the point's `code`, and items in
> their slots by the order of the points. Players would lose addons, or find items in the wrong one. Add new points at
> the end.

**One addon across several points.** A `virtual` point covers the points in `slots`. Players reach it by clicking any
of them, and it is only free while all of them are. The two front pouch points of the standard backpack take a wide
pouch this way:

```json
{ "code": "front_span", "virtual": true, "slots": [ "front_left_pouch", "front_right_pouch" ], "categories": [ "widepouch" ] }
```

It needs its own marker, here `slot_front_span`.

## 3. Mark the points in the shape

For every point, add an element named `slot_` plus its `code` to the bag's shape, without any faces so that it stays
invisible:

```json
{
	"name": "slot_left_pouch",
	"from": [ -3, 0.5, 0.25 ],
	"to": [ 0, 3.5, 3.25 ],
	"rotationOrigin": [ -1.5, 0.5, 1.75 ],
	"rotationY": -90,
	"faces": {}
}
```

- **The box** is what players aim at. Keep boxes from covering each other.
- **`rotationOrigin`** is where the addon's [origin](custom-addons.md#position-it) goes, which is its bottom centre by
  default. Put it at the middle of the box's floor.
- **The rotation** turns the addon. Its front (`+z`) should point away from the bag: `-90` on `y` for the left side,
  `90` for the right, nothing for the front.
- **Tool straps** are different: they run along their own `x` axis, which has to point up. Use `"rotationZ": 90` on the
  left side, and `"rotationY": 180, "rotationZ": 90` on the right. `rotationY` turns the strap towards the front: the
  standard backpack uses `45` and `135` for its front corners. Put `rotationOrigin` on the side of the bag, in the middle
  of the strap.
- Make the markers children of the bag's main element, so that they move with it.

The bag's own front must face `+z` (south), with the straps at `-z`. Stand it on the floor, in the middle of the block.

## 4. Make the worn shape

The worn bag has its own shape file: the same model with the same markers, moved onto the player's back.

1. Set `"rotationOrigin": [ 8, 0, 8 ]` on the main element. The next steps turn the bag around that spot, so another
   value puts it somewhere else on the player.
2. Copy the shape. The example has
   [`canvaspack.json`](example/modularbackpacksexample/assets/modularbackpacksexample/shapes/item/canvaspack.json) and
   [`canvaspack-worn.json`](example/modularbackpacksexample/assets/modularbackpacksexample/shapes/item/canvaspack-worn.json).
3. In the copy, change only the main element:

   ```json
   "stepParentName": "UpperTorso",
   "rotationX": -90,
   "rotationY": 83,
   "rotationZ": 90
   ```

4. Add `[0.2754, -3.6928, -4.894]` to its `from`, `to` and `rotationOrigin`. The standard backpack and the example use
   that offset. The other elements are children and move with it.
5. Point the item at it:

   ```json
   "attributes": {
   	"attachableToEntity": {
   		"categoryCode": "backpack",
   		"attachedShape": { "base": "modularbackpacksexample:item/canvaspack-worn" }
   	}
   }
   ```

If you change a marker in one file, change it in the other. A point missing from the worn shape is skipped with a
warning in the log, and its addon is not drawn on the player.

Set the textures in both shape files, with their domain (`game:block/...`). The worn bag does not use `textures` from the
item.

## 5. Register the placed block

A placed bag is the block `immersivemodularbackpacks:backpack-placed-<type>`. Add your `type` to it with a patch, along
with the box of the bag's body in blocks. From
[`placed-backpack.json`](example/modularbackpacksexample/assets/modularbackpacksexample/patches/placed-backpack.json):

```json
[
	{
		"op": "add",
		"path": "/variantgroups/0/states/-",
		"value": "examplecanvas",
		"file": "immersivemodularbackpacks:blocktypes/backpack-placed.json"
	},
	{
		"op": "add",
		"path": "/selectionboxByType/*-examplecanvas",
		"value": { "x1": 0.31, "y1": 0, "z1": 0.36, "x2": 0.69, "y2": 0.52, "z2": 0.6 },
		"file": "immersivemodularbackpacks:blocktypes/backpack-placed.json"
	},
	{
		"op": "add",
		"path": "/collisionboxByType/*-examplecanvas",
		"value": { "x1": 0.31, "y1": 0, "z1": 0.36, "x2": 0.69, "y2": 0.52, "z2": 0.6 },
		"file": "immersivemodularbackpacks:blocktypes/backpack-placed.json"
	}
]
```

Without the first patch, the bag cannot be placed, so no addon can be attached. You need no block of your own: the
placed bag is drawn from the item's shape.

In `modinfo.json`, add `"immersivemodularbackpacks": "2.0.0"` to `dependencies`.

## 6. Test it

1. Place the bag with **Shift + right-click** on the ground.
2. Attach something to every point with **Shift + right-click**.
3. Open it with **Ctrl + right-click**. It should show the bag's own slots and those of its addons.
4. Pick it up with **right-click**, wear it, and look at it in third person (**F5**).
5. Open its handbook page: it shows the bag with all its points and what fits them.
6. Search `client-main.log` and `server-main.log` for `Skipping attachment point`. The line says why.

| Problem | Check |
|---|---|
| It lies on the ground like a normal item, or cannot be placed | `ImmersiveBackpackPlacement` is first, and the `type` patch from step 5. |
| The bag is not drawn on the player | `attachableToEntity` from step 4, and errors about the shape in `client-main.log`. |
| The bag floats next to the player | The main element's `rotationOrigin` and offset from step 4. |
| Addons are drawn on the ground but not on the player | The markers in the worn shape. |
| An addon faces the wrong way | The rotation of its marker. |
| An addon is off on the right side only | `mirror` on the point. |
