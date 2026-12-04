using System;

namespace Turn.Core
{
    public enum AltarKind { ReverseMovement = 1, RollOnly = 2, AutoRoll = 3, MovingCircle = 4, NoKill = 5, WeaponExchange = 6, HealthSacrifice = 7 }

    [Serializable]
    public sealed class AltarConfig
    {
        public bool Enabled = true;
        public float SpawnInterval = 120f;
        public int MaxAltars = 2;
        public float SpawnDistance = 6f;
        public float SpawnClearance = 0.6f;
        public int SpawnAttempts = 32;
        public float InteractRadius = 1.5f;   // 12/03：祭坛放大 1.5 倍，交互判定同步（原 1）
        public float ReverseDuration = 15f, RollOnlyDuration = 15f, AutoRollDuration = 20f, NoKillDuration = 20f;
        public float AutoRollInterval = 3.5f;
        public float CircleRadius = 5f, CircleSpeed = 1f, CircleWanderRadius = 6f;
        public float CircleRequiredProgress = 15f, CircleGainPerSecond = 1f, CircleLossPerSecond = 1f;
        public float ReverseMoveBonus = 0.1f, ReverseDamageBonus = 0.15f;
        public float RollOnlyMoveBonus = 0.18f, RollOnlyDistanceBonus = 0.4f, RollOnlyLifestealBonus = 0.05f;
        public float AutoRollCooldownReduction = 0.2f;
        public float CirclePickupBonus = 1f;
        public float NoKillKnockback = 3f, NoKillStun = 0.5f, NoKillBossStun = 0.1f;
        public float ExchangeDamageBonus = 0.2f, ExchangeCooldownReduction = 0.15f;
        public float SacrificeMaxHp = 10f, SacrificeMoveBonus = 0.5f, MinimumMaxHp = 1f;
        public float MaxCooldownReduction = 0.8f;
    }

    /// <summary>所有字段仅AltarSystem写入，其他系统和View只读。</summary>
    public sealed class AltarEntity
    {
        public int Id;
        public AltarKind Kind;
        public Vec2 Position;
        public bool Alive = true;
    }

    /// <summary>所有字段仅AltarSystem写入；MovingCircle没有总限时，TimeLeft=-1。</summary>
    public sealed class AltarTrialState
    {
        public int AltarId;
        public AltarKind Kind;
        public float TimeLeft;
        public float Progress;
        public Vec2 CirclePosition;
    }

    /// <summary>本局累计状态。AltarSystem写入；Capture/Restore均深拷贝，跨关不携带试炼。</summary>
    [Serializable]
    public sealed class AltarRunState
    {
        public float SpawnClock;
        public bool[] SeenKinds = new bool[7];
        public float MoveBonus, DamageBonus, RollDistanceBonus, CooldownReduction, PickupBonus, GlobalLifesteal;
        public int HitStunRewards;
        public float TotalMaxHpSacrificed;
        public float[] WeaponDamageBonuses = new float[WeaponKinds.Count];
        public float[] WeaponCooldownReductions = new float[WeaponKinds.Count];
        public AltarRunState Clone()
        {
            var copy = (AltarRunState)MemberwiseClone();
            copy.SeenKinds = SeenKinds == null ? new bool[7] : (bool[])SeenKinds.Clone();
            copy.WeaponDamageBonuses = WeaponDamageBonuses == null ? new float[WeaponKinds.Count] : (float[])WeaponDamageBonuses.Clone();
            copy.WeaponCooldownReductions = WeaponCooldownReductions == null ? new float[WeaponKinds.Count] : (float[])WeaponCooldownReductions.Clone();
            return copy;
        }
    }

    public sealed partial class TurnConfig
    {
        public AltarConfig Altar = new AltarConfig();
    }
}
