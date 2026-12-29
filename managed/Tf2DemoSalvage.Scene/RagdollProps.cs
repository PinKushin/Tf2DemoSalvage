using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Scene.DamageCustoms;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Turns the corpses a demo describes into props the scene can draw (B315).
/// </summary>
/// <remarks>
/// **A corpse cannot be made in Core where every other prop is, and the reason is
/// the layering rather than the format.** A prop is built by the host, which takes
/// nothing but the demo's bytes — deliberately, so decoding runs on a machine with no TF2 installed
/// (`docs/memory/ci-is-the-machine-without-tf2.md`). A corpse's model is not in the demo at all; it
/// is derived from `m_iClass` through `scripts/playerclasses/*.txt` inside the game's VPKs. So the
/// decode carries the class and this layer, which may open the install, turns it into a prop.
///
/// **What the engine draws and this does not, stated rather than left to be discovered:**
///
/// - **The physics.** 75% of corpses are `InitAsClientRagdoll` and fall where the solver puts them;
///   this holds the networked `m_vecRagdollOrigin`. See D136 for why the 25/75 split itself is not
///   an open question, and B58 for the physics.
/// - **`m_nBody`**, copied off the player under `if ( !m_bFeignDeath || m_bWasDisguised )`
///   (`c_tf_player.cpp:790-793`), and the `RagdollSpawn` sequence, which needs the model opened and
///   so sits further down the render path than this.
///
/// **The fade is NOT among them, and the measurement is why.** It looked like a detail worth
/// deferring — until ending a corpse at its entity's lifetime was measured at 57 bodies on the map
/// at once against a twelve-player roster. `RagdollFade` carries `C_TFRagdoll::ClientThink`'s rule
/// and is what makes this a feature rather than a defect.
/// </remarks>
public static class RagdollProps
{
    /// <summary>Fills a buffer with the corpses present at a tick.</summary>
    /// <param name="corpses">Every corpse the demo described.</param>
    /// <param name="tick">The moment being shown.</param>
    /// <param name="modelForClass">The class table — an index in, a model name out.</param>
    /// <param name="fade">When each corpse expires, or null to keep every one the demo describes.</param>
    /// <param name="visible">
    /// Which entities were visible on the previous frame — the engine's own arrangement, since
    /// <c>IsVisible()</c> reports the last render. Null treats every corpse as unseen, which is the
    /// safe direction: it expires them on the long timer rather than keeping them for ever.
    /// </param>
    /// <param name="into">The buffer to append to; NOT cleared.</param>
    /// <param name="items">
    /// The econ schema, or null when the install is unread. Two of the engine's five wearable skips
    /// need it — see <see cref="Skipped"/> — and both of its defaults are to KEEP, so a null schema
    /// draws too much rather than too little.
    /// </param>
    /// <param name="gibsOf">
    /// Resolves a class model's <c>break</c> list, or null when models are not open yet (B371). A
    /// gibbed corpse with no list draws NOTHING rather than falling back to its body: the engine has
    /// already removed that body, so drawing it would be a divergence rather than a graceful
    /// degradation.
    /// </param>
    /// <param name="intervalPerTick">
    /// Seconds per tick, so a gib's own <c>fadetime</c> can be measured from its corpse's death.
    /// Zero disables the fade, which is what a caller with no clock should get.
    /// </param>
    /// <param name="appearance">
    /// What each worn item hides, for the corpse's own <c>m_nBody</c> (B395). Null draws every
    /// part's first alternative, which is what a viewer with no install can say.
    /// </param>
    /// <param name="bodygroups">
    /// The class model's part table, which turns a bodygroup NAME into its index. Null for the
    /// same reason, and the two travel together — one without the other answers nothing.
    /// </param>
    /// <param name="recorder">
    /// A point-of-view demo's recorder, whose own decapitated head his death cam hides (B746); null for SourceTV.
    /// </param>
    /// <param name="clock">
    /// The client's clock every corpse's age is counted on (B880 review 14, item 1): the cloak, dissolve and alpha fades
    /// step `gpGlobals->frametime` and the death delay, gib and fade timers read `gpGlobals->curtime` (c_tf_player.cpp:1394,
    /// 1429-1481, 1518, 1538, 1549; c_gib.cpp:85-120; c_baseanimating.cpp:540), which a server pause holds. The frametime
    /// steps run on <see cref="ClientClock.ClientTickAt"/>; the curtime timers on <see cref="ClientClock.CurTickAt"/>, which a
    /// slam also moves (item 5). Null for one that never pauses.
    /// </param>
    /// <param name="gearVision">
    /// The vision flags a corpse took its gear's models with (<see cref="SceneRagdoll.GearVision"/>);
    /// null for none.
    /// </param>
    /// <param name="skins">What each worn item's own `GetSkin()` says (B1002); null draws the corpse's team's.</param>
    /// <returns>How many were appended.</returns>
    /// <remarks>
    /// **Appended rather than cleared, because this runs after the props.** The scene's buffer is
    /// filled by `DemoMoments.PropsInto`, which clears it as its first act; clearing again here would
    /// throw away every prop in the scene and leave a match containing nothing but its dead.
    ///
    /// **Two bounds, and only the second is what a viewer sees.** The entity's window
    /// (`FirstTick`..`LastTick`) says when the demo described the corpse at all; `RagdollFade` says
    /// when the client would still have been drawing it. The first alone admits far more bodies
    /// than TF2 ever shows, because the server keeps one ragdoll per player until that player next
    /// dies — 57 at once, measured. The second alone would draw corpses the demo never mentioned.
    /// </remarks>
    public static int Fill(
        IReadOnlyList<SceneRagdoll> corpses,
        double tick,
        Func<int, string?> modelForClass,
        ICollection<SceneProp> into,
        RagdollFade? fade = null,
        IReadOnlySet<int>? visible = null,
        ItemSchema? items = null,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf = null,
        float intervalPerTick = 0f,
        IPlayerAppearance? appearance = null,
        IModelBodygroups? bodygroups = null,
        int? recorder = null,
        ClientClock? clock = null,
        Func<SceneRagdoll, (int Vision, int WeaponVision)>? gearVision = null,
        ItemSkin? skins = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(modelForClass);
        ArgumentNullException.ThrowIfNull(into);

        int drawn = 0;

        for (int at = 0; at < corpses.Count; at++)
        {
            drawn += Emit(
                corpses, at, tick, modelForClass, into, fade, visible, items, gibsOf, intervalPerTick, appearance, bodygroups,
                recorder, clock ?? ClientClock.None, gearVision, skins);
        }

        return drawn;
    }

    /// <summary>One corpse as the client's physics takes it at its death (<see cref="ClientCorpses"/>): its own body, or each of its pieces.</summary>
    /// <param name="corpses">Every corpse the demo described.</param>
    /// <param name="at">Its place among them.</param>
    /// <param name="modelForClass">The class table.</param>
    /// <param name="items">The econ schema, or null.</param>
    /// <param name="gibsOf">A class model's break list, or null.</param>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="clock">The client's clock; null for one that never pauses.</param>
    /// <returns>Each body, with a piece's `fadetime`; 0 for one that lasts as long as its corpse.</returns>
    /// <remarks>
    /// **The props are <see cref="Fill"/>'s own, emitted at the death tick with no fade**: the fade shortens what is DRAWN, not what
    /// is simulated (D181). Wearables are not bodies and are left out.
    /// </remarks>
    public static IReadOnlyList<(SceneProp Body, float FadeTime)> BodiesOf(
        IReadOnlyList<SceneRagdoll> corpses,
        int at,
        Func<int, string?> modelForClass,
        ItemSchema? items = null,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf = null,
        float intervalPerTick = 0f,
        ClientClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(modelForClass);

        SceneRagdoll corpse = corpses[at];
        List<SceneProp> emitted = [];
        Emit(
            corpses, at, corpse.FirstTick, modelForClass, emitted, fade: null, visible: null, items, gibsOf, intervalPerTick, appearance: null,
            bodygroups: null, recorder: null, clock ?? ClientClock.None);

        List<(SceneProp, float)> bodies = [];
        foreach (SceneProp prop in emitted)
        {
            if (prop.ClassName == RagdollClassName)
            {
                bodies.Add((prop, 0f));
            }
            else if (IsGib(prop.ClassName))
            {
                bodies.Add((prop, FadeTimeOf(corpse, at, prop, modelForClass, gibsOf)));
            }
        }

        return bodies;
    }

