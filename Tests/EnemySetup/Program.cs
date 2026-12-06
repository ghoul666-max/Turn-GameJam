using Turn.Core;
using Turn.Systems;

internal static class Program
{
    private static int _checks;
    private const float Step = 1f / 120f;

    private static void Main()
    {
        EliteFanAndNormalShot();
        EliteWalkerChargesWithWalkerStats();
        BossScheduleIsTimedAndOnceOnly();
        BossesIgnoreWorldSwitch();
        BossOneHasIndependentRadialAndCharge();
        BossRangeIsNotScaledBySize();
        BossTwoWarnsFiresAndLeavesPoison();
        RageOnlyChangesMovementAndDoesNotStack();
        RageMultipliesChargeSpeed();
        ThirdBossIsStationaryAndHasNoActiveAttack();
        DeathCancelsPendingAttacks();
        EliteLaserIsYellow();
        LegacyConfigMigration();
        Console.WriteLine($"Enemy setup checks passed ({_checks} assertions).");
    }

    private static ITurnContext World(Action<TurnConfig> configure = null)
    {
        var c = new TurnConfig();
        c.Bounds = new BoundsRect(Vec2.Zero, new Vec2(100, 100));
        c.Horde.BaseCount = c.Horde.CountPerWave = 0;
        c.Horde.EliteFromWave = 0;
        c.Horde.FlowPathing = false;
        c.Horde.NormalChaseSpeedMultiplier = 1;
        c.Horde.BossSpawnSeconds = new[] { -1f, -1f, -1f };
        c.Player.MaxHp = 100000;
        c.Player.RegenAmount = 0;
        c.Level.Endless = true;
        c.Environment.MechanicsEnabled = false;
        configure?.Invoke(c);
        var ctx = TurnFactory.Create(c, 951);
        ctx.Session.Start();
        return ctx;
    }

    private static void Tick(ITurnContext ctx, float duration)
    {
        for (float t = 0; t < duration; t += Step) ctx.Monsters.Tick(Step);
    }

    private static void EliteFanAndNormalShot()
    {
        foreach (int rank in new[] { 0, 1 })
        {
            var ctx = World();
            var m = ctx.Monsters.SpawnKind(new Vec2(8, 0), MonsterKind.Spore, rank);
            m.AiTimer = 0;
            ctx.Monsters.Tick(0);
            var shots = ctx.Projectiles.Active;
            Check(shots.Count == (rank == 1 ? 3 : 1), "normal one shot / elite three simultaneous shots");
            foreach (var p in shots)
            {
                Check(Near(p.Damage, 3 * (rank == 1 ? 1.5f : 1f)), "per-bullet damage retains elite multiplier");
                Check(Near(p.Velocity.Magnitude, 3.75f), "bullet speed unchanged");
            }
            if (rank == 1)
            {
                float dot = Dot(shots[0].Velocity.Normalized, shots[1].Velocity.Normalized);
                Check(Near(dot, MathF.Cos(MathF.PI / 12)), "adjacent fan angle is fifteen degrees");
            }
        }
    }

    private static void EliteWalkerChargesWithWalkerStats()
    {
        var ctx = World();
        var m = ctx.Monsters.SpawnKind(new Vec2(4, 0), MonsterKind.Walker, 1);
        Check(Near(m.MaxHp, 150) && Near(m.Radius, .6f), "elite Walker keeps Walker hp and collision");
        m.AiTimer = 0;
        ctx.Monsters.Tick(0);
        Check(m.AiPhase == 1 && Near(m.AiTimer, .8f), "elite Walker winds up using charge parameters");
        Tick(ctx, .4f);
        Check(Near(m.Position.X, 4), "elite Walker stays still while winding up");
        m.Position = new Vec2(.2f, 0);
        float hp = ctx.Player.State.Hp;
        ctx.Monsters.Tick(0);
        Check(Near(hp, ctx.Player.State.Hp), "elite Walker has no ordinary contact during windup");
        m.AiTimer = 0;
        ctx.Monsters.Tick(0);
        Check(Near(hp - ctx.Player.State.Hp, 7.5f), "elite Walker charge uses Walker damage times elite multiplier");
        ctx.Monsters.Tick(0);
        Check(Near(hp - ctx.Player.State.Hp, 7.5f), "same charge cannot hit twice");
    }

