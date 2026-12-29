/** The rest of 2.0, played for real: shared slots, lights, shields, tool carriers and cargo that must never dupe. */
import { test, before, after, describe } from "node:test";
import { strict as assert } from "node:assert";
import { openWorld, type Vec3, type VsWorld } from "vsmcp-server/testkit";
import {
  MOD_PATHS, DATA_PATH, aimAt, attach, attachedAt, cargoSlots, holdOnly, inspectBlock, itemsIn, nestedAt, openCargo, pickUp, placeBag, shiftUseAt,
  takeInHand, useNested,
} from "./support/bag.js";

const MOD = "immersivemodularbackpacks";
const BEDROLL = "game:bed-hay-head-north";
const SACK = "game:linensack";
const LANTERN = { material: "copper", lining: "plain", glass: "quartz" };

let world: VsWorld;
let cursor = 0;
before(async () => {
  world = await openWorld({ modPaths: MOD_PATHS, dataPath: DATA_PATH, timeoutMs: 180_000 });
  cursor = await world.logCursor();
}, { timeout: 200_000 });
after(async () => { await world?.close(); }, { timeout: 60_000 });

const normal = () => placeBag(world, "game:backpack-normal", "backpack-placed-normal");
const sturdy = () => placeBag(world, "game:backpack-sturdy", "backpack-placed-sturdy");

/** Item code → count over the bag's cargo. */
async function cargo(pos: Vec3): Promise<Record<string, number>> {
  const counts: Record<string, number> = {};
  for (const { stack } of (await inspectBlock(world, pos)).container?.slots ?? [])
    if (stack) counts[stack.code] = (counts[stack.code] ?? 0) + (stack.quantity ?? stack.stackSize ?? 1);
  return counts;
}

describe("slots shared by a wide addon", () => {
  test("a bedroll is refused while one of its two slots is taken", async () => {
    const pos = await sturdy();
    await attach(world, pos, "lower_front_left", `${MOD}:pouch-normal`);
    await holdOnly(world, BEDROLL);
    await shiftUseAt(world, pos, "lower_front_right");
    await world.wait(20);
    assert.equal(await attachedAt(world, pos, "front_span"), null);
  });

  test("a pouch click on a bedroll takes the bedroll off instead of overlapping it", async () => {
    const pos = await sturdy();
    await attach(world, pos, "front_span", BEDROLL, { at: "lower_front_left" });
    await holdOnly(world, `${MOD}:pouch-normal`);
    await shiftUseAt(world, pos, "lower_front_right");
    await world.waitFor("the bedroll to come off", async () => (await attachedAt(world, pos, "front_span")) === null);
    assert.equal(await attachedAt(world, pos, "lower_front_right"), null);
  });

  test("two sacks sit side by side and bring their slots", async () => {
    const pos = await sturdy();
    const empty = await cargoSlots(world, pos);
    await attach(world, pos, "lower_front_left", SACK);
    await attach(world, pos, "lower_front_right", SACK);
    assert.ok(await cargoSlots(world, pos) > empty);
  });

  test("the top point takes a bedroll or a tool strap", async () => {
    const pos = await sturdy();
    await attach(world, pos, "toolstrap_top", BEDROLL);
    await attach(world, await sturdy(), "toolstrap_top", `${MOD}:toolstrap`);
  });
});

// The engine repeats a held click every 0.25s unless the block claims it.
test("a long click attaches once instead of taking the addon off again", async () => {
  const pos = await normal();
  await holdOnly(world, `${MOD}:toolstrap`);
  await aimAt(world, pos, "right_strap", (bag) => bag.points.find((p: any) => p.code === "right_strap"),
    { crouched: true });
  for (const expected of [`${MOD}:toolstrap`, null]) {
    await world.act("use", { shift: true, mode: "hold", holdMs: 1200 });
    await world.wait(10);
    assert.equal(await attachedAt(world, pos, "right_strap"), expected);
  }
  await world.act("look_stop");
});

describe("lights and shields", () => {
  test("a lantern lights the bag's surroundings and keeps its metal", async () => {
    const pos = await normal();
    await attach(world, pos, "lantern", "game:lantern-large-up", { attributes: LANTERN });
    const addon = (await inspectBlock(world, pos)).entity!.attributes.placed_addons.lantern;
    assert.match(JSON.stringify(addon), /copper/);
    await pickUp(world, pos);
    await world.expectItem("backpack-normal");
  });

  for (const [shield, attributes] of [
    ["game:shield-crude", undefined],
    ["game:shield-woodmetal", { metal: "iron", wood: "oak", deco: "none" }],
  ] as const)
    test(`${shield} hangs on the lantern point`, async () => {
      await attach(world, await normal(), "lantern", shield, { attributes });
    });
});

