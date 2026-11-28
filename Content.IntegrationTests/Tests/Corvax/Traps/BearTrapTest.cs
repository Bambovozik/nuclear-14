using Content.Server.Corvax.Traps;
using Content.Shared.Corvax.Traps;
using Content.Shared.DoAfter;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.StepTrigger.Components;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Traits;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.IntegrationTests.Tests.Corvax.Traps;

[TestFixture]
public sealed class BearTrapTest
{
    [Test]
    public async Task DeployAndFold()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var tileDefMan = server.ResolveDependency<ITileDefinitionManager>();

        var map = await pair.CreateTestMap();

        EntityUid trap = default;
        EntityUid user = default;
        BearTrapComponent trapComp = default!;
        StepTriggerComponent trigger = default!;

        await server.WaitPost(() =>
        {
            // UseInHand deploys in front of the user, which faces south by default (0, -1).
            var plating = tileDefMan["Plating"];
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(0, -1), new Tile(plating.TileId));

            user = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            trap = entMan.SpawnEntity("N14BearTrap", map.GridCoords);

            trapComp = entMan.GetComponent<BearTrapComponent>(trap);
            trigger = entMan.GetComponent<StepTriggerComponent>(trap);

            Assert.That(entMan.HasComponent<ItemComponent>(trap));
            Assert.That(trapComp.Deployed, Is.False);
            Assert.That(trigger.Active, Is.False);
            Assert.That(entMan.GetComponent<TransformComponent>(trap).Anchored, Is.False);

            var hands = entMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, trap, checkActionBlocker: false), Is.True);
        });

        await server.WaitPost(() =>
        {
            var ev = new UseInHandEvent(user);
            entMan.EventBus.RaiseLocalEvent(trap, ev);

            Assert.That(ev.Handled, Is.True);
            Assert.That(trapComp.Deployed, Is.True);
            Assert.That(trigger.Active, Is.True);
            Assert.That(entMan.GetComponent<TransformComponent>(trap).Anchored, Is.True);
            Assert.That(entMan.GetComponent<HandsComponent>(user).ActiveHand?.HeldEntity, Is.Null);

            var trapSystem = entMan.System<BearTrapSystem>();
            Assert.That(trapSystem.TryFold((trap, trapComp), user), Is.True);
            Assert.That(trapComp.Deployed, Is.False);
            Assert.That(trigger.Active, Is.False);
            Assert.That(entMan.GetComponent<TransformComponent>(trap).Anchored, Is.False);
            Assert.That(entMan.GetComponent<HandsComponent>(user).ActiveHand?.HeldEntity, Is.EqualTo(trap));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CatchAndFreeVictim()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var tileDefMan = server.ResolveDependency<ITileDefinitionManager>();

        var map = await pair.CreateTestMap();

        EntityUid trap = default;
        EntityUid victim = default;
        BearTrapComponent trapComp = default!;
        StepTriggerComponent trigger = default!;

        await server.WaitPost(() =>
        {
            var plating = tileDefMan["Plating"];
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(0, -1), new Tile(plating.TileId));

            victim = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            trap = entMan.SpawnEntity("N14BearTrap", map.GridCoords);
            trapComp = entMan.GetComponent<BearTrapComponent>(trap);
            trigger = entMan.GetComponent<StepTriggerComponent>(trap);

            // The dummy lacks the component that real mobs get, but prying needs it.
            entMan.EnsureComponent<DoAfterComponent>(victim);

            var hands = entMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(victim, trap, checkActionBlocker: false), Is.True);

            var use = new UseInHandEvent(victim);
            entMan.EventBus.RaiseLocalEvent(trap, use);
            Assert.That(trapComp.Deployed, Is.True);

            // Simulate the step trigger firing on the victim.
            var step = new StepTriggeredOnEvent(trap, victim);
            entMan.EventBus.RaiseLocalEvent(trap, ref step);

            Assert.That(trapComp.State, Is.EqualTo(BearTrapState.Closed));
            Assert.That(trapComp.Victim, Is.EqualTo(victim));
            Assert.That(trigger.Active, Is.False);
            Assert.That(entMan.HasComponent<TrappedByBearTrapComponent>(victim), Is.True);
        });

        await pair.RunTicksSync(5);

        await server.WaitPost(() =>
        {
            var trapSystem = entMan.System<BearTrapSystem>();
            Assert.That(trapSystem.TryOpen(trap, victim), Is.True);
        });

        // OpenTime is 2.5 seconds.
        await pair.RunSeconds(3);

        await server.WaitPost(() =>
        {
            Assert.That(trapComp.State, Is.EqualTo(BearTrapState.Broken));
            Assert.That(trapComp.Victim, Is.Null);
            Assert.That(entMan.HasComponent<TrappedByBearTrapComponent>(victim), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SapperTraitIsImmuneToTraps()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var protoMan = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();
        var serMan = server.ResolveDependency<ISerializationManager>();

        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var trait = protoMan.Index(new ProtoId<TraitPrototype>("N14CarefulSteps"));
            var user = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);

            foreach (var function in trait.Functions)
                function.OnPlayerSpawn(user, factory, entMan, serMan);

            Assert.That(entMan.TryGetComponent(user, out StepTriggerImmuneComponent? immune), Is.True);
            Assert.That(immune!.Whitelist, Is.Not.Null);

            foreach (var proto in new[] { "N14BearTrap", "N14Tripwire", "N14TripwireTriggerProxy" })
            {
                var trap = entMan.SpawnEntity(proto, map.GridCoords);
                var trigger = entMan.GetComponent<StepTriggerComponent>(trap);
                var groups = trigger.TriggerGroups;

                Assert.That(groups, Is.Not.Null, proto);
                Assert.That(groups!.IsValid(immune), Is.True, proto);
            }
        });

        await pair.CleanReturnAsync();
    }
}
