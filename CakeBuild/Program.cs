using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cake.Common;
using Cake.Common.Diagnostics;
using Cake.Common.IO;
using Cake.Common.Tools.DotNet;
using Cake.Common.Tools.DotNet.Build;
using Cake.Common.Tools.DotNet.Clean;
using Cake.Common.Tools.DotNet.Publish;
using Cake.Common.Tools.DotNet.Run;
using Cake.Core;
using Cake.Frosting;
using Cake.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace CakeBuild;

public static class Program
{
    public static int Main(string[] args)
    {
        return new CakeHost()
            .UseContext<BuildContext>()
            .Run(args);
    }
}

// ReSharper disable once ClassNeverInstantiated.Global
public class BuildContext : FrostingContext
{
    public const string ProjectName = "ImmersiveBackpacks";

    // Content-only companion mod: hard-depends on Equus, so its patches are applied after Equus's own and can
    // override them. Shipped as a separate zip, since a soft "load after" doesn't exist - see EquusProjectName.
    public const string EquusProjectName = "ImmersiveBackpacksEquus";
    public const string EquusModId = "modularbackpacksequus";

    // Same arrangement for KCs DragonFolk, which swaps the vanilla bag's worn shape for its own dragon-tailored
    // one. Hard-depending on it puts our patch after theirs, which is the only way to reach their shape.
    public const string DragonsProjectName = "ImmersiveBackpacksDragons";
    public const string DragonsModId = "modularbackpacksdragons";

    public const string MeadowProjectName = "ImmersiveBackpacksMeadow";
    public const string MeadowModId = "modularbackpacksmeadow";

    public string BuildConfiguration { get; }
    public string Version { get; }
    public string Name { get; }
    public string EquusVersion { get; }
    public string DragonsVersion { get; }
    public string MeadowVersion { get; }
    public bool SkipJsonValidation { get; }

    public BuildContext(ICakeContext context)
        : base(context)
    {
        BuildConfiguration = context.Argument("configuration", "Release");
        SkipJsonValidation = context.Argument("skipJsonValidation", false);
        var modInfo = context.DeserializeJsonFromFile<ModInfo>($"../{ProjectName}/modinfo.json");
        Version = modInfo.Version;
        Name = modInfo.ModID;
        EquusVersion = context.DeserializeJsonFromFile<ModInfo>($"../{EquusProjectName}/modinfo.json").Version;
        DragonsVersion = context.DeserializeJsonFromFile<ModInfo>($"../{DragonsProjectName}/modinfo.json").Version;
        MeadowVersion = context.DeserializeJsonFromFile<ModInfo>($"../{MeadowProjectName}/modinfo.json").Version;
    }
}

// Regenerates every entity-attached bag shape from its held source shape: an exact copy of the geometry whose
// root element is rigid-translated, rotated and step-parented onto a host element. Lets the held shape be the
// single source of truth - edit it in Blockbench, build, and every attached variant follows. Runs before
// validation so the generated files are checked too.
//
// Two hosts today: the player ("-attached", step-parented to UpperTorso) and an Equus horse ("-ferus", to Hind,
// matching the placement of Equus's own backpack-{type} shape). The ferus shapes belong to the Equus compat mod,
// so they only ship to players who have Equus.
[TaskName("PortAttachedShapes")]
public sealed class PortAttachedShapesTask : FrostingTask<BuildContext>
{
    // Root offsets are rigid: from/to and rotationOrigin all shift by RootDelta, size is preserved, children
    // ride along. A shape leaving the game domain must have its texture paths qualified, since unprefixed ones
    // would otherwise resolve against the domain the shape now lives in.
    private sealed record Port(
        string Variant, string SourceDir, double[] RootDelta, double[] Rotation, string StepParent,
        string OutDir, string OutSuffix, bool QualifyTextures);

    private const string GameBags = $"../{BuildContext.ProjectName}/assets/game/shapes/item/bag";
    private const string MeadowGameBags = $"../{BuildContext.MeadowProjectName}/assets/game/shapes/item/bag";

    private const string EquusBags = $"../{BuildContext.EquusProjectName}/assets/{BuildContext.EquusModId}/shapes/item/bag";

