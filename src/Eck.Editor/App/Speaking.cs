using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using Eck.Core.Language;

namespace Eck.Editor.App;

/// <summary>
/// The language of the interface (0.9.60, the user's point 36). The sources write Russian everywhere; every word on the screen comes to a text block, a piece
/// of one or a window's title in the end — there it is turned into English (<see cref="Tongue"/>), by the property's own «coerce», so what the code has set
/// stays as it was set: bindings go on, and a change of the language asks every text that is on the screen again.
/// </summary>
internal static class Speaking
{
    /// <summary>What has been given a Russian text, and which property of it.</summary>
    private static readonly ConditionalWeakTable<AvaloniaObject, StyledProperty<string?>> Shown = [];

    /// <summary>Every text goes through here (the self-test asks).</summary>
    public static bool Works { get; private set; }

    /// <summary>Once, before the first control is made.</summary>
    public static void Install()
    {
        if (Works)
            return;
        Works = Hook(TextBlock.TextProperty, typeof(TextBlock)) & Hook(Run.TextProperty, typeof(Run)) & Hook(Window.TitleProperty, typeof(Window));
        if (!Works)
            Eck.Core.Diagnostics.Log.Warn("app", "Надписи не перехвачены: другая версия Avalonia, интерфейс останется русским");
        Tongue.Changed += Again;
    }

    private static bool Hook(StyledProperty<string?> property, Type owner)
    {
        // the library asks for this function when a property is made; ours come made, so it is put into the record of the property
        var set = typeof(StyledPropertyMetadata<string?>).GetProperty(nameof(StyledPropertyMetadata<string?>.CoerceValue))?.GetSetMethod(nonPublic: true);
        if (set == null)
            return false;
        var record = property.GetMetadata(owner);
        var before = record.CoerceValue;
        set.Invoke(record, [(Func<AvaloniaObject, string?, string?>)((of, text) =>
        {
            text = before != null ? before(of, text) : text;
            if (text == null || !Tongue.HasRussian(text))
                return text;
            Shown.AddOrUpdate(of, property);
            return Tongue.T(text);
        })]);
        return property.GetMetadata(owner).CoerceValue != null;
    }

    private static void Again()
    {
        foreach (var (of, property) in Shown.ToList())
            of.CoerceValue(property);
        // what is drawn by hand: blocks of scenarios, graphs, the frames of the windows
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            foreach (var w in desktop.Windows)
                foreach (var v in w.GetVisualDescendants().Prepend(w))
                    v.InvalidateVisual();
    }
}
