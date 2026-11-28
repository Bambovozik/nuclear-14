using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Corvax.Traps;

public enum BearTrapState : byte
{
    Open,
    Closed,
    Broken,
}

[Serializable, NetSerializable]
public enum BearTrapVisuals : byte
{
    Base,
    Open,
    Closed,
    Broken,
}

/// <summary>
///     A bear trap item. It can be carried folded, set on the floor and folded back up.
///     Once set, it closes on the first entity that steps on it, damages it and keeps it in place
///     until somebody opens the jaws again.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BearTrapComponent : Component
{
    [DataField, AutoNetworkedField]
    public BearTrapState State = BearTrapState.Open;

    /// <summary>
    ///     Whether the trap is currently set on the floor.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Deployed;

    [DataField, AutoNetworkedField]
    public EntityUid? Victim;

    [DataField]
    public DamageSpecifier Damage = new();

    /// <summary>
    ///     Sound played when the jaws snap shut on a victim.
    /// </summary>
    [DataField]
    public SoundSpecifier SnapSound = new SoundPathSpecifier("/Audio/Corvax/Effects/bear_trap_snap.wav");

    /// <summary>
    ///     How long it takes to pry the jaws open.
    /// </summary>
    [DataField]
    public float OpenTime = 2.5f;

    [DataField]
    public ProtoId<AlertPrototype> TrappedAlert = "TrappedByBearTrap";
}

/// <summary>
///     Added to the victim while its leg is caught in a bear trap.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class TrappedByBearTrapComponent : Component
{
    [DataField]
    public EntityUid Trap;

    /// <summary>
    ///     Physics body type the victim had before the trap froze them in place.
    /// </summary>
    public BodyType OriginalBodyType;
}

[Serializable, NetSerializable]
public sealed partial class OpenBearTrapDoAfterEvent : SimpleDoAfterEvent
{
}
