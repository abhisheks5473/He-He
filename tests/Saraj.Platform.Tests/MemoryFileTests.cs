using System.IO;
using System.Security.Cryptography;
using System.Text;
using Saraj.Core.Memory;
using Saraj.Platform.Security;

namespace Saraj.Platform.Tests;

/// <summary>DPAPI and the encrypted memory file, in a throwaway folder.</summary>
public sealed class MemoryFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "saraj-memory-test-" + Guid.NewGuid().ToString("N"));

    public MemoryFileTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string FilePath => Path.Combine(folder, "memory.dat");

    [Fact]
    public void Dpapi_round_trips_and_refuses_another_purpose_or_changed_data()
    {
        var secret = Encoding.UTF8.GetBytes("I prefer dark mode");

        var sealedData = Dpapi.Protect(secret, "test");
        var changed = (byte[])sealedData.Clone();
        changed[^5] ^= 0xFF;

        Assert.Equal(secret, Dpapi.Unprotect(sealedData, "test"));
        Assert.DoesNotContain("dark mode", Encoding.UTF8.GetString(sealedData), StringComparison.Ordinal);
        Assert.Throws<CryptographicException>(() => Dpapi.Unprotect(sealedData, "other"));
        Assert.Throws<CryptographicException>(() => Dpapi.Unprotect(changed, "test"));
    }

    [Fact]
    public void Memory_is_saved_encrypted_and_loads_back()
    {
        var book = new MemoryBook();
        book.Remember("My manager is Priya", DateTimeOffset.Now);

        MemoryFile.Save(book, FilePath);
        var loaded = MemoryFile.Load(FilePath);

        Assert.DoesNotContain("Priya", Encoding.UTF8.GetString(File.ReadAllBytes(FilePath)), StringComparison.Ordinal);
        Assert.Equal("My manager is Priya", Assert.Single(loaded.Entries).Text);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void An_empty_memory_leaves_no_file_and_a_missing_file_is_empty()
    {
        MemoryFile.Save(new MemoryBook(), FilePath);

        Assert.False(File.Exists(FilePath));
        Assert.Empty(MemoryFile.Load(FilePath).Entries);
    }

    [Fact]
    public void An_unreadable_file_is_set_aside_not_lost()
    {
        File.WriteAllBytes(FilePath, [1, 2, 3, 4]);

        var loaded = MemoryFile.Load(FilePath);

        Assert.Empty(loaded.Entries);
        Assert.False(File.Exists(FilePath));
        Assert.True(File.Exists(FilePath + ".unreadable"));
    }
}
