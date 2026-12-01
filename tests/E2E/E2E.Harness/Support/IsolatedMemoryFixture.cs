using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace E2E.Harness.Support;

public sealed class IsolatedMemoryFixture : IDisposable
{
    private readonly List<string> _hkcuTreesToDelete = new();
    private readonly List<HkcuValueSnapshot> _hkcuSnapshots = new();
    private bool _disposed;

    public string RunId { get; }
    public string WorkspaceDir { get; }
    public string MemoryPath { get; }
    public string IsolatedHkcuBasePath { get; }

    public IsolatedMemoryFixture(string? prefix = null)
    {
        RunId = Guid.NewGuid().ToString("N");
        var folderName = string.IsNullOrWhiteSpace(prefix)
            ? $"WTS_E2E_{RunId}"
            : $"WTS_E2E_{prefix}_{RunId}";
        WorkspaceDir = Path.Combine(Path.GetTempPath(), folderName);
        Directory.CreateDirectory(WorkspaceDir);
        MemoryPath = Path.Combine(WorkspaceDir, "memory.mts");
        IsolatedHkcuBasePath = $@"Software\MyTweakerStudio_E2E\{RunId}";
        _hkcuTreesToDelete.Add(IsolatedHkcuBasePath);
    }

    public string CreateIsolatedHkcuPath(string? subKeySuffix = null)
    {
        return string.IsNullOrWhiteSpace(subKeySuffix)
            ? IsolatedHkcuBasePath
            : $@"{IsolatedHkcuBasePath}\{subKeySuffix}";
    }

    public void RegisterHkcuTreeForCleanup(string hkcuSubKeyPath)
    {
        if (!_hkcuTreesToDelete.Contains(hkcuSubKeyPath, StringComparer.OrdinalIgnoreCase))
            _hkcuTreesToDelete.Add(hkcuSubKeyPath);
    }

    public void SnapshotHkcuValue(string subKeyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        if (key == null)
        {
            _hkcuSnapshots.Add(new HkcuValueSnapshot(subKeyPath, valueName, false, null, RegistryValueKind.Unknown));
            return;
        }

        var val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (val == null)
        {
            _hkcuSnapshots.Add(new HkcuValueSnapshot(subKeyPath, valueName, false, null, RegistryValueKind.Unknown));
            return;
        }

        var kind = key.GetValueKind(valueName);
        _hkcuSnapshots.Add(new HkcuValueSnapshot(subKeyPath, valueName, true, val, kind));
    }

    public void WriteRaw(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.WriteAllText(MemoryPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public void WriteBytes(byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.WriteAllBytes(MemoryPath, bytes);
    }

    public string ReadRaw() => File.ReadAllText(MemoryPath, Encoding.UTF8);

    public byte[] ReadBytes() => File.ReadAllBytes(MemoryPath);

    public JsonDocument ReadJson() => JsonDocument.Parse(ReadRaw());

    public void SeedEmptyObject() => WriteRaw("{}");

    public void SeedMinimalV3(
        string osDisplay = "Windows 11",
        uint build = 26200,
        bool workshopSeeded = true,
        IEnumerable<string>? favorites = null)
    {
        var payload = new
        {
            schema_version = 3,
            os_display = osDisplay,
            build,
            favorites = favorites?.ToArray() ?? Array.Empty<string>(),
            workshop_seeded = workshopSeeded
        };
        WriteRaw(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string[] ListSiblingFiles()
    {
        if (!Directory.Exists(WorkspaceDir)) return Array.Empty<string>();
        return Directory.GetFiles(WorkspaceDir, "*", SearchOption.TopDirectoryOnly);
    }

    public string[] FindBackupFiles()
    {
        return ListSiblingFiles()
            .Where(path =>
            {
                var name = Path.GetFileName(path);
                return !string.Equals(name, "memory.mts", StringComparison.OrdinalIgnoreCase)
                    && !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    && name.StartsWith("memory", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
    }

    public string[] FindTempFiles()
    {
        return ListSiblingFiles()
            .Where(path => Path.GetFileName(path).EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public static string ProductionMemoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyTweakerStudio",
        "memory.mts");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        for (int i = _hkcuSnapshots.Count - 1; i >= 0; i--)
        {
            var snap = _hkcuSnapshots[i];
            try
            {
                if (!snap.Existed)
                {
                    using var key = Registry.CurrentUser.OpenSubKey(snap.SubKeyPath, writable: true);
                    key?.DeleteValue(snap.ValueName, throwOnMissingValue: false);
                }
                else
                {
                    using var key = Registry.CurrentUser.CreateSubKey(snap.SubKeyPath, writable: true);
                    if (key != null && snap.Value != null)
                        key.SetValue(snap.ValueName, snap.Value, snap.Kind);
                }
            }
            catch
            {
                // Best-effort cleanup on dispose.
            }
        }

        foreach (var tree in _hkcuTreesToDelete)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(tree, throwOnMissingSubKey: false);
            }
            catch
            {
                // Best-effort cleanup on dispose.
            }
        }

        try
        {
            using var parent = Registry.CurrentUser.OpenSubKey(@"Software\MyTweakerStudio_E2E", writable: false);
            if (parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0)
            {
                Registry.CurrentUser.DeleteSubKey(@"Software\MyTweakerStudio_E2E", throwOnMissingSubKey: false);
            }
        }
        catch
        {
            // Best-effort cleanup on dispose.
        }

        if (Directory.Exists(WorkspaceDir))
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Directory.Delete(WorkspaceDir, recursive: true);
                    break;
                }
                catch
                {
                    Thread.Sleep(50);
                }
            }
        }
    }

    private sealed record HkcuValueSnapshot(
        string SubKeyPath,
        string ValueName,
        bool Existed,
        object? Value,
        RegistryValueKind Kind);
}
