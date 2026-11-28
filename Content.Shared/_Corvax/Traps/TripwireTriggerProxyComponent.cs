namespace Content.Shared.Corvax.Traps;

/// <summary>
///     An invisible step trigger that forwards crossings to the real tripwire entity.
///     Used so one wire can cover up to three tiles while still having a single payload.
/// </summary>
[RegisterComponent]
public sealed partial class TripwireTriggerProxyComponent : Component
{
    /// <summary>
    ///     The tripwire that owns this continuation trigger.
    /// </summary>
    public EntityUid Wire;
}
