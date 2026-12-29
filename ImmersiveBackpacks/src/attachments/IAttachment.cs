#nullable enable
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

[System.Flags]
public enum AttachmentMirror
{
    None = 0,
    X = 1,
    Y = 2,
    Z = 4
}

/**
 * <summary>
 * A node in the attachment tree: something that can attach to a host AND host its own children — a tool on a
 * strap, a strap on a bag, a bag on an entity. Capabilities are optional facets: graphics (GetShape, mandatory),
 * nesting (Points), lifecycle (OnAttached/OnDetached, live hosts only). A node MUST be reconstructible from its
 * stack's tree state; live (BlockEntity/entity) hosts also get lifecycle and push invalidation, value (ItemStack)
 * hosts reconstruct per render and key caches on RenderKey. See [[attachment-system-design]].
 * </summary>
 */
public interface IAttachment
{
    /// <summary>The stack this node represents; its attribute tree is the node's persisted state. After changing it,
    /// tell the live host through <see cref="IAttachmentHost.OnAttachmentInvalidated"/>, or the change may not be
    /// saved. The contents of a bag belong to its host: here they are a copy from when the node was built.</summary>
    ItemStack Stack { get; }

    /// <summary>64-bit render-state key, folding this node's stack and its children recursively.</summary>
    ulong RenderKey { get; }

    /// <summary>This node renders geometry in its own local space, children are composed at their points (textures unresolved). Null opts the node out of worn rendering.
    /// The caller takes ownership and modifies the result, so return a fresh shape on every call, never a cached one.</summary>
    Shape? GetShape(ICoreAPI api);

    /// <summary>Points this node exposes for children (empty = leaf).</summary>
    IReadOnlyList<IAttachmentPoint> Points { get; }

    /// <summary>The child occupying a point, or null. Read-only view over tree state.</summary>
    IAttachment? GetAttached(string pointCode);

    /// <summary>Live-host attach, on both sides and again after a chunk load; store the host to push invalidation.
    /// Not called on value (ItemStack) hosts, nor on the extra nodes a host builds for rendering.</summary>
    void OnAttached(IAttachmentHost host);

    /// <summary>Live-host detach or unload, on the same instance that was attached; clear the host reference.</summary>
    void OnDetached();
}

/**
 * <summary>
 * Optional: a node that supplies its own placed/held mesh instead of a baked GetShape — the escape hatch for
 * collectibles whose look is more than a shape tesselation (the lantern's variant textures / glass / glow). Worn
 * still uses GetShape, so implementers supply both; shape-based attachments never implement it.
 * </summary>
 */
public interface IAttachmentMeshSource
{
    MeshData GetMesh(ICoreClientAPI capi);
}

/**
 * <summary>
 * A named place a child attaches. All geometry is in the owner's model space in block units, where 1 is one block
 * (16 shape units). Points loaded with <see cref="SlotDataLoader"/> take it from the slot_&lt;code&gt; markers of the
 * owner's shape; a point made by hand supplies its own, and no marker is looked up for it.
 * </summary>
 */
public interface IAttachmentPoint
{
    /// <summary>Unique among the owner's points. Occupants are saved under it, so renaming a point loses them.</summary>
    string Code { get; }

    /// <summary>A virtual point spans several real ones, its <see cref="MemberCodes"/>. It has no selection box of its
    /// own: players reach it through its members, and it and its members cannot be occupied together.</summary>
    bool IsVirtual { get; }

    /// <summary>Codes of the real points a virtual point spans; empty for a real point.</summary>
    IReadOnlyList<string> MemberCodes { get; }

    /// <summary>Whether this point accepts the given attachment (category match, or a custom rule).</summary>
    bool Accepts(IAttachment attachment);

    /// <summary>The selection box of a placed owner, in block units: a full block is 0 to 1, not 0 to 16.</summary>
    Cuboidf Box { get; }

    /// <summary>Where the occupant's model origin goes, in block units; usually the marker's pivot or the box centre.</summary>
    Vec3f Origin { get; }

    /// <summary>Transform applied to the occupant, in both the placed/held (mesh) and worn/entity (shape) contexts.</summary>
    AttachmentTransform Transform { get; }

    /// <summary>Axes along which the occupant's own offset and rotation are flipped, so one item transform fits both
    /// sides of an owner. The model itself is not mirrored, and <see cref="Transform"/> is not affected.</summary>
    AttachmentMirror Mirror { get; }

    void OnAttached(IAttachment child, IAttachmentHost host);

    void OnDetached();
}

/// <summary>Result of routing a host interaction to a child point.</summary>
public enum AttachmentPointInteractionResult
{
    Pass,
    Handled,
    Changed
}

/// <summary>Host-provided access to the held stack and storage owned by one attachment point.</summary>
public readonly record struct AttachmentPointInteractionContext(
    IWorldAccessor World,
    ItemSlot ActiveSlot,
    ItemSlot ContentSlot);

/// <summary>
/// Optional interaction facet for a point whose content can be manipulated directly while its owner is hosted.
/// The host only routes the point to its owned storage; the point defines the interaction semantics.
/// </summary>
public interface IAttachmentPointInteraction
{
    /// <summary>Whether the point can currently handle the supplied interaction.</summary>
    bool IsInteractionActive(in AttachmentPointInteractionContext context);

    /// <summary>Outline colour while active. Hosts must not call this for an inactive point.</summary>
    Vec4f GetInteractionColor(in AttachmentPointInteractionContext context);

    /// <summary>Interaction-help language code while active. Hosts must not call this for an inactive point.</summary>
    string GetInteractionHelpCode(in AttachmentPointInteractionContext context);

    AttachmentPointInteractionResult OnInteract(in AttachmentPointInteractionContext context);
}

/**
 * Abstraction over attachment host.
 */
public interface IAttachmentHost
{
    /**
     * Notifies the host that an attachment has been invalidated. The host saves the attachment's stack and redraws it.
     */
    void OnAttachmentInvalidated(IAttachment source);
}
