using System;
using System.Linq;
using System.Numerics;
using Content.Server.Explosion.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Popups;
using Content.Shared.Explosion.Components.OnTrigger;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Corvax.Traps;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.Containers;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Server.Corvax.Traps;

/// <summary>
///     Tripwire logic. A gun or a grenade can be installed; crossing the wire consumes the payload.
/// </summary>
public sealed class TripwireSystem : EntitySystem
{
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly ContainerSystem _container = default!;
    [Dependency] private readonly TriggerSystem _trigger = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<TripwireComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<TripwireComponent, StepTriggerAttemptEvent>(OnStepAttempt);
        SubscribeLocalEvent<TripwireComponent, StepTriggeredOnEvent>(OnStepTriggered);
        SubscribeLocalEvent<TripwireComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<TripwireComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<TripwireComponent, GetVerbsEvent<InteractionVerb>>(OnGetVerbs);
        SubscribeLocalEvent<TripwireComponent, ComponentShutdown>(OnShutdown);

        SubscribeLocalEvent<TripwireTriggerProxyComponent, StepTriggerAttemptEvent>(OnProxyStepAttempt);
        SubscribeLocalEvent<TripwireTriggerProxyComponent, StepTriggeredOnEvent>(OnProxyStepTriggered);
    }

    private void OnShutdown(Entity<TripwireComponent> wire, ref ComponentShutdown args)
    {
        ClearProxies(wire.Comp);
    }

    private void OnProxyStepAttempt(Entity<TripwireTriggerProxyComponent> proxy, ref StepTriggerAttemptEvent args)
    {
        args.Continue = TryComp(proxy.Comp.Wire, out TripwireComponent? wire)
                        && !wire.Triggered
                        && wire.Payload != TripwirePayload.None;
    }

    private void OnProxyStepTriggered(Entity<TripwireTriggerProxyComponent> proxy, ref StepTriggeredOnEvent args)
    {
        if (!TryComp(proxy.Comp.Wire, out TripwireComponent? wire))
            return;

        Trigger((proxy.Comp.Wire, wire), args.Tripper);
    }

    private void OnMapInit(Entity<TripwireComponent> wire, ref MapInitEvent args)
    {
        _container.EnsureContainer<ContainerSlot>(wire, wire.Comp.ContainerId);
        UpdateVisuals(wire);
    }

    private void OnStepAttempt(Entity<TripwireComponent> wire, ref StepTriggerAttemptEvent args)
    {
        args.Continue = !wire.Comp.Triggered && wire.Comp.Payload != TripwirePayload.None;
    }

    private void OnStepTriggered(Entity<TripwireComponent> wire, ref StepTriggeredOnEvent args)
    {
        Trigger(wire, args.Tripper);
    }

    /// <summary>
    ///     Fires the installed payload. Also used by the invisible continuation triggers.
    /// </summary>
    public void Trigger(Entity<TripwireComponent> wire, EntityUid tripper)
    {
        var comp = wire.Comp;
        if (comp.Triggered || comp.Payload == TripwirePayload.None)
            return;

        if (!_container.TryGetContainer(wire, comp.ContainerId, out var container)
            || container.ContainedEntities.Count == 0)
            return;

        var payload = container.ContainedEntities[0];

        switch (comp.Payload)
        {
            case TripwirePayload.Gun:
                if (TryComp<GunComponent>(payload, out var gun))
                {
                    // N14 pistols start with an open bolt, which makes TakeAmmoEvent return no cartridge.
                    // Close it before firing, exactly like a normal shot would.
                    if (TryComp<ChamberMagazineAmmoProviderComponent>(payload, out var chamber) &&
                        chamber.BoltClosed == false)
                    {
                        _gun.SetBoltClosed(payload, chamber, true);
                    }

                    _gun.ChangeTarget(tripper, gun);

                    // Coordinates are relative to the wire, not to the rotated gun inside the container.
                    var target = new EntityCoordinates(wire.Owner, DirectionVector(comp.Direction) * 10f);

                    // Holderless guns fire as themselves; this is the pattern used by gun signal controls.
                    _gun.AttemptShoot(payload, payload, gun, target);
                }
                break;

            case TripwirePayload.Grenade:
                _trigger.Trigger(payload, tripper);
                break;
        }

        comp.Triggered = true;
        Dirty(wire, comp);
        UpdateVisuals(wire);

        _popup.PopupCoordinates(Loc.GetString("tripwire-triggered"), Transform(wire).Coordinates,
            PopupType.MediumCaution);
    }

    private void OnInteractUsing(Entity<TripwireComponent> wire, ref InteractUsingEvent args)
    {
        if (args.Handled || wire.Comp.Triggered || wire.Comp.Payload != TripwirePayload.None)
            return;

        var payload = TripwirePayload.None;
        if (HasComp<GunComponent>(args.Used))
            payload = TripwirePayload.Gun;
        else if (HasComp<ExplodeOnTriggerComponent>(args.Used) && HasComp<ExplosiveComponent>(args.Used))
            payload = TripwirePayload.Grenade;

        if (payload == TripwirePayload.None)
            return;

        if (!_hands.TryDrop(args.User, args.Used))
            return;

        var container = _container.EnsureContainer<ContainerSlot>(wire, wire.Comp.ContainerId);
        if (!_container.Insert(args.Used, container))
        {
            _hands.PickupOrDrop(args.User, args.Used);
            return;
        }

        wire.Comp.Payload = payload;
        Dirty(wire, wire.Comp);
        UpdateVisuals(wire);

        _popup.PopupEntity(Loc.GetString("tripwire-armed"), args.User, args.User);
        args.Handled = true;
    }

    /// <summary>
    ///     Empty-hand interaction takes the installed gun or grenade back.
    /// </summary>
    private void OnInteractHand(Entity<TripwireComponent> wire, ref InteractHandEvent args)
    {
        if (args.Handled || wire.Comp.Payload == TripwirePayload.None)
            return;

        Unload(wire, args.User);
        _popup.PopupEntity(Loc.GetString("tripwire-unloaded"), args.User, args.User);
        args.Handled = true;
    }

    private void OnGetVerbs(Entity<TripwireComponent> wire, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;

        if (wire.Comp.Payload != TripwirePayload.None)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("tripwire-verb-unload"),
                Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/eject.svg.192dpi.png")),
                Act = () => Unload(wire, user),
            });
        }
    }

    /// <summary>
    ///     Sets the direction in which the wire continues from its trigger tile.
    /// </summary>
    public void SetDirection(Entity<TripwireComponent> wire, TripwireDirection direction)
    {
        if (wire.Comp.Direction == direction)
            return;

        wire.Comp.Direction = direction;
        Dirty(wire, wire.Comp);
        RebuildProxies(wire);
        UpdateVisuals(wire);
    }

    /// <summary>
    ///     Sets how many tiles the wire covers, including the trigger tile itself.
    /// </summary>
    public void SetLength(Entity<TripwireComponent> wire, int length)
    {
        var value = Math.Clamp(length, 1, 3);
        if (wire.Comp.Length == value)
            return;

        wire.Comp.Length = value;
        Dirty(wire, wire.Comp);
        RebuildProxies(wire);
        UpdateVisuals(wire);
    }

    private void RebuildProxies(Entity<TripwireComponent> wire)
    {
        ClearProxies(wire.Comp);

        if (wire.Comp.Length <= 1)
            return;

        var origin = Transform(wire.Owner).Coordinates;
        var step = DirectionVector(wire.Comp.Direction);

        for (var i = 1; i < wire.Comp.Length; i++)
        {
            var proxy = Spawn("N14TripwireTriggerProxy", origin.Offset(step * i));
            Comp<TripwireTriggerProxyComponent>(proxy).Wire = wire.Owner;
            wire.Comp.TriggerProxies.Add(proxy);
        }
    }

    private void ClearProxies(TripwireComponent comp)
    {
        foreach (var proxy in comp.TriggerProxies)
            QueueDel(proxy);

        comp.TriggerProxies.Clear();
    }

    private void Unload(Entity<TripwireComponent> wire, EntityUid user)
    {
        if (!_container.TryGetContainer(wire, wire.Comp.ContainerId, out var container))
            return;

        foreach (var payload in container.ContainedEntities.ToArray())
        {
            _container.Remove(payload, container);
            _hands.PickupOrDrop(user, payload);
        }

        wire.Comp.Payload = TripwirePayload.None;
        Dirty(wire, wire.Comp);
        UpdateVisuals(wire);
    }

    private static Vector2 DirectionVector(TripwireDirection direction) => direction switch
    {
        TripwireDirection.North => new Vector2(0, 1),
        TripwireDirection.East => new Vector2(1, 0),
        TripwireDirection.South => new Vector2(0, -1),
        _ => new Vector2(-1, 0),
    };

    private void UpdateVisuals(Entity<TripwireComponent> wire)
    {
        if (!TryComp<AppearanceComponent>(wire, out var appearance))
            return;

        // The wire extends in Direction, so the wall it is anchored to is on the opposite
        // side. The sprite suffix names that wall side, not the direction of travel, which
        // is why the mapping is inverted. This keeps the payload on the wall instead of
        // floating on the far edge of the trigger tile.
        var wallSide = Opposite(wire.Comp.Direction);

        var visual = wire.Comp.Triggered || wire.Comp.Payload == TripwirePayload.None
            ? wallSide switch
            {
                TripwireDirection.North => TripwireVisuals.EndNorth,
                TripwireDirection.East => TripwireVisuals.EndEast,
                TripwireDirection.South => TripwireVisuals.EndSouth,
                _ => TripwireVisuals.EndWest,
            }
            : wire.Comp.Payload == TripwirePayload.Gun
                ? wallSide switch
                {
                    TripwireDirection.North => TripwireVisuals.GunNorth,
                    TripwireDirection.East => TripwireVisuals.GunEast,
                    TripwireDirection.South => TripwireVisuals.GunSouth,
                    _ => TripwireVisuals.GunWest,
                }
                : wallSide switch
                {
                    TripwireDirection.North => TripwireVisuals.TntNorth,
                    TripwireDirection.East => TripwireVisuals.TntEast,
                    TripwireDirection.South => TripwireVisuals.TntSouth,
                    _ => TripwireVisuals.TntWest,
                };

        _appearance.SetData(wire, TripwireVisuals.Visual, visual, appearance);
        _appearance.SetData(wire, TripwireVisuals.Length, wire.Comp.Length, appearance);
    }

    private static TripwireDirection Opposite(TripwireDirection direction) => direction switch
    {
        TripwireDirection.North => TripwireDirection.South,
        TripwireDirection.East => TripwireDirection.West,
        TripwireDirection.South => TripwireDirection.North,
        _ => TripwireDirection.East,
    };
}
