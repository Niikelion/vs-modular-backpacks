#nullable enable
using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Reads an addon's attachment settings from its stack, so stacks of one item can carry different ones.
/// Without a source that knows the stack, this is the collectible's own attribute.
/// </summary>
public static class AttachmentAttributes
{
    private static readonly object gate = new();

    // Replaced, never edited: in single player the server reads it while the client is still adding its own.
    private static System.Func<ItemStack, string, JsonObject?>[] sources = [];

    /// <summary>Adds a source of per-stack values: given a stack and an attribute name, the value or null.</summary>
    public static void AddSource(System.Func<ItemStack, string, JsonObject?> source)
    {
        lock (gate) sources = [.. sources, source];
    }

    /// <summary>Removes one registration of a source.</summary>
    public static void RemoveSource(System.Func<ItemStack, string, JsonObject?> source)
    {
        lock (gate)
        {
            int index = Array.IndexOf(sources, source);
            if (index >= 0) sources = [.. sources.Where((_, i) => i != index)];
        }
    }

    /// <summary>A top-level attribute of the stack's item; check <see cref="JsonObject.Exists"/>.</summary>
    public static JsonObject Read(ItemStack? stack, string key)
        => PerStack(stack, key) ?? stack?.Collectible?.Attributes?[key] ?? new JsonObject((Newtonsoft.Json.Linq.JToken?)null);

    /// <summary>The value a source gives this stack, or null when it only has its item's.</summary>
    public static JsonObject? PerStack(ItemStack? stack, string key)
    {
        if (stack == null) return null;
        foreach (var source in sources)
            if (source(stack, key) is { Exists: true } value) return value;
        return null;
    }
}
