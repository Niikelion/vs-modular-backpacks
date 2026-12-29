/**
 * Shared helpers for the Immersive Backpacks integration tests.
 *
 * Two sources of truth, on purpose:
 *   - STATE (what is attached, how many cargo slots) comes from the bridge's generic `inspect_block`,
 *     which reads the block entity's persisted attribute tree. Nothing mod-specific is needed for it.
 *   - GEOMETRY (which points exist, what they accept, where to aim) comes from `ib_points_at`, which the
 *     mod registers itself — selection boxes are computed from shape markers, so they are in no tree.
 */
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import type { VsWorld, Vec3 } from "vsmcp-server/testkit";

// Compiled to tests/dist/support/, so three levels up is the repo root.
const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..", "..");

/**
 * Debug output, not Release: the release build publishes a nested `mod/publish/` copy and Vintage Story
 * refuses a folder mod whose dll isn't at its root — it then loads the assets and silently skips the code.
 */
export const MOD_PATHS = [
  process.env.VSMCP_MOD_PATH ?? path.resolve(repoRoot, "..", "VSMCP", "VSMCP", "bin", "Debug", "Mods"),
  process.env.IB_MOD_PATH ?? path.resolve(repoRoot, "ImmersiveBackpacks", "bin", "Debug", "Mods"),
];

/**
 * The tests get their own game data directory, so the run loads exactly these two mods. Without it the
 * client also scans the developer's own Mods folder, and one mod there with an unresolved dependency
 * drops the client out of the world into an install dialog — the bridge then never comes up.
 */
export const DATA_PATH = process.env.IB_TEST_DATA_PATH ?? path.join(os.tmpdir(), "ib-integration-tests");

export interface BagPoint {
  code: string;
  index: number;
  /** Index to expect back from get_lookat when aimed at this point. */
  selectionBoxIndex: number;
  categories: string[];
  box: { x1: number; y1: number; z1: number; x2: number; y2: number; z2: number };
  /** A point inside this box on the face the player is on — pass straight to look(). */
  aim: Vec3;
}

export interface BlockState {
  code?: string;
  entity?: { class: string; attributes: Record<string, any> };
  container?: { count: number; slots: { slot: number; stack: any }[] };
}

export function inspectBlock(world: VsWorld, pos: Vec3, side: "server" | "client" = "server") {
  return world.act<BlockState>("inspect_block", { x: pos.x, y: pos.y, z: pos.z, side });
}

/** The item code attached at a point, or null. Reads the block entity's own `placed_addons` tree. */
export async function attachedAt(world: VsWorld, pos: Vec3, pointCode: string): Promise<string | null> {
  const state = await inspectBlock(world, pos);
  return state.entity?.attributes?.placed_addons?.[pointCode]?.code ?? null;
}

/** The bag's current cargo slot count — grows as bag addons are attached. */
export async function cargoSlots(world: VsWorld, pos: Vec3): Promise<number> {
  const state = await inspectBlock(world, pos);
  return state.entity?.attributes?.inventory?.qslots ?? 0;
}

/**
 * An attachment point's geometry. Aim is computed against the player's CURRENT position, so call this
 * after moving and before looking.
 */
export async function pointAt(world: VsWorld, pos: Vec3, code: string): Promise<BagPoint> {
  const bag = await world.act<{ found: boolean; block?: string; points?: BagPoint[] }>("ib_points_at", {
    x: pos.x,
    y: pos.y,
    z: pos.z,
  });
  if (!bag.found) throw new Error(`No modular backpack at (${pos.x}, ${pos.y}, ${pos.z}) — found ${bag.block}.`);
  const point = bag.points?.find((p) => p.code === code);
  if (!point) {
    throw new Error(`Bag has no point '${code}'. Points: ${bag.points?.map((p) => p.code).join(", ")}`);
  }
  return point;
}

/**
 * Give an item and get it into the player's HAND.
 *
 * `give_item` uses TryGiveItemstack, which routes by inventory priority — a backpack lands in the
 * character's worn bag slots rather than the hotbar, so aiming and clicking with it would use whatever
 * was already selected. This finds it wherever it landed and moves it out.
 */
export async function giveToHand(world: VsWorld, code: string, quantity = 1): Promise<number> {
  await world.give(code, quantity);
  return takeInHand(world, code.split(":").pop()!);
}

