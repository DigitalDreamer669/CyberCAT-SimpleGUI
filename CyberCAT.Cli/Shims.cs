// Shims for the two WinForms-coupled types the shared save logic (linked from CP2077SaveEditor)
// references. The GUI keeps its real implementations; the CLI substitutes these so the shared
// files compile unchanged and behave the same.

using System.IO;
using System.Text;

namespace CP2077SaveEditor.Properties
{
    /// <summary>
    /// Stands in for the GUI's embedded Resources.resx: the game data JSON files ship inside the
    /// assembly as embedded resources (resources/<file>.json) instead of next to the executable.
    /// </summary>
    internal static class Resources
    {
        private static readonly Lazy<Dictionary<string, string>> s_files = new(LoadAll);

        public static string Facts => Get("Facts.json");
        public static string FastTravel => Get("FastTravel.json");
        public static string ItemClasses => Get("ItemClasses.json");
        public static string DisplayNames => Get("DisplayNames.json");
        public static string Cyberware => Get("Cyberware.json");
        public static string Perks => Get("Perks.json");
        public static string ModifierGroups => Get("ModifierGroups.json");

        private static string Get(string file) => s_files.Value.TryGetValue(file, out var text)
            ? text
            : throw new FileNotFoundException($"Game data resource not found: resources/{file}. It should be embedded in the assembly.");

        private static Dictionary<string, string> LoadAll()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var assembly = typeof(Resources).Assembly;
            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith("resources/", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                using var stream = assembly.GetManifestResourceStream(name);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                result[Path.GetFileName(name)] = reader.ReadToEnd();
            }
            return result;
        }
    }
}

namespace CP2077SaveEditor.Utils
{
    /// <summary>
    /// The GUI's appearance editor needs WinForms dialogs. The CLI does not change appearance,
    /// SaveFileHelper only stores the helper, so an empty stub is enough here.
    /// </summary>
    public class AppearanceHelper2
    {
        public AppearanceHelper2(SaveFileHelper saveFileHelper)
        {
        }
    }
}
