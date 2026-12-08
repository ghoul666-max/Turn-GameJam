using Turn.Core;
using Turn.Systems;

internal static class Program
{
    static int checks;
    static PoisonPoolFootprint Box(float halfX, float halfY) => new PoisonPoolFootprint(new[] { new[] {
        new Vec2(-halfX, -halfY), new Vec2(halfX, -halfY), new Vec2(halfX, halfY), new Vec2(-halfX, halfY) } });
    static void Check(bool yes, string message) { checks++; if (!yes) throw new Exception(message); }
    static void Main()
    {
        var box = Box(.5f, .2f);
        Check(box.OverlapsCircle(Vec2.Zero, 0), "Visible center is included");
        Check(!box.OverlapsCircle(new Vec2(0, .4f), .02f), "Old circular area outside flat art is excluded");
        Check(box.OverlapsCircle(new Vec2(.52f, 0), .03f), "Player hurt circle touching the visible edge is included");
        Check(!box.OverlapsCircle(new Vec2(.54f, .24f), .05f), "Rounded corner distance avoids expanded-AABB false hits");
        var concave = new PoisonPoolFootprint(new[] { new[] { new Vec2(-.5f,-.5f), new Vec2(.5f,-.5f),
            new Vec2(.5f,0), new Vec2(0,0), new Vec2(0,.5f), new Vec2(-.5f,.5f) } });
        Check(!concave.OverlapsCircle(new Vec2(.3f,.3f), .05f), "Transparent notch is excluded");
        Check(concave.OverlapsCircle(new Vec2(-.3f,.3f), .05f), "Visible concave arm is included");
        var hole = new PoisonPoolFootprint(new[] { box.Paths[0], Box(.1f,.1f).Paths[0] });
        Check(!hole.OverlapsCircle(Vec2.Zero,.02f), "Transparent hole is preserved");
        Check(hole.OverlapsCircle(new Vec2(.09f,0),.02f), "Hurt circle crossing hole edge touches material");
        Check(!new PoisonPoolFootprint(null).OverlapsCircle(Vec2.Zero,1), "Missing contour does not create invisible damage");
        DamageAt(new Vec2(0, 1.1f), false);
        DamageAt(new Vec2(1, .2f), true);
        DamageAt(new Vec2(0, .64f), true);
        DamageAt(new Vec2(0, .68f), false);
        DamageAt(new Vec2(0, 1.1f), true, 2);
        DamageAt(Vec2.Zero, false, missing: true);
        var world = World();
        var pool = Create(world);
        world.Config.PoisonPoolFootprints = new[] { Box(.5f,.2f), Box(.1f,.1f) };
        world.Config.Arsenal.Effects.PoisonPool.FramesPerSecond = 2;
        pool.Duration = 4; pool.TimeLeft = 3.4f;
        world.Player.Teleport(pool.Position + new Vec2(1,0));
        float hp = world.Player.State.Hp;
        world.Monsters.Tick(.1f);
        Check(world.Player.State.Hp == hp, "Damage follows narrow current animation frame");
        pool.TimeLeft = 3.1f;
        world.Monsters.Tick(.11f);
        Check(world.Player.State.Hp < hp, "Animation loops back to wider matching contour");
        world = World(); pool = Create(world);
        world.Config.Horde.PoolArmTime = .3f;
        world.Player.Teleport(pool.Position); hp = world.Player.State.Hp;
        world.Monsters.Tick(.1f);
        Check(world.Player.State.Hp == hp, "Arming delay preserved");
        world = World(); pool = Create(world);
        world.Config.Horde.PoolFadeTime = .5f; pool.TimeLeft = .4f;
        world.Player.Teleport(pool.Position); hp = world.Player.State.Hp;
        world.Monsters.Tick(.1f);
        Check(world.Player.State.Hp == hp, "Fade-out remains harmless");
        Check(PoisonPoolFootprint.FrameIndex(new PoisonPool{Duration=4,TimeLeft=3.5f}, new EffectPlaybackConfig{FramesPerSecond=9},9)==4,
            "Frame index uses pool simulation age");
        Console.WriteLine($"Poison contour checks passed ({checks} assertions).");
    }
    static ITurnContext World(float size = 1, bool missing = false)
    {
        var c = new TurnConfig();
        c.Horde.BaseCount = 0; c.Horde.CountPerWave = 0; c.Horde.EliteFromWave = 0; c.Horde.BossEveryWaves = 0;
        c.Horde.PoolArmTime = 0; c.Horde.PoolFadeTime = 0; c.Horde.PoolInterval = .1f;
        c.Player.MaxHp = 100; c.Player.HurtRadius = .05f; c.Player.RegenAmount = 0;
        c.Arsenal.Effects.PoisonPool.SizeMultiplier = size;
        c.PoisonPoolFootprints = missing ? null : new[] { Box(.5f,.2f) };
        var ctx = TurnFactory.Create(c, 777); ctx.Session.Start(); return ctx;
    }
    static PoisonPool Create(ITurnContext ctx)
    {
        var m = ctx.Monsters.SpawnKind(ctx.Player.State.Position, MonsterKind.Rotter, 0);
        ctx.Combat.DamageMonster(m, 100000, DamageSource.Weapon);
        return ctx.Monsters.Pools[0];
    }
    static void DamageAt(Vec2 offset, bool expected, float size = 1, bool missing = false)
    {
        var ctx = World(size, missing); var pool = Create(ctx);
        ctx.Player.Teleport(pool.Position + offset);
        float hp = ctx.Player.State.Hp;
        ctx.Monsters.Tick(.11f);
        Check((ctx.Player.State.Hp < hp) == expected, "Real poison hit at " + offset + " size=" + size + " missing=" + missing);
    }
}
