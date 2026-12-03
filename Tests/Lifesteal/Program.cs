using Turn.Core;
using Turn.Systems;
using Turn.Weapons;

internal static class Program
{
    private static int checks;
    private static readonly (BuildId Id, WeaponKind Weapon)[] NewBuilds = {
        (BuildId.BladeLifesteal, WeaponKind.Blade), (BuildId.BowLifesteal, WeaponKind.Crossbow),
        (BuildId.ShurikenDrain, WeaponKind.Shuriken) };
    private static void Main()
    {
        Definitions();
        foreach (var entry in NewBuilds) Contract(entry.Id, entry.Weapon);
        BladeBurst(false); BladeBurst(true);
        foreach (string path in new[] { "guard", "hunt", "chase", "recall", "stab" })
            foreach (int level in new[] { 0, 1, 3 }) ShurikenPath(path, level);
        Console.WriteLine($"Lifesteal checks passed ({checks} assertions).");
    }
    private static void Definitions()
    {
        Check((int)BuildId.BladeLifesteal == 215 && (int)BuildId.BowLifesteal == 216 && (int)BuildId.ShurikenDrain == 217, "appended stable IDs");
        Check(BuildIds.Count == 218, "build count218");
        var defaults = BuildCatalog.CreateDefaults();
        Check(defaults.Length == 218, "catalog length218");
        var old = new BuildDef[215];
        old[0] = new BuildDef { MaxLevel = 7, Value = .137f, Value2 = 2f };
        old[214] = new BuildDef { MaxLevel = 2, Value = 1.7f, Value2 = 3f };
        var normalized = BuildCatalog.Normalize(old);
        Check(normalized.Length == 218 && Near(normalized[0].Value,.137f) && normalized[0].MaxLevel==7, "old short array preserves first index");
        Check(Near(normalized[214].Value,1.7f) && Near(normalized[214].Value2,3), "old final index not shifted");
        foreach (var entry in NewBuilds)
        {
            int i=(int)entry.Id;
            Check(defaults[i].MaxLevel==3 && Near(defaults[i].Value,.01f), "default3 levels at1percent");
            Check(normalized[i].MaxLevel==3 && Near(normalized[i].Value,.01f), "short config receives appended defaults");
            Check(BuildIds.WeaponOf(entry.Id)==entry.Weapon && !BuildIds.IsSub(entry.Id) && !BuildIds.IsRetired(entry.Id), "correct active main owner");
            var ctx=World(entry.Weapon);
            Check(ctx.Progression.IsCarried(entry.Id) && ctx.Progression.MaxLevel(entry.Id)==3, "available for carried weapon");
            ctx.Loadout.Equip(WeaponKind.WaterGun);
            Check(!ctx.Progression.IsCarried(entry.Id), "not carried by unrelated weapon");
            ctx.Loadout.Equip(entry.Weapon);
            for(int n=0;n<2000 && !ctx.Progression.Options.Any(o=>o.Build==entry.Id);n++)ctx.Progression.RollOptions();
            Check(ctx.Progression.Options.Any(o=>o.Build==entry.Id), "actually appears in upgrade options");
        }
        foreach (int length in new[] { 0, 46, 200 })
        {
            var legacy = new BuildDef[length];
            if (length > 0) legacy[0] = new BuildDef { MaxLevel = 4, Value = .123f };
            var migrated = BuildCatalog.Normalize(legacy);
            Check(migrated.Length == 218, $"legacy length{length} expands to218");
            if (length > 0) Check(Near(migrated[0].Value, .123f), $"legacy length{length} preserves saved first value");
            foreach (var entry in NewBuilds) Check(migrated[(int)entry.Id].MaxLevel == 3 && Near(migrated[(int)entry.Id].Value, .01f), $"legacy length{length} gets new defaults");
        }
        Check(BuildIds.IsRetired(BuildId.ShurikenLifesteal), "legacy shuriken drain remains retired");
    }
    private static void Contract(BuildId id, WeaponKind kind)
    {
        float? baselineDamage = null;
        foreach(int level in new[]{0,1,3})
        {
            var ctx=World(kind); ctx.Progression.DebugSetLevel(id,level);
            var target=Spawn(ctx,new Vec2(2,0),1000); float before=ctx.Player.State.Hp;
            float hp=target.Hp;
            Hit(kind,ctx,target,20);
            float dealt=hp-MathF.Max(0,target.Hp);
            Check(dealt>0,"contract damages target");
            if (baselineDamage.HasValue) Check(Near(dealt, baselineDamage.Value), "drain level does not alter outgoing damage");
            else baselineDamage = dealt;
            Check(Near(ctx.Player.State.Hp-before,dealt*.01f*level),"actual dealt scales with level or no build gives no heal");
        }
        var cap=World(kind);cap.Progression.DebugSetLevel(id,3);cap.Player.State.Hp=cap.Player.State.MaxHp-.1f;
        Hit(kind,cap,Spawn(cap,new Vec2(2,0),1000),20);
        Check(Near(cap.Player.State.Hp,cap.Player.State.MaxHp),"heal caps at maxHP");
        var over=World(kind);over.Progression.DebugSetLevel(id,1);var victim=Spawn(over,new Vec2(2,0),2);float start=over.Player.State.Hp;
        Hit(kind,over,victim,10000);
        Check(Near(over.Player.State.Hp-start,.02f),"overkill heals only actual2HP");
        float after=over.Player.State.Hp;Hit(kind,over,victim,10000);
        Check(Near(over.Player.State.Hp,after),"dead target hit cannot heal again");
        var zero=World(kind);zero.Progression.DebugSetLevel(id,3);float z=zero.Player.State.Hp;
        Hit(kind,zero,Spawn(zero,new Vec2(2,0),100),0);
        Check(Near(zero.Player.State.Hp,z),"zero damage cannot heal");
    }
    private static void Hit(WeaponKind kind,ITurnContext ctx,MonsterEntity target,float damage)
    {
        var kit=new WeaponKit(ctx,ctx.Config.Arsenal);
        if(kind==WeaponKind.Blade)new BladeWeapon(kit).OnHit(new ProjectileEntity{Damage=damage},target);
        else if(kind==WeaponKind.Crossbow)new CrossbowWeapon(kit).OnHit(new ProjectileEntity{Damage=damage,Velocity=Vec2.Right},target);
        else
        {
            // 12/02：吸血只作用于「收回」爆发，用 抛出 → 收回 的路径做隔离伤害（环绕 / 刺击不再吸血）
            var c=ctx.Config.Arsenal.Shuriken;
            c.Count=1;c.OrbitSpeed=0;c.OrbitRadius=0;c.GuardRadius=0;c.GuardDamage=0;c.PathDamage=0;c.StabDamage=0;
            c.BurstDamage=damage;c.TrackCap=1;c.HuntSpeed=10;
            var star=new ShurikenWeapon(kit);
            star.TickAlways(.01f);
            star.Fire(Vec2.Zero,target);
            star.Burst();
        }
    }
    private static void BladeBurst(bool execute)
    {
        var ctx=World(WeaponKind.Blade);ctx.Progression.DebugSetLevel(BuildId.BladeLifesteal,2);
        if(execute)ctx.Progression.DebugSetLevel(BuildId.BladeExecute,1);
        var m=Spawn(ctx,new Vec2(3,0),execute?2:1000);if(execute)m.MaxHp=1000;
        float before=ctx.Player.State.Hp,hp=m.Hp;
        new BladeWeapon(new WeaponKit(ctx,ctx.Config.Arsenal)).Burst();
        Check(Near(ctx.Player.State.Hp-before,(hp-MathF.Max(0,m.Hp))*.02f),execute?"blade execute heals actual damage":"blade slash heals actual damage");
    }
    private static void ShurikenPath(string path,int level)
    {
        var ctx=World(WeaponKind.Shuriken);var c=ctx.Config.Arsenal.Shuriken;
        c.Count=1;c.OrbitRadius=1;c.OrbitSpeed=0;c.GuardRadius=.2f;c.GuardDamage=0;c.PathDamage=0;c.BurstDamage=0;c.StabDamage=0;c.HuntSpeed=10;c.TrackCap=1;
        ctx.Progression.DebugSetLevel(BuildId.ShurikenDrain,level);
        var star=new ShurikenWeapon(new WeaponKit(ctx,ctx.Config.Arsenal));
        MonsterEntity target;
        if(path=="guard")
        {c.GuardDamage=10;target=Spawn(ctx,new Vec2(1,0),1000);}
        else if(path=="stab")
        {ctx.Progression.DebugSetLevel(BuildId.ShurikenFullStab,1);c.StabDamage=10;target=Spawn(ctx,new Vec2(1.5f,0),1000);}
        else target=Spawn(ctx,new Vec2(4,0),1000);
        float hp=target.Hp,before=ctx.Player.State.Hp;
        star.TickAlways(.01f);
        if(path!="guard")
        {
            if(path=="hunt")c.PathDamage=10;
            star.Fire(Vec2.Zero,target);
            if(path=="hunt")star.TickAlways(.3f);
            if(path=="chase"){c.BurstDamage=10;star.Burst();}
            if(path=="recall")
            {
                // Move the airborne star without path damage, then place a second target on recall segment.
                star.TickAlways(.6f);target.Position=new Vec2(2,0);
                c.PathDamage=10;ctx.Progression.DebugSetLevel(BuildId.ShurikenRecallCut,1);star.Burst();
            }
        }
        float dealt=hp-MathF.Max(0,target.Hp);
        Check(dealt>0,$"shuriken {path} path actually deals damage");
        // 12/02：吸血只作用于「收回」爆发（回收路径 + 回收后的追加追踪），环绕 / 抛出 / 刺击不再吸血
        bool burst = path=="recall"||path=="chase";
        float expect = burst ? dealt*.01f*level : 0f;
        Check(Near(ctx.Player.State.Hp-before,expect),$"shuriken {path} drain level{level}");
    }
    private static ITurnContext World(WeaponKind kind)
    {
        var c=new TurnConfig();c.Loadout.Main=kind;c.Loadout.Scheme=LoadoutScheme.MainAndSub;c.Loadout.Sub=SubWeaponKind.None;
        c.Horde.BaseCount=0;c.Horde.CountPerWave=0;c.Horde.EliteFromWave=0;c.Horde.BossEveryWaves=0;
        c.Arsenal.FixedDamageMultiplier=1.25f;
        var ctx=TurnFactory.Create(c,911);ctx.Session.Start();
        ctx.Player.State.MaxHp=100;ctx.Player.State.Hp=10;
        return ctx;
    }
    private static MonsterEntity Spawn(ITurnContext ctx,Vec2 position,float hp)
    {
        var m=ctx.Monsters.SpawnKind(ctx.Player.State.Position+position,MonsterKind.Walker,0);m.MaxHp=hp;m.Hp=hp;return m;
    }
    private static bool Near(float a,float b)=>MathF.Abs(a-b)<.001f;
    private static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
}
