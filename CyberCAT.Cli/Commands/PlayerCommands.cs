using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Save;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace CyberCAT.Cli.Commands;

public static class LevelCommand
{
    public const int MaxLevel = 60;

    public static int Run(Options options, List<string> args)
    {
        RequireSet(args);
        var level = Math.Clamp(CommandRunner.ParseInt(CommandRunner.Take(args, "level"), "level"), 1, MaxLevel);

        return CommandRunner.Change(options, session =>
        {
            var playerData = session.Save.GetPlayerDevelopmentData();
            var proficiency = playerData.Proficiencies.FirstOrDefault(x => x.Type == gamedataProficiencyType.Level);
            if (proficiency == null)
            {
                Cli.Fail("The save has no level proficiency in PlayerDevelopmentData.");
            }

            var old = (int)proficiency.CurrentLevel;
            proficiency.CurrentLevel = level;
            if (level == MaxLevel)
            {
                proficiency.CurrentExp = 0;
            }

            // The GUI also writes the level into V's forced stat modifiers
            CommandRunner.SetForcedStat(CommandRunner.GetPlayerStats(session.Save), gamedataStatType.Level, level);

            return $"Level: {old} -> {level}";
        });
    }

    internal static void RequireSet(List<string> args)
    {
        var action = CommandRunner.Take(args, "action (set)").ToLowerInvariant();
        if (action != "set")
        {
            Cli.Fail($"Unknown action '{action}'. Usage: cp7save level set <n>");
        }
    }
}

public static class XpCommand
{
    public static int Run(Options options, List<string> args)
    {
        LevelCommand.RequireSet(args);
        var xp = CommandRunner.ParseInt(CommandRunner.Take(args, "experience"), "experience");
        if (xp < 0)
        {
            Cli.Fail("Experience cannot be negative.");
        }

        return CommandRunner.Change(options, session =>
        {
            var proficiency = session.Save.GetPlayerDevelopmentData().Proficiencies
                                  .FirstOrDefault(x => x.Type == gamedataProficiencyType.Level);
            if (proficiency == null)
            {
                Cli.Fail("The save has no level proficiency in PlayerDevelopmentData.");
            }

            var old = (int)proficiency.CurrentExp;
            proficiency.CurrentExp = xp;
            return $"Experience: {old} -> {xp}";
        });
    }
}

public static class AttributeCommand
{
    private static readonly gamedataStatType[] Attributes =
    {
        gamedataStatType.Strength,
        gamedataStatType.Reflexes,
        gamedataStatType.TechnicalAbility,
        gamedataStatType.Intelligence,
        gamedataStatType.Cool
    };

    public static int Run(Options options, List<string> args)
    {
        LevelCommand.RequireSet(args);
        var name = CommandRunner.Take(args, "attribute name");
        var value = Math.Clamp(CommandRunner.ParseInt(CommandRunner.Take(args, "value"), "value"), 1, 20);

        if (!Enum.TryParse(name, ignoreCase: true, out gamedataStatType stat) || !Attributes.Contains(stat))
        {
            Cli.Fail($"Unknown attribute '{name}'. Use one of: {string.Join(", ", Attributes)}.");
        }

        return CommandRunner.Change(options, session =>
        {
            var playerData = session.Save.GetPlayerDevelopmentData();
            var attribute = playerData.Attributes.FirstOrDefault(x => (gamedataStatType)x.AttributeName == stat);
            if (attribute == null)
            {
                attribute = new SAttribute { AttributeName = stat };
                playerData.Attributes.Add(attribute);
            }

            var old = (int)attribute.Value;
            attribute.Value = value;
            CommandRunner.SetForcedStat(CommandRunner.GetPlayerStats(session.Save), stat, value);
            return $"{stat}: {old} -> {value}";
        });
    }
}

