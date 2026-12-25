using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Characters;

/// <summary>
/// A piece of a worn thing: a node of its model for one body part. <see cref="HiddenTriangles"/> — triangles with any of
/// these bits in the sub-chunk 0x3DC3 are left out (the half of the part something above covers).
/// </summary>
public readonly record struct WornPiece(int Item, int Part, int Node, uint HiddenTriangles);

/// <summary>What a dressed body shows: the pieces, which parts of the body itself stay seen, and what happens to the hair.</summary>
public sealed record DressedBody(IReadOnlyList<WornPiece> Pieces, IReadOnlySet<int> HiddenParts, HairUnderHat Hair);

public enum HairUnderHat { Whole, Short, None }

/// <summary>
/// Puts worn things together as the game does (0.9.46) [VERIFIED: code — FUN_1000ea180 the order, FUN_1000e9350 the
/// layers and what covers what, FUN_1000e8b30 / 8730 / 8500 / 8470 the choice of the cut, FUN_1000e9270 the halves,
/// tables at 0x1002b45ec…0x1002b4cec]:
/// <list type="number">
/// <item>things go on from the inner layer outwards;</item>
/// <item>every thing says which bits it covers on each body part under each layer; a piece loses the bits covered by
/// what is above it, unless it has them on an outer layer itself;</item>
/// <item>a model has several cuts side by side, one branch of nodes per cut; a node is named <c>PPVV…</c>: PP — the body
/// part, VV — the bits <i>missing</i> in this piece. The branch whose pieces miss what is covered, and as little else as
/// possible, is taken;</item>
/// <item>parts of the body wholly covered are not drawn; hats leave the hair whole, short or none.</item>
/// </list>
/// </summary>
public static class Wardrobe
{
    private const int Parts = Apparel.BodyParts;

    /// <summary>The body part each part hangs on (0 — none) and the parts that hang on it.</summary>
    private static readonly int[] ParentOf = [0, 0, 1, 2, 3, 1, 5, 6, 1, 8, 9, 9, 11, 12, 9, 14, 15, 13, 16];
    private static readonly int[][] ChildrenOf =
        [[], [2, 5, 8], [3], [4], [], [6], [7], [], [9], [10, 11, 14], [], [12], [13], [17], [15], [16], [18], [], []];

    // a body part is seen when any of these bits is not covered: bit p−1 — the part, bits 20…31 — its other half
    private static readonly uint[] SeenBy =
    [
        0, 0x100001, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x80000080, 0x202500, 0x10000200, 0x400400, 0xC00C00, 0x1801000, 0x2002000,
        0x6006000, 0xC008000, 0x10000, 0x20000,
    ];
    // pieces that make the other half, pieces that make the part, the bit of the other half
    private static readonly uint[] HalfPieces = [0, 2, 0, 0, 0, 0, 0, 0, 2, 1, 0x1C, 2, 2, 2, 2, 2, 2, 0, 0];
    private static readonly uint[] MainPieces = [0, 1, 7, 7, 7, 7, 7, 7, 1, 6, 3, 1, 1, 1, 1, 1, 1, 3, 3];
    private static readonly uint[] HalfBit =
    [
        0, 0x100000, 0, 0, 0, 0, 0, 0, 0x80000000, 0x200000, 0x10000000, 0x400000, 0x800000, 0x1000000, 0x2000000, 0x4000000,
        0x8000000, 0, 0,
    ];
    // which halves a piece can lose: triangles 0x200000 with the first bit covered, 0x400000 with the second
    private static readonly uint[] FirstHalf = [0, 0x1, 0, 0, 0, 0, 0, 0, 0x80, 0x100, 0x200, 0, 0x800, 0x1000, 0, 0x4000, 0x8000, 0, 0];
    private static readonly uint[] SecondHalf =
        [0, 0x100000, 0, 0, 0, 0, 0, 0, 0x80000000, 0x200000, 0x10000000, 0, 0x800000, 0x1000000, 0, 0x4000000, 0x8000000, 0, 0];

    private sealed class Node
    {
        public int Index, Part, Code;
        public Node? Parent;
        public readonly List<Node> Children = new();
    }

