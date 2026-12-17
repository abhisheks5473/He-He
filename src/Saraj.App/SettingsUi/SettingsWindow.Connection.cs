using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Saraj.Core.Agent;
using Saraj.Core.Logging;
using Saraj.Platform.Security;

namespace Saraj.App.SettingsUi;

/// <summary>The Connection section: provider, models, and API keys in Windows Credential Manager.</summary>
internal sealed partial class SettingsWindow
{
    private static readonly (ProviderKind Kind, string Label)[] ProviderChoices =
    [
        (ProviderKind.GeminiLive, "Gemini Live: voice and screen, live (recommended)"),
        (ProviderKind.ClaudeTurns, "Claude: typing only, one screenshot per question"),
    ];

    private static readonly (FrameDetail Detail, string Label)[] DetailChoices =
    [
        (FrameDetail.High, "High: reads small text (default)"),
        (FrameDetail.Medium, "Medium"),
        (FrameDetail.Low, "Low: cheapest, for large text only"),
    ];

    private void LoadConnectionSettings()
    {
        var provider = controller.ProviderSettings;
        foreach (var (kind, label) in ProviderChoices)
        {
            ProviderPicker.Items.Add(new ComboBoxItem { Content = label, Tag = kind });
        }

        ProviderPicker.SelectedItem = ProviderPicker.Items.OfType<ComboBoxItem>().First(i => (ProviderKind)i.Tag == provider.Provider);
        foreach (var (detail, label) in DetailChoices)
        {
            DetailPicker.Items.Add(new ComboBoxItem { Content = label, Tag = detail });
        }

        DetailPicker.SelectedItem = DetailPicker.Items.OfType<ComboBoxItem>().First(i => (FrameDetail)i.Tag == provider.FrameDetail);
        ModelSpeedPicker.Items.Add(new ComboBoxItem { Content = "Default", Tag = ModelSpeed.Default });
        ModelSpeedPicker.Items.Add(new ComboBoxItem { Content = "Fastest: same model, quicker replies, a little less detail", Tag = ModelSpeed.Fastest });
        ModelSpeedPicker.SelectedItem = ModelSpeedPicker.Items.OfType<ComboBoxItem>().First(i => (ModelSpeed)i.Tag == provider.Speed);
        LiveModelBox.Text = provider.LiveModel;
        VoiceNameBox.Text = provider.LiveVoice ?? "";
        ClaudeModelBox.Text = provider.ClaudeModel;
        ShowKeyStates();
    }

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e) => ConnectionNote.Text = "";

    private ProviderSettings ReadConnectionForm() => new ProviderSettings
    {
        Provider = ProviderPicker.SelectedItem is ComboBoxItem { Tag: ProviderKind kind } ? kind : ProviderKind.GeminiLive,
        LiveModel = LiveModelBox.Text,
        LiveVoice = VoiceNameBox.Text,
        FrameDetail = DetailPicker.SelectedItem is ComboBoxItem { Tag: FrameDetail detail } ? detail : FrameDetail.High,
        Speed = ModelSpeedPicker.SelectedItem is ComboBoxItem { Tag: ModelSpeed speed } ? speed : ModelSpeed.Default,
        ClaudeModel = ClaudeModelBox.Text,
        CustomInstructions = controller.ProviderSettings.CustomInstructions,
    }.Normalize();

    private async void OnSaveConnection(object sender, RoutedEventArgs e)
    {
        var updated = ReadConnectionForm();
        await controller.UpdateProviderSettingsAsync(updated);
        LiveModelBox.Text = updated.LiveModel;
        VoiceNameBox.Text = updated.LiveVoice ?? "";
        ClaudeModelBox.Text = updated.ClaudeModel;
        ConnectionNote.Text = "Saved. The next question starts a session with these settings.";
    }

    private async void OnTestConnection(object sender, RoutedEventArgs e)
    {
        TestConnectionButton.IsEnabled = false;
        ConnectionNote.Text = "Testing…";
        try
        {
            await controller.UpdateProviderSettingsAsync(ReadConnectionForm());
            var (ok, message) = await controller.Conversation.TestAsync();
            ConnectionNote.Text = (ok ? "✓ " : "") + message;
            Log.Info($"Connection test: {(ok ? "passed" : "failed")}.");
        }
        finally
        {
            TestConnectionButton.IsEnabled = true;
        }
    }

    private void OnSaveGeminiKey(object sender, RoutedEventArgs e) => SaveKey(SecretKind.GeminiApiKey, GeminiKeyBox);

    private void OnSaveClaudeKey(object sender, RoutedEventArgs e) => SaveKey(SecretKind.AnthropicApiKey, ClaudeKeyBox);

    private void OnRemoveGeminiKey(object sender, RoutedEventArgs e) => RemoveKey(SecretKind.GeminiApiKey);

    private void OnRemoveClaudeKey(object sender, RoutedEventArgs e) => RemoveKey(SecretKind.AnthropicApiKey);

    private async void SaveKey(SecretKind kind, PasswordBox box)
    {
        var key = box.Password.Trim();
        box.Clear();
        if (key.Length == 0)
        {
            ConnectionNote.Text = "Paste a key into the box first.";
            return;
        }

        if (key.Any(char.IsWhiteSpace) || key.Length < 20)
        {
            ConnectionNote.Text = "That doesn't look like an API key (it has spaces or is too short). Nothing was saved.";
            return;
        }

        try
        {
            CredentialStore.Save(kind, key);
            Log.Info($"{KeyName(kind)} key saved to Windows Credential Manager.");
            ConnectionNote.Text = $"{KeyName(kind)} key saved. Use Test connection to check it.";
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            Log.Error($"Couldn't save the {KeyName(kind)} key.", ex);
            ConnectionNote.Text = $"Windows didn't save the key: {ex.Message}";
        }

        ShowKeyStates();
        await controller.Conversation.RestartAsync();
    }

    private async void RemoveKey(SecretKind kind)
    {
        try
        {
            var removed = CredentialStore.Delete(kind);
            Log.Info($"{KeyName(kind)} key {(removed ? "removed" : "was not saved")}.");
            ConnectionNote.Text = removed ? $"{KeyName(kind)} key removed from this PC." : $"No {KeyName(kind)} key was saved.";
        }
        catch (Win32Exception ex)
        {
            Log.Error($"Couldn't remove the {KeyName(kind)} key.", ex);
            ConnectionNote.Text = $"Windows didn't remove the key: {ex.Message}";
        }

        ShowKeyStates();
        await controller.Conversation.RestartAsync();
    }

    private void ShowKeyStates()
    {
        GeminiKeyState.Text = KeyState(SecretKind.GeminiApiKey, "Get one at aistudio.google.com. Check Google's terms for how a free-tier key's data may be used.");
        ClaudeKeyState.Text = KeyState(SecretKind.AnthropicApiKey, "Needed only for the Claude provider. Get one in the Anthropic Console.");
    }

    private static string KeyState(SecretKind kind, string hint)
    {
        try
        {
            return CredentialStore.Exists(kind) ? "A key is saved. Paste a new one to replace it." : "No key saved. " + hint;
        }
        catch (Win32Exception ex)
        {
            return $"Couldn't check Windows Credential Manager: {ex.Message}";
        }
    }

    private static string KeyName(SecretKind kind) => kind == SecretKind.GeminiApiKey ? "Gemini" : "Anthropic";
}
