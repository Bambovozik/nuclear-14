using System.Collections.Generic;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Corvax.Traps;

public enum TripwireDirection : byte
{
    North,
    East,
    South,
    West,
}

public enum TripwirePayload : byte
{
    None,
    Gun,
    Grenade,
}

[Serializable, NetSerializable]
public enum TripwireVisualLayers : byte
{
    Base,
    Middle1,
    Middle2,
}

[Serializable, NetSerializable]
public enum TripwireVisuals : byte
{
    Visual,
    Length,
    EndNorth,
    EndEast,
    EndSouth,
    EndWest,
    GunNorth,
    GunEast,
    GunSouth,
    GunWest,
    TntNorth,
    TntEast,
    TntSouth,
    TntWest,
}

/// <summary>
///     A tripwire that can be armed with either a gun or an explosive.
///     Crossing the wire fires the gun or detonates the grenade once.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class TripwireComponent : Component
{
    [DataField, AutoNetworkedField]
    public TripwireDirection Direction = TripwireDirection.North;

    [DataField, AutoNetworkedField]
    public TripwirePayload Payload = TripwirePayload.None;

    [DataField, AutoNetworkedField]
    public bool Triggered;

    /// <summary>
    ///     Total number of tiles covered by this wire, including the trigger tile.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Length = 1;

    /// <summary>
    ///     Invisible trigger entities placed on the continuation tiles.
    /// </summary>
    public List<EntityUid> TriggerProxies = new();

    /// <summary>
    ///     Name of the container slot holding the installed weapon or grenade.
    /// </summary>
    [DataField]
    public string ContainerId = "tripwire_payload";
}
