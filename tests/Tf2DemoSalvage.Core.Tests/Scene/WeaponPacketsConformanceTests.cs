using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What the packets write of a minigun and a flamethrower over what their client halves wrote (B1023): a `RecvProp` writes when its update
/// names the field, so the client's own `WeaponReset` (`tf_weapon_minigun.cpp:137-139`, `tf_weapon_flamethrower.cpp:461-463`) and
/// `StopHitSound` (`:2439`) stand until the server sends another.
/// </summary>
public sealed partial class WeaponPacketsConformanceTests
{
    private const int Player = 3, Weapon = 70, Serial = 5;
    private const int Firing = 2;

    /// <summary>The server resets the weapon it says is firing: silent through updates that name no state, and heard at the next that does.</summary>
    [TestCase("CTFMinigun", "DT_WeaponMinigun", "double_shot")]
    [TestCase("CTFFlameThrower", "DT_WeaponFlameThrower", "special1")]
    public void Apply_AfterAWeaponReset_KeepsItIdleUntilAStateIsSent(string className, string table, string loop)
    {
        Held held = new(className);
        held.Update((table, "m_iWeaponState", Firing));
        held.Playing.ShouldContain(loop, "the control: it fires");

        held.Update(("DT_TFWeaponBase", "m_bResetParity", 1));
        held.Playing.ShouldNotContain(loop);
        held.Gun.Weapon.WeaponState.ShouldBe(0);
        held.Update(("DT_BaseCombatWeapon", "m_iState", 2));
        held.Playing.ShouldNotContain(loop, "the state is not this update's");

        held.Update((table, "m_iWeaponState", Firing));
        held.Playing.ShouldContain(loop);
    }

    /// <summary>The same of a crit: cleared with the reset, and not written again by an update that does not name it.</summary>
    [TestCase("CTFMinigun", "DT_WeaponMinigun", "m_bCritShot", "burst", "double_shot")]
    [TestCase("CTFFlameThrower", "DT_WeaponFlameThrower", "m_bCritFire", "burst", "special1")]
    public void Apply_ACritAfterAWeaponReset_IsForgotten(string className, string table, string field, string crit, string plain)
    {
        Held held = new(className);
        held.Update((table, "m_iWeaponState", Firing), (table, field, 1));
        held.Playing.ShouldContain(crit, "the control");

        held.Update(("DT_TFWeaponBase", "m_bResetParity", 1));
        held.Update((table, "m_iWeaponState", Firing));

        held.Playing.ShouldContain(plain);
    }

    /// <summary>A hit cleared with the flame is heard again only when the server sends it, unchanged or not.</summary>
    [Test]
    public void Apply_AHitTheClientCleared_IsWrittenAgainWhenItIsSent()
    {
        const string Table = "DT_WeaponFlameThrower", Hit = "Weapon_FlameThrower.FireHit";
        Held held = new("CTFFlameThrower");
        held.Update((Table, "m_iWeaponState", Firing), (Table, "m_bHitTarget", 1));
        held.Playing.ShouldContain(Hit, "the control");

        held.Update((Table, "m_iWeaponState", 0));
        held.Update((Table, "m_iWeaponState", Firing));
        held.Playing.ShouldNotContain(Hit);

        held.Update((Table, "m_bHitTarget", 1));
        held.Playing.ShouldContain(Hit);
    }

    /// <summary>
    /// The spell is sent to its holder alone, so an update without it leaves another's as the holiday's event left it (B1033), though the baseline of
    /// his gun has it at 0, as every recording's does.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_AnUpdateWithoutTheSpell_LeavesItAsTheHolidayLeftIt(bool inBaseline)
    {
        Held held = new("CTFFlameThrower", inBaseline ? ("DT_LocalFlameThrower", "m_bHasHalloweenSpell", 0) : null);
        held.Gun.HalloweenFlame = true;

        held.Update(("DT_WeaponFlameThrower", "m_iWeaponState", Firing));
        held.Gun.HalloweenFlame.ShouldBeTrue();

        held.Update(("DT_LocalFlameThrower", "m_bHasHalloweenSpell", 0));
        held.Gun.HalloweenFlame.ShouldBeFalse();
    }

