// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using CrosshairOverlay.Models;

namespace CrosshairOverlay.Services;

/// <summary>
/// Pure right-button state machine. Kept separate from timing/Win32 so its edge cases are unit-testable.
/// Hold = hidden while the button is held. Toggle = hidden state flips on each physical press edge.
/// </summary>
public sealed class AdsStateMachine
{
    public AdsMode Mode { get; private set; } = AdsMode.Disabled;
    public bool Hidden { get; private set; }

    private bool _previousDown;

    /// <summary>Changing the mode always resets transient hiding; if the button is already down, that is not a new press.</summary>
    public void SetMode(AdsMode mode, bool buttonDownNow)
    {
        Mode = mode;
        Hidden = false;
        _previousDown = buttonDownNow;
    }

    /// <summary>Feeds one poll result. Returns true when the hidden state changed.</summary>
    public bool Sample(bool down)
    {
        var before = Hidden;
        switch (Mode)
        {
            case AdsMode.Disabled:
                Hidden = false;
                break;
            case AdsMode.Hold:
                Hidden = down;
                break;
            case AdsMode.Toggle:
                if (down && !_previousDown)
                    Hidden = !Hidden;
                break;
        }
        _previousDown = down;
        return Hidden != before;
    }

    public void ResetHidden()
    {
        Hidden = false;
    }
}
