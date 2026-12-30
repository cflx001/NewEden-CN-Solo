using Eden.Data.World.Combat.Npcs;
using Eden.Gameplay.Ammunition;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Chat;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Drones;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Mining;
using Eden.Protocol.Chat;
using Eden.Protocol.Combat;
using Eden.Protocol.Development;
using Eden.Protocol.Docking;
using Eden.Protocol.Flight;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Skills;
using Eden.Protocol.Targeting;
using Eden.Protocol.Tests.Ammunition;
using Eden.Protocol.Tests.PilotSessions;
using Eden.Server;
using Eden.World.Catalog;
using Eden.World.Runtime;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fixture = Eden.Protocol.Tests.Combat.NpcCombatTests.Fixture;

namespace Eden.Protocol.Tests.Combat;

public sealed class AutoFireTests
{
    private static PilotCallContext Client(TestWorld db, IServiceProvider services)
    {
        using (CatalogDbContext catalog = new(new WorldDatabase(db.Path).CatalogPath, writable: true))
        {
            catalog.Database.ExecuteSqlRaw(
                """
                INSERT OR IGNORE INTO SourceRecord VALUES ('client/asteroidcountbytypeidbeltid','40009232','{{}}'),
                    ('client/asteroidcountbytypeidbeltid','40009245','{{}}');
                INSERT OR IGNORE INTO DogmaAttribute(Id,Name) VALUES (153,'warpCapacitorNeed');
                INSERT OR IGNORE INTO TypeAttribute VALUES (601,153,8.66e-7);
                """
            );
        }
        var pilot = db.Store.FindPilot(1000001)!;
        PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            p => services.GetRequiredService<FlightSessionFactory>().Create(p),
            10,
            SignedSettings.Empty
        );
        context.Select(pilot);
        if (pilot.Position is not null)
        {
            context.Flight.Snapshot();
        }
        return context;
    }

    [Fact]
    public void PlayerLocalChatOnlyControlsItsOwnSessionAndDoesNotBroadcast()
    {
        using TestWorld db = new(liveWorld: true);
        using var scope = db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(db, services);
        Assert.Equal((long)PilotRole.Player, context.Roles);
        var chat = services.GetRequiredService<ChatHandler>();
        var runtime = services.GetRequiredService<IXmppChat>();
        var token = Assert.IsType<string>(chat.CallWire(context, "chatAuthenticationService", "GetAuthenticationToken", []));
        var connection = runtime.Authenticate("90000001", token);
        var room = new ChatRoom(ChatRoomKind.Local, context.Pilot.SystemId);
        runtime.Join(connection.Id, room, null);
        while (connection.Events.TryRead(out _)) { }
        var auto = services.GetRequiredService<AutoFireHandler>();
        var store = services.GetRequiredService<IPilotAutoFire>();
        runtime.Send(connection.Id, room, "!autofire on", "enable");
        Assert.False(store.Enabled(Fixture.PilotId));
        using (var other = db.Services.CreateScope())
        {
            Assert.Empty(other.ServiceProvider.GetRequiredService<ChatHandler>().TakeAutoFireCommands());
        }
        auto.ProcessChat(context);
        Assert.True(store.Enabled(Fixture.PilotId));
        Assert.False(store.Enabled(90000002));
        Assert.True(connection.Events.TryRead(out var enable));
        Assert.Equal("enable", Assert.IsType<ChatEvent.Message>(enable.Event).Id);
        Assert.True(enable.PrivateEcho);
        Assert.Equal(0, enable.ArchiveSequence);
        runtime.Send(connection.Id, room, "!autofire off", "disable");
        auto.ProcessChat(context);
        Assert.False(store.Enabled(Fixture.PilotId));
        Assert.True(connection.Events.TryRead(out var disable));
        Assert.Equal("disable", Assert.IsType<ChatEvent.Message>(disable.Event).Id);
        Assert.True(disable.PrivateEcho);
        Assert.Equal(0, disable.ArchiveSequence);
        runtime.Send(connection.Id, room, "!autofireworks", "ordinary");
        Assert.True(connection.Events.TryRead(out var delivery));
        Assert.IsType<ChatEvent.Message>(delivery.Event);
        Assert.False(delivery.PrivateEcho);
        Assert.True(delivery.ArchiveSequence > 0);
        runtime.Disconnect(connection.Id);
    }

    [Fact]
    public void ManualSingleShotDoesNotBecomeAnAutomaticRepeatAndManualCyclesSurviveOff()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var combat = services.GetRequiredService<CombatHandler>();
        var auto = services.GetRequiredService<AutoFireHandler>();
        var modules = services.GetRequiredService<ModuleActivationHandler>();
        Command(services, context, "on");
        targeting.Call(context, "dogmaIM", "AddTarget", [f.Npc.Id]);
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        Assert.Same(PilotCallResult.None, modules.Call(context, "dogmaIM", "Activate", [f.Module, "targetAttack", f.Npc.Id, 0L]));
        f.Clock.Milliseconds += 2000;
        combat.Advance(context);
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.Same(PilotCallResult.None, modules.Call(context, "dogmaIM", "Activate", [f.Module, "targetAttack", f.Npc.Id, 5L]));
        auto.Advance(context);
        Command(services, context, "off");
        Assert.NotNull(combat.ActiveEffect(f.Pilot, f.Module));
        f.Clock.Milliseconds += 2000;
        combat.Advance(context);
        Assert.Equal(3, context.NotificationsBeforeFlight.OfType<DamageMessageNotification>().Count());
    }

    [Fact]
    public void ResponseStartsOnceAndManualRequestJoinsThePendingScan()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        long id = f.Npc.Id;
        services.GetRequiredService<SharedTargetLocks>().Add(id, context.Pilot.ShipId);
        targeting.ConfigureResponse(1);
        targeting.Advance(context);
        targeting.Respond(context);
        Assert.True(targeting.IsPending(id));
        var result = Assert.IsType<PilotCallResult.Success>(targeting.Call(context, "dogmaIM", "AddTarget", [id]));
        var reply = Assert.IsType<TargetLockReply>(result.Reply);
        Assert.True(reply.Pending);
        Assert.NotNull(reply.Completion);
        Assert.False(reply.Completion.IsCompleted);
        Assert.False(targeting.IsLocked(id));
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        targeting.Respond(context);
        Assert.True(targeting.IsLocked(id));
        Assert.True(reply.Completion.IsCompletedSuccessfully);
        var events = context.Notifications.OfType<TargetChanged>().Where(n => n.TargetId == id).Select(n => n.Change);
        Assert.Equal(new[] { TargetChange.OtherAdded, TargetChange.ResponseStarted, TargetChange.Added }, events);
    }

    [Fact]
    public void ResponseRespectsPreferenceManualUnlockAndFiveSecondQueue()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        long second;
        using (var world = LiveWorld.Find(f.Db.Path)!.Economy.Begin())
        {
            var npc = world.Set<WorldNpc>().Single(n => n.Id != f.Npc.Id);
            second = npc.Id;
            npc.X = f.Npc.Position.X + 2000;
            npc.Y = f.Npc.Position.Y;
            npc.Z = f.Npc.Position.Z;
            world.Commit();
        }
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var incoming = services.GetRequiredService<SharedTargetLocks>();
        var hud = services.GetRequiredService<AutoFireControlHandler>();
        incoming.Add(f.Npc.Id, context.Pilot.ShipId);
        incoming.Add(second, context.Pilot.ShipId);
        targeting.Advance(context);
        targeting.Respond(context);
        Assert.False(targeting.IsPending(f.Npc.Id));
        Assert.IsType<PilotCallResult.Success>(hud.Call(context, "edenAutoFire", "GetEnabled", [context.Pilot.PilotId, 1L]));
        targeting.Respond(context);
        long first = Math.Min(f.Npc.Id, second);
        long next = Math.Max(f.Npc.Id, second);
        Assert.True(targeting.IsPending(first));
        Assert.False(targeting.IsPending(next));
        Assert.Single(context.Notifications.OfType<DeveloperQuickGuide>());
        targeting.Respond(context);
        var starts = context.Notifications.OfType<TargetChanged>().Where(n => n.Change == TargetChange.ResponseStarted);
        var start = Assert.Single(starts);
        Assert.Equal("edenScan", start.Arguments[0]);
        Assert.Equal(first, start.TargetId);
        Assert.False(targeting.IsLocked(first));
        targeting.Call(context, "dogmaIM", "CancelAddTarget", [first]);
        Assert.Contains(
            context.Notifications.OfType<TargetChanged>(),
            n => n.Change == TargetChange.ResponseCancelled && n.TargetId == first
        );
        f.Clock.Milliseconds += 4999;
        targeting.Respond(context);
        Assert.False(targeting.IsPending(next));
        f.Clock.Milliseconds++;
        targeting.Respond(context);
        Assert.True(targeting.IsPending(next));
        Assert.False(targeting.IsPending(first));
        Assert.Equal(new[] { first, next }, starts.Select(n => n.TargetId));
        incoming.Remove(next, context.Pilot.ShipId);
        f.Clock.Milliseconds += 60000;
        targeting.Advance(context);
        targeting.Respond(context);
        Assert.False(targeting.IsPending(next));
        Assert.False(targeting.IsLocked(next));
        Assert.Contains(
            context.Notifications.OfType<TargetChanged>(),
            n => n.Change == TargetChange.ResponseCancelled && n.TargetId == next
        );
        Assert.DoesNotContain(context.Notifications.OfType<TargetChanged>(), n => n.Change == TargetChange.Added);
    }

    [Theory]
    [InlineData(MiningFamily.Ore, 25, 462, UtilityDroneKind.OreMining)]
    [InlineData(MiningFamily.Ice, 25, 465, UtilityDroneKind.IceMining)]
    [InlineData(MiningFamily.Gas, MiningDefinitions.GasCloudCategory, MiningDefinitions.GasCloudGroup, null)]
    public void HarvestFiltersLockedResourcesByEquipmentAndRange(MiningFamily family, int category, int group, UtilityDroneKind? drone)
    {
        StaticSpaceObject rock = new(42, 1, group, category, 1, new(10, 20, 30), 2);
        AutoMiningModule module = new(77, 2000, family, false, null);
        Assert.True(AutoHarvest.Matches(module, rock, 2000));
        Assert.False(AutoHarvest.Matches(module, rock, 2001));
        Assert.False(
            AutoHarvest.Matches(module with { Family = family == MiningFamily.Ice ? MiningFamily.Gas : MiningFamily.Ice }, rock, 1)
        );
        foreach (var kind in new[] { UtilityDroneKind.IceMining, UtilityDroneKind.OreMining })
        {
            Assert.Equal(kind == drone, AutoHarvest.Matches(kind, rock));
        }
    }

    [Fact]
    public void NextChangesFocusWithoutSkippingPaidCooldownAndWarpStopsAutoFire()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        long second;
        using (var world = LiveWorld.Find(f.Db.Path)!.Economy.Begin())
        {
            var npc = world.Set<WorldNpc>().Single(n => n.Id != f.Npc.Id);
            second = npc.Id;
            npc.X = f.Npc.Position.X + 2000;
            npc.Y = f.Npc.Position.Y;
            npc.Z = f.Npc.Position.Z;
            world.Commit();
        }
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var combat = services.GetRequiredService<CombatHandler>();
        var auto = services.GetRequiredService<AutoFireHandler>();
        foreach (long target in new[] { second, f.Npc.Id })
        {
            Assert.IsType<PilotCallResult.Success>(targeting.Call(context, "dogmaIM", "AddTarget", [target]));
            f.Clock.Milliseconds += 10000;
            targeting.Advance(context);
            Assert.True(targeting.IsLocked(target));
        }
        Command(services, context, "on");
        auto.Advance(context);
        Assert.Equal(second, combat.ActiveEffect(f.Pilot, f.Module)?.TargetId);
        Command(services, context, "next");
        auto.Advance(context);
        Assert.Single(context.NotificationsBeforeFlight.OfType<DamageMessageNotification>());
        f.Clock.Milliseconds += 2000;
        auto.Advance(context);
        Assert.Equal(f.Npc.Id, combat.ActiveEffect(f.Pilot, f.Module)?.TargetId);
        Assert.Same(PilotCallResult.None, context.Flight.Execute(new FlightCommand.WarpTo(40009245, 0)));
        f.Clock.Milliseconds += 2000;
        combat.Advance(context);
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.Equal(2, context.NotificationsBeforeFlight.OfType<DamageMessageNotification>().Count());
    }

    [Fact]
    public void HybridTurretWaitsForMagazineAndStopsOnEmpty()
    {
        using AmmunitionTests.Fixture f = new(liveWorld: true);
        f.Load(quantity: 1);
        f.Space();
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var combat = services.GetRequiredService<CombatHandler>();
        var auto = services.GetRequiredService<AutoFireHandler>();
        Command(services, context, "on");
        targeting.Call(context, "dogmaIM", "AddTarget", [f.Npc.Id]);
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        Assert.True(targeting.IsLocked(f.Npc.Id));
        auto.Advance(context);
        Assert.NotNull(combat.ActiveEffect(f.Pilot, f.Gun));
        Assert.Empty(f.Ammo.Read(f.Pilot.PilotId, f.Pilot.ShipId));
        f.Clock.Milliseconds += 15000;
        combat.Advance(context);
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Gun));
        var events = context.Notifications.OfType<ShipEffectChanged>().Where(n => n.Effect.ModuleId == f.Gun).ToArray();
        Assert.Equal(2, events.Length);
        Assert.True(events[0].Start && events[0].Active);
        Assert.Null(events[0].StopTime);
        Assert.False(events[1].Start);
        Assert.False(events[1].Active);
        Assert.Equal(events[1].Time, events[1].StopTime);
        Assert.Single(context.NotificationsBeforeFlight.OfType<DamageMessageNotification>());
    }

    [Fact]
    public async Task LocalChannelAndNativeLockActivateOnSessionTickAndStopBeforeNextPayment()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var updates = services.GetRequiredService<PilotUpdateCoordinator>();
        updates.Enter(context);
        var chat = services.GetRequiredService<ChatHandler>();
        var runtime = services.GetRequiredService<IXmppChat>();
        string token = Assert.IsType<string>(chat.CallWire(context, "chatAuthenticationService", "GetAuthenticationToken", []));
        var connection = runtime.Authenticate("90000001", token);
        ChatRoom room = new(ChatRoomKind.Local, context.Pilot.SystemId);
        runtime.Join(connection.Id, room, null);
        runtime.Send(connection.Id, room, "!autofire on", "1");
        var combat = services.GetRequiredService<CombatHandler>();
        var skill = services.GetRequiredService<SkillHandler>();
        List<BlueInstance> packets = [];
        PilotSessionOutput output = new(
            context,
            1000001,
            10,
            packet =>
            {
                packets.Add(Assert.IsType<BlueInstance>(packet));
                return Task.CompletedTask;
            },
            _ => { }
        );
        PilotSessionCalls calls = new(
            context,
            output,
            services.GetRequiredService<PilotCallRouter>(),
            updates,
            skill,
            f.Clock,
            _ => { },
            1000001,
            10
        );
        await calls.ProcessAsync(PilotServicesTests.Request("dogmaIM", "AddTarget", [f.Npc.Id]));
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        PilotSessionTick tick = new(
            f.Clock,
            updates,
            skill,
            services.GetRequiredService<IAsteroidField>(),
            autoFire: services.GetRequiredService<AutoFireHandler>()
        );
        f.Clock.Milliseconds += 10000;
        await tick.AdvanceAsync(context, output, _ => { }, 1000001, 10);
        Assert.Equal(f.Npc.Id, combat.ActiveEffect(f.Pilot, f.Module)?.TargetId);
        Assert.Contains(packets, p => p.Name.EndsWith(".CallRsp", StringComparison.Ordinal));
        Assert.Contains(
            packets,
            p =>
                p.Name.EndsWith(".Notification", StringComparison.Ordinal)
                && BlueRead.Tuple(Assert.IsType<BlueInstance>(BlueRead.Tuple(p.State, 14)[2]).State, 4)[1] as string == "OnGodmaShipEffect"
        );
        runtime.Send(connection.Id, room, "!autofire off", "2");
        f.Clock.Milliseconds += 1500;
        await tick.AdvanceAsync(context, output, _ => { }, 1000001, 10);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.False(services.GetRequiredService<IPilotAutoFire>().Enabled(f.Pilot.PilotId));
        runtime.Disconnect(connection.Id);
    }

    [Theory]
    [InlineData(ChatRoomKind.Local)]
    [InlineData(ChatRoomKind.Wormhole)]
    public void CommandsOnlyEchoToSenderAndCannotFollowAnotherCharacter(ChatRoomKind kind)
    {
        ChatWorld world = new();
        var first = Guid.NewGuid();
        var other = Guid.NewGuid();
        var sender = Guid.NewGuid();
        var listener = Guid.NewGuid();
        int system = kind == ChatRoomKind.Local ? 30000142 : 31000001;
        var room = new ChatRoom(kind, system);
        world.Update(first, new(90000001, "Pilot", 98000001, system, (long)PilotRole.Player, LocalKind: kind));
        world.Update(other, new(90000002, "Other", 98000001, system, (long)PilotRole.Player, LocalKind: kind));
        world.Connect(first, sender);
        world.Connect(other, listener);
        world.Join(sender, room, null);
        world.Join(listener, room, null);
        var echo = Assert.Single(world.Send(sender, room, "!autofire on", "1", 1));
        Assert.Equal(sender, echo.Recipient);
        Assert.True(echo.PrivateEcho);
        Assert.Empty(world.TakeAutoFireCommands(other));
        Assert.Equal("on", Assert.Single(world.TakeAutoFireCommands(first)));
        world.Send(sender, room, "!autofire on", "2", 2);
        world.Update(first, null);
        Assert.Empty(world.TakeAutoFireCommands(first));
    }

    private static void Command(IServiceProvider services, PilotCallContext context, string action)
    {
        var handler = services.GetRequiredService<DeveloperCommandHandler>();
        Assert.Same(PilotCallResult.None, handler.Call(context, "slash", "SlashCmd", ["/autofire " + action]));
    }

    [Fact]
    public void OnlyCompletedLocksStartWeaponsAndManualStopSurvivesTicks()
    {
        using Fixture f = new(liveWorld: true, useTestClock: true);
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var combat = services.GetRequiredService<CombatHandler>();
        var auto = services.GetRequiredService<AutoFireHandler>();
        var modules = services.GetRequiredService<ModuleActivationHandler>();
        Command(services, context, "on");
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.IsType<PilotCallResult.Success>(targeting.Call(context, "dogmaIM", "AddTarget", [f.Npc.Id]));
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        Assert.True(targeting.IsLocked(f.Npc.Id));
        auto.Advance(context);
        Assert.NotNull(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.Single(context.NotificationsBeforeFlight.OfType<DamageMessageNotification>());
        auto.Advance(context);
        Assert.Single(context.NotificationsBeforeFlight.OfType<DamageMessageNotification>());
        f.Clock.Milliseconds += 1500;
        combat.Advance(context);
        Assert.Equal(2, context.NotificationsBeforeFlight.OfType<DamageMessageNotification>().Count());
        Assert.Same(PilotCallResult.None, modules.Call(context, "dogmaIM", "Deactivate", [f.Module, "targetAttack"]));
        f.Clock.Milliseconds += 3000;
        combat.Advance(context);
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.Equal(2, context.NotificationsBeforeFlight.OfType<DamageMessageNotification>().Count());
        targeting.Call(context, "dogmaIM", "RemoveTarget", [f.Npc.Id]);
        targeting.Call(context, "dogmaIM", "AddTarget", [f.Npc.Id]);
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        auto.Advance(context);
        Assert.NotNull(combat.ActiveEffect(f.Pilot, f.Module));
        targeting.Call(context, "dogmaIM", "RemoveTarget", [f.Npc.Id]);
        f.Clock.Milliseconds += 2000;
        combat.Advance(context);
        auto.Advance(context);
        Assert.Null(combat.ActiveEffect(f.Pilot, f.Module));
        Assert.Equal(3, context.NotificationsBeforeFlight.OfType<DamageMessageNotification>().Count());
    }

    [Fact]
    public void HudUsesSelectedPilotStateWithoutDialogAndRejectsStaleClicks()
    {
        using TestWorld db = new(liveWorld: true);
        using var scope = db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(db, services);
        var handler = Assert.Single(services.GetServices<ISelectedPilotCallHandler>().OfType<AutoFireControlHandler>());
        long pilot = Fixture.PilotId;
        PilotCallResult Call(string method, params object?[] args) => handler.Call(context, "edenAutoFire", method, args);
        bool Value(PilotCallResult reply) => Assert.IsType<bool>(Assert.IsType<PilotCallResult.Success>(reply).Reply.ToBlue());
        Assert.False(Value(Call("GetEnabled", pilot)));
        Assert.IsType<PilotCallResult.Failure>(Call("SetEnabled", pilot + 1, true));
        Assert.IsType<PilotCallResult.Failure>(Call("SetEnabled", pilot, 1L));
        Assert.True(Value(Call("SetEnabled", pilot, true)));
        Assert.True(Value(Call("GetEnabled", pilot)));
        Assert.True(services.GetRequiredService<IPilotAutoFire>().Enabled(pilot));
        Assert.Empty(context.Notifications.OfType<DeveloperQuickGuide>());
        Command(services, context, "off");
        Assert.False(Value(Call("GetEnabled", pilot)));
        Assert.True(Value(Call("SetEnabled", pilot, true)));
        Assert.False(Value(Call("SetEnabled", pilot, false)));
    }

    [Fact]
    public void DisabledByDefaultAndOnlyThePrivatePilotPreferenceSurvivesRestart()
    {
        using TestWorld db = new(liveWorld: true);
        using (var scope = db.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var store = services.GetRequiredService<IPilotAutoFire>();
            var settings = services.GetRequiredService<IPilotCharacterSettings>();
            Assert.False(store.Enabled(Fixture.PilotId));
            using var context = Client(db, services);
            Command(services, context, "status");
            Assert.Contains(
                context.Notifications.OfType<DeveloperQuickGuide>(),
                guide => guide.Message.Contains("已关闭", StringComparison.Ordinal)
            );
            var handler = services.GetRequiredService<DeveloperCommandHandler>();
            Assert.IsType<PilotCallResult.Failure>(handler.Call(context, "slash", "SlashCmd", ["/autofire on 90000002"]));
            Assert.False(store.Enabled(Fixture.PilotId));
            Command(services, context, "on");
            Assert.True(store.Enabled(Fixture.PilotId));
            Assert.False(store.Enabled(90000002));
            Assert.DoesNotContain(settings.Read(Fixture.PilotId), s => s.Key == "eden.autoFire");
            Assert.Throws<InvalidDataException>(() => settings.Delete(Fixture.PilotId, "eden.autoFire"));
            Assert.Throws<InvalidDataException>(() =>
                settings.Save(Fixture.PilotId, new("eden.autoFire", new CharacterSettingValue.Text("0")))
            );
        }
        db.Services.Dispose();
        using var reopened = ServerServices.Build(new(db.Path), liveWorld: true);
        using var next = reopened.CreateScope();
        var session = next.ServiceProvider.GetRequiredService<AutoFireSession>();
        Assert.True(session.Enabled(Fixture.PilotId));
        Assert.Null(session.Target);
        session.Set(Fixture.PilotId, false);
        Assert.False(next.ServiceProvider.GetRequiredService<IPilotAutoFire>().Enabled(Fixture.PilotId));
    }

    [Fact]
    public void AutoFireStartsOneBankAndTurningItOffLeavesLaunchedMissilesInSpace()
    {
        using var f = MissileCombatTests.Prepare(499, 212);
        using LiveWorld live = new(new(f.Db.Path), f.Clock, _ => { });
        long first = MissileCombatTests.Load(f, 499, 212);
        long second = MissileCombatTests.Load(f, 499, 212);
        f.Db.Services.GetRequiredService<IPilotWeaponBanks>().Change(f.PilotId, f.ShipId, WeaponBankOperation.Link, first, second);
        var npc = MissileCombatTests.Space(f, 10000);
        using var scope = f.Db.Services.CreateScope();
        var services = scope.ServiceProvider;
        using var context = Client(f.Db, services);
        var targeting = services.GetRequiredService<TargetingHandler>();
        var auto = services.GetRequiredService<AutoFireHandler>();
        var controller = services.GetRequiredService<MissileHandler>();
        var ammo = services.GetRequiredService<IPilotAmmunition>();
        Assert.Equal(first, Assert.Single(services.GetRequiredService<IPilotAutoFire>().Weapons(f.PilotId, f.ShipId)).ModuleId);
        targeting.Call(context, "dogmaIM", "AddTarget", [npc.Id]);
        f.Clock.Milliseconds += 10000;
        targeting.Advance(context);
        Assert.True(targeting.IsLocked(npc.Id));
        auto.Advance(context);
        Assert.Empty(MissileCombatTests.Missiles(f).List(npc.SystemId));
        Command(services, context, "on");
        auto.Advance(context);
        Assert.NotNull(controller.ActiveEffect(context.Pilot, second));
        Assert.Equal(2, MissileCombatTests.Missiles(f).List(npc.SystemId).Count);
        Assert.All(ammo.Read(f.PilotId, f.ShipId), m => Assert.Equal(2, m.Quantity));
        Command(services, context, "off");
        Assert.Null(controller.ActiveEffect(context.Pilot, first));
        Assert.Null(controller.ActiveEffect(context.Pilot, second));
        Assert.Equal(2, MissileCombatTests.Missiles(f).List(npc.SystemId).Count);
        f.Clock.Milliseconds += 15000;
        controller.Advance(context);
        auto.Advance(context);
        Assert.Empty(MissileCombatTests.Missiles(f).List(npc.SystemId));
        Assert.All(ammo.Read(f.PilotId, f.ShipId), m => Assert.Equal(2, m.Quantity));
    }

    [Fact]
    public void AutomaticMissilesCannotSilentlyPickAnUnlockedTarget()
    {
        using var f = MissileCombatTests.Prepare(499, 269);
        using LiveWorld live = new(new(f.Db.Path), f.Clock, _ => { });
        MissileCombatTests.Load(f, 499, 269);
        Assert.Empty(f.Db.Services.GetRequiredService<IPilotAutoFire>().Weapons(f.PilotId, f.ShipId));
    }
}
