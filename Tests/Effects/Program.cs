using Turn.Core;
using Turn.Systems;

internal static class Program
{
    private static int checks;

    private static void Main()
    {
        var arsenal = new ArsenalConfig { Effects = null };
        arsenal.Normalize();
        Check(arsenal.Effects.WaterBurst.Enabled && arsenal.Effects.WaterBurst.FramesPerSecond > 0, "old config gets effect defaults");
        arsenal.Effects.SharkShadow = null;
        arsenal.Normalize();
        Check(arsenal.Effects.SharkShadow != null, "missing nested group migrated");
        arsenal.Effects.WaterBurst.Opacity = 0;
        arsenal.Normalize();
        Check(arsenal.Effects.WaterBurst.Opacity == 0, "intentional zero opacity preserved");
        arsenal.Effects.GroundMarksVersion = 0;
        arsenal.Effects.WaterPuddleOpacity = 0; arsenal.Effects.SharkTrailOpacity = 0;
        arsenal.Normalize();
        Check(arsenal.Effects.WaterPuddleOpacity == .5f && arsenal.Effects.SharkTrailOpacity == .5f, "old serialized effects get visible half-opacity marks");
        arsenal.Effects.WaterPuddleOpacity = 0;
        arsenal.Normalize();
        Check(arsenal.Effects.WaterPuddleOpacity == 0, "explicitly hidden mark preserved after migration");

        var baseline = World(false);
        var changedVisuals = World(true);
        int starts = 0, ends = 0, shadows = 0;
        changedVisuals.Events.Subscribe<SwordDashStartedEvent>(e =>
        {
            starts++;
            Check(changedVisuals.Player.State.WeaponInvincible, "start event observes established invincibility");
            Check(e.Direction.X > .99f && MathF.Abs(e.Direction.Y) < .001f, "start event carries actual facing");
            Check(e.Width > 0, "start event carries real hit width");
        });
        changedVisuals.Events.Subscribe<SwordDashEvent>(e => ends++);
        changedVisuals.Events.Subscribe<ShadowStrikeEvent>(e => shadows++);
        int ammo = changedVisuals.Weapons.Ammo;
        for (int i = 0; i < 40; i++)
        {
            baseline.Weapons.Tick(.01f);
            changedVisuals.Weapons.Tick(.01f);
            Check(baseline.Player.State.Position.Equals(changedVisuals.Player.State.Position), "visual parameters do not change displacement");
            Check(baseline.Weapons.Ammo == changedVisuals.Weapons.Ammo, "visual parameters do not change ammo");
            Check(baseline.Monsters.Active[0].Hp == changedVisuals.Monsters.Active[0].Hp, "visual parameters do not change damage");
        }
        Check(starts == 1 && ends == 1, "one start and one end fact per dash");
        Check(changedVisuals.Weapons.Ammo == ammo - 1, "one real attack consumed");
        Check(changedVisuals.Roll.TryRoll(), "roll still succeeds after dash");
        Check(shadows == 1, "burst still replays the original single trail");
        Check(starts == 1, "shadow visual does not introduce another player dash");
        Console.WriteLine($"Effect integration core checks passed ({checks} assertions). Unity rendering/lifecycle requires Play-mode verification.");
    }

    private static ITurnContext World(bool changeVisuals)
    {
        var config = new TurnConfig();
        config.Horde.BaseCount = 0; config.Horde.CountPerWave = 0;
        config.Loadout.Main = WeaponKind.Sword;
        foreach (var kind in config.Horde.Kinds) kind.MaxHp = 10000;
        if (changeVisuals)
        {
            config.Arsenal.Effects.SharkDash.Enabled = false;
            config.Arsenal.Effects.SharkDash.SizeMultiplier = 100;
            config.Arsenal.Effects.SharkShadow.Duration = 10;
            config.Arsenal.Effects.FullscreenUseFlash = true;
        }
        var ctx = TurnFactory.Create(config, 61206);
        ctx.Session.Start();
        ctx.Monsters.SpawnKind(ctx.Player.State.Position + Vec2.Right * 3, MonsterKind.Walker, 0);
        return ctx;
    }

    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }
}
