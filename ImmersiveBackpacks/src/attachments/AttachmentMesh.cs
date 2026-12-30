#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Shared attachment-rendering helpers used by placed, held, and GUI render paths. Keeps a single definition
/// of how an attachment is tessellated, scaled, and centred across hosts.
/// </summary>
public static class AttachmentMesh
{
    /// <summary>
    /// Tessellates an addon stack into its mesh. Blocks whose appearance depends on stack attributes (the
    /// lantern's metal/lining/glass) go through <see cref="IContainedMeshSource"/> so the attached variant
    /// renders, rather than <c>TesselateBlock</c> which always uses the block's default material.
    /// </summary>
    public static MeshData? Tessellate(ICoreClientAPI capi, ItemStack stack, IReadOnlyList<string>? pointTags = null)
    {
        if (stack.Collectible == null) return null;
        int itemAtlas = capi.ItemTextureAtlas.AtlasTextures[0].TextureId;
        int blockAtlas = capi.BlockTextureAtlas.AtlasTextures[0].TextureId;

        // An addon may declare a separate, usually smaller, shape for while it's attached (the hay bed shows as
        // a rolled bedroll, not a whole bed).
        var attached = ResolveAttachedShape(capi, stack, pointTags);
        var ownTextures = attached == null ? null : AttachmentStackTextures.For(stack);
        if (attached != null && stack.Item != null)
        {
            MeshData customMesh;
            if (ownTextures!.Count == 0 && attached.Textures?.Keys.All(stack.Item.Textures.ContainsKey) != false)
                capi.Tesselator.TesselateShape(stack.Item, attached, out customMesh);
            else
            {
                // The shape brings textures the item doesn't have; the item's own still win, and the stack's over those.
                attached.Textures ??= new();
                foreach (var tex in stack.Item.Textures) attached.Textures[tex.Key] = tex.Value.Base;
                foreach (var (code, path) in ownTextures) attached.Textures[code] = path;
                capi.Tesselator.TesselateShape(stack.Item.Code.ToString(), attached, out customMesh,
                    new ContainedTextureSource(capi, capi.ItemTextureAtlas, attached.Textures, stack.Item.Code.ToString()));
            }
            return TagAtlas(customMesh, itemAtlas);
        }

        if (attached != null)
        {
            // Either side may declare a block's texture codes: vanilla's bed declares none of its own and
            // leaves them to the shape, while Roll-up bed's shapes declare none and leave them to the block's
            // per-variant textures. ShapeTextureSource looks in its own dict first and falls back to the shape's,
            // so seeding it with the block's textures covers both. It inserts whatever it finds into the block atlas.
            var texSource = new ShapeTextureSource(capi, attached,
                AttachedShapeComposite(stack, pointTags)?.Base?.ToString() ?? stack.Collectible.Code.ToString());
            if (stack.Block?.Textures != null)
                foreach (var tex in stack.Block.Textures) texSource.textures[tex.Key] = tex.Value;
            foreach (var (code, path) in ownTextures!)
            {
                var texture = new CompositeTexture(path);
                texture.Bake(capi.Assets);
                texSource.textures[code] = texture;
            }
            if (stack.Block == null) return null;
            capi.Tesselator.TesselateShape(stack.Block.Code.ToString(), attached, out var customMesh, texSource);
            return TagAtlas(customMesh, blockAtlas);
        }

        // A look that varies per stack (Toolsmith's tinkered tools) comes from IContainedMeshSource; the
        // collectible's default shape below would render every stack alike.
        if (stack.Collectible.GetCollectibleInterface<IContainedMeshSource>() is { } cms)
        {
            bool isItem = stack.Item != null;
            var contained = cms.GenMesh(new DummySlot(stack),
                isItem ? capi.ItemTextureAtlas : capi.BlockTextureAtlas, null);
            // Empty means it declined to build one; fall through rather than render nothing.
            if (contained is { VerticesCount: > 0 })
                return TagAtlas(contained, isItem ? itemAtlas : blockAtlas);
        }

        if (stack.Item != null)
        {
            capi.Tesselator.TesselateItem(stack.Item, out var itemMesh);
            return TagAtlas(itemMesh, itemAtlas);
        }
        if (stack.Block == null) return null;
        capi.Tesselator.TesselateBlock(stack.Block, out var blockMesh);
        return TagAtlas(blockMesh, blockAtlas);
    }

