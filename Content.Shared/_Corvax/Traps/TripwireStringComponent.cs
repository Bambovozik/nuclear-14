using Robust.Shared.Prototypes;

namespace Content.Shared.Corvax.Traps;

/// <summary>
///     A spool of tripwire string. Dragging it with the left mouse button lays a short line
///     of tripwires between the start and end tiles.
/// </summary>
[RegisterComponent]
public sealed partial class TripwireStringComponent : Component
{
    /// <summary>
    ///     Prototype placed on every tile of the stretched line.
    /// </summary>
    [DataField]
    public EntProtoId SegmentProto = "N14Tripwire";

    /// <summary>
    ///     Maximum number of tiles the string can be stretched across.
    /// </summary>
    [DataField]
    public int MaxLength = 3;
}
