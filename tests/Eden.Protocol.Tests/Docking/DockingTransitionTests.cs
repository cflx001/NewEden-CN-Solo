using Eden.Protocol.Flight;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Skills;
using Eden.Protocol.Tests.PilotSessions;
using Microsoft.Extensions.DependencyInjection;

namespace Eden.Protocol.Tests.Docking;

public sealed class DockingTransitionTests
{
    [Fact]
    public async Task StationDockFinishesAfterTheSessionChangesAndOnlyOnSuccess()
    {
        const long account = 1000001;
        const long client = 42;
        TestClock clock = new();
        using TestWorld world = new(clock: clock);
        var home = world.Store.FindPilot(account)!;
        world.Store.SetPosition(home.ShipId, home.Home.Position, home.SystemId);
        var pilot = world.Store.FindPilot(account)!;
        using var scope = world.Services.CreateScope();
        var services = scope.ServiceProvider;
        var flights = services.GetRequiredService<FlightSessionFactory>();
        using PilotCallContext context = new(account, pilot.Account, [pilot], flights.Create, client, SignedSettings.Empty);
        context.Select(pilot);
        context.Flight.Snapshot();
        context.Flight.Updates.Clear();
        var binding = context.Reference("beyonce", PilotBindingLifetime.Location);
        List<BlueInstance> packets = [];
        PilotSessionOutput output = new(
            context,
            account,
            client,
            value =>
            {
                packets.Add(Assert.IsType<BlueInstance>(BlueMarshal.Decode(BlueMarshal.Encode(value))));
                return Task.CompletedTask;
            },
            _ => { }
        );
        PilotSessionCalls calls = new(
            context,
            output,
            services.GetRequiredService<PilotCallRouter>(),
            services.GetRequiredService<PilotUpdateCoordinator>(),
            services.GetRequiredService<SkillHandler>(),
            clock,
            _ => { },
            account,
            client
        );

        await calls.ProcessAsync(PilotServicesTests.Request(null, "CmdDock", [(long)home.StationId, pilot.ShipId + 1], binding.Id));
        Assert.Single(packets, p => p.Name.EndsWith(".ErrorResponse", StringComparison.Ordinal));
        Assert.NotNull(context.Pilot.Position);
        Assert.Empty(DockingPackets());

        packets.Clear();
        await calls.ProcessAsync(PilotServicesTests.Request(null, "CmdDock", [(long)home.StationId, pilot.ShipId], binding.Id));
        Assert.Null(context.Pilot.Position);
        Assert.Single(packets, p => p.Name.EndsWith(".CallRsp", StringComparison.Ordinal));
        Assert.Collection(
            DockingPackets(),
            p => AssertDockingEvent(p, "OnDockingAccepted"),
            p =>
            {
                Assert.EndsWith(".SessionChangeNotification", p.Name, StringComparison.Ordinal);
                var body = BlueRead.Tuple(BlueRead.Tuple(p.State, 14)[4], 3);
                var changes = BlueRead.Fields(BlueRead.Tuple(body[1], 2)[1]);
                Assert.Equal(new object?[] { null, (long)home.StationId }, BlueRead.Tuple(changes["stationid"], 2));
            },
            p => AssertDockingEvent(p, "OnDockingFinished")
        );

        packets.Clear();
        await output.FlushFlightUpdatesAsync();
        await output.FlushNotificationsAsync();
        Assert.Empty(DockingPackets());

        IEnumerable<BlueInstance> DockingPackets() =>
            packets.Where(p =>
                p.Name.EndsWith(".SessionChangeNotification", StringComparison.Ordinal)
                || EventName(p) is "OnDockingAccepted" or "OnDockingFinished"
            );

        void AssertDockingEvent(BlueInstance packet, string name)
        {
            Assert.Equal(name, EventName(packet));
            var payload = BlueRead.Tuple(BlueRead.Tuple(BlueRead.Tuple(packet.State, 14)[4], 1)[0], 2);
            var notification = BlueRead.Tuple(BlueMarshal.Decode(BlueRead.Bytes(payload[1])), 2);
            var args = BlueRead.Tuple(BlueRead.Tuple(notification[1], 2)[1], 1);
            Assert.Equal((long)home.StationId, args[0]);
        }
    }

    private static string? EventName(BlueInstance packet) =>
        packet.Name.EndsWith(".Notification", StringComparison.Ordinal) && BlueRead.Tuple(packet.State, 14)[2] is BlueInstance address
            ? BlueRead.Text(BlueRead.Tuple(address.State, 4)[1])
            : null;
}
