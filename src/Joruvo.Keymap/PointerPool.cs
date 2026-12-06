namespace Joruvo.Keymap;

/// <summary>
/// Allocates scrcpy touch pointer ids 0–9 for keymap actions. One pointer may be reserved for the
/// mouse-look finger; actions can request an explicit id or let the pool pick the lowest free one.
/// </summary>
public sealed class PointerPool
{
    public const int MaxPointers = 10;

    private readonly bool[] _used = new bool[MaxPointers];

    public PointerPool(int reserved = -1)
    {
        if (reserved is >= 0 and < MaxPointers)
        {
            _used[reserved] = true;
            Reserved = reserved;
        }
    }

    /// <summary>The reserved pointer, or -1 when the profile has no mouse look.</summary>
    public int Reserved { get; } = -1;

    /// <summary>Number of action pointers currently allocated (the reserved look pointer is excluded).</summary>
    public int ActiveCount { get; private set; }

    public bool IsUsed(int pointer) => pointer is >= 0 and < MaxPointers && _used[pointer];

    /// <summary>Acquire <paramref name="preferred"/> or the lowest free pointer. Returns false when none is free.</summary>
    public bool TryAcquire(int preferred, out int pointer)
    {
        if (preferred >= 0)
        {
            if (preferred >= MaxPointers || _used[preferred])
            {
                pointer = -1;
                return false;
            }

            _used[preferred] = true;
            ActiveCount++;
            pointer = preferred;
            return true;
        }

        for (var i = 0; i < MaxPointers; i++)
        {
            if (_used[i])
            {
                continue;
            }

            _used[i] = true;
            ActiveCount++;
            pointer = i;
            return true;
        }

        pointer = -1;
        return false;
    }

    public void Release(int pointer)
    {
        if (pointer is < 0 or >= MaxPointers || !_used[pointer] || pointer == Reserved)
        {
            return;
        }

        _used[pointer] = false;
        ActiveCount = Math.Max(0, ActiveCount - 1);
    }

    /// <summary>Frees every action pointer, keeping the reserved look pointer.</summary>
    public void ReleaseAll()
    {
        for (var i = 0; i < MaxPointers; i++)
        {
            if (i != Reserved)
            {
                _used[i] = false;
            }
        }

        ActiveCount = 0;
    }
}