    /// <summary>A piece's own `fadetime`, seconds; 0 for one that lasts as long as its corpse.</summary>
    private static float FadeTimeOf(
        SceneRagdoll corpse, int at, SceneProp gib, Func<int, string?> modelForClass, Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf)
    {
        // The piece is indexed in the list it was thrown from, the model he was drawn as (`Broken`, B766), not the body's.
        if (gibsOf is null || RagdollAppearance.Of(corpse, modelForClass).Model is not { } model ||
            Broken(corpse, model, modelForClass) is not { } broken)
        {
            return 0f;
        }

        // A fade that is no number lasts the entity.
        float fadeTime = gibsOf(broken)[gib.EntityIndex - GibEntityIndex(at, 0)].FadeTime;
        return float.IsFinite(fadeTime) ? fadeTime : 0f;
    }

    /// <summary>One corpse's props at a tick — its body and wearables, or its gibs — appended to <paramref name="into"/>.</summary>
    private static int Emit(
        IReadOnlyList<SceneRagdoll> corpses,
        int at,
        double tick,
        Func<int, string?> modelForClass,
        ICollection<SceneProp> into,
        RagdollFade? fade,
        IReadOnlySet<int>? visible,
        ItemSchema? items,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf,
        float intervalPerTick,
        IPlayerAppearance? appearance,
        IModelBodygroups? bodygroups,
        int? recorder,
        ClientClock clock,
        Func<SceneRagdoll, (int Vision, int WeaponVision)>? gearVision = null,
        ItemSkin? skins = null)
    {
        SceneRagdoll corpse = corpses[at];

        if (tick < corpse.FirstTick)
        {
            return 0;
        }

        // Its age in ticks on the client's clocks, which a server pause holds (B880 review 14, item 1; `Fill`'s clock): the
        // frametime steps' (the cloak) and curtime's (the pieces' fades), which a slam also moves (item 5).
        double age = clock.ClientTickAt(tick) - clock.ClientTickAt(corpse.FirstTick);
        double curAge = clock.CurTickAt(tick) - clock.CurTickAt(corpse.FirstTick);

        // A piece is released the first frame curtime reaches its death time and never comes back (`physpropclientside.cpp:
        // 412-415`): its release reads the highest curtime since the death, its alpha curtime now (B880 review 15, item 2).
        double peakAge = clock.HighestCurTickBetween(corpse.FirstTick, tick) - clock.CurTickAt(corpse.FirstTick);

        // **One index per CORPSE, not per slot** (B318). Keying on the corpse's own entity index
        // would give the second occupant of a reused slot the first one's per-entity caches, and
        // two class models do not have the same bone count — which is the crash this fixes,
        // narrowed rather than removed. The position in the list is unique for the life of the
        // demo, which is what a per-entity cache needs.
        int drawnAs = FirstCorpseEntityIndex + at;

        if (drawnAs >= ViewmodelScene.ArmsEntityIndex)
        {
            // Past the range reserved for corpses. A match reaching this has about 2,000 dead,
            // some hours long; drawing one under a viewmodel's index would be worse than not
            // drawing it, and silently is the only option left at this point.
            return 0;
        }

        RagdollAppearance look = RagdollAppearance.Of(corpse, modelForClass);

        // The engine's own guard: no model means the whole block is skipped, skin included.
        if (look.Model is not { } model || look.Skin is not { } skin)
        {
            return 0;
        }

        // **The pieces on every exit, because they outlive the body** (B746): each is its own `C_PhysPropClientside`, released
        // by its own `fadetime` (`physpropclientside.cpp:412-433`), whatever becomes of the ragdoll entity or its fade. After
        // the body and what it wears, so a corpse's props keep their order.
        int Pieces() => Thrown(corpses, at, model, tick, (curAge, peakAge), modelForClass, gibsOf, intervalPerTick, recorder, into);

        // **A gibbed death draws PIECES and no body** (B371). `CreateTFGibs` spawns the gibs
        // and then removes the ragdoll outright — `EndFadeOut()`, or
        // `SetRenderMode( kRenderNone )` (`c_tf_player.cpp:1124-1133`) — so a corpse drawn here
        // as well would be a whole body standing inside its own remains. `m_bGib` was decoded
        // and read by NOTHING until this line, which is why it was.
        if (corpse.Gib || tick > corpse.LastTick)
        {
            return Pieces();
        }

        // **The entity's lifetime is the OUTER bound and the fade is the real one.** The server
        // keeps one ragdoll per player until that player next dies, so the window above admits
        // far more bodies than TF2 ever draws — 57 at once against a twelve-player roster,
        // measured. `RagdollFade` is `ClientThink`'s rule, which is what actually removes them.
        //
        // **Visibility is asked under the DRAWN index**, since that is what the renderer put in
        // the set — asking under the corpse's own slot would report every corpse unseen and
        // expire each one on the long timer, a fade that looks plausible and is never right.
        string? deathSequence = RagdollDeath.SequenceFor(corpse);
        int? limp = fade is not null && deathSequence is not null && bodygroups?.SequenceSeconds(model, deathSequence) is { } lasts
            ? RagdollDeath.EndsAt(corpse.FirstTick, lasts, fade.IntervalPerTick, clock, tick)
            : null;

        if (fade is not null &&
            fade.Gone(corpse, clock.CurTickAt(tick) * fade.IntervalPerTick,
                visible?.Contains(drawnAs) ?? false, clock.CurTickAt(corpse.FirstTick) * fade.IntervalPerTick,
                age * fade.IntervalPerTick, limp is { } ended ? clock.CurTickAt(ended) * fade.IntervalPerTick : null))
        {
            return Pieces();
        }

        // A forced fade's alpha, the body's alone: what it wears stays whole until `EndFadeOut` destroys it.
        byte? forced = fade?.AlphaOf(corpse);

        into.Add(new SceneProp(
            drawnAs,
            model,
            SceneMath.Classify(model),
            AsHeStood(corpse, model) with
            {
                Skin = skin,

                // **The player's bodygroups, copied at death** (B395,
                // `c_tf_player.cpp:790-793`). Zero until now, which showed every corpse with
                // the stock geometry its cosmetics are modelled to replace — a helmet under a
                // hat.
                //
                // **Computed from the corpse's OWN worn list, before the wearable skips**, so
                // the order matches the engine's: it copies the player's body at `:790` and
                // only refuses HEAD and MISC items at `:10206`. Taking the body from the
                // emitted props instead would apply the skip first and lose exactly the case
                // that matters — a decapitated corpse keeps the hidden-head bodygroup its hat
                // imposed, which is what makes a headless corpse a real TF2 look.
                Body = BodyAtDeath(corpse, model, appearance, bodygroups),

                // The head taken off where the bones are built (`BuildDecapitatedTransformations`, B746).
                Decapitated = IsDecapitation(corpse),

                // And a guitar smash's neck compressed there (`BuildNeckScaleTransformations( …, GetClass() )`, B762).
                // A corpse of no known class never gets here: it has no model to draw.
                HeadSmashClass = IsHeadSmash(corpse) && corpse.PlayerClass is { } smashed ? smashed : null,

                // `SetRenderMode( kRenderTransAlpha )` with the first alpha it takes off (`c_tf_player.cpp:1520-1521`).
                RenderMode = forced < byte.MaxValue ? RenderModes.TransAlpha : RenderModes.Normal,
                RenderAlpha = forced ?? byte.MaxValue,

                // `RemoveAllDecals()` as it begins (`:1540`). *Interpolated:* hidden rather than freed, since what is in view is
                // the watcher's and the pool the host's, so they count against the pool until the corpse's entity goes.
                DropsDecals = forced is not null,
            },
            ClassName: RagdollClassName,

            // **The death animation, decided here and resolved where models are open** (B323).
            // Null for the great majority: only a headshot, a decapitation or a backstab is
            // eligible at all, and three quarters of those discard it on the draw.
            DeathSequence: deathSequence,

            // **The gold or ice VMT, replacing every material the model has** (B325).
            //
            //     m_MaterialOverride.Init( materialOverrideFilename, TEXTURE_GROUP_CLIENT_EFFECTS );
            //
            // `c_tf_player.cpp:980`. Null for every corpse in this corpus — 0 of 566 measured —
            // which is why the decode was authored a specimen rather than tested on a demo.
            MaterialOverride: look.Material,

            // **When it died, which is when its physics starts** (B58). See `SceneProp`.
            FirstTick: corpse.FirstTick,

            // **And how it died, which is what makes it fly** (B58). Decoded since the corpse
            // reader was written and read by nothing until the simulation existed to want it.
            Force: corpse.Force,
            ForceBone: corpse.ForceBone,

            // How he moved, and not `m_vecRagdollVelocity`, which has the blow in it already (B1093).
            RagdollVelocity: corpse.Motion,

            // **A Your Eternal Reward victim fades out over a second** — `m_bCloaked`, ramped by
            // `ClientThink` from the corpse's creation (`PlayerInvisibility.Ragdoll`). Zero without a clock.
            CorpseInvisibility: PlayerInvisibility.Ragdoll(
                corpse.Cloaked, (float)(age * intervalPerTick)),

            // `if ( m_bBurning ) m_flBurnEffectStartTime = gpGlobals->curtime`, as `CreateTFRagdoll` makes it (`c_tf_player.cpp:928-930`, B1092).
            CorpseBurningFor: corpse.Burning ? (float)(curAge * intervalPerTick) : null,

            // **The dead player's face** (B513, `C_TFRagdoll::SetupWeights`).
            FaceOf: corpse.PlayerIndex));

        int worn = Worn(corpse, drawnAs, at, into, items, look.Material, gearVision, skins, bodygroups);

        return 1 + worn + Pieces();
    }

