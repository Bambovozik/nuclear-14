using System;
using System.Numerics;
using Content.Shared.Corvax.Traps;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.GameObjects;

namespace Content.Client.Corvax.Traps;

/// <summary>
///     Turns a left-button click or drag while holding a string into a tripwire placement request.
///     A click places a single tile, a drag stretches the line in the drag direction.
/// </summary>
public sealed class TripwireDragPlacementSystem : EntitySystem
{
    [Dependency] private readonly InputSystem _inputSystem = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private EntityUid? _tool;
    private EntityUid? _gridUid;
    private Vector2i _startTile;
    private Vector2i _endTile;
    private int _maxLength = 3;
    private bool _mouseDown;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesOutsidePrediction = true;

        _overlay.AddOverlay(new TripwireDragPreviewOverlay(this));

        CommandBinds.Builder
            .BindBefore(EngineKeyFunctions.Use,
                new PointerInputCmdHandler(OnUse, false, true),
                new[] { typeof(SharedInteractionSystem) })
            .Register<TripwireDragPlacementSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<TripwireDragPlacementSystem>();
        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_mouseDown)
            return;

        // The button may have been released outside of the game window, in which case we never
        // receive the key-up command. Bail out instead of leaving a stale preview behind.
        if (!ValidTool() || _inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) != BoundKeyState.Down)
        {
            Cancel();
            return;
        }

        var mapPos = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);

        if (_mapManager.TryFindGridAt(mapPos, out var gridUid, out _))
        {
            _endTile = _map.TileIndicesFor(gridUid, Comp<MapGridComponent>(gridUid), mapPos);
        }
    }

    public bool TryGetPreview(out EntityUid gridUid, out Vector2i start, out Vector2i end, out int maxLength)
    {
        gridUid = _gridUid ?? default;
        start = _startTile;
        end = _endTile;
        maxLength = _maxLength;
        return _mouseDown && _gridUid != null;
    }

    private bool OnUse(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        if (_inputSystem.Predicted)
            return false;

        if (args.State == BoundKeyState.Down)
            return OnMouseDown(args);

        if (args.State == BoundKeyState.Up)
            return OnMouseUp(args);

        return false;
    }

    private bool OnMouseDown(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        Cancel();

        var user = _playerManager.LocalEntity;
        if (user == null || !TryComp<HandsComponent>(user, out var hands))
            return false;

        var held = hands.ActiveHand?.HeldEntity;
        if (held == null
            || !TryComp<TripwireStringComponent>(held.Value, out var spool)
            || !TryGetTile(args.Coordinates, out var gridUid, out var tile))
        {
            return false;
        }

        _tool = held.Value;
        _gridUid = gridUid;
        _startTile = tile;
        _endTile = tile;
        _maxLength = Math.Max(1, spool.MaxLength);
        _mouseDown = true;

        return true;
    }

    private bool OnMouseUp(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        if (!_mouseDown)
            return false;

        if (!ValidTool() || !TryGetTile(args.Coordinates, out var endGrid, out var endTile)
            || endGrid != _gridUid)
        {
            Cancel();
            return false;
        }

        _endTile = endTile;
        _mouseDown = false;

        var tool = _tool!.Value;
        var grid = _gridUid!.Value;

        // The server needs the actual starting tile, not just the release position.
        // Sending the same tile twice is fine: it places a single-tile wire.
        RaiseNetworkEvent(new TripwireDragPlaceEvent(GetNetEntity(tool),
            GetNetCoordinates(GridTileToLocal(grid, _startTile)),
            GetNetCoordinates(GridTileToLocal(endGrid, endTile))));

        Cancel();
        return true;
    }

    private bool ValidTool()
    {
        if (_tool == null || !Exists(_tool.Value))
            return false;

        var user = _playerManager.LocalEntity;
        if (user == null || !TryComp<HandsComponent>(user, out var hands))
            return false;

        return hands.ActiveHand?.HeldEntity == _tool;
    }

    private bool TryGetTile(EntityCoordinates coords, out EntityUid gridUid, out Vector2i tile)
    {
        gridUid = default;
        tile = default;

        var maybeGrid = coords.GetGridUid(EntityManager);
        if (maybeGrid == null || !TryComp<MapGridComponent>(maybeGrid, out var grid))
            return false;

        gridUid = maybeGrid.Value;
        tile = _map.TileIndicesFor(gridUid, grid, coords);
        return true;
    }

    private EntityCoordinates GridTileToLocal(EntityUid gridUid, Vector2i tile)
    {
        if (TryComp<MapGridComponent>(gridUid, out var grid))
            return _map.GridTileToLocal(gridUid, grid, tile);

        return EntityCoordinates.Invalid;
    }

    private void Cancel()
    {
        _tool = null;
        _gridUid = null;
        _mouseDown = false;
    }
}
