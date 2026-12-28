using System.Collections.Generic;
using ImmersiveModularBackpacks.Attachments;
using ImmersiveBackpacks.points;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.blocks;

public class BlockImmersiveBackpack : Block, ICustomSelectionBoxRender
{
    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        // Make sneak-interact beat held-block placement, so attaching an addon (e.g., a lantern) wins over
        // placing it as a block. Without this the engine places first and only attaches on placement failure.
        PlacedPriorityInteract = true;
    }

    // The body box comes from the standard block type selectionBoxes/collisionBoxes (backpack-placed.json);
    // we add the per-slot attachment boxes on top of it for the selection (interaction) boxes.
    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos)
    {
        if (blockAccessor.GetBlockEntity(pos) is not BlockEntityImmersiveBackpack be) return base.GetSelectionBoxes(blockAccessor, pos);

        float angle = be.MeshAngleRad;
        var body = SelectionBoxes ?? [];
        var interactionTargets = be.InteractionTargets();
        var boxes = new List<Cuboidf>(body.Length + be.AttachmentPoints.Length + interactionTargets.Count);
        for (int i = 0; i < body.Length; i++)
            boxes.Add(RotateBoxY(body[i], angle));
        for (int i = 0; i < be.AttachmentPoints.Length; i++)
            if (!be.AttachmentPoints[i].IsVirtual && be.AttachmentPoints[i].Box != null)
                boxes.Add(RotateBoxY(be.AttachmentPoints[i].Box, angle));
        foreach (var target in interactionTargets)
            boxes.Add(RotateBoxY(target.Box, angle));
        return boxes.ToArray();
    }

    // Rotates a hitbox about the block's vertical center axis to follow the placed orientation, then
    // re-axis-aligns it. Placement snaps to 90deg, so the result is always a proper axis-aligned box.
    // Uses the same pivot (0.5, 0.5) and handedness as the renderer's RotateY so the boxes track the
    // drawn addons.
    private static Cuboidf RotateBoxY(Cuboidf box, float angleRad)
    {
        float cos = GameMath.Cos(angleRad);
        float sin = GameMath.Sin(angleRad);
        float[] cornerX = [box.X1, box.X2, box.X2, box.X1];
        float[] cornerZ = [box.Z1, box.Z1, box.Z2, box.Z2];
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            float dx = cornerX[i] - 0.5f, dz = cornerZ[i] - 0.5f;
            float rx = dx * cos + dz * sin + 0.5f;
            float rz = -dx * sin + dz * cos + 0.5f;
            minX = GameMath.Min(minX, rx); maxX = GameMath.Max(maxX, rx);
            minZ = GameMath.Min(minZ, rz); maxZ = GameMath.Max(maxZ, rz);
        }
        return new(minX, box.Y1, minZ, maxX, box.Y2, maxZ);
    }

    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos)
    {
        var be = blockAccessor.GetBlockEntity(pos) as BlockEntityImmersiveBackpack;
        float angle = be?.MeshAngleRad ?? 0f;
        var src = CollisionBoxes ?? [];
        var result = new Cuboidf[src.Length];
        for (int i = 0; i < src.Length; i++)
            result[i] = RotateBoxY(src[i], angle);
        return result;
    }

    // Vanilla's SystemSelectedBlockOutline draws EVERY selection box the block returns, so all attachment
    // slot boxes light up at once. Take over the render: always outline the backpack body box(es), plus only
    // the single attachment-slot box the player is currently pointing at. Selection/raycasting is unchanged
    // (still driven by GetSelectionBoxes); this only governs what's drawn.
    public void RenderSelectionBoxes(BlockSelection blockSel, RenderBoxDelegate renderBoxHandler)
    {
        var boxes = GetSelectionBoxes(api.World.BlockAccessor, blockSel.Position);
        if (boxes == null || boxes.Length == 0) return;
        if (api.World.BlockAccessor.GetBlockEntity(blockSel.Position) is not BlockEntityImmersiveBackpack be) return;

        var capi = api as ICoreClientAPI;
        float thickness = capi != null && capi.Settings.Float.Exists("wireframethickness")
            ? capi.Settings.Float["wireframethickness"] : 1.6f;
        float width = 1.6f * thickness;
        var color = GetSelectionColor(capi, blockSel.Position);

        // Body boxes come first (SelectionBoxes), then one box per attachment point (see GetSelectionBoxes).
        int bodyCount = SelectionBoxes?.Length ?? 0;
        for (int i = 0; i < bodyCount && i < boxes.Length; i++)
            renderBoxHandler(boxes[i], width, color);

        int idx = blockSel.SelectionBoxIndex;
        if (idx >= bodyCount && idx < boxes.Length)
        {
            if (be.TryGetInteractionTarget(idx, bodyCount, out var target))
            {
                var activeSlot = capi?.World?.Player?.InventoryManager?.ActiveHotbarSlot;
                var interactionColor = color;
                if (activeSlot != null)
                {
                    var context = be.InteractionContext(target, activeSlot);
                    if (target.Interaction.IsInteractionActive(context))
                        interactionColor = target.Interaction.GetInteractionColor(context);
                }
                renderBoxHandler(boxes[idx], width, interactionColor);
            }
            else
            {
                int pointIndex = be.PointIndexForSelectionBox(idx, bodyCount);
                renderBoxHandler(boxes[idx], width, SlotColor(capi, blockSel.Position, pointIndex) ?? color);
            }
        }
    }

    // Muted, and close to the default outline's alpha: a tint on the wireframe, not a highlight.
    private static readonly Vec4f acceptsColor = new(0.3f, 0.55f, 0.3f, 0.55f);
    private static readonly Vec4f rejectsColor = new(0.6f, 0.28f, 0.28f, 0.55f);

    // Answers "would shift+right-click attach what I'm holding here?" for the slot box under the crosshair:
    // green yes, red no (wrong category, or the point is taken - that click detaches instead). Null with an
    // empty hand, where there is nothing to judge, leaving the box its default outline.
    private static Vec4f SlotColor(ICoreClientAPI capi, BlockPos pos, int pointIndex)
    {
        var held = capi?.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
        if (held == null) return null;
        if (capi.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityImmersiveBackpack be) return null;
        return be.CanAccept(pointIndex, held) ? acceptsColor : rejectsColor;
    }

    public override byte[] GetLightHsv(IBlockAccessor blockAccessor, BlockPos pos, ItemStack stack = null)
    {
        if (pos == null || blockAccessor.GetBlockEntity(pos) is not BlockEntityImmersiveBackpack be)
            return base.GetLightHsv(blockAccessor, pos, stack);
        byte[] light = be.ComputeLightHsv();
        return light ?? base.GetLightHsv(blockAccessor, pos, stack);
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityImmersiveBackpack;
        return be?.OnPlayerRightClick(byPlayer, blockSel) ?? false;
    }

    // Holds on to the click until release: otherwise it repeats every 0.25s, and an addon just attached comes off again.
    public override bool OnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer,
        BlockSelection blockSel) => true;

    // Middle-click pick must return the worn bag (with its addons + cargo), not a bare placed-block stack.
    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
    {
        var be = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityImmersiveBackpack;
        return be?.CreateDropItemStack(world) ?? base.OnPickBlock(world, pos);
    }

    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
    {
        var be = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityImmersiveBackpack;
        var drop = be?.CreateDropItemStack(world);
        return drop != null ? [drop] : [];
    }

    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
    {
        if (world.Side == EnumAppSide.Server)
        {
            var drops = GetDrops(world, pos, byPlayer, dropQuantityMultiplier);
            foreach (var drop in drops)
                world.SpawnItemEntity(drop, pos.ToVec3d().Add(0.5, 0.5, 0.5));
        }

        world.BlockAccessor.SetBlock(0, pos);
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection blockSel, IPlayer forPlayer)
    {
        var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityImmersiveBackpack;
        int bodyCount = SelectionBoxes?.Length ?? 0;
        AttachmentInteractionTarget nestedInteraction = default;
        bool nestedTarget = be != null && be.TryGetInteractionTarget(
            blockSel.SelectionBoxIndex, bodyCount, out nestedInteraction);
        int pointIndex = nestedTarget
            ? nestedInteraction.OwnerPointIndex
            : be?.PointIndexForSelectionBox(blockSel.SelectionBoxIndex, bodyCount) ?? -1;

        var interactions = new List<WorldInteraction>();
        var activeSlot = forPlayer.InventoryManager.ActiveHotbarSlot;
        AttachmentInteractionTarget activeInteraction = default;
        bool interactionActive = false;
        if (be != null && nestedTarget)
        {
            var context = be.InteractionContext(nestedInteraction, activeSlot);
            if (nestedInteraction.Interaction.IsInteractionActive(context))
            {
                activeInteraction = nestedInteraction;
                interactionActive = true;
            }
        }
        else if (be?.TryGetActiveInteractionAtPoint(pointIndex, activeSlot, out activeInteraction) == true)
        {
            interactionActive = true;
        }

        // A slot point: a plain click hangs, takes or swaps its occupant when it can, else picks the pack up.
        string slotPointHelp = interactionActive || nestedTarget || be == null
            ? null
            : HolderInteraction.HelpCode(be.SlotPointActionAt(pointIndex, activeSlot));

        if (interactionActive)
        {
            var context = be.InteractionContext(activeInteraction, activeSlot);
            interactions.Add(new()
            {
                ActionLangCode = activeInteraction.Interaction.GetInteractionHelpCode(context),
                MouseButton = EnumMouseButton.Right
            });
        }
        else if (slotPointHelp != null)
        {
            interactions.Add(new()
            {
                ActionLangCode = slotPointHelp,
                MouseButton = EnumMouseButton.Right
            });
        }
        else if (!nestedTarget && !(be?.HasInteractiveAttachmentContentAt(pointIndex) ?? false))
        {
            interactions.Add(new()
            {
                ActionLangCode = "immersivemodularbackpacks:pick-up",
                MouseButton = EnumMouseButton.Right
            });
        }

        interactions.Add(new()
        {
            ActionLangCode = "immersivemodularbackpacks:open-cargo",
            MouseButton = EnumMouseButton.Right,
            HotKeyCode = "ctrl"
        });

        if (be == null || pointIndex < 0)
            return interactions.ToArray().Append(base.GetPlacedBlockInteractionHelp(world, blockSel, forPlayer));
        bool occupied = be.OccupiedPointAt(pointIndex) >= 0;
        interactions.Add(new()
        {
            ActionLangCode = occupied
                ? "immersivemodularbackpacks:remove-attachment"
                : "immersivemodularbackpacks:attach-item",
            MouseButton = EnumMouseButton.Right,
            HotKeyCode = "shift",
            // Empty point: cycle through every addon that can attach here so the options are discoverable.
            Itemstacks = occupied ? null : AttachableStacks(be.AvailablePointsAt(pointIndex))
        });

        return interactions.ToArray().Append(base.GetPlacedBlockInteractionHelp(world, blockSel, forPlayer));
    }

    private ItemStack[] AttachableStacks(IReadOnlyList<IAttachmentPoint> points)
    {
        if (points == null || points.Count == 0) return null;

        var candidates = ObjectCacheUtil.GetOrCreate(api, "immersivemodularbackpacks:attachableStacks", () =>
        {
            var all = new List<ItemStack>();
            foreach (var obj in api.World.Collectibles)
            {
                if (AttachmentCategories.Of(obj).Length == 0) continue;
                var stacks = RepresentativeStacks(obj);
                if (stacks != null) all.AddRange(stacks);
            }
            return all;
        });

        var stacks = new List<ItemStack>();
        foreach (var stack in candidates)
        {
            var node = AttachmentFactory.For(stack, api.World);
            foreach (var point in points)
                if (point.Accepts(node))
                {
                    stacks.Add(stack);
                    break;
                }
        }
        return stacks.Count > 0 ? stacks.ToArray() : null;
    }

    // Displayable ghost stacks for the interaction-help cycle. Both creative declaration forms have to be
    // handled: "creativeinventoryStacks" spells out the stacks (the lantern, whose stacks carry the metal
    // attribute its shape needs - without it the shape asks for a "#deco-" texture that doesn't exist and
    // tesselation errors), while the plain "creativeinventory" tab list (everything else) declares no stacks
    // at all and just means "the collectible itself". Null for collectibles in neither form drops
    // placement-only block orientations (wall/ceiling lanterns) a player never holds.
    private static List<ItemStack> RepresentativeStacks(CollectibleObject obj)
    {
        if (obj.CreativeInventoryStacks == null) return obj.CreativeInventoryTabs?.Length > 0 ? [new(obj)] : null;
        var stacks = new List<ItemStack>();
        foreach (var entry in obj.CreativeInventoryStacks)
        foreach (var js in entry.Stacks)
            if (js.ResolvedItemstack != null)
            {
                var stack = js.ResolvedItemstack.Clone();
                // A declared stack may carry a quantity; the help icon would draw a badge for it.
                stack.StackSize = 1;
                stacks.Add(stack);
            }
        return stacks.Count > 0 ? stacks : null;
    }
}
