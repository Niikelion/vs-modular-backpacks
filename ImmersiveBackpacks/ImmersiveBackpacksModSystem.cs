using ImmersiveBackpacks.behaviours;
using ImmersiveBackpacks.blocks;
using ImmersiveBackpacks.items;
using ImmersiveModularBackpacks.Attachments;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ImmersiveBackpacks;

public class ImmersiveBackpacksModSystem : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterItemClass("ImmersiveBag", typeof(ItemImmersiveBag));
        api.RegisterBlockClass("ImmersiveBackpack", typeof(BlockImmersiveBackpack));
        api.RegisterBlockEntityClass("ImmersiveBackpackBE", typeof(BlockEntityImmersiveBackpack));
        api.RegisterCollectibleBehaviorClass("ImmersiveBackpackPlacement", typeof(BackpackPlacementBehavior));
        api.RegisterCollectibleBehaviorClass("ImmersiveToolstrapAttachment", typeof(ToolstrapAttachmentBehavior));
        api.RegisterCollectibleBehaviorClass("ImmersiveEmptyBagShape", typeof(EmptyBagShapeBehavior));
        api.RegisterCollectibleBehaviorClass("ImmersiveSingleItemBag", typeof(SingleItemBagBehavior));
        api.RegisterEntityBehaviorClass("immersivebackpacklight", typeof(EntityBehaviorBackpackLight));

        WarnAboutOldBackpackFixes(api);
    }

    // Backpack Fixes up to 1.0.14 is compiled against the attachment API as it was before 2.0, yet still loads.
    private static void WarnAboutOldBackpackFixes(ICoreAPI api)
    {
        string version = api.ModLoader.GetMod("backpackfixes")?.Info.Version;
        if (System.Version.TryParse(version, out var installed) && installed <= new System.Version(1, 0, 14))
            api.Logger.Warning("Backpack Fixes {0} was made for Modular Backpacks 1.7 and breaks with 2.0: " +
                "update or remove it. Its tool roll and most of its tool support are part of 2.0.", version);
    }

    public override void StartServerSide(ICoreServerAPI api) { }

    public override void StartClientSide(ICoreClientAPI api)
    {
        AttachmentTransformEditor.Register(api);
        AttachmentComposer.StackShapeSources.Add(EmptyBagShapeBehavior.WornShape);
#if VSMCP_BRIDGE
        // Client-side only on purpose: single-player runs this ModSystem twice, and the bridge's action
        // registry is static - registering from one side keeps it a single registration.
        compat.BridgeActions.TryRegister(api);
#endif
    }

    // The list is static, so it outlives the world.
    public override void Dispose() => AttachmentComposer.StackShapeSources.Remove(EmptyBagShapeBehavior.WornShape);
}