    private static void BossScheduleIsTimedAndOnceOnly()
    {
        var ctx = World(c => { c.Horde.BossSpawnSeconds = new[] { 180f, 300f, 480f }; c.Horde.MaxAlive = 0; });
        ctx.Spawner.Tick(0, 179.99f);
        Check(ctx.Monsters.AliveCount == 0, "no Boss before three minutes");
        foreach (var point in new[] { (180f, 1), (300f, 2), (480f, 3) })
        {
            ctx.Spawner.Tick(0, point.Item1);
            Check(ctx.Monsters.AliveCount == point.Item2, "scheduled Boss spawns despite ordinary cap");
            Check(ctx.Monsters.Active.Any(m => m.BossId == point.Item2), "correct Boss identity at schedule");
            ctx.Spawner.Tick(0, point.Item1);
            Check(ctx.Monsters.AliveCount == point.Item2, "time slot cannot spawn twice");
        }
        ctx.Spawner.Tick(0, 2000);
        Check(ctx.Monsters.AliveCount == 3, "no repeating wave Bosses after all three slots");
    }

    private static void BossesIgnoreWorldSwitch()
    {
        var ctx = World();
        var normal = ctx.Monsters.SpawnKind(new Vec2(8, 8), MonsterKind.Walker, 0);
        var bosses = Enumerable.Range(1, 3).Select(i => ctx.Monsters.SpawnBoss(new Vec2(10 + i * 3, 0), i)).ToArray();
        var positions = bosses.Select(m => m.Position).ToArray();
        ctx.Plane.Switch();
        ctx.Monsters.OnPlaneSwitched();
        Check(normal.Form == ctx.Plane.Active, "ordinary enemy changes world");
        for (int i = 0; i < bosses.Length; i++)
        {
            Check(bosses[i].Form != ctx.Plane.Active, "Boss retains its own world identity");
            Check(Vec2.Distance(bosses[i].Position, positions[i]) == 0, "world switch does not shift Boss position");
        }
    }

    private static void BossOneHasIndependentRadialAndCharge()
    {
        var ctx = World();
        var boss = ctx.Monsters.SpawnBoss(new Vec2(8, 0), 1);
        boss.SkillTimer = 0;
        ctx.Monsters.Tick(0);
        Check(ctx.Projectiles.Active.Count == 6, "Boss 1 emits six radial bullets");
        var shots = ctx.Projectiles.Active;
        Check(Near(Dot(shots[0].Velocity.Normalized, shots[1].Velocity.Normalized), .5f), "radial bullets are sixty degrees apart");
        boss.Position = new Vec2(4, 0);
        boss.AiTimer = boss.SkillTimer = 0;
        ctx.Monsters.Tick(0);
        Check(boss.AiPhase == 1 && ctx.Projectiles.Active.Count == 6, "windup defers due radial shot");
        boss.AiTimer = 0;
        ctx.Monsters.Tick(0);
        Check(boss.AiPhase == 2, "Boss 1 enters charge");
        boss.ChargeTravelled = 9;
        ctx.Monsters.Tick(0);
        ctx.Monsters.Tick(0);
        Check(ctx.Projectiles.Active.Count == 12, "one deferred radial volley fires after charge");
        Check(Near(boss.AiTimer, 4), "Boss 1 charge cooldown is four seconds");
    }