    /// <summary>
    /// Marks every face of a single-atlas mesh with its atlas texture id, so meshes from different atlases
    /// (item-atlas pouches/toolstrap, block-atlas lantern) can be merged with <see cref="MeshData.AddMeshData(MeshData)"/>
    /// into one multi-texture mesh and uploaded via <c>UploadMultiTextureMesh</c>. Without this the composed
    /// held/GUI bag mesh has no per-atlas mapping, so the block-atlas lantern renders untextured in the
    /// inventory icon and hover tooltip (the placed-block path binds each atlas per-draw, so it was unaffected).
    /// </summary>
    public static MeshData? TagAtlas(MeshData? mesh, int atlasTextureId)
    {
        if (mesh == null) return null;
        // Keep a per-face mapping the tesselator already produced (it handles multipage atlases correctly);
        // only synthesize one when it's absent, which is the case that leaves a merged mesh unable to bind
        // this sub-mesh's atlas.
        if (mesh is { TextureIds.Length: > 0, TextureIndices: not null }) return mesh;
        int faces = mesh.IndicesCount / mesh.IndicesPerFace;
        mesh.TextureIds = [atlasTextureId];
        mesh.TextureIndices = new byte[faces];              // all 0 -> index 0 -> atlasTextureId
        mesh.TextureIndicesCount = faces;
        return mesh;
    }

    /// <summary>
    /// The CompositeShape an addon renders with while attached to a bag, read from its
    /// <c>immersiveBackpackAttachment.attachedShape</c>, or null to fall back to the collectible's own
    /// display shape. Lets an addon look smaller/different when attached than on the ground or in the GUI.
    /// <c>attachedShapeByPointTag</c> replaces it on points carrying that tag, in the order of the point's tags.
    /// </summary>
    public static CompositeShape? AttachedShapeComposite(ItemStack? stack, IReadOnlyList<string>? pointTags = null)
        => stack?.Collectible == null
            ? null
            : AttachedShapeComposite(AttachmentAttributes.Read(stack, "immersiveBackpackAttachment"),
                stack.Collectible.Code.Domain, pointTags);

    internal static CompositeShape? AttachedShapeComposite(JsonObject? config, string domain,
        IReadOnlyList<string>? pointTags = null)
    {
        if (config is not { Exists: true }) return null;
        return ReadShape(ByTag(config["attachedShapeByPointTag"], pointTags) ?? config["attachedShape"], domain);
    }

    /// <summary>
    /// What an addon hangs from on points with a tag, such as a rope, read from
    /// <c>immersiveBackpackAttachment.hangerByPointTag</c>. It is in the addon's own model space.
    /// </summary>
    internal static CompositeShape? HangerComposite(ItemStack? stack, IReadOnlyList<string>? pointTags)
    {
        if (stack?.Collectible == null || pointTags is not { Count: > 0 }) return null;
        var config = AttachmentAttributes.Read(stack, "immersiveBackpackAttachment");
        return config is { Exists: true } && ByTag(config["hangerByPointTag"], pointTags) is { } hanger
            ? ReadShape(hanger, stack.Collectible.Code.Domain)
            : null;
    }

    private static JsonObject? ByTag(JsonObject byTag, IReadOnlyList<string>? pointTags)
        => pointTags?.Select(tag => byTag[tag]).FirstOrDefault(value => value.Exists);

    private static CompositeShape? ReadShape(JsonObject attr, string domain)
    {
        if (!attr.Exists) return null;
        var cs = attr.AsObject<CompositeShape>(null, domain);
        return string.IsNullOrEmpty(cs?.Base?.Path) ? null : cs;
    }

    internal static MeshData? TessellateHanger(ICoreClientAPI capi, ItemStack stack, IReadOnlyList<string>? pointTags)
    {
        var composite = HangerComposite(stack, pointTags);
        var shape = AttachmentComposer.LoadShape(capi, composite?.Base?.ToString(), stack.Collectible.Code.Domain);
        if (shape?.Elements == null) return null;
        // Merged into the addon's mesh, so it has to come from the same atlas.
        bool isItem = stack.Item != null;
        var textures = isItem
            ? (ITexPositionSource)new ContainedTextureSource(capi, capi.ItemTextureAtlas, shape.Textures ?? [], composite!.Base!.ToString())
            : new ShapeTextureSource(capi, shape, composite!.Base!.ToString());
        capi.Tesselator.TesselateShape(composite.Base.ToString(), shape, out var mesh, textures);
        return TagAtlas(mesh, (isItem ? capi.ItemTextureAtlas.AtlasTextures : capi.BlockTextureAtlas.AtlasTextures)[0].TextureId);
    }

