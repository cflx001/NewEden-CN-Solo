using System.Net;
using Eden.Protocol.Gateway.StructurePaintwork.License.Api;
using Google.Protobuf;
using LicenseApiAdmin = Eden.Protocol.Gateway.StructurePaintwork.License.Api.Admin;

namespace Eden.Protocol.Gateway;

internal static class StructurePaintworkLicenseRequests
{
    private const string Api = "eve_public.cosmetic.structure.paintwork.license.api.";
    private const string AdminApi = "eve_public.cosmetic.structure.paintwork.license.api.admin.";

    internal static GatewayReply? Read(string type, ByteString payload)
    {
        try
        {
            return type switch
            {
                Api + "GetAllOwnedByCorporationRequest" => ReadAllOwnedByCorporation(),
                Api + "GetCatalogueRequest" => ReadCatalogue(),
                Api + "GetRequest" => Read(GetRequest.Parser.ParseFrom(payload)),
                Api + "IssueRequest" => Issue(IssueRequest.Parser.ParseFrom(payload)),
                Api + "RevokeRequest" => Revoke(RevokeRequest.Parser.ParseFrom(payload)),
                AdminApi + "IssueRequest" => AdminIssue(LicenseApiAdmin.IssueRequest.Parser.ParseFrom(payload)),
                AdminApi + "RevokeRequest" => AdminRevoke(LicenseApiAdmin.RevokeRequest.Parser.ParseFrom(payload)),
                _ => null,
            };
        }
        catch (InvalidProtocolBufferException)
        {
            return new(HttpStatusCode.BadRequest);
        }
    }

    private static GatewayReply ReadAllOwnedByCorporation() => new(HttpStatusCode.OK, new GetAllOwnedByCorporationResponse());

    private static GatewayReply ReadCatalogue() => new(HttpStatusCode.OK, new GetCatalogueResponse());

    private static GatewayReply Read(GetRequest request)
    {
        _ = request.Id;
        return new(HttpStatusCode.OK, new GetResponse());
    }

    private static GatewayReply Issue(IssueRequest request)
    {
        _ = request.Paintwork;
        _ = request.Duration;
        _ = request.Structures;
        return new(HttpStatusCode.OK, new IssueResponse());
    }

    private static GatewayReply Revoke(RevokeRequest request)
    {
        _ = request.License;
        return new(HttpStatusCode.OK, new RevokeResponse());
    }

    private static GatewayReply AdminIssue(LicenseApiAdmin.IssueRequest request)
    {
        _ = request.Paintwork;
        _ = request.Duration;
        _ = request.Structures;
        return new(HttpStatusCode.OK, new LicenseApiAdmin.IssueResponse());
    }

    private static GatewayReply AdminRevoke(LicenseApiAdmin.RevokeRequest request)
    {
        _ = request.License;
        return new(HttpStatusCode.OK, new LicenseApiAdmin.RevokeResponse());
    }
}