    private const string DragonBags = $"../{BuildContext.DragonsProjectName}/assets/kcsdragons/shapes/item";

    private static readonly Port[] ports =
    [
        new("normal", GameBags, [0.2754, -3.6928, -4.894], [-90, 83, 90], "UpperTorso", GameBags, "-attached", false),
        new("sturdy", GameBags, [0.1776, -4.572, -4.8957], [-90, 83, 90], "UpperTorso", GameBags, "-attached", false),
        new("frame", $"../{BuildContext.ProjectName}/assets/immersivemodularbackpacks/shapes/item/bag", [2.45, -4.7, -6.2], [-90, 85, 90], "UpperTorso", $"../{BuildContext.ProjectName}/assets/immersivemodularbackpacks/shapes/item/bag", "-attached", false),
        new("normal", GameBags, [2.0, 11.7045, -3.0], [-90, 0, 90], "Hind", EquusBags, "-ferus", true),
        new("sturdy", GameBags, [2.1, 11.0, -3.0], [-90, 0, 90], "Hind", EquusBags, "-ferus", true),
        new("normal", MeadowGameBags, [0.2754, -3.6928, -4.894], [-90, 83, 90], "UpperTorso", MeadowGameBags, "-attached", false),
        new("sturdy", MeadowGameBags, [0.1776, -4.572, -4.8957], [-90, 83, 90], "UpperTorso", MeadowGameBags, "-attached", false),
    ];

    public override void Run(BuildContext context)
    {
        foreach (var port in ports)
        {
            string heldPath = $"{port.SourceDir}/backpack-{port.Variant}.json";
            string outPath = $"{port.OutDir}/backpack-{port.Variant}{port.OutSuffix}.json";
            if (!File.Exists(heldPath)) continue;

            Directory.CreateDirectory(port.OutDir);

            var shape = JObject.Parse(File.ReadAllText(heldPath));
            var root = (JObject)((JArray)shape["elements"])?[0];
            
            if (root == null) throw new($"No root found in {heldPath}");

            double[] from = ToVec(root["from"]);
            double[] to = ToVec(root["to"]);
            double[] rotO = root["rotationOrigin"] != null
                ? ToVec(root["rotationOrigin"])
                : [(from[0] + to[0]) / 2, (from[1] + to[1]) / 2, (from[2] + to[2]) / 2];

            double[] newFrom = Add(from, port.RootDelta);
            double[] newTo = [newFrom[0] + (to[0] - from[0]), newFrom[1] + (to[1] - from[1]), newFrom[2] + (to[2] - from[2])];

            root["from"] = Vec(newFrom);
            root["to"] = Vec(newTo);
            root["rotationOrigin"] = Vec(Add(rotO, port.RootDelta));
            root["rotationX"] = port.Rotation[0];
            root["rotationY"] = port.Rotation[1];
            root["rotationZ"] = port.Rotation[2];
            root["stepParentName"] = port.StepParent;

            if (port.QualifyTextures)
            {
                QualifyTexturesWithGameDomain(shape);
            }

            File.WriteAllText(outPath, shape.ToString(Formatting.Indented));
            context.Information($"Ported backpack-{port.Variant}.json -> {Path.GetFileName(outPath)}");
        }

        foreach (string variant in new[] { "normal", "sturdy" }) PortDragonShape(context, variant);
    }

    // A dragon wears our attached shape plus KCs DragonFolk's tail bags, which stay as they are in the file.
    private static void PortDragonShape(BuildContext context, string variant)
    {
        string path = $"{DragonBags}/backpack-{variant}-attached.json";
        var old = JObject.Parse(File.ReadAllText(path));
        var shape = JObject.Parse(File.ReadAllText($"{GameBags}/backpack-{variant}-attached.json"));
        QualifyTexturesWithGameDomain(shape);

        var tails = old["elements"]!.Where(e => ((string)e["name"])!.EndsWith("-Tailbag")).ToArray();
        if (tails.Length == 0) throw new($"No tail bags found in {path}");
        foreach (var tail in tails) ((JArray)shape["elements"])!.Add(tail);
        foreach (var texture in ((JObject)old["textures"])!.Properties().Where(t => t.Name.StartsWith("kcs")))
            shape["textures"]![texture.Name] = texture.Value;

        File.WriteAllText(path, shape.ToString(Formatting.Indented));
        context.Information($"Ported backpack-{variant}-attached.json for dragons");
    }

