using Eden.Protocol.Gateway;
using Eden.Protocol.Gateway.ShipSkinLicenses.Api;
using Eden.Protocol.Tests.Fixtures;
using Eden.Server;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.DependencyInjection;
using AllianceApi = Eden.Protocol.Gateway.ShipLogoEntitlements.Alliance;
using CorpApi = Eden.Protocol.Gateway.ShipLogoEntitlements.Corporation;

namespace Eden.Protocol.Tests.Gateway;

public sealed class ShipSkinAndLogoGatewayTests
{
    private const long Ceo = 90000001;
    private const long Account = 1000001;

    private static Response Call(GatewayRequests gateway, long? account, uint pilotId, IMessage payload)
    {
        var request = new Request
        {
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = pilotId } } },
            Payload = Any.Pack(payload),
        };
        return Response.Parser.ParseFrom(gateway.Handle(Request.Parser.ParseFrom(request.ToByteArray()), account).ToByteArray());
    }

    [Fact]
    public void ShipSkinLicenseActivateReturnsBadRequestWhenNoShip()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        // The test pilot has no active ship, so Activate rejects with 400.
        // The important assertion is that the route is wired (400, not 501).
        var response = Call(gateway, Account, checked((uint)Ceo), new ActivateRequest { ItemIds = { 1, 2, 3 } });
        Assert.Equal(400u, response.StatusCode);
    }

    [Fact]
    public void ShipSkinLicenseActivateReturnsUnauthenticatedWhenNoAccount()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(gateway, null, checked((uint)Ceo), new ActivateRequest { ItemIds = { 1 } });
        Assert.Equal(401u, response.StatusCode);
    }

    [Fact]
    public void ShipSkinLicenseActivateReturnsBadRequestForInvalidPayload()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
            Payload = new Any
            {
                TypeUrl = "type.googleapis.com/eve_public.cosmetic.ship.skin.thirdparty.license.api.ActivateRequest",
                Value = ByteString.CopyFrom(new byte[] { 0x0A, 0xFF, 0xFF }),
            },
        };
        Assert.Equal(400u, gateway.Handle(Request.Parser.ParseFrom(request.ToByteArray()), Account).StatusCode);
    }

    [Fact]
    public void ShipLogoCorpLogoGrantReturnsOk()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(
            gateway,
            Account,
            checked((uint)Ceo),
            new CorpApi.GrantRequest
            {
                Entitlement = new CorpApi.Identifier
                {
                    Character = new() { Sequential = Ceo },
                    ShipType = new() { Sequential = 1000 },
                },
            }
        );
        Assert.Equal(200u, response.StatusCode);
        Assert.EndsWith("GrantResponse", response.Payload.TypeUrl);
    }

    [Fact]
    public void ShipLogoCorpLogoRevokeReturnsOk()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(
            gateway,
            Account,
            checked((uint)Ceo),
            new CorpApi.RevokeRequest
            {
                Entitlement = new CorpApi.Identifier
                {
                    Character = new() { Sequential = Ceo },
                    ShipType = new() { Sequential = 1000 },
                },
            }
        );
        Assert.Equal(200u, response.StatusCode);
        Assert.EndsWith("RevokeResponse", response.Payload.TypeUrl);
    }

    [Fact]
    public void ShipLogoAllianceLogoGrantReturnsOk()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(
            gateway,
            Account,
            checked((uint)Ceo),
            new AllianceApi.GrantRequest
            {
                Entitlement = new AllianceApi.Identifier
                {
                    Character = new() { Sequential = Ceo },
                    ShipType = new() { Sequential = 2000 },
                },
            }
        );
        Assert.Equal(200u, response.StatusCode);
        Assert.EndsWith("GrantResponse", response.Payload.TypeUrl);
    }

    [Fact]
    public void ShipLogoAllianceLogoRevokeReturnsOk()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(
            gateway,
            Account,
            checked((uint)Ceo),
            new AllianceApi.RevokeRequest
            {
                Entitlement = new AllianceApi.Identifier
                {
                    Character = new() { Sequential = Ceo },
                    ShipType = new() { Sequential = 2000 },
                },
            }
        );
        Assert.Equal(200u, response.StatusCode);
        Assert.EndsWith("RevokeResponse", response.Payload.TypeUrl);
    }

    [Fact]
    public void ShipLogoGrantReturnsUnauthenticatedWhenNoAccount()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = Call(
            gateway,
            null,
            checked((uint)Ceo),
            new CorpApi.GrantRequest
            {
                Entitlement = new CorpApi.Identifier
                {
                    Character = new() { Sequential = Ceo },
                    ShipType = new() { Sequential = 1000 },
                },
            }
        );
        Assert.Equal(401u, response.StatusCode);
    }

    [Fact]
    public void ShipLogoGrantReturnsBadRequestForInvalidPayload()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
            Payload = new Any
            {
                TypeUrl = "type.googleapis.com/eve_public.entitlement.character.ship.corplogo.GrantRequest",
                Value = ByteString.CopyFrom(new byte[] { 0x0A, 0xFF, 0xFF }),
            },
        };
        Assert.Equal(400u, gateway.Handle(Request.Parser.ParseFrom(request.ToByteArray()), Account).StatusCode);
    }
}