    /// <summary>A model's nodes as the assembly sees them: numbers of the names, branches.</summary>
    private static List<Node> Roots(RfcFile model)
    {
        var roots = new List<Node>();
        int first = 0;
        foreach (var chunk in model.Chunks.OfType<RfcNodesChunk>())
        {
            var all = chunk.Nodes.Select((n, i) => new Node { Index = first + i, Part = PartOf(n.Name.Text), Code = CodeOf(n.Name.Text) }).ToList();
            for (int i = 0; i < all.Count; i++)
            {
                int parent = (int)chunk.Nodes[i].Parent - 1;
                if (parent >= 0 && parent < all.Count && parent != i)
                {
                    all[i].Parent = all[parent];
                    all[parent].Children.Add(all[i]);
                }
                else
                {
                    roots.Add(all[i]);
                }
            }
            first += chunk.Nodes.Count;
        }
        return roots;
    }

    /// <summary>The body part of a node's name, 1…18; 19 — none.</summary>
    public static int PartOf(string name)
    {
        int n = BodySkeleton.Number(name);
        return n is >= 1 and <= Parts ? n : Parts + 1;
    }

    /// <summary>The bits missing in a piece: the third and fourth digits of its name as a number.</summary>
    public static int CodeOf(string name) =>
        name.Length >= 4 && char.IsAsciiDigit(name[2]) && char.IsAsciiDigit(name[3]) ? (name[2] - '0') * 10 + (name[3] - '0') : 0;

    /// <summary>
    /// Dresses a body: <paramref name="worn"/> in the order of the record with their models. Things whose model is not
    /// there are left out (as in the game).
    /// </summary>
    public static DressedBody Dress(IReadOnlyList<(Apparel Item, RfcFile Model)> worn)
    {
        var pieces = new List<WornPiece>();
        // from the inner layer outwards, things of one layer in the order they were put on
        var order = Enumerable.Range(0, worn.Count).OrderBy(i => worn[i].Item.Layer).ToList();
        var covered = new ulong[Parts + 1];
        foreach (var (item, _) in worn)
            for (int p = 1; p <= Parts; p++)
                covered[p] |= item.Covers[p];

        foreach (int k in order)
        {
            var item = worn[k].Item;
            var roots = Roots(worn[k].Model);
            uint there = 0;
            void Look(Node n)
            {
                if (n.Part <= Parts)
                    there |= 1u << (n.Part - 1);
                n.Children.ForEach(Look);
            }
            roots.ForEach(Look);

            var hidden = new uint[Parts + 1];
            var own = new uint[Parts + 1];
            uint gone = 0;
            for (int p = 1; p <= Parts; p++)
            {
                uint outer = 0;
                for (int layer = Apparel.LayerCount - 1; layer >= 0; layer--)
                {
                    for (int above = layer + 1; above < Apparel.LayerCount; above++)
                    {
                        uint cover = (uint)(covered[p] >> (8 * above)) & 0xFF;
                        hidden[p] |= ~outer & cover & 0xFF;
                        if ((cover & 0x80) != 0 && (MainPieces[p] & outer) == 0)
                            gone |= 1u << (p - 1);
                        if ((cover & 0x40) != 0 && (HalfPieces[p] & outer) == 0)
                            gone |= HalfBit[p];
                    }
                    outer |= (uint)(item.Pieces[p] >> (8 * layer)) & 0xFF;
                }
                if ((MainPieces[p] & outer) == 0)
                    gone |= 1u << (p - 1);
                if ((HalfPieces[p] & outer) == 0)
                    gone |= HalfBit[p];
                if ((there & (1u << (p - 1))) != 0)
                    own[p] = outer;
            }
            uint seen = ~gone;
            var chosen = new Cutter(roots, hidden, own, seen).Choose();
            for (int p = 1; p <= Parts; p++)
            {
                if (chosen[p] is not { } node || (SeenBy[p] & seen) == 0)
                    continue;
                uint without = (SecondHalf[p] & seen) == 0 ? 0x400000u : (FirstHalf[p] & seen) == 0 ? 0x200000u : 0u;
                pieces.Add(new WornPiece(k, p, node.Index, without));
            }
        }

        uint skinGone = 0;
        for (int p = 1; p <= Parts; p++)
        {
            if ((covered[p] & 0x80) != 0)
                skinGone |= 1u << (p - 1);
            if ((covered[p] & 0x40) != 0)
                skinGone |= HalfBit[p];
        }
        var hiddenParts = Enumerable.Range(1, Parts).Where(p => (SeenBy[p] & ~skinGone) == 0).ToHashSet();
        ulong head = covered[HairLook.HeadBone];
        var hair = (head & 2) != 0 ? HairUnderHat.None : (head & 1) != 0 ? HairUnderHat.Short : HairUnderHat.Whole;
        return new DressedBody(pieces, hiddenParts, hair);
    }

