namespace Eck.Core.Talk;

/// <summary>Ready talks to begin with: their words are to be changed, their structure works in the game as it is.</summary>
public sealed record TalkTemplate(string Key, string Title, string Help, Func<OwnTalk> Make);

public static class TalkTemplates
{
    private static TalkLine Line(int who, string text, string act = "", string cond = "", int next = 0, params TalkLine[] then) =>
        new() { Texts = [new TalkText(who, text)], Do = act, If = cond, Next = next, Then = [.. then] };

    private static string Act(string key, string value = "", string second = "") => TalkScripts.Actions.First(a => a.Key == key).Make(value, second);
    private static string When(string key, string value = "", string second = "") => TalkScripts.Conditions.First(a => a.Key == key).Make(value, second);

    /// <summary>A topic called for by an event of the game: it waits for one call, the words come soon after it.</summary>
    public static TalkTopic OnEvent(string name, params TalkLine[] lines) => new()
    {
        Name = name, Kind = TalkTopicKind.CreatureStarts, Calls = 1, Holds = 11, Delay = 1, Tension = 2, Again = 11, Lines = [.. lines],
    };

    public static IReadOnlyList<TalkTemplate> All { get; } =
    [
        new("plain", "Здоровается и отвечает", "Заговаривает при встрече, потом отвечает на вопросы.", () => new OwnTalk
        {
            Feeling = 50, Greeting = "Приветствие",
            Topics =
            [
                new TalkTopic
                {
                    Name = "Приветствие", Kind = TalkTopicKind.CreatureStarts, X = 40, Y = 40, Links = [2], Lines =
                    [
                        Line(1, "Живой! Вот уж кого не ждал.", then:
                        [
                            Line(2, "Кто ты?", next: 1),
                            Line(2, "Не до разговоров.", then: Line(1, "Как знаешь.")),
                        ]),
                    ],
                },
                new TalkTopic { Name = "Кто ты", X = 340, Y = 40, Lines = [Line(1, "Был стражником. Теперь просто прячусь.")] },
                new TalkTopic { Name = "Выход", Again = 14, X = 40, Y = 180, Lines = [Line(2, "Как отсюда выбраться?", then: Line(1, "По лестнице наверх. Только там мертвецы."))] },
            ],
        }),
        new("companion", "Спутник", "Просится с вами, идёт следом и дерётся на вашей стороне; «Жди здесь» и «Иди за мной» — готовые слова игры.", () => new OwnTalk
        {
            Feeling = 75, Greeting = "Встреча",
            Topics =
            [
                new TalkTopic
                {
                    Name = "Встреча", Kind = TalkTopicKind.CreatureStarts, X = 40, Y = 40, Lines =
                    [
                        Line(1, "Постой! Одному отсюда не выйти.", then:
                        [
                            Line(2, "Пойдём вместе.", then: Line(1, "Иду за тобой.", Act("join"))),
                            Line(2, "Я сам по себе.", then: Line(1, "Передумаешь — я здесь.")),
                        ]),
                    ],
                },
                new TalkTopic
                {
                    Name = "Передумал", Again = 14, X = 40, Y = 180, Lines =
                        [Line(2, "Я передумал. Пойдём.", cond: When("alone"), then: Line(1, "Давно бы так.", Act("join")))],
                },
            ],
        }),
        new("trader", "Торговец", "Здоровается и на «Покажи товар» открывает торговлю. Торговать он должен уметь: галочка «Торгует» в его свойствах.", () => new OwnTalk
        {
            Feeling = 50, Greeting = "Приветствие",
            Topics =
            [
                new TalkTopic
                {
                    Name = "Приветствие", Kind = TalkTopicKind.CreatureStarts, Again = 8, X = 40, Y = 40, Lines = [Line(1, "Подходи, не бойся. У меня найдётся, что тебе нужно.")],
                },
                new TalkTopic { Name = "Товар", Again = 14, X = 40, Y = 180, Lines = [Line(2, "Покажи товар.", Act("trade"))] },
                new TalkTopic { Name = "Откуда товар", Again = 14, X = 340, Y = 180, Lines = [Line(2, "Откуда у тебя всё это?", then: Line(1, "Мёртвым оно ни к чему. А новое приносят каждый день — заглядывай."))] },
            ],
        }),
        new("keeper", "Сторож с условием", "Пропускает того, у кого есть вещь; остальных предупреждает, а настойчивых бьёт.", () => new OwnTalk
        {
            Feeling = 20, Greeting = "Стой", Variables = ["Warned"],
            Topics =
            [
                new TalkTopic
                {
                    Name = "Стой", Kind = TalkTopicKind.CreatureStarts, Tension = 1, Again = 13, X = 40, Y = 40, Links = [2], Lines =
                    [
                        Line(1, "Вижу жетон. Проходи.", cond: When("has", "1DA")),
                        Line(1, "Я предупреждал!", Act("attack"), When("memory", "Warned", "1")),
                        Line(1, "Дальше нельзя. Уходи.", Act("remember", "Warned", "1"), then:
                        [
                            Line(2, "А если я заплачу?", next: 1),
                            Line(2, "Ухожу."),
                            Line(2, "Прочь с дороги!", then: Line(1, "Сам напросился!", Act("attack"))),
                        ]),
                    ],
                },
                new TalkTopic { Name = "Плата", X = 340, Y = 40, Lines = [Line(1, "Мне и потратить-то негде.")] },
            ],
        }),
        new("witness", "Замечает, что происходит", "Говорит, когда вас ранили, вы упали или применили силу у него на глазах.", () => new OwnTalk
        {
            Feeling = 60,
            Topics =
            [
                Place(OnEvent("DamageTaken", new TalkLine { Texts = [new TalkText(1, "Больно, должно быть."), new TalkText(1, "Держись!")] }), 40, 40),
                Place(OnEvent("BadFall", Line(1, "Ты цел?", then: [Line(2, "Цел."), Line(2, "Больно!")])), 40, 180),
                Place(OnEvent("PowerUsed", Line(1, "Так ты колдун!", then: [Line(2, "Немного умею."), Line(2, "Тебе показалось.")])), 340, 40),
            ],
        }),
        new("empty", "Пустой", "Одна тема, которую начинает он сам.", () => new OwnTalk
        {
            Topics = [new TalkTopic { Name = "Тема 1", Kind = TalkTopicKind.CreatureStarts, X = 40, Y = 40, Lines = [Line(1, "…")] }],
        }),
    ];

    private static TalkTopic Place(TalkTopic t, float x, float y)
    {
        (t.X, t.Y) = (x, y);
        return t;
    }
}
