using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClubControl.Server.Data;
using ClubControl.Server.Hubs;
using ClubControl.Server.Resources;
using ClubControl.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Windows;

/// <summary>One computer that can be ticked in a <see cref="PcChecklist"/>.</summary>
public sealed class PcChoice : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public required int Id { get; init; }
    public required Guid MachineGuid { get; init; }
    public required string Label { get; init; }
    public required bool IsOnline { get; init; }

    /// <summary>Shown grey on the right: its client version, or that it is off.</summary>
    public required string Note { get; init; }

    private bool _isChecked = true;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }

    /// <summary>The club's own gaming PCs that have a client and were set up with a number, by number.</summary>
    public static async Task<List<PcChoice>> LoadAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var pcs = await scope.ServiceProvider.GetRequiredService<ClubDbContext>().Pcs.AsNoTracking()
            .Where(p => p.Enabled && !p.IsManual && p.Kind == ResourceKind.Computer && p.AuthTokenHash != null)
            .OrderBy(p => p.Number).ToListAsync();

        return pcs.Select(pc =>
        {
            var version = ClubHub.GetClientVersion(pc.MachineGuid).Split('+')[0];
            return new PcChoice
            {
                Id = pc.Id, MachineGuid = pc.MachineGuid, IsOnline = pc.IsOnline,
                Label = Strings.ResourceLabel(pc.Kind, pc.Name, pc.Number),
                Note = !pc.IsOnline ? Strings.Get("GameRowPcOff") : version == "" ? "" : "v" + version,
            };
        }).ToList();
    }
}

/// <summary>A list of computers with a tick for each and one for all of them.</summary>
public partial class PcChecklist : UserControl
{
    private List<PcChoice> _choices = new();

    /// <summary>The user ticked or unticked something.</summary>
    public event Action? Changed;

    public PcChecklist() => InitializeComponent();

    public List<PcChoice> Checked => _choices.Where(c => c.IsChecked).ToList();

    public void Show(List<PcChoice> choices)
    {
        _choices = choices;
        PcItems.ItemsSource = choices;
        AllCheck.Content = Strings.Get("PcChecklistAll");
        UpdateAll();
    }

    private void UpdateAll() => AllCheck.IsChecked = _choices.Count > 0 && _choices.All(c => c.IsChecked);

    private void OnAll(object sender, RoutedEventArgs e)
    {
        foreach (var choice in _choices)
            choice.IsChecked = AllCheck.IsChecked == true;
        Changed?.Invoke();
    }

    private void OnOne(object sender, RoutedEventArgs e)
    {
        UpdateAll();
        Changed?.Invoke();
    }
}
