namespace Turn.Core
{
    public struct AltarSpawnedEvent { public int AltarId; public AltarKind Kind; public Vec2 Position; }
    public struct AltarTrialStartedEvent { public int AltarId; public AltarKind Kind; }
    public struct AltarTrialFailedEvent { public int AltarId; public AltarKind Kind; }
    public struct AltarRewardGrantedEvent { public int AltarId; public AltarKind Kind; }
    public struct AltarRemovedEvent { public int AltarId; public AltarKind Kind; }
}
