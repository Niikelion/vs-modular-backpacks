using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ImmersiveModularBackpacks.Attachments;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

internal static class BackpackAssetTests
{
    // The repository root, set by the project file.
    private static readonly string root = typeof(BackpackAssetTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepositoryRoot").Value!;

    public static void Run()
    {
        FrameLightsCanBeTurnedOff();
        EveryShapeHasEveryPoint();
        SacksHaveAHangingShape();
        LanternsHaveARope();

        const string configPath = "/attributes/immersiveBackpackByType";
        var patches = JArray.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "assets", "vanilla-backpack.json")));
        var configPatch = patches.Single(p => (string)p["path"] == configPath);
        var variants = (JObject)configPatch["value"];
        var lightPatches = patches.Where(p =>
            (string)p["condition"]?["when"] == "immersivebackpacksLightSlots").ToArray();

        Assert(lightPatches.Length == variants.Count,
            "Each backpack variant must have exactly one light-slot toggle patch.");

        foreach (var variant in variants.Properties())
        {
            var points = (JArray)variant.Value["attachmentPoints"];
            var lantern = points.Single(p => (string)p["code"] == "lantern");
            var categories = (JArray)lantern["categories"];
            var light = categories.Single(c => (string)c == "light");
            string path = $"{configPath}/{variant.Name}/attachmentPoints/{points.IndexOf(lantern)}"
                + $"/categories/{categories.IndexOf(light)}";

            Assert(lightPatches.Count(p =>
                    (string)p["path"] == path
                    && (string)p["op"] == "remove"
                    && (string)p["file"] == (string)configPatch["file"]
                    && (string)p["condition"]["isValue"] == "false") == 1,
                $"{variant.Name}: disabling light slots must remove only the lantern's light category.");
        }

        Console.WriteLine("Backpack light-slot asset tests passed.");
    }

    private static JToken Asset(string path) => JToken.Parse(File.ReadAllText(Path.Combine(root, path)));

    private static JArray FramePoints()
        => (JArray)Asset("ImmersiveBackpacks/assets/immersivemodularbackpacks/itemtypes/backpack-frame.json")
            ["attributes"]["immersiveBackpack"]["attachmentPoints"];

    private static void FrameLightsCanBeTurnedOff()
    {
        var points = FramePoints();
        var expected = points
            .Where(p => p["categories"].Values<string>().Contains("light"))
            .Select(p => $"/attributes/immersiveBackpack/attachmentPoints/{points.IndexOf(p)}/categories/"
                + p["categories"].Values<string>().ToList().IndexOf("light"));
        var patches = (JArray)Asset("ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/backpack-frame-lights.json");

        Assert(patches.Select(p => (string)p["path"]).OrderBy(p => p).SequenceEqual(expected.OrderBy(p => p)),
            "Disabling light slots must remove the light category from every frame point that has it.");
        Assert(patches.All(p => (string)p["op"] == "remove"
                && (string)p["file"] == "immersivemodularbackpacks:itemtypes/backpack-frame.json"
                && (string)p["condition"]["when"] == "immersivebackpacksLightSlots"
                && (string)p["condition"]["isValue"] == "false"),
            "The frame's light patches must only run when light slots are disabled.");
    }

    private static void SacksHaveAHangingShape()
    {
        var points = FramePoints().Where(p => p["categories"].Values<string>().Contains("sack")).ToArray();
        Assert(points.Length == 2 && points.All(p => p["tags"].Values<string>().Contains("hanging")),
            "The frame's sack points must ask for the hanging shape.");

        foreach (var patch in Asset("ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/attachable-items.json")
                     .Where(p => p["value"]["attachedShapeByPointTag"] != null))
        {
            var item = new ItemStack(new Item { Code = new("game:sack"), Attributes = new(new JObject { ["immersiveBackpackAttachment"] = patch["value"] }) });
            string hanging = AttachmentMesh.AttachedShapeComposite(item, ["left", "hanging"])?.Base.ToString();
            Assert(hanging != null && File.Exists(Path.Combine(root, "ImmersiveBackpacks/assets",
                    hanging.Replace(":", "/shapes/") + ".json")), $"Missing hanging shape {hanging}.");
            Assert(AttachmentMesh.AttachedShapeComposite(item, ["left"]) == null
                && AttachmentMesh.AttachedShapeComposite(item) == null, "Other points must show the sack's own model.");
        }
    }

    private static void LanternsHaveARope()
    {
        var lantern = Asset("ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/attachable-items.json")
            .Single(p => (string)p["file"] == "game:blocktypes/metal/lantern.json" && p["value"]?["category"] != null)["value"];
        var item = new ItemStack(new Item { Code = new("game:lantern"), Attributes = new(new JObject { ["immersiveBackpackAttachment"] = lantern }) });
        string rope = AttachmentMesh.HangerComposite(item, ["left", "hanging"])?.Base.ToString();
        Assert(rope != null, "A hanging lantern needs a rope.");
        var elements = (JArray)Asset("ImmersiveBackpacks/assets/" + rope.Replace(":", "/shapes/") + ".json")["elements"];
        Assert(elements.Count(e => AttachmentSwing.PartDegrees((string)e["name"]) > 0) == 1, "The lantern needs a place on its rope.");
        Assert(AttachmentMesh.HangerComposite(item, ["left"]) == null, "Lanterns on a flap have no rope.");
    }

    // A worn shape without a marker silently hides whatever is attached there.
    private static void EveryShapeHasEveryPoint()
    {
        var variants = (JObject)Asset("ImmersiveBackpacks/assets/immersivemodularbackpacks/patches/vanilla-backpack.json")
            .Single(p => (string)p["path"] == "/attributes/immersiveBackpackByType")["value"];
        int shapes = 0;
        foreach (string mod in new[] { "", "Dragons", "Equus", "Meadow" })
        foreach (string path in Directory.GetFiles(Path.Combine(root, $"ImmersiveBackpacks{mod}", "assets"), "backpack-*.json",
                     SearchOption.AllDirectories).Where(p => p.Replace('\\', '/').Contains("/shapes/")))
        {
            string variant = Path.GetFileNameWithoutExtension(path).Split('-')[1];
            var points = variant == "frame" ? FramePoints() : (JArray)variants[$"*-{variant}"]["attachmentPoints"];
            var names = ((JObject)Asset(path)).Descendants().OfType<JProperty>()
                .Where(p => p.Name == "name").Select(p => (string)p.Value).ToHashSet();
            var missing = points.Select(p => "slot_" + (string)p["code"]).Where(marker => !names.Contains(marker)).ToArray();
            Assert(missing.Length == 0, $"{path} lacks {string.Join(", ", missing)}.");
            shapes++;
        }
        Assert(shapes >= 14, $"Only {shapes} backpack shapes were checked.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
