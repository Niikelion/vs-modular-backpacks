using System.IO.Compression;
using JsonPatch.Operations;
using JsonPatch.Operations.Abstractions;
using Newtonsoft.Json.Linq;
using Tavis;

var patches = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "patches"), "*.json")
    .SelectMany(path => JArray.Parse(File.ReadAllText(path)).Cast<JObject>()).ToArray();
var strap = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "toolstrap.json")));
string requiredTag = strap["behaviors"]!.Single(b => (string?)b["name"] == "HeldBag")!["properties"]!["tags"]![0]!.Value<string>()!;
Assert(requiredTag == "twohanded" && (string?)strap["attributes"]!["immersiveBackpack"]!["attachmentPoints"]![0]!["categories"]![0] == requiredTag,
    "Tool strap tag and category must agree.");
string[] liteStickNames = ["walkingstick", "walkingstick-cowskull", "walkingstick-crude", "walkingstick-fine", "walkingstick-lantern", "walkingstick-reinforced"];
string[] fullStickNames = [
    .. liteStickNames,
    "walkingstick-architect",
    "walkingstick-blackguard",
    "walkingstick-blackthorn",
    "walkingstick-forlorn",
    "walkingstick-gas",
    "walkingstick-gun-sheathed",
    "walkingstick-jonas",
    "walkingstick-pathfinder",
    "walkingstick-sheathed",
    "walkingstick-shepherds",
    "walkingstick-sling",
    "walkingstick-witch"
];
var targets = liteStickNames.Select(name => (mod: "walkingsticklite", file: $"walkingstick:itemtypes/tool/walkingsticks/{name}.json"))
    .Concat(fullStickNames.Select(name => (mod: "walkingstick", file: $"walkingstick:itemtypes/tool/walkingsticks/{name}.json")))
    .Concat(new[] { "dolabra-axe", "dolabra-pick", "dolabra-blackbronze-axe", "dolabra-blackbronze-pick", "dolabra-steel-axe", "dolabra-steel-pick" }
        .Select(name => (mod: "dolabra", file: $"dolabra:itemtypes/tool/dolabra/{name}.json")))
    .Append((mod: "soldierspycraftworks", file: "soldierspycraftworks:itemtypes/warpick.json"))
    .Select(t => (t.mod, t.file, slot: "twohanded"))
    .Concat(ToolTargets("forgottenfirearms", "forgottenfirearms:itemtypes/tool/forgottenfirearms/", "twohanded",
        "gearlock-rifle", "gearlock-doublebarrel", "gearlock-repeater", "gearlock-pistol"))
    .Concat(ToolTargets("mannycaplockfirearms", "mannycaplockfirearms:itemtypes/firearms/", "twohanded",
        "musket-caplock", "carbine-caplock", "pistol-caplock"))
    .Concat(ToolTargets("smithingplus", "smithingplus:itemtypes/", "handtool", "stonehammer"))
    .Concat(ToolTargets("butchering", "butchering:itemtypes/tool/", "twohanded", "pickaxe"))
    .Concat(ToolTargets("indappledgroves", "indappledgroves:itemtypes/tools/", "twohanded",
        "maul", "forestaxe", "grubaxe", "adze"))
    .Concat(ToolTargets("immersivewoodworking", "immersivewoodworking:itemtypes/tool/", "twohanded",
        "maul", "pitsaw", "barkspud"))
    .Concat(ToolTargets("improvedmetallurgy", "improved_metallurgy:itemtypes/tool/", "twohanded",
        "axe-metal", "pickaxe", "shovel", "hoe", "prospectingpick", "scythe"))
    .Concat(ToolTargets("improvedmetallurgy", "improved_metallurgy:itemtypes/tool/", "handtool",
        "knife", "chisel", "hammer", "saw", "shears", "cleaver", "wrench", "tongsmetal"))
    .ToArray();
var rollShape = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "toolroll.json")));
Assert((string?)rollShape["behaviors"]!.Single(b => (string?)b["name"] == "HeldBag")!["properties"]!["tags"]![0] == "handtool"
    && rollShape["attributes"]!["immersiveBackpack"]!["attachmentPoints"]!.All(p => (string?)p["categories"]![0] == "handtool"),
    "Every tool roll slot must take hand tools.");

foreach (var (mod, file, slot) in targets)
{
    foreach (bool existingTags in new[] { false, true })
    {
        var original = JObject.Parse("""
            { "attributes": { "unrelated": "keep", "immersiveBackpackAttachment": { "attachedTransform": { "scale": 1.32 } } } }
            """);
        if (existingTags) original["tags"] = new JArray("weapon", "weapon-melee");
        Check(file, mod, original, slot);
        var absent = Apply(file, original, []);
        Assert(JToken.DeepEquals(original, absent), $"{file}: optional patches must not run without their mod.");
    }
}

