using System;
using System.Collections.Generic;
using NUnit.Framework;
using toolbox.AbilitySystem;
using toolbox.AbilitySystem.Authoring;
using UnityEngine;

namespace toolbox.Tests
{
    /// <summary>
    /// Exercises the public authoring API only (no internal fields), proving that code outside
    /// Toolbox can build working definitions without reflection.
    /// </summary>
    public class AuthoringTests
    {
        private AuthoringScope scope;
        private AbilitySystemCore core;
        private AttributeDefinition health;

        [SetUp]
        public void SetUp()
        {
            scope = new AuthoringScope();
            core = new AbilitySystemCore();
            health = scope.Attribute("Attr_Health", min: 0f, max: 100f);
            core.Attributes.AddAttribute(health, 50f);
        }

        [TearDown]
        public void TearDown() => scope.Dispose();

        // --- Attributes -------------------------------------------------------------------------

        [Test]
        public void Attribute_WithBounds_ExposesAndClamps()
        {
            Assert.That(health.name, Is.EqualTo("Attr_Health"));
            Assert.That(health.HasMin, Is.True);
            Assert.That(health.MinValue, Is.EqualTo(0f));
            Assert.That(health.HasMax, Is.True);
            Assert.That(health.MaxValue, Is.EqualTo(100f));

            core.TryApplyEffect(scope.Effect(EffectBuilder.Infinite().Modifier(health, ModifierChannel.Add, 80f)));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(100f), "current value clamps to max");

            core.Attributes.SetBaseValue(health, -20f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(0f), "base value clamps to min");
        }

        [Test]
        public void Attribute_OnlyMin_LeavesUpperUnbounded()
        {
            var money = scope.Attribute("Attr_Money", min: 0f);
            Assert.That(money.HasMin, Is.True);
            Assert.That(money.HasMax, Is.False);
            Assert.That(money.Clamp(1e9f), Is.EqualTo(1e9f));
            Assert.That(money.Clamp(-1f), Is.EqualTo(0f));
        }

        [Test]
        public void Attribute_NoBounds_DoesNotClamp()
        {
            var free = scope.Attribute("Attr_Free");
            Assert.That(free.HasMin, Is.False);
            Assert.That(free.HasMax, Is.False);
            Assert.That(free.Clamp(float.MaxValue), Is.EqualTo(float.MaxValue));
            Assert.That(free.Clamp(float.MinValue), Is.EqualTo(float.MinValue));
        }

        [Test]
        public void Attribute_EqualBounds_PinsValue()
        {
            var pinned = scope.Attribute("Attr_Pinned", min: 5f, max: 5f);
            Assert.That(pinned.Clamp(-3f), Is.EqualTo(5f));
            Assert.That(pinned.Clamp(30f), Is.EqualTo(5f));
        }

        [Test]
        public void Attribute_MinAboveMax_Throws()
        {
            Assert.Throws<ArgumentException>(() => AbilityAuthoring.Attribute("Bad", min: 10f, max: 1f));
        }

        [Test]
        public void SetBounds_NullBound_ClearsIt()
        {
            AbilityAuthoring.SetBounds(health, null, 10f);
            Assert.That(health.HasMin, Is.False);
            Assert.That(health.HasMax, Is.True);
            Assert.That(health.Clamp(-50f), Is.EqualTo(-50f));
            Assert.That(health.Clamp(50f), Is.EqualTo(10f));
        }

        // --- Tags -------------------------------------------------------------------------------

        [Test]
        public void Tag_WithParent_FormsHierarchy()
        {
            var status = scope.Tag("Status");
            var debuff = scope.Tag("Debuff", status);
            var stunned = scope.Tag("Stunned", debuff);

            Assert.That(stunned.Parent, Is.SameAs(debuff));
            Assert.That(status.Parent, Is.Null);
            Assert.That(stunned.GetFullPath(), Is.EqualTo("Status.Debuff.Stunned"));
            Assert.That(stunned.Matches(status), Is.True);
            Assert.That(status.Matches(stunned), Is.False);

            core.Tags.AddTag(stunned);
            Assert.That(core.Tags.HasTag(status), Is.True, "owning a child satisfies an ancestor query");
        }

