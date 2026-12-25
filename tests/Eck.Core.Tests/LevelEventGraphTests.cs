using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The graph of a level's events (ТЗ §11, 0.9.33): boxes, arrows and their columns on every level of the game.</summary>
public sealed class LevelEventGraphTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_level_s_events_become_arrows_in_columns_without_overlaps()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        int levels = 0, events = 0, arrows = 0, back = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            var objects = LevelObjects.Read(file, globals);
            var list = LevelEvents.Of(file, objects, globals);
            var g = LevelEventGraph.Build(list);
            levels++;
            events += list.Count;
            arrows += g.Edges.Count;
            back += g.BackEdges;
            // every event with something to point at is one arrow; the rest are a box of their own
            int pointless = list.Count(e => e.Kind is LevelEventKind.Script or LevelEventKind.Memory or LevelEventKind.Alarm && e.Outcome == null ||
                                            e.Kind == LevelEventKind.Other && e.Outcome == null);
            Assert.Equal(list.Count - pointless, g.Edges.Count);
            Assert.All(g.Edges, e => Assert.True(e.From != e.To && e.From < g.Nodes.Count && e.To < g.Nodes.Count));
            // every object an event names is one box
            var named = list.SelectMany(e => e.Target != null ? new[] { e.Subject, e.Target } : [e.Subject]).Distinct(ReferenceEqualityComparer.Instance).Count();
            Assert.Equal(named, g.Nodes.Count(n => n.Object != null));
            // no two boxes in one place; forward arrows go right
            Assert.Equal(g.Nodes.Count, g.Nodes.Select(n => (n.Column, n.Row)).Distinct().Count());
            Assert.All(g.Nodes, n => Assert.True(n.Column >= 0 && n.Row >= 0));
            int forward = g.Edges.Count(e => g.Nodes[e.To].Column > g.Nodes[e.From].Column);
            Assert.Equal(g.Edges.Count - g.BackEdges, forward);
            if (path.ToString().Contains("exanima01", StringComparison.OrdinalIgnoreCase))
            {
                output.WriteLine($"{path}: событий {list.Count}, коробок {g.Nodes.Count}, стрелок {g.Edges.Count}, столбцов {g.Columns}, строк {g.Rows}");
                foreach (var e in g.Edges.Take(12))
                    output.WriteLine($"  «{g.Nodes[e.From].Title}» —{e.Text}→ «{g.Nodes[e.To].Title}»");
                Assert.Contains(g.Nodes, n => n.Title == "exanima02" && n.Object == null);
                Assert.Contains(g.Nodes, n => n.Title == "Сохранение игры");
                Assert.Contains(g.Nodes, n => n.Role == "ничто не открывает" && n.Title.StartsWith("L132"));
                Assert.Contains(g.Edges, e => e.Text == "отпирает");
                // Graphviz: one line per box and per arrow, the role after \n, not-objects dashed
                var dot = g.ToDot("exanima01");
                Assert.StartsWith("digraph \"exanima01\" {", dot);
                Assert.Equal(g.Edges.Count, dot.Split('\n').Count(l => l.Contains(" -> ")));
                Assert.Contains("[label=\"Сохранение игры\\nконтрольная точка\"", dot);
                Assert.Contains("dashed", dot);
            }
        }
        output.WriteLine($"уровней {levels}, событий {events}, стрелок {arrows}, стрелок назад (петли сигналов) {back}");
        Assert.Equal(29, levels);
        Assert.True(arrows >= 250, $"стрелок {arrows}");
    }

    [Fact]
    public void An_empty_level_is_an_empty_graph()
    {
        var g = LevelEventGraph.Build([]);
        Assert.Empty(g.Nodes);
        Assert.Equal(0, g.Columns);
    }
}
