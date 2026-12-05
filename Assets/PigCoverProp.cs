using UnityEngine;

/// <summary>Generation-time identity retained with colliders after visual batching; no per-frame behavior.</summary>
public sealed class PigCoverProp : MonoBehaviour
{
    public enum PropType { RockCluster, Hedge, Fence, Ruin, FallenLog, StoneWall, HayBales, Crates, Watchtower, HillRuins, RockLedge }
    public PropType type;
}