    private static void QualifyTexturesWithGameDomain(JObject shape)
    {
        if (shape["textures"] is not JObject textures)
        {
            return;
        }

        foreach (var tex in textures.Properties())
        {
            var path = (string)tex.Value;
            if (path != null && !path.Contains(':'))
            {
                tex.Value = $"game:{path}";
            }
        }
    }

    private static double[] ToVec(JToken t) => [(double)t[0], (double)t[1], (double)t[2]];
    private static double[] Add(double[] a, double[] b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
    // Round away binary-float noise (e.g., 4.5 + -4.7 = -0.20000000000000018) so the generated JSON stays clean.
    private static JArray Vec(double[] v) => new(Math.Round(v[0], 4), Math.Round(v[1], 4), Math.Round(v[2], 4));
}

[TaskName("ValidateJson")]
[IsDependentOn(typeof(PortAttachedShapesTask))]
public sealed class ValidateJsonTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        if (context.SkipJsonValidation)
        {
            return;
        }

        var jsonFiles = context.GetFiles($"../{BuildContext.ProjectName}/assets/**/*.json")
            + context.GetFiles($"../{BuildContext.EquusProjectName}/assets/**/*.json")
            + context.GetFiles($"../{BuildContext.DragonsProjectName}/assets/**/*.json")
            + context.GetFiles($"../{BuildContext.MeadowProjectName}/assets/**/*.json")
            + context.GetFiles("../guides/example/**/*.json");
        foreach (var file in jsonFiles)
        {
            try
            {
                var json = File.ReadAllText(file.FullPath);
                JToken.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new Exception(
                    $"Validation failed for JSON file: {file.FullPath}{Environment.NewLine}{ex.Message}", ex);
            }
        }
    }
}

[TaskName("Build")]
[IsDependentOn(typeof(ValidateJsonTask))]
[IsDependentOn(typeof(CompatibilityAssetTestsTask))]
[IsDependentOn(typeof(CompatibilityTestsTask))]
[IsDependentOn(typeof(ApiBoundaryTask))]
public sealed class BuildTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        context.DotNetClean($"../{BuildContext.ProjectName}/{BuildContext.ProjectName}.csproj",
            new DotNetCleanSettings
            {
                Configuration = context.BuildConfiguration
            });


        context.DotNetPublish($"../{BuildContext.ProjectName}/{BuildContext.ProjectName}.csproj",
            new DotNetPublishSettings
            {
                Configuration = context.BuildConfiguration
            });
    }
}

[TaskName("CompatibilityTests")]
public sealed class CompatibilityTestsTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        context.DotNetRun("../tests/attachment-system/AttachmentSystemTests.csproj",
            new DotNetRunSettings { Configuration = context.BuildConfiguration });
    }
}

// Builds the attachment API as its own assembly and the rest of the mod against it, so it stays extractable.
[TaskName("ApiBoundary")]
public sealed class ApiBoundaryTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        context.DotNetBuild("../tests/api-boundary/consumer/ApiConsumer.csproj",
            new DotNetBuildSettings { Configuration = context.BuildConfiguration });
    }
}

[TaskName("CompatibilityAssetTests")]
public sealed class CompatibilityAssetTestsTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        context.DotNetRun("../tests/compatibility-assets/CompatibilityAssetTests.csproj",
            new DotNetRunSettings { Configuration = context.BuildConfiguration });
    }
}

