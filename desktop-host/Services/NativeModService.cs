using System.IO;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

/// <summary>
/// Thin UI facade over rust-core's native_mods module.
/// </summary>
public static class NativeModService
{
    public static string ModsCacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyTweakerStudio", "compiled_mods");

    public static (string Name, string Description, string Version, string Author, List<string> Includes, List<string> Excludes, string Readme, string SettingsYaml)
        ParseWindhawkHeader(string source)
    {
        var dto = CoreBridge.ParseWindhawkHeader(source);
        return (dto.Name, dto.Description, dto.Version, dto.Author, dto.Includes, dto.Excludes, dto.Readme, dto.SettingsYaml);
    }

    public static List<YamlSettingField> ParseYamlSettings(string yaml)
    {
        var raw = CoreBridge.ParseYamlSettings(yaml);
        return raw.Select(f => new YamlSettingField
        {
            Key = f.Key,
            DisplayName = f.DisplayName,
            Description = f.Description,
            FieldType = f.FieldType,
            DefaultValue = f.DefaultValue,
            Options = f.Options.Select(o => (o.Value, o.Label)).ToList()
        }).ToList();
    }

    public static CompileModResult CompileModSource(string modId, string sourceCode, string compilerOpts = "") =>
        CoreBridge.CompileModSource(modId, sourceCode, compilerOpts);

    internal static bool IsManagedDllPath(string path) =>
        CoreBridge.IsManagedDllPath(path);
}
