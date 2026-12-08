using System;
using Turn.Core;
using Turn.Monsters;
using Turn.Systems;

/// <summary>程序B：五种怪物、波次成长 / 解锁、精英、边缘刷新的纯模拟回归测试（新策划案 11/24）。运行：dotnet run。</summary>
internal static class Program
{
    private const float Step = 1f / 60f;

    private static void Main()
    {
        WaveScalingFromDebut();
        DebutGatesSpawnPool();
        WalkerContactCap();
        SporeHoldsStillAndFiresInRange();
        ChargerChargesAndHits();
        RotterLeavesPool();
        SniperLaser();
        EdgeSpawnAndElites();
        MeleeWalksAroundObstacle();
        MeleeEscapesPocket();
        MeleeFlankSpread();
        RangedChaseAndContact();
        RangedFireRangeGate();
        RangedContactDamageMatchesNormal();
        SporeDoesNotFireInMelee();
        Console.WriteLine($"Monster checks passed ({_checks} assertions).");
    }

    private static void RunMonsters(ITurnContext ctx, float seconds)
    {
        int steps = (int)MathF.Round(seconds / Step);
        for (int i = 0; i < steps; i++)
        {
            ctx.Player.Tick(Step);
            ctx.Monsters.Tick(Step);
            ctx.Projectiles.Tick(Step);
        }
    }

    private static void WaveScalingFromDebut()
    {
        var ctx = World(c => c.Level.WaveSeconds = .5f);
        Check(Near(Spawn(ctx, new Vec2(8f, 0f)).MaxHp, 30f), "walker 30 hp at wave 1");
        for (int i = 0; i < 63; i++) ctx.Session.Tick(Step);
        Check(ctx.Session.Wave == 3, "wave 3");
        MonsterEntity walker = Spawn(ctx, new Vec2(8f, 0f));
        Check(Near(walker.MaxHp, 36f) && Near(walker.DamageScale, 1.1f), "+10% hp / +5% damage per wave");
        Check(Near(Spawn(ctx, new Vec2(8f, 2f), MonsterKind.Spore).MaxHp, 50f), "spore 50 hp at its debut wave 3");
    }

    private static void DebutGatesSpawnPool()
    {
        var horde = new HordeConfig();
        var random = new Random(5);
        for (int i = 0; i < 200; i++) Check(MonsterSpawnPool.Pick(horde, 1, random) == MonsterKind.Walker, "wave 1: walkers only");
        bool sniper = false, charger = false;
        for (int i = 0; i < 2000; i++)
        {
            MonsterKind k = MonsterSpawnPool.Pick(horde, 10, random);
            sniper |= k == MonsterKind.Sniper;
            charger |= k == MonsterKind.Charger;
        }
        Check(sniper && charger, "wave 10: all five unlocked");
        for (int i = 0; i < 500; i++) Check(MonsterSpawnPool.Pick(horde, 6, random) != MonsterKind.Sniper, "sniper locked before wave 10");
    }

    private static void WalkerContactCap()
    {
        var ctx = World();
        Spawn(ctx, new Vec2(.2f, 0f));
        int hits = 0;
        ctx.Events.Subscribe<PlayerDamagedEvent>(e => hits++);
        RunMonsters(ctx, .45f);
        Check(hits == 1, "at most one contact hit per 0.5 s");
        RunMonsters(ctx, .7f);
        Check(hits == 3 && Near(ctx.Player.State.Hp, 5f), "3 contact hits of 5 from 20 hp");
    }

    /// <summary>12/03：弹幕孢每次只发 1 枚，且站在开火范围内才发。</summary>
    private static void SporeHoldsStillAndFiresInRange()
    {
        var ctx = World();
        MonsterEntity spore = Spawn(ctx, new Vec2(6f, 0f), MonsterKind.Spore);
        spore.AiTimer = .5f;
        int lastId = 0, shots = 0;
        for (int i = 0; i < 60 * 5; i++)
        {
            RunMonsters(ctx, Step);
            int fresh = 0;
            var list = ctx.Projectiles.Active;
            int maxId = lastId;
            for (int k = 0; k < list.Count; k++)
            {
                if (list[k].Id <= lastId) continue;
                fresh++;
                if (list[k].Id > maxId) maxId = list[k].Id;
            }
            if (fresh > 0) { Check(fresh == 1, "spore fires a single bullet"); shots++; }
            lastId = maxId;
        }
        Check(shots == 2, "one bullet at 0.5 s and 3.5 s");
    }

