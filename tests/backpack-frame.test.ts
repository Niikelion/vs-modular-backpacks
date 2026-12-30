/** The backpack frame, end to end: craftable parts exist, every point takes its addon, and cargo survives pick-up. */
import { test, before, after, describe } from "node:test";
import { strict as assert } from "node:assert";
import { openWorld, type VsWorld } from "vsmcp-server/testkit";
import { MOD_PATHS, DATA_PATH, attach, attachedAt, cargoSlots, holdOnly, pickUp, placeBag, shiftUseAt, itemsIn } from "./support/bag.js";

const MOD = "immersivemodularbackpacks";
const PACKS: Record<string, number> = { reed: 3, linen: 4, fur: 4, leather: 5, sturdy: 6, crate: 10, firewood: 6 };
const LARGE_PACKS: Record<string, number> = { reed: 8, linen: 10, leather: 12, sturdy: 15, crate: 22 };

let world: VsWorld;
before(async () => {
  world = await openWorld({ modPaths: MOD_PATHS, dataPath: DATA_PATH, timeoutMs: 180_000 });
}, { timeout: 200_000 });
after(async () => { await world?.close(); }, { timeout: 60_000 });

const placeFrame = () => placeBag(world, `${MOD}:backpack-frame`, "backpack-placed-frame");

