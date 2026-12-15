using System.Text;
using System.Globalization;
using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Save;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace CyberCAT.Cli.Commands;

public static class InfoCommand
{
    public static int Run(Options options, List<string> args)
    {
        CommandRunner.RequireNoExtraArgs(args, "Usage: cp7save info [-s save]");
        var session = CommandRunner.Load(options);
        var save = session.Save;

        var playerData = save.GetPlayerDevelopmentData();
        var level = playerData.Proficiencies.FirstOrDefault(x => x.Type == gamedataProficiencyType.Level);
        var money = Cli.GetMoney(save);

        var containers = new List<object>();
        var containerLines = new List<string>();
        foreach (var container in save.GetInventoriesContainer()?.SubInventories ?? new List<SubInventory>())
        {
            containers.Add(new { id = container.InventoryId, name = Cli.ContainerName(container.InventoryId), items = container.Items.Count });
            containerLines.Add($"  {Cli.ContainerName(container.InventoryId),-12}{container.Items.Count} items");
        }

        var attributes = playerData.Attributes
            .Select(x => ((gamedataStatType)x.AttributeName).ToString() + " " + (int)x.Value)
            .ToList();
        var skills = playerData.Proficiencies
            .Where(x => x.Type != gamedataProficiencyType.Level)
            .Select(x => x.Type + " " + (int)x.CurrentLevel)
            .ToList();
        var devPoints = playerData.DevPoints
            .ToDictionary(x => x.Type.ToString(), x => new { unspent = (int)x.Unspent, spent = (int)x.Spent });

        var factsCount = save.GetKnownFacts().Count;
        var cyberware = new CyberwareHelper(save).GetExtraCapacity();
        var fileInfo = new FileInfo(session.SavePath);

        if (options.Json)
        {
            Cli.PrintJson(new
            {
                file = new { path = session.SavePath, sizeBytes = fileInfo.Length },
                version = session.GameVersion == null ? null : new
                {
                    raw = session.GameVersion.Value,
                    formatted = Cli.FormatGameVersion(session.GameVersion.Value),
                    supported = session.IsVersionSupported,
                    maxSupported = Cli.FormatGameVersion(SaveSession.MaxSupportedGameVersion)
                },
                metadata = new
                {
                    playTime = Cli.MetaNumber(session.Metadata, "playTime"),
                    lifePath = Cli.MetaString(session.Metadata, "lifePath"),
                    bodyGender = Cli.MetaString(session.Metadata, "bodyGender"),
                    locationName = Cli.MetaString(session.Metadata, "locationName"),
                    trackedQuest = Cli.MetaString(session.Metadata, "trackedQuest"),
                    mainQuest = Cli.MetaString(session.Metadata, "mainQuest"),
                    activeQuests = Cli.MetaString(session.Metadata, "activeQuests"),
                    level = Cli.MetaNumber(session.Metadata, "level")
                },
                player = new
                {
                    characterLevel = level == null ? (int?)null : (int)level.CurrentLevel,
                    experience = level == null ? (int?)null : (int)level.CurrentExp,
                    experienceToLevel = level == null ? (int?)null : (int)level.ExpToLevel,
                    lifePath = playerData.LifePath.ToString(),
                    attributes,
                    skills,
                    developmentPoints = devPoints,
                    cyberwareExtraCapacity = cyberware
                },
                money,
                inventories = containers,
                knownFacts = factsCount,
                nodes = save.SaveFile.Nodes.Count,
                saveHash = session.SaveHash()
            });
            return 0;
        }

        Cli.Line($"File      {session.SavePath} ({fileInfo.Length:N0} bytes)");
        if (session.GameVersion != null)
        {
            Cli.KV("Version", $"{Cli.FormatGameVersion(session.GameVersion.Value)} (0x{session.GameVersion:X})" +
                              (session.IsVersionSupported ? "" : $" — newer than supported ({Cli.FormatGameVersion(SaveSession.MaxSupportedGameVersion)})"));
        }
        Cli.KV("Save hash", session.SaveHash());
        Cli.Line();

        Cli.Line("Metadata (metadata.9.json):");
        Cli.KV("Play time", FormatPlayTime(Cli.MetaNumber(session.Metadata, "playTime")));
        Cli.KV("Life path", Cli.MetaString(session.Metadata, "lifePath") ?? "?");
        Cli.KV("Body gender", Cli.MetaString(session.Metadata, "bodyGender") ?? "?");
        Cli.KV("Location", Cli.MetaString(session.Metadata, "locationName") ?? "?");
        Cli.KV("Tracked quest", Cli.MetaString(session.Metadata, "trackedQuest") ?? "?");
        Cli.KV("Active quests", Cli.MetaString(session.Metadata, "activeQuests") ?? "?");
        Cli.Line();

        Cli.Line("Player:");
        Cli.KV("Level", level == null ? "?" : $"{(int)level.CurrentLevel} (xp {(int)level.CurrentExp}/{(int)level.ExpToLevel})");
        Cli.KV("Life path", playerData.LifePath.ToString());
        Cli.KV("Attributes", attributes.Count == 0 ? "?" : string.Join(", ", attributes));
        Cli.KV("Skills", skills.Count == 0 ? "?" : string.Join(", ", skills));
        foreach (var (name, points) in devPoints)
        {
            Cli.KV($"{name} points", $"{points.unspent} unspent, {points.spent} spent");
        }
        Cli.KV("Cyberware capacity", $"+{cyberware} extra");
        Cli.Line();

        Cli.KV("Money", money < 0 ? "no money item found" : money.ToString("N0", CultureInfo.InvariantCulture));
        Cli.Line();

        Cli.Line($"Inventory ({containers.Count} containers):");
        foreach (var line in containerLines)
        {
            Cli.Line(line);
        }
        Cli.KV("Known facts", factsCount);
        Cli.KV("Nodes", save.SaveFile.Nodes.Count);
        return 0;
    }

