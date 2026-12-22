using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClubControl.Shared;

/// <summary>
/// What the game screen of one PC shows and blocks. The client writes it to %ProgramData%\ClubControl\game-screen.json and the
/// game screen program reads it, so both also know it right after a boot with no server.
/// </summary>
public sealed class GameScreenConfig
{
    public const string FileName = "game-screen.json";

    /// <summary>The shortcuts or programs on the game screen (full paths).</summary>
    public List<string> Games { get; set; } = new();

    /// <summary><see cref="Games"/> was filled from the desktop by the client, not chosen by staff.</summary>
    public bool GamesFromDesktop { get; set; }

    /// <summary>
    /// Staff saved a choice in "Choose games". Until then, and again after saving an empty choice, the game screen follows the
    /// shortcuts on the desktop.
    /// </summary>
    [JsonIgnore]
    public bool IsChosenByStaff => Games.Count > 0 && !GamesFromDesktop;

    /// <summary>Extra program names to close, from the server's Settings ("discord.exe, notepad.exe").</summary>
    public string BlockedProgramsCsv { get; set; } = "";

    public string ClubName { get; set; } = "";

    /// <summary>Shown at the top of the game screen. Null until the server has told this PC its number.</summary>
    public int? PcNumber { get; set; }

    public LockScreenLanguage Language { get; set; } = LockScreenLanguage.English;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Reads the file's text. A missing, empty or damaged file gives an empty config, never an error.</summary>
    public static GameScreenConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new GameScreenConfig();

        try
        {
            var config = JsonSerializer.Deserialize<GameScreenConfig>(json) ?? new GameScreenConfig();
            config.Games = (config.Games ?? new List<string>()).Where(g => !string.IsNullOrWhiteSpace(g)).ToList();
            config.BlockedProgramsCsv ??= "";
            config.ClubName ??= "";
            return config;
        }
        catch (JsonException)
        {
            return new GameScreenConfig();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
