using System.IO;
using System.Text.RegularExpressions;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

public static class NativeModService
{
    public static string ModsCacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyTweakerStudio", "compiled_mods");

    public static (string Name, string Description, string Version, string Author, List<string> Includes, List<string> Excludes, string Readme, string SettingsYaml)
        ParseWindhawkHeader(string source)
    {
        string name = "", desc = "", ver = "1.0.0", author = "";
        var includes = new List<string>();
        var excludes = new List<string>();
        string readme = ExtractBlock(source, "WindhawkModReadme");
        string settings = ExtractBlock(source, "WindhawkModSettings");

        var meta = ExtractBlock(source, "WindhawkMod");
        foreach (var raw in meta.Split('\n'))
        {
            var line = raw.Trim().TrimStart('/').Trim();
            if (!line.StartsWith('@')) continue;
            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var key = parts[0].ToLowerInvariant();
            var val = parts[1].Trim();
            switch (key)
            {
                case "@name": name = val; break;
                case "@description": desc = val; break;
                case "@version": ver = val; break;
                case "@author": author = val; break;
                case "@include": includes.Add(val); break;
                case "@exclude": excludes.Add(val); break;
            }
        }
        return (name, desc, ver, author, includes, excludes, readme, settings);
    }

    private static string ExtractBlock(string source, string tag)
    {
        var cleanTag = tag.Trim('=');
        var pattern = $@"//\s*=={Regex.Escape(cleanTag)}==([\s\S]*?)//\s*==/{Regex.Escape(cleanTag)}==";
        var m = Regex.Match(source ?? "", pattern);
        if (!m.Success) return "";
        var lines = m.Groups[1].Value
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.TrimStart().StartsWith("//") ? l.TrimStart()[2..].TrimStart() : l);
        return string.Join(Environment.NewLine, lines).Trim();
    }

    public static List<YamlSettingField> ParseYamlSettings(string yaml)
    {
        var result = new List<YamlSettingField>();
        if (string.IsNullOrWhiteSpace(yaml)) return result;

        YamlSettingField? current = null;
        bool inOptions = false;

        foreach (var raw in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith('#')) continue;
            int indent = raw.Length - raw.TrimStart().Length;
            var line = raw.Trim();

            if (indent <= 2 && line.StartsWith("- ") && line.Contains(':'))
            {
                if (inOptions && indent > 0 && current != null)
                {
                    var optKv = line[2..].Split(':', 2);
                    current.Options.Add((optKv[0].Trim().Trim('"', '\''), optKv[1].Trim().Trim('"', '\'')));
                    continue;
                }
                inOptions = false;
                var kv = line[2..].Split(':', 2);
                current = new YamlSettingField
                {
                    Key = kv[0].Trim(),
                    DisplayName = kv[0].Trim(),
                    DefaultValue = kv.Length > 1 ? kv[1].Trim().Trim('"', '\'') : ""
                };
                current.FieldType = GuessType(current.DefaultValue);
                result.Add(current);
            }
            else if (indent == 0 && line.Contains(':') && !line.StartsWith('$'))
            {
                inOptions = false;
                var kv = line.Split(':', 2);
                current = new YamlSettingField
                {
                    Key = kv[0].Trim(),
                    DisplayName = kv[0].Trim(),
                    DefaultValue = kv.Length > 1 ? kv[1].Trim().Trim('"', '\'') : ""
                };
                current.FieldType = GuessType(current.DefaultValue);
                result.Add(current);
            }
            else if (current != null)
            {
                if (line.StartsWith("$name:"))
                {
                    inOptions = false;
                    current.DisplayName = line["$name:".Length..].Trim().Trim('"', '\'');
                }
                else if (line.StartsWith("$description:"))
                {
                    inOptions = false;
                    current.Description = line["$description:".Length..].Trim().Trim('"', '\'');
                }
                else if (line.StartsWith("$options:"))
                {
                    inOptions = true;
                    current.FieldType = "select";
                }
                else if (inOptions && line.StartsWith("- ") && line.Contains(':'))
                {
                    var optKv = line[2..].Split(':', 2);
                    current.Options.Add((optKv[0].Trim().Trim('"', '\''), optKv[1].Trim().Trim('"', '\'')));
                }
            }
        }
        return result;
    }

    private static string GuessType(string val)
    {
        if (val.Equals("true", StringComparison.OrdinalIgnoreCase) || val.Equals("false", StringComparison.OrdinalIgnoreCase))
            return "bool";
        if (int.TryParse(val, out _))
            return "int";
        return "string";
    }

    public static CompileModResult CompileModSource(string modId, string sourceCode, string compilerOpts = "")
    {
        Directory.CreateDirectory(ModsCacheDir);
        var outDll = Path.Combine(ModsCacheDir, $"{modId}.dll");
        return WorkshopBridge.CompileModCpp(sourceCode, modId, outDll, compilerOpts);
    }
}