    /// <summary>
    /// A corpse's thrown pieces at a tick: a gibbed death's every piece, or a decapitation's head — <c>CreateTFGibs</c> and
    /// <c>CreateTFHeadGib</c> (<c>c_tf_player.cpp:1088-1107</c>, <c>:1066-1083</c>), each by its own fade.
    /// </summary>
    /// <remarks>
    /// With no clock a piece never fades, so the ragdoll entity's window bounds it instead.
    /// </remarks>
    private static int Thrown(
        IReadOnlyList<SceneRagdoll> corpses,
        int at,
        string model,
        double tick,
        (double Now, double Peak) age,
        Func<int, string?> modelForClass,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf,
        float intervalPerTick,
        int? recorder,
        ICollection<SceneProp> into)
    {
        SceneRagdoll corpse = corpses[at];

        // The cheap tests first: most corpses throw nothing, and the guard walks the player's other corpses.
        if (!Throws(corpse) || (intervalPerTick <= 0f && tick > corpse.LastTick) ||
            !ThrowsPieces(corpses, at, modelForClass, gibsOf, intervalPerTick))
        {
            return 0;
        }

        if (Broken(corpse, model, modelForClass) is not { } broken)
        {
            return 0;
        }

        if (corpse.Gib)
        {
            return Gibs(corpse, at, broken, age, intervalPerTick, gibsOf, into);
        }

        // **The decapitated head, thrown beside the body** (B746): `CreateTFHeadGib` after `CreateTFRagdoll` when
        // `IsDecapitation()` (`c_tf_player.cpp:1240-1245`).
        if (!IsDecapitation(corpse) || HeadGib(corpse, at, broken, age, intervalPerTick, gibsOf) is not { } head)
        {
            return 0;
        }

        // **The recorder's own head is his death cam's eye, and it hides it** — `m_hHeadGib->AddEffects( EF_NODRAW )`
        // (`CalcDeathCamView`, `c_tf_player.cpp:7210`), never cleared, so still thrown and simulated but not drawn.
        // *Interpolated:* hidden from the death, where the engine hides it on the first death-cam frame — a recorder
        // enters `OBS_MODE_DEATHCAM` as he dies. A headshot decapitation has no `m_hHeadGib`, so it stays drawn.
        // Lifted `==` would call a corpse with no player SourceTV's recorder, both null.
        into.Add(recorder is { } local && corpse.PlayerIndex == local && ViewsFromItsHead(corpse)
            ? head with { Pose = head.Pose with { RenderMode = RenderModes.None } }
            : head);

        return 1;
    }

    /// <summary>
    /// Whether a corpse throws its pieces: <c>pPlayer->m_hFirstGib == NULL || m_bFeignDeath</c>
    /// (<c>c_tf_player.cpp:1070</c>, <c>:1102</c>).
    /// </summary>
    /// <remarks>
    /// <c>ClientPlayerRespawn</c> clears <c>m_hFirstGib</c> (<c>:7992-7994</c>), and only a feign death leaves its player
    /// alive, so the handle can be held at a death only through the run of feign deaths since his last respawn. Walked back
    /// from the latest: a feign death that threw set the handle to its first piece, or to null where its list has no head
    /// (<c>:7488</c>), and ends the walk; one that threw nothing left it as it was. *Interpolated:* a corpse that names no
    /// player throws, where the engine's <c>GetPlayer()</c> would be null and throw nothing — an old recording may not send
    /// the handle. With no clock a piece lasts its ragdoll entity's window.
    /// </remarks>
    private static bool ThrowsPieces(
        IReadOnlyList<SceneRagdoll> corpses,
        int at,
        Func<int, string?> modelForClass,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf,
        float intervalPerTick)
    {
        SceneRagdoll corpse = corpses[at];

        if (corpse.FeignDeath || corpse.PlayerIndex is not { } player)
        {
            return true;
        }

        int current = at;

        while (Before(corpses, current, player) is { } earlier && corpses[earlier].FeignDeath)
        {
            SceneRagdoll feigned = corpses[earlier];

            if (Throws(feigned))
            {
                return FirstPieceFade(feigned, modelForClass, gibsOf) is not { } fadeTime || (intervalPerTick > 0f
                    ? Fading(fadeTime, (corpse.FirstTick - feigned.FirstTick) * (double)intervalPerTick) <= 0f
                    : corpse.FirstTick > feigned.LastTick);
            }

            current = earlier;
        }

        return true;
    }

    /// <summary>
    /// The model a corpse breaks: <c>CreatePlayerGibs</c>' <c>bHasCustomModel ? custom : GetModelIndex()</c>
    /// (<c>c_tf_player.cpp:7453-7454</c>, B763), the custom model whatever the disguise drew; otherwise his drawn model,
    /// which <c>ValidateModelIndex</c> set: the dispenser crouched to an enemy, then the disguise's class to an enemy, then
    /// the ghost, then his class (`:8990-9022`, B766), captured at death. His class's model is the body's when he was not
    /// drawn as his disguise. Null for a disguise's class with no model, such as <c>TF_CLASS_UNDEFINED</c>:
    /// <c>GetPlayerClassData</c>'s empty name gives no model and so no pieces.
    /// </summary>
    private static string? Broken(SceneRagdoll corpse, string body, Func<int, string?> modelForClass)
    {
        if (corpse.CustomModel is { } custom)
        {
            return custom;
        }

        if (corpse.GibDispenser)
        {
            return Disguise.DispenserModel;
        }

        if (corpse.GibDisguiseClass is { } disguise)
        {
            return modelForClass(disguise);
        }

        return corpse.GibGhost ? PlayerProps.GhostOf(corpse.Team) : body;
    }

