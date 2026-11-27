using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Whether a vision choice can change the pose parameters a history is sized for (B873 review 7, item 6): every model a
/// `ValidateModelIndex` draw can swap in, beside the model it replaces, through the install's own <see cref="IModelFacts.FactsOf"/>.
/// </summary>
/// <remarks>
/// **The set is finite and read from the SDK**: the server's `SetModelIndexOverride` callers (`entity_healthkit.h:44-168`,
/// `entity_ammopack.h:41-108`, `tf_tank_boss.cpp:106-394`, `props.cpp:1950-1953`), the `"weapons"` translation rows
/// (`tf_gamerules.cpp:17405-17424`) and the B.A.S.E. Jumper's two packs (`tf_item_wearable.cpp:479-480`). A pair whose
/// pose parameter counts or loop flags differ is one where the engine's draw-time `OnNewModel` would resize the history
/// the build sized at the update. **The control** is a model every install has with pose parameters, the Heavy's.
/// <code>
///   vision-poses
/// </code>
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class VisionPosesProbe : IProbe
{
    private static readonly (string From, string To)[] Pairs =
    [
        ("models/items/medkit_small.mdl", "models/items/medkit_small_bday.mdl"),
        ("models/items/medkit_medium.mdl", "models/items/medkit_medium_bday.mdl"),
        ("models/items/medkit_large.mdl", "models/items/medkit_large_bday.mdl"),
        ("models/items/medkit_small.mdl", "models/props_halloween/halloween_medkit_small.mdl"),
        ("models/items/medkit_medium.mdl", "models/props_halloween/halloween_medkit_medium.mdl"),
        ("models/items/medkit_large.mdl", "models/props_halloween/halloween_medkit_large.mdl"),
        ("models/items/ammopack_small.mdl", "models/items/ammopack_small_bday.mdl"),
        ("models/items/ammopack_medium.mdl", "models/items/ammopack_medium_bday.mdl"),
        ("models/items/ammopack_large.mdl", "models/items/ammopack_large_bday.mdl"),
        ("models/bots/boss_bot/carrier_parts.mdl", "models/bots/tw2/boss_bot/twcarrier_addon.mdl"),
        ("models/bots/boss_bot/boss_tank.mdl", "models/bots/tw2/boss_bot/boss_tank.mdl"),
        ("models/bots/boss_bot/boss_tank_damage1.mdl", "models/bots/tw2/boss_bot/boss_tank_damage1.mdl"),
        ("models/bots/boss_bot/boss_tank_damage2.mdl", "models/bots/tw2/boss_bot/boss_tank_damage2.mdl"),
        ("models/bots/boss_bot/boss_tank_damage3.mdl", "models/bots/tw2/boss_bot/boss_tank_damage3.mdl"),
        ("models/bots/boss_bot/boss_tank_part1_destruction.mdl", "models/bots/tw2/boss_bot/boss_tank_part1_destruction.mdl"),
        ("models/bots/boss_bot/tank_track_L.mdl", "models/bots/tw2/boss_bot/tank_track_L.mdl"),
        ("models/bots/boss_bot/tank_track_R.mdl", "models/bots/tw2/boss_bot/tank_track_R.mdl"),
        ("models/weapons/c_models/c_rainblower/c_rainblower.mdl", "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl"),
        ("models/weapons/c_models/c_lollichop/c_lollichop.mdl", "models/weapons/w_models/w_fireaxe.mdl"),
        ("models/player/items/demo/demo_bombs.mdl", "models/player/items/all_class/mtp_bottle_demo.mdl"),
        ("models/player/items/pyro/xms_pyro_bells.mdl", "models/player/items/all_class/mtp_bottle_pyro.mdl"),
        ("models/player/items/soldier/ds_can_grenades.mdl", "models/player/items/all_class/mtp_bottle_soldier.mdl"),
        ("models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack.mdl",
            "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack_open.mdl"),
    ];

    /// <inheritdoc/>
    public string Name => "vision-poses";

    /// <inheritdoc/>
    public string Summary => "pose parameters of every model a vision choice swaps in, beside its source (B873): vision-poses";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (new MapLocator(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder).FindGameFolder() is not { } folder)
        {
            output.WriteLine("The game could not be found.");
            return;
        }

        Content.Assets.StudioModelFacts facts = GameContent.Open(folder, NullLoggerFactory.Instance).ModelFacts;
        output.WriteLine($"CONTROL models/player/heavy.mdl: {Describe(facts.FactsOf("models/player/heavy.mdl"))}");
        int differ = 0;

        foreach ((string from, string to) in Pairs)
        {
            ModelFacts? source = facts.FactsOf(from);
            ModelFacts? target = facts.FactsOf(to);
            bool same = source is not null && target is not null
                && source.PoseParameterLoops.SequenceEqual(target.PoseParameterLoops);
            differ += same ? 0 : 1;
            output.WriteLine($"{(same ? "same  " : "DIFFER")} {from} {Describe(source)} -> {to} {Describe(target)}");
        }

        output.WriteLine($"{Pairs.Length} pairs, {differ} differ or lack facts");
    }

    private static string Describe(ModelFacts? facts) =>
        facts is null ? "(no facts)" : $"[{facts.PoseParameterLoops.Count}: {string.Join(',', facts.PoseParameterLoops.Select(loop => loop ? 'L' : '-'))}]";
}
