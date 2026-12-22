using System;
using System.Windows;
using ClubControl.Client.Resources;

namespace ClubControl.Client.Windows;

/// <summary>A yes/no question in the client's own look. Not modal: commands from the server keep working while it is open.</summary>
public partial class ConfirmWindow : Window
{
    /// <summary>Raised once when staff agreed. The owner closes this window.</summary>
    public event Action? Confirmed;

    public ConfirmWindow(string title, string message, string okText)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        OkButton.Content = okText;
        CancelButton.Content = Strings.Get("Cancel");
    }

    private void OnOk(object sender, RoutedEventArgs e) => Confirmed?.Invoke();

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
