using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CyberCAT.Cli;

/// <summary>
/// WolvenKit's KrakenNative P/Invokes the "kraken" native library, which ships with the WolvenKit
/// submodule only as x86_64 macOS binaries. This bootstrap embeds an arm64 libkraken.dylib in the
/// CLI assembly (resources/kraken-arm64.dylib) and installs a DllImport resolver that unpacks it
/// into the user's temp directory on first use, so the published single file stays a single file.
/// </summary>
public static class KrakenBootstrap
{
    private const string ResourceName = "resources/kraken-arm64.dylib";

    /// <summary>Call before anything reads or writes a save.</summary>
    public static void Install()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            // Windows/Linux keep their normal native library resolution
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(WolvenKit.Core.Compression.KrakenNative).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != "kraken")
        {
            return IntPtr.Zero; // let the default resolver handle everything else
        }

        try
        {
            return NativeLibrary.Load(ExtractKraken());
        }
        catch (Exception e)
        {
            throw new CliException($"Could not load the embedded kraken library: {e.Message}");
        }
    }

    private static string ExtractKraken()
    {
        var bytes = ReadResource();

        // Name the file after the content, so a newer build never loads an older unpacked copy
        var hash = Convert.ToHexString(SHA256.HashData(bytes), 0, 8);
        var directory = Path.Combine(Path.GetTempPath(), "cp7save", "kraken");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"libkraken-{hash}.dylib");

        if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
        {
            var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, path, true);
        }

        return path;
    }

    private static byte[] ReadResource()
    {
        using var stream = typeof(KrakenBootstrap).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new CliException($"Embedded library {ResourceName} is missing from the assembly.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