public static class SkillCommand
{
    public static int Run(Options options, List<string> args)
    {
        LevelCommand.RequireSet(args);
        var name = CommandRunner.Take(args, "skill name");
        var value = Math.Clamp(CommandRunner.ParseInt(CommandRunner.Take(args, "value"), "value"), 1, LevelCommand.MaxLevel);

        if (!Enum.TryParse(name, ignoreCase: true, out gamedataProficiencyType proficiencyType) ||
            proficiencyType == gamedataProficiencyType.Level)
        {
            Cli.Fail($"Unknown skill '{name}'. Use a gamedataProficiencyType name such as StreetCred, CoolSkill, " +
                     "IntelligenceSkill, ReflexesSkill, StrengthSkill or TechnicalAbilitySkill (for the level use `level set`).");
        }

        return CommandRunner.Change(options, session =>
        {
            var proficiency = session.Save.GetPlayerDevelopmentData().Proficiencies
                                  .FirstOrDefault(x => x.Type == proficiencyType);
            if (proficiency == null)
            {
                Cli.Fail($"The save has no {proficiencyType} proficiency.");
            }

            var old = (int)proficiency.CurrentLevel;
            proficiency.CurrentLevel = value;
            if (value == LevelCommand.MaxLevel)
            {
                proficiency.CurrentExp = 0;
            }

            // Skills map to a same-named stat in V's forced modifiers, like the GUI does
            if (Enum.TryParse(proficiencyType.ToString(), out gamedataStatType stat))
            {
                CommandRunner.SetForcedStat(CommandRunner.GetPlayerStats(session.Save), stat, value);
            }

            return $"{proficiencyType}: {old} -> {value}";
        });
    }
}

public static class PerkPointsCommand
{
    public static int Run(Options options, List<string> args)
    {
        var action = CommandRunner.Take(args, "action (set or add)").ToLowerInvariant();
        if (action != "set" && action != "add")
        {
            Cli.Fail($"Unknown action '{action}'. Use set or add.");
        }

        var amount = CommandRunner.ParseInt(CommandRunner.Take(args, "points"), "points");

        var pointType = gamedataDevelopmentPointType.Primary;
        while (args.Count > 0)
        {
            switch (args[0])
            {
                case "--relic":
                    pointType = gamedataDevelopmentPointType.Espionage;
                    args.RemoveAt(0);
                    break;
                case "--attribute":
                    pointType = gamedataDevelopmentPointType.Attribute;
                    args.RemoveAt(0);
                    break;
                default:
                    Cli.Fail($"Unknown argument '{args[0]}'. Options: --relic, --attribute.");
                    break;
            }
        }

        return CommandRunner.Change(options, session =>
        {
            var points = session.Save.GetPlayerDevelopmentData().DevPoints
                             .FirstOrDefault(x => x.Type == pointType);
            if (points == null)
            {
                Cli.Fail($"The save has no {pointType} development points.");
            }

            var old = (int)points.Unspent;
            points.Unspent = action == "set" ? Math.Max(0, amount) : Math.Max(0, old + amount);
            return $"{pointType} points (unspent): {old} -> {(int)points.Unspent}";
        });
    }
}

public static class PerkCommand
{
    public static int Run(Options options, List<string> args)
    {
        var action = CommandRunner.Take(args, "action (list or set)").ToLowerInvariant();

        if (action == "list")
        {
            return List(options, args);
        }
        if (action == "set")
        {
            return Set(options, args);
        }
        Cli.Fail($"Unknown action '{action}'. Use list or set.");
        return 2;
    }

    private static int List(Options options, List<string> args)
    {
        var showAll = false;
        while (args.Count > 0)
        {
            if (args[0] == "--all")
            {
                showAll = true;
                args.RemoveAt(0);
            }
            else
            {
                Cli.Fail($"Unknown argument '{args[0]}'. Usage: cp7save perk list [--all]");
            }
        }

        var session = CommandRunner.Load(options);
        var perkHelper = new PerkHelper(session.Save.GetPlayerDevelopmentData());

        var perks = ResourceHelper.Perks
            .Select(perk => new { perk, level = perkHelper.GetLevel(perk) })
            .Where(x => showAll || x.level > 0)
            .OrderByDescending(x => x.level)
            .ThenBy(x => x.perk.Type)
            .ToList();

        if (options.Json)
        {
            Cli.PrintJson(perks.Select(x => new
            {
                type = x.perk.Type,
                attribute = x.perk.Attribute,
                level = x.level,
                maxLevel = x.perk.MaxLevel,
                name = ResourceHelper.GetPerkName(x.perk)
            }));
            return 0;
        }

        if (perks.Count == 0)
        {
            Cli.Line("No perks learned. Use --all to list every perk.");
            return 0;
        }

        Cli.Line($"{"level",6}  {"type",-40}  name");
        foreach (var x in perks)
        {
            Cli.Line($"{x.level,6}  {x.perk.Type,-40}  {ResourceHelper.GetPerkName(x.perk)}");
        }
        Cli.Line();
        Cli.Line($"{perks.Count} perk(s).");
        return 0;
    }

