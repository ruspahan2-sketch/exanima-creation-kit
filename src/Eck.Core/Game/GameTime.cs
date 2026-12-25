namespace Eck.Core.Game;

/// <summary>
/// The clock of the game's world (research 0.9.43, code of Exanima.exe V 0.9.5.2g). The world runs in fixed steps:
/// DAT_1002ae740 = 83 a second (the exe only reads it), one step = ROUND(1000 / 83) = 12 ms (FUN_1000832b0); the loop
/// FUN_10008bce0 counts the steps (+0x50) and the clock in milliseconds (+0x54). In a step every character — with its
/// AI — and every moving body (door, lever) acts once (FUN_100080cd0, slots +0x158 and +0xd8).
/// </summary>
public static class GameTime
{
    public const int StepsPerSecond = 83;
    public const int StepMilliseconds = 12;

    /// <summary>A lever's timer is in tenths of a second: timer × 100 is added to the clock in milliseconds (FUN_10014b520).</summary>
    public const double LeverTimerSeconds = 0.1;

    public static double Seconds(double steps) => steps * StepMilliseconds / 1000.0;

    /// <summary>How long a value multiplied by <paramref name="decay"/> every step takes to fall from one value to another, seconds.</summary>
    public static double SecondsToFall(double from, double to, double decay) => from <= to ? 0 : Seconds(Math.Log(to / from) / Math.Log(decay));

    /// <summary>How long it takes to halve, seconds.</summary>
    public static double HalfLife(double decay) => SecondsToFall(2, 1, decay);
}
