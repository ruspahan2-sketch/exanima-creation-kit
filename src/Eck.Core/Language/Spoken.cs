using Eck.Core.Abilities;
using Eck.Core.Rules;
using Eck.Core.Talk;

namespace Eck.Core.Language;

/// <summary>
/// What the kit itself writes into a project — the ready abilities, events and talks an author begins with — in the language of the interface (0.9.60): these
/// words go to the game as they are, nobody turns them there.
/// </summary>
public static class Spoken
{
    private static void Blocks(BlockScript script)
    {
        foreach (var n in script.Nodes)
            if (n.Texts != null)
                foreach (var key in n.Texts.Keys.ToList())
                    n.Texts[key] = Tongue.T(n.Texts[key]);
    }

    public static OwnAbility In(OwnAbility a)
    {
        if (!Tongue.English)
            return a;
        (a.Name, a.Description) = (Tongue.T(a.Name), Tongue.T(a.Description));
        Blocks(a);
        return a;
    }

    public static LevelRule In(LevelRule r)
    {
        if (!Tongue.English)
            return r;
        r.Name = Tongue.T(r.Name);
        if (r.Texts != null)
            foreach (var key in r.Texts.Keys.ToList())
                r.Texts[key] = Tongue.T(r.Texts[key]);
        Blocks(r);
        return r;
    }

    public static OwnTalk In(OwnTalk t)
    {
        if (!Tongue.English)
            return t;
        t.Name = Tongue.T(t.Name);
        // a topic is called by its name in the scripts: the new one goes there too, if it fits (sixteen letters of the game)
        var names = t.Topics.Select(x => (Old: x.Name, New: Tongue.T(x.Name))).Where(n => n.New != n.Old && n.New.Length <= 15).ToList();
        string Script(string s) => names.Aggregate(s, (all, n) => all.Replace("(" + n.Old + ")", "(" + n.New + ")").Replace(", " + n.Old + ",", ", " + n.New + ",").Replace(", " + n.Old + ")", ", " + n.New + ")"));
        if (names.FirstOrDefault(n => n.Old == t.Greeting) is { New: { } greeting })
            t.Greeting = greeting;
        foreach (var topic in t.Topics)
        {
            topic.Name = names.FirstOrDefault(n => n.Old == topic.Name).New ?? topic.Name;
            foreach (var line in topic.AllLines())
            {
                foreach (var x in line.Texts)
                    x.Text = Tongue.T(x.Text);
                (line.Do, line.If) = (Script(line.Do), Script(line.If));
            }
        }
        return t;
    }
}
