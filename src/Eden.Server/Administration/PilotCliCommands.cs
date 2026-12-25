using System.Globalization;
using System.Text.Json;
using Eden.Data.World.Characters;
using Eden.World.Capsuleers;
using Eden.World.Storage;

namespace Eden.Server.Administration;

internal static class PilotCliCommands
{
    private const string ListPilotsFlag = "--list-pilots";
    private const string RenamePilotFlag = "--rename-pilot";

    private sealed record PilotSummary(long Id, long AccountId, string Name);

    internal static bool TryRun(string[] args, string worldPath)
    {
        if (args.Contains(ListPilotsFlag))
        {
            Console.WriteLine(ListPilotsJson(worldPath));
            return true;
        }

        int renameIndex = Array.IndexOf(args, RenamePilotFlag);
        if (renameIndex < 0)
        {
            return false;
        }
        if (renameIndex + 2 >= args.Length)
        {
            throw new InvalidDataException($"{RenamePilotFlag} requires <pilotId> <newName>.");
        }
        if (!long.TryParse(args[renameIndex + 1], NumberStyles.None, CultureInfo.InvariantCulture, out long pilotId) || pilotId <= 0)
        {
            throw new InvalidDataException("Invalid pilot ID.");
        }
        string newName = args[renameIndex + 2].Trim();
        ValidatePilotName(newName);
        if (!File.Exists(worldPath))
        {
            throw new InvalidDataException($"World database not found: {worldPath}");
        }

        using WorldDbContext world = new(worldPath);
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException($"Pilot {pilotId} not found.");
        if (!IsLivePlayerPilot(world, pilot))
        {
            throw new InvalidDataException($"Pilot {pilotId} is not an active player character.");
        }

        bool duplicate = world.Pilots.Any(p => p.Id != pilotId && p.Name.ToLower() == newName.ToLower());
        if (duplicate)
        {
            throw new InvalidDataException($"Character name '{newName}' is already in use.");
        }

        pilot.Name = newName;
        world.SaveChanges();
        Console.WriteLine($"Renamed pilot {pilotId} to '{newName}'.");
        return true;
    }

    private static string ListPilotsJson(string worldPath)
    {
        if (!File.Exists(worldPath))
        {
            return "[]";
        }
        using WorldDbContext world = new(worldPath);
        var deletedIds = world
            .Set<SavedCharacterDeletion>()
            .Where(d => d.DeletedAt != null)
            .Select(d => d.PilotId)
            .ToHashSet();
        var haulerIds = world
            .Set<Eden.Data.World.Capsuleers.SavedCapsuleerHauler>()
            .Select(h => h.PilotId)
            .ToHashSet();
        var pilots = world
            .Pilots.Where(p => p.AccountId > 0 && p.AccountId != CapsuleerCommunityStore.MinerAccountId)
            .OrderBy(p => p.Id)
            .AsEnumerable()
            .Where(p => !deletedIds.Contains(p.Id) && !haulerIds.Contains(p.Id))
            .Select(p => new PilotSummary(p.Id, p.AccountId, p.Name))
            .ToArray();
        return JsonSerializer.Serialize(pilots, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    private static bool IsLivePlayerPilot(WorldDbContext world, Pilot pilot) =>
        pilot.AccountId > 0
        && pilot.AccountId != CapsuleerCommunityStore.MinerAccountId
        && !world.Set<Eden.Data.World.Capsuleers.SavedCapsuleerHauler>().Any(h => h.PilotId == pilot.Id)
        && world.Set<SavedCharacterDeletion>().Find(pilot.Id)?.DeletedAt is null;

    private static void ValidatePilotName(string name)
    {
        if (name.Length is < 2 or > 37)
        {
            throw new InvalidDataException("Character name must be between 2 and 37 characters.");
        }
        if (name.Any(char.IsControl) || name.Contains("  ", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Character name cannot contain control characters or consecutive spaces.");
        }
    }
}
