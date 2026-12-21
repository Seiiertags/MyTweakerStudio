using System.IO;
using System.Security.Cryptography;

namespace WinTweakStudio.Services;

internal static class EmbeddedFile
{
    public static void Ensure(string path, byte[] expected)
    {
        var hash = SHA256.HashData(expected);
        if (File.Exists(path))
        {
            using var existing = File.OpenRead(path);
            if (CryptographicOperations.FixedTimeEquals(SHA256.HashData(existing), hash)) return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(expected);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
