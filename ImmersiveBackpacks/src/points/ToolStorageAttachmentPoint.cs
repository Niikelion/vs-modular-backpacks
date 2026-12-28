#nullable enable
using System;
using System.Globalization;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.MathTools;

namespace ImmersiveBackpacks.points;

/// <summary>A toolstrap point that hangs the player's held tool, hands its tool back, or exchanges the two.</summary>
internal sealed class ToolStorageAttachmentPoint(in SlotData slot)
    : CategoryAttachmentPoint(slot), IAttachmentPointInteraction
{
    private readonly Vec4f interactionColor = ParseColor(slot.Config["interactionColor"].AsString("#b3975b"));

    private HolderInteraction.Action Pending(in AttachmentPointInteractionContext context)
    {
        var world = context.World;
        return HolderInteraction.Pending(context.ActiveSlot, context.ContentSlot,
            held => AttachmentFactory.For(held, world) is { } candidate && Accepts(candidate));
    }

    public bool IsInteractionActive(in AttachmentPointInteractionContext context)
        => Pending(context) != HolderInteraction.Action.None;

    public Vec4f GetInteractionColor(in AttachmentPointInteractionContext context)
        => interactionColor;

    public string GetInteractionHelpCode(in AttachmentPointInteractionContext context)
        => HolderInteraction.HelpCode(Pending(context)) ?? "immersivemodularbackpacks:store-item";

    public AttachmentPointInteractionResult OnInteract(in AttachmentPointInteractionContext context)
    {
        var action = Pending(context);
        if (action == HolderInteraction.Action.None) return AttachmentPointInteractionResult.Pass;

        return HolderInteraction.Run(context.World, context.ActiveSlot, context.ContentSlot, action)
            ? AttachmentPointInteractionResult.Changed
            : AttachmentPointInteractionResult.Handled;
    }

    private static Vec4f ParseColor(string value)
    {
        string hex = value?.Trim().TrimStart('#') ?? "";
        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out uint rgb))
            throw new FormatException($"Invalid interaction color '{value}'. Expected #RRGGBB.");

        return new(
            ((rgb >> 16) & 0xff) / 255f,
            ((rgb >> 8) & 0xff) / 255f,
            (rgb & 0xff) / 255f,
            0.55f);
    }
}
