using Turn.Core;
using Turn.Systems;

internal static class Program
{
    private static int checks;
    private static void Main()
    {
        Defaults(); Drops(); Pickup(); RangeAndDeath(); Configurable(); MultipleAndRestart();
        Console.WriteLine($"Health-pack checks passed ({checks} assertions).");
    }
    private static void Defaults()
    {
        var c = new ExperienceConfig();
        Check(Near(c.EliteHealthPackHeal,5),"elite default5");
        Check(Near(c.BossHealthPackHeal,10),"boss default10");
        Check(Near(c.HealthPackPickupRadius,.8f),"pickup default.8");
    }
    private static void Drops()
    {
        var ctx=World();int spawned=0, chestEvents=0;var events=new List<HealthPackSpawnedEvent>();
        ctx.Events.Subscribe<HealthPackSpawnedEvent>(e=>{spawned++;events.Add(e);});
        ctx.Events.Subscribe<ChestSpawnedEvent>(_=>chestEvents++);
        for(int rank=0;rank<=2;rank++)
        {
            int packs=ctx.Experience.HealthPacks.Count, chests=ctx.Experience.Chests.Count, orbs=ctx.Experience.Active.Count;
            var m=ctx.Monsters.SpawnKind(new Vec2(5+rank,0),MonsterKind.Walker,rank);m.XpValue=7+rank;
            ctx.Combat.DamageMonster(m,100000,DamageSource.Weapon);
            Check(!m.Alive,"monster dead");
            Check(ctx.Experience.HealthPacks.Count==packs+(rank>0?1:0),$"rank{rank} exact health drop");
            Check(ctx.Experience.Chests.Count==chests+(rank>0?1:0),$"rank{rank} chest preserved");
            Check(ctx.Experience.Active.Count==orbs+1 && ctx.Experience.Active[^1].Value==7+rank,$"rank{rank} XP preserved");
            ctx.Combat.DamageMonster(m,100000,DamageSource.Weapon);
            Check(ctx.Experience.HealthPacks.Count==packs+(rank>0?1:0),"repeat dead damage no duplicate pack");
            Check(ctx.Experience.Chests.Count==chests+(rank>0?1:0) && ctx.Experience.Active.Count==orbs+1,"repeat dead damage no duplicate rewards");
        }
        Check(spawned==2 && chestEvents==2,"one pack and chest event each elite/boss");
        Check(events[0].Rank==1 && Near(events[0].HealAmount,5),"elite event5");
        Check(events[1].Rank==2 && Near(events[1].HealAmount,10),"boss event10");
        Check(events[0].PackId!=events[1].PackId,"distinct IDs");
    }
    private static void Pickup()
    {
        var ctx=World();int collected=0;HealthPackCollectedEvent last=default;
        ctx.Events.Subscribe<HealthPackCollectedEvent>(e=>{collected++;last=e;});
        var pos=ctx.Player.State.Position;
        ctx.Experience.SpawnHealthPack(pos,1);var p=ctx.Experience.HealthPacks[0];
        ctx.Experience.Tick(.01f);
        Check(ctx.Experience.HealthPacks.Count==1 && p.Alive && collected==0,"fullHP leaves pack");
        ctx.Player.State.Hp=98;
        ctx.Experience.Tick(.01f);
        Check(Near(ctx.Player.State.Hp,100),"heal capped at max");
        Check(ctx.Experience.HealthPacks.Count==0 && !p.Alive,"collect removes pack");
        Check(collected==1 && last.PackId==p.Id && Near(last.HealAmount,2),"event actual2 not configured5");
        Check(Near(last.Position.X,pos.X)&&Near(last.Position.Y,pos.Y),"event collection location");
        ctx.Experience.Tick(1);
        Check(collected==1,"collected once");
    }
    private static void RangeAndDeath()
    {
        var ctx=World();ctx.Player.State.Hp=50;
        float reach=ctx.Config.Experience.HealthPackPickupRadius+ctx.Player.Config.Radius;
        ctx.Experience.SpawnHealthPack(ctx.Player.State.Position+new Vec2(reach+.02f,0),1);
        ctx.Experience.Tick(10);
        Check(Near(ctx.Player.State.Hp,50)&&ctx.Experience.HealthPacks.Count==1,"far pack never magnetizes");
        ctx.Player.Teleport(ctx.Player.State.Position+new Vec2(.04f,0));
        ctx.Experience.Tick(.01f);
        Check(Near(ctx.Player.State.Hp,55)&&ctx.Experience.HealthPacks.Count==0,"pickup radius includes player radius");
        var dead=World();dead.Experience.SpawnHealthPack(dead.Player.State.Position,2);dead.Player.State.Alive=false;dead.Player.State.Hp=0;
        dead.Experience.Tick(.1f);
        Check(dead.Experience.HealthPacks.Count==1&&dead.Experience.HealthPacks[0].Alive,"dead player cannot collect");
        Check(dead.Player.State.Hp==0,"pack cannot resurrect");
    }
    private static void Configurable()
    {
        var ctx=World(c=>{c.Experience.EliteHealthPackHeal=2.25f;c.Experience.BossHealthPackHeal=7.5f;});ctx.Player.State.Hp=50;
        ctx.Experience.SpawnHealthPack(ctx.Player.State.Position,1);ctx.Experience.SpawnHealthPack(ctx.Player.State.Position,2);
        Check(Near(ctx.Experience.HealthPacks[0].HealAmount,2.25f)&&Near(ctx.Experience.HealthPacks[1].HealAmount,7.5f),"configured amounts");
        ctx.Experience.Tick(.01f);Check(Near(ctx.Player.State.Hp,59.75f),"configured heals applied");
        var disabled=World(c=>{c.Experience.EliteHealthPackHeal=0;c.Experience.BossHealthPackHeal=-3;});
        int events=0;disabled.Events.Subscribe<HealthPackSpawnedEvent>(_=>events++);
        disabled.Experience.SpawnHealthPack(Vec2.Zero,1);disabled.Experience.SpawnHealthPack(Vec2.Zero,2);disabled.Experience.SpawnHealthPack(Vec2.Zero,0);
        Check(disabled.Experience.HealthPacks.Count==0&&events==0,"zero/negative amounts disable drop; rank0 none");
        var clamp=World(c=>c.Experience.HealthPackPickupRadius=-8);clamp.Player.State.Hp=50;
        clamp.Experience.SpawnHealthPack(clamp.Player.State.Position+new Vec2(clamp.Player.Config.Radius+.01f,0),1);
        clamp.Experience.Tick(.1f);Check(Near(clamp.Player.State.Hp,50),"negative pickup radius clamps0 not squared negative");
        clamp.Player.Teleport(clamp.Player.State.Position+new Vec2(.02f,0));clamp.Experience.Tick(.1f);
        Check(Near(clamp.Player.State.Hp,55),"clamped radius retains player collision radius");
    }
    private static void MultipleAndRestart()
    {
        var ctx=World();ctx.Player.State.Hp=97;
        ctx.Experience.SpawnHealthPack(ctx.Player.State.Position,1);ctx.Experience.SpawnHealthPack(ctx.Player.State.Position,2);
        var second=ctx.Experience.HealthPacks[1];int collected=0;ctx.Events.Subscribe<HealthPackCollectedEvent>(_=>collected++);
        ctx.Experience.Tick(.01f);
        Check(Near(ctx.Player.State.Hp,100)&&collected==1,"first pack fills player once");
        Check(ctx.Experience.HealthPacks.Count==1&&ctx.Experience.HealthPacks[0].Id==second.Id&&second.Alive,"extra pack left at fullHP");
        ctx.Player.State.Hp=80;ctx.Experience.Tick(.01f);
        Check(Near(ctx.Player.State.Hp,90)&&collected==2&&ctx.Experience.HealthPacks.Count==0,"remaining pack later usable");
        ctx.Experience.SpawnHealthPack(ctx.Player.State.Position,1);
        var fresh=World();Check(fresh.Experience.HealthPacks.Count==0,"new run empty healthpacks");
        Check(ctx.Experience.HealthPacks.Count==1,"new context independent");
    }
    private static ITurnContext World(Action<TurnConfig> customize=null)
    {
        var c=new TurnConfig();c.Horde.BaseCount=0;c.Horde.CountPerWave=0;c.Horde.EliteFromWave=0;c.Horde.BossEveryWaves=0;
        customize?.Invoke(c);
        var ctx=TurnFactory.Create(c,812);ctx.Session.Start();ctx.Player.State.MaxHp=100;ctx.Player.State.Hp=100;
        return ctx;
    }
    private static bool Near(float a,float b)=>MathF.Abs(a-b)<.001f;
    private static void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
}
