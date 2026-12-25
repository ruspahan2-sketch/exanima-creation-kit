using System.Globalization;
using Eck.Core.IO;

namespace Eck.Core.Tests;

/// <summary>Numbers in the game's font: a plain space between thousands (<see cref="KitCulture"/>).</summary>
public class KitCultureTests
{
    [Fact]
    public void Russian_thousands_get_a_plain_space()
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        var plain = KitCulture.Plain(ru);
        Assert.Equal("17 870", 17870.ToString("N0", plain));
        Assert.Equal("1 234 567,50", 1234567.5.ToString("N2", plain));
        Assert.DoesNotContain('\u00A0', 17870.ToString("N0", plain));
        Assert.DoesNotContain('\u202F', 17870.ToString("N0", plain));
        // the rest of the culture stays Russian: decimal comma, dates
        Assert.Equal(",", plain.NumberFormat.NumberDecimalSeparator);
        Assert.Equal(ru.DateTimeFormat.ShortDatePattern, plain.DateTimeFormat.ShortDatePattern);
        // a culture with a printable separator is left as it is
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.Same(en, KitCulture.Plain(en));
    }
}
