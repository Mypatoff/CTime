namespace ClubControl.Shared;

/// <summary>
/// Windows sends a held-down key again and again. For the staff hotkey (Ctrl+Shift+F12) that matters: the first press closes
/// Repair and locks the PC, and a repeat of the same press would open the unlock prompt right after it. This tells the two
/// apart by time: a press that follows the previous one closely is the same press, still held.
/// </summary>
public sealed class HotkeyRepeatFilter
{
    /// <summary>Windows starts repeating a held key after at most 1 second (its slowest setting), then many times a second.</summary>
    public const long SamePressMilliseconds = 1200;

    private long? _lastMilliseconds;

    /// <param name="nowMilliseconds">A clock that never goes back (Environment.TickCount64).</param>
    /// <returns>True for a new press, false for a repeat of the one before.</returns>
    public bool IsNewPress(long nowMilliseconds)
    {
        var isNew = _lastMilliseconds is not { } last || nowMilliseconds - last >= SamePressMilliseconds;
        _lastMilliseconds = nowMilliseconds; // also for a repeat: a key held for a long time stays one press
        return isNew;
    }
}
