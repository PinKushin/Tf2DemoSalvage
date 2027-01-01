using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The attributes an item DEFINITION carries — <c>IterateAttributes</c>' branch 4.
/// </summary>
/// <remarks>
/// **Two shipped forms, counted in the real file:** the named block
/// (<c>"attributes" { "kill eater score type" { "attribute_class" … "value" "64" } }</c>) and the
/// flat pair (<c>"static_attrs" { "cosmetic_allow_inspect" "1" }</c>, 840 of them). Both feed the
/// same iterator in the engine, so both land in one list here.
///
/// **Both are keyed by attribute NAME, and the wire is keyed by INDEX** — the top-level
/// <c>attributes</c> section is the bridge, mapping <c>"2053" { "name" "is_festivized" }</c>. A
/// name the section does not know resolves to nothing rather than to a guessed index.
///
/// **The value string's meaning depends on its block** (B1388). The union holds 32 raw bits. In `static_attrs` an attribute that
/// is <c>stored_as_integer</c> has its <c>"64"</c> as the integer itself (econ_item_schema.cpp:3337, :2000); in `attributes`
/// every one is `atof` (:3437, :1990). Reading one as the other gives a denormal or a number in the billions, which is why
/// <see cref="EconAttributeValue"/> stores bits.
/// </remarks>
public sealed class EconDefinitionAttributeTests
{
    private const string Schema = """
        "items_game"
        {
            "attributes"
            {
                "2"
                {
                    "name" "damage bonus"
                }
                "100"
                {
                    "name" "kill eater score type"
                    "stored_as_integer" "1"
                }
                "2053"
                {
                    "name" "is_festivized"
                }
                "834"
                {
                    "name" "paintkit"
                    "stored_as_integer" "1"
                }
            }
            "prefabs"
            {
                "weapon_base"
                {
                    "attributes"
                    {
                        "damage bonus"
                        {
                            "attribute_class" "mult_dmg"
                            "value" "1.1"
                        }
                    }
                }
            }
            "items"
            {
                "500"
                {
                    "prefab" "weapon_base"
                    "attributes"
                    {
                        "kill eater score type"
                        {
                            "attribute_class" "kill_eater_score_type"
                            "value" "64"
                        }
                    }
                    "static_attrs"
                    {
                        "is_festivized" "1"
                        "paintkit" "14"
                    }
                }
                "501"
                {
                    "prefab" "weapon_base"
                    "attributes"
                    {
                        "damage bonus"
                        {
                            "attribute_class" "mult_dmg"
                            "value" "1.5"
                        }
                    }
                }
                "502"
                {
                    "static_attrs"
                    {
                        "no such attribute" "7"
                    }
                }
            }
        }
        """;

    [Test]
    public void AttributeDefinitionIndex_ForANamedAttribute_AnswersTheSectionsIndex()
    {
        // The bridge itself: `GetAttributeDefinitionByName`. Everything else here rides on it, and
        // hardcoding 2053 at a consumer would survive a schema that renumbers.
        Read().AttributeDefinitionIndex("is_festivized").ShouldBe(2053);
        Read().AttributeDefinitionIndex("no such attribute").ShouldBeNull();
    }

    [Test]
    public void DefinitionAttributes_BothForms_LandInOneList()
    {
        // Item 500: a named block and a static_attrs pair, both integer-stored, a static_attrs float, and an inherited float.
        System.Collections.Generic.IReadOnlyList<EconAttributeValue> found =
            Read().DefinitionAttributesFor(500);

        found.Count.ShouldBe(4);

        // stored_as_integer: the bits are the integer in `static_attrs`, and a float's in `attributes` all the same (B1388).
        found.Single(attribute => attribute.DefinitionIndex == 834).RawBits.ShouldBe(14);
        found.Single(attribute => attribute.DefinitionIndex == 100).Value.ShouldBe(64f);

        // A float attribute: the bits are the float's.
        found.Single(attribute => attribute.DefinitionIndex == 2053).Value.ShouldBe(1f);

        // Inherited through the prefab, like every other item field.
        found.Single(attribute => attribute.DefinitionIndex == 2).Value.ShouldBe(1.1f, 0.0001f);
    }

    [Test]
    public void DefinitionAttributes_AnItemRestatingAPrefabsAttribute_Overrides()
    {
        // KeyValues prefab merging is per-key with the item nearest: item 501 restates
        // `damage bonus` and its 1.5 must beat the prefab's 1.1 — one entry, not two.
        Read().DefinitionAttributesFor(501)
            .Single(attribute => attribute.DefinitionIndex == 2)
            .Value.ShouldBe(1.5f, 0.0001f);
    }

    [Test]
    public void DefinitionAttributes_ANameTheSectionDoesNotKnow_IsSkipped()
    {
        // The honest failure for a name with no index: nothing, rather than a guessed index that
        // would collide with a real attribute somewhere.
        Read().DefinitionAttributesFor(502).ShouldBeEmpty();
    }

    /// <remarks>
    /// **A definition's attributes are built once and kept, as `m_vecStaticAttributes` is** (econ_item_schema.cpp:3330-3359,
    /// B599): the scene asks per prop per frame. The second ask allocates nothing and answers the same values; the first
    /// built the prefab walk, which is why the two are asked apart.
    /// </remarks>
    [Test]
    public void DefinitionAttributesFor_AskedAgain_AllocatesNothingAndAnswersTheSame()
    {
        ItemSchema schema = Read();
        EconAttributeValue[] first = [.. schema.DefinitionAttributesFor(500)];

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        System.Collections.Generic.IReadOnlyList<EconAttributeValue> again = schema.DefinitionAttributesFor(500);
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;

        bytes.ShouldBe(0L);
        again.ShouldBe(first);
        first.Length.ShouldBe(4);
    }

    /// <remarks>
    /// **The index comes from the recording, so nothing may be kept for one the schema does not have** (review of the
    /// allocation branch, 2026-10-30): a corrupt or hostile demo can carry any 32-bit `m_iItemDefinitionIndex`, and a cache
    /// entry per bogus index grows for the schema's lifetime. 20,000 distinct unknown indices cost at most a few KB; each
    /// kept entry would cost tens of bytes, hundreds of KB together.
    /// </remarks>
    [Test]
    public void DefinitionAttributesFor_ManyIndicesTheSchemaDoesNotHave_KeepsNoEntryForThem()
    {
        ItemSchema schema = Read();
        _ = schema.DefinitionAttributesFor(999_000);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        int nonEmpty = 0;

        for (int index = 1_000_000; index < 1_020_000; index++)
        {
            if (schema.DefinitionAttributesFor(index).Count != 0)
            {
                nonEmpty++;
            }
        }

        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;

        nonEmpty.ShouldBe(0);
        bytes.ShouldBeLessThan(16 * 1024L);
    }

    private static ItemSchema Read() => ItemSchema.Read(Encoding.UTF8.GetBytes(Schema));
}