// Every vanilla tool category must agree with its inventory tag too.
int vanillaCount = 0;
foreach (var group in patches.Where(p => ((string?)p["file"])?.StartsWith("game:itemtypes/tool/") == true)
             .GroupBy(p => (string)p["file"]!))
{
    var item = Apply(group.Key, JObject.Parse("{ 'attributes': {}, 'tags': ['existing'] }"), []);
    string? category = Category(item);
    if (category is not ("twohanded" or "handtool")) continue;
    Assert(item["tags"]!.Values<string>().Contains(category), $"{group.Key}: tool category has no matching inventory tag.");
    Assert(item["tags"]!.Values<string>().Contains("existing"), $"{group.Key}: existing tags were removed.");
    string assetPath = Path.Combine(Environment.GetEnvironmentVariable("VINTAGE_STORY") ?? "", "assets", "survival", group.Key[5..]);
    if (!File.Exists(assetPath)) continue;
    var original = JObject.Parse(File.ReadAllText(assetPath));
    var patched = Apply(group.Key, original, []);
    Assert(patched["tags"]?.Values<string>().Contains(category) == true, $"{group.Key}: upstream asset lacks the slot tag after patching.");
    foreach (var tag in original["tags"]?.Values<string>() ?? [])
        Assert(patched["tags"]!.Values<string>().Contains(tag), $"{group.Key}: upstream tag {tag} was removed.");
    vanillaCount++;
}

int upstreamCount = 0;
if (args.Length > 0)
{
    foreach (string archivePath in Directory.GetFiles(args[0], "*.zip"))
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var infoEntry = archive.Entries.FirstOrDefault(e => e.FullName == "modinfo.json");
        if (infoEntry == null) continue;
        using var infoReader = new StreamReader(infoEntry.Open());
        string mod = (string)JObject.Parse(infoReader.ReadToEnd())["modid"]!;
        foreach (var target in targets.Where(t => t.mod == mod))
        {
            string path = "assets/" + target.file.Replace(':', '/');
            var entry = archive.GetEntry(path) ?? throw new Exception($"Missing upstream asset: {path}");
            using var reader = new StreamReader(entry.Open());
            Check(target.file, mod, JObject.Parse(reader.ReadToEnd()), target.slot);
            upstreamCount++;
        }
    }
    Assert(upstreamCount > 0, "No supported mod assets found in the supplied directory.");
}
Console.WriteLine($"Compatibility asset checks passed: {targets.Length} mod/asset combinations, {vanillaCount} vanilla assets, {upstreamCount} upstream mod assets.");

IEnumerable<(string mod, string file, string slot)> ToolTargets(string mod, string folder, string slot, params string[] names)
    => names.Select(name => (mod, folder + name + ".json", slot));

void Check(string file, string mod, JObject original, string slot)
{
    var item = Apply(file, original, [mod]);
    Assert(item["tags"]?.Values<string>().Contains(slot) == true, $"{file} ({mod}): missing {slot} inventory tag.");
    Assert(Category(item) == slot,
        $"{file} ({mod}): missing {slot} attachment category.");
    foreach (var tag in original["tags"]?.Values<string>() ?? [])
        Assert(item["tags"]!.Values<string>().Contains(tag), $"{file}: existing tag {tag} was removed.");
    foreach (string key in new[] { "unrelated", "attachableToEntity", "handbook" })
        Assert(JToken.DeepEquals(original["attributes"]?[key], item["attributes"]?[key]), $"{file}: unrelated attribute {key} changed.");
    var oldTransform = original["attributes"]?["immersiveBackpackAttachment"]?["attachedTransform"];
    Assert(JToken.DeepEquals(oldTransform, item["attributes"]?["immersiveBackpackAttachment"]?["attachedTransform"]),
        $"{file}: existing attachment metadata was replaced.");
}

// Models that differ by variant carry one entry per type; the category must be the same in all of them.
static string? Category(JObject item)
{
    if ((string?)item["attributes"]?["immersiveBackpackAttachment"]?["category"] is { } single) return single;
    var byType = item["attributes"]?["immersiveBackpackAttachmentByType"] as JObject;
    var all = byType?.Properties().Select(p => (string?)p.Value["category"]).Distinct().ToArray() ?? [];
    Assert(all.Length < 2 && (byType == null || byType["*"] != null), "Per-type entries must share a category and end in a fallback.");
    return all.SingleOrDefault();
}

JObject Apply(string file, JObject original, string[] mods)
{
    var result = (JObject)original.DeepClone();
    foreach (var patch in patches.Where(p => (string?)p["file"] == file))
    {
        var dependencies = patch["dependsOn"] as JArray;
        if (dependencies?.Any(d => mods.Contains((string)d["modid"]!) == ((bool?)d["invert"] ?? false)) == true) continue;
        Operation operation = (string?)patch["op"] switch
        {
            "add" => new AddReplaceOperation(),
            "addmerge" => new AddMergeOperation(),
            _ => throw new Exception($"Unexpected operation in tool compatibility test: {patch["op"]}")
        };
        operation.Read((JObject)patch.DeepClone());
        new PatchDocument([operation]).ApplyTo(result);
    }
    return result;
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
