using System.IO;
using System.Net;
using Eden.Gameplay.Docking;
using Eden.Protocol.Gateway.ShipSkinLicenses.Api;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Eden.Protocol.Gateway;

internal static class ShipSkinLicenseRequests
{
    private const string Api = "eve_public.cosmetic.ship.skin.thirdparty.license.api.";

    internal static GatewayReply? Read(
        string type,
        ByteString payload,
        AuthoritativeContext? context,
        long? authenticatedAccount,
        IPilotShipSkinLicenses? licenses
    )
    {
        if (type != Api + "GetOwnedRequest" && type != Api + "GetRequest" && type != Api + "ActivateRequest")
        {
            return null;
        }
        if (licenses is null)
        {
            return null;
        }
        if (authenticatedAccount is not long accountId || context?.Identity?.Character is not { } character)
        {
            return new(HttpStatusCode.Unauthorized);
        }
        long pilotId = character.Sequential;

        try
        {
            if (type == Api + "GetRequest")
            {
                var request = GetRequest.Parser.ParseFrom(payload);
                int skinId = request.License?.Skin?.SkinId ?? 0;
                if (skinId > 0)
                {
                    var license = licenses.Read(pilotId, skinId);
                    if (license is { } lic)
                    {
                        return new(
                            HttpStatusCode.OK,
                            new GetResponse
                            {
                                License = new SkinLicense
                                {
                                    SkinId = lic.SkinId,
                                    Expires = lic.Expires is long fileTime
                                        ? Timestamp.FromDateTime(DateTime.FromFileTimeUtc(fileTime))
                                        : new Timestamp(),
                                    IsSingleUse = lic.IsSingleUse,
                                },
                            }
                        );
                    }
                }
                // Empty 200 response — the client must not receive a 501 for this known request.
                return new(HttpStatusCode.OK, new GetResponse());
            }

            if (type == Api + "ActivateRequest")
            {
                var request = ActivateRequest.Parser.ParseFrom(payload);
                var itemIds = request.ItemIds.Select(id => checked((long)id)).ToArray();
                var activations = licenses.Activate(pilotId, itemIds);
                var activateResponse = new ActivateResponse();
                activateResponse.Licenses.AddRange(
                    activations.Select(activation => new SkinLicense
                    {
                        SkinId = activation.License.SkinId,
                        Expires = activation.License.Expires is long fileTime
                            ? Timestamp.FromDateTime(DateTime.FromFileTimeUtc(fileTime))
                            : new Timestamp(),
                        IsSingleUse = activation.License.IsSingleUse,
                    })
                );
                return new(HttpStatusCode.OK, activateResponse);
            }

            GetOwnedRequest.Parser.ParseFrom(payload);
            var owned = licenses.List(pilotId);
            var response = new GetOwnedResponse();
            response.Licenses.AddRange(
                owned.Select(license => new SkinLicense
                {
                    SkinId = license.SkinId,
                    Expires = license.Expires is long fileTime
                        ? Timestamp.FromDateTime(DateTime.FromFileTimeUtc(fileTime))
                        : new Timestamp(),
                    IsSingleUse = license.IsSingleUse,
                })
            );
            return new(HttpStatusCode.OK, response);
        }
        catch (InvalidProtocolBufferException)
        {
            return new(HttpStatusCode.BadRequest);
        }
        catch (InvalidDataException error)
        {
            return new(HttpStatusCode.BadRequest, StatusMessage: error.Message);
        }
    }
}
