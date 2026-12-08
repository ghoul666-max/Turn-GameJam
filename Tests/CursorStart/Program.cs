using Turn.Core;
using Turn.Systems;
using Turn.Weapons;

internal static class Program
{
    static int checks;
    static void Main()
    {
        DrawsAtActualSpawnBeforeAnyRoll();
        FirstRollStrikesAndStartsNextSelection();
        DrawingHasteIsActiveAtStart();
        RectangleLimitWorksBeforeFirstRoll();
        BehaviorCreatedAfterStartDrawsImmediately();
        NewRunStartsWithItsOwnAnchor();
        Console.WriteLine($"Cursor start checks passed ({checks} assertions).");
    }
    static ITurnContext World(bool start = true, Action<TurnConfig> edit = null)
    {
        var c = new TurnConfig();
        c.Bounds = new BoundsRect(new Vec2(17, -9), new Vec2(100, 100));
        c.Horde.BaseCount = 0;
        c.Horde.CountPerWave = 0;
        c.Horde.EliteFromWave = 0;
        c.Horde.BossEveryWaves = 0;
        c.Loadout = new LoadoutConfig { Scheme = LoadoutScheme.MainAndSub, Main = WeaponKind.Crossbow, Sub = SubWeaponKind.Cursor };
        for (int i = 0; i < c.Horde.Kinds.Length; i++) c.Horde.Kinds[i].MaxHp = 10000;
        c.Player.RegenAmount = 0;
        edit?.Invoke(c);
        var ctx = TurnFactory.Create(c, 777);
        if (start) ctx.Session.Start();
        return ctx;
    }
    static void Check(bool yes, string message)
    {
        checks++;
        if (!yes) throw new Exception(message);
    }
    static bool Near(float a, float b) => MathF.Abs(a - b) < .001f;
    static bool Near(Vec2 a, Vec2 b) => Vec2.Distance(a, b) < .001f;
    static void DrawsAtActualSpawnBeforeAnyRoll()
    {
        var ctx = World(false);
        Vec2 spawn = ctx.Player.State.Position + new Vec2(2, 3);
        ctx.Player.Teleport(spawn); // 最终出生位置可能在 Factory 完成后才确定。
        int strikes = 0;
        ctx.Events.Subscribe<CursorStrikeEvent>(_ => strikes++);
        ctx.Session.Start();
        Check(ctx.Roll.RollCount == 0, "No setup roll was needed");
        Check(ctx.SubWeapons.Trail.Count == 4, "Opening frame already has selection corners without ticking");
        Check(ctx.SubWeapons.Trail.All(p => Near(p, spawn)), "Anchor uses actual final spawn, not uninitialized zero");
        ctx.Player.Teleport(spawn + new Vec2(4, 3));
        ctx.SubWeapons.Tick(.01f);
        Check(Near(ctx.SubWeapons.Trail[0], spawn), "Moving before first roll keeps spawn anchor");
        Check(Near(ctx.SubWeapons.Trail[1], spawn + new Vec2(4, 0)) && Near(ctx.SubWeapons.Trail[2], spawn + new Vec2(4, 3)) &&
            Near(ctx.SubWeapons.Trail[3], spawn + new Vec2(0, 3)), "Pre-roll rectangle is axis aligned");
        Check(strikes == 0, "Opening and drawing do not deal unsolicited damage");
        ctx.Session.Start();
        Check(Near(ctx.SubWeapons.Trail[0], spawn), "Repeated Session.Start does not reset existing selection");
    }
    static void FirstRollStrikesAndStartsNextSelection()
    {
        var ctx = World();
        Vec2 a = ctx.Player.State.Position;
        ctx.Player.Teleport(a + new Vec2(-5, -4)); ctx.SubWeapons.Tick(.01f);
        Vec2 rollOrigin = a + new Vec2(4, 3);
        ctx.Player.Teleport(rollOrigin); ctx.SubWeapons.Tick(.01f);
        var inside = ctx.Monsters.SpawnKind(a + new Vec2(2, 1), MonsterKind.Walker, 0);
        var outside = ctx.Monsters.SpawnKind(a + new Vec2(-3, -3), MonsterKind.Walker, 0);
        float insideHp = inside.Hp, outsideHp = outside.Hp;
        int strikes = 0;
        CursorStrikeEvent first = default;
        ctx.Events.Subscribe<CursorStrikeEvent>(e => { strikes++; if (strikes == 1) first = e; });
        Check(ctx.Roll.TryRoll(), "First actual roll succeeds");
        Check(ctx.Roll.RollCount == 1 && strikes == 1, "First actual roll already triggers exactly one strike");
        float expectedDamage = ctx.Config.Arsenal.Cursor.Damage * ctx.Config.Arsenal.FixedDamageMultiplier;
        Check(Near(insideHp - inside.Hp, expectedDamage), "First roll preserves configured damage and global damage multiplier");
        Check(inside.PinnedLeft > 0 && inside.StunLeft > 0, "First roll applies pin and stun");
        Check(Near(outside.Hp, outsideHp), "Old detour outside current rectangle is untouched");
        Check(first.Outline.Length == 4 && Near(first.Outline[0], a) && Near(first.Outline[2], rollOrigin), "First strike uses spawn-to-pre-roll selection");
        Check(Near(ctx.SubWeapons.Trail[0], rollOrigin), "Next selection begins at pre-roll position immediately");
        Check(ctx.SubWeapons.Trail.All(p => Near(p, rollOrigin)), "New selection does not retain old rectangle");
        for (int i = 0; i < 300; i++) { ctx.Player.Tick(.02f); ctx.Roll.Tick(.02f); ctx.Roll.TickRealtime(.02f); }
        Vec2 next = rollOrigin + new Vec2(2, -2);
        ctx.Player.Teleport(next); ctx.SubWeapons.Tick(.01f);
        Check(ctx.Roll.TryRoll() && strikes == 2, "Following rolls retain continuous strike behavior");
        Check(Near(ctx.SubWeapons.Trail[0], next), "Following roll reanchors at its own origin");
    }
    static void DrawingHasteIsActiveAtStart()
    {
        var ctx = World(false);
        ctx.Progression.DebugSetLevel(BuildId.CursorDrawHaste, 1);
        float bonus = ctx.Config.Builds.Builds[(int)BuildId.CursorDrawHaste].Value;
        ctx.Session.Start();
        Check(Near(ctx.Player.SpeedMultiplier, 1 + bonus), "Existing drawing haste applies before first roll");
        Check(ctx.Roll.RollCount == 0, "Haste initialization never calls roll");
    }
    static void RectangleLimitWorksBeforeFirstRoll()
    {
        var ctx = World(edit: c => c.Arsenal.Cursor.MaxLength = 5);
        Vec2 a = ctx.Player.State.Position;
        ctx.Player.Teleport(a + new Vec2(8, 6)); ctx.SubWeapons.Tick(.01f);
        Check(Near(ctx.SubWeapons.Trail[0], a), "Before first roll the diagonal limit keeps fixed anchor");
        Check(Near(ctx.SubWeapons.Trail[2], a + new Vec2(4, 3)), "Existing maximum length clips pre-roll selection");
        var edge = ctx.Monsters.SpawnKind(a + new Vec2(4.3f, 1), MonsterKind.Walker, 0);
        float hp = edge.Hp;
        Check(ctx.Roll.TryRoll(), "First roll with clamped selection succeeds");
        Check(edge.Hp < hp, "First strike still includes boundary thickness");
    }
    static void BehaviorCreatedAfterStartDrawsImmediately()
    {
        var ctx = World();
        var behavior = new CursorSubWeapon(new WeaponKit(ctx, ctx.Config.Arsenal));
        Check(behavior.Drawing && behavior.Trail.Count == 4, "Dynamically created cursor is ready without a roll or tick");
        Check(Near(behavior.Trail[0], ctx.Player.State.Position), "Dynamic cursor anchors at current position");
    }
    static void NewRunStartsWithItsOwnAnchor()
    {
        var first = World();
        Vec2 old = first.Player.State.Position;
        first.Player.Teleport(old + new Vec2(6, 6)); first.SubWeapons.Tick(.01f);
        var next = World(edit: c => c.Bounds = new BoundsRect(new Vec2(-12, 21), new Vec2(100, 100)));
        Check(next.Roll.RollCount == 0 && next.SubWeapons.Trail.Count == 4, "Restart has an active opening selection");
        Check(Near(next.SubWeapons.Trail[0], next.Player.State.Position) && !Near(next.SubWeapons.Trail[0], old), "No anchor leaks from previous run");
    }
}
