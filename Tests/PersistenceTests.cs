using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using toolbox.AbilitySystem;
using toolbox.AbilitySystem.Authoring;
using UnityEngine;
using Object = UnityEngine.Object;

namespace toolbox.Tests
{
    /// <summary>
    /// AbilitySystemCore snapshot capture and restore. Every round trip goes through JsonUtility
    /// into a fresh core, as a game save would.
    /// </summary>
    public class PersistenceTests
    {
        private const float Tolerance = 1e-4f;

        private AuthoringScope scope;
        private Registry registry;
        private AttributeDefinition health;
        private AttributeDefinition strength;
        private GameplayTag status;
        private GameplayTag sick;
        private GameplayTag outdoors;
        private AbilitySystemCore core;

        [SetUp]
        public void SetUp()
        {
            scope = new AuthoringScope();
            registry = new Registry();
            health = registry.Add(scope.Attribute("Attr_Health", min: 0f, max: 1000f));
            strength = registry.Add(scope.Attribute("Attr_Strength"));
            status = registry.Add(scope.Tag("Status"));
            sick = registry.Add(scope.Tag("Sick", status));
            outdoors = registry.Add(scope.Tag("Outdoors"));
            core = NewCore();
        }

        [TearDown]
        public void TearDown() => scope.Dispose();

        // --- Acceptance round trips -------------------------------------------------------------

        [Test]
        public void RoundTrip_DurationEffectMidway_RestoresRemainingTimeModifiersAndTags()
        {
            var flu = Register(EffectBuilder.Duration("GE_Flu", 10f).Modifier(health, ModifierChannel.Add, -20f).GrantTag(sick));
            core.TryApplyEffect(flu);
            core.Tick(4f);

            var restored = RoundTrip(core, out var report);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            var active = Single(restored, flu);
            Assert.That(active.RemainingDuration, Is.EqualTo(6f).Within(Tolerance));
            Assert.That(active.TotalDuration, Is.EqualTo(10f).Within(Tolerance));
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(80f));
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(100f));
            Assert.That(restored.Tags.HasTag(sick), Is.True);
            Assert.That(restored.Tags.HasTag(status), Is.True, "ancestor rebuilt through the effect's grant");

