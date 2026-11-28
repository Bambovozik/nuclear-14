using System;
using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.Corvax.Traps;

/// <summary>
///     Client request to stretch a single tripwire between two tiles.
///     Only the endpoints are sent; the server recomputes direction and length.
/// </summary>
[Serializable, NetSerializable]
public sealed class TripwireDragPlaceEvent : EntityEventArgs
{
    public NetEntity Tool;
    public NetCoordinates Start;
    public NetCoordinates End;

    public TripwireDragPlaceEvent()
    {
    }

    public TripwireDragPlaceEvent(NetEntity tool, NetCoordinates start, NetCoordinates end)
    {
        Tool = tool;
        Start = start;
        End = end;
    }
}

public static class TripwireDragGeometry
{
    /// <summary>
    ///     Unit step in grid tile indices for a wire direction.
    /// </summary>
    public static Vector2i Step(TripwireDirection direction) => direction switch
    {
        TripwireDirection.North => new Vector2i(0, 1),
        TripwireDirection.East => new Vector2i(1, 0),
        TripwireDirection.South => new Vector2i(0, -1),
        _ => new Vector2i(-1, 0),
    };

    /// <summary>
    ///     Resolves the tiles that a wall-to-wall drag actually covers. Both ends of the
    ///     resulting span must be adjacent to a wall; wall tiles under the cursor are trimmed.
    /// </summary>
    public static bool TryGetSpan(
        Vector2i start,
        Vector2i end,
        int maxLength,
        Func<Vector2i, bool> isWall,
        Func<Vector2i, bool> isFree,
        out TripwireDirection direction,
        out Vector2i first,
        out Vector2i last,
        out int length)
    {
        direction = TripwireDirection.North;
        first = start;
        last = end;
        length = 0;

        var delta = end - start;
        if (delta == Vector2i.Zero)
            return false;

        Vector2i step;
        if (Math.Abs(delta.X) >= Math.Abs(delta.Y))
        {
            direction = delta.X > 0 ? TripwireDirection.East : TripwireDirection.West;
            step = new Vector2i(Math.Sign(delta.X), 0);
        }
        else
        {
            // Grid Y grows north, just like world Y.
            direction = delta.Y > 0 ? TripwireDirection.North : TripwireDirection.South;
            step = new Vector2i(0, Math.Sign(delta.Y));
        }

        // The player is allowed to start and finish the drag on the walls themselves.
        var cursor = start;
        for (var i = 0; i < 8 && isWall(cursor); i++)
            cursor += step;
        first = cursor;

        cursor = end;
        for (var i = 0; i < 8 && isWall(cursor); i++)
            cursor -= step;
        last = cursor;

        var span = last - first;
        int distance;
        if (step.X != 0)
        {
            if (span.Y != 0 || (span.X != 0 && Math.Sign(span.X) != step.X))
                return false;
            distance = Math.Abs(span.X);
        }
        else
        {
            if (span.X != 0 || (span.Y != 0 && Math.Sign(span.Y) != step.Y))
                return false;
            distance = Math.Abs(span.Y);
        }

        length = distance + 1;
        if (length < 1 || length > maxLength)
            return false;

        // A tripwire is only useful when it is anchored to a wall at both ends.
        if (!isWall(first - step) || !isWall(last + step))
            return false;

        for (var i = 0; i < length; i++)
        {
            if (!isFree(first + step * i))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Resolves a single-tile wire placed with a click. The tile must be free and
    ///     have a wall on both sides along one of the grid axes.
    /// </summary>
    public static bool TryGetSingleTile(
        Vector2i tile,
        Func<Vector2i, bool> isWall,
        Func<Vector2i, bool> isFree,
        out TripwireDirection direction)
    {
        direction = TripwireDirection.North;
        if (!isFree(tile))
            return false;

        foreach (var candidate in new[]
                 {
                     TripwireDirection.North,
                     TripwireDirection.East,
                     TripwireDirection.South,
                     TripwireDirection.West,
                 })
        {
            var step = Step(candidate);
            if (isWall(tile - step) && isWall(tile + step))
            {
                direction = candidate;
                return true;
            }
        }

        return false;
    }
}
