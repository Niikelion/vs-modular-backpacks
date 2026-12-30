#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>Stands in for the game's tag registry, which only exists in a running game.</summary>
internal sealed class TestTagRegistry : ITagRegistry<TagSet>
{
    private readonly List<string> known = [];

    internal static void Install() => CollectibleTagSetConverter.StaticInit(new TestTagRegistry());

    public ILogger logger => throw new NotSupportedException();
    public string debugName => "test";

    public TagRegistryError TryRegister(IEnumerable<string> tags)
    {
        known.AddRange(tags.Except(known).ToArray());
        return TagRegistryError.None;
    }

    public TagRegistryError TryCreateTagSet(out TagSet set, IEnumerable<string> tags)
    {
        ushort[] ids = [.. tags.Select(tag => (ushort)(known.IndexOf(tag) + 1)).Distinct().Order()];
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write((ushort)ids.Length);
        foreach (ushort id in ids) writer.Write(id);
        stream.Position = 0;
        set = TagSet.FromBytes(new BinaryReader(stream));
        return TagRegistryError.None;
    }

    public TagRegistryError TryRegisterAndCreateTagSet(out TagSet set, IEnumerable<string> tags)
    {
        string[] all = [.. tags];
        TryRegister((IEnumerable<string>)all);
        return TryCreateTagSet(out set, (IEnumerable<string>)all);
    }

    public TagRegistryError TryRegister(params ReadOnlySpan<string> tags)
        => TryRegister((IEnumerable<string>)tags.ToArray());

    public TagRegistryError TryCreateTagSet(out TagSet set, params ReadOnlySpan<string> tags)
        => TryCreateTagSet(out set, (IEnumerable<string>)tags.ToArray());

    public TagRegistryError TryRegisterAndCreateTagSet(out TagSet set, params ReadOnlySpan<string> tags)
        => TryRegisterAndCreateTagSet(out set, (IEnumerable<string>)tags.ToArray());

    public TagSet CreateMergedTagSet(TagSet set1, TagSet set2) => throw new NotSupportedException();
    public IEnumerable<string> SlowEnumerateTagNames(TagSet set) => throw new NotSupportedException();
}