    private static void BossRangeIsNotScaledBySize()
    {
        foreach (float scale in new[] { 1f, 2.2f, 4f })
        {
            var ctx = World(c => c.Horde.BossScale = scale);
            var boss = ctx.Monsters.SpawnBoss(new Vec2(6.1f, 0), 1);
            boss.AiTimer = 0;
            ctx.Monsters.Tick(0);
            Check(boss.AiPhase == 0, "larger Boss does not gain trigger distance");
            boss.Position = new Vec2(6, 0);
            ctx.Monsters.Tick(0);
            Check(boss.AiPhase == 1, "charge triggers at fixed six units");
            boss.AiTimer = 0;
            ctx.Monsters.Tick(0);
            Check(Near(boss.Velocity.Magnitude, 7.5f), "larger Boss does not gain charge speed");
            Check(Near(boss.Radius, .4f * scale), "only body hit radius scales with size");
        }
    }

    private static void BossTwoWarnsFiresAndLeavesPoison()
    {
        var ctx = World();
        var boss = ctx.Monsters.SpawnBoss(new Vec2(8, 0), 2);
        int warnings = 0, lasers = 0;
        ctx.Events.Subscribe<LaserAttackWarnedEvent>(e => { warnings++; Check(e.MonsterId == boss.Id, "warning identifies its source"); });
        ctx.Events.Subscribe<LaserFiredEvent>(e => { lasers++; Check(!e.Yellow, "Boss laser retains original color"); });
        boss.AiTimer = 0;
        ctx.Monsters.Tick(0);
        Check(warnings == 1 && boss.AiPhase == 1, "Boss 2 starts laser windup");
        Tick(ctx, 1.51f);
        Check(lasers == 1, "Boss 2 fires after windup");
        ctx.Combat.DamageMonster(boss, 1e8f, DamageSource.Weapon);
        Check(!boss.Alive && ctx.Monsters.Pools.Count == 1, "Boss 2 leaves poison at death, before view animation");
        Check(Near(ctx.Monsters.Pools[0].Duration, 5), "Boss poison duration stays five seconds");
    }

    private static void RageOnlyChangesMovementAndDoesNotStack()
    {
        var ctx = World();
        var m = ctx.Monsters.SpawnKind(new Vec2(12, 0), MonsterKind.Walker, 0);
        ctx.Monsters.Tick(0);
        float speed = m.Velocity.Magnitude;
        float hp = m.Hp, damage = m.DamageScale;
        var one = ctx.Monsters.SpawnBoss(new Vec2(-15, 0), 1);
        Check(!m.Enraged, "Boss 1 does not trigger rage");
        var aura = ctx.Monsters.SpawnBoss(new Vec2(-15, 10), 3);
        ctx.Monsters.Tick(0);
        Check(m.Enraged && Near(m.Velocity.Magnitude, speed * 1.4f), "rage affects first-world movement by 1.4");
        Check(Near(m.Hp, hp) && Near(m.DamageScale, damage), "rage does not change health or damage");
        var second = ctx.Monsters.SpawnBoss(new Vec2(-15, -10), 3);
        ctx.Monsters.Tick(0);
        Check(Near(m.Velocity.Magnitude, speed * 1.4f) && !one.Enraged, "multiple auras do not stack and Bosses are excluded");
        var fresh = ctx.Monsters.SpawnKind(new Vec2(10, 10), MonsterKind.Spore, 1);
        Check(fresh.Enraged, "new elite immediately inherits aura");
        ctx.Plane.Switch(); ctx.Monsters.OnPlaneSwitched(); ctx.Monsters.Tick(0);
        Check(m.Enraged && fresh.Enraged, "rage remains after world switch");
        ctx.Monsters.Despawn(aura);
        Check(m.Enraged, "another living aura maintains rage");
        ctx.Monsters.Despawn(second);
        ctx.Monsters.Tick(0);
        Check(!m.Enraged && Near(m.Velocity.Magnitude, speed), "last aura death immediately restores original speed");
    }

