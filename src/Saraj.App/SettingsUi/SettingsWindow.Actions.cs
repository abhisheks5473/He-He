using System.Windows;
using System.Windows.Controls;
using Saraj.Core.Actions;

namespace Saraj.App.SettingsUi;

/// <summary>The Actions section: whether Saraj may act, how fast, and the live model's position convention.</summary>
internal sealed partial class SettingsWindow
{
    private static readonly (ActionSpeed Speed, string Label)[] SpeedChoices =
    [
        (ActionSpeed.Deliberate, "Deliberate: easy to follow"),
        (ActionSpeed.Balanced, "Balanced (default)"),
        (ActionSpeed.Fast, "Fast"),
    ];

    private static readonly (CoordinateSpace Space, string Label)[] PositionChoices =
    [
        (CoordinateSpace.Grid1000, "0–1000 grid over the frame (default)"),
        (CoordinateSpace.FramePixels, "Pixels in the frame"),
    ];

    private void LoadActionSettings()
    {
        var actions = controller.ActionSettings;
        ActionsBox.IsChecked = actions.Enabled;
        AutoResumeBox.IsChecked = actions.AutoResume;
        SecondCheckBox.IsChecked = actions.SecondCheck;
        foreach (var (speed, label) in SpeedChoices)
        {
            SpeedPicker.Items.Add(new ComboBoxItem { Content = label, Tag = speed });
        }

        SpeedPicker.SelectedItem = SpeedPicker.Items.OfType<ComboBoxItem>().First(i => (ActionSpeed)i.Tag == actions.Speed);
        foreach (var (space, label) in PositionChoices)
        {
            PositionsPicker.Items.Add(new ComboBoxItem { Content = label, Tag = space });
        }

        PositionsPicker.SelectedItem = PositionsPicker.Items.OfType<ComboBoxItem>().First(i => (CoordinateSpace)i.Tag == actions.LiveCoordinates);
        PositionsPicker.ToolTip = "How the live model gives screen positions in its tool calls. Change it only if Saraj's clicks land consistently off target.";
    }

    private async void OnSaveActions(object sender, RoutedEventArgs e)
    {
        var updated = new ActionSettings
        {
            Enabled = ActionsBox.IsChecked == true,
            AutoResume = AutoResumeBox.IsChecked == true,
            SecondCheck = SecondCheckBox.IsChecked == true,
            SecondCheckModel = controller.ActionSettings.SecondCheckModel,
            Speed = SpeedPicker.SelectedItem is ComboBoxItem { Tag: ActionSpeed speed } ? speed : ActionSpeed.Balanced,
            LiveCoordinates = PositionsPicker.SelectedItem is ComboBoxItem { Tag: CoordinateSpace space } ? space : CoordinateSpace.Grid1000,
        };
        await controller.UpdateActionSettingsAsync(updated);
        ActionsNote.Text = updated.Enabled
            ? "Saved. Saraj can act from the next question. Use the mouse or keyboard to pause it; Stop or Esc twice ends a task."
            : "Saved. Saraj will only look and talk.";
    }
}
