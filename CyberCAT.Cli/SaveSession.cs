using System.Security.Cryptography;
using System.Text.Json;
using CP2077SaveEditor;
using CP2077SaveEditor.Utils;
using WolvenKit.Common.Services;
using WolvenKit.Core.Compression;
using WolvenKit.RED4.Save;
using WolvenKit.RED4.Save.IO;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace CyberCAT.Cli;

/// <summary>
/// One loaded save: reads the file, edits through the shared SaveFileHelper, writes back safely.
/// The write flow mirrors the GUI: temp file, read-back verification, sav.old, timestamped backups.
/// </summary>
public sealed class SaveSession
{
    public const int MaxBackups = 5;
    public const ulong MaxSupportedGameVersion = (ulong)gameGameVersion.Current;

    // Same initialization the GUI's round-trip tests do before reading a save
    private static readonly Lazy<HashService> s_hashService = new(() =>
    {
        CompressionSettings.Get().UseOodle = false;
        return new HashService();
    });

    public SaveFileHelper Save { get; }
    public string SavePath { get; }
    public string SaveDirectory { get; }
    public ulong? GameVersion { get; }

    /// <summary>The "metadata" object of metadata.9.json, or Default when absent.</summary>
    public JsonElement Metadata { get; }

    private SaveSession(SaveFileHelper save, string savePath, ulong? gameVersion, JsonElement metadata)
    {
        Save = save;
        SavePath = savePath;
        SaveDirectory = Path.GetDirectoryName(savePath);
        GameVersion = gameVersion;
        Metadata = metadata;
    }

    public static SaveSession Load(string savePath)
    {
        savePath = Path.GetFullPath(savePath);
        if (!File.Exists(savePath))
        {
            throw new CliException($"Save file not found: {savePath}");
        }

        _ = s_hashService.Value;

        ulong? gameVersion = null;
        using (var stream = File.OpenRead(savePath))
        using (var reader = new CyberpunkSaveReader(stream))
        {
            // Read the header first, so the version is known even if parsing the rest fails
            if (reader.ReadFileInfo(out var header) == EFileReadErrorCodes.NoError)
            {
                gameVersion = header.Value.GameVersion;
            }
        }

        CyberpunkSaveFile saveFile;
        using (var stream = File.OpenRead(savePath))
        using (var reader = new CyberpunkSaveReader(stream))
        {
            var status = reader.ReadFile(out saveFile);
            if (status != EFileReadErrorCodes.NoError)
            {
                throw new CliException($"Failed to read {savePath}: {DescribeReadError(status)}{FormatVersionHint(gameVersion)}");
            }
        }

        return new SaveSession(new SaveFileHelper { SaveFile = saveFile }, savePath, gameVersion, ReadMetadata(savePath));
    }

    /// <summary>
    /// False when the save is from a game version newer than this build supports: writing it could
    /// silently drop data the build doesn't understand (like the GUI's read-only mode).
    /// </summary>
    public bool IsVersionSupported => GameVersion == null || GameVersion / 100 <= MaxSupportedGameVersion / 100;

    public byte[] Serialize() => Save.Serialize();

    public string SaveHash() => Convert.ToHexString(SHA256.HashData(Serialize()));

    /// <summary>
    /// Writes the serialized save. In place: temp file, verify, sav.old, up to five timestamped
    /// backups, then move into place. To another directory (--output): temp + verify + move; the
    /// original save is never touched.
    /// </summary>
    public string Write(byte[] data, string outputDirectory = null)
    {
        outputDirectory = Path.GetFullPath(outputDirectory ?? SaveDirectory);
        Directory.CreateDirectory(outputDirectory);
        var fileName = Path.Combine(outputDirectory, "sav.dat");
        var tempFileName = fileName + ".tmp";

        try
        {
            // Write to a temporary file first, so a failed save never touches the original
            File.WriteAllBytes(tempFileName, data);
            Verify(tempFileName);

            var inPlace = string.Equals(outputDirectory, SaveDirectory, StringComparison.OrdinalIgnoreCase);
            if (inPlace && File.Exists(SavePath))
            {
                var oldPath = Path.Combine(SaveDirectory, "sav.old");
                if (!File.Exists(oldPath))
                {
                    File.Copy(SavePath, oldPath);
                }
                CreateBackup(SavePath);
            }

            File.Move(tempFileName, fileName, true);
            return fileName;
        }
        catch
        {
            try
            {
                File.Delete(tempFileName);
            }
            catch
            {
                // The temp file is harmless, it gets overwritten on the next write
            }
            throw;
        }
    }

    /// <summary>Reads a save file back, the way the GUI verifies what it just wrote.</summary>
    public static void Verify(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new CyberpunkSaveReader(stream);
        var status = reader.ReadFile(out _);
        if (status != EFileReadErrorCodes.NoError)
        {
            throw new CliException($"The save could not be read back ({status}).");
        }
    }

    private static void CreateBackup(string fileName)
    {
        var directory = Path.GetDirectoryName(fileName);
        File.Copy(fileName, Path.Combine(directory, $"sav.{DateTime.Now:yyyyMMdd-HHmmss}.bak"), true);

        // The timestamp format sorts chronologically by name
        foreach (var oldBackup in Directory.GetFiles(directory, "sav.*.bak").OrderByDescending(x => x).Skip(MaxBackups))
        {
            File.Delete(oldBackup);
        }
    }

    private static JsonElement ReadMetadata(string savePath)
    {
        try
        {
            var metadataPath = Path.Combine(Path.GetDirectoryName(savePath), "metadata.9.json");
            if (!File.Exists(metadataPath))
            {
                return default;
            }
            using var document = JsonDocument.Parse(File.ReadAllText(metadataPath));
            if (document.RootElement.TryGetProperty("Data", out var data) &&
                data.TryGetProperty("metadata", out var metadata))
            {
                return metadata.Clone();
            }
        }
        catch (JsonException)
        {
            // Metadata is only informational
        }
        return default;
    }

    private static string DescribeReadError(EFileReadErrorCodes status) => status switch
    {
        EFileReadErrorCodes.NoCSav => "file contains invalid data",
        EFileReadErrorCodes.UnsupportedVersion => "the save's game version is not supported (only 2.0+ can be edited)",
        _ => $"unexpected read status {status}"
    };

    private static string FormatVersionHint(ulong? version) =>
        version == null ? "" : $" (game version {Cli.FormatGameVersion(version.Value)})";
}
