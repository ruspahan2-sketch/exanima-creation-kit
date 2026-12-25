using Eck.Core.Levels;
using Eck.Core.Motions;

namespace Eck.Core.Tests;

/// <summary>What only the whole kit has: the sounds of water and the movements that may be built into it but not given out as files (THIRD_PARTY.md). The open sources are without them.</summary>
internal static class WholeKit
{
    public static void Require() => Skip.IfNot(WaterMap.HasSounds && MotionEdits.Ready.All(r => MotionEdits.Has(r.Key)), "в исходниках без звуков воды и движений (THIRD_PARTY.md) этого не проверить");
}
