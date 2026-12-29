# Modding guides

How to make your own addons and backpacks for Modular Backpacks 2.0.

> [!WARNING]
> **The core attachment API is moving to a separate utility mod in the near future.** These guides describe 2.0.
> After the move, expect to update your mod: C# addons will have to reference and depend on the new mod, and JSON
> settings may change too. Check the [changelog](../CHANGELOG.md) before you update.

| I want to... | Guide | Needs C# |
|---|---|---|
| make an existing item fit a backpack | [Custom addons](custom-addons.md#make-an-existing-item-fit) | no |
| make a new pouch, pack or tool holder | [Custom addons](custom-addons.md#make-a-new-addon) | no |
| make a new backpack | [Custom backpacks](custom-backpacks.md) | no |
| make an addon with its own behaviour | [Addons in C#](code-addons.md) | yes |

[`example/modularbackpacksexample`](example/modularbackpacksexample) is a small working mod with one addon and one
backpack, and the guides refer to it. To try it, copy that folder into your `Mods` folder next to Modular Backpacks.

<img src="example.png" alt="The example backpack worn, with a pouch, a lantern and a food hook" width="320" />

*The example backpack with a pouch, a lantern and the food hook from the C# guide.*

## Words used here

- **Bag**: a backpack that takes addons.
- **Addon**: an item or block attached to a bag.
- **Point**: a place on a bag where one addon goes.
- **Category**: a word that says what fits where. An addon has categories, a point accepts categories, and the addon
  fits when they share one.
- **Marker**: an element in the bag's shape, named `slot_<point code>`, that says where the point is.