    /// <summary>`m_aGibs.Count() != 0`: whether what the player was drawn as has pieces, without which his hats do not fall either (<c>:7424-7426</c>, B1008).</summary>
    internal static bool HasPieces(
        SceneRagdoll corpse, Func<int, string?> modelForClass, Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf) =>
        RagdollAppearance.Of(corpse, modelForClass).Model is { } model && Broken(corpse, model, modelForClass) is { } broken &&
        gibsOf?.Invoke(broken) is { Count: > 0 };

    /// <summary>
    /// The dying player's place and animation, as `CreateTFRagdoll` copies them (`c_tf_player.cpp:757-766`, B316), when the corpse is the model he
    /// was posed on: the physics start from his bones (`:879-915`).
    /// </summary>
    /// <param name="corpse">His corpse.</param>
    /// <param name="model">The model asked about.</param>
    /// <returns>The pose; of a model he was not posed on, its first sequence.</returns>
    internal static ScenePose AsHeStood(SceneRagdoll corpse, string model)
    {
        HostPlayerPose? died = corpse.Died?.On(model);
        return new ScenePose
        {
            // Posed where he is (`:911`), or `SetAbsOrigin( /* m_vecRagdollOrigin : */ pPlayer->GetRenderOrigin() )` (`:772`, `:844`; B1094).
            X = corpse.Start.X,
            Y = corpse.Start.Y,
            Z = corpse.Start.Z,

            // `SetAbsAngles( pPlayer->GetRenderAngles() )` (`c_tf_player.cpp:750`).
            Pitch = corpse.Died?.RenderAngles.Pitch ?? 0f,
            Yaw = corpse.Yaw,
            Roll = corpse.Died?.RenderAngles.Roll ?? 0f,
            Sequence = died?.Sequence ?? 0,
            Cycle = died?.Cycle ?? 0f,
            PoseParameters = died?.PoseParameters ?? [],
            Layers = died?.Layers ?? [],
            HostBones = died?.Bones,
        };
    }

    /// <summary>The class a hat that fell off is filed under: its own client entity, which <see cref="ClientCorpses"/> holds and draws (B1008).</summary>
    public const string WearableGibClassName = "C_EconWearableGib";

    /// <summary>`StartFadeOut( 15.0f )` (`c_tf_player.cpp:7608`): seconds before a fallen hat fades, whatever `cl_ragdoll_fade_time` says.</summary>
    internal const float WearableFadeTime = 15f;

    /// <summary>A hat as `C_TFPlayer::DropWearable` makes it (`c_tf_player.cpp:7542-7621`, B1008): placed, thrown and spun.</summary>
    /// <param name="corpse">The corpse it falls from.</param>
    /// <param name="worn">What it was.</param>
    /// <param name="item">Its place in <see cref="SceneRagdoll.Gear"/>, which its random numbers are keyed on.</param>
    /// <param name="model">Its model.</param>
    /// <param name="number">Its number among all this client's.</param>
    /// <param name="at">Where its root bone was.</param>
    /// <returns>It, with its throw in `Force` and its spin in `RagdollVelocity`, as a piece has them.</returns>
    /// <remarks>
    /// The skin is the player's own `m_nSkin` and no item's (`:7607`), the team his (`:7597`), and no body group is set. Its angles are his render
    /// angles, a fast-culled merge's (`c_baseanimating.cpp:5989-5993`).
    /// </remarks>
    internal static SceneProp ThrownWearable(SceneRagdoll corpse, SceneWornItem worn, int item, string model, int number, System.Numerics.Vector3 at)
    {
        // Past every piece's own number, so that no hat is thrown as a piece is.
        int piece = MaximumGibsPerCorpse + item;
        return new SceneProp(
            ClientCorpses.FirstWearableEntityIndex + (number % ClientShells.Slots),
            model,
            SceneModelKind.Studio,
            new ScenePose
            {
                X = at.X,
                Y = at.Y,
                Z = at.Z,
                Pitch = corpse.Died?.RenderAngles.Pitch ?? 0f,
                Yaw = corpse.Yaw,
                Roll = corpse.Died?.RenderAngles.Roll ?? 0f,
                Skin = corpse.PlayerSkin,
            },
            OwnedBy: corpse.PlayerIndex,
            ClassName: WearableGibClassName,
            FirstTick: corpse.FirstTick,
            Force: Jittered(PlayerGibs.Velocity(corpse, piece), PlayerGibs.Jitter(corpse, piece)),
            RagdollVelocity: PlayerGibs.WearableSpin(corpse),
            SerialNumber: number / ClientShells.Slots,
            TeamNumber: corpse.Team,
            GibItem: worn.Item is { } own ? (own.DefinitionIndex, own.Wire) : null,
            WearerClass: corpse.PlayerClass);
    }

    /// <summary>Whether a corpse's death calls <c>CreatePlayerGibs</c>: a gibbing, or a decapitation's head.</summary>
    internal static bool Throws(SceneRagdoll corpse) => corpse.Gib || IsDecapitation(corpse);

    /// <summary>The same player's corpse made last before this one, or null.</summary>
    internal static int? Before(IReadOnlyList<SceneRagdoll> corpses, int at, int player)
    {
        SceneRagdoll corpse = corpses[at];
        int? found = null;

        for (int index = 0; index < corpses.Count; index++)
        {
            SceneRagdoll other = corpses[index];
            bool earlier = other.FirstTick < corpse.FirstTick || (other.FirstTick == corpse.FirstTick && index < at);

            if (index != at && other.PlayerIndex == player && earlier &&
                (found is not { } best || other.FirstTick > corpses[best].FirstTick ||
                    (other.FirstTick == corpses[best].FirstTick && index > best)))
            {
                found = index;
            }
        }

        return found;
    }

    /// <summary>The <c>fadetime</c> of the piece a corpse's <c>m_hFirstGib</c> holds: a whole gib's first, a head; null for none.</summary>
    private static float? FirstPieceFade(
        SceneRagdoll corpse, Func<int, string?> modelForClass, Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf)
    {
        if (RagdollAppearance.Of(corpse, modelForClass).Model is not { } model ||
            Broken(corpse, model, modelForClass) is not { } broken ||
            gibsOf?.Invoke(broken) is not { Count: > 0 } pieces)
        {
            return null;
        }

        if (corpse.Gib)
        {
            return pieces[0].FadeTime;
        }

        return IsDecapitation(corpse) && HeadPiece(corpse, pieces) is { } head ? pieces[head].FadeTime : null;
    }

