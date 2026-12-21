using System;
using System.Collections.Generic;

namespace toolbox.AbilitySystem
{
    /// <summary>
    /// The persistent state of one <see cref="AbilitySystemCore"/>: attribute base values, loose tags
    /// and active effects. Plain data only (strings, numbers, lists, no engine object references), so
    /// JsonUtility, Newtonsoft or any field-based serializer can write it. Definitions are named by the
    /// keys the caller chose at capture time. Derived state (current values, modifiers, effect-granted
    /// tags) is not stored; <see cref="AbilitySystemCore.RestoreSnapshot"/> rebuilds it.
    /// </summary>
    [Serializable]
    public sealed class AbilitySystemSnapshot
    {
        /// <summary>
        /// Format version written by this build of Toolbox. 2: effect timers (<see cref="ActiveEffectSnapshot.remainingDuration"/>,
        /// <see cref="ActiveEffectSnapshot.totalDuration"/>, <see cref="ActiveEffectSnapshot.timeUntilPeriodTick"/>) are
        /// doubles. Version 1 wrote them as floats; restoring a v1 snapshot reads them back as float values.
        /// </summary>
        public const int CurrentVersion = 2;

        public int version = CurrentVersion;
        public List<AttributeBaseSnapshot> attributes = new();
        public List<TagCountSnapshot> looseTags = new();
        public List<ActiveEffectSnapshot> effects = new();
    }

    /// <summary>The base value of one attribute.</summary>
    [Serializable]
    public sealed class AttributeBaseSnapshot
    {
        public string attributeKey;
        public float baseValue;
    }

    /// <summary>A tag granted directly on the owner (not by an effect or an active ability), with its grant count.</summary>
    [Serializable]
    public sealed class TagCountSnapshot
    {
        public string tagKey;
        public int count;
    }

    /// <summary>One active Duration/Infinite effect.</summary>
    [Serializable]
    public sealed class ActiveEffectSnapshot
    {
        public string definitionKey;

        /// <summary>Key of the source owner as named by the capture's source namer; empty means "this owner".</summary>
        public string sourceKey = string.Empty;

        public float level;

        /// <summary>True for Infinite effects; the duration fields are then 0 (JSON has no infinity).</summary>
        public bool isInfinite;

        /// <summary>Time left (<see cref="ActiveGameplayEffect.RemainingTime"/>); a double since version 2.</summary>
        public double remainingDuration;

        /// <summary>Full duration (<see cref="ActiveGameplayEffect.TotalTime"/>); a double since version 2.</summary>
        public double totalDuration;

        public int stackCount = 1;

        /// <summary>Time until the next periodic execution (periodic effects only); a double since version 2.</summary>
        public double timeUntilPeriodTick;

        public bool isInhibited;

        /// <summary>Continuous-modifier magnitudes fixed at application, one per modifier row (empty for periodic effects).</summary>
        public List<float> modifierMagnitudes = new();

        /// <summary>Attribute values the spec captured (attribute-backed magnitudes captured on application).</summary>
        public List<CapturedAttributeSnapshot> capturedAttributes = new();
    }

    /// <summary>One attribute value captured by an effect spec.</summary>
    [Serializable]
    public sealed class CapturedAttributeSnapshot
    {
        public string attributeKey;
        public CaptureSource from;
        public float value;
    }
}
