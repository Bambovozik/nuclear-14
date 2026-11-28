using System.Numerics;
using Content.Shared.Corvax.Traps;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Client.Corvax.Traps;

/// <summary>
///     Highlights the tiles that the stretched wire will cover while the string is dragged.
/// </summary>
public sealed class TripwireDragPreviewOverlay : Overlay
{
    [Dependency] private readonly IEntityManager _entities = default!;

    private readonly TripwireDragPlacementSystem _system;
    private readonly SharedTransformSystem _transform;
    private readonly SharedMapSystem _map;
    private readonly TurfSystem _turf;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public TripwireDragPreviewOverlay(TripwireDragPlacementSystem system)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _transform = _entities.System<SharedTransformSystem>();
        _map = _entities.System<SharedMapSystem>();
        _turf = _entities.System<TurfSystem>();
        ZIndex = 1000;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_system.TryGetPreview(out var gridUid, out var start, out var end, out var maxLength))
            return;

        if (!_entities.TryGetComponent(gridUid, out MapGridComponent? grid))
            return;

        if (_transform.GetMapId(gridUid) != args.MapId)
            return;

        bool IsWall(Vector2i tile)
        {
            var tileRef = _map.GetTileRef(gridUid, grid, tile);
            return !tileRef.IsSpace() && _turf.IsTileBlocked(tileRef, CollisionGroup.Impassable);
        }

        bool IsFree(Vector2i tile)
        {
            var tileRef = _map.GetTileRef(gridUid, grid, tile);
            return !tileRef.IsSpace() && !_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable);
        }

        TripwireDirection direction;
        Vector2i first;
        Vector2i last;
        int length;

        if (start == end)
        {
            if (!TripwireDragGeometry.TryGetSingleTile(start, IsWall, IsFree, out direction))
                return;

            first = last = start;
            length = 1;
        }
        else if (!TripwireDragGeometry.TryGetSpan(start, end, maxLength, IsWall, IsFree,
                     out direction, out first, out last, out length))
        {
            return;
        }

        var step = TripwireDragGeometry.Step(direction);
        var handle = args.WorldHandle;
        handle.SetTransform(_transform.GetWorldMatrix(gridUid));

        var half = grid.TileSizeHalfVector * 0.9f;

        for (var i = 0; i < length; i++)
        {
            // GridTileToLocal already returns the centre of the tile.
            var local = _map.GridTileToLocal(gridUid, grid, first + step * i);
            var center = local.Position;
            var box = new Box2(center - half, center + half);
            handle.DrawRect(box, new Color(0.2f, 0.8f, 0.3f, 0.35f));
        }

        handle.SetTransform(Matrix3x2.Identity);
    }
}
