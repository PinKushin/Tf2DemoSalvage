using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The effects a model lists in its own key values, started on the entity that has it (B1026).</summary>
/// <remarks>
/// <code>
/// c_baseanimating.cpp:1151        OnNewModel, with a studio header, ends in InitModelEffects
/// :1257-1264  InitModelEffects    m_bInitModelEffects = m_bDelayInitModelEffects = true; StopParticlesInvolving( this ); m_bHasAttachedParticles = false
/// :5157       Simulate            if ( m_bDelayInitModelEffects ) DelayedInitModelEffects();     before the animation events
/// :1269-1360  Delayed…            if ( !ShouldDraw() ) return;  m_bDelayInitModelEffects = false;  each of "Particles" in order:
///             an attachment_type GetAttachTypeFromString does not know: Warning, return            (particle_parse.cpp:33-51)
///             attachment_point: atoi, else, not beginning with '0', LookupAttachment; none: Warning, return
///             "sentry_rocket" with the owner's (a sentry's builder's) halloween_pumpkin_explosions on Halloween: "halloween_rockettrail"
///             ParticleProp()->Create( name, type, attachment );  m_bHasAttachedParticles = true
/// :3161-3182  UpdateVisibility    ShouldDraw(): !m_bInitModelEffects → InitModelEffects();  else with m_bHasAttachedParticles
///             StopParticlesInvolving( this ), both false
/// cliententitylist.cpp:497-510    SimulateEntities' iterator skips a dormant entity
/// </code>
/// </remarks>
public sealed class ModelEffectsConformanceTests
{
    private const int Thing = 5, Owner = 1, Sentry = 6;
    private const int AbsOrigin = 0, AbsOriginFollow = 1, Point = 3, PointFollow = 4, RootBone = 5;

    private const string Model = "models/sapper.mdl", Other = "models/other.mdl", Plain = "models/plain.mdl";

    private static readonly ModelEffect Sparks = new("sapper_sentry1_fx", "follow_attachment", "sapper_attach");

    private static ModelFacts Listing(params ModelEffect[] effects) => new([], StaticProp: false, SequenceLoops: null)
    {
        LookupAttachment = static name => name switch { "sapper_attach" => 2, "rocket1" => 3, _ => 0 },
        AttachmentCount = 7,
        Effects = effects,
    };

    private static ClientEntityList List(params ModelEffect[] effects) => new(static _ => true, path => path switch
    {
        Model => Listing(effects),
        Other => Listing(new ModelEffect("other_fx", "follow_origin", "1")),
        Plain => Listing(),
        _ => null,
    });

    private static ClientEntity Placed(ClientEntityList list, string model = Model, int effects = 0, bool awake = true)
    {
        ClientEntity entity = list.Create(Thing, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = model;
        ClientEntityList.SetEffects(entity, effects);
        entity.ReceivedSequence = true;
        list.PostDataUpdate(entity, created: true, Clock);
        ClientEntityList.NotifyShouldTransmit(entity, transmit: awake);
        return entity;
    }

    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static void Frame(ClientEntityList list, int tick)
    {
        list.FrameTick = tick;
        list.ProcessOnDataChangedEvents(1f);
        list.Simulate(Clock, 0.01f, static _ => new ScenePlayer());
    }

    private static void Update(ClientEntityList list, ClientEntity entity, int tick, string? model = null, int effects = 0)
    {
        list.FrameTick = tick;
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.ModelPath = model ?? entity.ModelPath;
        ClientEntityList.SetEffects(entity, effects);
        list.PostDataUpdate(entity, created: false, Clock);
    }

    private static IEnumerable<(string?, int, int, int, int?)> Made(ClientEntityList list) => list.Particles.Created
        .Zip(list.Particles.CreatedStops, static (made, stop) => (made.System, made.DamageType, made.Attachment, made.Tick, stop));

    [TestCase("follow_attachment", "sapper_attach", PointFollow, 2)]
    [TestCase("start_at_attachment", "sapper_attach", Point, 2)]
    [TestCase("FOLLOW_ATTACHMENT", "3", PointFollow, 3)]
    [TestCase("follow_attachment", "3rocket", PointFollow, 3)]
    [TestCase("start_at_origin", "0rocket", AbsOrigin, 0)]
    [TestCase("follow_origin", "1", AbsOriginFollow, 1)]
    [TestCase("start_at_origin", "0", AbsOrigin, 0)]
    [TestCase("follow_rootbone", "0", RootBone, 0)]
    public void Simulate_AModelListingAnEffect_StartsItOnceOnTheEntity(string type, string attachment, int attach, int point)
    {
        ClientEntityList list = List(new ModelEffect("fx", type, attachment));
        Placed(list);

        Frame(list, 100);
        Frame(list, 101);

        Made(list).ShouldBe([("fx", attach, point, 100, null)]);
        list.Particles.Created[0].Entity.ShouldBe(Thing);
    }

    /// <summary>Each of the two `return`s leaves what came before and drops all after.</summary>
    [TestCase("", "sapper_attach")]
    [TestCase("on_the_floor", "sapper_attach")]
    [TestCase("follow_attachment", "nowhere")]
    [TestCase("follow_origin", "")]
    public void Simulate_AnEffectNamingWhatIsNotThere_EndsTheList(string type, string attachment)
    {
        ClientEntityList list = List(Sparks, new ModelEffect("bad", type, attachment), new ModelEffect("last", "follow_attachment", "rocket1"));
        Placed(list);

        Frame(list, 100);

        Made(list).ShouldBe([("sapper_sentry1_fx", PointFollow, 2, 100, null)]);
    }

    /// <summary>A number the model has no attachment for is created and then stopped by its name as it is placed (`particle_property.cpp:608-617`).</summary>
    [TestCase("0")]
    [TestCase("8")]
    public void Simulate_AnEffectAtANumberTheModelLacks_IsNotDrawnAndTheNextIs(string attachment)
    {
        ClientEntityList list = List(new ModelEffect("bad", "follow_attachment", attachment), Sparks);
        Placed(list);

        Frame(list, 100);

        Made(list).Where(static made => made.Item5 is null).ShouldBe([("sapper_sentry1_fx", PointFollow, 2, 100, null)]);
    }

    [Test]
    public void Simulate_ADormantEntity_StartsThemOnItsFirstFrameBack()
    {
        ClientEntityList list = List(Sparks);
        ClientEntity entity = Placed(list, awake: false);

        Frame(list, 100);
        Made(list).ShouldBeEmpty();
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);
        Frame(list, 110);

        Made(list).ShouldBe([("sapper_sentry1_fx", PointFollow, 2, 110, null)]);
    }

