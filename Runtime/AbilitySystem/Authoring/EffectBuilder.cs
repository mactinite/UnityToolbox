using System;
using System.Collections.Generic;
using UnityEngine;

namespace toolbox.AbilitySystem.Authoring
{
    /// <summary>
    /// Fluent builder for <see cref="GameplayEffectDefinition"/> covering every authored field:
    /// <code>
    /// var homeless = EffectBuilder.Infinite("GE_Homeless")
    ///     .Modifier(mood, ModifierChannel.Add, -0.6f)
    ///     .GrantTag(homelessTag)
    ///     .Build();
    /// </code>
    /// <see cref="Build"/> creates a new instance on every call (the builder can be reused as a
    /// template); <see cref="WriteTo"/> overwrites an existing asset instead, for import tools that
    /// create the asset through the AssetDatabase. The caller owns and destroys what it builds.
    /// Durations and periods use the same time unit the owner's <see cref="AbilitySystemCore.Tick"/> is driven with.
    /// </summary>
    public sealed class EffectBuilder
    {
        private readonly string name;
        private readonly EffectDurationPolicy durationPolicy;
        private readonly ScalableFloat duration;
        private bool isPeriodic;
        private ScalableFloat period = new(1f);
        private bool executeOnApplication;
        private readonly List<EffectModifierDefinition> modifiers = new();
        private readonly List<GameplayTag> grantedTags = new();
        private readonly List<GameplayTag> applicationRequiredTags = new();
        private readonly List<GameplayTag> applicationBlockedTags = new();
        private readonly List<GameplayTag> ongoingRequiredTags = new();
        private readonly List<GameplayTag> removeEffectsWithTags = new();
        private EffectStackingPolicy stacking = EffectStackingPolicy.None;
        private int maxStacks = 1;
        private bool refreshDurationOnStack;
        private bool resetPeriodOnStack;

        private EffectBuilder(string name, EffectDurationPolicy durationPolicy, ScalableFloat duration)
        {
            this.name = name;
            this.durationPolicy = durationPolicy;
            this.duration = duration;
        }

        /// <summary>An effect that executes once against base values (damage, a cost).</summary>
        public static EffectBuilder Instant(string name = null) =>
            new(name, EffectDurationPolicy.Instant, new ScalableFloat(1f));

        /// <summary>An effect active for <paramref name="duration"/>, then removed.</summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative or not finite.</exception>
        public static EffectBuilder Duration(string name, float duration) =>
            Duration(name, new ScalableFloat(duration));

        /// <summary>An effect active for a (optionally level-scaled) duration, then removed.</summary>
        public static EffectBuilder Duration(string name, ScalableFloat duration)
        {
            if (duration.baseValue < 0f || float.IsNaN(duration.baseValue) || float.IsInfinity(duration.baseValue))
                throw new ArgumentOutOfRangeException(nameof(duration), duration.baseValue,
                    "Duration must be finite and >= 0; use Infinite for an unbounded effect.");

            return new EffectBuilder(name, EffectDurationPolicy.Duration, duration);
        }

        /// <summary>An effect active until removed explicitly (an equip bonus, a trait).</summary>
        public static EffectBuilder Infinite(string name = null) =>
            new(name, EffectDurationPolicy.Infinite, new ScalableFloat(1f));

        /// <summary>
        /// Execute the modifiers against base values every <paramref name="period"/> instead of applying
        /// them continuously; <paramref name="executeOnApplication"/> also executes once on application.
        /// </summary>
        public EffectBuilder Periodic(float period, bool executeOnApplication = false) =>
            Periodic(new ScalableFloat(period), executeOnApplication);

        /// <summary>As above, with a level-scaled period.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The period's base value is not a finite number above 0.</exception>
        public EffectBuilder Periodic(ScalableFloat period, bool executeOnApplication = false)
        {
            if (!(period.baseValue > 0f) || float.IsInfinity(period.baseValue))
                throw new ArgumentOutOfRangeException(nameof(period), period.baseValue, "Period must be finite and > 0.");

            isPeriodic = true;
            this.period = period;
            this.executeOnApplication = executeOnApplication;
            return this;
        }

        /// <summary>Adds a modifier row with a constant magnitude.</summary>
        public EffectBuilder Modifier(AttributeDefinition attribute, ModifierChannel channel, float magnitude) =>
            Modifier(AbilityAuthoring.Modifier(attribute, channel, magnitude));

        /// <summary>Adds a modifier row with a level-scaled magnitude.</summary>
        public EffectBuilder Modifier(AttributeDefinition attribute, ModifierChannel channel, ScalableFloat magnitude) =>
            Modifier(AbilityAuthoring.Modifier(attribute, channel, magnitude));

        /// <summary>Adds a modifier row whose magnitude comes from a calculation asset (e.g. <see cref="AttributeBackedMagnitude"/>).</summary>
        public EffectBuilder Modifier(AttributeDefinition attribute, ModifierChannel channel, MagnitudeCalculation customMagnitude) =>
            Modifier(AbilityAuthoring.Modifier(attribute, channel, customMagnitude));

