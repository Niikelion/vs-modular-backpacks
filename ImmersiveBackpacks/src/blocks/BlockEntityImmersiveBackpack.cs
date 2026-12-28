using System;
using System.Collections.Generic;
using System.Text;
using ImmersiveModularBackpacks.Attachments;
using ImmersiveBackpacks.inventory;
using ImmersiveBackpacks.points;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ImmersiveBackpacks.blocks;

internal readonly record struct AttachmentInteractionTarget(
    int OwnerPointIndex,
    int NestedPointIndex,
    string PointCode,
    int CargoSlotIndex,
    Cuboidf Box,
    IAttachmentPointInteraction Interaction);

public class BlockEntityImmersiveBackpack : BlockEntityOpenableContainer, IAttachmentHost
{
    private InventoryGeneric cargoInv = new(1, null, null);
    private BackpackSlotLayout.SlotSpec[] cargoLayout;   // layout cargoInv was built for; rebuild when it changes
    private BlockEntityImmersiveBackpackRenderer renderer;
    private byte[] lastEmittedLight;
    private readonly AttachmentRegistry liveNodes;

    public BlockEntityImmersiveBackpack() => liveNodes = new(this);

    public AssetLocation BackpackItemCode { get; private set; }
    public CategoryAttachmentPoint[] AttachmentPoints { get; private set; } = [];
    public ItemStack[] AttachedItems { get; private set; } = [];

    // Bag-stack attributes this block rebuilds itself, so they are not carried over verbatim. Deven's hide flag
    // only means something while the bag is selected in hand, so it is not carried over either, as before.
    private static readonly string[] ManagedStackAttributes =
        [BackpackSaveData.AddonsKey, BackpackSaveData.BackpackKey, "immersiveBackpacksHideAttachmentWhileSelected"];
    private const string ForeignStackAttributesKey = "foreignStackAttributes";

    /// <summary>
    /// The attributes of the placed bag stack that this mod does not manage (a name, a dye, another mod's data),
    /// kept as they were and put back on the stack the bag drops as. Add-on mods may read and change it while the
    /// bag is placed; call <c>MarkDirty(true)</c> after a change so it is saved and synced.
    /// </summary>
    public ITreeAttribute ForeignStackAttributes { get; private set; } = new TreeAttribute();

    /// <summary>
    /// Raised on both sides each time a placed bag replaces its cargo inventory: when it is placed or loaded, when
    /// an addon changes the slot layout, and when a sync brings a new layout. Handlers that hook the inventory
    /// (its <c>SlotModified</c> or <c>OnAcquireTransitionSpeed</c>, say) re-attach here. During a chunk load the
    /// block entity's Api may still be null.
    /// </summary>
    public static event Action<BlockEntityImmersiveBackpack> CargoInventoryChanged;

    /// <summary>Raised on the server after an addon is attached to a placed bag: the bag, the point code and the
    /// addon stack as it is now stored.</summary>
    public static event Action<BlockEntityImmersiveBackpack, string, ItemStack> AddonAttached;

    /// <summary>Raised on the server after an addon is taken off a placed bag: the bag, the point code and a copy of
    /// the addon stack as it was handed to the player.</summary>
    public static event Action<BlockEntityImmersiveBackpack, string, ItemStack> AddonDetached;

    /// <summary>The placed bag whose cargo inventory this is, or null when it is not one.</summary>
    public static BlockEntityImmersiveBackpack FromInventory(IInventory inventory, IWorldAccessor world)
        => inventory is InventoryBase { Pos: { } pos }
           && world?.BlockAccessor.GetBlockEntity(pos) is BlockEntityImmersiveBackpack be
           && be.Inventory == inventory
            ? be
            : null;

    // Horizontal placement orientation (radians), applied by the renderer.
    public float MeshAngleRad { get; set; }

