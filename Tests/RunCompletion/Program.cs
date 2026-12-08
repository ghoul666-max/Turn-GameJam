using Turn.Core;
using Turn.Systems;

internal static class Program
{
    static int checks;
    static void Main()
    {
        ActualThirdBossKillAndContinuation();
        PendingRewardsAndSubspace();
        DespawnIsNotVictory();
        DefeatAndLegacyTimedVictory();
        FreshRunResetsCompletion();
        Console.WriteLine($"Run-completion checks passed ({checks} assertions).");
    }

    static ITurnContext World(Action<TurnConfig> configure = null)
    {
        var c = new TurnConfig();
        c.Horde.BaseCount = c.Horde.CountPerWave = 0;
        c.Horde.EliteFromWave = 0;
        c.Horde.BossSpawnSeconds = new[] { -1f, -1f, -1f };
        c.Player.RegenAmount = 0;
        c.Loadout.Main = WeaponKind.WaterGun;
        c.Loadout.Sub = SubWeaponKind.Drones;
        configure?.Invoke(c);
        var ctx = TurnFactory.Create(c, 725);
        ctx.Session.Start();
        return ctx;
    }

    static MonsterEntity Boss(ITurnContext ctx, int id) =>
        ctx.Monsters.SpawnBoss(ctx.Player.State.Position + Vec2.Right * 8, id);

    static void Kill(ITurnContext ctx, MonsterEntity monster) =>
        ctx.Combat.DamageMonster(monster, 10000000, DamageSource.Weapon);