    /// <summary>Hangs a corpse's cosmetics on it.</summary>
    /// <param name="corpse">The corpse.</param>
    /// <param name="drawnAs">The index the corpse itself is drawn under.</param>
    /// <param name="at">Its position in the list, which its wearables' indices are derived from.</param>
    /// <param name="into">The buffer to append to.</param>
    /// <param name="items">The econ schema, for the two skips that need it; null keeps everything.</param>
    /// <param name="material">
    /// The gold or ice VMT the corpse itself took, or null. **Passed in rather than re-derived**, so
    /// an item cannot disagree with the body it hangs on (B243).
    /// </param>
    /// <param name="gearVision">The flags a corpse took its gear with (<see cref="Fill"/>), or null.</param>
    /// <param name="skins">What each item's own `GetSkin()` says (<see cref="Fill"/>), or null.</param>
    /// <param name="bodygroups">Each item model's part table (<see cref="Fill"/>), or null.</param>
    /// <returns>How many were added.</returns>
    /// <remarks>
    /// **Bone-merged onto the corpse, which is how they were worn in life.** The engine builds a
    /// `C_EconWearableGib` per item and calls `MoveBoneAttachments` to bring them across
    /// (`c_tf_player.cpp:10169-10251`); here the model is simply re-attached to the corpse's own
    /// index, and the existing merge path matches the bones by name exactly as it does for a living
    /// player (`docs/memory/bone-merge-sends-no-position.md`).
    ///
    /// **Their indices are derived from the corpse's position and their own**, never from the
    /// wearable entity they came from — the same reasoning as B318. A hat borrowed its owner's
    /// index while its owner is alive and wearing another one, and `EntityModelSet` would be keying
    /// both to the same cache.
    ///
    /// **A gold or iced corpse repaints its cosmetics too, and the engine does it as a SECOND pass
    /// rather than by inheritance** (B325):
    ///
    /// <code>
    /// // override all of our wearables, too
    /// for ( C_BaseEntity *pEntity = ClientEntityList().FirstBaseEntity(); … )
    ///     if ( pEntity->GetFollowedEntity() == this )
    ///         if ( CEconEntity *pItem = dynamic_cast&lt; CEconEntity * &gt;( pEntity ) )
    ///             pItem->SetMaterialOverride( m_iTeam, materialOverrideFilename );
    /// </code>
    ///
    /// `c_tf_player.cpp:982-993`. Read-from-source. **The override is per renderable, not per
    /// entity** — that loop exists precisely because a hat is drawn by its own model call and would
    /// otherwise stay its own colour on a golden body. Its predicate is `GetFollowedEntity() == this`,
    /// which is the follow relation this method's props already stand in.
    /// </remarks>
    private static int Worn(
        SceneRagdoll corpse,
        int drawnAs,
        int at,
        ICollection<SceneProp> into,
        ItemSchema? items,
        string? material,
        Func<SceneRagdoll, (int Vision, int WeaponVision)>? gearVision,
        ItemSkin? skins,
        IModelBodygroups? bodygroups)
    {
        if (corpse.Worn is not { Count: > 0 } worn)
        {
            return 0;
        }

        // **The model each wearable's last `ValidateModelIndex` left, copied by name into its gib** (`c_tf_player.cpp:10219`,
        // `:10232`) with the flags of the render before the corpse was made — its own frame's for a revalidated corpse — the
        // same for either list (B873).
        (int vision, int weaponVision) = gearVision?.Invoke(corpse) ?? (0, 0);

        // **Decapitation drops the head and misc slots**, which is the engine's third skip:
        //
        //   if ( IsDecapitationCustomDamageType( pRagdoll->GetDamageCustom() ) )
        //   {
        //       int iLoadoutSlot = pEconItemView ? …GetDefaultLoadoutSlot() : LOADOUT_POSITION_INVALID;
        //       if ( iLoadoutSlot == LOADOUT_POSITION_HEAD || iLoadoutSlot == LOADOUT_POSITION_MISC )
        //           continue;
        //   }
        //
        // `c_tf_player.cpp:10208-10217`. A head that came off should not still be wearing the hat.
        // **Exactly the four `IsDecapitationCustomDamageType` names, read rather than inferred**
        // (`c_tf_player.cpp:10161-10167`). `TF_DMG_CUSTOM_HEADSHOT_DECAPITATION` is NOT among them
        // despite its name, and was in the first version of this line because the name reads like
        // it should be. A sniper's decapitating headshot keeps the hat.
        bool beheaded = corpse.DamageCustom is Decapitation
            or BarbarianSwing or DecapitationBoss or MerasmusDecapitation;

        int added = 0;

        for (int item = 0; item < worn.Count && item < MostWornPerCorpse; item++)
        {
            if (Skipped(worn[item], items, beheaded))
            {
                continue;
            }

            SceneWornItem wearing = worn[item];
            string model = wearing.Vision is { } choices
                ? choices.Resolve(wearing.Model, vision, weaponVision, wearing.ParachuteActive)
                : wearing.Model;
            into.Add(new SceneProp(
                FirstWornEntityIndex + (at * MostWornPerCorpse) + item,
                model,
                SceneMath.Classify(model),

                // **No transform of its own, and that is not an omission.** `FollowEntity` sets
                // `EF_BONEMERGE` and then zeroes the local origin and angles
                // (`baseentity_shared.cpp:2360-2371`), so a worn item never carries one — the
                // corpse's bones place it.
                // `pAttachment->m_nSkin = pItem->GetSkin()` (`c_tf_player.cpp:10239`).
                new ScenePose
                {
                    Skin = skins?.Corpse(wearing, corpse.Team ?? 0) ?? (corpse.Team == SceneTeams.Red ? 0 : 1),

                    // `UsesPerClassBodygroups( GetTeamNumber() )`, then `SetBodygroup( 1, pRagdoll->GetClass() - 1 )`, "Classes start
                    // at 1, bodygroups at 0" (`:10244-10249`). The player's team is the ragdoll's (`tf_player.cpp:15625`).
                    Body = wearing.ItemDefinitionIndex is { } definition && items?.UsesPerClassBodygroups(definition, corpse.Team ?? 0) == true
                        ? bodygroups?.SetBodygroup(model, 1, (corpse.PlayerClass ?? 0) - 1, 0) ?? 0
                        : 0,
                },
                AttachedTo: drawnAs,
                BoneMerged: true,
                OwnedBy: drawnAs,
                ClassName: WearableClassName,
                TeamNumber: corpse.Team,
                GibItem: wearing.Item is { } own ? (own.DefinitionIndex, own.Wire) : null,
                WearerClass: corpse.PlayerClass,

                // The corpse's own gold or ice, applied again here — `SetMaterialOverride` on each
                // followed econ entity, quoted above. Null for every ordinary corpse.
                MaterialOverride: material));

            added++;
        }

        return added;
    }