            restored.Tick(5.9f);
            Assert.That(restored.ActiveEffects.Count, Is.EqualTo(1));
            restored.Tick(0.2f);
            Assert.That(restored.ActiveEffects, Is.Empty);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(100f));
            Assert.That(restored.Tags.HasTag(sick), Is.False);
        }

        [Test]
        public void RoundTrip_InfiniteEffect_RestoresAndSerializesWithoutInfinity()
        {
            var trait = Register(EffectBuilder.Infinite("GE_Strong").Modifier(strength, ModifierChannel.PercentAdd, 0.5f).GrantTag(status));
            core.TryApplyEffect(trait);
            core.Tick(1000f);

            var json = JsonUtility.ToJson(core.CaptureSnapshot(registry.KeyOf));
            Assert.That(json, Does.Not.Contain("Infinity"));

            var restored = Restore(json, out var report);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            var active = Single(restored, trait);
            Assert.That(float.IsPositiveInfinity(active.RemainingDuration), Is.True);
            Assert.That(float.IsPositiveInfinity(active.TotalDuration), Is.True);
            Assert.That(restored.Attributes.GetValue(strength), Is.EqualTo(15f));
            Assert.That(restored.Tags.HasTag(status), Is.True);

            restored.Tick(1e6f);
            Assert.That(restored.ActiveEffects.Count, Is.EqualTo(1));
        }

        [Test]
        public void RoundTrip_PeriodicEffectMidPeriod_NextTickFiresOnTimeWithoutReexecutingOnApplication()
        {
            var bleed = Register(EffectBuilder.Infinite("GE_Bleed")
                .Periodic(1f, executeOnApplication: true)
                .Modifier(health, ModifierChannel.Add, -5f));
            core.TryApplyEffect(bleed);   // 100 -> 95
            core.Tick(2.4f);              // two ticks -> 85, 0.6 until the next
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(85f));

            var executions = 0;
            var restored = NewCore();
            restored.EffectExecuted += _ => executions++;
            var report = restored.RestoreSnapshot(ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf)), registry.Resolve);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(executions, Is.Zero, "restoring must not re-run executeOnApplication");
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(85f));

            restored.Tick(0.5f);
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(85f), "0.1 still left in the period");
            restored.Tick(0.2f);
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(80f));
            Assert.That(executions, Is.EqualTo(1));
        }

        [Test]
        public void RoundTrip_StackedEffect_RestoresStacksAndKeepsStacking()
        {
            var fed = Register(EffectBuilder.Duration("GE_WellFed", 8f)
                .Modifier(health, ModifierChannel.Add, 10f)
                .StackByTarget(5));
            core.TryApplyEffect(fed);
            core.TryApplyEffect(fed);
            core.TryApplyEffect(fed);
            core.Tick(3f);

            var restored = RoundTrip(core, out var report);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            var active = Single(restored, fed);
            Assert.That(active.StackCount, Is.EqualTo(3));
            Assert.That(active.RemainingDuration, Is.EqualTo(5f).Within(Tolerance));
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(130f));

            restored.TryApplyEffect(fed);
            Assert.That(Single(restored, fed).StackCount, Is.EqualTo(4));
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(140f));
        }

        [Test]
        public void RoundTrip_InhibitedEffect_StaysInhibitedUntilRequiredTagArrives()
        {
            var sunny = Register(EffectBuilder.Infinite("GE_SunnyMood")
                .Modifier(health, ModifierChannel.Add, 25f)
                .GrantTag(status)
                .OngoingRequireTag(outdoors));
            core.TryApplyEffect(sunny);
            Assert.That(Single(core, sunny).IsInhibited, Is.True);

            var restored = RoundTrip(core, out var report);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(Single(restored, sunny).IsInhibited, Is.True);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(100f));
            Assert.That(restored.Tags.HasTag(status), Is.False);

            restored.Tags.AddTag(outdoors);
            Assert.That(Single(restored, sunny).IsInhibited, Is.False);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(125f));
            Assert.That(restored.Tags.HasTag(status), Is.True);
        }

        [Test]
        public void RoundTrip_LooseTagCountedTwice_SavesOnlyLooseGrants()
        {
            var ill = Register(EffectBuilder.Infinite("GE_Ill").GrantTag(sick));
            core.Tags.AddTag(sick, 2);
            core.TryApplyEffect(ill);
            Assert.That(core.Tags.GetExplicitCount(sick), Is.EqualTo(3));

            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf));
            Assert.That(snapshot.looseTags.Count, Is.EqualTo(1));
            Assert.That(snapshot.looseTags[0].tagKey, Is.EqualTo("Sick"));
            Assert.That(snapshot.looseTags[0].count, Is.EqualTo(2), "the effect's grant is rebuilt, not saved");

            var restored = NewCore();
            var report = restored.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(restored.Tags.GetExplicitCount(sick), Is.EqualTo(3));
            restored.RemoveEffect(Single(restored, ill));
            Assert.That(restored.Tags.GetExplicitCount(sick), Is.EqualTo(2));
            restored.Tags.RemoveTag(sick);
            restored.Tags.RemoveTag(sick);
            Assert.That(restored.Tags.HasTag(sick), Is.False);
            Assert.That(restored.Tags.HasTag(status), Is.False);
        }

        [Test]
        public void RoundTrip_AttributeBackedMagnitudeCapturedOnApplication_KeepsCapturedValue()
        {
            var fromStrength = scope.AttributeMagnitude(strength, CaptureSource.Source, CaptureTiming.OnApplication, 2f);
            var training = Register(EffectBuilder.Infinite("GE_Training").Modifier(health, ModifierChannel.Add, fromStrength));
            var regen = Register(EffectBuilder.Infinite("GE_Regen").Periodic(1f).Modifier(health, ModifierChannel.Add, fromStrength));
            core.TryApplyEffect(training); // +20 continuous from strength 10
            core.TryApplyEffect(regen);    // +20 base per second from strength 10
            core.Attributes.SetBaseValue(strength, 50f);

            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf));
            var regenEntry = snapshot.effects.Single(e => e.definitionKey == "GE_Regen");
            Assert.That(regenEntry.capturedAttributes.Count, Is.EqualTo(1));
            Assert.That(regenEntry.capturedAttributes[0].attributeKey, Is.EqualTo("Attr_Strength"));
            Assert.That(regenEntry.capturedAttributes[0].from, Is.EqualTo(CaptureSource.Source));
            Assert.That(regenEntry.capturedAttributes[0].value, Is.EqualTo(10f));

            var restored = NewCore();
            var report = restored.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(restored.Attributes.GetBaseValue(strength), Is.EqualTo(50f));
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(120f), "continuous magnitude keeps its application-time value");

            restored.Tick(1f);
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(120f), "periodic tick uses captured strength 10, not 50");
        }

        [Test]
        public void Restore_UnknownKeys_SkippedAndReportedWithoutThrowing()
        {
            var flu = Register(EffectBuilder.Duration("GE_Flu", 10f).Modifier(health, ModifierChannel.Add, -20f));
            core.TryApplyEffect(flu);
            core.Tags.AddTag(outdoors);
            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf));

            snapshot.attributes.Add(new AttributeBaseSnapshot { attributeKey = "Attr_Removed", baseValue = 5f });
            snapshot.attributes.Add(new AttributeBaseSnapshot { attributeKey = "Sick", baseValue = 5f }); // wrong type
            snapshot.looseTags.Add(new TagCountSnapshot { tagKey = "Tag_Removed", count = 1 });
            snapshot.looseTags.Add(new TagCountSnapshot { tagKey = "", count = 1 });
            snapshot.effects.Add(new ActiveEffectSnapshot { definitionKey = "GE_Removed", isInfinite = true });
            snapshot.effects[0].capturedAttributes.Add(new CapturedAttributeSnapshot { attributeKey = "Attr_Gone", value = 3f });

            var restored = NewCore();
            AbilitySnapshotReport report = null;
            Assert.DoesNotThrow(() => report = restored.RestoreSnapshot(snapshot, registry.Resolve));

            var skippedKeys = report.Skipped.Select(s => s.Key).ToList();
            Assert.That(skippedKeys, Is.EquivalentTo(new[] { "Attr_Removed", "Sick", "Tag_Removed", "", "GE_Removed", "Attr_Gone" }));
            Assert.That(report.Skipped.Single(s => s.Key == "GE_Removed").Kind, Is.EqualTo(SnapshotEntryKind.Effect));
            Assert.That(report.Skipped.Single(s => s.Key == "Attr_Gone").Kind, Is.EqualTo(SnapshotEntryKind.CapturedAttribute));
            Assert.That(report.EffectCount, Is.EqualTo(1));
            Assert.That(report.TagCount, Is.EqualTo(1));
            Assert.That(report.AttributeCount, Is.EqualTo(2));
            Assert.That(Single(restored, flu), Is.Not.Null);
            Assert.That(restored.Tags.HasTag(outdoors), Is.True);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(80f));
        }

        // --- Restore semantics ------------------------------------------------------------------

        [Test]
        public void Restore_AttributeNotOnCore_SkippedAndNotAdded()
        {
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            var restored = new AbilitySystemCore();
            restored.Attributes.AddAttribute(health, 1f);

            var report = restored.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(restored.Attributes.HasAttribute(strength), Is.False);
            Assert.That(restored.Attributes.GetBaseValue(health), Is.EqualTo(100f));
            Assert.That(report.Skipped.Single().Key, Is.EqualTo("Attr_Strength"));
        }

        [Test]
        public void Restore_OntoCoreWithState_ClearsEffectsAndLooseTagsKeepsOtherAttributes()
        {
            var flu = Register(EffectBuilder.Duration("GE_Flu", 10f).Modifier(health, ModifierChannel.Add, -20f).GrantTag(sick));
            var trait = Register(EffectBuilder.Infinite("GE_Trait").Modifier(strength, ModifierChannel.Add, 5f));
            core.TryApplyEffect(trait);
            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf));

            var mana = scope.Attribute("Attr_Mana");
            var target = NewCore();
            target.Attributes.AddAttribute(mana, 42f);
            target.Tags.AddTag(outdoors, 3);
            target.TryApplyEffect(flu);
            var removedEvents = 0;
            target.EffectRemoved += _ => removedEvents++;

            var report = target.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(target.ActiveEffects.Count, Is.EqualTo(1));
            Assert.That(target.ActiveEffects[0].Spec.Definition, Is.SameAs(trait));
            Assert.That(target.Tags.HasTag(outdoors), Is.False);
            Assert.That(target.Tags.HasTag(sick), Is.False);
            Assert.That(target.Attributes.GetValue(health), Is.EqualTo(100f));
            Assert.That(target.Attributes.GetValue(strength), Is.EqualTo(15f));
            Assert.That(target.Attributes.GetBaseValue(mana), Is.EqualTo(42f), "attributes absent from the snapshot keep their value");
            Assert.That(removedEvents, Is.Zero, "restore clears silently");
        }

        [Test]
        public void Restore_SameCoreTwice_IsIdempotent()
        {
            var ill = Register(EffectBuilder.Infinite("GE_Ill").GrantTag(sick).Modifier(health, ModifierChannel.Add, -10f));
            core.Tags.AddTag(outdoors, 2);
            core.TryApplyEffect(ill);
            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf));

            core.RestoreSnapshot(snapshot, registry.Resolve);
            core.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(core.ActiveEffects.Count, Is.EqualTo(1));
            Assert.That(core.Tags.GetExplicitCount(outdoors), Is.EqualTo(2));
            Assert.That(core.Tags.GetExplicitCount(sick), Is.EqualTo(1));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(90f));
        }

        [Test]
        public void Restore_DoesNotReapplyRemoveEffectsWithTagsOrRaiseApplyEvents()
        {
            var ill = Register(EffectBuilder.Infinite("GE_Ill").GrantTag(sick));
            var cure = Register(EffectBuilder.Infinite("GE_CureAura").RemoveEffectsWithTag(sick));
            core.TryApplyEffect(cure);
            core.TryApplyEffect(ill); // applied after the cure, so it survives

            var restored = NewCore();
            var applied = 0;
            var restoredEvents = 0;
            restored.EffectApplied += _ => applied++;
            restored.SnapshotRestored += () => restoredEvents++;
            var report = restored.RestoreSnapshot(ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf)), registry.Resolve);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(restored.ActiveEffects.Count, Is.EqualTo(2));
            Assert.That(restored.Tags.HasTag(sick), Is.True);
            Assert.That(applied, Is.Zero);
            Assert.That(restoredEvents, Is.EqualTo(1));
        }

        [Test]
        public void Restore_EffectRequiringTagGrantedByLaterEffect_EndsUninhibited()
        {
            var weather = Register(EffectBuilder.Infinite("GE_Weather").GrantTag(outdoors));
            var sunny = Register(EffectBuilder.Infinite("GE_SunnyMood")
                .Modifier(health, ModifierChannel.Add, 25f)
                .OngoingRequireTag(outdoors));
            core.TryApplyEffect(sunny);   // inhibited at first
            core.TryApplyEffect(weather); // now functioning
            Assert.That(Single(core, sunny).IsInhibited, Is.False);

            var restored = RoundTrip(core, out var report);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(Single(restored, sunny).IsInhibited, Is.False);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(125f));

            restored.RemoveEffect(Single(restored, weather));
            Assert.That(Single(restored, sunny).IsInhibited, Is.True);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(100f));
        }

        [Test]
        public void Restore_StackCountAboveMax_ClampedAndReported()
        {
            var fed = Register(EffectBuilder.Infinite("GE_WellFed").Modifier(health, ModifierChannel.Add, 10f).StackByTarget(3));
            core.TryApplyEffect(fed);
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            snapshot.effects[0].stackCount = 99;

            var restored = NewCore();
            var report = restored.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(Single(restored, fed).StackCount, Is.EqualTo(3));
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(130f));
            Assert.That(report.Adjusted.Count, Is.EqualTo(1));
        }

        [Test]
        public void Restore_ModifierRowsChangedSinceCapture_ReevaluatesAndReports()
        {
            var trait = Register(EffectBuilder.Infinite("GE_Trait").Modifier(health, ModifierChannel.Add, 10f));
            core.TryApplyEffect(trait);
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            EffectBuilder.Infinite()
                .Modifier(health, ModifierChannel.Add, 10f)
                .Modifier(strength, ModifierChannel.Add, 1f)
                .WriteTo(trait);

            var restored = NewCore();
            var report = restored.RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(110f));
            Assert.That(restored.Attributes.GetValue(strength), Is.EqualTo(11f));
            Assert.That(report.Adjusted.Single().Kind, Is.EqualTo(SnapshotEntryKind.Effect));
        }

        [Test]
        public void Restore_ExpiredDurationEffect_RemovedOnNextTick()
        {
            var flu = Register(EffectBuilder.Duration("GE_Flu", 10f).Modifier(health, ModifierChannel.Add, -20f));
            core.TryApplyEffect(flu);
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            snapshot.effects[0].remainingDuration = 0f;

            var restored = NewCore();
            restored.RestoreSnapshot(snapshot, registry.Resolve);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(80f));

            restored.Tick(0f);
            Assert.That(restored.ActiveEffects, Is.Empty);
            Assert.That(restored.Attributes.GetValue(health), Is.EqualTo(100f));
        }

        [Test]
        public void RoundTrip_EffectFromOtherSource_ResolvedThroughSourceKeys()
        {
            var trait = Register(EffectBuilder.Infinite("GE_Blessing").Modifier(health, ModifierChannel.Add, 5f));
            var other = NewCore();
            core.TryApplyEffect(other.MakeEffectSpec(trait), out _);

            var snapshot = ToJsonAndBack(core.CaptureSnapshot(registry.KeyOf, c => c == other ? "npc.priest" : null));
            Assert.That(snapshot.effects[0].sourceKey, Is.EqualTo("npc.priest"));

            var withSource = NewCore();
            var report = withSource.RestoreSnapshot(snapshot, registry.Resolve, key => key == "npc.priest" ? other : null);
            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(withSource.ActiveEffects[0].Spec.Source, Is.SameAs(other));
            Assert.That(withSource.ActiveEffects[0].Spec.Target, Is.SameAs(withSource));

            var withoutSource = NewCore();
            report = withoutSource.RestoreSnapshot(snapshot, registry.Resolve);
            Assert.That(withoutSource.ActiveEffects[0].Spec.Source, Is.SameAs(withoutSource));
            Assert.That(report.Adjusted.Single().Kind, Is.EqualTo(SnapshotEntryKind.Source));
        }

        [Test]
        public void Capture_ObjectWithoutKey_LeftOutAndReported()
        {
            var unnamed = scope.Effect(EffectBuilder.Infinite("GE_Unregistered").GrantTag(sick));
            core.TryApplyEffect(unnamed);

            var snapshot = core.CaptureSnapshot(registry.KeyOf, null, out var report);

            Assert.That(snapshot.effects, Is.Empty);
            Assert.That(snapshot.looseTags, Is.Empty, "the effect's tag grant is not mistaken for a loose tag");
            Assert.That(report.Skipped.Single().Key, Is.EqualTo("GE_Unregistered"));
            Assert.That(report.AttributeCount, Is.EqualTo(2));
        }

        [Test]
        public void Capture_ActiveAbilityTags_NotSavedAsLoose()
        {
            var ability = scope.Track(ScriptableObject.CreateInstance<TestAbilityDefinition>());
            ability.activationOwnedTags = AbilityAuthoring.Tags(outdoors);
            var spec = core.GrantAbility(ability);
            Assert.That(core.TryActivateAbility(spec), Is.True);
            Assert.That(core.Tags.HasTag(outdoors), Is.True);

            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            Assert.That(snapshot.looseTags, Is.Empty);

            core.RestoreSnapshot(snapshot, registry.Resolve);
            Assert.That(core.Tags.GetExplicitCount(outdoors), Is.EqualTo(1), "the active ability keeps its tag through a restore");
        }

        [Test]
        public void Restore_EmptySnapshot_ClearsState()
        {
            core.Tags.AddTag(outdoors);
            core.TryApplyEffect(Register(EffectBuilder.Infinite("GE_Ill").GrantTag(sick)));

            var report = core.RestoreSnapshot(ToJsonAndBack(new AbilitySystemSnapshot()), registry.Resolve);

            Assert.That(report.HasIssues, Is.False);
            Assert.That(core.ActiveEffects, Is.Empty);
            Assert.That(core.Tags.HasTag(outdoors), Is.False);
            Assert.That(core.Tags.HasTag(sick), Is.False);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(100f));
        }

        [Test]
        public void Restore_NullArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => core.RestoreSnapshot(null, registry.Resolve));
            Assert.Throws<ArgumentNullException>(() => core.RestoreSnapshot(new AbilitySystemSnapshot(), null));
            Assert.Throws<ArgumentNullException>(() => core.CaptureSnapshot(null));
        }

        [Test]
        public void Restore_ReentrantFromTagCallback_ThrowsAndLeavesCoreUsable()
        {
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            snapshot.looseTags.Add(new TagCountSnapshot { tagKey = "Outdoors", count = 1 });
            void Reenter(GameplayTag _) => core.RestoreSnapshot(snapshot, registry.Resolve);
            core.Tags.TagAdded += Reenter;

            Assert.Throws<InvalidOperationException>(() => core.RestoreSnapshot(snapshot, registry.Resolve));

            core.Tags.TagAdded -= Reenter;
            var trait = Register(EffectBuilder.Infinite("GE_Sunny").Modifier(health, ModifierChannel.Add, 1f).OngoingRequireTag(sick));
            core.TryApplyEffect(trait);
            core.Tags.AddTag(sick);
            Assert.That(Single(core, trait).IsInhibited, Is.False, "inhibition checks still run after the failed restore");
            Assert.DoesNotThrow(() => core.RestoreSnapshot(snapshot, registry.Resolve));
        }

        [Test]
        public void Restore_NewerVersion_RestoresBestEffortAndReports()
        {
            var snapshot = core.CaptureSnapshot(registry.KeyOf);
            snapshot.version = AbilitySystemSnapshot.CurrentVersion + 1;

            var report = NewCore().RestoreSnapshot(snapshot, registry.Resolve);

            Assert.That(report.Adjusted.Single().Kind, Is.EqualTo(SnapshotEntryKind.Snapshot));
            Assert.That(report.AttributeCount, Is.EqualTo(2));
        }

        // --- Helpers ----------------------------------------------------------------------------

        private AbilitySystemCore NewCore()
        {
            var created = new AbilitySystemCore();
            created.Attributes.AddAttribute(health, 100f);
            created.Attributes.AddAttribute(strength, 10f);
            return created;
        }

        private GameplayEffectDefinition Register(EffectBuilder builder) => registry.Add(scope.Effect(builder));

        private AbilitySystemCore RoundTrip(AbilitySystemCore source, out AbilitySnapshotReport report) =>
            Restore(JsonUtility.ToJson(source.CaptureSnapshot(registry.KeyOf)), out report);

        private AbilitySystemCore Restore(string json, out AbilitySnapshotReport report)
        {
            var restored = NewCore();
            report = restored.RestoreSnapshot(JsonUtility.FromJson<AbilitySystemSnapshot>(json), registry.Resolve);
            return restored;
        }

        private static AbilitySystemSnapshot ToJsonAndBack(AbilitySystemSnapshot snapshot) =>
            JsonUtility.FromJson<AbilitySystemSnapshot>(JsonUtility.ToJson(snapshot));

        private static ActiveGameplayEffect Single(AbilitySystemCore owner, GameplayEffectDefinition definition) =>
            owner.ActiveEffects.Single(e => e.Spec.Definition == definition);

        /// <summary>A stand-in for a game's definition registry: keys are asset names.</summary>
        private sealed class Registry
        {
            private readonly Dictionary<string, Object> byKey = new();
            private readonly Dictionary<Object, string> byAsset = new();

            public T Add<T>(T asset) where T : Object
            {
                byKey[asset.name] = asset;
                byAsset[asset] = asset.name;
                return asset;
            }

            public string KeyOf(Object asset) => byAsset.TryGetValue(asset, out var key) ? key : null;

            public Object Resolve(string key) => byKey.TryGetValue(key, out var asset) ? asset : null;
        }
    }
}