    private static string FormatPlayTime(double? seconds)
    {
        if (seconds == null)
        {
            return "?";
        }
        var time = TimeSpan.FromSeconds(seconds.Value);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m" : $"{time.Minutes}m {time.Seconds}s";
    }
}

public static class VerifyCommand
{
    public static int Run(Options options, List<string> args)
    {
        CommandRunner.RequireNoExtraArgs(args, "Usage: cp7save verify [-s save]");
        var path = options.ResolveSavePath();

        SaveSession.Verify(path);

        // Round-trip: load, serialize, load again, serialize; the bytes must be identical
        var first = SaveSession.Load(path);
        var original = first.Serialize();
        var second = SaveSession.Load(path);
        var roundTrip = second.Serialize();
        var stable = original.AsSpan().SequenceEqual(roundTrip);

        if (options.Json)
        {
            Cli.PrintJson(new { path, valid = true, roundTripStable = stable, sizeBytes = original.Length });
        }
        else
        {
            Cli.Line($"  valid: yes (read back cleanly)");
            Cli.Line($"  round-trip: {(stable ? "stable (serialize -> load -> serialize gives the same bytes)" : "UNSTABLE - serialization is not deterministic!")}");
            Cli.Line($"  size: {original.Length:N0} bytes");
        }
        return 0;
    }
}

public static class DumpCommand
{
    public static int Run(Options options, List<string> args)
    {
        CommandRunner.RequireNoExtraArgs(args, "Usage: cp7save dump [-s save]");
        var session = CommandRunner.Load(options);

        var builder = new StringBuilder();
        builder.AppendLine($"Game version: {session.GameVersion?.ToString() ?? "?"}");
        builder.AppendLine($"Nodes: {session.Save.SaveFile.Nodes.Count}");
        DumpNodes(session.Save.SaveFile.Nodes, 0, builder);

        if (options.Json)
        {
            Cli.PrintJson(new { version = session.GameVersion, tree = builder.ToString() });
        }
        else
        {
            Console.Write(builder.ToString());
        }
        return 0;
    }

    private static void DumpNodes(IReadOnlyList<NodeEntry> nodes, int depth, StringBuilder builder)
    {
        if (depth > 12)
        {
            return;
        }
        foreach (var node in nodes)
        {
            builder.Append(new string(' ', depth * 2))
                   .Append(node.Name)
                   .Append("  (")
                   .Append(node.Value?.GetType().Name ?? "null")
                   .Append(')')
                   .AppendLine();
            if (node.Children?.Count > 0)
            {
                DumpNodes(node.Children, depth + 1, builder);
            }
        }
    }
}
