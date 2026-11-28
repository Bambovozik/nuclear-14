using Content.Server.Corvax.Traps;
using Content.Shared.Alert;
using Content.Shared.Corvax.Traps;
using JetBrains.Annotations;

namespace Content.Server.Corvax.Alert.Click;

[UsedImplicitly]
[DataDefinition]
public sealed partial class OpenBearTrap : IAlertClick
{
    public void AlertClicked(EntityUid player)
    {
        var entManager = IoCManager.Resolve<IEntityManager>();
        if (!entManager.TryGetComponent(player, out TrappedByBearTrapComponent? trapped))
            return;

        entManager.EntitySysManager.GetEntitySystem<BearTrapSystem>().TryOpen(trapped.Trap, player);
    }
}