    /// <summary>
    /// Back in sight the kept object takes what its baseline and its packet name (`CL_CopyNewEntity`, B895), and a flamethrower's baseline names the
    /// spell at 0: another's green flame is plain until the next `recalculate_holidays`. A baseline that did not name it would leave it.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Apply_AFlamethrowerBackInSight_HasTheSpellOfItsBaseline(bool inBaseline, bool green)
    {
        Held held = new("CTFFlameThrower");
        held.Gun.HalloweenFlame = true;
        ClientEntity gun = held.Gun;

        held.Leave();
        held.Enter(inBaseline ? ("DT_LocalFlameThrower", "m_bHasHalloweenSpell", 0) : null);

        held.Gun.ShouldBeSameAs(gun, "the control: it is kept");
        held.Gun.HalloweenFlame.ShouldBe(green);
    }

    /// <summary>
    /// What the prediction reads of the packet and nothing else did (B947): whether the server makes a Bison's ring (`tf_weapon_raygun.cpp:28-34`),
    /// false for the old demo that does not say; and whose a building is, of all three kinds, for the engineer who may pick it up.
    /// </summary>
    [Test]
    public void Apply_WhatThePredictionAsks_IsReceived()
    {
        Held gun = new("CTFRaygun");
        gun.Gun.ServerRing.ShouldBeFalse();
        gun.Update(("DT_WeaponRaygun", "m_bUseNewProjectileCode", 1));
        gun.Gun.ServerRing.ShouldBeTrue();

        foreach (string kind in (string[])["CObjectSentrygun", "CObjectDispenser", "CObjectTeleporter"])
        {
            new Held(kind, ("DT_BaseObject", "m_hBuilder", Player | (Serial << 11))).Gun.Builder.ShouldBe(Player, kind);
        }
    }

    /// <summary>A weapon with an idle effect has its think from the packet that makes it (B1073).</summary>
    [TestCase("CTFRaygun", true)]
    [TestCase("CTFDRGPomson", true)]
    [TestCase("CTFParticleCannon", true)]
    [TestCase("CTFFlareGun", true)]
    [TestCase("CTFFlareGun_Revenge", true)]
    [TestCase("CTFFlameThrower", true)]
    [TestCase("CTFMinigun", false)]
    public void Apply_AWeaponsCreation_GivesItsClassItsSparks(string className, bool sparks) =>
        (new Held(className).Gun.Sparks is not null).ShouldBe(sparks);

    /// <summary>
    /// Out of the packet's sight (`SetDormant`): a flamethrower's sounds end (`tf_weapon_flamethrower.cpp:2291-2307`); a minigun's play on and
    /// its effects stop (`tf_weapon_minigun.cpp:1168-1190`).
    /// </summary>
    [TestCase("CTFMinigun", "DT_WeaponMinigun", 1)]
    [TestCase("CTFFlameThrower", "DT_WeaponFlameThrower", 0)]
    public void Apply_AWeaponThatLeavesSight_IsMadeDormant(string className, string table, int playing)
    {
        Held held = new(className);
        held.Update((table, "m_iWeaponState", Firing));
        held.List.Particles.CreatedStops.ShouldNotBeEmpty();
        held.List.Particles.CreatedStops.ShouldAllBe(static stop => stop == null);

        held.Leave();

        held.Playing.Count().ShouldBe(playing);
        held.List.Particles.CreatedStops.ShouldAllBe(static stop => stop != null);
    }

    /// <summary>A weapon in another player's hands, as the packets leave it.</summary>
    private sealed class Held
    {
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly ClientEntityPackets _packets;
        private float _curtime = 1f;

