using Turn.Core;
using Turn.Systems;
using Turn.Weapons;

internal static class Program
{
    static int checks;
    static void Main()
    {
        SpawnContracts(); Trials(); Circle(); AutoRoll(); Exchange(); Sacrifice(); StateContracts(); Combat(); Pickup(); Integration();
        Console.WriteLine($"Altar checks passed ({checks} assertions).");
    }
    static ITurnContext World(Action<TurnConfig> edit=null)
    {
        var c=new TurnConfig(); c.Bounds=new BoundsRect(Vec2.Zero,new Vec2(100,100));
        c.Horde.BaseCount=0;c.Horde.CountPerWave=0;c.Horde.EliteFromWave=0;c.Horde.BossEveryWaves=0;
        c.Player.RegenAmount=0;c.Player.MaxHp=100;c.Altar.SpawnAttempts=100;
        edit?.Invoke(c);var x=TurnFactory.Create(c,921);x.Session.Start();return x;
    }
    static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static bool Near(float a,float b)=>MathF.Abs(a-b)<.002f;
    static AltarEntity Spawn(ITurnContext x,AltarKind kind)
    {
        var state=x.Altars.CaptureRunState();state.SeenKinds=Enumerable.Repeat(true,7).ToArray();state.SeenKinds[(int)kind-1]=false;state.SpawnClock=x.Config.Altar.SpawnInterval;
        x.Altars.RestoreRunState(state);x.Altars.SetSpawnRegion(new Vec2(-40,-40),new Vec2(40,40));x.Altars.Tick(.001f);
        var a=x.Altars.Active.Last();Check(a.Kind==kind,"deterministic unseen altar kind");return a;
    }
    static AltarEntity Begin(ITurnContext x,AltarKind kind)
    {
        var a=Spawn(x,kind);x.Player.Teleport(a.Position);Check(x.Altars.TryInteract(a.Id),"altar starts/accepts");return a;
    }
    static void SpawnContracts()
    {
        var x=World();Check(Near(x.Config.Altar.SpawnInterval,120),"default spawn120seconds");
        x.Altars.Tick(119);Check(x.Altars.Active.Count==0,"no view region no invisible spawn119");x.Altars.Tick(2);Check(x.Altars.Active.Count==0,"no view region no spawn even due");
        x.Altars.SetSpawnRegion(new Vec2(-10,-10),new Vec2(10,10));x.Altars.Tick(.01f);Check(x.Altars.Active.Count==1,"due spawn after visible region set");
        var a=x.Altars.Active[0];Check(Near(Vec2.Distance(a.Position,x.Player.State.Position),6),"spawn6units");Check(!x.Obstacles.Overlaps(a.Position,x.Config.Altar.SpawnClearance,ObstacleMask.Units),"spawn clear");
        Check(!x.Altars.TryInteract(a.Id),"far cannot activate");x.Player.Teleport(a.Position);Check(x.Altars.Nearest?.Id==a.Id,"nearby query");x.Player.State.InSubspace=true;Check(!x.Altars.TryInteract(a.Id),"no interaction during subspace");x.Player.State.InSubspace=false;
        var seen=new HashSet<AltarKind>{a.Kind};int firstId=a.Id;
        for(int i=0;i<6;i++){x.Altars.Tick(120);Check(x.Altars.Active.Count<=2,"max2 altars");Check(seen.Add(x.Altars.Active.Last().Kind),"prefer unseen through7");}
        Check(seen.Count==7,"all7before repeats");Check(x.Altars.Active.All(v=>v.Id!=firstId),"oldest replaced");
        var active=World();var trial=Begin(active,AltarKind.ReverseMovement);active.Altars.Tick(1);active.Config.Altar.SpawnInterval=.01f;active.Altars.Tick(.01f);active.Altars.Tick(.01f);Check(active.Altars.Active.Any(v=>v.Id==trial.Id),"active trial protected from replacement");
        var blocked=World(c=>{foreach(var list in c.Obstacles)list.Add(new ObstacleData{Shape=ObstacleShape.Circle,Center=Vec2.Zero,Radius=20,Mask=ObstacleMask.Units});});
        blocked.Player.State.Position=Vec2.Zero;blocked.Altars.SetSpawnRegion(new Vec2(-30,-30),new Vec2(30,30));blocked.Altars.Tick(120);Check(blocked.Altars.Active.Count==0,"no placement in obstacles");
        var narrow=World();narrow.Altars.SetSpawnRegion(new Vec2(-1,-1),new Vec2(1,1));narrow.Altars.Tick(120);Check(narrow.Altars.Active.Count==0,"doesn't spawn outside visible region");
    }
    static void Trials()
    {
        foreach(var kind in new[]{AltarKind.ReverseMovement,AltarKind.RollOnly,AltarKind.AutoRoll,AltarKind.NoKill})
        {
            var x=World();var a=Begin(x,kind);Check(x.Altars.ReverseMovement==(kind==AltarKind.ReverseMovement),"reverse flag");Check(x.Altars.MovementLocked==(kind==AltarKind.RollOnly),"lock move flag");Check(x.Altars.ManualRollLocked==(kind==AltarKind.AutoRoll),"manual rollflag");Check(x.Altars.SuppressPlayerDamage==(kind==AltarKind.NoKill),"nokill flag");
            float duration=x.Altars.Trial.TimeLeft;x.Player.State.InSubspace=true;x.Altars.Tick(duration-.1f);Check(x.Altars.Trial!=null,"not early complete");x.Altars.Tick(.11f);Check(x.Altars.Trial==null&&!x.Altars.Active.Contains(a),"unscaled time completes during subspace");
            if(kind==AltarKind.ReverseMovement)Check(Near(x.Altars.MovementMultiplier,1.1f)&&Near(x.Altars.DamageMultiplier(WeaponKind.Blade),1.15f),"reverse rewards");
            if(kind==AltarKind.RollOnly)Check(Near(x.Altars.MovementMultiplier,1.18f)&&Near(x.Altars.RollDistanceMultiplier,1.4f)&&Near(x.Altars.GlobalLifesteal,.05f),"rollonly rewards");
            if(kind==AltarKind.AutoRoll)Check(Near(x.Altars.CooldownMultiplier(WeaponKind.Blade),.8f),"autorollreward");
            if(kind==AltarKind.NoKill)Check(Near(x.Altars.HitStunFor(0),.5f)&&Near(x.Altars.HitStunFor(2),.1f),"nokill stuns reward");
        }
        var retry=World();var t=Begin(retry,AltarKind.ReverseMovement);retry.Altars.Tick(2);retry.Altars.CancelTrial();Check(retry.Altars.Trial==null&&!retry.Altars.ReverseMovement&&retry.Altars.Active.Contains(t),"cancel resets ready altar and limits");Check(retry.Altars.TryInteract(t.Id)&&Near(retry.Altars.Trial.TimeLeft,15),"retry startsfresh");retry.Combat.DamagePlayer(1000,DamageSource.Monster);Check(!retry.Player.State.Alive&&retry.Altars.Trial==null,"death clears trial no revival");Check(!retry.Altars.TryInteract(t.Id),"dead cannot reactivate");
        var reverse=World();Begin(reverse,AltarKind.ReverseMovement);var p=reverse.Player.State.Position;reverse.Player.SetMoveInput(Vec2.Right);reverse.Player.Tick(.1f);Check(reverse.Player.State.Position.X<p.X,"actual input reversed");
        var locked=World();Begin(locked,AltarKind.RollOnly);p=locked.Player.State.Position;locked.Player.SetMoveInput(Vec2.Right);locked.Player.Tick(.1f);Check(Near(locked.Player.State.Position.X,p.X)&&locked.Player.State.Facing.X>0,"rollonly no regular move preserves facing");Check(locked.Roll.TryRoll(),"rollonly normal roll works");locked.Player.Tick(.1f);Check(locked.Player.State.Position.X>p.X,"rollonly displacement works");
    }
    static void Circle()
    {
        var x=World(c=>{c.Altar.CircleSpeed=0;c.Altar.CircleRadius=1;});var a=Begin(x,AltarKind.MovingCircle);Check(x.Altars.Trial.TimeLeft<0,"circle no total time");x.Altars.Tick(5);Check(Near(x.Altars.Trial.Progress,5),"circle plus1persec");x.Player.Teleport(a.Position+new Vec2(3,0));x.Altars.Tick(2);Check(Near(x.Altars.Trial.Progress,3),"circleminus1persec");x.Altars.Tick(20);Check(x.Altars.Trial!=null&&Near(x.Altars.Trial.Progress,0),"circle floor0 no timeout");x.Player.Teleport(a.Position);x.Altars.Tick(15);Check(x.Altars.Trial==null&&Near(x.Altars.PickupMultiplier,2),"circle finishes15pickupdouble");
        var y=World(c=>{c.Altar.CircleRadius=0;c.Altar.CircleSpeed=1;});a=Begin(y,AltarKind.MovingCircle);var before=y.Altars.Trial.CirclePosition;y.Altars.Tick(.5f);var now=y.Altars.Trial.CirclePosition;Check(Vec2.Distance(before,now)<=.501f&&Vec2.Distance(a.Position,now)<=6.001f,"circle moves slowly bounded");
    }
    static void AutoRoll()
    {
        var x=World();Begin(x,AltarKind.AutoRoll);x.Player.State.RollCooldownLeft=100;Check(!x.Roll.TryRoll(),"manual locked");x.Altars.Tick(3.49f);Check(!x.Altars.ConsumeAutoRollRequest(),"noauto before3.5");x.Altars.Tick(.02f);Check(x.Altars.ConsumeAutoRollRequest()&&!x.Altars.ConsumeAutoRollRequest(),"auto one-shot request");Check(x.Roll.TryForcedRoll(),"forced ignorescd/manual lock");Check(!x.Roll.TryForcedRoll(),"forced no overlap subspace");x.Altars.Tick(3.5f);Check(!x.Altars.ConsumeAutoRollRequest(),"active subspace skips auto request");
        var y=World(c=>c.Loadout.Scheme=LoadoutScheme.DualMain);Begin(y,AltarKind.AutoRoll);int rolls=0,bursts=0;var before=y.Loadout.Equipped;y.Events.Subscribe<RollPerformedEvent>(_=>rolls++);y.Events.Subscribe<SubspaceEnteredEvent>(_=>bursts++);y.Player.State.RollCooldownLeft=100;y.Session.Tick(3.51f);Check(rolls==1&&bursts==1&&y.Loadout.Equipped!=before,"session forced roll emits complete burst and swaps mains");
    }
    static void Exchange()
    {
        var x=World(c=>c.Loadout.Scheme=LoadoutScheme.DualMain);x.Progression.DebugSetLevel(BuildId.WaterAmmo,2);x.Progression.DebugSetLevel(BuildId.WaterRate,1);x.Progression.DebugSetLevel(BuildId.SpearRate,2);x.Progression.DebugSetLevel(BuildId.DroneDamage,1);var a=Spawn(x,AltarKind.WeaponExchange);x.Player.Teleport(a.Position);var before=x.Loadout.Equipped;var standby=x.Loadout.Standby;
        Check(x.Altars.CanInteract(a.Id,out _)&&x.Loadout.Equipped==before,"availability never performs exchange without accepting");Check(x.Altars.TryInteract(a.Id),"exchangeaccept");var target=x.Loadout.Equipped;Check(target!=before&&target!=standby&&!WeaponKinds.IsRetired(target),"candidate different supported nonretired");Check(Total(x,before)==0&&Total(x,target)==3,"source3levels all transfer no loss");Check(x.Progression.GetLevel(BuildId.SpearRate)==2&&x.Progression.GetLevel(BuildId.DroneDamage)==1,"standby and sub untouched");Check(Near(x.Altars.DamageMultiplier(target),1.2f)&&Near(x.Altars.DamageMultiplier(before),1),"exchange damage bound target");Check(Near(x.Altars.CooldownMultiplier(target),.85f)&&Near(x.Altars.CooldownMultiplier(before),1),"exchangecd target");
        var full=World();for(int i=0;i<BuildIds.Count;i++){var id=(BuildId)i;if(!BuildIds.IsSub(id))full.Progression.DebugSetLevel(id,full.Progression.MaxLevel(id));}a=Spawn(full,AltarKind.WeaponExchange);full.Player.Teleport(a.Position);before=full.Loadout.Equipped;int total=Total(full,before);Check(!full.Altars.TryInteract(a.Id)&&full.Altars.Active.Contains(a)&&Total(full,before)==total,"nocapacity leavesaltar/levels");
        var transfer=World();Check(!transfer.Progression.CanTransferBuilds(WeaponKind.WaterGun,WeaponKind.WaterGun),"same target rejected");Check(!transfer.Progression.CanTransferBuilds(WeaponKind.WaterGun,WeaponKind.Palm),"retired target rejected");
    }
    static int Total(ITurnContext x,WeaponKind kind)=>Enumerable.Range(0,BuildIds.Count).Where(i=>!BuildIds.IsSub((BuildId)i)&&BuildIds.WeaponOf((BuildId)i)==kind).Sum(i=>x.Progression.GetLevel((BuildId)i));
    static void Sacrifice()
    {
        var x=World();Begin(x,AltarKind.HealthSacrifice);Check(Near(x.Player.State.MaxHp,90)&&Near(x.Player.State.Hp,90)&&Near(x.Altars.MovementMultiplier,1.5f),"sacrifice maxHP/clamphp/move");Begin(x,AltarKind.HealthSacrifice);Check(Near(x.Player.State.MaxHp,80)&&Near(x.Altars.MovementMultiplier,2),"repeat additive50");x.Player.SetLevelStats(104,5);Check(Near(x.Player.State.MaxHp,84),"level growth retains maxhp penalty");
        var low=World(c=>c.Player.MaxHp=10);var a=Spawn(low,AltarKind.HealthSacrifice);low.Player.Teleport(a.Position);Check(!low.Altars.TryInteract(a.Id)&&Near(low.Player.State.MaxHp,10)&&low.Altars.Active.Contains(a),"cannot below1 no sacrifice consumption");
    }
    static void StateContracts()
    {
        var x=World();Begin(x,AltarKind.ReverseMovement);x.Altars.Tick(15);Begin(x,AltarKind.ReverseMovement);x.Altars.Tick(15);Check(Near(x.Altars.MovementMultiplier,1.2f)&&Near(x.Altars.DamageMultiplier(WeaponKind.Blade),1.3f),"repeated additive rewards");
        Begin(x,AltarKind.RollOnly);var state=x.Altars.CaptureRunState();float clock=state.SpawnClock;x.Events.Publish(new LevelClearedEvent());Check(x.Altars.Active.Count==0&&x.Altars.Trial==null&&!x.Altars.MovementLocked,"levelclear removes trial/temp/altars");Check(Near(x.Altars.MovementMultiplier,1.2f)&&Near(x.Altars.CaptureRunState().SpawnClock,clock),"levelclear retains reward and spawnclock");
        var snap=x.Altars.CaptureRunState();snap.MoveBonus=77;snap.SeenKinds[0]=false;snap.WeaponDamageBonuses[0]=99;Check(Near(x.Altars.MovementMultiplier,1.2f)&&x.Altars.CaptureRunState().SeenKinds[0],"capture deepclone");
        snap=new AltarRunState{MoveBonus=.3f,CooldownReduction=1.5f,WeaponDamageBonuses=new float[]{.2f},SeenKinds=new bool[]{true}};x.Altars.RestoreRunState(snap);snap.MoveBonus=44;snap.WeaponDamageBonuses[0]=44;Check(Near(x.Altars.MovementMultiplier,1.3f)&&Near(x.Altars.DamageMultiplier(WeaponKind.WaterGun),1.2f),"restore deepclone and arrays resize");Check(Near(x.Altars.CooldownMultiplier(WeaponKind.Blade),.2f),"cooldown80cap");
    }
    static MonsterEntity Monster(ITurnContext x,int rank=0){var m=x.Monsters.SpawnKind(x.Player.State.Position+new Vec2(2,0),MonsterKind.Walker,rank);m.MaxHp=m.Hp=1000;return m;}
    static void Combat()
    {
        var x=World();x.Player.State.Hp=50;var state=new AltarRunState{DamageBonus=.15f,GlobalLifesteal=.05f,HitStunRewards=1};state.WeaponDamageBonuses[(int)WeaponKind.Blade]=.2f;x.Altars.RestoreRunState(state);
        foreach(var source in new[]{DamageSource.Weapon,DamageSource.Burst,DamageSource.SubWeapon,DamageSource.Burn,DamageSource.Shockwave}){var m=Monster(x);float hp=x.Player.State.Hp;x.Combat.DamageMonsterForWeapon(m,10,source,WeaponKind.Blade);Check(Near(m.Hp,986.5f)&&Near(x.Player.State.Hp-hp,.675f),"globaldamage/lifesteal all player sources");Check(Near(m.StunLeft,.5f),"stun normal");m.StunLeft=.2f;x.Combat.DamageMonster(m,1,source);Check(Near(m.StunLeft,.2f),"stun no refresh active");}
        var boss=Monster(x,2);x.Combat.DamageMonster(boss,1,DamageSource.Weapon);Check(Near(boss.StunLeft,.1f),"boss short stun");var env=Monster(x);float hp0=x.Player.State.Hp;x.Combat.DamageMonster(env,10,DamageSource.Lava);Check(Near(env.Hp,990)&&Near(x.Player.State.Hp,hp0)&&env.StunLeft==0,"environment no player reward modifiers");
        var y=World();Begin(y,AltarKind.NoKill);y.Player.State.Hp=50;foreach(var source in new[]{DamageSource.Weapon,DamageSource.Burst,DamageSource.SubWeapon,DamageSource.Burn,DamageSource.Shockwave}){var m=Monster(y);var pos=m.Position;y.Combat.DamageMonster(m,10000,source);Check(m.Alive&&Near(m.Hp,1000)&&Vec2.Distance(m.Position,pos)>0,"nokill all player damage becomes knockback");}var e=Monster(y);y.Combat.DamageMonster(e,10000,DamageSource.Lava);Check(!e.Alive,"environment allowed kill during trial");Check(Near(y.Player.State.Hp,50),"zero damage no lifesteal");
    }
    static void Integration()
    {
        var x=World();Begin(x,AltarKind.ReverseMovement);Check(x.Roll.TryRoll(),"clock integration enter subspace");float left=x.Altars.Trial.TimeLeft;x.Session.Tick(.2f);Check(Near(x.Altars.Trial.TimeLeft,left-.2f),"session altar clock ignores subspace slow");
        x.Player.State.InSubspace=false;x.Player.State.IsRolling=false;x.Progression.AddXp(1000);x.Session.Tick(.01f);Check(x.Session.Phase==RunPhase.LevelUp,"fixture opens selection");left=x.Altars.Trial.TimeLeft;float clock=x.Altars.CaptureRunState().SpawnClock;x.Session.Tick(10);Check(Near(x.Altars.Trial.TimeLeft,left)&&Near(x.Altars.CaptureRunState().SpawnClock,clock),"selection phase freezes trial andspawn clock");
        var y=World();var r=new AltarRunState{DamageBonus=.1f,GlobalLifesteal=.05f};r.WeaponDamageBonuses[(int)WeaponKind.WaterGun]=.2f;y.Altars.RestoreRunState(r);y.Player.State.Hp=50;Check(y.Loadout.Equip(WeaponKind.Blade),"switch weapon source fixture");var m=Monster(y);var p=y.Projectiles.SpawnPlayer(WeaponKind.WaterGun,y.Player.State.Position,Vec2.Right, .1f,10,10);float hp=y.Player.State.Hp;y.Weapons.OnProjectileHit(p,m);float damage=1000-m.Hp;Check(Near(damage,10*y.Config.Arsenal.FixedDamageMultiplier*1.3f),"old projectile uses originating weapon exchange reward");Check(Near(y.Player.State.Hp-hp,damage*.05f),"old projectile global lifesteal");
        var sub=Monster(y);var kit=new WeaponKit(y,y.Config.Arsenal);float dealt=kit.Hit(sub,10,DamageSource.SubWeapon);Check(Near(dealt,10*y.Config.Arsenal.FixedDamageMultiplier*1.1f),"subweapon getsglobal not exchanged main bonus");
        var stun=World();Begin(stun,AltarKind.NoKill);stun.Altars.Tick(20);Begin(stun,AltarKind.NoKill);stun.Altars.Tick(20);Check(Near(stun.Altars.HitStunFor(0),1f)&&Near(stun.Altars.HitStunFor(2),.2f),"repeat stun rewards additive");
        var trades=World(c=>c.Altar.MaxAltars=7);trades.Altars.SetSpawnRegion(new Vec2(-40,-40),new Vec2(40,40));for(int i=0;i<7;i++)trades.Altars.Tick(120);Check(trades.Altars.Active.Count==7,"all7 coexist fixture");var trial=trades.Altars.Active.First(v=>v.Kind==AltarKind.ReverseMovement);var lockedTrial=trades.Altars.Active.First(v=>v.Kind==AltarKind.RollOnly);var trade=trades.Altars.Active.First(v=>v.Kind==AltarKind.HealthSacrifice);var exchange=trades.Altars.Active.First(v=>v.Kind==AltarKind.WeaponExchange);trades.Player.Teleport(trial.Position);Check(trades.Altars.TryInteract(trial.Id),"start trial withall7");trades.Player.Teleport(lockedTrial.Position);Check(!trades.Altars.TryInteract(lockedTrial.Id),"trial lock deterministic");trades.Player.Teleport(trade.Position);Check(trades.Altars.TryInteract(trade.Id)&&trades.Altars.Trial?.AltarId==trial.Id,"007 ignores trial lock preserves task");trades.Player.Teleport(exchange.Position);Check(trades.Altars.TryInteract(exchange.Id)&&trades.Altars.Trial?.AltarId==trial.Id,"006 ignores trial lock preserves task");
        var cap=World(c=>c.Altar.MaxAltars=3);var first=Begin(cap,AltarKind.ReverseMovement);cap.Config.Altar.SpawnInterval=.01f;for(int i=0;i<100&&cap.Altars.Active.Count<3;i++)cap.Altars.Tick(.01f);Check(cap.Altars.Active.Count==3,"lock fixture contains3");var other=cap.Altars.Active.FirstOrDefault(v=>v.Id!=first.Id&&v.Kind<=AltarKind.NoKill);if(other!=null){cap.Player.Teleport(other.Position);Check(!cap.Altars.TryInteract(other.Id),"second triallocked");}
    }
    static void Pickup()
    {
        var x=World();x.Altars.RestoreRunState(new AltarRunState{PickupBonus=1});var pos=x.Player.State.Position+new Vec2(4,0);x.Experience.SpawnOrb(pos,1);x.Experience.Tick(.01f);Check(x.Experience.Active[0].Magnetized,"pickup reward applies to attraction range");
    }
}