        [Test]
        public void SetParent_WouldCreateCycle_Throws()
        {
            var a = scope.Tag("A");
            var b = scope.Tag("B", a);

            Assert.Throws<ArgumentException>(() => AbilityAuthoring.SetParent(a, b));
            Assert.Throws<ArgumentException>(() => AbilityAuthoring.SetParent(a, a));
            Assert.That(a.Parent, Is.Null, "a rejected re-parent leaves the tag unchanged");

            AbilityAuthoring.SetParent(b, null);
            Assert.That(b.Parent, Is.Null);
        }

        [Test]
        public void Tags_FromTags_BuildsContainer()
        {
            var status = scope.Tag("Status");
            var stunned = scope.Tag("Stunned", status);

            var container = AbilityAuthoring.Tags(stunned);
            Assert.That(container.Count, Is.EqualTo(1));
            Assert.That(container.ContainsMatch(status), Is.True);
            Assert.That(AbilityAuthoring.Tags().IsEmpty, Is.True);
            Assert.That(AbilityAuthoring.Tags(null).IsEmpty, Is.True);
        }

        // --- Effects ----------------------------------------------------------------------------

        [Test]
        public void Infinite_WithModifiersAndGrantedTags_AppliesUntilRemoved()
        {
            var mood = scope.Attribute("Attr_Mood");
            core.Attributes.AddAttribute(mood, 1f);
            var homeless = scope.Tag("Homeless");

            var effect = scope.Effect(EffectBuilder.Infinite("GE_Homeless")
                .Modifier(mood, ModifierChannel.Add, -0.6f)
                .Modifier(health, ModifierChannel.PercentAdd, -0.5f)
                .GrantTag(homeless));

            Assert.That(effect.name, Is.EqualTo("GE_Homeless"));
            Assert.That(effect.DurationPolicy, Is.EqualTo(EffectDurationPolicy.Infinite));
            Assert.That(effect.Modifiers.Count, Is.EqualTo(2));

            Assert.That(core.TryApplyEffect(core.MakeEffectSpec(effect), out var active), Is.True);
            Assert.That(core.Attributes.GetValue(mood), Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(25f));
            Assert.That(core.Tags.HasTag(homeless), Is.True);

            core.Tick(1e6f);
            Assert.That(core.ActiveEffects.Count, Is.EqualTo(1), "infinite effects never expire");

            core.RemoveEffect(active);
            Assert.That(core.Attributes.GetValue(mood), Is.EqualTo(1f));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(50f));
            Assert.That(core.Tags.HasTag(homeless), Is.False);
        }

        [Test]
        public void DurationPeriodic_TicksEachPeriod_ThenExpires()
        {
            var sick = scope.Tag("Sick");
            var executions = 0;
            core.EffectExecuted += _ => executions++;

            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Illness", 3f)
                .Periodic(1f, executeOnApplication: true)
                .Modifier(health, ModifierChannel.Add, -5f)
                .GrantTag(sick)));

            Assert.That(executions, Is.EqualTo(1), "executes on application");
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(45f));
            Assert.That(core.Tags.HasTag(sick), Is.True);

            core.Tick(2.5f);
            Assert.That(executions, Is.EqualTo(3));
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(35f));
            Assert.That(core.Tags.HasTag(sick), Is.True);

            core.Tick(0.6f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(30f), "the tick at t=3 lands before expiry");
            Assert.That(core.ActiveEffects, Is.Empty);
            Assert.That(core.Tags.HasTag(sick), Is.False);
        }

        [Test]
        public void Periodic_WithoutExecuteOnApplication_WaitsForFirstPeriod()
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Infinite().Periodic(2f).Modifier(health, ModifierChannel.Add, 1f)));
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(50f));
            core.Tick(1.9f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(50f));
            core.Tick(0.2f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(51f));
        }

        [Test]
        public void Duration_Zero_ExpiresOnFirstTick()
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Blink", 0f).Modifier(health, ModifierChannel.Add, 10f)));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(60f));
            core.Tick(0f);
            Assert.That(core.ActiveEffects, Is.Empty);
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(50f));
        }

        [Test]
        public void Duration_LevelScaled_UsesSpecLevel()
        {
            var duration = new ScalableFloat(2f) { scaleWithLevel = true, levelCurve = AnimationCurve.Linear(1f, 1f, 3f, 3f) };
            var effect = scope.Effect(EffectBuilder.Duration("GE_Scaled", duration));

            core.TryApplyEffect(core.MakeEffectSpec(effect, level: 3f), out var active);
            Assert.That(active.TotalDuration, Is.EqualTo(6f));
        }

        [Test]
        public void Instant_Modifier_ExecutesAgainstBase()
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Instant("GE_Hit").Modifier(health, ModifierChannel.Add, -20f)));
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(30f));
            Assert.That(core.ActiveEffects, Is.Empty);
        }

        [Test]
        public void AttributeMagnitude_SourceAttribute_ScalesModifier()
        {
            var strength = scope.Attribute("Attr_Strength");
            core.Attributes.AddAttribute(strength, 40f);
            var magnitude = scope.AttributeMagnitude(strength, CaptureSource.Source, CaptureTiming.OnApplication,
                coefficient: -0.25f, name: "Mag_Strength");

            Assert.That(magnitude.name, Is.EqualTo("Mag_Strength"));

            core.TryApplyEffect(scope.Effect(EffectBuilder.Instant().Modifier(health, ModifierChannel.Add, magnitude)));
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(40f), "50 - 0.25 * 40");
        }

        [Test]
        public void AttributeMagnitude_TargetLive_ReadsTargetEachPeriod()
        {
            var source = new AbilitySystemCore();
            var regen = scope.Attribute("Attr_Regen");
            core.Attributes.AddAttribute(regen, 2f);
            var magnitude = scope.AttributeMagnitude(regen, CaptureSource.Target, CaptureTiming.OnEvaluation);

            var effect = scope.Effect(EffectBuilder.Infinite().Periodic(1f).Modifier(health, ModifierChannel.Add, magnitude));
            core.TryApplyEffect(source.MakeEffectSpec(effect), out _);

            core.Tick(1f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(52f));
            core.Attributes.SetBaseValue(regen, 5f);
            core.Tick(1f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(57f), "live capture sees the new value");
        }

        [Test]
        public void RequireAndBlockTags_GateApplication()
        {
            var awake = scope.Tag("Awake");
            var asleep = scope.Tag("Asleep");
            var effect = scope.Effect(EffectBuilder.Infinite().RequireTag(awake).BlockTag(asleep));

            Assert.That(core.TryApplyEffect(effect), Is.False, "required tag missing");
            core.Tags.AddTag(awake);
            core.Tags.AddTag(asleep);
            Assert.That(core.TryApplyEffect(effect), Is.False, "blocked tag present");
            core.Tags.RemoveTag(asleep);
            Assert.That(core.TryApplyEffect(effect), Is.True);
        }

        [Test]
        public void OngoingRequireTag_Missing_InhibitsEffect()
        {
            var indoors = scope.Tag("Indoors");
            var effect = scope.Effect(EffectBuilder.Infinite().OngoingRequireTag(indoors).Modifier(health, ModifierChannel.Add, 10f));

            core.TryApplyEffect(core.MakeEffectSpec(effect), out var active);
            Assert.That(active.IsInhibited, Is.True);
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(50f));

            core.Tags.AddTag(indoors);
            Assert.That(active.IsInhibited, Is.False);
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(60f));
        }

        [Test]
        public void RemoveEffectsWithTag_DispelsMatchingEffects()
        {
            var status = scope.Tag("Status");
            var poisoned = scope.Tag("Poisoned", status);

            core.TryApplyEffect(scope.Effect(EffectBuilder.Infinite().GrantTag(poisoned).Modifier(health, ModifierChannel.Add, -10f)));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(40f));

            core.TryApplyEffect(scope.Effect(EffectBuilder.Instant("GE_Cure").RemoveEffectsWithTag(status)));
            Assert.That(core.ActiveEffects, Is.Empty);
            Assert.That(core.Tags.HasTag(poisoned), Is.False);
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(50f));
        }

        [Test]
        public void StackByTarget_StacksUpToMax_AndRefreshesDuration()
        {
            var effect = scope.Effect(EffectBuilder.Duration("GE_Coffee", 4f)
                .Modifier(health, ModifierChannel.Add, 5f)
                .StackByTarget(maxStacks: 2, refreshDurationOnStack: true));

            core.TryApplyEffect(core.MakeEffectSpec(effect), out var active);
            core.Tick(3f);
            core.TryApplyEffect(effect);
            core.TryApplyEffect(effect);

            Assert.That(core.ActiveEffects.Count, Is.EqualTo(1));
            Assert.That(active.StackCount, Is.EqualTo(2), "capped at max stacks");
            Assert.That(active.RemainingDuration, Is.EqualTo(4f), "refreshed on stack");
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(60f));
        }

        [Test]
        public void Stacking_ResetPeriodOnStack_RestartsTimer()
        {
            var effect = scope.Effect(EffectBuilder.Infinite().Periodic(1f).Modifier(health, ModifierChannel.Add, 1f)
                .Stacking(EffectStackingPolicy.AggregateByTarget, maxStacks: 3, resetPeriodOnStack: true));

            Assert.That(effect.Stacking, Is.EqualTo(EffectStackingPolicy.AggregateByTarget));
            Assert.That(effect.MaxStacks, Is.EqualTo(3));
            Assert.That(effect.ResetPeriodOnStack, Is.True);
            Assert.That(effect.RefreshDurationOnStack, Is.False);

            core.TryApplyEffect(effect);
            core.Tick(0.9f);
            core.TryApplyEffect(effect);
            core.Tick(0.9f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(50f), "timer restarted, no tick yet");
            core.Tick(0.2f);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(52f), "one tick, two stacks");
        }

        [Test]
        public void Build_WritesEveryAuthoredField()
        {
            var a = scope.Tag("A");
            var b = scope.Tag("B");
            var c = scope.Tag("C");
            var d = scope.Tag("D");
            var e = scope.Tag("E");

            var effect = scope.Effect(EffectBuilder.Duration("GE_All", 7f)
                .Periodic(0.5f, executeOnApplication: true)
                .Modifier(health, ModifierChannel.Override, 3f)
                .GrantTag(a)
                .RequireTag(b)
                .BlockTag(c)
                .OngoingRequireTag(d)
                .RemoveEffectsWithTag(e)
                .StackByTarget(5, refreshDurationOnStack: true, resetPeriodOnStack: true));

            Assert.That(effect.DurationPolicy, Is.EqualTo(EffectDurationPolicy.Duration));
            Assert.That(effect.Duration.baseValue, Is.EqualTo(7f));
            Assert.That(effect.IsPeriodic, Is.True);
            Assert.That(effect.Period.baseValue, Is.EqualTo(0.5f));
            Assert.That(effect.ExecuteOnApplication, Is.True);
            Assert.That(effect.Modifiers[0].attribute, Is.SameAs(health));
            Assert.That(effect.Modifiers[0].channel, Is.EqualTo(ModifierChannel.Override));
            Assert.That(effect.Modifiers[0].magnitude.baseValue, Is.EqualTo(3f));
            Assert.That(effect.GrantedTags.Tags, Is.EqualTo(new[] { a }));
            Assert.That(effect.ApplicationRequiredTags.Tags, Is.EqualTo(new[] { b }));
            Assert.That(effect.ApplicationBlockedTags.Tags, Is.EqualTo(new[] { c }));
            Assert.That(effect.OngoingRequiredTags.Tags, Is.EqualTo(new[] { d }));
            Assert.That(effect.RemoveEffectsWithTags.Tags, Is.EqualTo(new[] { e }));
            Assert.That(effect.Stacking, Is.EqualTo(EffectStackingPolicy.AggregateByTarget));
            Assert.That(effect.MaxStacks, Is.EqualTo(5));
            Assert.That(effect.RefreshDurationOnStack, Is.True);
            Assert.That(effect.ResetPeriodOnStack, Is.True);
        }

        [Test]
        public void Build_Twice_ProducesIndependentInstances()
        {
            var tag = scope.Tag("T");
            var builder = EffectBuilder.Infinite("GE_Template").Modifier(health, ModifierChannel.Add, 1f).GrantTag(tag);
            var first = scope.Effect(builder);
            builder.Modifier(health, ModifierChannel.Add, 2f);
            var second = scope.Effect(builder);

            Assert.That(first, Is.Not.SameAs(second));
            Assert.That(first.Modifiers.Count, Is.EqualTo(1), "later builder edits do not leak into built assets");
            Assert.That(second.Modifiers.Count, Is.EqualTo(2));
            Assert.That(first.GrantedTags, Is.Not.SameAs(second.GrantedTags));
        }

        [Test]
        public void WriteTo_ExistingDefinition_OverwritesFields()
        {
            var existing = scope.Effect(EffectBuilder.Duration("GE_Old", 9f).Periodic(1f).GrantTag(scope.Tag("Old")));

            EffectBuilder.Infinite("GE_New").Modifier(health, ModifierChannel.Add, 4f).WriteTo(existing);

            Assert.That(existing.name, Is.EqualTo("GE_New"));
            Assert.That(existing.DurationPolicy, Is.EqualTo(EffectDurationPolicy.Infinite));
            Assert.That(existing.IsPeriodic, Is.False);
            Assert.That(existing.GrantedTags.IsEmpty, Is.True);
            Assert.That(existing.Modifiers.Count, Is.EqualTo(1));
        }

        [Test]
        public void Build_NoName_KeepsDefaultName()
        {
            var effect = scope.Effect(EffectBuilder.Infinite());
            Assert.That(effect.name, Is.Empty);
        }

        // --- Validation -------------------------------------------------------------------------

        [Test]
        public void Build_InstantWithLifetimeFeatures_Throws()
        {
            var tag = scope.Tag("T");
            Assert.Throws<InvalidOperationException>(() => EffectBuilder.Instant().Periodic(1f).Build());
            Assert.Throws<InvalidOperationException>(() => EffectBuilder.Instant().GrantTag(tag).Build());
            Assert.Throws<InvalidOperationException>(() => EffectBuilder.Instant().OngoingRequireTag(tag).Build());
            Assert.Throws<InvalidOperationException>(() => EffectBuilder.Instant().StackByTarget(2).Build());
        }

        [Test]
        public void Builder_InvalidArguments_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Duration("X", -1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Duration("X", float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Duration("X", float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Infinite().Periodic(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Infinite().Periodic(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => EffectBuilder.Infinite().StackByTarget(0));
            Assert.Throws<ArgumentNullException>(() => EffectBuilder.Infinite().GrantTag((GameplayTag)null));
            Assert.Throws<ArgumentNullException>(() => EffectBuilder.Infinite().Modifier(null, ModifierChannel.Add, 1f));
            Assert.Throws<ArgumentNullException>(() =>
                EffectBuilder.Infinite().Modifier(health, ModifierChannel.Add, (MagnitudeCalculation)null));
            Assert.Throws<ArgumentException>(() => EffectBuilder.Infinite().Modifier(new EffectModifierDefinition()));
            Assert.Throws<ArgumentNullException>(() => EffectBuilder.Infinite().WriteTo(null));
            Assert.Throws<ArgumentNullException>(() => AbilityAuthoring.AttributeMagnitude(null));
        }

        // --- Scope ------------------------------------------------------------------------------

        [Test]
        public void AuthoringScope_Dispose_DestroysEverythingTracked()
        {
            var local = new AuthoringScope();
            var created = new List<UnityEngine.Object>
            {
                local.Attribute("A"),
                local.Tag("T"),
                local.Effect(EffectBuilder.Infinite()),
                local.Track(AbilityAuthoring.Tag("Tracked")),
            };
            created.Add(local.AttributeMagnitude((AttributeDefinition)created[0]));
            Assert.That(local.Count, Is.EqualTo(5));

            local.Dispose();
            Assert.That(local.Count, Is.EqualTo(0));
            foreach (var asset in created)
                Assert.That(asset == null, Is.True, "destroyed objects compare equal to null");

            Assert.DoesNotThrow(local.Dispose, "second dispose is a no-op");
        }
    }
}
