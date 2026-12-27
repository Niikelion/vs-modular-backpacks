using System;
using System.Linq;
using System.Reflection;
using ImmersiveBackpacks.blocks;
using ImmersiveBackpacks.inventory;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using VSMCP;

namespace ToolstrapMatrixFixture;

public sealed class ToolstrapMatrixFixtureMod : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        VsmcpApi.RegisterAction("ib_matrix_attach_holders", ActionSide.Server, AttachHolders,
            "Attach toolstraps or toolrolls to the placed backpack's left and right strap points for matrix setup.",
            new
            {
                type = "object",
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    z = new { type = "integer" },
                    holder = new { type = "string" }
                },
                required = new[] { "x", "y", "z" }
            }, module: "toolstrapmatrixfixture");

        VsmcpApi.RegisterAction("ib_matrix_set_tool", ActionSide.Server, SetTool,
            "Attempt inserting a tool into every slot of an attached tool holder, reporting inventory and attachment acceptance.",
            new
            {
                type = "object",
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    z = new { type = "integer" },
                    point = new { type = "string" },
                    code = new { type = "string" },
                    preset = new { type = "string" }
                },
                required = new[] { "x", "y", "z", "point", "code" }
            }, module: "toolstrapmatrixfixture");
    }

    private static object AttachHolders(ActionArgs args, ActionContext context)
    {
        try
        {
            var pos = new BlockPos(args.GetInt("x"), args.GetInt("y"), args.GetInt("z"));
            if (context.Server.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityImmersiveBackpack container)
                return new { ok = false, error = "No backpack at the requested position." };

            if (container.AttachmentPoints.Length == 0)
            {
                var backpack = context.Server.World.GetItem(new AssetLocation("game:backpack-normal"));
                if (backpack == null) return new { ok = false, error = "Backpack item was not found." };
                container.InitFromItemStack(new ItemStack(backpack));
            }

            // place_block fires no placement hook, so face the left-strap/flap corner at the matrix camera.
            container.MeshAngleRad = GameMath.PI * 1.5f;
            container.MarkDirty(true);

            string holder = args.GetString("holder", "toolstrap");
            var item = context.Server.World.GetItem(new AssetLocation("immersivemodularbackpacks:" + holder));
            if (item == null) return new { ok = false, error = $"Item '{holder}' was not found." };

            var player = context.Server.World.AllOnlinePlayers.FirstOrDefault();
            foreach (string pointCode in new[] { "left_strap", "right_strap" })
            {
                int pointIndex = Array.FindIndex(container.AttachmentPoints, point => point.Code == pointCode);
                if (pointIndex < 0) return new { ok = false, error = $"Bag has no {pointCode} point." };
                if (container.AttachedItems[pointIndex] != null) continue;

                var slot = new DummySlot(new ItemStack(item));
                AttachMethod.Invoke(container, new object[] { pointIndex, slot, player });
                if (container.AttachedItems[pointIndex] == null)
                    return new { ok = false, error = $"Failed to attach {holder} at {pointCode}." };
            }

            return new { ok = true, attached = true };
        }
        catch (Exception exception)
        {
            return new { ok = false, error = exception.ToString() };
        }
    }

    private static object SetTool(ActionArgs args, ActionContext context)
    {
        try
        {
            return TrySetTool(args, context);
        }
        catch (Exception exception)
        {
            return new { ok = false, error = exception.ToString() };
        }
    }

    private static object TrySetTool(ActionArgs args, ActionContext context)
    {
        var pos = new BlockPos(args.GetInt("x"), args.GetInt("y"), args.GetInt("z"));
        if (context.Server.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityImmersiveBackpack container)
            return new { ok = false, error = "No backpack at the requested position." };

        string pointCode = args.GetString("point");
        int ownerIndex = Array.FindIndex(container.AttachmentPoints, point => point.Code == pointCode);
        if (ownerIndex < 0 || container.AttachedItems[ownerIndex] is not { } strapStack)
            return new { ok = false, error = $"No attachment at {pointCode}." };
        int baseSlots = container.Inventory.Count - container.AttachedItems.Sum(BackpackSlotLayout.AddonSlotCount);
        var range = BackpackSlotLayout.AddonRanges(baseSlots, container.AttachedItems)[ownerIndex];
        var strap = AttachmentFactory.For(strapStack, context.Server.World, container.AttachmentPoints[ownerIndex]);
        if (strap == null || range.count < 1 || strap.Points.Count != range.count)
            return new { ok = false, error = $"Attachment at {pointCode} does not expose one point per tool slot." };
        if (range.offset < 0 || range.offset + range.count > container.Inventory.Count)
            return new { ok = false, error = "Cargo slot is out of range." };

        int[] slots = Enumerable.Range(range.offset, range.count).ToArray();
        foreach (int index in slots)
        {
            var slot = container.Inventory[index];
            if (!slot.Empty) slot.TakeOutWhole();
            slot.MarkDirty();
        }

        string code = args.GetString("code");
        var item = context.Server.World.GetItem(new AssetLocation(code));
        if (item == null)
            return new { ok = true, accepted = false, available = false, reason = $"Item '{code}' was not found.", slots };

        string preset = args.GetString("preset", null);
        string presetMod = preset?.Split(':')[0];
        if (presetMod != null && !context.Server.ModLoader.IsModEnabled(presetMod))
            return new { ok = true, accepted = false, available = false, reason = $"Mod '{presetMod}' is not loaded.", slots };

        bool inventoryAccepted = true, attachmentAccepted = true, accepted = true;
        int moved = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = container.Inventory[slots[i]];
            var source = new DummySlot(new ItemStack(item));
            ApplyPreset(source.Itemstack, preset);
            var candidate = AttachmentFactory.For(source.Itemstack, context.Server.World);
            bool pointAccepts = candidate != null && strap.Points[i].Accepts(candidate);
            bool slotAccepts = slot.CanHold(source);
            int put = pointAccepts && slotAccepts ? source.TryPutInto(context.Server.World, slot, 1) : 0;

            attachmentAccepted &= pointAccepts;
            inventoryAccepted &= slotAccepts;
            accepted &= put == 1 && slot.Itemstack?.Collectible == item && source.Empty;
            moved += put;
            slot.MarkDirty();
        }

        string reason = !inventoryAccepted && !attachmentAccepted ? "Inventory filter and attachment point reject this item."
            : !inventoryAccepted ? "Inventory filter rejects this item (tags/storage flags)."
            : !attachmentAccepted ? "Attachment point rejects this item."
            : !accepted ? "Slot transfer failed."
            : "Inserted through the inventory transfer path; attachment point accepts it.";
        return new { ok = true, accepted, available = true, inventoryAccepted, attachmentAccepted, moved, reason,
            point = pointCode, slots, code = item.Code.ToString() };
    }

    private static void ApplyPreset(ItemStack stack, string preset)
    {
        if (preset == null || !preset.StartsWith("toolsmith:")) return;

        string tool = preset["toolsmith:".Length..];
        var multi = new TreeAttribute();
        multi.SetAttribute("head", ToolsmithNode($"toolsmith:item/parts/{tool}/heads/advanced",
            ("material", "game:block/metal/ingot/steel")));
        multi.SetAttribute("handle", ToolsmithNode($"toolsmith:item/parts/{tool}/handles/fine/handle",
            ("wood", "game:block/wood/debarked/oak")));
        multi.SetAttribute("binding", ToolsmithNode($"toolsmith:item/parts/{tool}/handles/universal/binding/metal-metalhead",
            ("material", "game:block/metal/ingot/copper")));

        ((TreeAttribute)stack.Attributes).SetAttribute("modularMultiPartRenderData", multi);
    }

    private static TreeAttribute ToolsmithNode(string shapePath, params (string Code, string Texture)[] textures)
    {
        var part = new TreeAttribute();
        part.SetString("partShapeIndex", shapePath);

        var partTextures = new TreeAttribute();
        foreach (var (code, texture) in textures)
        {
            partTextures.SetString(code, texture);
        }

        part.SetAttribute("partTextures", partTextures);

        var node = new TreeAttribute();
        node.SetAttribute("modularPartRenderData", part);
        return node;
    }

    private static readonly MethodInfo AttachMethod = typeof(BlockEntityImmersiveBackpack).GetMethod(
        "Attach",
        BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(nameof(BlockEntityImmersiveBackpack), "Attach");
}
