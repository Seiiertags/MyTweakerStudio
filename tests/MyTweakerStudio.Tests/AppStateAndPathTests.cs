using System.IO;
using WinTweakStudio.Services;
using Xunit;

namespace MyTweakerStudio.Tests;

public sealed class AppStateAndPathTests
{
    [Fact]
    public void HashPassword_IsDeterministic_AndHandlesEmptyInput()
    {
        Assert.Equal(string.Empty, AppState.HashPassword(string.Empty));

        var hash1 = AppState.HashPassword("s3cr3t-pass");
        var hash2 = AppState.HashPassword("s3cr3t-pass");
        var other = AppState.HashPassword("different-pass");

        Assert.Equal(64, hash1.Length);
        Assert.Equal(hash1, hash2);
        Assert.NotEqual(hash1, other);
        Assert.Equal(hash1, hash1.ToLowerInvariant());
    }

    [Fact]
    public void CoreBridge_PathsAndResolveMemoryPath_AreValid()
    {
        var defaultPath = CoreBridge.DefaultMemoryPath;
        var portablePath = CoreBridge.PortableMemoryPath;
        var resolved = CoreBridge.ResolveMemoryPath();

        Assert.EndsWith(Path.Combine("MyTweakerStudio", "memory.mts"), defaultPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("memory.mts", Path.GetFileName(portablePath), ignoreCase: true);

        if (File.Exists(portablePath))
        {
            Assert.Equal(portablePath, resolved);
        }
        else
        {
            Assert.Equal(defaultPath, resolved);
        }

        var state = new AppState();
        Assert.Equal(resolved, state.MemoryPath);
    }
}
