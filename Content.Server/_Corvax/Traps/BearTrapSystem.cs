using System.Numerics;
using Content.Server.Popups;
using Content.Shared.Alert;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Corvax.Traps;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Components;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Verbs;
using Content.Shared._Shitmed.Targeting;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.Server.Corvax.Traps;

/// <summary>
///     Server-side logic for the portable bear trap.
/// </summary>
public sealed class BearTrapSystem : EntitySystem
{
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly StepTriggerSystem _stepTrigger = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BearTrapComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BearTrapComponent, StepTriggerAttemptEvent>(OnStepAttempt);
        SubscribeLocalEvent<BearTrapComponent, StepTriggeredOnEvent>(OnSteppedOn);
        SubscribeLocalEvent<BearTrapComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<BearTrapComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<BearTrapComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<BearTrapComponent, GetVerbsEvent<InteractionVerb>>(OnGetVerbs);
        SubscribeLocalEvent<BearTrapComponent, OpenBearTrapDoAfterEvent>(OnOpenDoAfter);
        SubscribeLocalEvent<BearTrapComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<BearTrapComponent> trap, ref MapInitEvent args)
    {
        if (trap.Comp.Deployed)
        {
            var xform = Transform(trap);
            if (xform.GridUid != null && !xform.Anchored)
                _transform.AnchorEntity(trap.Owner, xform);
        }

        SetArmed(trap, trap.Comp.Deployed && trap.Comp.State == BearTrapState.Open);
        UpdateVisuals(trap);
    }

    private void OnShutdown(Entity<BearTrapComponent> trap, ref ComponentShutdown args)
    {
        if (trap.Comp.Victim is not { } victim)
            return;

        if (HasComp<BlockMovementComponent>(victim))
            RemComp<BlockMovementComponent>(victim);

        UnfreezeVictim(victim);
        _alerts.ClearAlert(victim, trap.Comp.TrappedAlert);
    }

    private void OnStepAttempt(Entity<BearTrapComponent> trap, ref StepTriggerAttemptEvent args)
    {
        args.Continue = trap.Comp.Deployed && trap.Comp.State == BearTrapState.Open;
    }

    private void OnSteppedOn(Entity<BearTrapComponent> trap, ref StepTriggeredOnEvent args)
    {
        var comp = trap.Comp;
        if (!comp.Deployed || comp.State != BearTrapState.Open || comp.Victim != null)
            return;

        comp.State = BearTrapState.Closed;
        comp.Victim = args.Tripper;
        SetArmed(trap, false);
        Dirty(trap, comp);

        _audio.PlayPvs(comp.SnapSound, trap);

        _damage.TryChangeDamage(args.Tripper, comp.Damage, origin: trap, targetPart: TargetBodyPart.Feet);

        var block = EnsureComp<BlockMovementComponent>(args.Tripper);
        block.BlockInteraction = false; // the victim must be able to open the trap

        FreezeVictim(trap, args.Tripper);
        _alerts.ShowAlert(args.Tripper, comp.TrappedAlert);

        _popup.PopupEntity(Loc.GetString("bear-trap-snapped"), args.Tripper, args.Tripper, PopupType.LargeCaution);
        _popup.PopupCoordinates(Loc.GetString("bear-trap-snapped-others",
                ("victim", Identity.Name(args.Tripper, EntityManager))),
            Transform(trap).Coordinates, PopupType.MediumCaution);

        UpdateVisuals(trap);
    }

    /// <summary>
    ///     Pins the victim to the tile with the trap: no residual velocity, no physics drift, no input movement.
    /// </summary>
    private void FreezeVictim(Entity<BearTrapComponent> trap, EntityUid victim)
    {
        var trapped = EnsureComp<TrappedByBearTrapComponent>(victim);
        trapped.Trap = trap;

        if (TryComp<PhysicsComponent>(victim, out var physics))
        {
            trapped.OriginalBodyType = physics.BodyType;
            _physics.SetLinearVelocity(victim, Vector2.Zero, body: physics);
            _physics.SetAngularVelocity(victim, 0f, body: physics);
            _physics.SetBodyType(victim, BodyType.Static, body: physics);
        }

        // The trap is placed with SnapgridCenter, so its position is exactly the tile the victim stepped on.
        _transform.SetCoordinates(victim, Transform(trap).Coordinates);
    }

    private void UnfreezeVictim(EntityUid victim)
    {
        if (!TryComp<TrappedByBearTrapComponent>(victim, out var trapped))
            return;

        if (TryComp<PhysicsComponent>(victim, out var physics))
        {
            _physics.SetBodyType(victim, trapped.OriginalBodyType, body: physics);
            _physics.SetLinearVelocity(victim, Vector2.Zero, body: physics);
            _physics.SetAngularVelocity(victim, 0f, body: physics);
        }

        RemComp<TrappedByBearTrapComponent>(victim);
    }

    private void OnUseInHand(Entity<BearTrapComponent> trap, ref UseInHandEvent args)
    {
        if (args.Handled || trap.Comp.Deployed)
            return;

        var userXform = Transform(args.User);
        var coords = userXform.Coordinates.Offset(userXform.LocalRotation.GetCardinalDir().ToVec());

        if (TryDeploy(trap, args.User, coords))
            args.Handled = true;
    }

    private void OnAfterInteract(Entity<BearTrapComponent> trap, ref AfterInteractEvent args)
    {
        if (args.Handled
            || trap.Comp.Deployed
            || args.Target != null
            || !args.CanReach)
            return;

        if (TryDeploy(trap, args.User, args.ClickLocation))
            args.Handled = true;
    }

    /// <summary>
    ///     Drops the carried trap on the selected tile, snaps it to the grid and arms it.
    /// </summary>
    private bool TryDeploy(Entity<BearTrapComponent> trap, EntityUid user, EntityCoordinates coords)
    {
        var comp = trap.Comp;
        if (comp.Deployed)
            return false;

        if (comp.State != BearTrapState.Open)
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-broken"), user, user);
            return false;
        }

        if (!coords.IsValid(EntityManager))
            return false;

        var target = coords.SnapToGrid(EntityManager);
        var gridUid = _transform.GetGrid(target);
        if (gridUid == null || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
            return false;
        }

        var tile = _map.GetTileRef(gridUid.Value, grid, target);
        if (tile.IsSpace() || _turf.IsTileBlocked(tile, CollisionGroup.Impassable))
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
            return false;
        }

        // Never arm a trap under the person setting it: otherwise it snaps shut immediately.
        var userCoords = Transform(user).Coordinates;
        if (_transform.GetGrid(userCoords) == gridUid
            && _map.TileIndicesFor(gridUid.Value, grid, userCoords)
            == _map.TileIndicesFor(gridUid.Value, grid, target))
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
            return false;
        }

        // Deployed traps are always anchored, so the grid's tile list is enough to avoid stacking.
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid.Value, grid, tile.GridIndices);
        while (anchored.MoveNext(out var entity))
        {
            if (entity == trap.Owner)
                continue;

            if (TryComp<BearTrapComponent>(entity.Value, out var other) && other.Deployed)
            {
                _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
                return false;
            }
        }

        if (!_hands.TryDrop(user, trap.Owner, target, checkActionBlocker: false))
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
            return false;
        }

        _transform.SetCoordinates(trap, target);

        if (!_transform.AnchorEntity(trap.Owner))
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-place"), user, user);
            return false;
        }

        comp.Deployed = true;
        comp.State = BearTrapState.Open;
        SetArmed(trap, true);
        Dirty(trap, comp);
        UpdateVisuals(trap);

        _popup.PopupEntity(Loc.GetString("bear-trap-deployed"), user, user);
        return true;
    }

    /// <summary>
    ///     Folds a set trap back into an item and attempts to put it into the user's hand.
    /// </summary>
    public bool TryFold(Entity<BearTrapComponent> trap, EntityUid user)
    {
        var comp = trap.Comp;
        if (!comp.Deployed)
            return false;

        if (comp.Victim != null || comp.State == BearTrapState.Closed)
        {
            _popup.PopupEntity(Loc.GetString("bear-trap-cant-fold"), user, user);
            return false;
        }

        SetArmed(trap, false);
        _transform.Unanchor(trap.Owner);

        comp.Deployed = false;
        Dirty(trap, comp);
        UpdateVisuals(trap);

        if (_hands.TryPickupAnyHand(user, trap.Owner, checkActionBlocker: false))
            _popup.PopupEntity(Loc.GetString("bear-trap-folded"), user, user);
        else
            _popup.PopupEntity(Loc.GetString("bear-trap-folded-floor"), user, user);

        return true;
    }

    private void OnInteractHand(Entity<BearTrapComponent> trap, ref InteractHandEvent args)
    {
        if (args.Handled || !trap.Comp.Deployed)
            return;

        if (trap.Comp.State == BearTrapState.Closed)
        {
            args.Handled = TryOpen(trap, args.User);
            return;
        }

        args.Handled = TryFold(trap, args.User);
    }

    private void OnGetVerbs(Entity<BearTrapComponent> trap, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !trap.Comp.Deployed)
            return;

        var user = args.User;

        if (trap.Comp.State == BearTrapState.Closed)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("bear-trap-verb-open"),
                Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/unbuckle.svg.192dpi.png")),
                Act = () => TryOpen(trap, user),
                Priority = 2,
            });
            return;
        }

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("bear-trap-verb-fold"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/fold.svg.192dpi.png")),
            Act = () => TryFold(trap, user),
            Priority = 1,
        });
    }

    private void OnOpenDoAfter(Entity<BearTrapComponent> trap, ref OpenBearTrapDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        FinishOpen(trap);
        args.Handled = true;
    }

    /// <summary>
    ///     Starts prying the jaws open. Also used by the "trapped" alert click.
    /// </summary>
    public bool TryOpen(EntityUid uid, EntityUid user)
    {
        if (!TryComp<BearTrapComponent>(uid, out var comp) || comp.State != BearTrapState.Closed)
            return false;

        var doAfter = new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(comp.OpenTime),
            new OpenBearTrapDoAfterEvent(), uid, target: uid)
        {
            BreakOnMove = false, // the trapped person can't move anyway
            BreakOnDamage = true,
            NeedHand = true,
            BlockDuplicate = true,
        };

        return _doAfter.TryStartDoAfter(doAfter);
    }

    private void FinishOpen(Entity<BearTrapComponent> trap)
    {
        var comp = trap.Comp;
        comp.State = BearTrapState.Broken;
        SetArmed(trap, false);

        if (comp.Victim is { } victim)
        {
            if (HasComp<BlockMovementComponent>(victim))
                RemComp<BlockMovementComponent>(victim);

            UnfreezeVictim(victim);

            _alerts.ClearAlert(victim, comp.TrappedAlert);
            _popup.PopupEntity(Loc.GetString("bear-trap-freed"), victim, victim, PopupType.Medium);
            comp.Victim = null;
        }

        Dirty(trap, comp);
        _popup.PopupCoordinates(Loc.GetString("bear-trap-opened"), Transform(trap).Coordinates, PopupType.Medium);
        UpdateVisuals(trap);
    }

    private void SetArmed(Entity<BearTrapComponent> trap, bool armed)
    {
        if (TryComp<StepTriggerComponent>(trap, out var trigger))
            _stepTrigger.SetActive(trap.Owner, armed, trigger);
    }

    private void UpdateVisuals(Entity<BearTrapComponent> trap)
    {
        if (!TryComp<AppearanceComponent>(trap, out var appearance))
            return;

        var state = trap.Comp.State;
        if (!trap.Comp.Deployed && state == BearTrapState.Open)
            state = BearTrapState.Closed;

        var visual = state switch
        {
            BearTrapState.Closed => BearTrapVisuals.Closed,
            BearTrapState.Broken => BearTrapVisuals.Broken,
            _ => BearTrapVisuals.Open,
        };

        _appearance.SetData(trap, BearTrapVisuals.Base, visual, appearance);
    }
}