    private static void ChargerChargesAndHits()
    {
        var ctx = World();
        MonsterEntity c = Spawn(ctx, new Vec2(4f, 0f), MonsterKind.Charger);
        bool windup = false;
        float hp = ctx.Player.State.Hp;
        for (int i = 0; i < 240 && Near(ctx.Player.State.Hp, hp); i++)
        {
            RunMonsters(ctx, Step);
            windup |= c.AiPhase == 1;
        }
        Check(windup, "charger winds up before charging");
        Check(Near(hp - ctx.Player.State.Hp, 15f), "charge hits for 15");
    }

    private static void RotterLeavesPool()
    {
        // 纯模拟测试显式提供轮廓；实际游戏由 ConfigReader 从 Sprite 读取。
        var ctx = World(c => c.PoisonPoolFootprints = new[] { new PoisonPoolFootprint(new[] {
            new[] { new Vec2(-.5f, -.2f), new Vec2(.5f, -.2f), new Vec2(.5f, .2f), new Vec2(-.5f, .2f) }
        }) });
        MonsterEntity r = Spawn(ctx, new Vec2(.5f, 0f), MonsterKind.Rotter);
        ctx.Combat.DamageMonster(r, 1000f, DamageSource.Weapon);
        Check(ctx.Monsters.Pools.Count == 1, "rotter leaves a poison pool");
        Check(Near(ctx.Monsters.Pools[0].Radius, 1.5f), "pool radius 1.5 (60 px)");
        float hp = ctx.Player.State.Hp;
        RunMonsters(ctx, 1.1f);
        Check(Near(hp - ctx.Player.State.Hp, 4f), "standing in the pool: 2 per 0.5 s");
        RunMonsters(ctx, 4.5f);
        Check(ctx.Monsters.Pools.Count == 0, "pool lasts 5 s");
    }

    private static void SniperLaser()
    {
        var ctx = World(c => c.Player.MaxHp = 500f);
        Spawn(ctx, new Vec2(8f, 0f), MonsterKind.Sniper);
        bool warned = false, fired = false, hit = false;
        ctx.Events.Subscribe<LaserAttackWarnedEvent>(e => warned = true);
        ctx.Events.Subscribe<LaserFiredEvent>(e => { fired = true; hit = e.HitPlayer; });
        for (int i = 0; i < 60 * 8 && !fired; i++) RunMonsters(ctx, Step);
        Check(warned && fired, "sniper warns then fires");
        Check(hit, "laser hits a standing player");
        Check(ctx.Player.State.MaxHp - ctx.Player.State.Hp >= 19.9f, "laser deals its 20 damage");
    }

    private static void EdgeSpawnAndElites()
    {
        var ctx = World(c => { c.Horde.EliteFromWave = 2; c.Level.WaveSeconds = .5f; c.Horde.SpawnAcrossMap = false; });
        BoundsRect rect = ctx.Bounds.Rect;
        for (int i = 0; i < 50; i++)
        {
            Vec2 p = ctx.Spawner.EdgePoint();
            float edge = MathF.Min(MathF.Min(p.X - rect.Min.X, rect.Max.X - p.X), MathF.Min(p.Y - rect.Min.Y, rect.Max.Y - p.Y));
            Check(edge < 1f, "spawn points are on the map edge");
        }
        for (int i = 0; i < 40; i++) ctx.Session.Tick(Step);
        bool elite = false;
        for (int i = 0; i < ctx.Monsters.Active.Count; i++) elite |= ctx.Monsters.Active[i].Rank == 1;
        Check(ctx.Session.Wave == 2 && elite, "an elite spawns when wave 2 starts");
    }

    // ---------------- 12/03：流场绕障 / 包抄 / 远程定点 ----------------

    private static ObstacleData Wall(float x, float y, float halfW, float halfH)
    {
        return new ObstacleData
        {
            Shape = ObstacleShape.Box,
            Center = new Vec2(x, y),
            HalfSize = new Vec2(halfW, halfH),
            Mask = ObstacleMask.Solid,
        };
    }

    private static float Reach(ITurnContext ctx, MonsterEntity m)
    {
        return m.Radius + ctx.Player.Config.EffectiveHurtRadius;
    }

    /// <summary>① 一堵墙挡在中间：近战怪要绕过去打到玩家，不能贴着墙不动。</summary>
    private static void MeleeWalksAroundObstacle()
    {
        var ctx = World(c => c.Obstacles[(int)PlaneId.Volcano].Add(Wall(2f, 0f, 0.25f, 1.6f)));
        Spawn(ctx, new Vec2(4.5f, 0f));
        bool hurt = false;
        ctx.Events.Subscribe<PlayerDamagedEvent>(e => hurt = true);
        for (int i = 0; i < 60 * 12 && !hurt; i++) RunMonsters(ctx, Step);
        Check(hurt, "walker walks around a wall and reaches the player");
    }

