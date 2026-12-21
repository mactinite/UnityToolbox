using System;
using UnityEngine;

namespace toolbox.AbilitySystem.Authoring
{
    /// <summary>
    /// Creates and configures ability-system definition assets from code — for tests, data import
    /// tools and procedural content. Every factory returns an ordinary
    /// <see cref="ScriptableObject.CreateInstance{T}()"/> instance that the caller owns and must destroy
    /// (or wrap creation in an <see cref="AuthoringScope"/>). Effects are built with <see cref="EffectBuilder"/>.
    /// </summary>
    public static class AbilityAuthoring
    {
        /// <summary>A new attribute, optionally clamped to <paramref name="min"/> and/or <paramref name="max"/>.</summary>
        /// <exception cref="ArgumentException">Both bounds are set and <paramref name="min"/> is greater than <paramref name="max"/>.</exception>
        public static AttributeDefinition Attribute(string name, float? min = null, float? max = null)
        {
            ValidateBounds(min, max);
            var attribute = ScriptableObject.CreateInstance<AttributeDefinition>();
            if (name != null)
                attribute.name = name;
            ApplyBounds(attribute, min, max);
            return attribute;
        }

        /// <summary>Replaces the bounds of an existing attribute (null clears that bound).</summary>
        public static void SetBounds(AttributeDefinition attribute, float? min, float? max)
        {
            if (attribute == null)
                throw new ArgumentNullException(nameof(attribute));

            ValidateBounds(min, max);
            ApplyBounds(attribute, min, max);
        }

        /// <summary>A new tag named <paramref name="name"/> (the leaf name, e.g. "Stunned"), nested under <paramref name="parent"/>.</summary>
        public static GameplayTag Tag(string name, GameplayTag parent = null)
        {
            var tag = ScriptableObject.CreateInstance<GameplayTag>();
            if (name != null)
                tag.name = name;
            tag.parent = parent;
            return tag;
        }

        /// <summary>Re-parents an existing tag. Null makes it a root tag.</summary>
        /// <exception cref="ArgumentException">The change would create a parent cycle.</exception>
        public static void SetParent(GameplayTag tag, GameplayTag parent)
        {
            if (tag == null)
                throw new ArgumentNullException(nameof(tag));
            if (parent != null && (parent == tag || parent.IsDescendantOf(tag)))
                throw new ArgumentException($"Parenting '{tag.name}' under '{parent.name}' would create a cycle.", nameof(parent));

            tag.parent = parent;
        }

        /// <summary>An authored tag list. Null entries are kept as data and ignored by queries, as in the inspector.</summary>
        public static GameplayTagContainer Tags(params GameplayTag[] tags) =>
            tags == null ? new GameplayTagContainer() : new GameplayTagContainer(tags);

        /// <summary>A magnitude of <c>coefficient * attribute</c> read from the effect's source or target.</summary>
        public static AttributeBackedMagnitude AttributeMagnitude(
            AttributeDefinition attribute,
            CaptureSource captureFrom = CaptureSource.Source,
            CaptureTiming captureWhen = CaptureTiming.OnApplication,
            float coefficient = 1f,
            string name = null) =>
            AttributeMagnitude(attribute, captureFrom, captureWhen, new ScalableFloat(coefficient), name);

        /// <summary>As above, with a level-scaling coefficient.</summary>
        public static AttributeBackedMagnitude AttributeMagnitude(
            AttributeDefinition attribute,
            CaptureSource captureFrom,
            CaptureTiming captureWhen,
            ScalableFloat coefficient,
            string name = null)
        {
            if (attribute == null)
                throw new ArgumentNullException(nameof(attribute));

            var magnitude = ScriptableObject.CreateInstance<AttributeBackedMagnitude>();
            if (name != null)
                magnitude.name = name;
            magnitude.attribute = attribute;
            magnitude.captureFrom = captureFrom;
            magnitude.captureWhen = captureWhen;
            magnitude.coefficient = coefficient;
            return magnitude;
        }

        /// <summary>A modifier row with an inline constant magnitude.</summary>
        public static EffectModifierDefinition Modifier(AttributeDefinition attribute, ModifierChannel channel, float magnitude) =>
            Modifier(attribute, channel, new ScalableFloat(magnitude));

        /// <summary>A modifier row with an inline (optionally level-scaled) magnitude.</summary>
        public static EffectModifierDefinition Modifier(AttributeDefinition attribute, ModifierChannel channel, ScalableFloat magnitude)
        {
            if (attribute == null)
                throw new ArgumentNullException(nameof(attribute));

            return new EffectModifierDefinition { attribute = attribute, channel = channel, magnitude = magnitude };
        }

        /// <summary>A modifier row whose magnitude comes from a calculation asset (replaces the inline value).</summary>
        public static EffectModifierDefinition Modifier(AttributeDefinition attribute, ModifierChannel channel, MagnitudeCalculation customMagnitude)
        {
            if (attribute == null)
                throw new ArgumentNullException(nameof(attribute));
            if (customMagnitude == null)
                throw new ArgumentNullException(nameof(customMagnitude));

            return new EffectModifierDefinition { attribute = attribute, channel = channel, customMagnitude = customMagnitude };
        }

        private static void ValidateBounds(float? min, float? max)
        {
            if (min.HasValue && max.HasValue && min.Value > max.Value)
                throw new ArgumentException($"Attribute min ({min.Value}) is greater than max ({max.Value}).");
        }

        private static void ApplyBounds(AttributeDefinition attribute, float? min, float? max)
        {
            attribute.hasMin = min.HasValue;
            attribute.minValue = min ?? 0f;
            attribute.hasMax = max.HasValue;
            attribute.maxValue = max ?? 0f;
        }
    }
}