    private static void RageMultipliesChargeSpeed()
    {
        var ctx = World();
        var m = ctx.Monsters.SpawnKind(new Vec2(8, 0), MonsterKind.Charger, 0);
        m.AiPhase = 2; m.AttackDirection = new Vec2(-1, 0);
        ctx.Monsters.Tick(0);
        float speed = m.Velocity.Magnitude;
        ctx.Monsters.SpawnBoss(new Vec2(-15, 15), 3);
        ctx.Monsters.Tick(0);
        Check(Near(m.Velocity.Magnitude, speed * 1.4f), "rage also multiplies non-Boss charge movement");
    }

    private static void ThirdBossIsStationaryAndHasNoActiveAttack()
    {
        var ctx = World();
        var boss = ctx.Monsters.SpawnBoss(new Vec2(8, 0), 3);
        var start = boss.Position;
        ctx.Monsters.SpawnKind(start, MonsterKind.Walker, 0);
        int lasers = 0;
        ctx.Events.Subscribe<LaserFiredEvent>(e => lasers++);
        Tick(ctx, 6);
        Check(Vec2.Distance(boss.Position, start) == 0, "third Boss cannot walk or be separated out of its spawn point");
        Check(ctx.Monsters.Knockback(boss, Vec2.Right, 5) == 0, "stationary aura Boss stays anchored");
        Check(lasers == 0 && ctx.Projectiles.Active.Count == 0 && boss.AiPhase == 0, "third Boss has no active attack");
    }

    private static void DeathCancelsPendingAttacks()
    {
        var ctx = World();
        var m = ctx.Monsters.SpawnKind(new Vec2(8, 0), MonsterKind.Sniper, 0);
        int shots = 0;
        ctx.Events.Subscribe<LaserFiredEvent>(e => shots++);
        m.AiTimer = 0; ctx.Monsters.Tick(0);
        Check(m.AiPhase == 1, "sniper warning started");
        ctx.Combat.DamageMonster(m, 1e8f, DamageSource.Weapon);
        Tick(ctx, 3);
        Check(shots == 0 && m.Velocity.SqrMagnitude == 0 && m.AiPhase == 0, "dead monster cannot finish pending attack");
    }

    private static void EliteLaserIsYellow()
    {
        var ctx = World();
        var m = ctx.Monsters.SpawnKind(new Vec2(8, 0), MonsterKind.Sniper, 1);
        bool yellow = false;
        ctx.Events.Subscribe<LaserFiredEvent>(e => yellow = e.Yellow);
        m.AiTimer = 0; ctx.Monsters.Tick(0); Tick(ctx, 1.51f);
        Check(yellow, "elite laser event requests yellow beam");
    }

    private static float Dot(Vec2 a, Vec2 b) => a.X*b.X+a.Y*b.Y;
    private static void LegacyConfigMigration()
    {
        var c = new HordeConfig { EnemySetupVersion = 0, EnemyDeathSeconds = 0, BossDeathSeconds = 0,
            BossSpawnSeconds = null, EliteVisualScales = null, EliteSporeBulletCount = 0,
            RageSpeedMultiplier = 0, HpPerWave = .37f, SpawnInterval = 4.7f };
        c.UpgradeEnemySetup();
        Check(c.EnemyDeathSeconds == 1 && c.BossDeathSeconds == 3 && c.BossSpawnSeconds[2] == 480, "legacy data gains confirmed schedule and death defaults");
        Check(c.EliteSporeBulletCount == 3 && c.RageSpeedMultiplier == 1.4f, "legacy data gains elite and aura defaults");
        Check(c.HpPerWave == .37f && c.SpawnInterval == 4.7f, "migration preserves existing tuning");
        c.BossDeathSeconds = 5;
        c.UpgradeEnemySetup();
        Check(c.BossDeathSeconds == 5, "migration does not reset newly tuned fields");
    }
    private static bool Near(float a, float b) => MathF.Abs(a-b) < .01f;
    private static void Check(bool condition, string message)
    {
        _checks++;
        if (!condition) throw new Exception("FAILED: " + message);
    }
}