describe("backpack frame", () => {
  // /clearinv leaves the crafting grid alone.
  async function emptyGrid() {
    const { slots } = await world.act<any>("get_inventory", { inv: "craftinggrid" });
    for (const { slot, empty } of slots.slice(0, 9))
      if (!empty) await world.act("move_item", { from: { inv: "craftinggrid", slot }, to: { inv: "hotbar", slot } });
    await world.wait(5);
  }

  /** Lays out a grid like the recipe JSON ("SRS,S_S") from the given items; returns how to read the output slot. */
  async function lay(grid: string, items: Record<string, [code: string, quantity: number]>) {
    await emptyGrid();
    await world.command("/clearinv");
    await world.wait(8);
    const cells = grid.split(",").flatMap((row, y) => [...row].map((key, x) => ({ key, slot: y * 3 + x }))).filter((c) => c.key !== "_");
    for (const [key, [code, quantity]] of Object.entries(items))
      await world.give(`game:${code}`, quantity * cells.filter((c) => c.key === key).length);
    await world.wait(10);
    const { slots } = await world.act<any>("get_inventory", { inv: "hotbar" });
    for (const { key, slot } of cells) {
      const [code, quantity] = items[key];
      const from = { inv: "hotbar", slot: slots.find((s: any) => s.code === `game:${code}`).slot };
      await world.act("move_item", { from, to: { inv: "craftinggrid", slot }, quantity });
      await world.wait(3); // let the server confirm, or the next move starts from a stale stack
    }
    await world.wait(5);
    return async () => (await world.act<any>("get_inventory", { inv: "craftinggrid" })).slots[9].code ?? null;
  }

  async function crafts(output: string, grid: string, items: Record<string, [string, number]>) {
    const result = await lay(grid, items);
    await world.waitFor(`${output} to be offered`, async () => (await result()) === `${MOD}:${output}`);
    await world.act("move_item", { from: { inv: "craftinggrid", slot: 9 }, to: { inv: "hotbar", slot: 9 } });
    await world.wait(10);
    await world.expectItem(output);
    assert.ok((await world.act<any>("get_inventory", { inv: "craftinggrid" })).slots.every((s: any) => s.empty), "grid left over");
    for (const [code] of Object.values(items)) assert.equal(await world.itemCount(`game:${code}`), 0, `${code} left over`);
  }

  for (const cord of ["rope", "flaxtwine"])
    test(`the frame crafts from 18 sticks and 4 ${cord}, and not from less`, async () => {
      await crafts("backpack-frame", "SRS,S_S,SRS", { S: ["stick", 3], R: [cord, 2] });
      assert.equal(await (await lay("SRS,S_S,SRS", { S: ["stick", 2], R: [cord, 2] }))(), null);
      await emptyGrid();
    });

  for (const [output, grid, items] of [
    ["pack-reed", "CRC,CCC", { C: ["cattailtops", 2], R: ["rope", 1] }],
    ["pack-reed", "CRC,CCC", { C: ["papyrustops", 2], R: ["rope", 1] }],
    ["pack-linen", "LLL,T_T", { T: ["flaxtwine", 1], L: ["linen-normal-down", 1] }],
    ["pack-fur", "CRC,CPC", { C: ["cattailtops", 2], R: ["rope", 1], P: ["hide-pelt-small", 3] }],
    ["pack-fur", "CRC,CPC", { C: ["cattailtops", 2], R: ["rope", 1], P: ["hide-pelt-medium", 1] }],
    ["pack-fur", "CRC,CPC", { C: ["cattailtops", 2], R: ["rope", 1], P: ["hide-pelt-large", 1] }],
    ["pack-leather", "LTL,LLL", { L: ["leather-normal-plain", 1], T: ["flaxtwine", 1] }],
    ["pack-sturdy", "LNL,LLL", { L: ["leather-sturdy-plain", 1], N: ["linen-normal-down", 1] }],
    ["pack-crate", "PNP,PPP", { P: ["plank-oak", 2], N: ["metalnailsandstrips-copper", 1] }],
    ["largepack-reed", "XBX,X_X,XBX", { X: ["cattailtops", 4], B: ["rope", 1] }],
    ["largepack-linen", "XBX,X_X,XBX", { X: ["linen-normal-down", 1], B: ["flaxtwine", 2] }],
    ["largepack-leather", "XBX,X_X,XBX", { X: ["leather-normal-plain", 2], B: ["flaxtwine", 1] }],
    ["largepack-sturdy", "XBX,X_X,XBX", { X: ["leather-sturdy-plain", 2], B: ["linen-normal-down", 1] }],
    ["largepack-crate", "XBX,X_X,XBX", { X: ["plank-oak", 4], B: ["metalnailsandstrips-copper", 1] }],
    ["widepouch", "LLL,T_T,LLL", { L: ["leather-sturdy-plain", 1], T: ["linen-normal-down", 1] }],
    ["pack-firewood", "RR", { R: ["rope", 1] }],
  ] as [string, string, Record<string, [string, number]>][])
    test(`${output} crafts from ${Object.values(items).map(([code]) => code).join(", ")}`, () => crafts(output, grid, items));

  for (const [type, slots] of Object.entries(PACKS)) {
    test(`pack-${type} attaches and adds ${slots} slots`, async () => {
      const pos = await placeFrame();
      await attach(world, pos, "middle_pack", `${MOD}:pack-${type}`);
      await world.waitFor("cargo to grow", async () => (await cargoSlots(world, pos)) === slots);
    });
  }

  for (const [type, slots] of Object.entries(LARGE_PACKS)) {
    test(`largepack-${type} takes two shelves and adds ${slots} slots`, async () => {
      const pos = await placeFrame();
      await attach(world, pos, "lower_span", `${MOD}:largepack-${type}`, { at: "lower_pack" });
      await world.waitFor("cargo to grow", async () => (await cargoSlots(world, pos)) === slots);
    });
  }

  test("a large pack takes the upper two shelves when the lowest is taken, and blocks both", async () => {
    const pos = await placeFrame();
    await attach(world, pos, "lower_pack", `${MOD}:pack-reed`);
    await attach(world, pos, "upper_span", `${MOD}:largepack-crate`, { at: "middle_pack" });
    await holdOnly(world, `${MOD}:pack-reed`);
    await shiftUseAt(world, pos, "upper_pack");
    await world.waitFor("the large pack to come off", async () => (await attachedAt(world, pos, "upper_span")) === null);
    assert.equal(await attachedAt(world, pos, "upper_pack"), null);
  });

  for (const [bag, block, left, right] of [
    ["game:backpack-normal", "backpack-placed-normal", "front_left_pouch", "front_right_pouch"],
    ["game:backpack-sturdy", "backpack-placed-sturdy", "lower_front_left", "lower_front_right"],
  ])
    test(`the wide sturdy pouch spans both front points of ${bag}`, async () => {
      const pos = await placeBag(world, bag, block);
      const before = await cargoSlots(world, pos);
      await attach(world, pos, "front_span", `${MOD}:widepouch`, { at: right });
      await world.waitFor("cargo to grow", async () => (await cargoSlots(world, pos)) === before + 12);
      await holdOnly(world, `${MOD}:pouch-normal`);
      await shiftUseAt(world, pos, left);
      await world.waitFor("the wide pouch to come off", async () => (await attachedAt(world, pos, "front_span")) === null);
    });

  for (const code of ["game:lantern-large-up", "game:linensack", "game:miningbag", "game:miningbagsturdy"])
    test(`a frame side takes ${code}`, async () => {
      await attach(world, await placeFrame(), "left_pouch", code);
    });

  test("every point takes its addon, and all of it survives pick-up", async () => {
    const pos = await placeFrame();
    const loadout: [string, string][] = [
      ["lower_pack", `${MOD}:pack-crate`], ["middle_pack", `${MOD}:pack-leather`], ["upper_pack", `${MOD}:pack-reed`],
      ["left_pouch", `${MOD}:pouch-normal`], ["right_pouch", "game:linensack"],
      ["left_strap", `${MOD}:toolstrap`], ["right_strap", `${MOD}:toolstrap`],
      ["bedroll", "game:bed-hay-head-north"],
    ];
    for (const [point, code] of loadout) await attach(world, pos, point, code);

    const drop = (await world.inspectBlock(pos)).entity!.attributes!.placed_addons;
    assert.deepEqual(Object.keys(drop).sort(), loadout.map(([point]) => point).sort());

    await pickUp(world, pos);
    await world.expectItem("backpack-frame");
  });

  test("the bundle takes one kind of goods at a time", async () => {
    const put = async (code: string, slot: number) => {
      await world.give(`game:${code}`, 1);
      await world.wait(8);
      const { slots } = await world.act<any>("get_inventory", { inv: "hotbar" });
      const from = slots.find((s: any) => s.code === `game:${code}`)?.slot;
      if (from === undefined) return; // it merged into the bundle by itself
      await world.act("move_item", { from: { inv: "hotbar", slot: from }, to: { inv: "backpack", slot } }).catch(() => {});
      await world.wait(8);
    };
    // 0-3 are the bag slots, 4-9 the bundle's.
    for (const [first, sameKind, other] of [
      ["firewood", "agedfirewood", "stick"], ["stick", null, "firewood"],
      ["cloth-red", "cloth-plain", "bone"], ["bone", "bone-tiny", "cloth-red"],
    ] as const) {
      await world.command("/clearinv");
      await world.wait(8);
      await world.give(`${MOD}:pack-firewood`, 1);
      await world.wait(8);
      await put("flaxfibers", 4);
      assert.equal(await itemsIn(world, "backpack", "game:flaxfibers"), 0, "flax fibers");
      await put(first, 9);
      assert.equal(await itemsIn(world, "backpack", `game:${first}`), 1, first);
      await put(other, 5);
      assert.equal(await itemsIn(world, "backpack", `game:${other}`), 0, `${other} beside ${first}`);
      if (!sameKind) continue;
      await put(sameKind, 6);
      assert.ok(await itemsIn(world, "backpack", `game:${sameKind}`) > 0, `${sameKind} beside ${first}`);
      assert.equal(await itemsIn(world, "backpack", "game:"), 2);
    }
  });

  test("a pack crate holds one kind of item at a time", async () => {
    await world.command("/clearinv");
    await world.wait(8);
    await world.give(`${MOD}:pack-crate`, 1);
    await world.wait(8);
    const put = async (from: { inv: string; slot: number }, slot: number, quantity?: number) => {
      await world.act("move_item", { from, to: { inv: "backpack", slot }, quantity }).catch(() => {});
      await world.wait(8);
    };
    // 0-3 are the bag slots, 4 onwards the crate's. Whatever is given merges into the crate when it fits.
    await world.give("game:firewood", 2);
    await world.wait(8);
    await put({ inv: "hotbar", slot: await world.selectItem("firewood") }, 5);
    await put({ inv: "backpack", slot: 5 }, 7, 1);
    assert.equal(await itemsIn(world, "backpack", "game:firewood"), 2, "firewood in two slots");
    await world.give("game:stick", 1);
    await world.wait(8);
    await put({ inv: "hotbar", slot: await world.selectItem("stick") }, 6);
    assert.equal(await itemsIn(world, "backpack", "game:stick"), 0, "a stick beside firewood");
  });

  // One window per game run: the bridge sends no mouse-up event, which vanilla waits for before the next one.
  test("a bundle on the ground keeps its cargo right while it changes look", async () => {
    const facing = async () => {
      const at = await placeBag(world, `${MOD}:pack-firewood`, "groundstorage");
      await world.command("/clearinv");
      await world.wait(8);
      await world.look({ x: at.x + 0.5, y: at.y + 0.1, z: at.z + 0.5 }, { track: true });
      return at;
    };
    await facing();
    await world.wait(4);
    await world.use();
    await world.act("look_stop");
    await world.waitFor("a plain click to pick it up", async () => await itemsIn(world, "backpack", "pack-firewood") === 1);

    await facing();
    await world.wait(4);
    await world.act("use", { ctrl: true });
    await world.act("look_stop");
    const window = await world.waitFor("the bundle window", async () => {
      const { inventories } = await world.act<{ inventories: { id: string }[] }>("list_inventories");
      return inventories.find((i) => i.id.includes("blockcontainedbag"))?.id ?? false;
    });
    const move = async (from: { inv: string; slot: number }, to: { inv: string; slot: number }) => {
      await world.act("move_item", { from, to });
      await world.wait(15); // long enough for the look to sync
    };

    await world.give("game:firewood", 6);
    await world.wait(8);
    const slot = (await world.selectItem("firewood")) as number;
    await move({ inv: "hotbar", slot }, { inv: window, slot: 1 });
    assert.equal((await world.slot(window, 1))?.quantity, 6);
    await move({ inv: window, slot: 1 }, { inv: window, slot: 3 });
    assert.equal((await world.slot(window, 3))?.quantity, 6);
    assert.equal(await itemsIn(world, window, "game:firewood"), 1);
    await move({ inv: window, slot: 3 }, { inv: "hotbar", slot: 8 });
    assert.equal(await itemsIn(world, window, "game:firewood"), 0);
    assert.equal((await world.slot("hotbar", 8))?.quantity, 6);

    // Emptied, it takes another kind, and only that one.
    await world.give("game:cloth-red", 2);
    await world.wait(8);
    await move({ inv: "hotbar", slot: (await world.selectItem("cloth-red")) as number }, { inv: window, slot: 5 });
    assert.equal((await world.slot(window, 5))?.quantity, 2);
    await move({ inv: "hotbar", slot: 8 }, { inv: window, slot: 0 }).catch(() => {});
    assert.equal(await itemsIn(world, window, "game:firewood"), 0);
  });

  test("a pack point refuses a pouch", async () => {
    const pos = await placeFrame();
    await holdOnly(world, `${MOD}:pouch-normal`);
    await shiftUseAt(world, pos, "lower_pack");
    await world.wait(20);
    assert.equal(await attachedAt(world, pos, "lower_pack"), null);
  });
});
