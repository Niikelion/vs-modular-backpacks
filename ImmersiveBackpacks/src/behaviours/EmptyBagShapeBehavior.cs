#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ImmersiveBackpacks.inventory;
using ImmersiveModularBackpacks.Attachments;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.behaviours;

/// <summary>
/// Another model for a bag that holds nothing (the bundle: just its ropes), wherever it is drawn. With
/// <c>shapesByTag</c>, also one per tag of the first item in it.
/// </summary>
public class EmptyBagShapeBehavior(CollectibleObject collObj) : CollectibleBehavior(collObj), IContainedMeshSource,
    IContainedInteractable
{
    private ICoreAPI? api;
    private CompositeShape? emptyShape;
    private readonly List<ContentLook> contentLooks = [];
    private readonly Dictionary<string, MultiTextureMeshRef?> meshRefs = new();

    private sealed record ContentLook(string Code, TagSet Tag, CompositeShape Shape);

    public override void Initialize(JsonObject properties)
    {
        base.Initialize(properties);
        emptyShape = properties["shape"].AsObject<CompositeShape>(null, collObj.Code.Domain);
        var byTag = properties["shapesByTag"];
        foreach (string tag in (byTag.Token as JObject)?.Properties().Select(p => p.Name) ?? [])
            contentLooks.Add(new(tag, SingleItemBagBehavior.ReadTag(tag),
                byTag[tag].AsObject(new CompositeShape(), collObj.Code.Domain)));
    }

    public override void OnLoaded(ICoreAPI coreApi)
    {
        base.OnLoaded(coreApi);
        api = coreApi;
    }

    /// <summary>Worn counterpart, for <see cref="AttachmentComposer.StackShapeSources"/>. Null for the item's own model.</summary>
    public static Shape? WornShape(ICoreAPI api, ItemStack stack)
        => stack.Collectible?.GetBehavior<EmptyBagShapeBehavior>()?.ShapeFor(api, stack);

    public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target,
        ref ItemRenderInfo renderinfo)
    {
        string key = LookKey(itemstack);
        if (!meshRefs.TryGetValue(key, out var meshRef))
            meshRefs[key] = meshRef = BuildMesh(capi, itemstack, capi.ItemTextureAtlas) is { } mesh
                ? capi.Render.UploadMultiTextureMesh(
                    AttachmentMesh.TagAtlas(mesh, capi.ItemTextureAtlas.AtlasTextures[0].TextureId))
                : null;
        if (meshRef != null) renderinfo.ModelRef = meshRef;
    }

    // Null makes callers draw the item's own model.
    public MeshData? GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos? atBlockPos)
        => api is ICoreClientAPI capi ? BuildMesh(capi, slot.Itemstack, targetAtlas) : null;

    public string GetMeshCacheKey(ItemSlot slot) => collObj.Code + LookKey(slot.Itemstack);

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
        string shownLook = LookKey(slot.Itemstack);
        // The client confirms the window a moment later, so allow for that before taking "not open" as closed.
        float grace = 3;
        long listener = 0;
        listener = be.RegisterGameTickListener(dt =>
        {
            if (slot.Itemstack?.Collectible == collObj && LookKey(slot.Itemstack) is var look && look != shownLook)
            {
                shownLook = look;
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
        foreach (var meshRef in meshRefs.Values) meshRef?.Dispose();
        meshRefs.Clear();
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
    {
        var composite = IsEmpty(stack) ? emptyShape : LookOf(stack)?.Shape;
        return AttachmentComposer.LoadShape(coreApi, composite?.Base?.ToString(), collObj.Code.Domain);
    }

    private string LookKey(ItemStack? stack)
    {
        if (IsEmpty(stack)) return "-empty";
        return LookOf(stack) is { } look ? "-" + look.Code : "";
    }

    private ContentLook? LookOf(ItemStack? stack)
        => contentLooks.Count > 0 && FirstItem(stack) is { } content
            ? contentLooks.FirstOrDefault(look => content.Collectible.GetTags(content).Overlaps(look.Tag))
            : null;

    private bool IsEmpty(ItemStack? stack)
        => stack != null && collObj.GetCollectibleInterface<IHeldBag>()?.IsEmpty(stack) == true;

    private ItemStack? FirstItem(ItemStack? stack)
    {
        var slots = BackpackSaveData.GetHeldSlots(stack?.Attributes);
        for (int i = 0; slots?.HasAttribute("slot-" + i) == true; i++)
        {
            if ((slots["slot-" + i] as ItemstackAttribute)?.value is not { StackSize: > 0 } content) continue;
            if (content.Collectible == null && api != null) content.ResolveBlockOrItem(api.World);
            if (content.Collectible != null) return content;
        }
        return null;
    }
}
