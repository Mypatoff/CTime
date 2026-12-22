using System;
using System.IO;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>Reads and writes <see cref="GameScreenConfig"/>. The client writes it; the game screen program only reads it.</summary>
public static class GameScreenStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ClubControl", GameScreenConfig.FileName);

    /// <summary>Changes whenever the file does, so a reader knows when to load it again.</summary>
    public static DateTime LastWriteUtc => File.GetLastWriteTimeUtc(FilePath);

    public static GameScreenConfig Load()
    {
        try
        {
            return GameScreenConfig.Parse(File.Exists(FilePath) ? File.ReadAllText(FilePath) : null);
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreenStore.Load", ex);
            return new GameScreenConfig();
        }
    }

    /// <summary>Changes the saved config and writes it only when something is different. False when it could not be saved.</summary>
    public static bool Update(Action<GameScreenConfig> change)
    {
        try
        {
            var config = Load();
            var before = config.ToJson();
            change(config);
            var after = config.ToJson();
            if (after == before)
                return true;

            // Through a second file, so a power cut never leaves half a list.
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath + ".tmp", after);
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreenStore.Update", ex);
            return false;
        }
    }
}
