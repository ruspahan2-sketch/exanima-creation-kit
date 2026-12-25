namespace Eck.Core.Items;

/// <summary>
/// The game's generator of random numbers (its Pascal run-time's): the seed goes x → x · 0x8088405 + 1. Things the game
/// makes "at random" from a stored seed come out the same here.
/// </summary>
public struct GameRandom(uint seed)
{
    private uint _seed = seed;

    /// <summary>0 … 1 (FUN_100017670).</summary>
    public float Next() => (float)(Step() * 2.3283064365386963E-10);

    /// <summary>A draw −1 … 1.</summary>
    public float Signed() => Next() * 2f - 1f;

    /// <summary>A whole number 0 … <paramref name="count"/> − 1.</summary>
    public int Below(int count) => (int)((ulong)Step() * (uint)count >> 32);

    private uint Step() => _seed = unchecked(_seed * 0x8088405u + 1);
}