    private static Shape? ResolveAttachedShape(ICoreClientAPI capi, ItemStack stack,
        IReadOnlyList<string>? pointTags)
    {
        var cs = AttachedShapeComposite(stack, pointTags);
        if (cs == null) return null;
        var loc = cs.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json");
        return Shape.TryGet(capi, loc.ToString());
    }

    /// <summary>
    /// A slot authored in a bag shape, resolved through its full ancestor transform chain.
    /// <see cref="Box"/> is the axis-aligned bounds of the (possibly rotated) slot, in raw 16-unit space;
    /// <see cref="Rotation"/> is the composed orientation as XYZ Euler degrees; <see cref="LocalSize"/> is
    /// the slot's own un-rotated box size (16-unit), used to fit an addon to the slot.
    /// </summary>
    public readonly struct SlotMarker(Cuboidf box, float[] rotation, float[] localSize, Vec3f origin)
    {
        public readonly Cuboidf Box = box;
        public readonly float[] Rotation = rotation;
        public readonly float[] LocalSize = localSize;
        // The slot's placement anchor: its pivot (rotationOrigin) resolved through the ancestor chain, in raw
        // 16-unit space. This, not the box center, is where an addon is anchored - so moving the pivot moves
        // the anchor, and it doesn't depend on the box's extent.
        public readonly Vec3f Origin = origin;
    }

    /// <summary>
    /// Reads attachment-slot markers authored directly in a bag shape: face-less elements named
    /// <c>slot_&lt;code&gt;</c> (invisible in-game), at any nesting depth. Each slot is resolved through the
    /// full transform chain of its ancestors (offsets, rotations, and scales), exactly as VS composes
    /// element transforms, so a slot inherits a rotated parent group correctly. Returns the composed box,
    /// orientation, and local size. Empty when the shape has no markers, so callers fall back.
    /// </summary>
    public static Dictionary<string, SlotMarker> ReadSlots(ICoreAPI api, string? shapeBasePath, string domain)
    {
        return ReadSlots(AttachmentComposer.LoadShape(api, shapeBasePath, domain));
    }

    /// <summary>Reads the markers of an already loaded shape.</summary>
    public static Dictionary<string, SlotMarker> ReadSlots(Shape? shape)
    {
        var result = new Dictionary<string, SlotMarker>();
        if (shape?.Elements == null) return result;

        float[] identity = Mat4f.Create();
        Mat4f.Identity(identity);
        foreach (var el in shape.Elements) CollectSlots(el, identity, result);
        return result;
    }

    private static void CollectSlots(ShapeElement? el, float[] parentMat, Dictionary<string, SlotMarker> result)
    {
        if (el == null) return;

        float[] world = Mat4f.Mul(Mat4f.Create(), parentMat, ElementMatrix(el));

        if (el.Name != null && el.Name.StartsWith("slot_", StringComparison.OrdinalIgnoreCase)
                            && el is { From.Length: >= 3, To.Length: >= 3 })
        {
            // The slot's box vertices are local 0..size; transform all 8 corners and take their AABB.
            float sx = (float)(el.To[0] - el.From[0]);
            float sy = (float)(el.To[1] - el.From[1]);
            float sz = (float)(el.To[2] - el.From[2]);
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                float[] v = Mat4f.MulWithVec4(world, (i & 1) == 0 ? 0 : sx, (i & 2) == 0 ? 0 : sy, (i & 4) == 0 ? 0 : sz, 1f);
                if (v[0] < minX) minX = v[0]; if (v[0] > maxX) maxX = v[0];
                if (v[1] < minY) minY = v[1]; if (v[1] > maxY) maxY = v[1];
                if (v[2] < minZ) minZ = v[2]; if (v[2] > maxZ) maxZ = v[2];
            }
            var box = new Cuboidf(minX, minY, minZ, maxX, maxY, maxZ);

            // Anchor = the slot's pivot (rotationOrigin) through the ancestor chain, independent of the box
            // extent. The element's own transform leaves its pivot fixed, so it's just the parentMat * pivot.
            // Defaults to the box center when no rotationOrigin is authored.
            float ox = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[0] : (float)(el.From[0] + el.To[0]) / 2f;
            float oy = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[1] : (float)(el.From[1] + el.To[1]) / 2f;
            float oz = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[2] : (float)(el.From[2] + el.To[2]) / 2f;
            float[] ow = Mat4f.MulWithVec4(parentMat, ox, oy, oz, 1f);

            result[el.Name["slot_".Length..]] =
                new SlotMarker(box, ExtractEuler(world), [sx, sy, sz], new(ow[0], ow[1], ow[2]));
        }