    /// <summary>One made undrawn waits; hidden it stops them, and shown again it starts them anew.</summary>
    [Test]
    public void UpdateVisibility_AnEntityHiddenAndShown_StopsAndStartsThemAgain()
    {
        ClientEntityList list = List(Sparks);
        ClientEntity entity = Placed(list, effects: ClientEntity.NoDrawEffect);

        Frame(list, 100);
        Made(list).ShouldBeEmpty("not drawn yet");
        Update(list, entity, 110);
        Frame(list, 110);
        Update(list, entity, 120, effects: ClientEntity.NoDrawEffect);
        Frame(list, 120);
        Update(list, entity, 130);
        Frame(list, 130);

        Made(list).ShouldBe([("sapper_sentry1_fx", PointFollow, 2, 110, 120), ("sapper_sentry1_fx", PointFollow, 2, 130, null)]);
    }

    /// <summary>A new model stops every effect the entity has, whoever made it, and starts its own; one that lists none starts none.</summary>
    [Test]
    public void OnNewModel_AnotherModel_StopsEveryEffectAndStartsItsOwn()
    {
        ClientEntityList list = List(Sparks);
        ClientEntity entity = Placed(list);
        Frame(list, 100);
        list.Particles.Create(Thing, "someone_elses", AbsOriginFollow, -1, 100);

        Update(list, entity, 120, model: Other);
        Frame(list, 120);
        Update(list, entity, 130, model: Plain);
        Frame(list, 130);

        Made(list).ShouldBe(
        [
            ("sapper_sentry1_fx", PointFollow, 2, 100, 120), ("someone_elses", AbsOriginFollow, -1, 100, 120), ("other_fx", AbsOriginFollow, 1, 120, 130),
        ]);
    }

    /// <summary>A sentry's rocket under its builder's Halloween spell, and the same spell on any other day or on nobody.</summary>
    [TestCase(true, 1f, true, "halloween_rockettrail")]
    [TestCase(true, 1f, false, "halloween_rockettrail")]
    [TestCase(false, 1f, true, "sentry_rocket")]
    [TestCase(true, 0f, true, "sentry_rocket")]
    public void Simulate_ASentrysRocket_HasTheHalloweenTrailUnderItsOwnersSpell(bool halloween, float spell, bool bySentry, string system)
    {
        ClientEntityList list = new(static _ => true, static _ => Listing(new ModelEffect("sentry_rocket", "follow_attachment", "rocket1")))
        {
            Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Halloween = halloween },
            PlayerAttribute = (_, name) => name == "halloween_pumpkin_explosions" ? spell : 0f,
            ConVars = new ServerConVars(),
            GameRules = new GameRulesState(0, 0, PowerupMode: false, Exists: true),
        };
        ClientEntity owner = list.Create(Owner, animating: true);
        owner.IsPlayer = true;
        ClientEntity sentry = list.Create(Sentry, animating: true);
        sentry.ClassName = "CObjectSentrygun";
        sentry.Builder = Owner;

        ClientEntity rocket = Placed(list);
        rocket.Shot = default(ProjectileSent) with { Owner = bySentry ? Sentry : Owner };
        Frame(list, 100);

        Made(list).ShouldBe([(system, PointFollow, 3, 100, null)]);
    }
}
