import path from "node:path";
import os from "node:os";
import { copyFile, mkdir, rm, writeFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import { openWorld, type VsWorld, type Vec3 } from "vsmcp-server/testkit";
import { MOD_PATHS, attachedAt } from "./support/bag.js";
import { matrixHtml, type MatrixHolder, type MatrixItem, type MatrixEntry, type SlotAcceptance } from "./support/toolstrap-matrix-report.js";

// One representative per distinct model shape. Material-only texture variants are intentionally omitted.
const ITEMS: MatrixItem[] = [
  { group: "Metal axe", code: "game:axe-scrap-scrap", label: "Scrap axe" },
  { group: "Metal axe", code: "game:axe-felling-copper", label: "Felling axe — copper model" },
  { group: "Metal axe", code: "game:axe-felling-iron", label: "Felling axe — iron model" },
  { group: "Metal axe", code: "game:axe-bearded-ruined", label: "Ruined bearded axe" },
  { group: "Metal axe", code: "game:axe-battle-ruined", label: "Ruined battle axe" },
  { group: "Metal axe", code: "game:axe-bardiche-ruined", label: "Ruined bardiche" },
  { group: "Metal axe", code: "game:axe-double-ruined", label: "Ruined double axe" },
  { group: "Stone axe", code: "game:axe-flint", label: "Stone axe" },
  { group: "Pickaxe", code: "game:pickaxe-copper", label: "Pickaxe — copper model" },
  { group: "Pickaxe", code: "game:pickaxe-iron", label: "Pickaxe — iron model" },
  { group: "Shovel", code: "game:shovel-flint", label: "Shovel — stone model" },
  { group: "Shovel", code: "game:shovel-copper", label: "Shovel — metal model" },
  { group: "Hoe", code: "game:hoe-flint", label: "Hoe — stone model" },
  { group: "Hoe", code: "game:hoe-copper", label: "Hoe — metal model" },
  { group: "Prospecting pick", code: "game:prospectingpick-copper", label: "Prospecting pick" },
  { group: "Spear", code: "game:spear-generic-flint", label: "Spear — stone model" },
  { group: "Spear", code: "game:spear-generic-copper", label: "Spear — metal model" },
  { group: "Spear", code: "game:spear-scrap-scrap", label: "Scrap spear" },
  { group: "Spear", code: "game:spear-generic-hacking", label: "Hacking spear" },
  { group: "Spear", code: "game:spear-generic-ornategold", label: "Ornate gold spear" },
  { group: "Spear", code: "game:spear-generic-ornatesilver", label: "Ornate silver spear" },
  { group: "Spear", code: "game:spear-generic-erel", label: "Erel spear" },
  { group: "Spear", code: "game:spear-boar-ruined", label: "Ruined boar spear" },
  { group: "Spear", code: "game:spear-voulge-ruined", label: "Ruined voulge" },
  { group: "Spear", code: "game:spear-fork-ruined", label: "Ruined fork" },
  { group: "Spear", code: "game:spear-ranseur-ruined", label: "Ruined ranseur" },
  { group: "Scythe", code: "game:scythe-copper", label: "Scythe" },
  { group: "Fishing pole", code: "game:fishingpole-simple-bamboo", label: "Fishing pole — bamboo" },
  { group: "Fishing pole", code: "game:fishingpole-simple-wood", label: "Fishing pole — wood" },
  { group: "Toolsmith", code: "game:axe-felling-iron", label: "Toolsmith — axe", preset: "toolsmith:axe" },
  { group: "Toolsmith", code: "game:pickaxe-iron", label: "Toolsmith — pickaxe", preset: "toolsmith:pickaxe" },
  { group: "Toolsmith", code: "game:shovel-copper", label: "Toolsmith — shovel", preset: "toolsmith:shovel" },
  { group: "Toolsmith", code: "game:scythe-copper", label: "Toolsmith — scythe", preset: "toolsmith:scythe" },
  { group: "Toolsmith", code: "game:hoe-copper", label: "Toolsmith — hoe", preset: "toolsmith:hoe" },
  { group: "Toolsmith", code: "game:prospectingpick-copper", label: "Toolsmith — prospecting pick", preset: "toolsmith:prospectingpick" },
  { group: "Dolabra", code: "dolabra:dolabra-axe", label: "Dolabra — axe" },
  { group: "Dolabra", code: "dolabra:dolabra-pick", label: "Dolabra — pick" },
  { group: "Dolabra", code: "dolabra:dolabra-blackbronze-axe", label: "Dolabra — black bronze axe" },
  { group: "Dolabra", code: "dolabra:dolabra-blackbronze-pick", label: "Dolabra — black bronze pick" },
  { group: "Dolabra", code: "dolabra:dolabra-steel-axe", label: "Dolabra — steel axe" },
  { group: "Dolabra", code: "dolabra:dolabra-steel-pick", label: "Dolabra — steel pick" },
  { group: "Walking stick", code: "walkingstick:walkingstick", label: "Walking stick" },
  { group: "Walking stick", code: "walkingstick:walkingstick-cowskull", label: "Walking stick — cow skull" },
  { group: "Walking stick", code: "walkingstick:walkingstick-crude", label: "Walking stick — crude" },
  { group: "Walking stick", code: "walkingstick:walkingstick-fine", label: "Walking stick — fine" },
  { group: "Walking stick", code: "walkingstick:walkingstick-lantern-copper", label: "Walking stick — lantern" },
  { group: "Walking stick", code: "walkingstick:walkingstick-reinforced", label: "Walking stick — reinforced" },
  { group: "Walking stick", code: "walkingstick:walkingstick-architect", label: "Walking stick — architect" },
  { group: "Walking stick", code: "walkingstick:walkingstick-blackguard", label: "Walking stick — blackguard spearstaff" },
  { group: "Walking stick", code: "walkingstick:walkingstick-blackthorn", label: "Walking stick — blackthorn" },
  { group: "Walking stick", code: "walkingstick:walkingstick-forlorn", label: "Walking stick — forlorn spearstaff" },
  { group: "Walking stick", code: "walkingstick:walkingstick-gas", label: "Walking stick — gas lamp" },
  { group: "Walking stick", code: "walkingstick:walkingstick-gun-sheathed", label: "Walking stick — hidden gearlock" },
  { group: "Walking stick", code: "walkingstick:walkingstick-jonas", label: "Walking stick — Jonas ash-spitter" },
  { group: "Walking stick", code: "walkingstick:walkingstick-pathfinder", label: "Walking stick — pathfinder" },
  { group: "Walking stick", code: "walkingstick:walkingstick-sheathed", label: "Walking stick — hidden blade" },
  { group: "Walking stick", code: "walkingstick:walkingstick-shepherds", label: "Walking stick — shepherd's axe" },
  { group: "Walking stick", code: "walkingstick:walkingstick-sling", label: "Walking stick — staff sling" },
  { group: "Walking stick", code: "walkingstick:walkingstick-witch", label: "Walking stick — witch" },
  { group: "SoldierSpy Craftworks", code: "soldierspycraftworks:warpick", label: "SoldierSpy — Blackguard Warpick" },
  { holder: "toolroll", group: "Knife", code: "game:knife-generic-copper", label: "Knife — metal model" },
  { holder: "toolroll", group: "Knife", code: "game:knife-generic-flint", label: "Knife — stone model" },
  { holder: "toolroll", group: "Knife", code: "game:knife-dagger-ruined", label: "Ruined dagger" },
  { holder: "toolroll", group: "Knife", code: "game:knife-stiletto-ruined", label: "Ruined stiletto" },
  { holder: "toolroll", group: "Knife", code: "game:knife-khanjar-ruined", label: "Ruined khanjar" },
  { holder: "toolroll", group: "Knife", code: "game:knife-baselard-ruined", label: "Ruined baselard" },
  { holder: "toolroll", group: "Chisel", code: "game:chisel-copper", label: "Chisel" },
  { holder: "toolroll", group: "Hammer", code: "game:hammer-copper", label: "Hammer" },
  { holder: "toolroll", group: "Saw", code: "game:saw-copper", label: "Saw" },
  { holder: "toolroll", group: "Shears", code: "game:shears-copper", label: "Shears" },
  { holder: "toolroll", group: "Cleaver", code: "game:cleaver-copper", label: "Cleaver" },
  { holder: "toolroll", group: "Crowbar", code: "game:crowbar-copper", label: "Crowbar — copper model" },
  { holder: "toolroll", group: "Crowbar", code: "game:crowbar-iron", label: "Crowbar — iron model" },
  { holder: "toolroll", group: "Wrench", code: "game:wrench-copper", label: "Wrench" },
  { holder: "toolroll", group: "Tongs", code: "game:tongs", label: "Tongs" },
  { holder: "toolroll", group: "Tongs", code: "game:tongsmetal-standard-copper", label: "Metal tongs" },
  { holder: "toolroll", group: "Soldering iron", code: "game:solderingiron", label: "Soldering iron" },
  { holder: "toolroll", group: "Toolsmith", code: "game:knife-generic-copper", label: "Toolsmith — knife", preset: "toolsmith:knife" },
  { holder: "toolroll", group: "Toolsmith", code: "game:hammer-copper", label: "Toolsmith — hammer", preset: "toolsmith:hammer" },
  { holder: "toolroll", group: "Toolsmith", code: "game:saw-copper", label: "Toolsmith — saw", preset: "toolsmith:saw" },
];

// Camera and focus relative to the bag. Rolled tools hang low, so that view sits closer to the ground.
const VIEWS: Record<MatrixHolder, { eye: Vec3; focus: Vec3 }> = {
  toolstrap: { eye: { x: -0.5, y: -0.5, z: -0.5 }, focus: { x: 0.5, y: 0.62, z: 0.5 } },
  toolroll: { eye: { x: -0.3, y: -1, z: -0.3 }, focus: { x: 0.5, y: 0.35, z: 0.5 } },
};

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..");
const outputDir = process.env.IB_MATRIX_OUTPUT_PATH
  ? path.resolve(process.env.IB_MATRIX_OUTPUT_PATH)
  : path.join(repoRoot, "tests", "artifacts", "toolstrap-matrix");
const dataPath = process.env.IB_MATRIX_DATA_PATH ?? path.join(os.tmpdir(), "ib-toolstrap-matrix");
const fixtureModPath = path.join(repoRoot, "tests", "fixture", "bin", "Debug", "Mods");

let world: VsWorld | undefined;

try {
  await rm(outputDir, { recursive: true, force: true });
  await mkdir(outputDir, { recursive: true });

  // Temp cleaners empty old unpacked mods but leave the folders, and the game then loads those mods without their dll.
  await rm(path.join(dataPath, "Cache", "unpack"), { recursive: true, force: true });

  world = await openWorld({
    modPaths: [...MOD_PATHS, fixtureModPath],
    dataPath,
    playStyle: "creativebuilding",
    timeoutMs: 180_000,
  });

  const arena = await world.arena(7);
  const bags: Record<MatrixHolder, Vec3> = {
    toolstrap: await placeConfiguredBag(world, arena.at(-2, 2, 0), "toolstrap"),
    toolroll: await placeConfiguredBag(world, arena.at(3, 2, 0), "toolroll"),
  };

  for (const command of ["/time set 10:00", "/weather acp 0", "/weather seti clearsky", "/weather stoprain", "/weather setprecip -1"])
    await world.command(command);

  await world.act("hotkey", { code: "togglehud" }); // strip HUD/hotbar/crosshair so shots show only the bag
  await world.wait(320); // let the automatic welcome/chat overlay fade before the first frame

  const manifest: MatrixEntry[] = [];
  for (let i = 0; i < ITEMS.length; i++) {
    const item = ITEMS[i];
    const holder = item.holder ?? "toolstrap";
    const bagPos = bags[holder];
    const { eye, focus: focusOffset } = VIEWS[holder];
    const focus = { x: bagPos.x + focusOffset.x, y: bagPos.y + focusOffset.y, z: bagPos.z + focusOffset.z };
    if (holder !== (i > 0 ? ITEMS[i - 1].holder ?? "toolstrap" : undefined)) {
      await world.teleport({ x: bagPos.x + eye.x, y: bagPos.y + eye.y, z: bagPos.z + eye.z });
      await world.wait(20);
    }

    const left = await setTool(bagPos, "left_strap", item);
    const right = await setTool(bagPos, "right_strap", item);
    const result = mergeResults(left, right);
    const slots = [...left.slots, ...right.slots];

    await world.waitFor(`${item.code} slot acceptance to synchronize`, async () => {
      const state = await world!.inspectBlock(bagPos);
      if (!state.container) return false;
      return slots.every((index) => {
        const stack = state.container!.slots.find((slot) => slot.slot === index)?.stack;
        return result.accepted ? stack?.code === item.code : !stack;
      });
    });
    await world.look(focus);
    await world.wait(6);

    const shot = await world.screenshot();
    const file = `${String(i + 1).padStart(2, "0")}-${slug(item.label)}.png`;
    await copyFile(shot.path, path.join(outputDir, file));
    manifest.push({ ...item, file, accepted: result.accepted, available: result.available,
      inventoryAccepted: result.inventoryAccepted, attachmentAccepted: result.attachmentAccepted,
      moved: result.moved, reason: result.reason });
    console.log(`[${i + 1}/${ITEMS.length}] ${result.accepted ? "PASS" : "FAIL"} ${item.label}: ${result.reason}`);
  }

  await writeFile(path.join(outputDir, "manifest.json"), JSON.stringify(manifest, null, 2) + "\n");
  await writeFile(path.join(outputDir, "index.html"), matrixHtml(manifest));
  console.log(`\nMatrix: ${path.join(outputDir, "index.html")}`);
  if (manifest.some(item => !item.accepted)) process.exitCode = 1;
} finally {
  await world?.close();
}

async function setTool(bagPos: Vec3, point: "left_strap" | "right_strap", item: MatrixItem) {
  const result = await world!.act<SlotAcceptance & { ok: boolean; error?: string; code?: string; slots: number[] }>(
    "ib_matrix_set_tool",
    {
      ...bagPos,
      point,
      code: item.code,
      preset: item.preset,
    },
  );
  if (!result.ok) throw new Error(`${item.code} at ${point}: ${result.error}`);

  if (typeof result.accepted !== "boolean" || !result.slots || typeof result.available !== "boolean" || !result.reason)
    throw new Error("Matrix fixture did not report slot acceptance. Rebuild the fixture before generating the matrix.");

  return result;
}

function mergeResults(left: SlotAcceptance, right: SlotAcceptance): SlotAcceptance {
  const accepted = left.accepted && right.accepted;
  const available = left.available && right.available;
  const inventoryAccepted = left.inventoryAccepted && right.inventoryAccepted;
  const attachmentAccepted = left.attachmentAccepted && right.attachmentAccepted;
  const moved = (left.moved ?? 0) + (right.moved ?? 0);
  const reason = left.reason === right.reason
    ? `Both straps: ${left.reason}`
    : `Left: ${left.reason} Right: ${right.reason}`;

  return { accepted, available, inventoryAccepted, attachmentAccepted, moved, reason };
}

async function placeConfiguredBag(activeWorld: VsWorld, bagPos: Vec3, holder: MatrixHolder): Promise<Vec3> {
  const pedestal = { ...bagPos, y: bagPos.y - 1 };

  await activeWorld.place("game:rock-granite", pedestal);
  await activeWorld.place("immersivemodularbackpacks:backpack-placed-normal", bagPos);
  await activeWorld.waitForBlock(bagPos, "backpack-placed-normal");

  const attachResult = await activeWorld.act<{ ok: boolean; error?: string }>("ib_matrix_attach_holders", { ...bagPos, holder });
  if (!attachResult.ok) throw new Error(`${holder} setup failed: ${attachResult.error}`);
  await activeWorld.waitFor(`both ${holder}s to attach`, async () =>
    ((await attachedAt(activeWorld, bagPos, "left_strap"))?.includes(holder) ?? false)
      && ((await attachedAt(activeWorld, bagPos, "right_strap"))?.includes(holder) ?? false),
  );
  await activeWorld.breakBlock(pedestal);

  return bagPos;
}

function slug(value: string): string {
  return value.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "");
}
