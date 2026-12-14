using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClubControl.Server.Data;
using ClubControl.Server.Resources;
using ClubControl.Server.Services;
using ClubControl.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Windows;

/// <summary>
/// Starts a prepay/postpay session - on one PC, or on several at once as long as they all share
/// the same tariff (SPEC extension: bulk-start, e.g. one group booking several PCs together).
/// </summary>
public partial class StartSessionWindow : Window
{
    private readonly IServiceProvider _services;
    private readonly List<PcRow> _targets;

    public StartSessionWindow(IServiceProvider services, List<PcRow> targets)
    {
        InitializeComponent();
        _services = services;
        _targets = targets;

        Title = Strings.Get("StartSessionTitle");
        TargetText.Text = TargetHeader.Build(targets);
        PrepayMoneyRadio.Content = Strings.Get("PrepayByMoney");
        PostpayRadio.Content = Strings.Get("Postpay");
        NoteLabel.Text = Strings.Get("LabelNote");
        CancelButton.Content = Strings.Get("Cancel");
        StartButton.Content = Strings.Get("ButtonStart");

        // Clicking anywhere on an option (or typing in its box) picks that option.
        MoneyCard.MouseLeftButtonUp += (_, _) => { PrepayMoneyRadio.IsChecked = true; MoneyBox.Focus(); };
        PostpayCard.MouseLeftButtonUp += (_, _) => PostpayRadio.IsChecked = true;
        MoneyBox.GotFocus += (_, _) => PrepayMoneyRadio.IsChecked = true;
        Loaded += (_, _) => MoneyBox.Focus();

        // The picked option is outlined in the accent colour.
        foreach (var radio in new[] { PrepayMoneyRadio, PostpayRadio })
        {
            radio.Checked += (_, _) => UpdateOutlines();
            radio.Unchecked += (_, _) => UpdateOutlines();
        }

        UpdateOutlines();
    }

    private void UpdateOutlines()
    {
        MoneyCard.BorderBrush = OutlineFor(PrepayMoneyRadio);
        PostpayCard.BorderBrush = OutlineFor(PostpayRadio);
    }

    private Brush OutlineFor(RadioButton radio) => (Brush)FindResource(radio.IsChecked == true ? "AccentBrush" : "DividerBrush");

    private async void OnOk(object sender, RoutedEventArgs e)
    {
        using var scope = _services.CreateScope();
        var sessionService = scope.ServiceProvider.GetRequiredService<SessionService>();
        var failures = new List<string>();
        var started = new List<Guid>();

        foreach (var target in _targets)
        {
            try
            {
                if (PrepayMoneyRadio.IsChecked == true)
                    await sessionService.StartPrepayByMoneyAsync(target.MachineGuid, ParseInt(MoneyBox.Text), NoteBox.Text);
                else
                    await sessionService.StartPostpayAsync(target.MachineGuid, NoteBox.Text);

                started.Add(target.MachineGuid);
            }
            catch (Exception ex)
            {
                failures.Add($"{target.Label}: {ex.Message}");
            }
        }

        // A PC that is switched off is woken up now, so the admin does not have to press "Turn on" too.
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            var startedPcs = await db.Pcs.Where(p => started.Contains(p.MachineGuid)).ToListAsync();
            await scope.ServiceProvider.GetRequiredService<PowerService>().WakeForSessionAsync(startedPcs);
        }
        catch (Exception ex)
        {
            // The sessions are already running; only say that the wake-up did not go out.
            failures.Add($"Wake-on-LAN: {ex.Message}");
        }

        if (failures.Count > 0)
            MessageBox.Show(string.Join("\n", failures), Strings.Get("SomeFailedTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);

        if (failures.Count < _targets.Count)
            DialogResult = true;
    }

    /// <summary>"10 000" (typed or pasted with a space or a non-breaking space) counts as 10000, like in the other money boxes.</summary>
    private static int ParseInt(string text) =>
        int.TryParse(text.Replace(" ", "").Replace("\u00A0", ""), out var value) ? value : 0;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
