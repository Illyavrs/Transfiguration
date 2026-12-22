using Illyaverse.Transfiguration;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Game.Beatmaps;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.UI;

namespace osu.Game.Rulesets.Transfiguration;

// Not a game mode. In a launcher session the guard is already active and keeps this type out of the
// ruleset store. When the player put the DLL in the rulesets folder, constructing it is what starts
// the connection, and being an available ruleset is what gives it a page in the game's settings.
// The game probes every ruleset at startup, so nothing here may throw for an empty beatmap.
public sealed class BridgeRuleset : Ruleset
{
    public BridgeRuleset() => Standalone.Start();

    public override string Description => "Illyaverse";
    public override string ShortName => RulesetVisibility.ShortName;
    // An empty value is how lazer spells "no particular API version": a routine API bump must not
    // disable the connection. The structural contracts decide whether the bridge can run.
    public override string RulesetAPIVersionSupported => string.Empty;
    public override IEnumerable<Mod> GetModsFor(ModType type) => Array.Empty<Mod>();
    public override Drawable CreateIcon() => new SpriteIcon { Icon = FontAwesome.Solid.Server };
    public override RulesetSettingsSubsection? CreateSettings() => Standalone.LibraryRoot is null ? null : new ServerSettingsSubsection(this);
    public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null) => throw new NotSupportedException("The Illyaverse connection is not playable.");
    public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap) => new NoConverter(beatmap, this);
    public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap) => new NoDifficulty(RulesetInfo, beatmap);

    private sealed class NoConverter(IBeatmap beatmap, Ruleset ruleset) : BeatmapConverter<HitObject>(beatmap, ruleset)
    {
        public override bool CanConvert() => false;
    }

    private sealed class NoDifficulty(IRulesetInfo ruleset, IWorkingBeatmap beatmap) : DifficultyCalculator(ruleset, beatmap)
    {
        protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills) => new(mods, 0);
        protected override IEnumerable<DifficultyHitObject> CreateDifficultyHitObjects(IBeatmap beatmap, Mod[] mods) => [];
        protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods) => [];
    }
}