    /// <summary>The bodygroups the player had when this corpse was made — <c>m_nBody</c> (B395).</summary>
    /// <param name="corpse">The corpse, for its worn list and the feign-death guard.</param>
    /// <param name="model">The class model the corpse draws with.</param>
    /// <param name="appearance">The item schema's view of what each item hides, or null.</param>
    /// <param name="bodygroups">The model's own part table, or null.</param>
    /// <returns>The body, or 0 when the install cannot say.</returns>
    /// <remarks>
    /// **The engine copies the whole value off the living player** (`c_tf_player.cpp:790-793`):
    ///
    /// <code>
    /// if ( !m_bFeignDeath || m_bWasDisguised )
    /// {
    ///     pPlayer-&gt;RecalcBodygroupsIfDirty();
    ///     m_nBody = pPlayer-&gt;GetBody();
    /// }
    /// </code>
    ///
    /// **Recomputed from the corpse's worn list rather than carried on the record, because the
    /// computation needs `items_game.txt` and the decode layer has none** — the same split
    /// <see cref="SceneWornItem"/> exists for. The inputs are fixed at death, so the answer is the
    /// player's.
    ///
    /// **Before <see cref="Skipped"/>, deliberately.** The engine takes the body at `:790` and only
    /// refuses HEAD and MISC wearables at `:10206-10214`, so a decapitated corpse keeps the
    /// hidden-head bodygroup its hat imposed and loses the hat. Computing this from the props that
    /// survive the skip would invert that order and lose the one case the whole mechanism is about.
    ///
    /// **The feign-death guard is Valve's and is reproduced rather than simplified.** A feign death
    /// leaves the player alive, so there is no new body to copy — unless the spy was disguised,
    /// where the engine takes it anyway.
    ///
    /// **What this does NOT include, stated rather than left to be found:** bodygroups driven by
    /// the player's WEAPONS. `GetBody()` on the living player includes them, and a corpse's worn
    /// list is cosmetics only — `WornAtDeath` filters weapons out because
    /// `CreateBoneAttachmentsFromWearables` walks the econ wearable list (`c_tf_player.cpp:10178`).
    /// Eight shipped items set `DeployedOnly` and all eight are weapons, so the gap is exactly those
    /// and it needs the held weapon at the death tick, which no corpse record carries yet.
    /// </remarks>
    private static int BodyAtDeath(
        SceneRagdoll corpse,
        string model,
        IPlayerAppearance? appearance,
        IModelBodygroups? bodygroups)
    {
        // **Null is the no-install answer and it is 0, which is also the engine's starting value** —
        // `m_pOuter->m_nBody = 0` opens `RecalculatePlayerBodygroups`. A viewer with no
        // `items_game.txt` draws every part's first alternative, which is what it drew before this
        // existed.
        if (appearance is null || bodygroups is null || (corpse.FeignDeath && !corpse.WasDisguised))
        {
            return 0;
        }

        IReadOnlyList<SceneCarriedItem> carried = corpse.Carried ?? [];
        int body = 0;

        // **Three passes in Valve's order, not one loop** (`tf_player_shared.cpp:13693-13709`):
        //
        //     m_pOuter->m_nBody = 0;
        //     CTFWeaponBase::UpdateWeaponBodyGroups( m_pOuter, false );
        //     CEconWearable::UpdateWearableBodyGroups( m_pOuter );
        //     CTFWeaponBase::UpdateWeaponBodyGroups( m_pOuter, true );
        //
        // The order is only visible when two items touch the SAME part, and then it decides which
        // wins — so a single pass over one list agrees with the engine right up until it does not,
        // silently. `SetBodygroup` is last-writer-wins, which is what makes that possible.
        foreach (SceneCarriedItem item in carried)
        {
            if (item.Weapon)
            {
                body = PlayerProps.Bodygroup(
                    item.ItemDefinitionIndex, item.Deployed, appearance, bodygroups, model, body, corpse.Team ?? 0);
            }
        }

        foreach (SceneCarriedItem item in carried)
        {
            if (!item.Weapon)
            {
                // A wearable is never the active weapon, so it can never satisfy the deployed-only
                // guard — and none of the eight items that set the flag is a wearable.
                body = PlayerProps.Bodygroup(
                    item.ItemDefinitionIndex, deployed: false, appearance, bodygroups, model, body, corpse.Team ?? 0);
            }
        }

        // **The third pass is the deployed-only weapons**, and `PlayerProps.Bodygroup` already
        // refuses an item whose flag is set unless it is the one being held — so the first pass
        // above dropped exactly those, and this one applies them.
        foreach (SceneCarriedItem item in carried)
        {
            if (item is { Weapon: true, Deployed: true })
            {
                body = PlayerProps.Bodygroup(
                    item.ItemDefinitionIndex, deployed: true, appearance, bodygroups, model, body, corpse.Team ?? 0);
            }
        }

        // What his animations set over that (B963): a soldier killed as he reloads keeps the rocket in his hand.
        foreach ((string group, int value) in corpse.Died?.On(model)?.BodyEdits ?? [])
        {
            body = bodygroups.SetBodygroup(model, bodygroups.FindBodygroup(model, group), value, body);
        }

        return body;
    }

    /// <summary>Whether the engine would leave this item off the corpse.</summary>
    /// <param name="item">The worn item.</param>
    /// <param name="items">The econ schema, or null when the install is unread.</param>
    /// <param name="beheaded">Whether the death took the head off.</param>
    /// <returns>True to skip it.</returns>
    /// <remarks>
    /// **Two of `CreateBoneAttachmentsFromWearables`'s five skips, and both need `items_game.txt`**
    /// (B324) — which is why they were left out when the cosmetics first landed and why they are
    /// here rather than in the decode.
    ///
    /// **The drop-type skip** is `if ( pItem->GetDropType() >= ITEM_DROP_TYPE_DROP ) continue;`
    /// (`c_tf_player.cpp:10206`). Such an item becomes a falling gib through `DropWearable` instead
    /// of riding the corpse, so leaving it on is one item drawn twice. Measured: 463 of 11,497 item
    /// definitions declare it, 4%.
    ///
    /// **The decapitation skip** drops the HEAD and MISC slots — and HEAD is unreachable, which is
    /// Valve's own quirk rather than ours: `tf_item_schema.cpp:941-944` rewrites the exact
    /// lower-case string `"head"` to `"misc"` before the table lookup, with a case-SENSITIVE
    /// compare, so no item whose `item_slot` is spelled `head` can resolve to `LOADOUT_POSITION_HEAD`.
    /// Measured on the shipped schema: **0 of 11,497 items are HEAD and 9,536 are MISC.** So in
    /// practice a decapitation drops five sixths of a player's cosmetics, and the HEAD half of the
    /// engine's condition never fires.
    ///
    /// **An item the schema does not know is KEPT.** `pEconItemView` being null gives
    /// `LOADOUT_POSITION_INVALID`, which matches neither case, and a missing `drop_type` defaults to
    /// "stay attached". Both of the engine's defaults are to keep, so an unreadable install draws
    /// too much rather than too little.
    /// </remarks>
    private static bool Skipped(SceneWornItem item, ItemSchema? items, bool beheaded)
    {
        if (items is null || item.ItemDefinitionIndex is not { } definition)
        {
            return false;
        }

        if (items.DropType(definition) >= ItemSchema.DropTypeDrop)
        {
            return true;
        }

        return beheaded && items.DefaultLoadoutSlot(definition) is
            ItemSchema.LoadoutSlotHead or ItemSchema.LoadoutSlotMisc;
    }

    /// <summary>Most cosmetics one corpse's block of indices has room for.</summary>
    /// <remarks>
    /// **Eight, which is what the engine reserves.** `m_hRagWearables` is declared
    /// `RecvPropUtlVector( RECVINFO_UTLVECTOR( m_hRagWearables ), 8, … )` (`c_tf_player.cpp:535`) —
    /// the field itself is dead (nothing draws from it), but its width is Valve's own statement of
    /// how many a corpse can carry. Measured: 531 wearables across 150 corpses, 3.5 each.
    /// </remarks>
    private const int MostWornPerCorpse = 8;

    /// <summary>Where a corpse's cosmetics take their entity indices from.</summary>
    /// <remarks>
    /// **Its own range again, for B318's reason.** These are not the wearable entities the demo
    /// sent — those belong to a player who is alive again by now, wearing them — so borrowing their
    /// indices would key two different models to one per-entity cache. Above the corpses' own
    /// 2048..4095 and the viewmodel's 4096..4098, with room for eight per corpse.
    /// </remarks>
    private const int FirstWornEntityIndex = 8192;

    /// <summary>The server class a cosmetic arrives as.</summary>
    private const string WearableClassName = "CTFWearable";

    /// <summary>The server class a corpse arrives as.</summary>
    /// <remarks>
    /// **Public because the sequence a corpse rests in is decided where models are open**, which is
    /// `EntityModelSet.Occupy` and not here — and it has to recognise a corpse to
    /// do it (B316). A second literal there would be a second place to be wrong about the name.
    /// </remarks>
    public const string RagdollClassName = "CTFRagdoll";

