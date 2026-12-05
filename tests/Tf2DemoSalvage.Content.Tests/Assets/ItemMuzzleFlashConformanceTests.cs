using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// An item's muzzle flash override and its weapon class — `CEconItemDefinition::GetMuzzleFlash( team )`
/// (`econ_item_schema.h:1982`) and `item_class` (B415).
/// </summary>
/// <remarks>
/// `CTFWeaponBase::GetMuzzleFlashParticleEffect` takes the weapon script's `MuzzleFlashParticleEffect` unless the item
/// names a `muzzle_flash` (`econ_item_schema.cpp:2623`), chosen by `GetBestVisualTeamData` as a sound is.
/// </remarks>
public sealed class ItemMuzzleFlashConformanceTests
{
    private const int Red = 2;
    private const int Blu = 3;

    [Test]
    public void MuzzleFlash_AnItemsOwn_IsTheOverride()
    {
        Read().MuzzleFlash(800, Red).ShouldBe("muzzle_base");
    }

    [Test]
    public void MuzzleFlash_ATeamWithItsOwnBlock_UsesThatBlockAlone()
    {
        ItemSchema schema = Read();

        schema.MuzzleFlash(801, Red).ShouldBe("muzzle_red");
        schema.MuzzleFlash(801, Blu).ShouldBe("muzzle_base");
        schema.MuzzleFlash(802, Red).ShouldBeNull("the red block exists and names none");
    }

    [Test]
    public void MuzzleFlash_ANoneOrAnUnknownItem_IsNothing()
    {
        ItemSchema schema = Read();

        schema.MuzzleFlash(803, Red).ShouldBeNull();
        schema.MuzzleFlash(65535, Red).ShouldBeNull();
    }

    /// <remarks>
    /// `CEconItemDefinition::GetMaterialOverride( team )` (`econ_item_schema.h:1966-1976`) reads `material_override`
    /// (`econ_item_schema.cpp:2644`) from the block `GetBestVisualTeamData` chooses, as a muzzle flash is.
    /// </remarks>
    [Test]
    public void MaterialOverride_ATeamWithItsOwnBlock_UsesThatBlockAlone()
    {
        ItemSchema schema = Read();

        (schema.MaterialOverride(805, Red), schema.MaterialOverride(805, Blu), schema.MaterialOverride(800, Red))
            .ShouldBe(("models/red_override", "models/base_override", (string?)null));
    }

    /// <remarks>
    /// `GetRemappedItemDefIndex()` (`econ_item_schema.h:1252`): the definition `remapped_item_def_index` names BY NAME
    /// (`econ_item_schema.cpp:3273`, `:3404-3410`), else the item's own index — which an unknown name also answers here, where
    /// the engine fails its schema init.
    /// </remarks>
    [Test]
    public void RemappedDefinitionIndex_AnItemNamingAnother_IsThatItemsIndex()
    {
        ItemSchema schema = Read();

        (schema.RemappedDefinitionIndex(806), schema.RemappedDefinitionIndex(800), schema.RemappedDefinitionIndex(807))
            .ShouldBe((805, 800, 807));
    }

    [Test]
    public void ItemClass_OfAnItemWithAPrefab_IsInherited()
    {
        Read().ItemClass(803).ShouldBe("tf_weapon_scattergun");
    }

    [Test]
    public void CustomParticle_ATeamBlocksCustomParticleSystem_IsItsSystem()
    {
        // `custom_particlesystem { "system" … }` is `iCustomType` 1 (`econ_item_schema.cpp:2533`), per team block.
        ItemSchema schema = Read();

        schema.CustomParticle(804, Red).ShouldBe("overheal_red");
        schema.CustomParticle(804, Blu).ShouldBe("overheal_blue");
        schema.CustomParticle(800, Red).ShouldBeNull();
    }

    private static ItemSchema Read() => ItemSchema.Read(Encoding.UTF8.GetBytes(Schema));

    private const string Schema = """
        "items_game"
        {
            "prefabs"
            {
                "a_scattergun"
                {
                    "item_class" "tf_weapon_scattergun"
                }
            }
            "items"
            {
                "800"
                {
                    "visuals"
                    {
                        "muzzle_flash" "muzzle_base"
                    }
                }
                "801"
                {
                    "visuals"
                    {
                        "muzzle_flash" "muzzle_base"
                    }
                    "visuals_red"
                    {
                        "muzzle_flash" "muzzle_red"
                    }
                }
                "802"
                {
                    "visuals"
                    {
                        "muzzle_flash" "muzzle_base"
                    }
                    "visuals_red"
                    {
                        "sound_single_shot" "red.single"
                    }
                }
                "803"
                {
                    "prefab" "a_scattergun"
                }
                "804"
                {
                    "visuals_red"
                    {
                        "custom_particlesystem"
                        {
                            "system" "overheal_red"
                        }
                    }
                    "visuals_blu"
                    {
                        "custom_particlesystem"
                        {
                            "system" "overheal_blue"
                        }
                    }
                }
                "806"
                {
                    "remapped_item_def_index" "Upgradeable Thing"
                }
                "807"
                {
                    "remapped_item_def_index" "Nothing Named This"
                }
                "805"
                {
                    "name" "Upgradeable Thing"
                    "visuals"
                    {
                        "material_override" "models/base_override"
                    }
                    "visuals_red"
                    {
                        "material_override" "models/red_override"
                    }
                }
            }
        }
        """;
}
