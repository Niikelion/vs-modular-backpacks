import path from "node:path";
import os from "node:os";
import { copyFile, mkdir, rm } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import { openWorld, type Vec3, type VsWorld } from "vsmcp-server/testkit";
import { MOD_PATHS, attachedAt, cargoSlots } from "./support/bag.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..");
const outputDir = path.join(repoRoot, "tests", "artifacts", "frame-preview");
const dataPath = path.join(os.tmpdir(), "ib-frame-preview");
const fixtureModPath = path.join(repoRoot, "tests", "fixture", "bin", "Debug", "Mods");

let world: VsWorld | undefined;

try {
  await rm(outputDir, { recursive: true, force: true });
  await mkdir(outputDir, { recursive: true });

  world = await openWorld({
    modPaths: [...MOD_PATHS, fixtureModPath],
    dataPath,
    playStyle: "creativebuilding",
    timeoutMs: 180_000,
  });

  const arena = await world.arena(7);
  const framePos = await placeFrame(world, arena);
  await world.act("hotkey", { code: "togglehud" });

  const init = await world.act<{ ok: boolean; error?: string }>("ib_frame_preview_setup", { ...framePos, attachments: false });
  if (!init.ok) throw new Error(`Frame preview init failed: ${init.error}`);
  await capture("frame-bare.png", framePos);

  const setup = await world.act<{ ok: boolean; error?: string }>("ib_frame_preview_setup", { ...framePos, attachments: true });
  if (!setup.ok) throw new Error(`Frame preview setup failed: ${setup.error}`);

  await world.waitFor("frame attachments", async () =>
    ((await attachedAt(world!, framePos, "upper_basket"))?.includes("basket") ?? false)
    && ((await attachedAt(world!, framePos, "middle_basket"))?.includes("basket") ?? false)
    && ((await attachedAt(world!, framePos, "lower_basket"))?.includes("basket") ?? false)
    && ((await attachedAt(world!, framePos, "bottom_toolstrap"))?.includes("toolstrap") ?? false),
  );

  await setTool(framePos, "game:pickaxe-copper");
  await world.waitFor("pickaxe in bottom toolstrap", async () => {
    const state = await world!.inspectBlock(framePos);
    const slots = await cargoSlots(world!, framePos);
    return state.container?.slots.find(slot => slot.slot === slots - 1)?.stack?.code === "game:pickaxe-copper";
  });

  await capture("frame-3-baskets-toolstrap-pickaxe.png", framePos);
} finally {
  await world?.close();
}

async function placeFrame(activeWorld: VsWorld, arena: Awaited<ReturnType<VsWorld["arena"]>>): Promise<Vec3> {
  const pedestal = arena.at(2, 1, 0);
  const framePos = arena.at(2, 2, 0);

  await activeWorld.place("game:rock-granite", pedestal);
  await activeWorld.place("immersivemodularbackpacks:backpack-placed-frame", framePos);
  await activeWorld.waitForBlock(framePos, "backpack-placed-frame");

  await activeWorld.breakBlock(pedestal);
  return framePos;
}

async function capture(file: string, framePos: Vec3) {
  await world!.teleport({ x: framePos.x - 1.45, y: framePos.y - 0.05, z: framePos.z - 1.15 });
  await world!.look({ x: framePos.x + 0.55, y: framePos.y + 0.48, z: framePos.z + 0.55 });
  await world!.wait(320);

  const shot = await world!.screenshot();
  const out = path.join(outputDir, file);
  await copyFile(shot.path, out);
  console.log(out);
}

async function setTool(framePos: Vec3, code: string) {
  const result = await world!.act<{ ok: boolean; accepted?: boolean; error?: string; reason?: string }>(
    "ib_matrix_set_tool",
    { ...framePos, point: "bottom_toolstrap", code },
  );
  if (!result.ok || !result.accepted) {
    throw new Error(`Tool setup failed: ${result.error ?? result.reason}`);
  }
}
