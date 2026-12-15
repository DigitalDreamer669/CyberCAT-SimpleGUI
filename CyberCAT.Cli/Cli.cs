using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CP2077SaveEditor;
using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;
using WolvenKit.RED4.Types.Pools;

namespace CyberCAT.Cli;

/// <summary>An error with a message meant for the user; exits with code 1.</summary>
public class CliException : Exception
{
    public CliException(string message) : base(message)
    {
    }
}

/// <summary>Global options every command understands.</summary>
public class Options
{
    public string SavePath;
    public string OutputDirectory;
    public bool Json;
    public bool DryRun;
    public bool Force;

    public string ResolveSavePath()
    {
        var path = SavePath ?? Environment.GetEnvironmentVariable("CP7_SAVE");
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new CliException("No save specified. Use -s <path to sav.dat> or set the CP7_SAVE environment variable.");
        }
        return Path.GetFullPath(path);
    }
}

public static class Cli
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static void Line(string text = "") => Console.WriteLine(text);

    public static void KV(string key, object value) => Line($"  {key,-24}{value}");

    public static void PrintJson(object value) => Console.WriteLine(JsonSerializer.Serialize(value, s_jsonOptions));

    public static void Fail(string message) => throw new CliException(message);

    public static int ParseInt(string text, string what)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            Fail($"Invalid {what}: '{text}'");
        }
        return value;
    }

    public static uint ParseUInt(string text, string what)
    {
        if (!uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            Fail($"Invalid {what}: '{text}'");
        }
        return value;
    }

    /// <summary>
    /// Parses a TweakDBID from a decimal or 0x-hex number, or hashes a record name string the way
    /// the game does (TweakDBIDPool.AddOrGetHash), so new items can be added by name.
    /// </summary>
    public static TweakDBID ParseTweakId(string query)
    {
        if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return (TweakDBID)ulong.Parse(query.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        if (query.All(char.IsDigit) && query.Length > 0)
        {
            return (TweakDBID)ulong.Parse(query, CultureInfo.InvariantCulture);
        }
        return (TweakDBID)query;
    }

    public static bool TryParseTweakIdHash(string query, out ulong hash)
    {
        hash = 0;
        if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return ulong.TryParse(query.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash);
        }
        return ulong.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out hash);
    }

    public record ItemMatch(SubInventory Container, ItemData Item);

    /// <summary>Finds items by TweakDBID (number) or by name (exact, then substring, case-insensitive).</summary>
    public static List<ItemMatch> FindItems(SaveFileHelper save, string query) => FindItems(save, query, null);

    public static List<ItemMatch> FindItems(SaveFileHelper save, string query, Func<ulong, bool> containerFilter)
    {
        var result = new List<ItemMatch>();
        var inventories = save.GetInventoriesContainer();
        if (inventories?.SubInventories == null)
        {
            return result;
        }

        foreach (var container in inventories.SubInventories)
        {
            if (containerFilter != null && !containerFilter(container.InventoryId))
            {
                continue;
            }
            foreach (var item in container.Items)
            {
                if (Matches(item, query))
                {
                    result.Add(new ItemMatch(container, item));
                }
            }
        }
        return result;
    }

    private static bool Matches(ItemData item, string query)
    {
        if (TryParseTweakIdHash(query, out var hash))
        {
            return (ulong)item.ItemInfo.ItemId.Id == hash;
        }
        var name = item.ItemInfo.ItemId.Id.ResolvedText;
        return name != null &&
               (name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    public static string ItemName(ItemData item)
    {
        var name = item.ItemInfo.ItemId.Id.ResolvedText;
        return string.IsNullOrEmpty(name) ? $"0x{(ulong)item.ItemInfo.ItemId.Id:X16}" : name;
    }

    public static string ContainerName(ulong id) => id switch
    {
        StashHelper.PlayerInventoryId => "player",
        StashHelper.StashInventoryId => "stash",
        StashHelper.CarStashInventoryId => "car-stash",
        _ => $"0x{id:X}"
    };

    /// <summary>The money item (Items.money) in V's inventory, or null.</summary>
    public static ItemData FindMoney(SaveFileHelper save) =>
        save.GetInventory(StashHelper.PlayerInventoryId)?.Items
            .FirstOrDefault(x => x.ItemInfo.ItemId.Id.ResolvedText == "Items.money");

    public static int GetMoney(SaveFileHelper save)
    {
        var money = FindMoney(save);
        return money == null ? -1 : (int)money.Quantity;
    }

    public static string FormatGameVersion(ulong version)
    {
        // e.g. 2310 -> "2.31", 2500 -> "2.5"
        var patch = (version % 1000 / 10).ToString("00").TrimEnd('0');
        return patch.Length == 0 ? $"{version / 1000}.0" : $"{version / 1000}.{patch}";
    }

    public static string MetaString(JsonElement metadata, string name) =>
        metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static double? MetaNumber(JsonElement metadata, string name) =>
        metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(name, out var value) &&
        (value.ValueKind == JsonValueKind.Number)
            ? value.GetDouble()
            : null;
}
