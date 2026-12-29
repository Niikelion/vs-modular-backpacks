/** The example mod of the modding guides (guides/example), so that the guides keep telling the truth. */
import path from "node:path";
import { fileURLToPath } from "node:url";
import { test, before, after, describe } from "node:test";
import { strict as assert } from "node:assert";
import { openWorld, type VsWorld } from "vsmcp-server/testkit";
import { MOD_PATHS, DATA_PATH, attach, cargoSlots, itemsIn, pickUp, placeBag } from "./support/bag.js";

const EXAMPLES = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..", "guides", "example");
const BAG = "modularbackpacksexample:backpack-examplecanvas";
const PLACED = "backpack-placed-examplecanvas";
const CASE = "modularbackpacksexample:case";
const LANTERN = "game:lantern-large-up";

let world: VsWorld;

before(async () => {
  world = await openWorld({ modPaths: [...MOD_PATHS, EXAMPLES], dataPath: DATA_PATH, timeoutMs: 180_000 });
}, { timeout: 200_000 });

after(async () => {
  await world?.close();
}, { timeout: 60_000 });

describe("the example mod", () => {
  test("its backpack takes addons on every point and gains their slots", async () => {
    const pos = await placeBag(world, BAG, PLACED);
    assert.equal(await cargoSlots(world, pos), 4);

    for (const point of ["left_pouch", "right_pouch", "front_pouch"]) await attach(world, pos, point, CASE);
    await attach(world, pos, "lantern", LANTERN, {
      attributes: { material: "copper", lining: "plain", glass: "quartz" },
    });
    assert.equal(await cargoSlots(world, pos), 10, "Each case adds two slots.");

    await pickUp(world, pos);
    assert.equal(await itemsIn(world, "hotbar", BAG) + await itemsIn(world, "backpack", BAG), 1);
  });

  test("its addon fits the other backpacks", async () => {
    const pos = await placeBag(world, "game:backpack-normal", "backpack-placed-normal");
    const own = await cargoSlots(world, pos);
    await attach(world, pos, "left_pouch", CASE);
    assert.equal(await cargoSlots(world, pos), own + 2);
  });
});