    /// <summary>Chooses the nodes of one model, one per body part.</summary>
    private sealed class Cutter(List<Node> roots, uint[] hidden, uint[] own, uint seen)
    {
        private sealed class Set
        {
            public readonly Node?[] Nodes = new Node?[Parts + 1];
            public int Score;
        }

        private readonly Node?[] _chosen = new Node?[Parts + 1];

        public Node?[] Choose()
        {
            if (own[1] != 0)
                Start(1);
            Descend(1);
            return _chosen;
        }

        /// <summary>Parts below that the thing covers but that hang on nothing of it (gloves, boots) start branches of their own.</summary>
        private void Descend(int part)
        {
            foreach (int child in ChildrenOf[part])
            {
                if (own[part] == 0 && own[child] != 0)
                    Start(child);
                Descend(child);
            }
        }

        /// <summary>16, less 8 for each missing piece that nothing covers, and one more for each missing piece that is covered.</summary>
        private int Score(Node node, int part)
        {
            uint code = (uint)node.Code & 0x1F;
            return 16 - 8 * BitOperations.PopCount(~hidden[part] & code) + BitOperations.PopCount(hidden[part] & code);
        }

        private void Start(int part)
        {
            var sets = new List<Set>();
            int best = int.MinValue;
            foreach (var root in roots)
            {
                var stack = new Stack<Node>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n.Part == part)
                    {
                        int score = Score(n, part);
                        if (score < best)
                            continue;
                        if (score > best)
                            sets.Clear();
                        best = score;
                        var set = new Set { Score = score };
                        set.Nodes[part] = n;
                        sets.Add(set);
                    }
                    else
                    {
                        n.Children.ForEach(stack.Push);
                    }
                }
            }
            if (sets.Count == 0)
                return;
            foreach (int child in ChildrenOf[part])
                if (own[child] != 0)
                    Extend(sets, child, ref best);
            var taken = sets[0];
            for (int p = 1; p <= Parts; p++)
                if (taken.Nodes[p] is { } node && (SeenBy[p] & seen) != 0)
                    _chosen[p] = node;
        }

        /// <summary>Every branch still in the running gets its best node for the part; the worse branches drop out.</summary>
        private void Extend(List<Set> sets, int part, ref int best)
        {
            int parent = ParentOf[part];
            foreach (var set in sets)
            {
                if (set.Nodes[parent] is not { } above)
                    continue;
                Node? node = null;
                int score = -0x40;
                bool any = false;
                foreach (var n in above.Children.Where(n => n.Part == part))
                {
                    any = true;
                    if (Score(n, part) is var s && s > score)
                        (node, score) = (n, s);
                }
                if (!any && Elsewhere(part, parent, above.Code) is { } other)
                    (node, score) = (other, Score(other, part));
                if (node == null)
                    continue;
                set.Nodes[part] = node;
                set.Score += score;
                best = Math.Max(best, set.Score);
            }
            // the game keeps the first set when all fell below the best before them
            int keep = best;
            var first = sets[0];
            for (int i = 0; i < sets.Count;)
            {
                if (sets[i].Score >= keep)
                {
                    i++;
                    continue;
                }
                sets[i] = sets[^1];
                sets.RemoveAt(sets.Count - 1);
            }
            if (sets.Count == 0)
                sets.Add(first);
            if (sets[0].Nodes[part] == null)
                return;
            for (int i = 1; i < sets.Count;)
            {
                if (sets[i].Nodes[part] != null)
                {
                    i++;
                    continue;
                }
                sets[i] = sets[^1];
                sets.RemoveAt(sets.Count - 1);
            }
            foreach (int child in ChildrenOf[part])
                if (own[child] != 0)
                    Extend(sets, child, ref best);
        }

        /// <summary>The part's best node under another branch's piece like the one above it.</summary>
        private Node? Elsewhere(int part, int parent, int code)
        {
            Node? found = null;
            int score = -0x40;
            foreach (var root in roots)
            {
                var stack = new Stack<Node>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n.Part == parent)
                    {
                        if (n.Code != code)
                            break;
                        foreach (var c in n.Children.Where(c => c.Part == part))
                            if (Score(c, part) is var s && s > score)
                                (found, score) = (c, s);
                    }
                    else
                    {
                        n.Children.ForEach(stack.Push);
                    }
                }
            }
            return found;
        }
    }
}
