using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media;
using ClubControl.Client.Services;
using ClubControl.Shared;
using ClubControl.Shell.Resources;

namespace ClubControl.Shell.Services;

/// <summary>One icon on the game screen.</summary>
public sealed class GameTile : INotifyPropertyChanged
{
    private readonly string _path;
    private string _caption;

    public GameTile(string path)
    {
        _path = path;
        Name = _caption = GameEntries.NameOf(path);
        Icon = IconLoader.Load(path);
    }

    public string Name { get; }
    public ImageSource? Icon { get; }

    /// <summary>The name, or for a few seconds "Starting...", so the player sees that the double-click worked.</summary>
    public string Caption
    {
        get => _caption;
        private set
        {
            _caption = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Caption)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Starts the game. A second double-click while it is starting does nothing.</summary>
    public async void Start()
    {
        if (Caption != Name)
            return;

        try
        {
            Caption = Strings.Get("Starting");

            var info = new ProcessStartInfo(_path) { UseShellExecute = true };
            // Old games look for their files in the folder they are started in; a shortcut knows its own.
            if (_path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                info.WorkingDirectory = System.IO.Path.GetDirectoryName(_path) ?? "";
            Process.Start(info)?.Dispose();

            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameTile.Start " + Name, ex);
            Caption = Strings.Get("StartFailed");
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(4));
        }

        Caption = Name;
    }
}