        if (el.Children != null)
            foreach (var c in el.Children) CollectSlots(c, world, result);
    }

    // Replicates VS ShapeElement.GetLocalTransformMatrix (non-anim) in raw 16-unit units (no /16):
    // T(rotationOrigin) * RotateByXYZ * Scale * T(From - rotationOrigin).
    private static float[] ElementMatrix(ShapeElement el)
    {
        var m = Mat4f.Create();
        Mat4f.Identity(m);
        float ox = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[0] : 0f;
        float oy = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[1] : 0f;
        float oz = el.RotationOrigin is { Length: >= 3 } ? (float)el.RotationOrigin[2] : 0f;
        Mat4f.Translate(m, ox, oy, oz);
        Mat4f.RotateByXYZ(m, (float)(el.RotationX * Math.PI / 180.0), (float)(el.RotationY * Math.PI / 180.0), (float)(el.RotationZ * Math.PI / 180.0));
        Mat4f.Scale(m, (float)el.ScaleX, (float)el.ScaleY, (float)el.ScaleZ);
        float fx = (el.From is { Length: >= 3 } ? (float)el.From[0] : 0f) - ox;
        float fy = (el.From is { Length: >= 3 } ? (float)el.From[1] : 0f) - oy;
        float fz = (el.From is { Length: >= 3 } ? (float)el.From[2] : 0f) - oz;
        Mat4f.Translate(m, fx, fy, fz);
        return m;
    }

    // Extracts XYZ Euler degrees from a (column-major) matrix whose rotation part was built by RotateByXYZ.
    private static float[] ExtractEuler(float[] m)
    {
        const float r2D = 180f / (float)Math.PI;
        float sy = m[8] < -1f ? -1f : (m[8] > 1f ? 1f : m[8]);
        float ay = (float)Math.Asin(sy);
        float ax, az;
        if (Math.Abs(Math.Cos(ay)) > 1e-4)
        {
            ax = (float)Math.Atan2(-m[9], m[10]);
            az = (float)Math.Atan2(-m[4], m[0]);
        }
        else
        {
            ax = (float)Math.Atan2(m[6], m[5]);
            az = 0f;
        }
        return [ax * r2D, ay * r2D, az * r2D];
    }

    /// <summary>Local-space center and size of a tessellated addon mesh.</summary>
    public static (Vec3f center, Vec3f size) Bounds(MeshData mesh)
    {
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        float[] xyz = mesh.xyz;
        int n = mesh.VerticesCount * 3;
        for (int i = 0; i + 2 < n; i += 3)
        {
            float x = xyz[i], y = xyz[i + 1], z = xyz[i + 2];
            if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
            if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
        }

        if (minX > maxX) return (new(0.5f, 0.5f, 0.5f), new(1f, 1f, 1f));
        return (
            new((minX + maxX) / 2f, (minY + maxY) / 2f, (minZ + maxZ) / 2f),
            new(maxX - minX, maxY - minY, maxZ - minZ));
    }

    /// <summary>
    /// The addon's model origin in block space — the fixed point on the addon that is placed AT the attachment
    /// point's anchor, INSTEAD of the addon's geometry bounding-box center. Being fixed (not derived from the
    /// mesh), it is content-independent: adding tools to a toolstrap does not move the toolstrap, and asymmetric
    /// models don't need the offset re-tuned per model. Defaults to the floor center of the cube — (0.5,0,0.5)
    /// = (8,0,8) in 16-unit space — so an addon sits horizontally centred with its base on the point. An addon
    /// authored around a different origin overrides it via <c>immersiveBackpackAttachment.origin</c> (block-space).
    /// </summary>
    public static Vec3f ModelOrigin(ItemStack? stack)
    {
        float[]? arr = AttachmentAttributes.Read(stack, "immersiveBackpackAttachment")["origin"].AsArray<float>();
        return arr is { Length: >= 3 } ? new(arr[0], arr[1], arr[2]) : new Vec3f(0.5f, 0f, 0.5f);
    }
}
