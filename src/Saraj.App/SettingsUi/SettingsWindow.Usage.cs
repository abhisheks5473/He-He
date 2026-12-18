using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Saraj.Core.Logging;
using Saraj.Core.Usage;

namespace Saraj.App.SettingsUi;

/// <summary>Usage and budgets: spending so far, budgets, hard cap, reminders, battery saving and the price table.</summary>
internal sealed partial class SettingsWindow
{
    private void LoadUsageSettings()
    {
        var usage = controller.UsageSettings;
        DailyBudgetBox.Text = Dollars(usage.DailyBudget);
        WeeklyBudgetBox.Text = Dollars(usage.WeeklyBudget);
        foreach (var minutes in UsageSettings.ReminderChoices)
        {
            ReminderPicker.Items.Add(new ComboBoxItem
            {
                Content = minutes == 0 ? "Off" : minutes == 30 ? "Every 30 minutes of a session (default)" : $"Every {minutes} minutes of a session",
                Tag = minutes,
            });
        }

        ReminderPicker.SelectedItem = ReminderPicker.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == usage.ReminderMinutes);
        HardCapBox.IsChecked = usage.HardCap;
        SaveBatteryBox.IsChecked = usage.SaveBattery;
        LoadPriceModels(select: controller.ProviderSettings.Provider == Saraj.Core.Agent.ProviderKind.ClaudeTurns ? controller.ProviderSettings.ClaudeModel : controller.ProviderSettings.LiveModel);
        ShowUsageSummary();
        controller.Usage.Ledger.Changed += OnLedgerChanged;
        Closed += (_, _) => controller.Usage.Ledger.Changed -= OnLedgerChanged;
    }

    private void OnLedgerChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ShowUsageSummary);

    private void ShowUsageSummary()
    {
        var now = DateTimeOffset.Now;
        var ledger = controller.Usage.Ledger;
        var rate = controller.Usage.RecentCostPerMinute();
        var parts = new List<string>();
        var standings = controller.Usage.Watcher.Standings(controller.UsageSettings, now, rate);
        parts.Add(Part("Today", ledger.Spent(BudgetPeriod.Day, now), standings.FirstOrDefault(s => s.Period == BudgetPeriod.Day)));
        parts.Add(Part("This week", ledger.Spent(BudgetPeriod.Week, now), standings.FirstOrDefault(s => s.Period == BudgetPeriod.Week)));
        parts.Add(rate is { } perMinute
            ? $"Recent cost: {Money.Format(perMinute)} a minute (about {Money.Format(perMinute * 60)} an hour)"
            : "Recent cost: not enough sessions yet to say");
        if (controller.BatterySaverOn)
        {
            parts.Add(controller.UsageSettings.SaveBattery ? "Battery saver is on: fewer screen frames" : "Battery saver is on");
        }

        UsageSummary.Text = string.Join("\n", parts);

        static string Part(string label, decimal spent, BudgetStanding? standing) => standing is null
            ? $"{label}: {Money.Format(spent)}"
            : $"{label}: {Money.Format(spent)} of {Money.Format(standing.Budget)} ({standing.Percent}%)" +
              (standing.HoursLeft is { } hours ? $", {Money.Hours(hours)} left" : "");
    }

    private void OnSaveUsage(object sender, RoutedEventArgs e)
    {
        if (!TryReadDollars(DailyBudgetBox.Text, out var daily) || !TryReadDollars(WeeklyBudgetBox.Text, out var weekly))
        {
            UsageNote.Text = "Budgets are amounts in dollars, such as 5 or 12.50, or empty for none. Nothing was saved.";
            return;
        }

        var updated = controller.UsageSettings.Copy();
        updated.DailyBudget = daily;
        updated.WeeklyBudget = weekly;
        updated.HardCap = HardCapBox.IsChecked == true;
        updated.SaveBattery = SaveBatteryBox.IsChecked == true;
        updated.ReminderMinutes = ReminderPicker.SelectedItem is ComboBoxItem { Tag: int minutes } ? minutes : 30;
        controller.UpdateUsageSettings(updated);
        DailyBudgetBox.Text = Dollars(controller.UsageSettings.DailyBudget);
        WeeklyBudgetBox.Text = Dollars(controller.UsageSettings.WeeklyBudget);
        UsageNote.Text = "Saved. Budgets apply from the next check, within a minute.";
        ShowUsageSummary();
    }

    private void LoadPriceModels(string? select)
    {
        PriceModelPicker.Items.Clear();
        foreach (var price in controller.UsageSettings.Prices)
        {
            PriceModelPicker.Items.Add(new ComboBoxItem { Content = price.Model, Tag = price.Model });
        }

        PriceModelPicker.SelectedItem = PriceModelPicker.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, select, StringComparison.OrdinalIgnoreCase))
            ?? PriceModelPicker.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private void OnPriceModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PriceModelPicker.SelectedItem is not ComboBoxItem { Tag: string model } || controller.UsageSettings.PriceFor(model) is not { } price)
        {
            return;
        }

        PriceTextIn.Text = Number(price.InputText);
        PriceTextOut.Text = Number(price.OutputText);
        PriceAudioIn.Text = Number(price.InputAudio);
        PriceAudioOut.Text = Number(price.OutputAudio);
        PriceImageIn.Text = Number(price.InputImage);
        PriceCacheRead.Text = Number(price.CacheRead);
        PriceCacheWrite.Text = Number(price.CacheWrite);
        PriceTierNote.Text = price.LongPromptOver is { } over
            ? string.Create(CultureInfo.CurrentCulture, $"Requests with a prompt over {over:N0} tokens cost {price.LongPromptFactor:0.##} times these prices.")
            : "";
        PriceNote.Text = "";
    }

    private void OnSavePrices(object sender, RoutedEventArgs e)
    {
        if (PriceModelPicker.SelectedItem is not ComboBoxItem { Tag: string model })
        {
            return;
        }

        var fields = new[] { PriceTextIn, PriceTextOut, PriceAudioIn, PriceAudioOut, PriceImageIn, PriceCacheRead, PriceCacheWrite };
        var values = new decimal[fields.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            if (!decimal.TryParse(fields[i].Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out values[i]) || values[i] < 0 || values[i] > 10_000)
            {
                PriceNote.Text = "Prices are dollars per million tokens, such as 0.75 or 12 (with a dot for decimals). Nothing was saved.";
                return;
            }
        }

        var updated = controller.UsageSettings.Copy();
        var price = updated.PriceFor(model)!;
        (price.InputText, price.OutputText, price.InputAudio, price.OutputAudio, price.InputImage, price.CacheRead, price.CacheWrite) =
            (values[0], values[1], values[2], values[3], values[4], values[5], values[6]);
        controller.UpdateUsageSettings(updated);
        PriceNote.Text = $"Saved the prices for {model}. They apply to costs from now on.";
    }

    private void OnResetPrices(object sender, RoutedEventArgs e)
    {
        var updated = controller.UsageSettings.Copy();
        updated.Prices = UsageSettings.DefaultPrices();
        controller.UpdateUsageSettings(updated);
        var selected = PriceModelPicker.SelectedItem is ComboBoxItem { Tag: string model } ? model : null;
        LoadPriceModels(selected);
        PriceNote.Text = $"All prices are back to the ones checked on {UsageSettings.PricesCheckedOn}.";
    }

    private void OnClearUsage(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Forget Saraj's record of what you've spent, and its budget notices and answers for this period? Your provider's own usage records aren't affected.",
            "Clear usage history", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            controller.Usage.ClearHistory();
            PriceNote.Text = "Usage history cleared.";
            ShowUsageSummary();
        }
    }

    private void OnOpenLink(object sender, RoutedEventArgs e)
    {
        if (sender is Hyperlink { Tag: string url } && url.StartsWith("https://", StringComparison.Ordinal))
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warn($"Couldn't open a link: {ex.Message}");
            }
        }
    }

    private static string Dollars(decimal? dollars) => dollars is { } value ? value.ToString("0.00", CultureInfo.InvariantCulture) : "";

    private static string Number(decimal value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>Reads "5", "12.50" or "$5"; empty means no budget.</summary>
    private static bool TryReadDollars(string text, out decimal? dollars)
    {
        dollars = null;
        text = text.Trim().TrimStart('$').Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value > 0 && value <= 100_000)
        {
            dollars = value;
            return true;
        }

        return false;
    }
}
