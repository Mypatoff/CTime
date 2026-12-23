using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using ClubControl.Server.Resources;

namespace ClubControl.Server.Windows;

/// <summary>Asks which computers something is for: "Update client" and "Install game helpers" in Settings.</summary>
public partial class ChoosePcsWindow : Window
{
    /// <summary>The ids of the ticked computers; empty until OK.</summary>
    public List<int> ChosenIds { get; private set; } = new();

    public ChoosePcsWindow(IServiceProvider services, string title, string hint, string okText)
    {
        InitializeComponent();
        Title = HeaderText.Text = title;
        HintText.Text = hint;
        OkButton.Content = okText;
        CancelButton.Content = Strings.Get("Cancel");
        PcList.Changed += () => OkButton.IsEnabled = PcList.Checked.Count > 0;
        OkButton.IsEnabled = false;

        Loaded += async (_, _) =>
        {
            PcList.Show(await PcChoice.LoadAsync(services));
            OkButton.IsEnabled = PcList.Checked.Count > 0;
        };
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        ChosenIds = PcList.Checked.Select(c => c.Id).ToList();
        DialogResult = true;
    }
}
