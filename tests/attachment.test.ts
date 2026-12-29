/**
 * The mod's central gesture, driven end to end: shift + right-click on an attachment point box.
 *
 * This goes through the real input path, so OnPlayerRightClick and everything under it runs exactly as it
 * would for a player — unlike writing the `placed_addons` tree directly, which is what earlier verification
 * rounds had to settle for and which tests the data path rather than the interaction.
 *
 *   cd tests && npm install && npm test
 */
import { test, before, after, describe } from "node:test";
import { strict as assert } from "node:assert";
import { openWorld, type Vec3, type VsWorld } from "vsmcp-server/testkit";
import {
  type BagPoint, MOD_PATHS, DATA_PATH, aimAt, attach, attachedAt, cargoSlots, giveToHand, inspectBlock, openCargo, placeBag as placeOn,
  pointAt,
} from "./support/bag.js";

const BACKPACK = "game:backpack-normal";
const STURDY_BACKPACK = "game:backpack-sturdy";
const POUCH = "immersivemodularbackpacks:pouch-normal";
const BEDROLL = "game:bed-hay-head-north";

let world: VsWorld;

before(async () => {
  world = await openWorld({ modPaths: MOD_PATHS, dataPath: DATA_PATH, timeoutMs: 180_000 });
}, { timeout: 200_000 });

after(async () => {
  await world?.close();
}, { timeout: 60_000 });

/** Place a bag on the arena floor and return where it landed. */
async function placeBag(
  arena: Awaited<ReturnType<VsWorld["arena"]>>,
  bag = BACKPACK,
  placed = "backpack-placed-normal",
) {
  const ground = arena.at(2, 0, 0);
  const bagPos = arena.at(2, 1, 0);

  await world.act("look_stop");
  await giveToHand(world, bag);
  await world.look(arena.topOf(ground));
  await world.use({ shift: true });
  await world.waitForBlock(bagPos, placed);

  return bagPos;
}

/** Aim at a point so that the click lands on it: the point boxes overlap each other and the bag's body box. */
async function aimAtPoint(bagPos: Vec3, code: string) {
  const point = await pointAt(world, bagPos, code);
  await aimAt(world, bagPos, code, (bag) => bag.points.find((p: BagPoint) => p.code === code), { crouched: true });
  return point;
}

describe("attaching addons to a placed backpack", () => {
  test("shift + right-click on a pouch point attaches the pouch", async () => {
    const arena = await world.arena();
    const bagPos = await placeBag(arena);

    assert.equal(await attachedAt(world, bagPos, "left_pouch"), null, "left_pouch should start empty");

    await giveToHand(world, POUCH);
    await aimAtPoint(bagPos, "left_pouch");
    await world.use({ shift: true });

    const attached = await world.waitFor("the pouch to attach to left_pouch", async () => {
      const code = await attachedAt(world, bagPos, "left_pouch");
      return code?.includes("pouch-normal") ? code : false;
    });
    assert.match(attached, /pouch-normal/);
  });

  test("a point that doesn't accept the category refuses the pouch", async () => {
    const arena = await world.arena();
    const bagPos = await placeBag(arena);

    await giveToHand(world, POUCH);
    const lantern = await aimAtPoint(bagPos, "lantern");
    assert.ok(!lantern.categories.includes("pouch"), "precondition: lantern must not accept pouches");

    await world.use({ shift: true });
    await world.wait(20);

    assert.equal(
      await attachedAt(world, bagPos, "lantern"),
      null,
      "lantern point accepted a pouch it should have rejected",
    );

    // The gesture is consumed either way, so the pouch must still be in hand rather than placed as a block.
    await world.expectItem("pouch-normal");
  });

  test("attaching a pouch adds its cargo slots to the bag", async () => {
    const arena = await world.arena();
    const bagPos = await placeBag(arena);

    const baseline = await cargoSlots(world, bagPos);

    await giveToHand(world, POUCH);
    await aimAtPoint(bagPos, "left_pouch");
    await world.use({ shift: true });

    const grown = await world.waitFor("the bag's cargo to grow", async () => {
      const slots = await cargoSlots(world, bagPos);
      return slots > baseline ? slots : false;
    });
    assert.equal(grown, baseline + 3, "pouch-normal contributes 3 slots");
  });

  test("a member box attaches and detaches a spanning virtual addon", async () => {
    const arena = await world.arena();
    const bagPos = await placeBag(arena, STURDY_BACKPACK, "backpack-placed-sturdy");

    await giveToHand(world, BEDROLL);
    await aimAtPoint(bagPos, "lower_front_left");
    await world.use({ shift: true });

    const attached = await world.waitFor("the bedroll to attach to front_span", async () => {
      const code = await attachedAt(world, bagPos, "front_span");
      return code?.includes("bed-hay") ? code : false;
    });
    assert.match(attached, /bed-hay/);
    assert.equal(await attachedAt(world, bagPos, "lower_front_left"), null);
    assert.equal(await attachedAt(world, bagPos, "lower_front_right"), null);

    await aimAtPoint(bagPos, "lower_front_right");
    await world.use({ shift: true });
    await world.waitFor("the member box to detach front_span", async () =>
      (await attachedAt(world, bagPos, "front_span")) === null,
    );
  });

  test("two crates on a frame each keep to their own kind of item", async () => {
    const pos = await placeOn(world, "immersivemodularbackpacks:backpack-frame", "backpack-placed-frame");
    for (const point of ["lower_pack", "upper_pack"]) await attach(world, pos, point, "immersivemodularbackpacks:pack-crate");
    await world.command("/clearinv");
    await world.wait(8);
    const window = await openCargo(world, pos, "lower_pack");
    // Slots 0-9 belong to the lower crate, 10-19 to the upper one.
    for (const [code, slot, fits] of [
      ["firewood", 0, true], ["stick", 1, false], ["stick", 10, true], ["firewood", 11, false], ["firewood", 1, true],
    ] as const) {
      await world.command("/clearinv");
      await world.wait(8);
      await world.give(`game:${code}`, 1);
      await world.wait(8);
      const from = { inv: "hotbar", slot: await world.selectItem(code) };
      await world.act("move_item", { from, to: { inv: window, slot } }).catch(() => {});
      await world.wait(15);
      const stored = (await inspectBlock(world, pos)).container?.slots.find((s) => s.slot === slot)?.stack?.code ?? null;
      assert.equal(stored, fits ? `game:${code}` : null, `${code} in slot ${slot}`);
    }
  });
});
