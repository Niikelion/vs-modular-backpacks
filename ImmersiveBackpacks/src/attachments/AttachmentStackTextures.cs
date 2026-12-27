#nullable enable
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Per-stack textures from vanilla's <c>attributes.textures</c> table, keyed by patterns such as
/// <c>{metal}-{wood}-none</c>. Read from the JSON because a mod may replace the class that normally applies it
/// (Combat Overhaul does, for shields).
/// </summary>
public static class AttachmentStackTextures
{
    /// <summary>Texture code to path for this stack; empty when the item has no such table or nothing matches.</summary>
    public static IReadOnlyDictionary<string, AssetLocation> For(ItemStack stack)
    {
        var none = new Dictionary<string, AssetLocation>();
        var attributes = stack.Collectible?.Attributes;
        if (attributes == null || !attributes["textures"].Exists || !attributes["variantGroups"].Exists) return none;

        var groups = attributes["variantGroups"].AsObject<Dictionary<string, string[]>>();
        var table = attributes["textures"].AsObject<Dictionary<string, Dictionary<string, string>>>();
        if (groups == null || table == null) return none;

        // A plain wooden shield may carry no wood at all; its entry is called "generic".
        var values = groups.Keys
            .Select(code => (code, value: stack.Attributes.GetAsString(code) ?? (code == "wood" ? "generic" : null)))
            .Where(v => v.value != null).ToList();

        string Fill(string text) => values.Aggregate(text, (t, v) => t.Replace("{" + v.code + "}", v.value!));
        string variant = string.Join("-", values.Select(v => v.value));
        foreach (var (pattern, textures) in table)
        {
            if (Fill(pattern) != variant) continue;
            return textures.ToDictionary(t => t.Key, t => AssetLocation.Create(Fill(t.Value), stack.Collectible!.Code.Domain));
        }
        return none;
    }
}