        public Held(string className, (string Table, string Name, int Value)? made = null)
        {
            _table.SetClassName(1, "CTFPlayer");
            _table.SetClassName(2, className);
            List = new ClientEntityList(static _ => false)
            {
                IntervalPerTick = 0.015f, Install = static () => new FixedFacts(new Dictionary<string, ModelFacts>()),
            };
            _packets = new ClientEntityPackets(
                List, static _ => false, animating: static _ => true, player: static state => state.EntityIndex == Player,
                tfWeapon: static state => state.EntityIndex == Weapon);
            Apply(new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, [Property("DT_BasePlayer", "m_iHealth", 175)]));
            Enter(made);
        }

        public ClientEntityList List { get; }

        public ClientEntity Gun => List.Get(Weapon)!;

        public IEnumerable<string?> Playing => List.WeaponSounds.Playing.Select(static patch => patch.Slot ?? patch.Script);

        public void Update(params (string Table, string Name, int Value)[] fields) =>
            Apply(new DecodedEntity(
                Weapon, 2, Serial, EntityUpdateType.Delta, [.. fields.Select(static field => Property(field.Table, field.Name, field.Value))]));

        public void Enter((string Table, string Name, int Value)? more)
        {
            List<DecodedProperty> named = [Property("DT_BaseCombatWeapon", "m_hOwner", Player | (Serial << 11)), Property("DT_BaseCombatWeapon", "m_iState", 2)];

            if (more is { } field)
            {
                named.Add(Property(field.Table, field.Name, field.Value));
            }

            Apply(new DecodedEntity(Weapon, 2, Serial, EntityUpdateType.Enter, [.. named]));
        }

        /// <summary>Every effect made: its system, its attachment on the world's model or the view model, and whether it was stopped or taken away.</summary>
        public IEnumerable<(string? System, string? InWorld, string? OnViewModel, bool Stopped, bool Removed)> Effects =>
            List.Particles.Created.Zip(List.Particles.CreatedStops).Select(static one =>
                (one.First.System, one.First.AttachmentName, one.First.OnViewModel?.Attachment, one.Second is not null, one.First.Removed));

        /// <summary>An update of the player who holds it, and not of it.</summary>
        public void Own(params (string Table, string Name, int Value)[] fields) =>
            Apply(new DecodedEntity(
                Player, 1, Serial, EntityUpdateType.Delta, [.. fields.Select(static field => Property(field.Table, field.Name, field.Value))]));

        /// <summary>`m_hExtraWearable`: a wearable in the world that is the weapon's.</summary>
        public void Wear()
        {
            _table.SetClassName(3, "CTFWearable");
            Apply(new DecodedEntity(Worn, 3, Serial, EntityUpdateType.Enter, [Property("DT_BaseEntity", "m_iTeamNum", 2)]));
            Update((Weapons, "m_hExtraWearable", Worn | (Serial << 11)));
        }

        /// <summary>An update of the weapon that says nothing of its effects.</summary>
        public void Tell() => Update((Weapons, "m_nKillComboCount", 0));

        public void Leave() => Apply(new DecodedEntity(Weapon, 2, Serial, EntityUpdateType.Leave, []));

        private void Apply(params DecodedEntity[] entities)
        {
            foreach (DecodedEntity entity in entities)
            {
                _table.Apply(entity);
            }

            _curtime += 0.015f;
            _packets.Apply(entities, _table, new ClientFrameClock(_curtime, 0.1f, _curtime));
            List.ProcessOnDataChangedEvents(_curtime);
        }

        private static DecodedProperty Property(string table, string name, int value)
        {
            bool real = name.StartsWith("m_fl", StringComparison.Ordinal);

            return new(
                0, new FlatProperty(new SendProperty(real ? SendPropType.Float : SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null),
                real ? PropertyValue.FromFloat(value) : PropertyValue.FromInt(value));
        }
    }
}
