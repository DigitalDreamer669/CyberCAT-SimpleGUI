using CP2077SaveEditor;
using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Save;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace CyberCAT.Cli.Commands;

/// <summary>
/// Copies the endgame state of one save (the "source") into another save (the "target"):
/// level, attributes, skills, perk points and learned perks, cyberware capacity, money and
/// every inventory/stash item with its stats (tier, mods — cloned like the GUI's copy/paste).
/// Quests and facts stay with the target, so the story progress does not change.
/// </summary>
public static class TransferCommand
{
    public static int Run(Options options, List<string> args)
    {
        var sourcePath = CommandRunner.Take(args, "source save (sav.dat to copy from)");
        var target = CommandRunner.Load(options);
        var source = SaveSession.Load(Path.GetFullPath(sourcePath));

        foreach (var (name, session) in new[] { ("source", source), ("target", target) })
        {
            if (!session.IsVersionSupported && !options.Force)
            {
                Cli.Fail($"The {name} save is from game version {Cli.FormatGameVersion(session.GameVersion.Value)}, newer than this build supports.");
            }
        }

        var summary = Apply(source, target);
        var data = target.Serialize();

        if (options.DryRun)
        {
            if (options.Json)
            {
                Cli.PrintJson(new { dryRun = true, change = summary, sizeBytes = data.Length });
            }
            else
            {
                Cli.Line($"{summary} (dry run, {data.Length:N0} bytes serialized, nothing written)");
            }
            return 0;
        }

        var written = target.Write(data, options.OutputDirectory);
        if (options.Json)
        {
            Cli.PrintJson(new { saved = written, change = summary, sizeBytes = data.Length });
        }
        else
        {
            Cli.Line(summary);
            Cli.Line($"saved: {written}");
        }
        return 0;
    }

    private static string Apply(SaveSession source, SaveSession target)
    {
        var src = source.Save;
        var tgt = target.Save;

        var srcPlayer = src.GetPlayerDevelopmentData();
        var tgtPlayer = tgt.GetPlayerDevelopmentData();

        // Level, experience and skills
        var proficiencyCount = 0;
        foreach (var sourceProficiency in srcPlayer.Proficiencies)
        {
            var targetProficiency = tgtPlayer.Proficiencies
                .FirstOrDefault(x => (gamedataProficiencyType)x.Type == (gamedataProficiencyType)sourceProficiency.Type);
            if (targetProficiency == null)
            {
                continue;
            }
            targetProficiency.CurrentLevel = sourceProficiency.CurrentLevel;
            targetProficiency.CurrentExp = sourceProficiency.CurrentExp;
            targetProficiency.SpentPerkPoints = sourceProficiency.SpentPerkPoints;
            proficiencyCount++;
        }

        // Attributes
        var attributeCount = 0;
        foreach (var sourceAttribute in srcPlayer.Attributes)
        {
            var targetAttribute = tgtPlayer.Attributes.FirstOrDefault(x => (gamedataStatType)x.AttributeName == (gamedataStatType)sourceAttribute.AttributeName);
            if (targetAttribute == null)
            {
                targetAttribute = new SAttribute { AttributeName = sourceAttribute.AttributeName };
                tgtPlayer.Attributes.Add(targetAttribute);
            }
            targetAttribute.Value = sourceAttribute.Value;
            attributeCount++;
        }

        // Development points (perk / relic / attribute)
        foreach (var sourcePoints in srcPlayer.DevPoints)
        {
            var targetPoints = tgtPlayer.DevPoints
                .FirstOrDefault(x => (gamedataDevelopmentPointType)x.Type == (gamedataDevelopmentPointType)sourcePoints.Type);
            if (targetPoints == null)
            {
                continue;
            }
            targetPoints.Unspent = sourcePoints.Unspent;
            targetPoints.Spent = sourcePoints.Spent;
        }

        // Learned perks
        tgtPlayer.AttributesData.Clear();
        foreach (var sourcePerkArea in srcPlayer.AttributesData)
        {
            tgtPlayer.AttributesData.Add((SAttributeData)sourcePerkArea.DeepCopy());
        }

        // Forced stat modifiers carry the same endgame values the GUI writes when stats change
        var sourcePlayerStats = src.GetStatsFromEntityId(1);
        var targetPlayerStats = CommandRunner.GetPlayerStats(tgt);
        if (sourcePlayerStats?.ForcedModifiersBuffer?.Data is ModifiersBuffer sourceForced)
        {
            // ModifiersBuffer is not a RED4 type itself, so its entries are cloned one by one
            // (the same way SaveFileHelper.CloneStats does)
            targetPlayerStats.ForcedModifiersBuffer = new DataBuffer
            {
                Data = new ModifiersBuffer
                {
                    Entries = sourceForced.Entries
                        .Select(x => (gameStatModifierData_Deprecated)x.DeepCopy())
                        .ToList()
                }
            };
        }

        // Cyberware capacity
        var capacity = new CyberwareHelper(src).GetExtraCapacity();
        new CyberwareHelper(tgt).SetExtraCapacity(capacity);

        // Money: set the target's money item instead of cloning the source's stack
        var money = Cli.GetMoney(src);
        if (money >= 0)
        {
            var targetMoney = Cli.FindMoney(tgt);
            if (targetMoney == null)
            {
                Cli.Fail("The target save has no money item to set.");
            }
            targetMoney.Quantity = (uint)money;
        }

        // Inventory and stash, item by item with their stats
        var targetStash = StashHelper.GetOrCreateStash(tgt, out _);
        if (targetStash == null)
        {
            throw new CliException("The target save has no inventories to receive items.");
        }

        var playerCount = CopyInventory(src, tgt, StashHelper.PlayerInventoryId, skipMoney: true);
        var stashSource = src.GetInventory(StashHelper.StashInventoryId) ?? src.GetInventory(StashHelper.CarStashInventoryId);
        var stashCount = 0;
        if (stashSource != null && targetStash != null)
        {
            stashCount = CopyItems(src, tgt, stashSource, targetStash);
        }

        return
            $"Transferred from {source.SavePath}: " +
            $"{proficiencyCount} proficiencies (level {DescribeLevel(srcPlayer)}), {attributeCount} attributes, perks, +{capacity} cyberware capacity, " +
            $"{money:N0} money, {playerCount:N0} inventory items, {stashCount:N0} stash items";
    }

    private static string DescribeLevel(PlayerDevelopmentData player)
    {
        var level = player.Proficiencies.FirstOrDefault(x => x.Type == gamedataProficiencyType.Level);
        return level == null ? "?" : ((int)level.CurrentLevel).ToString();
    }

    private static int CopyInventory(SaveFileHelper source, SaveFileHelper target, ulong containerId, bool skipMoney)
    {
        var sourceInventory = source.GetInventory(containerId);
        var targetInventory = target.GetInventory(containerId);
        if (sourceInventory == null || targetInventory == null)
        {
            return 0;
        }

        var count = 0;
        foreach (var item in sourceInventory.Items.ToList())
        {
            if (skipMoney && item.ItemInfo.ItemId.Id.ResolvedText == "Items.money")
            {
                continue;
            }
            targetInventory.Items.Add(target.CloneItem(item));
            count++;
        }
        return count;
    }

    private static int CopyItems(SaveFileHelper source, SaveFileHelper target, SubInventory sourceInventory, SubInventory targetInventory)
    {
        var count = 0;
        foreach (var item in sourceInventory.Items.ToList())
        {
            targetInventory.Items.Add(target.CloneItem(item));
            count++;
        }
        return count;
    }
}
