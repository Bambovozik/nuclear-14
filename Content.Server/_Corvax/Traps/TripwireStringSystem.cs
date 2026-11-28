using System.Numerics;
using Content.Server.Popups;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Corvax.Traps;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Server.Corvax.Traps;

/// <summary>
///     Dragging a held spool of string lays one tripwire up to three tiles long.
///     The tile where the drag starts holds the payload; the rest are just continuations.
/// </summary>
public sealed class TripwireStringSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly TripwireSystem _tripwire = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        SubscribeNetworkEvent<TripwireDragPlaceEvent>(OnDragPlace);
    }

    private void OnDragPlace(TripwireDragPlaceEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { Valid: true } user)
            return;

        TryPlace(user, GetEntity(ev.Tool), GetCoordinates(ev.Start), GetCoordinates(ev.End));
    }

    /// <summary>
    ///     Places a tripwire line for <paramref name="user"/>. Only the tile the drag started on
    ///     has to be within reach; the rest of the line extends away from the player.
    /// </summary>
    public bool TryPlace(EntityUid user, EntityUid tool, EntityCoordinates start, EntityCoordinates end)
    {
        if (!Exists(user) || !Exists(tool))
            return false;

        if (!TryComp<HandsComponent>(user, out var hands) || tool != hands.ActiveHand?.HeldEntity)
            return false;

        if (!TryComp<TripwireStringComponent>(tool, out var spool))
            return false;

        if (!start.IsValid(EntityManager) || !end.IsValid(EntityManager))
            return false;

        var gridUid = start.GetGridUid(EntityManager);
        if (gridUid == null || gridUid != end.GetGridUid(EntityManager))
            return false;

        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var startTile = _map.TileIndicesFor(gridUid.Value, grid, start);
        var endTile = _map.TileIndicesFor(gridUid.Value, grid, end);

        bool IsWall(Vector2i tile)
        {
            var tileRef = _map.GetTileRef(gridUid.Value, grid, tile);
            return !tileRef.IsSpace() && _turf.IsTileBlocked(tileRef, CollisionGroup.Impassable);
        }

        bool IsFree(Vector2i tile)
        {
            var tileRef = _map.GetTileRef(gridUid.Value, grid, tile);
            return !tileRef.IsSpace() && !_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable);
        }

        TripwireDirection direction;
        Vector2i first;
        Vector2i last;
        int length;

        if (startTile == endTile)
        {
            // A plain click places a single tile, as long as it is a gap between two walls.
            if (!TripwireDragGeometry.TryGetSingleTile(startTile, IsWall, IsFree, out direction))
            {
                _popup.PopupEntity(Loc.GetString("tripwire-string-no-walls"), user, user);
                return false;
            }

            first = last = startTile;
            length = 1;
        }
        else if (!TripwireDragGeometry.TryGetSpan(startTile, endTile, spool.MaxLength, IsWall, IsFree,
                     out direction, out first, out last, out length))
        {
            _popup.PopupEntity(Loc.GetString("tripwire-string-no-walls"), user, user);
            return false;
        }

        var step = TripwireDragGeometry.Step(direction);
        var firstCoords = _map.GridTileToLocal(gridUid.Value, grid, first);

        // Only the starting tile has to be reachable. Checking every tile would make a
        // three-tile wire impossible to place while standing at one of its ends.
        if (!firstCoords.InRange(EntityManager, _transform, Transform(user).Coordinates,
                SharedInteractionSystem.InteractionRange))
        {
            return false;
        }

        for (var i = 0; i < length; i++)
        {
            var coords = _map.GridTileToLocal(gridUid.Value, grid, first + step * i);

            foreach (var entity in coords.GetEntitiesInTile(lookupSystem: _lookup))
            {
                if (HasComp<TripwireComponent>(entity) || HasComp<TripwireTriggerProxyComponent>(entity))
                {
                    _popup.PopupEntity(Loc.GetString("tripwire-string-blocked"), user, user);
                    return false;
                }
            }
        }

        var wire = Spawn(spool.SegmentProto, firstCoords);
        var tripwire = (wire, Comp<TripwireComponent>(wire));

        _tripwire.SetDirection(tripwire, direction);
        _tripwire.SetLength(tripwire, length);

        // Keep the wire on its tile instead of letting it be nudged around.
        _transform.AnchorEntity(wire);

        QueueDel(tool);

        _popup.PopupEntity(Loc.GetString("tripwire-string-stretched",
            ("count", length), ("max", spool.MaxLength)), user, user);

        return true;
    }
}
