#nullable enable
using System;
using System.Collections.Concurrent;
using System.Linq;
using ImmersiveModularBackpacks.Attachments;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ImmersiveBackpacks.points;

/// <summary>Reads the backpack mod's custom attachment-category attributes.</summary>
public static class AttachmentCategories
{
    private const string Key = "immersiveBackpackAttachment";

    private static readonly ConcurrentDictionary<CollectibleObject, string[]> cache = new();

    public static string[] Of(ItemStack? stack)
        => stack?.Collectible == null ? []
            : AttachmentAttributes.PerStack(stack, Key) is { } own ? Read(own["category"])
            : cache.GetOrAdd(stack.Collectible, c => Read(c.Attributes?[Key]["category"]));

    /// <summary>Whether any stack of this could be an addon, including when only some variants are.</summary>
    public static bool MayAttach(CollectibleObject collectible)
        => collectible.Attributes?.Token is JObject attributes
            && (attributes[Key] != null || attributes.PropertyValues().Any(v => v is JObject typed && typed[Key] != null));

    public static bool Accepts(string[] accepted, ItemStack? addon)
    {
        if (accepted is not { Length: > 0 }) return false;
        foreach (string category in Of(addon))
            if (Array.IndexOf(accepted, category) >= 0) return true;
        return false;
    }

    internal static string[] Read(JsonObject? value)
    {
        if (value is not { Exists: true }) return [];
        if (value.IsArray()) return [.. (value.AsArray<string?>() ?? []).OfType<string>()];
        string? single = value.AsString();
        return single == null ? [] : [single];
    }
}
