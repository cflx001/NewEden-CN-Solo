using Eden.Data.World.Corporations;
using Eden.Gameplay.Corporations;
using Eden.Protocol.Gateway;
using Eden.Protocol.Gateway.CorporationPalette;
using Eden.Protocol.Gateway.Goals;
using Eden.Protocol.Gateway.StructurePaintwork.License.Api;
using Eden.Protocol.Tests.Alliances;
using Eden.Protocol.Tests.Fixtures;
using Eden.Server;
using Eden.World.Corporations;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.DependencyInjection;
using Corp = Eden.Protocol.Gateway.CorporationGoals;
using FreelanceStructure = Eden.Protocol.Gateway.Freelance.Structure;
using LicenseApi = Eden.Protocol.Gateway.StructurePaintwork.License.Api;
using LicenseApiAdmin = Eden.Protocol.Gateway.StructurePaintwork.License.Api.Admin;

namespace Eden.Protocol.Tests.Gateway;

public sealed class CorporationGatewayRouteTests
{
    private const long Ceo = 90000001;
    private const long Other = 90000002;

    [Fact]
    public void StructurePaintworkLicenseRoutesReturnOk()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(IMessage message) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
                    Payload = Any.Pack(message),
                },
                1000001
            );

        // GetAllOwnedByCorporation
        var list = Request(new LicenseApi.GetAllOwnedByCorporationRequest());
        Assert.Equal(200u, list.StatusCode);

        // GetCatalogue
        var catalogue = Request(new LicenseApi.GetCatalogueRequest());
        Assert.Equal(200u, catalogue.StatusCode);

        // Get
        var get = Request(new LicenseApi.GetRequest { Id = new() { Uuid = ByteString.CopyFrom(new byte[16]) } });
        Assert.Equal(200u, get.StatusCode);

        // Issue
        var issue = Request(
            new LicenseApi.IssueRequest
            {
                Paintwork = new(),
                Duration = new() { Seconds = 3600 },
                Structures = { new FreelanceStructure.Identifier { Sequential = checked((ulong)1000001) } },
            }
        );
        Assert.Equal(200u, issue.StatusCode);

        // Revoke
        var revoke = Request(new LicenseApi.RevokeRequest { License = new() { Uuid = ByteString.CopyFrom(new byte[16]) } });
        Assert.Equal(200u, revoke.StatusCode);
    }

    [Fact]
    public void StructurePaintworkLicenseAdminRoutesReturnOk()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(IMessage message) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
                    Payload = Any.Pack(message),
                },
                1000001
            );

        var adminIssue = Request(
            new LicenseApiAdmin.IssueRequest
            {
                Paintwork = new(),
                Duration = new() { Seconds = 3600 },
                Structures = { new FreelanceStructure.Identifier { Sequential = checked((ulong)1000001) } },
                UseCatalogue = true,
            }
        );
        Assert.Equal(200u, adminIssue.StatusCode);

        var adminRevoke = Request(new LicenseApiAdmin.RevokeRequest { License = new() { Uuid = ByteString.CopyFrom(new byte[16]) } });
        Assert.Equal(200u, adminRevoke.StatusCode);
    }

    [Fact]
    public void MalformedStructurePaintworkLicensePayloadReturnsBadRequest()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(ByteString payload) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
                    Payload = new Any
                    {
                        TypeUrl = "type.googleapis.com/eve_public.cosmetic.structure.paintwork.license.api.IssueRequest",
                        Value = payload,
                    },
                },
                1000001
            );

        // A truncated payload should fail protobuf parsing and return 400
        var bad = Request(ByteString.CopyFrom(new byte[] { 0x0A, 0xFF, 0xFF }));
        Assert.Equal(400u, bad.StatusCode);
    }

    [Fact]
    public void PaletteCanEditReturnsOk()
    {
        using TestWorld world = new(liveWorld: true);
        _ = AllianceCreationTests.Corporation(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(IMessage message) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
                    Payload = Any.Pack(message),
                },
                1000001
            );

        var canEdit = Request(new CanEditRequest());
        Assert.Equal(200u, canEdit.StatusCode);
        var response = canEdit.Payload.Unpack<CanEditResponse>();
        Assert.True(response.CanEdit);
    }

    [Fact]
    public void PaletteCanEditReturnsUnauthorizedWhenNotAuthenticated()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(IMessage message) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = 0 } } },
                    Payload = Any.Pack(message),
                },
                null
            );

        var canEdit = Request(new CanEditRequest());
        Assert.Equal(401u, canEdit.StatusCode);
    }

    [Fact]
    public void CorporationGoalMissingRoutesReturnOk()
    {
        using TestWorld world = new(liveWorld: true);
        _ = AllianceCreationTests.Corporation(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        Response Request(IMessage message) =>
            gateway.Handle(
                new Request
                {
                    AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = checked((uint)Ceo) } } },
                    Payload = Any.Pack(message),
                },
                1000001
            );

        var summaries = Request(new Corp.GetMyContributorSummariesRequest());
        Assert.Equal(200u, summaries.StatusCode);

        var redeemAll = Request(new Corp.RedeemAllMyRewardsRequest());
        Assert.Equal(200u, redeemAll.StatusCode);

        var redeem = Request(
            new Corp.RedeemMyRewardsRequest { GoalId = new() { Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()) } }
        );
        Assert.Equal(200u, redeem.StatusCode);
    }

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
}
