using Turn.Core;
using Turn.Systems;
using Turn.Weapons;

internal static class Program
{
    private static int checks;
    private static void Main()
    {
        AlternatesAndEvents(); RejectsWithoutSideEffects(); EveryPair(); ForcedRollSwitches();
        MonstersRetainIdentity(); ResolvesNewWorldObstacles(); ProjectilesMigrate(); PersistentFieldsSurvive();
        Console.WriteLine($"Plane roll checks passed ({checks} assertions).");
    }
    private static ITurnContext World(Action<TurnConfig> edit=null)
    {
        var c=new TurnConfig(); c.Bounds=new BoundsRect(Vec2.Zero,new Vec2(40,24));
        c.Horde.BaseCount=0;c.Horde.CountPerWave=0;c.Horde.EliteFromWave=0;c.Horde.BossEveryWaves=0;
        c.Player.RegenAmount=0;c.Environment.MechanicsEnabled=false;c.Altar.Enabled=false;
        edit?.Invoke(c);var ctx=TurnFactory.Create(c,719);ctx.Session.Start();return ctx;
    }
    private static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    private static bool Near(float a,float b)=>MathF.Abs(a-b)<.002f;
    private static bool Same(Vec2 a,Vec2 b)=>Near(a.X,b.X)&&Near(a.Y,b.Y);
    private static void Run(ITurnContext ctx,float seconds)
    {for(int i=0;i<(int)MathF.Ceiling(seconds*120);i++)ctx.Session.Tick(1f/120);}
    private static void Ready(ITurnContext ctx)
    {Run(ctx,ctx.Roll.SubspaceDurationFor(ctx.Loadout.Equipped)+ctx.Roll.EffectiveCooldown+.2f);}
    private static void AlternatesAndEvents()
    {
        var x=World(c=>c.Weapon.InitialAmmo=0);int planes=0,bursts=0,reloads=0,performed=0;
        RollPerformedEvent last=default;var order=new List<string>();
        x.Events.Subscribe<PlaneSwitchedEvent>(e=>{planes++;order.Add("plane");Check(x.Plane.Active==e.To,"plane fact exposes changed state");});
        x.Events.Subscribe<SubspaceEnteredEvent>(e=>{bursts++;order.Add("burst");Check(x.Player.State.Invincible,"switch burst invincible");Check(x.Plane.Active==PlaneId.Ocean||bursts==2,"first burst happens in ocean");});
        x.Events.Subscribe<MagazineReloadedEvent>(e=>reloads++);
        x.Events.Subscribe<RollPerformedEvent>(e=>{performed++;last=e;});
        Check(x.Plane.Active==PlaneId.Volcano,"starts world1");Check(x.Roll.TryRoll(),"first roll succeeds");
        Check(x.Plane.Active==PlaneId.Ocean&&x.Plane.SwitchCount==1,"first roll actual world2");
        Check(last.FromPlane==PlaneId.Volcano&&last.ToPlane==PlaneId.Ocean,"first event identifies worlds");
        Check(planes==1&&bursts==1&&performed==1&&reloads==0,"one switch andburst no early reload");
        Check(order.SequenceEqual(new[]{"plane","burst"}),"world changes before burst");Ready(x);
        Check(reloads==1,"one reload on real-time exit");Check(x.Roll.TryRoll(),"second roll succeeds");
        Check(x.Plane.Active==PlaneId.Volcano&&x.Plane.SwitchCount==2,"second roll returns world1");
        Check(last.FromPlane==PlaneId.Ocean&&last.ToPlane==PlaneId.Volcano,"second event reversed");Ready(x);
        Check(planes==2&&bursts==2&&performed==2&&reloads==2,"two rolls each single sideeffects");
    }
    private static void RejectsWithoutSideEffects()
    {
        var x=World();int switches=0,bursts=0;x.Events.Subscribe<PlaneSwitchedEvent>(_=>switches++);x.Events.Subscribe<SubspaceEnteredEvent>(_=>bursts++);
        x.Player.State.RollCooldownLeft=5;Check(!x.Roll.TryRoll(),"cooldown rejects");Check(x.Plane.Active==PlaneId.Volcano&&switches==0&&bursts==0,"rejected cooldown no world/burst");
        x.Player.State.RollCooldownLeft=0;Check(x.Roll.TryRoll(),"roll after cooldownclear");Check(!x.Roll.TryRoll()&&!x.Roll.TryForcedRoll(),"normal/forced cannot overlap");
        Check(switches==1&&bursts==1,"overlap reject no duplicate");Ready(x);x.Player.State.Alive=false;Check(!x.Roll.TryRoll()&&!x.Roll.TryForcedRoll(),"dead rejects both");Check(switches==1,"dead no world switch");
    }
    private static void EveryPair()
    {
        foreach(PlaneId start in Enum.GetValues<PlaneId>())
        {var x=World(c=>c.Environment.StartPlane=start);Check(x.Roll.TryRoll(),"allplanes roll");Check(x.Plane.Active==PlaneIds.Other(start)&&x.Plane.ActivePair==PlaneIds.PairOf(start),"roll never leaves currentpair");}
    }
    private static void ForcedRollSwitches()
    {
        var x=World(c=>c.Altar.Enabled=true);var state=x.Altars.CaptureRunState();state.SeenKinds=Enumerable.Repeat(true,7).ToArray();state.SeenKinds[2]=false;state.SpawnClock=x.Config.Altar.SpawnInterval;
        x.Altars.RestoreRunState(state);x.Altars.SetSpawnRegion(new Vec2(-18,-10),new Vec2(18,10));x.Altars.Tick(.01f);
        var altar=x.Altars.Active.Single();Check(altar.Kind==AltarKind.AutoRoll,"auto trial spawned");x.Player.Teleport(altar.Position);Check(x.Altars.TryInteract(altar.Id),"auto trial accepted");
        x.Player.State.RollCooldownLeft=99;int bursts=0,reloads=0;x.Events.Subscribe<SubspaceEnteredEvent>(_=>bursts++);x.Events.Subscribe<MagazineReloadedEvent>(_=>reloads++);
        Check(!x.Roll.TryRoll(),"manual locked by trial");Run(x,3.6f);Check(x.Plane.Active==PlaneId.Ocean&&bursts==1,"altar automatic roll switches despite cooldown");Run(x,1.2f);Check(reloads==1,"automatic roll original reload once");
    }
    private static void MonstersRetainIdentity()
    {
        var x=World();var m=x.Monsters.SpawnKind(new Vec2(8,4),MonsterKind.Charger,1);m.Hp-=3;m.AiPhase=1;m.AiTimer=1.234f;m.AttackDirection=new Vec2(.6f,.8f);m.SpearMarks=2;
        float hp=m.Hp,max=m.MaxHp,radius=m.Radius,damage=m.DamageScale;int id=m.Id;var position=m.Position;
        Check(x.Roll.TryRoll(),"monster switch roll");
        Check(m.Form==PlaneId.Ocean&&m.SpawnPlane==PlaneId.Volcano,"form changes spawnplane remains provenance");
        Check(m.Id==id&&m.Kind==MonsterKind.Charger&&m.Rank==1,"samekind rank identity");Check(Near(m.Hp,hp)&&Near(m.MaxHp,max)&&Near(m.Radius,radius)&&Near(m.DamageScale,damage),"same combat stats");
        Check(m.AiPhase==1&&Near(m.AiTimer,1.234f)&&Same(m.AttackDirection,new Vec2(.6f,.8f)),"AI preserved synchronously");Check(m.SpearMarks==2&&Same(m.Position,position),"marks andclearposition preserved");
    }
    private static void ResolvesNewWorldObstacles()
    {
        var x=World(c=>{
            c.Obstacles[(int)PlaneId.Ocean].Add(new ObstacleData{Shape=ObstacleShape.Box,Center=Vec2.Zero,HalfSize=new Vec2(1,1),Mask=ObstacleMask.Solid});
            c.Obstacles[(int)PlaneId.Ocean].Add(new ObstacleData{Shape=ObstacleShape.Circle,Center=new Vec2(6,2),Radius=1,Mask=ObstacleMask.Solid});
            c.Terrain[(int)PlaneId.Ocean]=new TerrainGridData(40,24,1,new Vec2(-20,-12),Enumerable.Repeat(TerrainType.ShallowWater,960).ToArray());
        });var m=x.Monsters.SpawnKind(new Vec2(6,2),MonsterKind.Walker,0);
        Check(x.Roll.TryRoll(),"new obstacles roll");
        Check(!x.Obstacles.Overlaps(x.Player.State.Position,x.Player.Config.Radius,ObstacleMask.Units),"player pushed from new obstacle immediately");
        Check(!x.Obstacles.Overlaps(m.Position,m.Radius,ObstacleMask.Units),"monster pushed from new obstacle immediately");
        Check(x.Bounds.Contains(x.Player.State.Position,x.Player.Config.Radius)&&x.Bounds.Contains(m.Position,m.Radius),"both remain inbounds");
        Check(m.Terrain==TerrainType.ShallowWater,"monster terrain reflects new map");Check(x.Player.State.Terrain==TerrainType.ShallowWater,"player terrain reflects new map immediately");
    }
    private static void ProjectilesMigrate()
    {
        var x=World();var p=x.Projectiles.SpawnPlayer(WeaponKind.Spear,new Vec2(5,5),new Vec2(2,0),.2f,12,7);var q=x.Projectiles.SpawnEnemy(new Vec2(-4,5),new Vec2(1,0),.2f,8,9,10,EnemyProjectileKind.Bubble);
        p.HitIds.Add(123);float pLife=p.LifetimeLeft,qLife=q.LifetimeLeft;
        Check(x.Roll.TryRoll(),"projectile switch roll");
        foreach(var shot in new[]{p,q})Check(shot.Alive&&shot.Form==PlaneId.Ocean,"ally/enemy projectile visualform follows actual world");
        Check(p.Weapon==WeaponKind.Spear&&!p.Enemy&&q.Enemy&&q.EnemyKind==EnemyProjectileKind.Bubble,"projectile allegiance andkind preserved");
        Check(Near(p.Damage,12)&&Near(q.Damage,8)&&Near(p.LifetimeLeft,pLife)&&Near(q.LifetimeLeft,qLife)&&p.HitIds.SequenceEqual(new[]{123}),"projectile damage life hit-history unchanged");
    }
    private static void PersistentFieldsSurvive()
    {
        var x=World(c=>c.Loadout.Sub=SubWeaponKind.GravityWell);Check(x.Roll.TryRoll(),"first blackhole roll");Check(x.SubWeapons.Anchors.Count==1,"first origin hole exists after switch");Ready(x);
        var old=x.SubWeapons.Anchors[0];x.Player.Teleport(new Vec2(7,4));Check(x.Roll.TryRoll(),"second blackhole roll");Check(x.SubWeapons.Anchors.Count==2,"oldhole retained, secondroll begins pair");Check(x.SubWeapons.Anchors.Any(p=>Same(p,old)),"oldhole wasn't wiped by samepair event");
        x.Plane.EnterPair(PlanePairId.OfficeDream);Check(x.SubWeapons.Anchors.Count==0,"differentpair removes old holes");
        var integrated=World(c=>c.Loadout.Main=WeaponKind.Spear);
        var marked=integrated.Monsters.SpawnKind(new Vec2(5,0),MonsterKind.Walker,0);marked.Hp=1;
        integrated.Weapons.OnProjectileHit(new ProjectileEntity{Weapon=WeaponKind.Spear,Damage=100,CarriedMarks=1},marked);
        Check(integrated.Weapons.Fields.Any(f=>f.Kind==WeaponFieldKind.GroundSpear),"real weapon system has ground spear before roll");
        int integratedRecalls=0;integrated.Events.Subscribe<SpearRecalledEvent>(_=>integratedRecalls++);
        Check(integrated.Roll.TryRoll()&&integrated.Plane.Active==PlaneId.Ocean,"real spear roll changes world");
        Check(integratedRecalls==1&&!integrated.Weapons.Fields.Any(f=>f.Kind==WeaponFieldKind.GroundSpear),"plane event does not erase ground spear before original burst recalls it");
        var y=World(c=>c.Loadout.Main=WeaponKind.Spear);var kit=new WeaponKit(y,y.Config.Arsenal);var spear=new SpearWeapon(kit);
        var target=y.Monsters.SpawnKind(new Vec2(5,0),MonsterKind.Walker,0);target.Hp=1;
        spear.OnHit(new ProjectileEntity{Damage=100,CarriedMarks=1},target);Check(spear.GroundSpearCount==1,"ground spear left by kill");
        y.Plane.Switch();Check(spear.GroundSpearCount==1,"ground spear survives withinpair switch event");int recalled=0;y.Events.Subscribe<SpearRecalledEvent>(_=>recalled++);spear.Burst();Check(recalled==1&&spear.GroundSpearCount==0,"retained ground spear still recalls");
        var target2=y.Monsters.SpawnKind(new Vec2(6,0),MonsterKind.Walker,0);target2.Hp=1;spear.OnHit(new ProjectileEntity{Damage=100,CarriedMarks=1},target2);y.Plane.EnterPair(PlanePairId.OfficeDream);Check(spear.GroundSpearCount==0,"ground spear clears acrosspair");
    }
}