[TaskName("Package")]
[IsDependentOn(typeof(BuildTask))]
public sealed class PackageTask : FrostingTask<BuildContext>
{
    public override void Run(BuildContext context)
    {
        context.EnsureDirectoryExists("../Releases");
        context.CleanDirectory("../Releases");
        context.EnsureDirectoryExists($"../Releases/{context.Name}");
        context.CopyFiles($"../{BuildContext.ProjectName}/bin/{context.BuildConfiguration}/Mods/immersivemodularbackpacks/publish/*",
            $"../Releases/{context.Name}");
        if (context.DirectoryExists($"../{BuildContext.ProjectName}/assets"))
        {
            context.CopyDirectory($"../{BuildContext.ProjectName}/assets", $"../Releases/{context.Name}/assets");
        }

        context.CopyFile($"../{BuildContext.ProjectName}/modinfo.json", $"../Releases/{context.Name}/modinfo.json");
        context.CopyFile($"../{BuildContext.ProjectName}/worldconfig.json", $"../Releases/{context.Name}/worldconfig.json");
        if (context.FileExists($"../{BuildContext.ProjectName}/modicon.png"))
        {
            context.CopyFile($"../{BuildContext.ProjectName}/modicon.png", $"../Releases/{context.Name}/modicon.png");
        }

        context.Zip($"../Releases/{context.Name}", $"../Releases/{context.Name}_{context.Version}.zip");
        PackageEquusCompat(context);
        PackageDragonsCompat(context);
        PackageMeadowReskin(context);
    }

    // The Equus compat mod is content-only: no build, just its assets + modinfo zipped into its own release.
    private static void PackageEquusCompat(BuildContext context)
    {
        var staging = $"../Releases/{BuildContext.EquusModId}";
        context.EnsureDirectoryExists(staging);
        context.CopyDirectory($"../{BuildContext.EquusProjectName}/assets", $"{staging}/assets");
        context.CopyFile($"../{BuildContext.EquusProjectName}/modinfo.json", $"{staging}/modinfo.json");
        context.Zip(staging, $"../Releases/{BuildContext.EquusModId}_{context.EquusVersion}.zip");
    }

    // Likewise for the KCs DragonFolk compat: content-only, its two override shapes are static assets.
    private static void PackageDragonsCompat(BuildContext context)
    {
        var staging = $"../Releases/{BuildContext.DragonsModId}";
        context.EnsureDirectoryExists(staging);
        context.CopyDirectory($"../{BuildContext.DragonsProjectName}/assets", $"{staging}/assets");
        context.CopyFile($"../{BuildContext.DragonsProjectName}/modinfo.json", $"{staging}/modinfo.json");
        context.Zip(staging, $"../Releases/{BuildContext.DragonsModId}_{context.DragonsVersion}.zip");
    }

    private static void PackageMeadowReskin(BuildContext context)
    {
        var staging = $"../Releases/{BuildContext.MeadowModId}";
        context.EnsureDirectoryExists(staging);
        context.CopyDirectory($"../{BuildContext.MeadowProjectName}/assets", $"{staging}/assets");
        context.CopyFile($"../{BuildContext.MeadowProjectName}/modinfo.json", $"{staging}/modinfo.json");
        context.Zip(staging, $"../Releases/{BuildContext.MeadowModId}_{context.MeadowVersion}.zip");
    }
}

// Emits a paste-ready ModDB description from mod-description.html: strips every HTML comment (the ModDB
// editor mangles them) and syncs the version pill to modinfo.json so it can't drift. Standalone task -
// run with: ./build.ps1 --target=ModDescription
[TaskName("ModDescription")]
public sealed class ModDescriptionTask : FrostingTask<BuildContext>
{
    private const string Source = "../mod-description.html";
    private const string Output = "../mod-description.moddb.html";

    public override void Run(BuildContext context)
    {
        if (!File.Exists(Source))
        {
            throw new Exception($"Description source not found: {Path.GetFullPath(Source)}");
        }

        var html = File.ReadAllText(Source);
        html = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);   // drop all HTML comments
        html = Regex.Replace(html, @"<strong>v[0-9.]+</strong>", $"<strong>v{context.Version}</strong>"); // sync version pill
        html = Regex.Replace(html, @"(\r?\n){3,}", "\n\n").Trim() + "\n";        // collapse the gaps that comments left behind

        File.WriteAllText(Output, html);
        context.Information($"Wrote {Path.GetFullPath(Output)} (v{context.Version}) - paste into the ModDB HTML editor.");
    }
}

[TaskName("Default")]
[IsDependentOn(typeof(PackageTask))]
public class DefaultTask : FrostingTask
{
}