    /// <summary>Where a drawn corpse's entity index starts, above every networked one.</summary>
    /// <remarks>
    /// **A corpse must not draw under the slot the demo gave it, and this is a crash rather than a
    /// nicety** (B318). `EntityModelSet` keys its per-entity caches — the pose, the skinning
    /// buffers — by entity index, and an index is reused: slot 752 is a corpse for a few seconds
    /// and something else before and after. The stale pose is sized for whichever model had more
    /// bones, and `Skinning` then indexes the new model's shorter bone list with it:
    /// `ArgumentOutOfRangeException`, on the first frame with a corpse in view.
    ///
    /// **The engine has the same problem and answers it by moving the corpse out of the networked
    /// index space.** `CreateTFRagdoll` ends with `m_nRenderFX = kRenderFxRagdoll` and
    /// `InitAsClientRagdoll` (`c_tf_player.cpp:883-921`), making the ragdoll a CLIENT-side entity;
    /// Source gives those indices at or above `MAX_EDICTS`, which is 2048 (`const.h:65-67`), while
    /// the client entity list holds `NUM_ENT_ENTRIES` = 8192. A client ragdoll therefore cannot
    /// share a slot with anything the server sends, which is exactly the guarantee needed here.
    ///
    /// 2048 is Valve's own boundary and leaves 2048..4095 for corpses, clear of the viewmodel's
    /// 4096..4098 — this project's own numbering, and the precedent for doing it at all.
    ///
    /// **The offset is the corpse's position in the list, not its entity index.** Moving the whole
    /// slot range up would leave two corpses that reused one slot still sharing a cache, and two
    /// class models do not have the same bone count — the same crash, reached less often, which is
    /// the worst kind of fix.
    /// </remarks>
    public const int FirstCorpseEntityIndex = 2048;

    /// <summary>The class every gib prop is filed under, as corpses have their own.</summary>
    public const string GibClassName = "CTFPlayerGib";

    /// <summary>Where gib indices start, clear of the corpses at 2048 and the viewmodel at 4096.</summary>
    /// <remarks>
    /// **The same reasoning as <see cref="FirstCorpseEntityIndex"/> and for the same crash.** A gib
    /// is a client-side object with per-entity caches keyed by index, and nine of them come from one
    /// corpse — so each needs a slot that nothing else can take. `NUM_ENT_ENTRIES` is 8192, so
    /// 4608 upward is free of the networked range, the corpses and the viewmodel alike.
    /// </remarks>
    public const int FirstGibEntityIndex = 4608;

    /// <summary>How many pieces one corpse may spawn, so the index space cannot be overrun.</summary>
    /// <remarks>
    /// TF2's classes declare nine; the cap is generous and exists so a stranger's `.phy` (D32)
    /// cannot walk a corpse's gibs into the next corpse's indices.
    /// </remarks>
    internal const int MaximumGibsPerCorpse = 32;

    /// <summary>The pieces one gibbed corpse is drawn as, in place of its body (B371).</summary>
    /// <param name="corpse">The corpse that gibbed.</param>
    /// <param name="at">Its place in the corpse list, which its pieces' indices are derived from.</param>
    /// <param name="model">Its class model, whose <c>.phy</c> declares the pieces.</param>
    /// <param name="age">
    /// Ticks since the corpse was made on curtime: now, for the alpha, and the highest yet, for the release, which is for good.
    /// </param>
    /// <param name="intervalPerTick">Seconds per tick, for the fade.</param>
    /// <param name="gibsOf">Resolves a model's break list, or null when models are not open.</param>
    /// <param name="into">Where the props are appended.</param>
    /// <returns>How many were added.</returns>
    /// <remarks>
    /// **Each piece is thrown by <see cref="PlayerGibs"/> and placed by physics afterwards.** The
    /// prop is emitted at the corpse's own origin because that is where `CreatePlayerGibs` spawns
    /// them — `breakablepropparams_t breakParams( vecOrigin, … )` — and the simulation moves it from
    /// there.
    ///
    /// **The fade is the piece's own, not the corpse's.** `fadetime` is 10 on every TF2 gib against
    /// `cl_ragdoll_fade_time`'s 15 for a body, so gibs leave first; a gib past its fade is simply
    /// not emitted, which is what `EndFadeOut` does to it.
    /// </remarks>
    private static int Gibs(
        SceneRagdoll corpse,
        int at,
        string model,
        (double Now, double Peak) age,
        float intervalPerTick,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf,
        ICollection<SceneProp> into)
    {
        if (gibsOf?.Invoke(model) is not { Count: > 0 } pieces)
        {
            // No list means the model is not open yet, or declares none. Drawing the body instead
            // would be worse than drawing nothing: the engine has already removed it.
            return 0;
        }

        double since = intervalPerTick > 0f ? age.Now * intervalPerTick : 0d;
        double released = intervalPerTick > 0f ? age.Peak * intervalPerTick : 0d;

        int drawn = 0;
        int count = Math.Min(pieces.Count, MaximumGibsPerCorpse);

        for (int piece = 0; piece < count; piece++)
        {
            // **Alive until `fadetime` plus a second, fading through that second** (B409): `StartFadeOut` sets
            // `m_fDeathTime = curtime + fadeTime + FADEOUT_TIME` and `ClientThink` releases the prop there
            // (`physpropclientside.cpp:412-433`).
            // Released for good once curtime reached the end (B880 review 15, item 2); drawn at curtime's alpha until then.
            if (Fading(pieces[piece].FadeTime, released) <= 0f)
            {
                continue;
            }

            float fading = Fading(pieces[piece].FadeTime, since);

            into.Add(GibProp(corpse, at, piece, pieces[piece], fading, GibClassName));

            drawn++;
        }

        return drawn;
    }

    /// <summary>One piece as a prop: created at the corpse's origin and render yaw, thrown and spun as <see cref="PlayerGibs"/> says.</summary>
    private static SceneProp GibProp(SceneRagdoll corpse, int at, int piece, PhysicsBreakPiece declared, float fading, string className) =>
        new(
            GibEntityIndex(at, piece),
            PhysicsModel.GibPath(declared.Model),
            SceneModelKind.Studio,
            new ScenePose
            {
                X = corpse.X,
                Y = corpse.Y,
                Z = corpse.Z,
                Yaw = corpse.Yaw,

                // `SetRenderMode( kRenderTransTexture )` and `SetRenderColorA( alpha * 256 )` once the fade begins
                // (`:420-424`); the byte conversion truncates, and 1.0 exactly — only reachable at the fade's first
                // instant — is held at 255 rather than wrapping.
                RenderMode = fading < 1f ? RenderTransTexture : 0,
                RenderAlpha = fading < 1f ? (byte)Math.Min(255f, fading * 256f) : (byte)255,
            },
            ClassName: className,
            FirstTick: corpse.FirstTick,

            // The piece's own throw, jittered as `BreakModelCreateSingle` jitters it, and the corpse's shared spin in
            // degrees a second — the two arguments of the `AddVelocity` the simulation stages them with (B409).
            Force: Jittered(PlayerGibs.Velocity(corpse, piece), PlayerGibs.Jitter(corpse, piece)),
            RagdollVelocity: PlayerGibs.Spin(corpse),

            // The index repeats for the next gibbed corpse in this ragdoll's slot; each corpse's pieces are new objects (B727).
            SerialNumber: corpse.Serial);

    /// <summary>
    /// The index a corpse's piece is drawn and simulated under: its block of <see cref="MaximumGibsPerCorpse"/>, by the corpse's
    /// place in the list as its body's index is (B318). Keyed on the slot, two gibbed corpses of one slot whose pieces are
    /// both still in the world drew under the same indices (D283 group F review).
    /// </summary>
    /// <param name="at">The corpse's place in the corpse list.</param>
    /// <param name="piece">The piece's place in its model's break list.</param>
    /// <returns>The entity index.</returns>
    public static int GibEntityIndex(int at, int piece) =>
        FirstGibEntityIndex + (at * MaximumGibsPerCorpse) + piece;

    /// <summary>Whether a prop is one of a corpse's pieces, a whole gib or a decapitated head (B746).</summary>
    /// <param name="className">The prop's class.</param>
    /// <returns>True for a gib.</returns>
    public static bool IsGib(string? className) => className is GibClassName or HeadGibClassName;