describe("tool carriers", () => {
  for (const [carrier, tool, slots] of [
    ["toolstrap", "game:pickaxe-copper", ["tool_0"]],
    ["toolroll", "game:hammer-copper", ["tool_0", "tool_1"]],
  ] as [string, string, string[]][])
    for (const [bag, side] of [[normal, "left_strap"], [normal, "right_strap"], [sturdy, "toolstrap_right"]] as const)
      test(`${carrier} on ${side} of ${bag.name} holds and returns its tools`, async () => {
        const pos = await bag();
        await attach(world, pos, side, `${MOD}:${carrier}`);
        for (const slot of slots) {
          await holdOnly(world, tool);
          await useNested(world, pos, side, slot);
          assert.equal(await nestedAt(world, pos, side, slot), tool);
        }
        assert.equal((await cargo(pos))[tool], slots.length, "tools live in the bag's cargo");
        await world.command("/clearinv");
        await world.wait(8);
        await useNested(world, pos, side, slots[0]);
        assert.equal(await nestedAt(world, pos, side, slots[0]), null);
        await world.expectItem(tool.split(":")[1]);
      });

  test("a tool roll refuses a long tool, a tool strap refuses a short one", async () => {
    const pos = await normal();
    await attach(world, pos, "left_strap", `${MOD}:toolroll`);
    await attach(world, pos, "right_strap", `${MOD}:toolstrap`);
    await holdOnly(world, "game:pickaxe-copper");
    await useNested(world, pos, "left_strap", "tool_0");
    await holdOnly(world, "game:hammer-copper");
    await useNested(world, pos, "right_strap", "tool_0");
    assert.deepEqual(await cargo(pos), {});
  });

  test("tools ride along when the bag is picked up", async () => {
    const pos = await normal();
    await attach(world, pos, "left_strap", `${MOD}:toolroll`);
    await holdOnly(world, "game:saw-copper");
    await useNested(world, pos, "left_strap", "tool_1");
    await pickUp(world, pos);
    // Vanilla only lets a filled bag sit in a bag slot, so it goes straight onto the player's back.
    await world.waitFor("the worn bag to hold the saw", async () => await itemsIn(world, "backpack", "saw-copper") === 1);
  });
});

describe("cargo", () => {
  test("a bag keeps other mods' data when it is placed and picked up", async () => {
    const pos = await placeBag(world, "game:backpack-normal", "backpack-placed-normal", { othermodLabel: "Ore bag" });
    await attach(world, pos, "left_pouch", `${MOD}:pouch-normal`);
    await pickUp(world, pos);
    await world.waitFor("the bag to come back with its label", async () => {
      for (const inv of ["hotbar", "backpack"]) {
        const { slots } = await world.act<{ slots: any[] }>("get_inventory", { inv });
        const bag = slots.find((s) => s.code === "game:backpack-normal");
        if (bag) return bag.attributes?.othermodLabel === "Ore bag" && !!bag.attributes?.placed_addons;
      }
      return false;
    });
  });

  test("an addon keeps its contents when taken off, and other addons keep theirs", async () => {
    const pos = await normal();
    await attach(world, pos, "left_strap", `${MOD}:toolstrap`);
    await holdOnly(world, "game:pickaxe-copper");
    await useNested(world, pos, "left_strap", "tool_0");
    await attach(world, pos, "right_strap", `${MOD}:toolroll`);
    await holdOnly(world, "game:hammer-copper");
    await useNested(world, pos, "right_strap", "tool_1");
    assert.deepEqual(await cargo(pos), { "game:pickaxe-copper": 1, "game:hammer-copper": 1 });

    await world.command("/clearinv");
    await world.wait(8);
    await shiftUseAt(world, pos, "left_strap");
    await world.waitFor("the strap to come off", async () => (await attachedAt(world, pos, "left_strap")) === null);
    assert.deepEqual(await cargo(pos), { "game:hammer-copper": 1 });
    assert.equal(await nestedAt(world, pos, "right_strap", "tool_1"), "game:hammer-copper");
    await world.waitFor("the strap to still hold the pickaxe", async () => await itemsIn(world, "backpack", "pickaxe-copper") === 1);
  });

  test("changing addons with the cargo open neither loses nor copies items", async () => {
    const pos = await normal();
    await world.command("/clearinv");
    await world.wait(8);
    const before = await openCargo(world, pos, "left_pouch");
    await world.give("game:stick", 5);
    await world.wait(8);
    const slot = await world.selectItem("stick");
    await world.act("move_item", { from: { inv: "hotbar", slot }, to: { inv: before, slot: 0 } });
    await world.waitFor("the sticks to arrive", async () => (await cargo(pos))["game:stick"] === 5);

    await world.give(`${MOD}:pouch-normal`, 1);
    await world.wait(8);
    await takeInHand(world, "pouch-normal");
    await shiftUseAt(world, pos, "left_pouch");
    await world.waitFor("the pouch to attach", async () => (await attachedAt(world, pos, "left_pouch")) !== null);
    assert.equal((await cargo(pos))["game:stick"], 5);

    // The window that was already open must show the live cargo, and taking from it must empty the bag.
    const window = await world.act<{ slots: unknown[] }>("get_inventory", { inv: before });
    assert.equal(window.slots.length, await cargoSlots(world, pos));
    await world.act("move_item", { from: { inv: before, slot: 0 }, to: { inv: "hotbar", slot: 8 } });
    await world.waitFor("the bag to be empty", async () => Object.keys(await cargo(pos)).length === 0);
    assert.equal((await world.slot("hotbar", 8))?.quantity, 5);
  });
});

test("nothing logged an error along the way", async () => { await world.expectNoErrors(cursor); });
