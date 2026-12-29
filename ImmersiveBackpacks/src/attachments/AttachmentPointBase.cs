#nullable enable
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace ImmersiveModularBackpacks.Attachments;

/// <summary>
/// Base <see cref="IAttachmentPoint"/> carrying the shared geometry (code, box, occupant transform, anchor);
/// subclasses decide acceptance. The geometry is used as given, in block units; load it with
/// <see cref="SlotDataLoader"/> to take it from the owner shape's <c>slot_&lt;code&gt;</c> markers.
/// </summary>
public abstract class AttachmentPointBase(
    string code,
    Cuboidf box,
    AttachmentTransform? transform = null,
    Vec3f? origin = null,
    AttachmentMirror mirror = AttachmentMirror.None,
    bool isVirtual = false,
    IReadOnlyList<string>? memberCodes = null,
    IReadOnlyList<string>? tags = null)
    : IAttachmentPoint, ITaggedAttachmentPoint
{
    public string Code { get; } = code;
    public bool IsVirtual { get; } = isVirtual;
    public IReadOnlyList<string> MemberCodes { get; } = memberCodes ?? [];
    public IReadOnlyList<string> Tags { get; } = tags ?? [];
    public Cuboidf Box { get; } = box;
    public AttachmentTransform Transform { get; } = transform ?? AttachmentTransform.Identity;
    public Vec3f Origin { get; } = origin ?? box.Center.ToVec3f();
    public AttachmentMirror Mirror { get; } = mirror;

    public abstract bool Accepts(IAttachment attachment);

    public virtual void OnAttached(IAttachment child, IAttachmentHost host) { }

    public virtual void OnDetached() { }

}
