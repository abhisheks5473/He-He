using System.ComponentModel;
using Saraj.Platform.Security;

namespace Saraj.Platform.Tests;

/// <summary>Uses a throwaway credential name and always removes it; the real key names are never touched.</summary>
public class CredentialStoreTests
{
    [Fact]
    public void Saves_reads_overwrites_and_deletes_a_secret()
    {
        var target = $"Saraj:test-{Guid.NewGuid():N}";
        try
        {
            try
            {
                CredentialStore.Save(target, "  first-value  ");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1312)
            {
                Assert.Skip("No logon session with a credential store (some CI service accounts).");
            }

            Assert.Equal("first-value", CredentialStore.Read(target));

            CredentialStore.Save(target, "second-välue");
            Assert.Equal("second-välue", CredentialStore.Read(target));

            Assert.True(CredentialStore.Delete(target));
            Assert.Null(CredentialStore.Read(target));
            Assert.False(CredentialStore.Delete(target));
        }
        finally
        {
            try
            {
                CredentialStore.Delete(target);
            }
            catch (Win32Exception)
            {
                // Best effort.
            }
        }
    }

    [Fact]
    public void Real_key_names_are_namespaced_under_Saraj()
    {
        Assert.Equal("Saraj:gemini-api-key", CredentialStore.TargetName(SecretKind.GeminiApiKey));
        Assert.Equal("Saraj:anthropic-api-key", CredentialStore.TargetName(SecretKind.AnthropicApiKey));
    }

    [Fact]
    public void Blank_or_oversized_secrets_are_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => CredentialStore.Save("Saraj:test-never-written", "   "));
        Assert.Throws<ArgumentException>(() => CredentialStore.Save("Saraj:test-never-written", new string('x', 3000)));
    }
}
