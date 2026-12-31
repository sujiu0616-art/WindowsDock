namespace WindowsDock.Core;

/// <summary>Tracks physical presses independently so key repeat cannot toggle a view.</summary>
internal sealed class HotkeyPressState
{
    readonly HashSet<uint> _down = new();

    public bool Press(uint key) => _down.Add(key);

    public void Release(uint key) => _down.Remove(key);
}
