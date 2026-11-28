using System;
using System.Numerics;
using Content.Shared.Corvax.Traps;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;

namespace Content.Client.Corvax.Traps;

/// <summary>
///     Draws the continuation of a stretched tripwire on the tiles after the trigger tile.
/// </summary>
public sealed class TripwireVisualizerSystem : VisualizerSystem<TripwireComponent>
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    protected override void OnAppearanceChange(EntityUid uid, TripwireComponent comp, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        var length = 1;
        if (AppearanceSystem.TryGetData<int>(uid, TripwireVisuals.Length, out var value, args.Component))
            length = Math.Clamp(value, 1, 3);

        // Same coordinate convention as TripwireSystem.DirectionVector on the server.
        var step = comp.Direction switch
        {
            TripwireDirection.North => new Vector2(0, 1),
            TripwireDirection.East => new Vector2(1, 0),
            TripwireDirection.South => new Vector2(0, -1),
            _ => new Vector2(-1, 0),
        };

        var state = comp.Direction is TripwireDirection.North or TripwireDirection.South
            ? "rastyazhka_middle_vertical"
            : "rastyazhka_middle_horizontal";

        var sprite = (uid, args.Sprite);

        for (var i = 1; i <= 2; i++)
        {
            var layer = i == 1 ? TripwireVisualLayers.Middle1 : TripwireVisualLayers.Middle2;

            _sprite.LayerSetRsiState(sprite, layer, state);
            _sprite.LayerSetOffset(sprite, layer, step * i);
            _sprite.LayerSetVisible(sprite, layer, i < length);
        }
    }
}
