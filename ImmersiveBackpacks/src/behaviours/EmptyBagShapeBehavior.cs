#nullable enable
using System;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.behaviours;

/// <summary>A second model for a bag that holds nothing (the bundle: just its ropes), wherever it is drawn.</summary>
public class EmptyBagShapeBehavior(CollectibleObject collObj) : CollectibleBehavior(collObj), IContainedMeshSource,
    IContainedInteractable
{
    private ICoreAPI? api;
    private CompositeShape? emptyShape;
    private MultiTextureMeshRef? emptyMeshRef;

    public override void Initialize(JsonObject properties)
    {
        base.Initialize(properties);
        emptyShape = properties["shape"].AsObject<CompositeShape>(null, collObj.Code.Domain);
    }

    public override void OnLoaded(ICoreAPI coreApi)
    {
        base.OnLoaded(coreApi);
        api = coreApi;
    }

    /// <summary>Worn counterpart, for <see cref="AttachmentComposer.StackShapeSources"/>. Null while filled.</summary>
    public static Shape? WornShape(ICoreAPI api, ItemStack stack)
        => stack.Collectible?.GetBehavior<EmptyBagShapeBehavior>()?.ShapeFor(api, stack);

    public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target,
        ref ItemRenderInfo renderinfo)
    {
        if (!IsEmpty(itemstack)) return;
        if (emptyMeshRef == null && BuildMesh(capi, itemstack, capi.ItemTextureAtlas) is { } mesh)
            emptyMeshRef = capi.Render.UploadMultiTextureMesh(
                AttachmentMesh.TagAtlas(mesh, capi.ItemTextureAtlas.AtlasTextures[0].TextureId));
        if (emptyMeshRef != null) renderinfo.ModelRef = emptyMeshRef;
    }

    // Null while filled, which makes callers draw the item's own model.
    public MeshData? GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos? atBlockPos)
        => api is ICoreClientAPI capi ? BuildMesh(capi, slot.Itemstack, targetAtlas) : null;

    public string GetMeshCacheKey(ItemSlot slot) => collObj.Code + (IsEmpty(slot.Itemstack) ? "-empty" : "");

    // ---- open on the ground: vanilla's behaviour, plus telling clients when the look changes ----

    // Vanilla never syncs a ground-stored bag's cargo to the block, so nobody would see it fill up.
    private IContainedInteractable? Ground => collObj.GetBehavior<CollectibleBehaviorGroundStoredHeldBag>();

    public bool OnContainedInteractStart(BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer,
        BlockSelection blockSel)
    {
        if (Ground?.OnContainedInteractStart(be, slot, byPlayer, blockSel) != true) return false;
        if (be.Api.Side == EnumAppSide.Server) SyncWhileOpen(be, slot, byPlayer);
        return true;
    }

    public bool OnContainedInteractStep(float secondsUsed, BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer,
        BlockSelection blockSel) => Ground?.OnContainedInteractStep(secondsUsed, be, slot, byPlayer, blockSel) ?? false;

    public void OnContainedInteractStop(float secondsUsed, BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer,
        BlockSelection blockSel) => Ground?.OnContainedInteractStop(secondsUsed, be, slot, byPlayer, blockSel);

    public WorldInteraction[] GetContainedInteractionHelp(BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer,
        BlockSelection blockSel) => Ground?.GetContainedInteractionHelp(be, slot, byPlayer, blockSel) ?? [];

    private void SyncWhileOpen(BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer)
    {
        bool wasEmpty = IsEmpty(slot.Itemstack);
        // The client confirms the window a moment later, so allow for that before taking "not open" as closed.
        float grace = 3;
        long listener = 0;
        listener = be.RegisterGameTickListener(dt =>
        {
            if (slot.Itemstack?.Collectible == collObj && IsEmpty(slot.Itemstack) != wasEmpty)
            {
                wasEmpty = !wasEmpty;
                be.MarkDirty(true);
            }

            grace -= dt;
            if (grace <= 0 && !byPlayer.InventoryManager.OpenedInventories.Any(inv =>
                    inv.InventoryID.EndsWith(be.Pos.ToString(), StringComparison.Ordinal)))
                be.UnregisterGameTickListener(listener);
        }, 250);
    }

    public override void OnUnloaded(ICoreAPI coreApi)
    {
        emptyMeshRef?.Dispose();
        emptyMeshRef = null;
        base.OnUnloaded(coreApi);
    }

    private MeshData? BuildMesh(ICoreClientAPI capi, ItemStack? stack, ITextureAtlasAPI atlas)
    {
        if (ShapeFor(capi, stack) is not { } shape) return null;
        var textures = new ContainedTextureSource(capi, atlas, shape.Textures, collObj.Code.ToString());
        capi.Tesselator.TesselateShape(collObj.Code.ToString(), shape, out var mesh, textures);
        return mesh;
    }

    private Shape? ShapeFor(ICoreAPI coreApi, ItemStack? stack)
        => IsEmpty(stack)
            ? AttachmentComposer.LoadShape(coreApi, emptyShape?.Base?.ToString(), collObj.Code.Domain)
            : null;

    private bool IsEmpty(ItemStack? stack)
        => stack != null && collObj.GetCollectibleInterface<IHeldBag>()?.IsEmpty(stack) == true;
}
