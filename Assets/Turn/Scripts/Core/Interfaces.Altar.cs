using System.Collections.Generic;

namespace Turn.Core
{
    public partial interface ITurnContext { IAltarSystem Altars { get; } }

    public interface IAltarSystem
    {
        IReadOnlyList<AltarEntity> Active { get; }
        AltarEntity Nearest { get; }
        AltarTrialState Trial { get; }
        void SetSpawnRegion(Vec2 min, Vec2 max);
        bool CanInteract(int id, out string reason);
        bool TryInteract(int id);
        void CancelTrial();
        void Tick(float unscaledDt);
        bool ConsumeAutoRollRequest();
        AltarRunState CaptureRunState();
        void RestoreRunState(AltarRunState state);
        float MovementMultiplier { get; }
        bool ReverseMovement { get; }
        bool MovementLocked { get; }
        bool ManualRollLocked { get; }
        float DamageMultiplier(WeaponKind weapon);
        float RollDistanceMultiplier { get; }
        float CooldownMultiplier(WeaponKind weapon);
        float PickupMultiplier { get; }
        float GlobalLifesteal { get; }
        float HitStunFor(int rank);
        bool SuppressPlayerDamage { get; }
        float TrialKnockback { get; }
    }
}