    public override InventoryBase Inventory => cargoInv;
    public override string InventoryClassName => "immersivebackpack";

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);

        if (api is ICoreClientAPI capi)
        {
            renderer = new(Pos, capi, this);
            capi.Event.RegisterRenderer(renderer, EnumRenderStage.Opaque, "immersivebackpack");
        }

        // The chunk lighting engine reads GetLightHsv on load/placement; just record what it lit so a
        // later addon change can diff against it. Tracked per-side: client and server each run their own
        // lighting engine, so each must diff against what it last emitted.
        lastEmittedLight = ComputeLightHsv();
        SyncLiveNodes();
    }

    private void SyncLiveNodes() => liveNodes.Sync(Api, AttachmentPoints, AttachedItems, NodeAt);

    /// <summary>Brightest light emitted by the attached addons, or null. Read by Block.GetLightHsv.</summary>
    public byte[] ComputeLightHsv()
        => Api == null ? null : BackpackLight.Brightest(AttachedItems, Api.World.BlockAccessor);

    // Re-trigger chunk lighting when the emitted light changes: remove the old contribution, then
    // exchange the block with itself so the engine re-reads GetLightHsv (vanilla dynamic-light pattern,
    // see BlockEntityGroundStorage.LightUpdate). Runs on both sides: the server spreads light to
    // neighbours/other players, while the client owns the light actually rendered for the local player.
    private void UpdateEmittedLight()
    {
        if (Api == null) return;

        var old = lastEmittedLight;
        lastEmittedLight = ComputeLightHsv();
        if (LightEquals(old, lastEmittedLight)) return;

        if (old != null && old[2] > 0)
            Api.World.BlockAccessor.RemoveBlockLight(old, Pos);
        Api.World.BlockAccessor.ExchangeBlock(Block.Id, Pos);
    }

    private static bool LightEquals(byte[] a, byte[] b)
    {
        if (a == null || b == null) return a == b;
        return a[0] == b[0] && a[1] == b[1] && a[2] == b[2];
    }

    // Called by BackpackPlacementBehavior when the block is freshly placed.
    public void InitFromItemStack(ItemStack stack)
        => InitFromItemStack(stack, initializeInventory: true);

    internal void InitFromItemStack(ItemStack stack, bool initializeInventory)
    {
        BackpackItemCode = stack.Collectible.Code;
        LoadAttachmentConfig(Api, stack.Collectible);
        AttachedItems = new ItemStack[AttachmentPoints.Length];

        var foreign = stack.Attributes.Clone();
        foreach (string key in ManagedStackAttributes) foreign.RemoveAttribute(key);
        ForeignStackAttributes = foreign;

        var addonsTree = BackpackSaveData.GetAddons(stack.Attributes);
        if (addonsTree != null)
        {
            WarnOrphanedAddons(addonsTree, Api);
            for (int i = 0; i < AttachmentPoints.Length; i++)
            {
                var s = addonsTree.GetItemstack(AttachmentPoints[i].Code);
                if (s == null) continue;
                s.ResolveBlockOrItem(Api.World);
                AttachedItems[i] = s;
            }
        }

        cargoInv = NewCargoInv(Layout(), initializeInventory);
        CargoInventoryChanged?.Invoke(this);

        var slotsTree = BackpackSaveData.GetHeldSlots(stack.Attributes);
        if (slotsTree != null)
        {
            int realSlots = BackpackSlotLayout.RealSlotCount(cargoLayout);
            for (int i = 0; i < realSlots; i++)
            {
                var s = (slotsTree["slot-" + i] as ItemstackAttribute)?.value;
                if (s == null) continue;
                s.ResolveBlockOrItem(Api.World);
                cargoInv[i].Itemstack = s;
            }
        }
        FillSlotPoints(cargoInv, cargoLayout);

        SyncLiveNodes();
        UpdateEmittedLight();
        MarkDirty(true);
    }

    public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
    {
        int bodyBoxCount = Block.SelectionBoxes?.Length ?? 0;
        bool nestedTarget = TryGetInteractionTarget(
            blockSel.SelectionBoxIndex, bodyBoxCount, out var interactionTarget);
        int pointIndex = nestedTarget
            ? interactionTarget.OwnerPointIndex
            : PointIndexForSelectionBox(blockSel.SelectionBoxIndex, bodyBoxCount);

        // Shift + right-click is our attach/detach gesture (box 0 is the body, boxes 1+ are the points). Always
        // consume it so a held placeable addon can't place itself against the bag; only a point box attaches.
        if (byPlayer.Entity.Controls.ShiftKey)
        {
            if (pointIndex >= 0 && pointIndex < AttachmentPoints.Length && Api.Side == EnumAppSide.Server)
                OnPlayerInteractWithPoint(pointIndex, byPlayer);
            return true;
        }

        // Ctrl + right-click opens the cargo dialog (vanilla-style modifier); plain right-click picks the
        // whole pack back up.
        if (byPlayer.Entity.Controls.CtrlKey)
        {
            if (Api.Side == EnumAppSide.Client)
                OpenCargoDialog(byPlayer);
            return true;
        }

        // Nested interaction points claim their own hitboxes even while inactive, preventing the click from
        // falling through to backpack pickup. Colour, help, and mutation are active-only concerns.
        if (nestedTarget)
        {
            if (Api.Side == EnumAppSide.Server)
                RouteAttachmentInteraction(interactionTarget, byPlayer);
            return true;
        }

        // A plain click on a cargo-backed container attachment manipulates its visible contents. Shift remains
        // reserved for removing the attachment itself, while clicking the backpack body still picks it up.
        if (pointIndex >= 0 && HasInteractiveAttachmentContentAt(pointIndex))
        {
            if (Api.Side == EnumAppSide.Server)
                RouteAttachmentInteraction(pointIndex, byPlayer);
            return true;
        }

        // A plain click on a slot point hangs, takes or swaps its occupant when it can, and otherwise picks the
        // pack up as before: an empty hand on an empty point, or an item that doesn't go there.
        if (Api.Side == EnumAppSide.Server && !TryInteractWithSlotPoint(pointIndex, byPlayer))
            PickUp(byPlayer);
        return true;
    }

    // ---- slot points --------------------------------------------------------------------------------------
    // A slot point shows its occupant as one extra cargo slot, after every other one. AttachedItems stays the one
    // place the occupant is stored: the slot mirrors it, and a change made through the slot is written back to it.

    // The slot specs of this bag's slot points, in point order (BackpackSlotLayout.SlotPointSpecs).
    private BackpackSlotLayout.SlotSpec[] slotPointSpecs = [];

    private int PointIndexOf(string code)
    {
        for (int i = 0; i < AttachmentPoints.Length; i++)
            if (AttachmentPoints[i].Code == code) return i;
        return -1;
    }

    // The cargo slot that shows the given point, or -1 when it is not a slot point.
    private int SlotPointCargoIndex(int pointIndex)
    {
        if (pointIndex < 0 || pointIndex >= AttachmentPoints.Length || cargoLayout == null) return -1;
        string code = AttachmentPoints[pointIndex].Code;
        for (int i = BackpackSlotLayout.RealSlotCount(cargoLayout); i < cargoLayout.Length; i++)
            if (cargoLayout[i].PointCode == code) return i;
        return -1;
    }

    // Mirror AttachedItems into the slot points' slots. Direct assignment raises no SlotModified, so nothing
    // comes back through OnSlotPointModified.
    private void FillSlotPoints(InventoryGeneric inv, BackpackSlotLayout.SlotSpec[] layout)
    {
        if (inv == null || layout == null) return;
        for (int i = BackpackSlotLayout.RealSlotCount(layout); i < layout.Length && i < inv.Count; i++)
        {
            int point = PointIndexOf(layout[i].PointCode);
            inv[i].Itemstack = point >= 0 ? AttachedItems[point] : null;
        }
    }

    // Whether the stack may be the occupant of a slot point: the slot's tags let it in, and the point's
    // categories must accept it too. An addon with slots of its own would change the layout, so it never may.
    private bool SlotPointAccepts(int pointIndex, ItemStack stack)
        => stack != null
           && BackpackSlotLayout.AddonSlotCount(stack) == 0
           && AttachmentFactory.For(stack, Api.World) is { } candidate
           && AttachmentPoints[pointIndex].Accepts(candidate);

    // An item was put into, or taken out of, a slot point's slot: attach or detach it.
    private void OnSlotPointModified(InventoryGeneric inv, int slotId, string pointCode)
    {
        if (Api?.Side != EnumAppSide.Server || inv != cargoInv) return;
        int pointIndex = PointIndexOf(pointCode);
        if (pointIndex < 0) return;

        var stack = inv[slotId].Itemstack;
        var previous = AttachedItems[pointIndex];
        if (stack == previous) return;

        // Its tag let it in, but the point won't take it: it drops at the block. Whatever was there before has
        // already left the slot (to the player's cursor, say), so the point is empty now.
        bool rejected = stack != null && !SlotPointAccepts(pointIndex, stack);
        if (rejected)
        {
            AttachmentLog.WarnOnce(Api, $"{stack.Collectible.Code} has the tag of point {pointCode} on "
                + $"{BackpackItemCode}, but not a category it accepts, or it adds slots of its own.");
            inv[slotId].Itemstack = null;
        }

        var attached = rejected ? null : stack;
        AttachedItems[pointIndex] = attached;
        SyncLiveNodes();
        OnAttachmentContentChanged();

        if (rejected)
        {
            inv[slotId].MarkDirty();   // comes back here with an empty slot and an empty point, and stops
            Expel(stack, null);
        }
        if (previous != null) AddonDetached?.Invoke(this, pointCode, previous.Clone());
        if (attached != null) AddonAttached?.Invoke(this, pointCode, attached);
    }

    internal HolderInteraction.Action SlotPointActionAt(int pointIndex, ItemSlot activeSlot)
    {
        int slot = SlotPointCargoIndex(pointIndex);
        if (slot < 0 || activeSlot == null) return HolderInteraction.Action.None;
        var content = cargoInv[slot];
        return HolderInteraction.Pending(activeSlot, content,
            held => content.CanHold(new DummySlot(held)) && SlotPointAccepts(pointIndex, held));
    }

    private bool TryInteractWithSlotPoint(int pointIndex, IPlayer byPlayer)
    {
        var activeSlot = byPlayer.InventoryManager.ActiveHotbarSlot;
        var action = SlotPointActionAt(pointIndex, activeSlot);
        if (action == HolderInteraction.Action.None) return false;
        // The slot's SlotModified does the attaching or detaching.
        HolderInteraction.Run(Api.World, activeSlot, cargoInv[SlotPointCargoIndex(pointIndex)], action);
        return true;
    }

    // Plain right-click returns the whole pack (addons + cargo) to the player and clears the block.
    private void PickUp(IPlayer byPlayer)
    {
        var stack = CreateDropItemStack(Api.World);
        if (stack == null) return;
        Expel(stack, byPlayer);
        Api.World.BlockAccessor.SetBlock(0, Pos);
    }

    private void OnPlayerInteractWithPoint(int pointIndex, IPlayer byPlayer)
    {
        var activeSlot = byPlayer.InventoryManager.ActiveHotbarSlot;
        int occupiedPoint = AttachmentPointRouting.OccupiedPointAt(AttachmentPoints, AttachedItems, pointIndex);
        if (occupiedPoint >= 0)
        {
            Detach(occupiedPoint, byPlayer);
            return;
        }

        if (activeSlot.Empty) return;
        var candidate = AttachmentFactory.For(activeSlot.Itemstack, Api.World);
        int targetPoint = AttachmentPointRouting.AttachTargetAt(
            AttachmentPoints, AttachedItems, pointIndex, candidate);
        if (targetPoint >= 0) Attach(targetPoint, activeSlot, byPlayer);
    }

    private bool RouteAttachmentInteraction(int pointIndex, IPlayer byPlayer)
    {
        int occupiedPoint = AttachmentPointRouting.OccupiedPointAt(AttachmentPoints, AttachedItems, pointIndex);
        if (occupiedPoint < 0) return false;

        var node = NodeAt(occupiedPoint);
        var (offset, count) = BackpackSlotLayout.AddonRanges(GetBaseSlots(), AttachedItems)[occupiedPoint];
        if (node == null) return false;

        bool offered = false;
        int pointCount = Math.Min(node.Points.Count, count);
        for (int i = 0; i < pointCount; i++)
        {
            if (node.Points[i] is not IAttachmentPointInteraction interaction) continue;
            offered = true;
            var context = new AttachmentPointInteractionContext(
                Api.World, byPlayer.InventoryManager.ActiveHotbarSlot, cargoInv[offset + i]);
            if (!interaction.IsInteractionActive(context)) continue;
            var result = interaction.OnInteract(context);
            if (result == AttachmentPointInteractionResult.Pass) continue;
            if (result == AttachmentPointInteractionResult.Changed) OnAttachmentContentChanged();
            return true;
        }

        // An interactable attachment consumes clicks even when empty, full, or given an incompatible item.
        return offered;
    }

    private bool RouteAttachmentInteraction(AttachmentInteractionTarget target, IPlayer byPlayer)
    {
        var context = InteractionContext(target, byPlayer.InventoryManager.ActiveHotbarSlot);
        if (!target.Interaction.IsInteractionActive(context)) return true;

        var result = target.Interaction.OnInteract(context);
        if (result == AttachmentPointInteractionResult.Changed) OnAttachmentContentChanged();
        return result != AttachmentPointInteractionResult.Pass;
    }

    private void Attach(int pointIndex, ItemSlot activeSlot, IPlayer byPlayer)
    {
        var oldAttached = (ItemStack[])AttachedItems.Clone();
        var point = AttachmentPoints[pointIndex];
        var addon = activeSlot.Itemstack.Clone();
        addon.StackSize = 1;
        AttachedItems[pointIndex] = addon;
        activeSlot.TakeOut(1);
        activeSlot.MarkDirty();

        RebuildCargo(oldAttached, byPlayer);
        LoadAddonIntoCargo(addon, point.Code);

        SyncLiveNodes();
        OnAttachmentContentChanged();
        AddonAttached?.Invoke(this, point.Code, addon);
    }

    private void Detach(int pointIndex, IPlayer byPlayer)
    {
        var oldAttached = (ItemStack[])AttachedItems.Clone();
        var point = AttachmentPoints[pointIndex];
        var addon = AttachedItems[pointIndex];
        liveNodes.Detach(Api, point.Code);

        if (addon.Collectible?.GetCollectibleInterface<IHeldBag>() != null)
            StoreCargoIntoAddon(addon, point.Code);

        addon.Attributes.RemoveAttribute(BackpackLight.LightOffAttribute);
        var detached = AddonDetached == null ? null : addon.Clone();   // giving it may merge it into another stack
        Expel(addon, byPlayer);
        AttachedItems[pointIndex] = null;
        RebuildCargo(oldAttached, byPlayer);
        OnAttachmentContentChanged();
        if (detached != null) AddonDetached?.Invoke(this, point.Code, detached);
    }

    // The single coarse re-derive after an attachment's content changes (attach/detach or nested content):
    // re-light, re-mesh, persist + sync. The design's IAttachmentHost
    // push routes here too. Re-lighting and MarkDirty run on both sides; the renderer exists only client-side
    // (server relights + syncs, the sync re-marks the client renderer via FromTreeAttributes anyway).
    private void OnAttachmentContentChanged()
    {
        UpdateEmittedLight();
        renderer?.MarkDirty();
        MarkDirty(true);
    }

    /// <summary>IAttachmentHost: a hosted attachment reports its content changed. Coarse by design — re-derive
    /// everything content-derived (model, light, save); layout changes are attach/detach, handled separately.</summary>
    public void OnAttachmentInvalidated(IAttachment source) => OnAttachmentContentChanged();

    // Hand a stack back to the interacting player, dropping it at the block if their inventory is full.
    private void Expel(ItemStack stack, IPlayer byPlayer)
    {
        if (stack == null) return;
        if (byPlayer != null && byPlayer.InventoryManager.TryGiveItemstack(stack)) return;
        Api?.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
    }

    // Cargo slot indices (into the current cargoInv) contributed by the addon at the given point.
    private List<int> CargoSlotIndices(string pointCode, ItemStack[] attached)
    {
        var owners = SlotOwners(attached);
        var indices = new List<int>();
        int count = cargoInv?.Count ?? 0;
        for (int i = 0; i < owners.Count && i < count; i++)
            if (owners[i] == pointCode) indices.Add(i);
        return indices;
    }

    // Move a freshly-attached bag's stored contents into the cargo slots it now owns, then strip them from
    // the bag stack. While attached, the unified cargo inventory is the single home for those items (so the
    // bag is not persisted with a duplicate copy and the items are not re-imported on reload).
    private void LoadAddonIntoCargo(ItemStack addon, string pointCode)
    {
        var slots = AddonSlotsTree(addon, create: false);
        if (slots == null) return;

        var indices = CargoSlotIndices(pointCode, AttachedItems);
        for (int k = 0; k < indices.Count; k++)
        {
            var s = (slots["slot-" + k] as ItemstackAttribute)?.value;
            if (s == null) continue;
            s.ResolveBlockOrItem(Api.World);
            cargoInv[indices[k]].Itemstack = s;
        }
        addon.Attributes.GetTreeAttribute(BackpackSaveData.BackpackKey)
            ?.RemoveAttribute(BackpackSaveData.SlotsKey);
    }

    // Move the cargo from a bag's owned slots back inside the bag stack (vanilla IHeldBag layout) and clear
    // those cargo slots, so the detached bag carries its contents and RebuildCargo won't also expel them.
    private void StoreCargoIntoAddon(ItemStack addon, string pointCode)
    {
        var indices = CargoSlotIndices(pointCode, AttachedItems);
        var slots = new TreeAttribute();
        for (int k = 0; k < indices.Count; k++)
        {
            slots["slot-" + k] = new ItemstackAttribute(cargoInv[indices[k]].Itemstack);
            cargoInv[indices[k]].Itemstack = null;
        }

        var backpack = addon.Attributes.GetTreeAttribute(BackpackSaveData.BackpackKey);
        if (backpack == null)
        {
            backpack = new TreeAttribute();
            addon.Attributes[BackpackSaveData.BackpackKey] = backpack;
        }
        backpack[BackpackSaveData.SlotsKey] = slots;
    }

    // The vanilla IHeldBag content tree on a bag stack: backpack -> slots -> slot-{i}.
    private static ITreeAttribute AddonSlotsTree(ItemStack addon, bool create)
    {
        var backpack = addon.Attributes.GetTreeAttribute(BackpackSaveData.BackpackKey);
        if (backpack == null)
        {
            if (!create) return null;
            backpack = new TreeAttribute();
            addon.Attributes[BackpackSaveData.BackpackKey] = backpack;
        }
        var slots = backpack.GetTreeAttribute(BackpackSaveData.SlotsKey);
        if (slots == null)
        {
            if (!create) return null;
            slots = new TreeAttribute();
            backpack[BackpackSaveData.SlotsKey] = slots;
        }
        return slots;
    }

    /// <summary>
    /// Whether a shift+right-click holding <paramref name="stack"/> would attach it at this point: the point
    /// must be free (an occupied one detaches instead) and the stack's category accepted. The block's
    /// selection-box tint asks this to colour the slot the player is pointing at.
    /// </summary>
    public bool CanAccept(int pointIndex, ItemStack stack)
    {
        if (stack == null) return false;
        var candidate = AttachmentFactory.For(stack, Api.World);
        return AttachmentPointRouting.AttachTargetAt(
            AttachmentPoints, AttachedItems, pointIndex, candidate) >= 0;
    }

    public int PointIndexForSelectionBox(int selectionBoxIndex, int bodyBoxCount)
        => AttachmentPointRouting.PointForSelectionBox(AttachmentPoints, selectionBoxIndex, bodyBoxCount);

    internal IReadOnlyList<AttachmentInteractionTarget> InteractionTargets()
    {
        if (Api == null || cargoInv == null) return [];

        var targets = new List<AttachmentInteractionTarget>();
        var ranges = BackpackSlotLayout.AddonRanges(GetBaseSlots(), AttachedItems);
        for (int ownerIndex = 0; ownerIndex < AttachedItems.Length; ownerIndex++)
        {
            var node = NodeAt(ownerIndex);
            if (node == null) continue;

            var (offset, count) = ranges[ownerIndex];
            int pointCount = Math.Min(node.Points.Count, count);
            for (int nestedIndex = 0; nestedIndex < pointCount; nestedIndex++)
            {
                var point = node.Points[nestedIndex];
                if (point.IsVirtual || point is not IAttachmentPointInteraction interaction) continue;
                targets.Add(new(
                    ownerIndex,
                    nestedIndex,
                    point.Code,
                    offset + nestedIndex,
                    AttachmentComposer.TransformChildBox(AttachmentPoints[ownerIndex], node, point.Box),
                    interaction));
            }
        }
        return targets;
    }

    internal bool TryGetInteractionTarget(int selectionBoxIndex, int bodyBoxCount,
        out AttachmentInteractionTarget target)
    {
        int interactionIndex = selectionBoxIndex - bodyBoxCount;
        foreach (var point in AttachmentPoints)
            if (!point.IsVirtual) interactionIndex--;

        var targets = InteractionTargets();
        if (interactionIndex >= 0 && interactionIndex < targets.Count)
        {
            target = targets[interactionIndex];
            return true;
        }

        target = default;
        return false;
    }

    internal bool TryGetActiveInteractionAtPoint(int realPointIndex, ItemSlot activeSlot,
        out AttachmentInteractionTarget target)
    {
        int ownerIndex = AttachmentPointRouting.OccupiedPointAt(
            AttachmentPoints, AttachedItems, realPointIndex);
        foreach (var candidate in InteractionTargets())
        {
            if (candidate.OwnerPointIndex != ownerIndex) continue;
            var context = InteractionContext(candidate, activeSlot);
            if (!candidate.Interaction.IsInteractionActive(context)) continue;
            target = candidate;
            return true;
        }

        target = default;
        return false;
    }

    internal AttachmentPointInteractionContext InteractionContext(
        AttachmentInteractionTarget target, ItemSlot activeSlot)
        => new(Api.World, activeSlot, cargoInv[target.CargoSlotIndex]);

    public int OccupiedPointAt(int realPointIndex)
        => AttachmentPointRouting.OccupiedPointAt(AttachmentPoints, AttachedItems, realPointIndex);

    public IReadOnlyList<IAttachmentPoint> AvailablePointsAt(int realPointIndex)
        => AttachmentPointRouting.AvailablePointsAt(AttachmentPoints, AttachedItems, realPointIndex);

    public bool HasInteractiveAttachmentContentAt(int realPointIndex)
    {
        int occupiedPoint = AttachmentPointRouting.OccupiedPointAt(AttachmentPoints, AttachedItems, realPointIndex);
        if (occupiedPoint < 0) return false;
        int count = BackpackSlotLayout.AddonRanges(GetBaseSlots(), AttachedItems)[occupiedPoint].count;
        var node = NodeAt(occupiedPoint);
        if (node == null) return false;
        int pointCount = Math.Min(node.Points.Count, count);
        for (int i = 0; i < pointCount; i++)
            if (node.Points[i] is IAttachmentPointInteraction) return true;
        return false;
    }

    private void OpenCargoDialog(IPlayer byPlayer)
    {
        // cargoInv never shrinks below one slot, but a slotless bag would hide whatever is put in it.
        if (cargoLayout is not { Length: > 0 }) return;
        int cols = Math.Max(1, Math.Min(4, cargoInv.Count));
        string title = Lang.Get("immersivemodularbackpacks:cargo-dialog-title");
        toggleInventoryDialogClient(byPlayer, () =>
            new GuiDialogBlockEntityInventory(title, Inventory, Pos, cols, Api as ICoreClientAPI));
    }

    public ItemStack CreateDropItemStack(IWorldAccessor world)
    {
        // Null before the BE is initialised/synced (e.g. the block-info HUD picking the block the same frame
        // it appears, before FromTreeAttributes runs) - GetItem(null) would throw.
        if (BackpackItemCode == null) return null;
        var item = world.GetItem(BackpackItemCode);
        if (item == null) return null;
        var stack = new ItemStack(item);

        // Before the managed keys below, so they always win.
        foreach (var (key, value) in ForeignStackAttributes)
            stack.Attributes[key] = value.Clone();

        if (AttachedItems.Length > 0)
        {
            var addonsTree = new TreeAttribute();
            for (int i = 0; i < AttachmentPoints.Length; i++)
            {
                if (AttachedItems[i] == null) continue;
                addonsTree.SetItemstack(AttachmentPoints[i].Code, AttachedItems[i]);
            }
            BackpackSaveData.SetAddons(stack.Attributes, addonsTree);
        }

        // Vanilla IHeldBag layout (backpack -> slots -> slot-{i}) so the worn bag reads the same cargo. Slot points'
        // slots are left out: their occupants already travel in placed_addons.
        var slotsTree = new TreeAttribute();
        int realSlots = cargoLayout == null ? cargoInv.Count : BackpackSlotLayout.RealSlotCount(cargoLayout);
        for (int i = 0; i < realSlots && i < cargoInv.Count; i++)
            slotsTree["slot-" + i] = new ItemstackAttribute(cargoInv[i].Itemstack);
        BackpackSaveData.SetHeldSlots(stack.Attributes, slotsTree);

        return stack;
    }

    // Slot layout (base slots + addon slots, each with its vanilla flags/tags/color) shared with the worn-bag
    // IHeldBag implementation so the placed dialog and the worn bag look and store identically.
    private BackpackSlotLayout.SlotSpec[] Layout()
        => BackpackSlotLayout.Build(BagAttributes(), GetBaseSlots(), AttachedItems, slotPointSpecs);

    private InventoryGeneric NewCargoInv(BackpackSlotLayout.SlotSpec[] layout, bool initialize = true)
    {
        cargoLayout = layout;
        int size = Math.Max(1, layout.Length);
        var inv = new InventoryGeneric(size, null, null,
            (slotId, slotInv) => slotId < layout.Length
                ? BackpackSlotLayout.CreateDialogSlot(slotInv, layout[slotId])
                : new(slotInv));

        if (initialize && Api != null)
            inv.LateInitialize(InventoryClassName + "-" + Pos.X + "/" + Pos.Y + "/" + Pos.Z, Api);
        // Vanilla sets this once, in Initialize, on the inventory of that moment; FromInventory needs it on each.
        if (Pos != null) inv.Pos = Pos.Copy();

        // A toolstrap renders the tools in the cargo slots it owns, so a cargo edit can change the model. Mark
        // the renderer dirty (client-only; renderer is null server-side) — its reconcile keys on each addon's
        // RenderKey, so only the addon whose cargo changed re-meshes, not all of them. On the server, also
        // push the BE state so a cargo edit by ANY player (e.g. a remote client's dialog) reaches other clients
        // - without this the rendered tools and other clients' view stay stale until they reopen the dialog.
        inv.SlotModified += slotId =>
        {
            string pointCode = slotId < layout.Length ? layout[slotId].PointCode : null;
            if (pointCode != null) OnSlotPointModified(inv, slotId, pointCode);
            renderer?.MarkDirty();
            if (Api?.Side == EnumAppSide.Server) MarkDirty(true);
        };
        return inv;
    }

    private static bool LayoutEquals(BackpackSlotLayout.SlotSpec[] a, BackpackSlotLayout.SlotSpec[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;   // SlotSpec is a record: value equality
        return true;
    }

    /// <summary>
    /// The unified-cargo stacks the addon at the given attachment point owns, in slot order — a toolstrap's
    /// rendered tools. Null when the point has no addon or the addon contributes no slots. The placed renderer
    /// projects this through the addon's <c>IHeldBag</c> contract so the toolstrap composes its tools.
    /// </summary>
    // The live-host attachment node for the addon at a point (its owned cargo composed in), or null if empty.
    private IAttachment NodeAt(int pointIndex)
    {
        if (pointIndex < 0 || pointIndex >= AttachedItems.Length) return null;
        var addon = AttachedItems[pointIndex];
        return addon == null ? null : BackpackAttachmentFactory.For(
            addon, Api.World, OwnedCargo(pointIndex), AttachmentPoints[pointIndex]);
    }

    public IReadOnlyList<ItemStack> OwnedCargo(int pointIndex)
    {
        if (cargoInv == null || pointIndex < 0 || pointIndex >= AttachedItems.Length) return null;
        var (off, count) = BackpackSlotLayout.AddonRanges(GetBaseSlots(), AttachedItems)[pointIndex];
        if (count <= 0) return null;

        var owned = new List<ItemStack>(count);
        for (int k = 0; k < count && off + k < cargoInv.Count; k++)
            owned.Add(cargoInv[off + k].Itemstack);
        return owned;
    }

    /// <summary>The number of the bag's own slots, which come first in <see cref="Inventory"/>.</summary>
    public int BaseSlotCount => GetBaseSlots();

    /// <summary>Who owns a slot of <see cref="Inventory"/>, or null when the index is outside the layout.</summary>
    public BackpackSlotLayout.SlotOwner? Locate(int cargoSlotIndex)
    {
        var codes = new string[AttachmentPoints.Length];
        for (int i = 0; i < codes.Length; i++) codes[i] = AttachmentPoints[i].Code;
        var slotPointCodes = new string[slotPointSpecs.Length];
        for (int i = 0; i < slotPointCodes.Length; i++) slotPointCodes[i] = slotPointSpecs[i].PointCode;
        return BackpackSlotLayout.Locate(GetBaseSlots(), codes, AttachedItems, cargoSlotIndex, slotPointCodes);
    }

    /// <summary>The owner of each slot of <see cref="Inventory"/>: "" for a base slot, else the code of the
    /// attachment point whose addon adds it, or, for the slots after those, of the slot point it shows.</summary>
    public IReadOnlyList<string> SlotOwners()
    {
        var owners = SlotOwners(AttachedItems);
        foreach (var spec in slotPointSpecs) owners.Add(spec.PointCode);
        return owners;
    }

    // Owner key per cargo slot for a given attachment set, aligned 1:1 with BackpackSlotLayout.Build:
    // "" for a base slot, otherwise the attachment-point code that contributed the slot. Lets RebuildCargo
    // keep each item with the addon (or base) it belongs to even though an addon's slots sit mid-layout.
    private List<string> SlotOwners(ItemStack[] attached)
    {
        var owners = new List<string>();
        for (int i = 0; i < GetBaseSlots(); i++) owners.Add("");
        for (int i = 0; i < AttachmentPoints.Length; i++)
        {
            int qty = BackpackSlotLayout.AddonSlotCount(attached[i]);
            for (int j = 0; j < qty; j++) owners.Add(AttachmentPoints[i].Code);
        }
        return owners;
    }

    // Resize cargo for the current AttachedItems while moving each item to the slot run owned by the same
    // base/addon it was in. Items whose owning addon was just detached are expelled (to the player, else
    // dropped) instead of silently sliding into a neighboring addon's differently filtered slots.
    private void RebuildCargo(ItemStack[] oldAttached, IPlayer byPlayer)
    {
        var newInv = NewCargoInv(Layout());
        var oldOwners = SlotOwners(oldAttached);
        var newOwners = SlotOwners(AttachedItems);

        // New slot indices grouped by owner, in order.
        var newSlotsByOwner = new Dictionary<string, List<int>>();
        for (int i = 0; i < newOwners.Count; i++)
        {
            if (!newSlotsByOwner.TryGetValue(newOwners[i], out var slots))
                newSlotsByOwner[newOwners[i]] = slots = [];
            slots.Add(i);
        }

        // Every stack keeps its position within its owner, so a tool stays in the loop it was put in. Slot points'
        // slots, after the others, are skipped: their occupants live in AttachedItems and are mirrored below.
        var seen = new Dictionary<string, int>();
        int oldCount = cargoInv?.Count ?? 0;
        for (int oldIdx = 0; oldIdx < oldCount; oldIdx++)
        {
            if (oldIdx >= oldOwners.Count && oldIdx - oldOwners.Count < slotPointSpecs.Length) continue;
            string owner = oldIdx < oldOwners.Count ? oldOwners[oldIdx] : "";
            int pos = seen.GetValueOrDefault(owner, 0);
            seen[owner] = pos + 1;

            var stack = cargoInv?[oldIdx]?.Itemstack;
            if (stack == null) continue;

            if (newSlotsByOwner.TryGetValue(owner, out var slots) && pos < slots.Count)
                newInv[slots[pos]].Itemstack = stack;
            else
                Expel(stack, byPlayer);
        }

        // Before the swap, which shows the new inventory to anyone who has the bag open.
        FillSlotPoints(newInv, cargoLayout);
        SwapCargo(newInv);
    }

    // The old inventory's slots still hold the moved stacks, so anyone who has it open could take them twice.
    // Move those players to the new inventory and empty the old one.
    private void SwapCargo(InventoryGeneric newInv)
    {
        var old = cargoInv;
        cargoInv = newInv;
        CargoInventoryChanged?.Invoke(this);
        if (Api?.Side != EnumAppSide.Server || old == null) return;

        string[] viewers = [.. old.openedByPlayerGUIds ?? []];
        foreach (string uid in viewers)
        {
            var manager = Api.World.PlayerByUid(uid)?.InventoryManager;
            manager?.CloseInventory(old);
            manager?.OpenInventory(newInv);
        }
        foreach (var slot in old) slot.Itemstack = null;
    }

    // Attributes of the bag item this block was placed from - the source of both its base slot count and,
    // for a compat patch that sets them, its base slots' storage flags/color.
    private JsonObject BagAttributes()
        => BackpackItemCode == null ? null : Api?.World.GetItem(BackpackItemCode)?.Attributes;

    private int GetBaseSlots()
        => BagAttributes()?["backpack"]?["quantitySlots"]?.AsInt(0) ?? 0;

    private void LoadAttachmentConfig(ICoreAPI api, CollectibleObject coll)
    {
        var ibAttr = coll.Attributes?["immersiveBackpack"];
        var pointsJson = ibAttr?["attachmentPoints"];
        if (pointsJson is not { Exists: true })
        {
            AttachmentPoints = [];
            slotPointSpecs = [];
            return;
        }

        // Use the passed api: during FromTreeAttributes the BE's own Api is not set yet.
        string shapeBase = (coll as Item)?.Shape?.Base?.ToString() ?? (coll as Block)?.Shape?.Base?.ToString();
        var slots = SlotDataLoader.Load(api, coll, pointsJson, shapeBase);
        var points = new List<CategoryAttachmentPoint>();
        foreach (var slot in slots)
            points.Add(new CategoryAttachmentPoint(slot));
        AttachmentPoints = [.. points];
        slotPointSpecs = BackpackSlotLayout.SlotPointSpecs(api, coll, slots);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);

        tree.SetString("backpackItemCode", BackpackItemCode?.ToString() ?? "");
        tree.SetFloat("meshAngle", MeshAngleRad);
        tree[ForeignStackAttributesKey] = ForeignStackAttributes.Clone();

        var addonsTree = new TreeAttribute();
        for (int i = 0; i < AttachmentPoints.Length; i++)
        {
            if (AttachedItems[i] == null) continue;
            addonsTree.SetItemstack(AttachmentPoints[i].Code, AttachedItems[i]);
        }
        BackpackSaveData.SetAddons(tree, addonsTree);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
    {
        BackpackItemCode = new(tree.GetString("backpackItemCode", "game:linensack"));
        MeshAngleRad = tree.GetFloat("meshAngle", 0f);
        // Bags placed before this key existed have none to restore, so an empty tree loses nothing.
        ForeignStackAttributes = tree.GetTreeAttribute(ForeignStackAttributesKey)?.Clone() ?? new TreeAttribute();
        var item = worldForResolving.GetItem(BackpackItemCode);
        if (item != null) LoadAttachmentConfig(worldForResolving.Api, item);

        var addonsTree = BackpackSaveData.GetAddons(tree);
        AttachedItems = new ItemStack[AttachmentPoints.Length];
        if (addonsTree != null)
        {
            WarnOrphanedAddons(addonsTree, worldForResolving.Api);
            for (int i = 0; i < AttachmentPoints.Length; i++)
            {
                var s = addonsTree.GetItemstack(AttachmentPoints[i].Code);
                if (s == null) continue;
                s.ResolveBlockOrItem(worldForResolving);
                AttachedItems[i] = s;
            }
        }

        int baseSlots = item?.Attributes?["backpack"]?["quantitySlots"]?.AsInt(0) ?? 0;
        // Rebuild on any layout change, not just a slot-count change, so swapping an addon for another with the
        // same count but different flags/tags/color refreshes each slot on the client.
        var layout = BackpackSlotLayout.Build(item?.Attributes, baseSlots, AttachedItems, slotPointSpecs);
        bool layoutChanged = !LayoutEquals(cargoLayout, layout);
        if (layoutChanged)
        {
            cargoInv = NewCargoInv(layout);
            CargoInventoryChanged?.Invoke(this);
        }

        base.FromTreeAttributes(tree, worldForResolving);
        // The saved inventory holds a copy of each slot point's occupant too; placed_addons is what counts.
        FillSlotPoints(cargoInv, cargoLayout);
        renderer?.MarkDirty();

        // Attachment changes are processed server-side and reach the client only through this sync. The
        // client renders its own world lighting, so re-run the light diff here to make a freshly attached
        // (or removed) torch glow without relogging. Server already relights in OnAttachmentChanged; guard
        // to client so load-time calls (Api still null) and server are unaffected.
        if (Api?.Side == EnumAppSide.Client)
        {
            SyncLiveNodes();
            UpdateEmittedLight();
            // The cargo inventory instance was just replaced; an open dialog still points at the old one and
            // shows stale slots. Rebind it to the new inventory so attaching/detaching a slot-bearing addon
            // updates the open UI live instead of requiring the player to close and reopen it.
            if (layoutChanged) RebindOpenDialog();
        }
    }

    private void WarnOrphanedAddons(ITreeAttribute addons, ICoreAPI api)
    {
        var known = new HashSet<string>();
        foreach (var point in AttachmentPoints) known.Add(point.Code);
        foreach (var entry in addons)
            if (!known.Contains(entry.Key) && entry.Value is ItemstackAttribute { value: not null })
                api?.Logger.Warning("Dropping orphaned attachment {0} from point {1} on {2}.",
                    entry.Value, entry.Key, BackpackItemCode);
    }

    // Reopen the cargo dialog against the current inventory when one is open and the slot layout just changed.
    private void RebindOpenDialog()
    {
        if (invDialog == null || Api is not ICoreClientAPI capi) return;
        var byPlayer = capi.World.Player;
        invDialog.TryClose();          // OnClosed nulls invDialog and notifies the server we closed
        OpenCargoDialog(byPlayer);     // reopen bound to the new cargoInv
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        liveNodes.Clear(Api);
        renderer?.Dispose();
    }

    public override void OnBlockRemoved()
    {
        // Our light is emitted dynamically via GetLightHsv (the block's own static LightHsv is 0), so the
        // engine's default block-removal relight - which keys off the static value - never un-spreads it,
        // leaving an orphan glow with no source in the lightmap. Remove our contribution explicitly. Runs on
        // both sides (each owns its lighting engine); RemoveBlockLight re-floods from remaining sources so a
        // redundant call is harmless.
        if (lastEmittedLight != null && lastEmittedLight[2] > 0)
            Api?.World.BlockAccessor.RemoveBlockLight(lastEmittedLight, Pos);

        base.OnBlockRemoved();
        liveNodes.Clear(Api);
        renderer?.Dispose();
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) { }
}
