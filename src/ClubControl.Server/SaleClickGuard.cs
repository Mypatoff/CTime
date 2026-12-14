using System;

namespace ClubControl.Server;

/// <summary>
/// Stops one quick double click on a "Sell" button from recording two sales. The product stays selected after a sale
/// (selling the same thing again is common), so a second click would be a valid second sale. A click is ignored while
/// the previous sale is still being saved, and for a moment after it.
/// </summary>
public sealed class SaleClickGuard
{
    private static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(700);

    private bool _busy;
    private DateTime _lastEndUtc = DateTime.MinValue;

    /// <summary>True when this click may go on. Every true must be followed by <see cref="Exit"/>.</summary>
    public bool TryEnter()
    {
        if (_busy || DateTime.UtcNow - _lastEndUtc < QuietTime)
            return false;

        _busy = true;
        return true;
    }

    public void Exit()
    {
        _busy = false;
        _lastEndUtc = DateTime.UtcNow;
    }
}
