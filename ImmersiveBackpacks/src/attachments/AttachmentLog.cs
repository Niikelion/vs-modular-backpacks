#nullable enable
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>Logs each problem once per game session: composition runs per tesselation, so repeats would flood.</summary>
internal static class AttachmentLog
{
    private static readonly ConditionalWeakTable<ICoreAPI, ConcurrentDictionary<string, byte>> seen = new();

    public static void WarnOnce(ICoreAPI? api, string message)
    {
        if (api == null || !seen.GetOrCreateValue(api).TryAdd(message, 0)) return;
        // Messages may hold braces (JSON, exceptions), so they are never used as the format string.
        api.Logger?.Warning("{0}", message);
    }
}
