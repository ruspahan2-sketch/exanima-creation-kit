using System.Globalization;

namespace Eck.Core.IO;

/// <summary>
/// The kit's culture: the user's own (Russian dates and numbers), with a plain space between thousands. Russian puts a
/// no-break space there (U+00A0, U+202F in newer .NET) and the game's font that the editor draws with has neither — every
/// "17 870" came out as "17□870". Called once at the start of the editor and of the command line.
/// </summary>
public static class KitCulture
{
    private static readonly string[] NoBreak = ["\u00A0", "\u202F"];

    /// <summary>The user's culture with a plain group separator (unchanged when it already has a printable one).</summary>
    public static CultureInfo Plain(CultureInfo culture)
    {
        var n = culture.NumberFormat;
        if (!NoBreak.Contains(n.NumberGroupSeparator) && !NoBreak.Contains(n.CurrencyGroupSeparator) && !NoBreak.Contains(n.PercentGroupSeparator))
            return culture;
        var plain = (CultureInfo)culture.Clone();
        if (NoBreak.Contains(plain.NumberFormat.NumberGroupSeparator))
            plain.NumberFormat.NumberGroupSeparator = " ";
        if (NoBreak.Contains(plain.NumberFormat.CurrencyGroupSeparator))
            plain.NumberFormat.CurrencyGroupSeparator = " ";
        if (NoBreak.Contains(plain.NumberFormat.PercentGroupSeparator))
            plain.NumberFormat.PercentGroupSeparator = " ";
        return plain;
    }

    /// <summary>Makes <see cref="Plain"/> of the current culture the culture of this thread and of every new one.</summary>
    public static void Use()
    {
        var plain = Plain(CultureInfo.CurrentCulture);
        CultureInfo.DefaultThreadCurrentCulture = plain;
        CultureInfo.CurrentCulture = plain;
    }
}
