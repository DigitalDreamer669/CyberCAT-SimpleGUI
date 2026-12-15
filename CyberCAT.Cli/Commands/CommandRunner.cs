using CP2077SaveEditor;
using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace CyberCAT.Cli.Commands;

/// <summary>Shared plumbing: load a session, apply a change, serialize, write (or not).</summary>
public static class CommandRunner
{
    public static SaveSession Load(Options options) => SaveSession.Load(options.ResolveSavePath());

    /// <summary>
    /// Loads the save, applies <paramref name="mutate"/>, serializes and writes the result.
    /// The mutation returns a short description of what changed, shown to the user.
    /// </summary>
    public static int Change(Options options, Func<SaveSession, string> mutate)
    {
        var session = Load(options);
        if (!session.IsVersionSupported && !options.Force)
        {
            Cli.Fail(
                $"The save is from game version {Cli.FormatGameVersion(session.GameVersion.Value)}, newer than this build supports " +
                $"({Cli.FormatGameVersion(SaveSession.MaxSupportedGameVersion)}). Writing it could drop data; use --force to do it anyway.");
        }

        var summary = mutate(session);
        var data = session.Serialize();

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

        var written = session.Write(data, options.OutputDirectory);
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

    public static gameSavedStatsData GetPlayerStats(SaveFileHelper save) =>
        save.GetStatsFromEntityId(1) ?? throw new CliException("The save has no stats for V (PlayerPuppet entity 1).");

    /// <summary>
    /// Sets V's value for a stat the way the GUI does: through a constant additive entry in the
    /// player's forced modifiers buffer (created when missing).
    /// </summary>
    public static void SetForcedStat(gameSavedStatsData stats, gamedataStatType stat, float value)
    {
        if (stats.ForcedModifiersBuffer?.Data is not ModifiersBuffer modifiers)
        {
            modifiers = new ModifiersBuffer();
            stats.ForcedModifiersBuffer = new DataBuffer { Data = modifiers };
        }

        var entry = modifiers.Entries
            .OfType<gameConstantStatModifierData_Deprecated>()
            .FirstOrDefault(x => x.StatType == stat);

        if (entry == null)
        {
            entry = new gameConstantStatModifierData_Deprecated
            {
                StatType = stat,
                ModifierType = gameStatModifierType.Additive,
                Value = value
            };
            modifiers.Entries.Add(entry);
        }

        entry.Value = value;
    }

    /// <summary>Removes and returns the first argument, or fails with a description of what was missing.</summary>
    public static string Take(List<string> args, string what)
    {
        if (args.Count == 0)
        {
            Cli.Fail($"Missing {what}.");
        }
        var value = args[0];
        args.RemoveAt(0);
        return value;
    }

    /// <summary>A non-negative amount of money (up to uint.MaxValue).</summary>
    public static uint ParseAmount(string text) => ParseAmountValue(text);

    /// <summary>A non-negative item quantity (up to uint.MaxValue).</summary>
    public static uint ParseQuantity(string text) => ParseAmountValue(text);

    public static int ParseInt(string text, string what) => Cli.ParseInt(text, what);

    public static uint ParseUInt(string text, string what) => Cli.ParseUInt(text, what);

    private static uint ParseAmountValue(string text)
    {
        if (!uint.TryParse(text, out var value))
        {
            Cli.Fail($"Invalid number '{text}': expected a whole number from 0 to {uint.MaxValue:N0}.");
        }
        return value;
    }

    public static void RequireNoExtraArgs(List<string> args, string usage)
    {
        if (args.Count > 0)
        {
            Cli.Fail($"Unexpected argument '{args[0]}'. {usage}");
        }
    }
}
