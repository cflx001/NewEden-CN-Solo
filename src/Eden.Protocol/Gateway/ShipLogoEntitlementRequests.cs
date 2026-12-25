using System.IO;
using System.Net;
using Eden.Gameplay.Market;
using Eden.Protocol.Gateway.ShipLogoEntitlements;
using Eden.Protocol.Gateway.ShipLogoEntitlements.Alliance;
using Eden.Protocol.Gateway.ShipLogoEntitlements.Corporation;
using Google.Protobuf;
using AllianceApi = Eden.Protocol.Gateway.ShipLogoEntitlements.Alliance;
using CorpApi = Eden.Protocol.Gateway.ShipLogoEntitlements.Corporation;

namespace Eden.Protocol.Gateway;

internal static class ShipLogoEntitlementRequests
{
    private const string Api = "eve_public.entitlement.character.";
    private const string CorpAdminApi = Api + "ship.corplogo.";
    private const string AllianceAdminApi = Api + "ship.alliancelogo.";

    internal static GatewayReply? Read(
        string type,
        ByteString payload,
        AuthoritativeContext? context,
        long? authenticatedAccount,
        IShipEmblemLicenses? licenses
    )
    {
        if (
            type != Api + "GetAllRequest"
            && !type.StartsWith(CorpAdminApi, StringComparison.Ordinal)
            && !type.StartsWith(AllianceAdminApi, StringComparison.Ordinal)
        )
        {
            return null;
        }

        try
        {
            if (type == Api + "GetAllRequest")
            {
                _ = GetAllRequest.Parser.ParseFrom(payload);
                long pilot = context?.Identity?.Character?.Sequential ?? 0;
                if (
                    authenticatedAccount is not (> 0 and long account)
                    || pilot <= 0
                    || licenses?.ReadOwned(account, pilot) is not { } owned
                )
                {
                    return new(HttpStatusCode.Unauthorized);
                }
                var response = new GetAllResponse();
                response.Entitlements.Add(owned.Select(license => Entitlement(pilot, license)));
                return new(HttpStatusCode.OK, response);
            }

            ShipEmblemKind kind;
            bool grant;
            if (type.StartsWith(CorpAdminApi, StringComparison.Ordinal))
            {
                kind = ShipEmblemKind.Corporation;
            }
            else
            {
                kind = ShipEmblemKind.Alliance;
            }

            if (type.EndsWith("GrantRequest", StringComparison.Ordinal))
            {
                grant = true;
            }
            else if (type.EndsWith("RevokeRequest", StringComparison.Ordinal))
            {
                grant = false;
            }
            else
            {
                return null;
            }

            return GrantOrRevoke(payload, context, authenticatedAccount, licenses, kind, grant);
        }
        catch (InvalidProtocolBufferException)
        {
            return new(HttpStatusCode.BadRequest);
        }
        catch (InvalidDataException error)
        {
            return new(HttpStatusCode.BadRequest, StatusMessage: error.Message);
        }
        catch (UnauthorizedAccessException error)
        {
            return new(HttpStatusCode.Forbidden, StatusMessage: error.Message);
        }
    }

    private static GatewayReply GrantOrRevoke(
        ByteString payload,
        AuthoritativeContext? context,
        long? authenticatedAccount,
        IShipEmblemLicenses? licenses,
        ShipEmblemKind kind,
        bool grant
    )
    {
        if (authenticatedAccount is not (> 0 and long account) || licenses is null)
        {
            return new(HttpStatusCode.Unauthorized);
        }

        long pilot = context?.Identity?.Character?.Sequential ?? 0;
        if (pilot <= 0)
        {
            return new(HttpStatusCode.Unauthorized);
        }

        long targetCharacter;
        int hullTypeId;
        if (kind == ShipEmblemKind.Corporation)
        {
            var request = grant
                ? CorpApi.GrantRequest.Parser.ParseFrom(payload)
                : (IMessage)CorpApi.RevokeRequest.Parser.ParseFrom(payload);
            var identifier = grant ? ((CorpApi.GrantRequest)request).Entitlement : ((CorpApi.RevokeRequest)request).Entitlement;
            if (
                identifier is null
                || identifier.Character?.Sequential is not (> 0 and <= long.MaxValue)
                || identifier.ShipType?.Sequential is not (> 0 and <= uint.MaxValue)
            )
            {
                throw new InvalidDataException("Choose a valid character and ship type.");
            }
            targetCharacter = checked((long)identifier.Character.Sequential);
            hullTypeId = checked((int)identifier.ShipType.Sequential);
        }
        else
        {
            var request = grant
                ? AllianceApi.GrantRequest.Parser.ParseFrom(payload)
                : (IMessage)AllianceApi.RevokeRequest.Parser.ParseFrom(payload);
            var identifier = grant ? ((AllianceApi.GrantRequest)request).Entitlement : ((AllianceApi.RevokeRequest)request).Entitlement;
            if (
                identifier is null
                || identifier.Character?.Sequential is not (> 0 and <= long.MaxValue)
                || identifier.ShipType?.Sequential is not (> 0 and <= uint.MaxValue)
            )
            {
                throw new InvalidDataException("Choose a valid character and ship type.");
            }
            targetCharacter = checked((long)identifier.Character.Sequential);
            hullTypeId = checked((int)identifier.ShipType.Sequential);
        }

        if (grant)
        {
            licenses.Grant(account, targetCharacter, hullTypeId, kind);
            IMessage response =
                kind == ShipEmblemKind.Corporation ? (IMessage)new CorpApi.GrantResponse() : new AllianceApi.GrantResponse();
            return new(HttpStatusCode.OK, response);
        }

        licenses.Revoke(account, targetCharacter, hullTypeId, kind);
        IMessage revokeResponse =
            kind == ShipEmblemKind.Corporation ? (IMessage)new CorpApi.RevokeResponse() : new AllianceApi.RevokeResponse();
        return new(HttpStatusCode.OK, revokeResponse);
    }

    internal static IMessage Granted(long pilotId, ShipEmblemLicense license)
    {
        var entitlement = Entitlement(pilotId, license);
        return entitlement.CorporationLogo is { } corporation
            ? new CorpApi.GrantedNotice { Entitlement = corporation }
            : new AllianceApi.GrantedNotice { Entitlement = entitlement.AllianceLogo };
    }

    private static GetAllResponse.Types.Entitlement Entitlement(long pilotId, ShipEmblemLicense license)
    {
        var character = new PublicCharacter.Identifier { Sequential = checked((ulong)pilotId) };
        var ship = new ShipTypes.Identifier { Sequential = checked((uint)license.HullTypeId) };
        return license.Kind == ShipEmblemKind.Corporation
            ? new()
            {
                CorporationLogo = new() { Character = character, ShipType = ship },
            }
            : new()
            {
                AllianceLogo = new() { Character = character, ShipType = ship },
            };
    }
}
