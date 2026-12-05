// Only the BepInEx configuration and logging host are substituted. Catalog,
// manifest parsing, VMD/model/audio decoding and gaze preparation are production code.
namespace BepInEx.Configuration
{
    internal sealed class ConfigEntry<T>
    {
        public T Value;
        public ConfigEntry(T value) => Value = value;
    }
    internal sealed class ConfigFile
    {
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string description) => new(value);
    }
}
namespace ALMMD
{
    internal static class DanceSettings
    {
        public static readonly BepInEx.Configuration.ConfigEntry<int> SongsPerPage = new(30);
    }
    internal static class Plugin { public static readonly TestLog Logger = new(); }
    internal sealed class TestLog
    {
        public readonly List<string> Warnings = new();
        public void LogInfo(object value) { }
        public void LogWarning(object value) => Warnings.Add(value.ToString());
    }
}
