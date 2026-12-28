#nullable enable
using System;
using Vintagestory.API.Common;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Helper for converting ItemStack to <see cref="IAttachment"/> node.
/// </summary>
public static class AttachmentFactory
{
    /// <summary>Builds a node from the complete state carried by its stack.</summary>
    public static IAttachment? For(ItemStack? itemStack, IWorldAccessor world,
        IAttachmentPoint? attachmentPoint = null)
    {
        if (itemStack?.Collectible is not { } collectible) return null;

        var builder = collectible.GetCollectibleInterface<IAttachmentBuilder>();
        IAttachment? attachment = null;
        try
        {
            attachment = builder?.Build(itemStack, world);
        }
        catch (Exception e)
        {
            AttachmentLog.WarnOnce(world.Api, $"Attachment builder failed for {collectible.Code}, treating it as a plain item: {e}");
        }
        attachment ??= new ItemAttachment(itemStack);
        if (attachmentPoint == null) return attachment;

        try { WithPointContext(attachment, attachmentPoint); }
        catch (Exception e)
        {
            AttachmentLog.WarnOnce(world.Api, $"{collectible.Code} failed to read its point {attachmentPoint.Code}: {e}");
        }
        return attachment;
    }

    /// <summary>Supplies optional parent-point metadata without adding it to the core attachment contract.</summary>
    public static IAttachment? WithPointContext(IAttachment? attachment, IAttachmentPoint point)
    {
        if (attachment is IAttachmentPointContextReceiver receiver)
            receiver.SetAttachmentPointContext(point);
        return attachment;
    }
}