/** Select an item the player already has, moving it to the hotbar first if it landed in a bag slot. */
export async function takeInHand(world: VsWorld, fragment: string): Promise<number> {
  // give_item applies on the server, the inventory is read from the client — poll rather than sleep.
  const found = await world.waitFor(`'${fragment}' to appear in an inventory`, async () => {
    const hotbar = await slotHolding(world, "hotbar", fragment);
    if (hotbar !== null) return { inv: "hotbar", slot: hotbar };

    const { inventories } = await world.act<{ inventories: { id: string }[] }>("list_inventories");
    for (const inv of inventories) {
      const slot = await slotHolding(world, inv.id, fragment);
      if (slot !== null) return { inv: inv.id, slot };
    }
    return false;
  });

  if (found.inv !== "hotbar") {
    await world.act("move_item", { from: found, to: { inv: "hotbar", slot: 0 } });
  }
  await world.wait(5); // a move that is still on its way resets the selection
  const slot = await world.selectItem(fragment);
  await world.wait(5); // the selection has to reach the server before the click does
  return slot;
}

async function slotHolding(world: VsWorld, inv: string, fragment: string): Promise<number | null> {
  const contents = await world.act<{ slots: { slot: number; empty: boolean; code?: string }[] }>(
    "get_inventory",
    { inv },
  );
  const hit = contents.slots.find((s) => !s.empty && s.code?.includes(fragment));
  return hit ? hit.slot : null;
}

/** How many slots of one inventory hold an item. */
export async function itemsIn(world: VsWorld, inv: string, fragment: string): Promise<number> {
  const { slots } = await world.act<{ slots: { empty: boolean; code?: string }[] }>("get_inventory", { inv });
  return slots.filter((s) => !s.empty && s.code?.includes(fragment)).length;
}

/** Creative placing never consumes the bag, so leftovers would pile up and jam the next hand-over. */
export async function holdOnly(world: VsWorld, code: string, attributes?: Record<string, unknown>) {
  await world.command("/clearinv");
  await world.wait(8);
  if (!attributes) return giveToHand(world, code);
  await world.give(code, 1, attributes);
  await world.wait(8);
  return takeInHand(world, code.split(":").pop()!);
}

let arena: Awaited<ReturnType<VsWorld["arena"]>> | undefined;

/** Place a new bag, on a cleared spot. A new arena takes seconds, so all bags of a file share one. */
export async function placeBag(world: VsWorld, bag: string, placed: string,
  attributes?: Record<string, unknown>): Promise<Vec3> {
  await world.act("look_stop");
  await holdOnly(world, bag, attributes);
  arena ??= await world.arena();
  const pos = arena.at(2, 1, 0);
  await world.breakBlock(pos);
  await world.teleport({ x: pos.x - 1.5, y: pos.y, z: pos.z + 0.5 });
  await world.wait(10);
  await world.look(arena.topOf(arena.at(2, 0, 0)));
  await world.use({ shift: true });
  await world.waitForBlock(pos, placed);
  return pos;
}

interface Target { selectionBoxIndex: number; box: BagPoint["box"]; aim: Vec3 }

/** Neighbouring points can cover a box, so walk around the bag and scan until the crosshair really is on it. */
export async function aimAt(world: VsWorld, pos: Vec3, name: string, find: (bag: any) => Target | undefined,
  { crouched = false } = {}) {
  const around = [null, [-2, 0], [0, -2], [0, 2], [2, 0], [-1.5, -1.5], [-1.5, 1.5], [1.5, 1.5], [1.5, -1.5]];
  for (const step of around) {
    if (step) {
      await world.teleport({ x: pos.x + 0.5 + step[0], y: pos.y, z: pos.z + 0.5 + step[1] });
      await world.wait(10);
    }
    const target = find(await world.act("ib_points_at", { ...pos }));
    if (!target) throw new Error(`The bag has no ${name}.`);
    const { box } = target;
    const spots = [target.aim];
    for (const fy of [0.5, 0.8, 0.2]) for (const fz of [0.1, 0.9, 0.5]) for (const fx of [0.5, 0.1, 0.9])
      spots.push({
        x: box.x1 + (box.x2 - box.x1) * fx, y: box.y1 + (box.y2 - box.y1) * fy, z: box.z1 + (box.z2 - box.z1) * fz,
      });
    const onTarget = async () => {
      const block = (await world.act<any>("get_lookat")).selection?.block;
      return block?.selectionBoxIndex === target.selectionBoxIndex && block.code?.includes("backpack-placed");
    };
    const holds = async (spot: Vec3) => {
      await world.look(spot, { track: true });
      await world.wait(2);
      return onTarget();
    };
    for (const spot of spots) {
      if (!await holds(spot)) continue;
      if (!crouched) return;
      // Shift lowers the eye before the aim catches up, which can click the box next to it: the spot needs room.
      if (!await holds({ ...spot, y: spot.y - 0.05 }) || !await holds(spot)) continue;
      const crouch = world.act("key", { key: "LShift", mode: "hold", holdMs: 500 });
      await world.wait(6);
      const hit = await onTarget();
      await crouch;
      await world.wait(3);
      if (hit) return;
    }
  }
  await world.act("look_stop");
  throw new Error(`${name} cannot be aimed at.`);
}

