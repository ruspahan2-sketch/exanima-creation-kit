using System.Text.Json.Serialization;

namespace Eck.Core.Abilities;

/// <summary>What is built of blocks (ТЗ §8.3): an ability, an event of a level. The course goes from <see cref="Start"/> along the arrows.</summary>
public abstract class BlockScript
{
    /// <summary>The first block, 0 — none yet.</summary>
    public int Start { get; set; }
    public List<AbilityNode> Nodes { get; set; } = [];

    /// <summary>What is written at the beginning of the sheet: «начало», the event.</summary>
    [JsonIgnore]
    public virtual string Beginning => "начало";

    /// <summary>What «не на цель» is called: who uses the ability, the player of an event.</summary>
    [JsonIgnore]
    public virtual string Self => "себя";

    public AbilityNode? Node(int id) => id == 0 ? null : Nodes.FirstOrDefault(n => n.Id == id);

    public AbilityNode Add(string kind, float x, float y)
    {
        var block = AbilityBlocks.Find(kind) ?? throw new ArgumentException($"Нет блока «{kind}»");
        var node = new AbilityNode { Id = Nodes.Count == 0 ? 1 : Nodes.Max(n => n.Id) + 1, Kind = kind, X = x, Y = y, OnTarget = block.Key is not ("heal" or "boost" or "focusadd" or "hands" or Motions.MotionEdits.Block) };
        Nodes.Add(node);
        if (Start == 0)
            Start = node.Id;
        return node;
    }

    /// <summary>Takes a block out: what led to it leads where it led.</summary>
    public void Remove(AbilityNode node)
    {
        if (!Nodes.Remove(node))
            return;
        int after = node.Next == node.Id ? 0 : node.Next;
        if (Start == node.Id)
            Start = after;
        foreach (var n in Nodes)
        {
            if (n.Next == node.Id)
                n.Next = after;
            if (n.Other == node.Id)
                n.Other = after;
        }
    }

    protected void CopyNodes(BlockScript to)
    {
        to.Start = Start;
        to.Nodes = Nodes.Select(n => n.Clone()).ToList();
    }
}
