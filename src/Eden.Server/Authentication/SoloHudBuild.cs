using System.Security.Cryptography;

namespace Eden.Server.Authentication;

// Shared by the local one-click launcher and its development login helper.
internal static class SoloHudBuild
{
    internal const string CodeHash = "C44F8C7C05A9FDB93C705ED4A549A659A2D1DC8332C46A32D7EA35981170C785";
    internal const string Marker = ".eden-solo-hud";

    internal static string? ExpectedCode(string root)
    {
        if (!File.Exists(Path.Combine(root, Marker)))
        {
            return null;
        }
        if (!File.Exists(Path.Combine(root, ".eden-build-3662168")))
        {
            throw new InvalidDataException("Select the isolated Build 3662168 client.");
        }
        return CodeHash;
    }

    internal static string? Verify(string root)
    {
        string? code = ExpectedCode(root);
        if (code is not null)
        {
            using var stream = File.OpenRead(Path.Combine(root, "tq", "code.ccp"));
            if (Convert.ToHexString(SHA256.HashData(stream)) != code)
            {
                throw new InvalidDataException("The installed Eden HUD archive does not match this release.");
            }
        }
        return code;
    }
}