export async function shiftUseAt(world: VsWorld, pos: Vec3, point: string) {
  await aimAt(world, pos, point, (bag) => bag.points.find((p: BagPoint) => p.code === point), { crouched: true });
  await world.use({ shift: true });
  await world.act("look_stop");
}

/** Attach through the real gesture. `at` is the point to click, when it is not where the addon ends up. */
export async function attach(world: VsWorld, pos: Vec3, point: string, code: string,
  { at = point, attributes }: { at?: string; attributes?: Record<string, unknown> } = {}) {
  await holdOnly(world, code, attributes);
  await shiftUseAt(world, pos, at);
  const fragment = code.split(":").pop()!;
  await world.waitFor(`${fragment} on ${point}`, async () =>
    (await attachedAt(world, pos, point))?.includes(fragment) ?? false);
}

/** Right-click a nested slot (a tool strap's tool) with whatever is in hand. */
export async function useNested(world: VsWorld, pos: Vec3, owner: string, point: string) {
  await aimAt(world, pos, `${owner}/${point}`, (bag) =>
    bag.interactions.find((i: any) => i.owner === owner && i.point === point));
  await world.use();
  await world.wait(6);
  await world.act("look_stop");
}

export async function nestedAt(world: VsWorld, pos: Vec3, owner: string, point: string): Promise<string | null> {
  const { nodes } = await world.act<{ nodes: any[] }>("ib_attachment_tree_at", { ...pos });
  return nodes.find((n) => n.point === owner)?.children.find((c: any) => c.point === point)?.child ?? null;
}

/** Pick the bag up with a plain click on its body or any addon but a tool strap, which answers clicks itself. */
export async function pickUp(world: VsWorld, pos: Vec3) {
  await world.command("/clearinv");
  await world.wait(8);
  const { points } = await world.act<{ points: BagPoint[] }>("ib_points_at", { ...pos });
  const grips = [0, ...points.filter((p) => !p.categories.includes("toolstrap")).map((p) => p.selectionBoxIndex)];
  for (const [dx, dz] of [[-2, 0], [0, -2], [-1.5, -1.5], [2, 0], [0, 2], [1.5, 1.5], [-1.5, 1.5], [1.5, -1.5]]) {
    await world.teleport({ x: pos.x + 0.5 + dx, y: pos.y, z: pos.z + 0.5 + dz });
    await world.wait(10); // aiming before the player settles misses the bag
    for (const y of [0.62, 0.5, 0.4, 0.3, 0.2, 0.8]) {
      for (const side of [0, -0.2, 0.2]) {
        await world.look({ x: pos.x + 0.5 + (dz ? side : 0), y: pos.y + y, z: pos.z + 0.5 + (dz ? 0 : side) });
        await world.wait(2);
        const block = (await world.act<any>("get_lookat")).selection?.block;
        if (!grips.includes(block?.selectionBoxIndex) || !block.code?.includes("backpack-placed")) continue;
        await world.use();
        await world.wait(10);
        if (!(await world.inspectBlock(pos)).code?.includes("backpack-placed")) return;
      }
    }
  }
  throw new Error("The bag could not be picked up.");
}

/** Opens a placed bag's cargo and returns the inventory id. Once per game run: the bridge sends no mouse-up event. */
export async function openCargo(world: VsWorld, pos: Vec3, point: string): Promise<string> {
  await aimAt(world, pos, point, (bag) => bag.points.find((p: any) => p.code === point));
  await world.act("use", { ctrl: true });
  await world.act("look_stop");
  return world.waitFor("the cargo dialog", async () => {
    const { inventories } = await world.act<{ inventories: { id: string }[] }>("list_inventories");
    return inventories.find((i) => i.id.includes("immersive") || i.id.includes(`${pos.x}`))?.id ?? false;
  });
}
