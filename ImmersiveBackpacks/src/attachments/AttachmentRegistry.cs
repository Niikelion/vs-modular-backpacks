#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// The live nodes of one host. Nodes are rebuilt freely for rendering and interaction, so a host keeps this
/// registry to guarantee that <see cref="IAttachment.OnDetached"/> reaches the same instance that received
/// <see cref="IAttachment.OnAttached"/>, exactly once, including across chunk loads and client syncs.
/// </summary>
public sealed class AttachmentRegistry(IAttachmentHost host)
{
    private readonly record struct Entry(IAttachmentPoint Point, IAttachment Node, ItemStack Stack);

    private readonly Dictionary<string, Entry> live = new();

    /// <summary>The live node at a point, or null.</summary>
    public IAttachment? Get(string pointCode) => live.TryGetValue(pointCode, out var entry) ? entry.Node : null;

    /// <summary>Detaches nodes whose occupant left or changed, then attaches the new occupants.</summary>
    public void Sync(ICoreAPI api, IReadOnlyList<IAttachmentPoint> points, IReadOnlyList<ItemStack?> occupants,
        System.Func<int, IAttachment?> buildNode)
    {
        var occupied = new Dictionary<string, ItemStack>();
        for (int i = 0; i < points.Count && i < occupants.Count; i++)
            if (occupants[i] is { } stack) occupied[points[i].Code] = stack;

        foreach (var (code, entry) in live.ToArray())
            if (!occupied.TryGetValue(code, out var stack) || !Same(api, entry.Stack, stack))
                Detach(api, code);

        for (int i = 0; i < points.Count && i < occupants.Count; i++)
        {
            if (occupants[i] is not { } stack || live.ContainsKey(points[i].Code)) continue;
            var point = points[i];
            IAttachment? node;
            try { node = buildNode(i); }
            catch (Exception e)
            {
                AttachmentLog.WarnOnce(api, $"Could not build {stack.Collectible?.Code} at {point.Code}: {e}");
                continue;
            }
            if (node == null) continue;

            live[point.Code] = new(point, node, stack);
            Notify(api, node, () => node.OnAttached(host));
            Notify(api, node, () => point.OnAttached(node, host));
        }
    }

    public void Detach(ICoreAPI? api, string pointCode)
    {
        if (!live.Remove(pointCode, out var entry)) return;
        Notify(api, entry.Node, entry.Point.OnDetached);
        Notify(api, entry.Node, entry.Node.OnDetached);
    }

    /// <summary>Detaches everything; call when the host unloads or is removed.</summary>
    public void Clear(ICoreAPI? api)
    {
        foreach (string code in live.Keys.ToArray()) Detach(api, code);
    }

    private static bool Same(ICoreAPI api, ItemStack a, ItemStack b)
        => ReferenceEquals(a, b) || a.Class == b.Class && a.Id == b.Id
            && a.Attributes.Equals(api.World, b.Attributes, GlobalConstants.IgnoredStackAttributes);

    // A hook that throws must not leave the host half attached, or lose the item it was handling.
    private static void Notify(ICoreAPI? api, IAttachment node, Action hook)
    {
        try { hook(); }
        catch (Exception e)
        {
            AttachmentLog.WarnOnce(api, $"Attachment hook failed for {node.Stack?.Collectible?.Code}: {e}");
        }
    }
}
