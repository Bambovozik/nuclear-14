using Content.Server.Corvax.Traps;
using Content.Shared.Corvax.Traps;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using ClientInputSystem = Robust.Client.GameObjects.InputSystem;
using ServerPlayerManager = Robust.Server.Player.IPlayerManager;

namespace Content.IntegrationTests.Tests.Corvax.Traps;

[TestFixture]
public sealed class TripwireTest
{
    [Test]
    public async Task PlacesThreeTileWireFromArmLength()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var tileDefMan = server.ResolveDependency<ITileDefinitionManager>();
        var map = await pair.CreateTestMap();

        EntityUid user = default;
        EntityUid spool = default;
        EntityUid wire = default;
        TripwireComponent wireComp = default!;

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var plating = tileDefMan["Plating"];

            // The line needs three solid tiles in a row.
            for (var x = 0; x <= 2; x++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, 0), new Tile(plating.TileId));

            user = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            spool = entMan.SpawnEntity("N14TripwireString", map.GridCoords);

            var hands = entMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, spool, checkActionBlocker: false), Is.True);

            var start = mapSystem.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(0, 0));
            var end = mapSystem.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(2, 0));

            Assert.That(entMan.System<TripwireStringSystem>().TryPlace(user, spool, start, end), Is.True);

            var query = entMan.EntityQueryEnumerator<TripwireComponent>();
            Assert.That(query.MoveNext(out wire, out var comp), Is.True);
            wireComp = comp;

            Assert.That(wireComp.Direction, Is.EqualTo(TripwireDirection.East));
            Assert.That(wireComp.Length, Is.EqualTo(3));
            Assert.That(wireComp.TriggerProxies, Has.Count.EqualTo(2));
            Assert.That(entMan.GetComponent<TransformComponent>(wire).Anchored, Is.True);
            Assert.That(entMan.IsQueuedForDeletion(spool), Is.True);

            var proxies = wireComp.TriggerProxies;
            for (var i = 0; i < proxies.Count; i++)
            {
                var proxyTile = mapSystem.TileIndicesFor(map.Grid.Owner, map.Grid.Comp,
                    entMan.GetComponent<TransformComponent>(proxies[i]).Coordinates);
                Assert.That(proxyTile, Is.EqualTo(new Vector2i(i + 1, 0)));
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ClickPlacesSingleTileWire()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var user = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            var spool = entMan.SpawnEntity("N14TripwireString", map.GridCoords);

            var hands = entMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, spool, checkActionBlocker: false), Is.True);

            var tile = mapSystem.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);
            Assert.That(entMan.System<TripwireStringSystem>().TryPlace(user, spool, tile, tile), Is.True);

            var query = entMan.EntityQueryEnumerator<TripwireComponent>();
            Assert.That(query.MoveNext(out var wire, out var comp), Is.True);
            Assert.That(comp.Length, Is.EqualTo(1));
            Assert.That(comp.TriggerProxies, Is.Empty);
            Assert.That(entMan.GetComponent<TransformComponent>(wire).Anchored, Is.True);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RejectsLineThroughSpace()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var user = entMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            var spool = entMan.SpawnEntity("N14TripwireString", map.GridCoords);

            var hands = entMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, spool, checkActionBlocker: false), Is.True);

            var start = mapSystem.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);
            var end = mapSystem.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(0, 2));

            // Only the starting tile has a floor, so the line cannot be placed.
            Assert.That(entMan.System<TripwireStringSystem>().TryPlace(user, spool, start, end), Is.False);
            Assert.That(entMan.IsQueuedForDeletion(spool), Is.False);

            var query = entMan.EntityQueryEnumerator<TripwireComponent>();
            Assert.That(query.MoveNext(out _, out _), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ClientDragSendsPlacement()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true,
            Dirty = true,
        });

        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();
        var sPlayerMan = server.ResolveDependency<ServerPlayerManager>();
        var cPlayerMan = client.ResolveDependency<IPlayerManager>();
        var inputMan = client.ResolveDependency<IInputManager>();
        var inputSys = cEntMan.System<ClientInputSystem>();
        var timing = client.ResolveDependency<IGameTiming>();

        var map = await pair.CreateTestMap();

        EntityUid user = default;
        EntityUid spool = default;

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var plating = server.ResolveDependency<ITileDefinitionManager>()["Plating"];

            for (var x = 0; x <= 2; x++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, 0), new Tile(plating.TileId));

            var session = sPlayerMan.GetSessionById(client.Session!.UserId);
            user = sEntMan.SpawnEntity("MobHumanDummy", map.GridCoords);
            sPlayerMan.SetAttachedEntity(session, user);

            spool = sEntMan.SpawnEntity("N14TripwireString", map.GridCoords);
            Assert.That(sEntMan.System<SharedHandsSystem>()
                .TryPickupAnyHand(user, spool, checkActionBlocker: false), Is.True);
        });

        await pair.RunTicksSync(10);

        Assert.That(cPlayerMan.LocalEntity, Is.Not.Null);

        var mapSystemClient = cEntMan.System<SharedMapSystem>();
        var grid = cEntMan.GetComponent<MapGridComponent>(map.CGridUid);
        var start = cEntMan.GetCoordinates(sEntMan.GetNetCoordinates(
            server.System<SharedMapSystem>().GridTileToLocal(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero)));
        var end = cEntMan.GetCoordinates(sEntMan.GetNetCoordinates(
            server.System<SharedMapSystem>().GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(2, 0))));

        Assert.That(mapSystemClient.TileIndicesFor(map.CGridUid, grid, start), Is.EqualTo(Vector2i.Zero));

        var function = EngineKeyFunctions.Use;
        var functionId = inputMan.NetworkBindMap.KeyFunctionID(function);

        void Send(BoundKeyState state, EntityCoordinates coords)
        {
            inputSys.HandleInputCommand(client.Session, function,
                new ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction, functionId)
                {
                    State = state,
                    Coordinates = coords,
                    ScreenCoordinates = default,
                    Uid = default,
                });
        }

        await client.WaitPost(() => Send(BoundKeyState.Down, start));
        await pair.RunTicksSync(2);
        await client.WaitPost(() => Send(BoundKeyState.Up, end));
        await pair.RunTicksSync(10);

        await server.WaitPost(() =>
        {
            var query = sEntMan.EntityQueryEnumerator<TripwireComponent>();
            Assert.That(query.MoveNext(out _, out var comp), Is.True);
            Assert.That(comp.Direction, Is.EqualTo(TripwireDirection.East));
            Assert.That(comp.Length, Is.EqualTo(3));
        });

        await pair.CleanReturnAsync();
    }
}