    /// <summary>② U 形口袋：近战怪必须从开口绕出去，不能永远卡在凹角。</summary>
    private static void MeleeEscapesPocket()
    {
        var ctx = World(c =>
        {
            var list = c.Obstacles[(int)PlaneId.Volcano];
            list.Add(Wall(3f, 0f, 0.25f, 2f));    // 后壁
            list.Add(Wall(4.25f, 2f, 1.5f, 0.25f)); // 上壁
            list.Add(Wall(4.25f, -2f, 1.5f, 0.25f));// 下壁
        });
        Spawn(ctx, new Vec2(4f, 0f));
        bool hurt = false;
        ctx.Events.Subscribe<PlayerDamagedEvent>(e => hurt = true);
        for (int i = 0; i < 60 * 20 && !hurt; i++) RunMonsters(ctx, Step);
        Check(hurt, "walker escapes a U-shaped pocket instead of getting stuck");
    }

    /// <summary>③ 多只近战怪到位后角度分散，不排成一条线。</summary>
    private static void MeleeFlankSpread()
    {
        var ctx = World();
        for (int i = 0; i < 6; i++) Spawn(ctx, new Vec2(2.4f, (i - 2.5f) * 0.25f));
        RunMonsters(ctx, 6f);
        var angles = new System.Collections.Generic.List<float>();
        var list = ctx.Monsters.Active;
        for (int i = 0; i < list.Count; i++)
        {
            if (!list[i].Alive) continue;
            Vec2 d = list[i].Position - ctx.Player.State.Position;
            angles.Add(MathF.Atan2(d.Y, d.X));
        }
        Check(angles.Count == 6, "all six melee monsters alive");
        angles.Sort();
        float minGap = float.MaxValue;
        for (int i = 1; i < angles.Count; i++) minGap = MathF.Min(minGap, angles[i] - angles[i - 1]);
        float spread = angles[angles.Count - 1] - angles[0];
        Check(spread > 1.6f, "melee monsters spread around the player (" + spread.ToString("0.00") + " rad)");
        Check(minGap > 0.05f, "no two melee monsters share the same angle");
    }

    /// <summary>④ 远程怪恢复追击 + 近战：会贴上来并造成接触伤害（仍然照常远程开火）。</summary>
    private static void RangedChaseAndContact()
    {
        var ctx = World(c => c.Player.MaxHp = 500f);
        MonsterEntity spore = Spawn(ctx, new Vec2(4f, 0f), MonsterKind.Spore);
        MonsterEntity sniper = Spawn(ctx, new Vec2(-4f, 0f), MonsterKind.Sniper);
        spore.AiTimer = 999f;
        sniper.AiTimer = 999f;
        float hp0 = ctx.Player.State.Hp;
        RunMonsters(ctx, 8f);
        Check(Vec2.Distance(spore.Position, ctx.Player.State.Position) <= Reach(ctx, spore) + 0.3f,
            "spore chases into melee range");
        Check(Vec2.Distance(sniper.Position, ctx.Player.State.Position) <= Reach(ctx, sniper) + 0.3f,
            "sniper chases into melee range");
        Check(ctx.Player.State.Hp < hp0, "ranged monsters deal contact damage");
    }

    /// <summary>⑤ 超出开火范围时远程怪不发射，但仍然会追上来。</summary>
    private static void RangedFireRangeGate()
    {
        var ctx = World(c => { c.Horde.RangedFireRange = 3f; c.Player.MaxHp = 500f; });
        MonsterEntity spore = Spawn(ctx, new Vec2(9f, 0f), MonsterKind.Spore);
        spore.AiTimer = 0.3f;
        int lastId = 0;
        float fireDist = -1f;
        for (int i = 0; i < 60 * 14 && fireDist < 0f; i++)
        {
            RunMonsters(ctx, Step);
            if (NewProjectile(ctx, ref lastId)) fireDist = Vec2.Distance(spore.Position, ctx.Player.State.Position);
        }
        Check(fireDist > 0f, "spore eventually fires");
        Check(fireDist <= ctx.Config.Horde.RangedFireRange + 0.5f, "spore only fires inside its fire range");
        Check(Vec2.Distance(spore.Position, ctx.Player.State.Position) < 3f, "spore kept chasing to the player");
    }