    private static int Set(Options options, List<string> args)
    {
        var type = CommandRunner.Take(args, "perk type");
        var level = CommandRunner.ParseInt(CommandRunner.Take(args, "level"), "level");
        var chargePoints = false;
        while (args.Count > 0)
        {
            if (args[0] == "--charge")
            {
                chargePoints = true;
                args.RemoveAt(0);
            }
            else
            {
                Cli.Fail($"Unknown argument '{args[0]}'. Options: --charge (spend or refund perk points like buying in-game).");
            }
        }

        return CommandRunner.Change(options, session =>
        {
            var perk = ResourceHelper.Perks.FirstOrDefault(x =>
                         string.Equals(x.Type, type, StringComparison.OrdinalIgnoreCase));
            if (perk == null)
            {
                Cli.Fail($"Unknown perk '{type}'. See `perk list --all` for types.");
            }

            var perkHelper = new PerkHelper(session.Save.GetPlayerDevelopmentData());
            var old = perkHelper.GetLevel(perk);
            if (!perkHelper.SetLevel(perk, level, chargePoints))
            {
                Cli.Fail($"Perk level is already {old} (or the perk type is not settable).");
            }

            var extra = chargePoints ? " (perk points adjusted)" : "";
            return $"Perk {perk.Type}: {old} -> {Math.Clamp(level, 0, perk.MaxLevel)}{extra}";
        });
    }
}

public static class CyberwareCommand
{
    public static int Run(Options options, List<string> args)
    {
        var action = CommandRunner.Take(args, "action (get or set)").ToLowerInvariant();

        if (action == "get")
        {
            var session = CommandRunner.Load(options);
            var capacity = new CyberwareHelper(session.Save).GetExtraCapacity();
            if (options.Json)
            {
                Cli.PrintJson(new { extraCapacity = capacity });
            }
            else
            {
                Cli.Line($"  Extra cyberware capacity: +{capacity}");
            }
            return 0;
        }

        if (action != "set")
        {
            Cli.Fail($"Unknown action '{action}'. Use get or set.");
        }

        var value = Math.Max(0, CommandRunner.ParseInt(CommandRunner.Take(args, "capacity"), "capacity"));

        return CommandRunner.Change(options, session =>
        {
            var helper = new CyberwareHelper(session.Save);
            var old = helper.GetExtraCapacity();
            helper.SetExtraCapacity(value);
            return $"Cyberware extra capacity: +{old} -> +{value}";
        });
    }
}

public static class FactsCommand
{
    public static int Run(Options options, List<string> args)
    {
        var action = CommandRunner.Take(args, "action (list or set)").ToLowerInvariant();
        var session = CommandRunner.Load(options);

        if (action == "list")
        {
            var facts = session.Save.GetKnownFacts();
            if (options.Json)
            {
                Cli.PrintJson(facts.Select(f => new
                {
                    name = session.Save.KnownFacts.GetValueOrDefault((uint)f.FactName),
                    hash = (uint)f.FactName,
                    value = (uint)f.Value
                }));
                return 0;
            }

            if (facts.Count == 0)
            {
                Cli.Line("No known facts.");
                return 0;
            }

            foreach (var fact in facts)
            {
                var factName = session.Save.KnownFacts.GetValueOrDefault((uint)fact.FactName) ?? "?";
                Cli.Line($"  {factName,-60} {(uint)fact.Value}");
            }
            Cli.Line();
            Cli.Line($"{facts.Count} fact(s).");
            return 0;
        }

        if (action != "set")
        {
            Cli.Fail($"Unknown action '{action}'. Use list or set.");
        }

        var name = CommandRunner.Take(args, "fact name");
        var value = CommandRunner.ParseUInt(CommandRunner.Take(args, "value"), "value");

        return CommandRunner.Change(options, s =>
        {
            if (!s.Save.SetFactByName(name, value))
            {
                Cli.Fail($"Unknown fact '{name}'. Facts are the named entries of Facts.json.");
            }
            return $"Fact '{name}' set to {value}";
        });
    }
}
