#nullable enable
using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// The simplest node: a bare stack that renders and hosts nothing — a tool on a strap, an item in a structure
/// slot, a sack on a bag. It's the default child type the composer wraps occupants in, so most attachments
/// need no bespoke class at all; a container only exists to declare tool/module points, and its occupants can
/// be these. Renders as its own (attached or display) shape via the base class.
/// </summary>
public sealed class ItemAttachment : AttachmentBase, IAttachmentPointContextReceiver
{
    public ItemAttachment(ItemStack stack) : base(stack) { }

    /// <summary>Tags of the hosting point, which can pick another attached shape.</summary>
    internal IReadOnlyList<string> PointTags { get; private set; } = [];

    public void SetAttachmentPointContext(IAttachmentPoint point)
        => PointTags = point is ITaggedAttachmentPoint tagged ? tagged.Tags : [];

    protected override void AppendOwnRenderState(ref AttachmentRenderKeyBuilder key)
    {
        base.AppendOwnRenderState(ref key);
        foreach (string tag in PointTags) key.Add(tag);
    }

    public override IReadOnlyList<IAttachmentPoint> Points => [];

    public override IAttachment? GetAttached(string pointCode) => null;
}