    /// <summary>
    /// <c>C_TFRagdoll::IsDecapitation</c> (<c>c_tf_player.cpp:1300-1308</c>): <c>cl_ragdoll_fade_time</c> above 5 and one of
    /// five custom kills — the headshot decapitation among them, unlike the cosmetics' <c>IsDecapitationCustomDamageType</c>.
    /// </summary>
    /// <param name="corpse">The corpse.</param>
    /// <returns>Whether its head comes off.</returns>
    public static bool IsDecapitation(SceneRagdoll corpse) =>
        corpse.FadeTime > 5f && corpse.DamageCustom is Decapitation or BarbarianSwing or DecapitationBoss
            or HeadshotDecapitation or MerasmusDecapitation;

    /// <summary>
    /// <c>C_TFRagdoll::IsHeadSmash</c> (<c>c_tf_player.cpp:1313-1316</c>): <c>cl_ragdoll_fade_time</c> above 5 and the
    /// Engineer's guitar smash.
    /// </summary>
    /// <param name="corpse">The corpse.</param>
    /// <returns>Whether its neck is compressed.</returns>
    public static bool IsHeadSmash(SceneRagdoll corpse) =>
        corpse.FadeTime > 5f && corpse.DamageCustom == GuitarSmash;

    /// <summary>
    /// Whether a decapitated corpse's head is its player's <c>m_hHeadGib</c>, the death cam's eye: every decapitation but the
    /// headshot one, which <c>CreateTFHeadGib</c> clears (<c>c_tf_player.cpp:1077-1081</c>).
    /// </summary>
    /// <param name="corpse">The corpse.</param>
    /// <returns>True when the death cam views from its head.</returns>
    public static bool ViewsFromItsHead(SceneRagdoll corpse) =>
        !corpse.Gib && IsDecapitation(corpse) && corpse.DamageCustom != HeadshotDecapitation;

    /// <summary>The head the decapitation throws, as a prop, or null where the model's break list has no head for the class.</summary>
    /// <remarks>
    /// `CreateTFHeadGib` → `CreatePlayerGibs( m_vecRagdollOrigin, …, bOnlyHead )` (`c_tf_player.cpp:1066-1083`, `:7456-7501`):
    /// the one piece whose model is the class's `g_pszHeadGibs`, thrown as a whole gib's pieces are. Its index is its place in
    /// the break list, a slot a body that is not gibbed leaves free. A robot's is `g_pszBotHeadGibs`, chosen by
    /// `HasCustomModel()` (B763), from the custom model's own break list. *Not ported:*
    /// `UTIL_IsLowViolence`, false for an ordinary client.
    /// </remarks>
    private static SceneProp? HeadGib(
        SceneRagdoll corpse,
        int at,
        string model,
        (double Now, double Peak) age,
        float intervalPerTick,
        Func<string, IReadOnlyList<PhysicsBreakPiece>>? gibsOf)
    {
        if (gibsOf?.Invoke(model) is not { Count: > 0 } pieces || HeadPiece(corpse, pieces) is not { } piece)
        {
            return null;
        }

        // Released for good on the highest curtime, alpha on curtime now (B880 review 15, item 2; `Gibs`).
        double since = intervalPerTick > 0f ? age.Now * intervalPerTick : 0d;
        double released = intervalPerTick > 0f ? age.Peak * intervalPerTick : 0d;

        return Fading(pieces[piece].FadeTime, released) > 0f
            ? GibProp(corpse, at, piece, pieces[piece], Fading(pieces[piece].FadeTime, since), HeadGibClassName)
            : null;
    }

    /// <summary>Where a corpse's class's head sits in a break list, or null where it has none.</summary>
    /// <remarks>Found once per list and class and kept beside the list: the paths are normalised strings, and this runs a frame.</remarks>
    private static int? HeadPiece(SceneRagdoll corpse, IReadOnlyList<PhysicsBreakPiece> pieces)
    {
        int playerClass = corpse.PlayerClass ?? 0;

        if (playerClass is not (> 0 and < 10))
        {
            return null;
        }

        // `if ( bHasCustomModel )`: a robot's head is `g_pszBotHeadGibs[ nClassIndex ]` (`c_tf_player.cpp:7467-7476`, B763).
        int found = corpse.CustomModel is null
            ? HeadPieces.GetValue(pieces, static list => FindHeads(list, HeadGibs))[playerClass]
            : BotHeadPieces.GetValue(pieces, static list => FindHeads(list, BotHeadGibs))[playerClass];

        return found >= 0 ? found : null;
    }

    /// <summary>Each class's head piece in one break list, by one head table, -1 where absent.</summary>
    private static int[] FindHeads(IReadOnlyList<PhysicsBreakPiece> pieces, string[] table)
    {
        int[] heads = new int[table.Length];
        int count = Math.Min(pieces.Count, MaximumGibsPerCorpse);

        for (int playerClass = 0; playerClass < heads.Length; playerClass++)
        {
            heads[playerClass] = -1;

            for (int piece = 0; piece < count && playerClass > 0; piece++)
            {
                if (string.Equals(PhysicsModel.GibPath(pieces[piece].Model), table[playerClass], StringComparison.Ordinal))
                {
                    heads[playerClass] = piece;
                    break;
                }
            }
        }

        return heads;
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<PhysicsBreakPiece>, int[]> HeadPieces = new();

    private static readonly ConditionalWeakTable<IReadOnlyList<PhysicsBreakPiece>, int[]> BotHeadPieces = new();

    /// <summary><c>g_pszBotHeadGibs</c> (<c>c_tf_player.cpp:253-265</c>), by class, normalised as a break list's pieces are (B763).</summary>
    private static readonly string[] BotHeadGibs =
    [
        string.Empty,
        PhysicsModel.GibPath("models/bots\\gibs\\scoutbot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\sniperbot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\soldierbot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\demobot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\medicbot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\heavybot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\pyrobot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\spybot_gib_head.mdl"),
        PhysicsModel.GibPath("models/bots\\gibs\\engineerbot_gib_head.mdl"),
    ];

    /// <summary><c>g_pszHeadGibs</c> (<c>c_tf_player.cpp:239-251</c>), by class, normalised as a break list's pieces are.</summary>
    private static readonly string[] HeadGibs =
    [
        string.Empty,
        PhysicsModel.GibPath("models/player\\gibs\\scoutgib007.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\snipergib005.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\soldiergib007.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\demogib006.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\medicgib007.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\heavygib007.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\pyrogib008.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\spygib007.mdl"),
        PhysicsModel.GibPath("models/player\\gibs\\engineergib006.mdl"),
    ];

    /// <summary>The class a decapitated head is filed under, a gib with its own damping (B746).</summary>
    public const string HeadGibClassName = "CTFPlayerHeadGib";

    /// <summary>How much of a gib is left: 1 before its <c>fadetime</c>, falling to 0 over the second after — gone at or below 0.</summary>
    /// <remarks>The one rule both <see cref="Gibs"/> and <see cref="ClientCorpses"/> read, so what is drawn and what is simulated end together.</remarks>
    internal static float Fading(float fadeTime, double since) =>
        since > fadeTime ? (float)(fadeTime + FadeOutSeconds - since) : 1f;

    /// <summary><c>FADEOUT_TIME</c>: the second a client-side prop fades through after its <c>fadetime</c> (`physpropclientside.cpp:21`).</summary>
    private const float FadeOutSeconds = 1f;

    /// <summary><c>kRenderTransTexture</c>, the mode a fading client-side prop draws in.</summary>
    private const int RenderTransTexture = 2;

    /// <summary><c>velocity + rndf*velocity</c>, as a factor.</summary>
    private static (float X, float Y, float Z) Jittered((float X, float Y, float Z) velocity, float factor) =>
        (velocity.X * factor, velocity.Y * factor, velocity.Z * factor);
}