    /// <summary>⑥ 接触伤害：狙击械 = 普通小怪，弹幕孢 = 普通小怪 × 0.75（间隔也用普通小怪的 0.5 秒）。</summary>
    private static void RangedContactDamageMatchesNormal()
    {
        HordeKindConfig walker = new HordeConfig().Kinds[(int)MonsterKinds.HordeIndex(MonsterKind.Walker)];

        var sniperCtx = World(c => c.Player.MaxHp = 500f);
        MonsterEntity sniper = Spawn(sniperCtx, new Vec2(0.4f, 0f), MonsterKind.Sniper);
        sniper.AiTimer = 999f;
        float sniperHp = sniperCtx.Player.State.Hp;
        RunMonsters(sniperCtx, 0.3f);   // 只覆盖第一次接触伤害（下一次在 0.5 秒后）
        Check(Near(sniperHp - sniperCtx.Player.State.Hp, walker.Damage),
            "sniper contact damage equals a normal monster");

        var sporeCtx = World(c => c.Player.MaxHp = 500f);
        MonsterEntity spore = Spawn(sporeCtx, new Vec2(0.4f, 0f), MonsterKind.Spore);
        spore.AiTimer = 999f;
        float sporeHp = sporeCtx.Player.State.Hp;
        RunMonsters(sporeCtx, 0.3f);
        Check(Near(sporeHp - sporeCtx.Player.State.Hp, walker.Damage * 0.75f),
            "spore contact damage is 0.75x a normal monster");
    }

    /// <summary>⑦ 弹幕孢贴脸（小于 SporeMinFireRange）时不发弹幕。</summary>
    private static void SporeDoesNotFireInMelee()
    {
        var ctx = World(c => c.Player.MaxHp = 500f);
        MonsterEntity spore = Spawn(ctx, new Vec2(1.2f, 0f), MonsterKind.Spore);
        spore.AiTimer = 0.2f;
        int lastId = 0;
        bool fired = false;
        for (int i = 0; i < 60 * 6 && !fired; i++)
        {
            RunMonsters(ctx, Step);
            fired |= NewProjectile(ctx, ref lastId);
        }
        Check(!fired, "spore does not fire a bullet while touching the player");
    }

    private static bool NewProjectile(ITurnContext ctx, ref int lastId)
    {
        bool fresh = false;
        var list = ctx.Projectiles.Active;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id <= lastId) continue;
            fresh = true;
            lastId = list[i].Id;
        }
        return fresh;
    }

    private static int _checks;

    /// <summary>一局测试世界：不自动刷怪、不刷精英 / Boss；默认方案 B + 水枪 + 不带副武器（Loadout.Equip 可换主武器）。</summary>
    private static ITurnContext World(Action<TurnConfig> configure = null)
    {
        var config = new TurnConfig();
        config.Horde.BaseCount = 0f;
        config.Horde.CountPerWave = 0f;
        config.Horde.EliteFromWave = 0;
        config.Horde.BossEveryWaves = 0;
        configure?.Invoke(config);
        ITurnContext ctx = TurnFactory.Create(config, 777);
        ctx.Session.Start();
        return ctx;
    }

    private static MonsterEntity Spawn(ITurnContext ctx, Vec2 offset, MonsterKind kind = MonsterKind.Walker, int rank = 0)
    {
        return ctx.Monsters.SpawnKind(ctx.Player.State.Position + offset, kind, rank);
    }

    /// <summary>反复升级直到抽到指定词条并选中它。</summary>
    private static void ApplyBuild(ITurnContext ctx, BuildId id)
    {
        for (int attempt = 0; attempt < 2000; attempt++)
        {
            ctx.Progression.AddXp(ctx.Progression.XpToNext);
            ctx.Progression.RollOptions();
            var list = ctx.Progression.Options;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Build != id || list[i].Curse != ChestCurse.None) continue;
                Check(ctx.Progression.TryApply(i), "apply " + id);
                while (ctx.Progression.PendingLevelUps > 0) ctx.Progression.SkipPending();
                return;
            }
            ctx.Progression.SkipPending();
        }
        throw new Exception("Could not sample " + id);
    }

    private static void RunProjectiles(ITurnContext ctx, float seconds)
    {
        for (float t = 0f; t < seconds; t += 1f / 60f) ctx.Projectiles.Tick(1f / 60f);
    }

    private static bool Near(float a, float b, float eps = .01f) => Math.Abs(a - b) < eps;

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (!condition) throw new Exception("Test failed: " + description);
    }
}