    static void Finish(ITurnContext ctx)
    {
        Kill(ctx, Boss(ctx, 3));
        ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Victory && ctx.Session.CanContinueEndless, "third Boss opens completion choice");
    }

    static void ActualThirdBossKillAndContinuation()
    {
        var ctx = World();
        int wins = 0;
        ctx.Events.Subscribe<PhaseChangedEvent>(e => { if (e.Phase == RunPhase.Victory) wins++; });
        for (int id = 1; id <= 2; id++)
        {
            Kill(ctx, Boss(ctx, id)); ctx.Session.Tick(.01f);
            Check(ctx.Session.Phase == RunPhase.Playing && !ctx.Session.CanContinueEndless, "earlier Boss does not finish run");
        }
        ctx.Progression.AddXp(ctx.Progression.XpToNext);
        ctx.Progression.RollOptions();
        BuildId build = ctx.Progression.Options[0].Build;
        Check(ctx.Progression.TryApply(0), "equip an actual upgrade before completion");
        ctx.Combat.DamagePlayer(3, DamageSource.Monster);
        float hp = ctx.Player.State.Hp;
        var boss = Boss(ctx, 3);
        int chests = ctx.Experience.Chests.Count;
        bool sawCompleteDrop = false;
        ctx.Events.Subscribe<MonsterDiedEvent>(e =>
        {
            if (e.MonsterId != boss.Id) return;
            Check(e.BossId == 3 && e.Rank >= 2, "death fact identifies third Boss rather than generic rank");
            sawCompleteDrop = !boss.Alive && ctx.Experience.Chests.Count == chests + 1;
            Check(ctx.Session.Phase == RunPhase.Playing, "event callback does not interrupt combat or roll");
        });
        Kill(ctx, boss);
        Check(sawCompleteDrop, "Boss loot completes before victory is requested");
        var player = ctx.Player.State;
        var weapons = ctx.Weapons;
        var spawner = ctx.Spawner;
        var main = ctx.Loadout.Equipped;
        var sub = ctx.Loadout.Sub;
        int level = ctx.Progression.Level, kills = ctx.Progression.Kills;
        int orbs = ctx.Experience.Active.Count;
        float time = ctx.Session.Time;
        ctx.Session.Tick(.5f);
        Check(ctx.Session.CanContinueEndless && wins == 1, "single victory event at simulation boundary");
        Check(ctx.Session.Time == time && ctx.Player.State.Hp == hp, "no extra time or damage step after pre-tick Boss kill");
        ctx.Session.Tick(100);
        Check(ctx.Session.Time == time && ctx.Progression.Kills == kills, "result page freezes simulation");
        Check(ctx.Session.TryContinueEndless(), "continue accepted from Boss victory");
        Check(ctx.Session.Phase == RunPhase.Playing && !ctx.Session.IsOver && ctx.Session.IsEndless, "continue resumes endless play");
        Check(ReferenceEquals(player, ctx.Player.State) && ReferenceEquals(weapons, ctx.Weapons) && ReferenceEquals(spawner, ctx.Spawner), "all systems and player state retained");
        Check(ctx.Player.State.Hp == hp && ctx.Progression.Level == level && ctx.Progression.GetLevel(build) == 1, "HP, level and upgrade retained");
        Check(ctx.Loadout.Equipped == main && ctx.Loadout.Sub == sub, "main and sub weapon retained");
        Check(ctx.Experience.Active.Count == orbs && ctx.Experience.Chests.Count == chests + 1, "all Boss drops retained");
        Check(!ctx.Session.TryContinueEndless(), "double click cannot resume twice");
        ctx.Session.Tick(.01f);
        Check(ctx.Session.Time > time && wins == 1, "game time resumes without another victory");
        Kill(ctx, Boss(ctx, 3)); ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Playing && wins == 1, "additional third Boss never repeats victory after continuing");
    }

    static void PendingRewardsAndSubspace()
    {
        var ctx = World(c => { c.Level.Endless = false; c.Level.SurviveSeconds = .001f; });
        ctx.Progression.AddXp(ctx.Progression.XpToNext);
        ctx.Progression.AddChest();
        Finish(ctx);
        Check(ctx.Session.TryContinueEndless(), "continue from originally timed run");
        Check(ctx.Session.Phase == RunPhase.LevelUp, "pending upgrade opens after continuation");
        Check(ctx.Session.TryChooseUpgrade(0) && ctx.Session.Phase == RunPhase.Chest, "pending chest follows upgrade");
        Check(ctx.Session.TryChooseUpgrade(0) && ctx.Session.Phase == RunPhase.Playing, "rewards return to gameplay");
        ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Playing && ctx.Session.LevelTimeLeft == 0, "continuation overrides old time gate");
        Check(!ctx.Config.Level.Endless && ctx.Session.IsEndless, "runtime mode does not mutate startup config");

        ctx = World();
        Check(ctx.Roll.TryRoll(), "start an actual roll before Boss kill");
        ctx.Progression.AddXp(ctx.Progression.XpToNext);
        Finish(ctx);
        Check(ctx.Session.TryContinueEndless() && ctx.Session.Phase == RunPhase.Playing, "pending reward stays deferred during subspace");
        Check(ctx.Player.State.InSubspace && ctx.Progression.PendingLevelUps == 1, "roll state and reward preserved");
        for (int i = 0; i < 200 && ctx.Session.Phase == RunPhase.Playing; i++) ctx.Session.Tick(.01f);
        Check(!ctx.Player.State.InSubspace && ctx.Session.Phase == RunPhase.LevelUp, "upgrade opens on normal subspace exit");
    }

    static void DespawnIsNotVictory()
    {
        var ctx = World();
        ctx.Monsters.Despawn(Boss(ctx, 3)); ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Playing, "cleanup or despawn never counts as a kill");
        var ordinaryBoss = ctx.Monsters.SpawnKind(ctx.Player.State.Position + Vec2.Right * 8, MonsterKind.Walker, 2);
        Kill(ctx, ordinaryBoss); ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Playing, "generic Boss rank cannot trigger third-Boss completion");
        Check(!ctx.Session.TryContinueEndless(), "playing run cannot use continue command");
    }

    static void DefeatAndLegacyTimedVictory()
    {
        var ctx = World();
        Kill(ctx, Boss(ctx, 3));
        ctx.Combat.DamagePlayer(10000, DamageSource.Monster);
        ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Defeat && !ctx.Session.CanContinueEndless, "simultaneous death takes defeat priority");
        Check(!ctx.Session.TryContinueEndless(), "defeated player cannot resume");

        ctx = World(c => { c.Level.Endless = false; c.Level.SurviveSeconds = .001f; c.Level.FinalPair = PlanePairId.VolcanoOcean; });
        ctx.Session.Tick(.01f);
        Check(ctx.Session.Phase == RunPhase.Victory && !ctx.Session.CanContinueEndless, "legacy timed final level keeps old result behavior");
    }

    static void FreshRunResetsCompletion()
    {
        var first = World(); Finish(first); first.Session.TryContinueEndless();
        var next = World();
        Check(!next.Session.CanContinueEndless && next.Session.Time == 0, "new run starts clean");
        Finish(next);
        Check(next.Session.CanContinueEndless, "new run can earn its own victory");
    }

    static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }
}
