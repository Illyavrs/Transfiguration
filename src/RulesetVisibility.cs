using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using osu.Game.Rulesets;

namespace Illyaverse.Transfiguration;

// The DLL has to be an available ruleset for the game to show its settings, but it is not a mode.
// Only the places that list modes to choose from skip it; the store itself is unchanged.
internal static class RulesetVisibility
{
    internal const string ShortName = "illyaverse-transfiguration";
    private static readonly MethodInfo available = typeof(RulesetStore).GetProperty("AvailableRulesets")!.GetMethod!;

    internal static int Install()
    {
        var harmony = new Harmony("community.illyaverse.transfiguration.visibility");
        var rewritten = 0;
        foreach (var name in new[]
        {
            "osu.Game.Rulesets.RulesetSelector", "osu.Game.Overlays.Toolbar.ToolbarRulesetSelector",
            "osu.Game.Overlays.Settings.SettingsFooter", "osu.Game.Overlays.Settings.Sections.Input.KeyBindingPanel",
        })
        {
            var type = typeof(RulesetStore).Assembly.GetType(name);
            if (type is null) continue;
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() is null
                    || !PatchProcessor.GetOriginalInstructions(method).Any(calls)) continue;
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(RulesetVisibility).GetMethod(nameof(Rewrite), BindingFlags.Static | BindingFlags.NonPublic)!));
                rewritten++;
            }
        }
        return rewritten;
    }

    private static bool calls(CodeInstruction instruction) => (instruction.opcode == OpCodes.Callvirt || instruction.opcode == OpCodes.Call)
        && Equals(instruction.operand, available);

    // Not an iterator: the game enumerates this DLL's types before any code here runs, and a generated
    // IEnumerable<CodeInstruction> implementation would need Harmony before its resolver exists.
    private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original) => original.Select(instruction => calls(instruction)
        ? new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = typeof(RulesetVisibility).GetMethod(nameof(Playable), BindingFlags.Static | BindingFlags.NonPublic) }
        : instruction).ToList();

    private static IEnumerable<RulesetInfo> Playable(RulesetStore store) => store.AvailableRulesets.Where(ruleset => ruleset.ShortName != ShortName);
}
