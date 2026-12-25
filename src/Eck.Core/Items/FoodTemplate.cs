using Eck.Core.Language;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Items;

/// <summary>Something ready to eat or to drink (0.9.64): a thing of the game's, as an item of the project's own with its own name and what it gives.</summary>
/// <param name="From">The game's thing it looks like (objdb.rdb).</param>
public sealed record FoodTemplate(string Title, string Description, uint From, float Fat, bool Drink)
{
    private const string How = "\r\nСъесть или выпить: двойной щелчок в сумке или перетащить на себя.";

    /// <summary>The game has mugs, jugs, bowls and sacks of provisions, and nothing in them.</summary>
    public static IReadOnlyList<FoodTemplate> All { get; } =
    [
        new("Кружка пива", "Тёмное, густое, с хлебным духом." + How, 568, 6, true),
        new("Бутылка вина", "Терпкое красное вино." + How, 201, 4, true),
        new("Кувшин эля", "Хватит на весь вечер. Или на один присест." + How, 550, 12, true),
        new("Миска каши", "Густая каша с маслом." + How, 161, 8, false),
        new("Мешок припасов", "Хлеб, солонина, сыр: еда на неделю." + How, 970, 25, false),
    ];

    /// <summary>Makes it an item of the project's own; the caller saves the changes.</summary>
    public OwnItem Add(EckProject project, LevelObjects.Globals globals, ItemEdits edits)
    {
        string title = Tongue.T(Title);
        var taken = new HashSet<string>(edits.Items.Select(i => i.Title ?? ""), StringComparer.OrdinalIgnoreCase);
        for (int n = 2; taken.Contains(title); n++)
            title = $"{Tongue.T(Title)} {n}";
        var own = edits.AddOwn(project, globals, From, title);
        edits.SetDescription(own.Id, title, Tongue.T(Description));
        edits.SetFood(own.Id, title, new ItemFood { Fat = Fat, Drink = Drink });
        return own;
    }
}