        /// <summary>Adds a prepared modifier row.</summary>
        public EffectBuilder Modifier(EffectModifierDefinition modifier)
        {
            if (modifier.attribute == null)
                throw new ArgumentException("Modifier rows need an attribute.", nameof(modifier));

            modifiers.Add(modifier);
            return this;
        }

        /// <summary>Tags the target owns while the effect is active (Duration/Infinite only).</summary>
        public EffectBuilder GrantTag(params GameplayTag[] tags) => AddTags(grantedTags, tags);

        /// <summary>The target must own all of these for the effect to apply.</summary>
        public EffectBuilder RequireTag(params GameplayTag[] tags) => AddTags(applicationRequiredTags, tags);

        /// <summary>The effect will not apply while the target owns any of these.</summary>
        public EffectBuilder BlockTag(params GameplayTag[] tags) => AddTags(applicationBlockedTags, tags);

        /// <summary>While active, the effect only functions while the target owns all of these; otherwise it is inhibited.</summary>
        public EffectBuilder OngoingRequireTag(params GameplayTag[] tags) => AddTags(ongoingRequiredTags, tags);

        /// <summary>Applying the effect removes active effects whose granted tags match any of these (a dispel).</summary>
        public EffectBuilder RemoveEffectsWithTag(params GameplayTag[] tags) => AddTags(removeEffectsWithTags, tags);

        /// <summary>Re-applying while active adds a stack to the existing instance, up to <paramref name="maxStacks"/>.</summary>
        public EffectBuilder StackByTarget(int maxStacks, bool refreshDurationOnStack = false, bool resetPeriodOnStack = false) =>
            Stacking(EffectStackingPolicy.AggregateByTarget, maxStacks, refreshDurationOnStack, resetPeriodOnStack);

        /// <summary>Sets every stacking field explicitly.</summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStacks"/> is below 1.</exception>
        public EffectBuilder Stacking(EffectStackingPolicy policy, int maxStacks = 1,
            bool refreshDurationOnStack = false, bool resetPeriodOnStack = false)
        {
            if (maxStacks < 1)
                throw new ArgumentOutOfRangeException(nameof(maxStacks), maxStacks, "Max stacks must be at least 1.");

            stacking = policy;
            this.maxStacks = maxStacks;
            this.refreshDurationOnStack = refreshDurationOnStack;
            this.resetPeriodOnStack = resetPeriodOnStack;
            return this;
        }

        /// <summary>Creates a new effect definition from the builder's current state.</summary>
        /// <exception cref="InvalidOperationException">The configuration is one the inspector would warn about
        /// (an Instant effect that is periodic, grants tags or stacks).</exception>
        public GameplayEffectDefinition Build()
        {
            Validate();
            var effect = ScriptableObject.CreateInstance<GameplayEffectDefinition>();
            Write(effect);
            return effect;
        }

        /// <summary>Overwrites every authored field (and the name, when one was given) of an existing definition.</summary>
        public void WriteTo(GameplayEffectDefinition effect)
        {
            if (effect == null)
                throw new ArgumentNullException(nameof(effect));

            Validate();
            Write(effect);
        }

        private void Validate()
        {
            if (durationPolicy != EffectDurationPolicy.Instant)
                return;

            var label = string.IsNullOrEmpty(name) ? "Instant effect" : $"Instant effect '{name}'";
            if (isPeriodic)
                throw new InvalidOperationException($"{label} cannot be periodic.");
            if (grantedTags.Count > 0)
                throw new InvalidOperationException($"{label} cannot grant tags; it has no active lifetime.");
            if (ongoingRequiredTags.Count > 0)
                throw new InvalidOperationException($"{label} cannot have ongoing tag requirements; it has no active lifetime.");
            if (stacking != EffectStackingPolicy.None)
                throw new InvalidOperationException($"{label} cannot stack; it has no active lifetime.");
        }

        private void Write(GameplayEffectDefinition effect)
        {
            if (name != null)
                effect.name = name;

            effect.durationPolicy = durationPolicy;
            effect.duration = duration;
            effect.isPeriodic = isPeriodic;
            effect.period = period;
            effect.executeOnApplication = executeOnApplication;
            effect.modifiers = modifiers.ToArray();
            effect.grantedTags = new GameplayTagContainer(grantedTags.ToArray());
            effect.applicationRequiredTags = new GameplayTagContainer(applicationRequiredTags.ToArray());
            effect.applicationBlockedTags = new GameplayTagContainer(applicationBlockedTags.ToArray());
            effect.ongoingRequiredTags = new GameplayTagContainer(ongoingRequiredTags.ToArray());
            effect.removeEffectsWithTags = new GameplayTagContainer(removeEffectsWithTags.ToArray());
            effect.stacking = stacking;
            effect.maxStacks = maxStacks;
            effect.refreshDurationOnStack = refreshDurationOnStack;
            effect.resetPeriodOnStack = resetPeriodOnStack;
        }

        private EffectBuilder AddTags(List<GameplayTag> target, GameplayTag[] tags)
        {
            if (tags == null)
                throw new ArgumentNullException(nameof(tags));

            for (var i = 0; i < tags.Length; i++)
            {
                if (tags[i] == null)
                    throw new ArgumentNullException(nameof(tags), $"Tag at index {i} is null.");
            }

            target.AddRange(tags);
            return this;
        }
    }
}
