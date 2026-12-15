using CyberCAT.Cli.Commands;

namespace CyberCAT.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        // Before anything touches a save: route WolvenKit's kraken P/Invoke to the embedded arm64 library
        KrakenBootstrap.Install();

        try
        {
            return Run(args);
        }
        catch (CliException e)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"error: {Unwrap(e)}");
            return 1;
        }
    }

    private static string Unwrap(Exception e) =>
        e is AggregateException aggregate ? Unwrap(aggregate.Flatten().InnerException ?? aggregate) : e.Message;

    private static int Run(string[] args)
    {
        var options = new Options();
        var positional = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    PrintHelp();
                    return 0;
                case "--version":
                    Console.WriteLine($"cp7save {typeof(Program).Assembly.GetName().Version}");
                    return 0;
                case "-s":
                case "--save":
                    options.SavePath = Next(args, ref i, arg);
                    break;
                case "--output":
                    options.OutputDirectory = Next(args, ref i, arg);
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--force":
                    options.Force = true;
                    break;
                default:
                    // Command-level options (--all, --search, --stash, ...) reach the command,
                    // which rejects the ones it doesn't know
                    positional.Add(arg);
                    break;
            }
        }

        if (positional.Count == 0)
        {
            PrintHelp();
            return 0;
        }

        var command = positional[0].ToLowerInvariant();
        var commandArgs = positional.GetRange(1, positional.Count - 1);

        switch (command)
        {
            // Information
            case "info":
                return InfoCommand.Run(options, commandArgs);
            case "verify":
                return VerifyCommand.Run(options, commandArgs);
            case "dump":
                return DumpCommand.Run(options, commandArgs);

            // Inventory and money
            case "inventory":
            case "inv":
                return InventoryCommand.Run(options, commandArgs);
            case "money":
                return MoneyCommand.Run(options, commandArgs);
            case "add-item":
                return AddItemCommand.Run(options, commandArgs);
            case "remove-item":
                return RemoveItemCommand.Run(options, commandArgs);
            case "set-qty":
                return SetQuantityCommand.Run(options, commandArgs);
            case "to-stash":
                return MoveCommand.Run(options, commandArgs, toStash: true);
            case "to-inventory":
                return MoveCommand.Run(options, commandArgs, toStash: false);

            // Player progression
            case "level":
                return LevelCommand.Run(options, commandArgs);
            case "xp":
                return XpCommand.Run(options, commandArgs);
            case "attribute":
                return AttributeCommand.Run(options, commandArgs);
            case "skill":
                return SkillCommand.Run(options, commandArgs);
            case "perk-points":
            case "pp":
                return PerkPointsCommand.Run(options, commandArgs);
            case "perk":
                return PerkCommand.Run(options, commandArgs);
            case "cyberware":
                return CyberwareCommand.Run(options, commandArgs);

            // Quest facts
            case "facts":
                return FactsCommand.Run(options, commandArgs);

            // Cross-save transfer
            case "transfer":
                return TransferCommand.Run(options, commandArgs);

            default:
                Cli.Fail($"Unknown command '{command}'. Use -h for help.");
                return 2;
        }
    }

    private static string Next(string[] args, ref int i, string option)
    {
        if (i + 1 >= args.Length)
        {
            Cli.Fail($"Option '{option}' requires a value.");
        }
        return args[++i];
    }

    private static void PrintHelp()
    {
        Cli.Line("""
            cp7save - Cyberpunk 2077 save editor CLI (CyberCAT-SimpleGUI without the GUI)

            Usage: cp7save <command> [command args] [options]

            Options:
              -s, --save <path>   path to sav.dat (or set CP7_SAVE)
                  --output <dir>  write sav.dat into this directory instead of in place (save as)
                  --json          machine-readable JSON output
                  --dry-run       compute the change but do not write anything
                  --force         write even for game versions newer than this build supports
              -h, --help          show this help
                  --version       show version

            Information:
              info                save summary: version, player, money, inventory, facts
              verify              read the save file back and report whether it is valid
              dump                list the save's node tree (names and types)

            Inventory and money:
              inventory           list items [--container player|stash] [--search TEXT]
              money set|add|remove <amount>
              add-item <tweakdbid> [quantity] [--stash]
              remove-item <tweakdbid> [quantity]
              set-qty <tweakdbid> <quantity>
              to-stash <tweakdbid>        move item(s) to the stash
              to-inventory <tweakdbid>    move item(s) from the stash back to V

            Player progression:
              level set <n>               character level (1-60)
              xp set <n>                  experience toward the next level
              attribute set <name> <n>    Strength, Reflexes, TechnicalAbility, Intelligence, Cool
              skill set <name> <n>        StreetCred, CoolSkill, IntelligenceSkill, ReflexesSkill,
                                          StrengthSkill, TechnicalAbilitySkill (enum names, any case)
              perk-points set|add <n> [--relic|--attribute]   unspent perk/relic/attribute points
              perk list [--all]           list perks and their levels
              perk set <type> <level> [--charge]   set a perk level (charge = spend/refund points)
              cyberware get|set <n>       extra cyberware capacity (Humanity modifier)

            Quest facts:
              facts list            known facts with their values
              facts set <name> <value>

            Cross-save transfer:
              transfer <source-sav.dat>   copy the source's endgame state (level, attributes,
                                          skills, perks, cyberware capacity, money, all inventory
                                          and stash items with their stats) into the -s target.
                                          Quests and facts stay with the target.

            Examples:
              cp7save -s data/ManualSave-592/sav.dat info
              cp7save -s data/ManualSave-592/sav.dat money add 50000
              cp7save -s data/ManualSave-592/sav.dat add-item 0x1E5E61D6 5 --stash
              cp7save -s data/ManualSave-592/sav.dat level set 40 --output ./edited
              cp7save -s new/sav.dat transfer old/sav.dat --output ./merged

            Always keep a copy of your saves. cp7save makes backups (sav.old + sav.*.bak, last 5)
            and verifies every file it writes, but edits can still break a playthrough.
            """);
    }
}
