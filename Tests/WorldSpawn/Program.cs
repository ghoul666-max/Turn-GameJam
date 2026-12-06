using Turn.Core;
using Turn.Systems;

internal static class Program
{
    static int checks;
    static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    static ITurnContext World(Action<TurnConfig> edit=null)
    {
        var c=new TurnConfig();c.Bounds=new BoundsRect(new Vec2(10,-5),new Vec2(120,72));
        c.Horde.BaseCount=0;c.Horde.CountPerWave=0;c.Horde.MaxAlive=10000;c.Horde.EliteFromWave=0;c.Horde.BossEveryWaves=0;c.Horde.BossSpawnSeconds=new[]{-1f,-1f,-1f};
        c.Horde.SpawnAcrossMap=true;c.Horde.SpawnPointAttempts=48;c.Horde.MinPlayerDistance=5;c.Horde.EdgeInset=1;
        c.Level.WaveSeconds=1;c.Level.Endless=true;c.Altar.Enabled=false;c.Player.RegenAmount=0;
        edit?.Invoke(c);var x=TurnFactory.Create(c,2468);return x;
    }
    static void Valid(ITurnContext x,MonsterEntity m)
    {
        Check(x.Bounds.Contains(m.Position,m.Radius),"whole monster inside effective world bounds");
        Check(Vec2.Distance(x.Player.State.Position,m.Position)+.0001f>=x.Config.Horde.MinPlayerDistance+m.Radius,"clear of player using actual monster radius");
        Check(!x.Obstacles.Overlaps(m.Position,m.Radius,ObstacleMask.Units),"clear of obstacles using actual radius");
    }
    static void Main()
    {
        var x=World();var sp=(SpawnSystem)x.Spawner;int interiors=0;bool left=false,right=false,bottom=false,top=false;
        for(int i=0;i<600;i++)
        {
            Check(sp.TrySpawnPoint(out Vec2 p,.5f),"candidate found in enlarged world");
            var r=x.Bounds.Rect;if(p.X>r.Min.X+15&&p.X<r.Max.X-15&&p.Y>r.Min.Y+10&&p.Y<r.Max.Y-10)interiors++;
            left|=p.X<r.Center.X-30;right|=p.X>r.Center.X+30;bottom|=p.Y<r.Center.Y-18;top|=p.Y>r.Center.Y+18;
        }
        Check(interiors>150,"uniform area sampling produces interior points, not perimeter-only");
        Check(left&&right&&bottom&&top,"samples cover enlarged map extents in all directions");
        x=World(c=>c.Horde.BaseCount=80);x.Session.Start();Check(x.Monsters.AliveCount==80,"initial spawns full count");foreach(var m in x.Monsters.Active)Valid(x,m);
        x=World(c=>{c.Horde.BaseCount=40;c.Horde.MaxAlive=3;});x.Session.Start();Check(x.Monsters.AliveCount==3,"initial respects cap");Check(x.Spawner.SpawnPenalty(20)==0,"penalty cannot exceed existing full cap");
        x=World(c=>{c.Horde.MaxAlive=4;});x.Session.Start();int announced=0;x.Events.Subscribe<PenaltySpawnedEvent>(e=>announced+=e.Count);Check(x.Spawner.SpawnPenalty(20)==4,"penalty reports actual capped count");Check(announced==4,"penalty event matches actual spawned");foreach(var m in x.Monsters.Active){Check(m.Penalty,"penalty flag preserved");Valid(x,m);}
        x=World(c=>{c.Horde.BaseCount=30;c.Horde.MaxAlive=0;});x.Session.Start();Check(x.Monsters.AliveCount==0&&x.Spawner.SpawnPenalty(5)==0,"zero alive cap disables all spawn paths");
        x=World(c=>{c.Horde.BaseCount=50;c.Horde.SpawnPointAttempts=0;});x.Session.Start();Check(x.Monsters.AliveCount==0,"zero attempts never spawns fallback");Check(x.Spawner.SpawnPenalty(5)==0,"zero attempts penalty no fallback");
        x=World(c=>{c.Bounds=new BoundsRect(Vec2.Zero,new Vec2(8,8));c.Horde.BaseCount=8;c.Horde.MinPlayerDistance=100;});x.Session.Start();Check(x.Monsters.AliveCount==0&&x.Spawner.SpawnPenalty(3)==0,"impossible player exclusion skips spawn");
        x=World(c=>{c.Horde.BaseCount=8;foreach(var list in c.Obstacles)list.Add(new ObstacleData{Shape=ObstacleShape.Box,Center=new Vec2(10,-5),HalfSize=new Vec2(100,100),Mask=ObstacleMask.Solid});});x.Session.Start();Check(x.Monsters.AliveCount==0&&x.Spawner.SpawnPenalty(3)==0,"fully obstructed map skips initial and penalty");
        x=World(c=>{c.Horde.SpawnAcrossMap=false;});sp=(SpawnSystem)x.Spawner;
        for(int i=0;i<80;i++){Check(sp.TrySpawnPoint(out Vec2 p,.5f),"legacy edge candidate found");var r=x.Bounds.Rect;Check(MathF.Abs(p.X-(r.Min.X+1))<.001f||MathF.Abs(p.X-(r.Max.X-1))<.001f||MathF.Abs(p.Y-(r.Min.Y+1))<.001f||MathF.Abs(p.Y-(r.Max.Y-1))<.001f,"legacy mode stays on inset perimeter");}
        x=World(c=>{c.Horde.BaseCount=0;c.Horde.EliteFromWave=2;c.Horde.BossEveryWaves=2;c.Horde.BossSpawnSeconds=new[]{1f,-1f,-1f};c.Horde.EliteScale=3;c.Horde.BossScale=5;foreach(var k in c.Horde.Kinds){k.Scale=2;k.DebutWave=1;} });x.Session.Start();x.Session.Tick(1.01f);Check(x.Monsters.Active.Any(m=>m.Rank==1)&&x.Monsters.Active.Any(m=>m.Rank==2),"wave creates elite and timed Boss");foreach(var m in x.Monsters.Active)Valid(x,m);
        x=World(c=>{c.Horde.BaseCount=0;c.Horde.EliteFromWave=2;c.Horde.BossEveryWaves=2;c.Horde.BossSpawnSeconds=new[]{1f,-1f,-1f};c.Horde.SpawnPointAttempts=0;});x.Session.Start();x.Session.Tick(1.01f);Check(x.Monsters.AliveCount==0,"elite and boss skip without valid candidates");
        x=World(c=>{c.Horde.BaseCount=0;c.Horde.EliteFromWave=2;c.Horde.BossEveryWaves=2;c.Horde.BossSpawnSeconds=new[]{1f,-1f,-1f};c.Horde.MaxAlive=1;});x.Session.Start();x.Session.Tick(1.01f);Check(x.Monsters.AliveCount==1,"timed Boss has its own slot while elite respects alive cap");
        x=World(c=>{c.Horde.BaseCount=0;c.Horde.CountPerWave=6;c.Horde.SpawnInterval=.1f;});x.Session.Start();x.Session.Tick(1.01f);Check(x.Monsters.AliveCount==6,"regular wave production uses candidates");foreach(var m in x.Monsters.Active)Valid(x,m);
        Console.WriteLine($"World spawn checks passed ({checks} assertions).");
    }
}
