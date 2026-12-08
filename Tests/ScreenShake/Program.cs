using Turn.Core;
using Turn.Systems;
using Turn.View;

internal static class Program
{
    static int checks;
    static void Main()
    {
        var config = new ScreenShakeConfig();
        var motion = new ScreenShakeMotion(config);
        int accepted = 0;
        for (int i = 0; i < 400; i++) if (motion.Offer(ScreenShakeKind.WaterBurst, Vec2.Zero)) accepted++;
        Check(accepted == 1, "400 simultaneous puddles merge into one pulse");
        Check(Near(motion.Step(0, false).Magnitude, .0025f), "water pulse uses percent of short side");
        Check(motion.Step(.13f, false).SqrMagnitude == 0, "pulse ends at exact zero");
        Check(!motion.HasWork, "expired pulse leaves no work");

        motion.Clear(); motion.Offer(ScreenShakeKind.WaterBurst, Vec2.Zero);
        motion.Offer(ScreenShakeKind.PlayerHit, Vec2.Right); motion.Step(0, false);
        Check(motion.ActivePriority == config.PlayerHit.Priority, "hit wins simultaneous burst");
        motion.Offer(ScreenShakeKind.BossDeath, Vec2.Zero); motion.Step(.01f, false);
        Check(motion.ActivePriority == config.PlayerHit.Priority, "weaker priority cannot replace current hit");
        var frozen = motion.Offset; motion.Step(10, true);
        Check(motion.Offset.Equals(frozen), "pause freezes offset and envelope");
        motion.Step(1, false); Check(motion.Offset.SqrMagnitude == 0, "resume completes normally without drift");

        config.Intensity = 100; motion.Clear(); motion.Offer(ScreenShakeKind.PlayerHit, new Vec2(1, 1));
        for (int i = 0; i < 60; i++)
            Check(motion.Step(.002f, false).Magnitude <= config.MaxStrengthPercent * .01f + .000001f, "all samples respect amplitude cap");
        motion.Step(1, false); Check(motion.Offset.SqrMagnitude == 0, "capped pulse also returns to zero");

        config = new ScreenShakeConfig { MaxQueued = 2 };
        motion = new ScreenShakeMotion(config);
        Check(motion.Offer(ScreenShakeKind.SharkShadow, Vec2.Right, .1f), "delayed pulse accepted");
        Check(motion.Offer(ScreenShakeKind.SharkShadow, Vec2.Right, .2f), "second delayed pulse accepted");
        Check(!motion.Offer(ScreenShakeKind.SharkShadow, Vec2.Right, .3f), "delayed queue bounded");
        Check(motion.Step(.05f, false).SqrMagnitude == 0, "delayed pulse remains hidden before due");
        Check(motion.Step(.051f, false).SqrMagnitude > 0, "delayed pulse starts at matching visual delay");
        motion.Clear(); Check(!motion.HasWork && motion.Step(10, false).SqrMagnitude == 0, "restart clear cancels delayed feedback");

        motion.Offer(ScreenShakeKind.WaterBurst, Vec2.Zero); motion.Step(0, false); motion.Step(.03f, false);
        Check(!motion.Offer(ScreenShakeKind.WaterBurst, Vec2.Zero), "cooldown filters nearby repeats");
        motion.Step(.06f, false); Check(motion.Offer(ScreenShakeKind.WaterBurst, Vec2.Zero), "new burst after cooldown accepted");
        config.Enabled = false; Check(motion.Step(0, true).SqrMagnitude == 0 && !motion.HasWork, "master off clears even when paused");

        var arsenal = new ArsenalConfig(); arsenal.Effects.Shake = null; arsenal.Normalize();
        Check(arsenal.Effects.Shake.Enabled, "old config receives standard preset");
        arsenal.Effects.Shake.Intensity = 0; arsenal.Effects.Shake.WaterBurst = null; arsenal.Normalize();
        Check(arsenal.Effects.Shake.Intensity == 0 && arsenal.Effects.Shake.WaterBurst != null, "migration preserves explicit master intensity zero");
        DroneShotFactAndRandomStream();
        Console.WriteLine($"Screen-shake checks passed ({checks} assertions): merging, priorities, cap, pause, delay, reset, migration, drone shot and combat RNG isolation. Camera rendering requires Play review.");
    }
    static void DroneShotFactAndRandomStream()
    {
        ITurnContext World()
        {
            var c = new TurnConfig(); c.Horde.BaseCount = 0; c.Horde.CountPerWave = 0;
            c.Loadout.Sub = SubWeaponKind.Drones;
            var ctx = TurnFactory.Create(c, 713); ctx.Session.Start();
            ctx.Monsters.SpawnKind(ctx.Player.State.Position + Vec2.Right * 3, MonsterKind.Walker, 0);
            return ctx;
        }
        var observed = World(); var reference = World();
        int shots = 0;
        var motion = new ScreenShakeMotion(new ScreenShakeConfig());
        observed.Events.Subscribe<SubWeaponShotFiredEvent>(e =>
        {
            shots++;
            Check(e.Index == 0 && e.Weapon == SubWeaponKind.Drones, "shot fact identifies actual cannon");
            Check(Near(e.Direction.Magnitude, 1), "shot fact carries normalized projectile direction");
            motion.Offer(ScreenShakeKind.DroneSplit, Vec2.Zero); motion.Step(.01f, false);
        });
        observed.SubWeapons.Tick(.01f); reference.SubWeapons.Tick(.01f);
        Check(shots == 1, "one fact for one real cannon shot");
        Check(observed.Projectiles.Active.Count == reference.Projectiles.Active.Count, "feedback adds no projectiles");
        Check(observed.Projectiles.Active[0].Damage == reference.Projectiles.Active[0].Damage, "feedback preserves damage");
        Check(observed.Random.Next() == reference.Random.Next(), "feedback cannot consume combat random stream");
    }
    static bool Near(float a, float b) => MathF.Abs(a - b) < .000001f;
    static void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
}
