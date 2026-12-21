using System;
using System.Collections.Generic;
using Object = UnityEngine.Object;

namespace toolbox.AbilitySystem
{
    // Snapshot capture and restore. See AbilitySystemSnapshot for the data shape.
    public sealed partial class AbilitySystemCore
    {
        private bool snapshotRestoring;

        /// <summary>
        /// Raised once at the end of <see cref="RestoreSnapshot"/>. Restoring raises no
        /// <see cref="EffectApplied"/>, <see cref="EffectRemoved"/> or <see cref="EffectExecuted"/>
        /// events (tag and attribute change events still fire), so hosts refresh from here.
        /// </summary>
        public event Action SnapshotRestored;

        /// <summary>Captures this core's state; see the overload with a report for details.</summary>
        public AbilitySystemSnapshot CaptureSnapshot(Func<Object, string> keyOf, Func<AbilitySystemCore, string> sourceKeyOf = null) =>
            CaptureSnapshot(keyOf, sourceKeyOf, out _);

        /// <summary>
        /// Captures attribute base values, loose tags (granted directly, not by effects or active
        /// abilities) with their counts, and every active effect with its timers, stacks, inhibition,
        /// fixed modifier magnitudes and captured attribute values.
        /// </summary>
        /// <param name="keyOf">Names a definition (attribute, tag or effect asset). Return null or empty for
        /// an object that cannot be saved; it is left out and listed in <paramref name="report"/>.</param>
        /// <param name="sourceKeyOf">Optional: names an effect's source owner when it is not this core. Without
        /// it (or when it returns null) the effect restores with this core as its source.</param>
        /// <param name="report">What was left out or changed.</param>
        public AbilitySystemSnapshot CaptureSnapshot(
            Func<Object, string> keyOf,
            Func<AbilitySystemCore, string> sourceKeyOf,
            out AbilitySnapshotReport report)
        {
            if (keyOf == null)
                throw new ArgumentNullException(nameof(keyOf));
            if (snapshotRestoring)
                throw new InvalidOperationException("Cannot capture a snapshot while one is being restored.");

            report = new AbilitySnapshotReport();
            var snapshot = new AbilitySystemSnapshot();

            var attributeBuffer = new List<AttributeInstance>(Attributes.Count);
            Attributes.GetAttributes(attributeBuffer);
            for (var i = 0; i < attributeBuffer.Count; i++)
            {
                var instance = attributeBuffer[i];
                var key = KeyOf(keyOf, instance.Definition, SnapshotEntryKind.Attribute, report);
                if (key == null)
                    continue;

                snapshot.attributes.Add(new AttributeBaseSnapshot { attributeKey = key, baseValue = instance.BaseValue });
                report.AttributeCount++;
            }

            foreach (var pair in CollectLooseTagCounts())
            {
                var key = KeyOf(keyOf, pair.Key, SnapshotEntryKind.Tag, report);
                if (key == null)
                    continue;

                snapshot.looseTags.Add(new TagCountSnapshot { tagKey = key, count = pair.Value });
                report.TagCount++;
            }

            var capturedBuffer = new List<CapturedAttributeValue>();
            for (var i = 0; i < activeEffects.Count; i++)
            {
                var active = activeEffects[i];
                var spec = active.Spec;
                var definitionKey = KeyOf(keyOf, spec.Definition, SnapshotEntryKind.Effect, report);
                if (definitionKey == null)
                    continue;

                var isInfinite = active.IsInfinite;
                var entry = new ActiveEffectSnapshot
                {
                    definitionKey = definitionKey,
                    sourceKey = SourceKeyOf(sourceKeyOf, spec.Source, definitionKey, report),
                    level = spec.Level,
                    isInfinite = isInfinite,
                    remainingDuration = isInfinite ? 0d : active.RemainingTime,
                    totalDuration = isInfinite ? 0d : active.TotalTime,
                    stackCount = active.StackCount,
                    timeUntilPeriodTick = active.timeUntilPeriodTick,
                    isInhibited = active.IsInhibited,
                };

                if (active.snapshotMagnitudes != null)
                    entry.modifierMagnitudes.AddRange(active.snapshotMagnitudes);

                spec.GetCapturedAttributes(capturedBuffer);
                for (var c = 0; c < capturedBuffer.Count; c++)
                {
                    var captured = capturedBuffer[c];
                    var attributeKey = KeyOf(keyOf, captured.Attribute, SnapshotEntryKind.CapturedAttribute, report);
                    if (attributeKey == null)
                        continue;

                    entry.capturedAttributes.Add(new CapturedAttributeSnapshot
                    {
                        attributeKey = attributeKey,
                        from = captured.From,
                        value = captured.Value,
                    });
                }

                snapshot.effects.Add(entry);
                report.EffectCount++;
            }

            return snapshot;
        }

        /// <summary>
        /// Replaces this core's effect and loose-tag state with <paramref name="snapshot"/>:
        /// <list type="number">
        /// <item>All active effects are removed (no <see cref="EffectRemoved"/> events) and all loose tags released.
        /// Tags owned by active abilities, granted abilities and attributes absent from the snapshot are kept.</item>
        /// <item>Base values are set for snapshot attributes this core already has (others are skipped; attributes
        /// are never added).</item>
        /// <item>Loose tags are granted with their counts.</item>
        /// <item>Effects are re-created with their saved level, timers, stacks, fixed magnitudes and captured
        /// values, then their modifiers and granted tags are re-applied. Instant executions,
        /// <c>executeOnApplication</c>, application tag requirements, <c>RemoveEffectsWithTags</c> and
        /// <see cref="MagnitudeCalculation.OnApplication"/> captures are not run again.</item>
        /// <item>Inhibition is reconciled against the final tag set.</item>
        /// </list>
        /// Unknown or empty keys, keys resolving to the wrong type, and attributes this core lacks are
        /// skipped and listed in the returned report; they never throw.
        /// </summary>
        /// <param name="resolve">Maps a key from capture time back to its definition; return null for an unknown key.</param>
        /// <param name="resolveSource">Optional: maps a saved source key back to an owner. Effects with no
        /// source key, or one this returns null for, get this core as their source.</param>
        public AbilitySnapshotReport RestoreSnapshot(
            AbilitySystemSnapshot snapshot,
            Func<string, Object> resolve,
            Func<string, AbilitySystemCore> resolveSource = null)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (resolve == null)
                throw new ArgumentNullException(nameof(resolve));
            if (snapshotRestoring)
                throw new InvalidOperationException("RestoreSnapshot is not re-entrant.");

            var report = new AbilitySnapshotReport();
            if (snapshot.version > AbilitySystemSnapshot.CurrentVersion)
                report.Adjust(SnapshotEntryKind.Snapshot, snapshot.version.ToString(),
                    $"written by a newer format (this build reads {AbilitySystemSnapshot.CurrentVersion}); restored best-effort");

            // Inhibition is reconciled once at the end, against the final tag set, instead of after
            // every intermediate tag change.
            var inhibitionWasRunning = inhibitionCheckRunning;
            inhibitionCheckRunning = true;
            snapshotRestoring = true;
            try
            {
                ClearEffectsSilently();
                ClearLooseTags();
                RestoreAttributes(snapshot.attributes, resolve, report);
                RestoreLooseTags(snapshot.looseTags, resolve, report);
                RestoreEffects(snapshot.effects, snapshot.version, resolve, resolveSource, report);
            }
            finally
            {
                snapshotRestoring = false;
                inhibitionCheckRunning = inhibitionWasRunning;
            }

            if (inhibitionWasRunning)
                inhibitionCheckPending = true; // the outer check loop picks it up
            else
                OnTagsChanged();

            SnapshotRestored?.Invoke();
            return report;
        }

        private void ClearEffectsSilently()
        {
            // Pop one at a time: releasing tags can run user callbacks that apply effects.
            while (activeEffects.Count > 0)
            {
                var last = activeEffects.Count - 1;
                var active = activeEffects[last];
                activeEffects.RemoveAt(last);
                active.isRemoved = true;
                if (!active.IsInhibited)
                    RemoveOngoing(active);
            }
        }

        private void ClearLooseTags()
        {
            foreach (var pair in CollectLooseTagCounts())
                Tags.RemoveTag(pair.Key, pair.Value);
        }

        private void RestoreAttributes(List<AttributeBaseSnapshot> entries, Func<string, Object> resolve, AbilitySnapshotReport report)
        {
            if (entries == null)
                return;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null)
                    continue;

                var attribute = Resolve<AttributeDefinition>(resolve, entry.attributeKey, SnapshotEntryKind.Attribute, report);
                if (attribute == null)
                    continue;

                if (!Attributes.TryGetAttribute(attribute, out var instance))
                {
                    report.Skip(SnapshotEntryKind.Attribute, entry.attributeKey, "attribute is not on this owner");
                    continue;
                }

                if (float.IsNaN(entry.baseValue))
                {
                    report.Skip(SnapshotEntryKind.Attribute, entry.attributeKey, "base value is NaN");
                    continue;
                }

                instance.BaseValue = entry.baseValue;
                report.AttributeCount++;
            }
        }

        private void RestoreLooseTags(List<TagCountSnapshot> entries, Func<string, Object> resolve, AbilitySnapshotReport report)
        {
            if (entries == null)
                return;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null)
                    continue;

                var tag = Resolve<GameplayTag>(resolve, entry.tagKey, SnapshotEntryKind.Tag, report);
                if (tag == null)
                    continue;

                if (entry.count <= 0)
                {
                    report.Skip(SnapshotEntryKind.Tag, entry.tagKey, $"count {entry.count} is not positive");
                    continue;
                }

                Tags.AddTag(tag, entry.count);
                report.TagCount++;
            }
        }

        private void RestoreEffects(
            List<ActiveEffectSnapshot> entries,
            int version,
            Func<string, Object> resolve,
            Func<string, AbilitySystemCore> resolveSource,
            AbilitySnapshotReport report)
        {
            if (entries == null)
                return;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null)
                    continue;

                var definition = Resolve<GameplayEffectDefinition>(resolve, entry.definitionKey, SnapshotEntryKind.Effect, report);
                if (definition == null)
                    continue;

                var key = entry.definitionKey;
                if (definition.DurationPolicy == EffectDurationPolicy.Instant)
                {
                    report.Skip(SnapshotEntryKind.Effect, key, "definition is now Instant; it has no active state to restore");
                    continue;
                }

                var spec = new GameplayEffectSpec(definition, ResolveSource(entry.sourceKey, resolveSource, key, report), entry.level)
                {
                    Target = this,
                };

                if (entry.capturedAttributes != null)
                {
                    for (var c = 0; c < entry.capturedAttributes.Count; c++)
                    {
                        var captured = entry.capturedAttributes[c];
                        if (captured == null)
                            continue;

                        var attribute = Resolve<AttributeDefinition>(resolve, captured.attributeKey, SnapshotEntryKind.CapturedAttribute, report);
                        if (attribute != null)
                            spec.SetCapturedAttribute(attribute, captured.from, captured.value);
                    }
                }

                var active = new ActiveGameplayEffect(spec);
                RestoreTimers(active, entry, version, report);

                var stacks = Math.Clamp(entry.stackCount, 1, Math.Max(1, definition.MaxStacks));
                if (stacks != entry.stackCount)
                    report.Adjust(SnapshotEntryKind.Effect, key, $"stack count {entry.stackCount} clamped to {stacks}");
                active.StackCount = stacks;

                if (!definition.IsPeriodic)
                    active.snapshotMagnitudes = RestoreMagnitudes(spec, entry.modifierMagnitudes, key, report);

                // An effect without ongoing requirements can't be inhibited (the definition changed since capture).
                active.IsInhibited = entry.isInhibited && !definition.OngoingRequiredTags.IsEmpty;

                activeEffects.Add(active);
                if (!active.IsInhibited)
                    ApplyOngoing(active);

                report.EffectCount++;
            }
        }

        private static void RestoreTimers(ActiveGameplayEffect active, ActiveEffectSnapshot entry, int version, AbilitySnapshotReport report)
        {
            var definition = active.Spec.Definition;
            var key = entry.definitionKey;
            var remaining = ReadTimer(entry.remainingDuration, version);
            var total = ReadTimer(entry.totalDuration, version);

            if (definition.DurationPolicy == EffectDurationPolicy.Duration)
            {
                if (entry.isInfinite)
                {
                    report.Adjust(SnapshotEntryKind.Effect, key, "saved as Infinite but the definition has a duration; duration restarted");
                }
                else if (IsFinite(remaining) && IsFinite(total))
                {
                    active.TotalTime = Math.Max(0d, total);
                    active.RemainingTime = Math.Max(0d, remaining);
                }
                else
                {
                    report.Adjust(SnapshotEntryKind.Effect, key, "saved duration is not a finite number; duration restarted");
                }
            }
            else if (!entry.isInfinite)
            {
                report.Adjust(SnapshotEntryKind.Effect, key, "saved with a duration but the definition is Infinite");
            }

            if (definition.IsPeriodic)
            {
                var periodTimer = ReadTimer(entry.timeUntilPeriodTick, version);
                if (IsFinite(periodTimer))
                    active.timeUntilPeriodTick = periodTimer;
                else
                    report.Adjust(SnapshotEntryKind.Effect, key, "saved period timer is not a finite number; period restarted");
            }
        }

        private static float[] RestoreMagnitudes(GameplayEffectSpec spec, List<float> saved, string key, AbilitySnapshotReport report)
        {
            var count = spec.Definition.Modifiers.Count;
            var magnitudes = new float[count];
            if (saved != null && saved.Count == count)
            {
                for (var i = 0; i < count; i++)
                    magnitudes[i] = saved[i];
                return magnitudes;
            }

            // The definition's modifier rows changed since capture: evaluate fresh from the restored spec.
            for (var i = 0; i < count; i++)
                magnitudes[i] = spec.EvaluateModifierMagnitude(i);

            report.Adjust(SnapshotEntryKind.Effect, key,
                $"saved {saved?.Count ?? 0} modifier magnitudes but the definition has {count}; magnitudes re-evaluated");
            return magnitudes;
        }

        private AbilitySystemCore ResolveSource(string sourceKey, Func<string, AbilitySystemCore> resolveSource, string effectKey, AbilitySnapshotReport report)
        {
            if (string.IsNullOrEmpty(sourceKey))
                return this;

            var source = resolveSource?.Invoke(sourceKey);
            if (source != null)
                return source;

            report.Adjust(SnapshotEntryKind.Source, sourceKey, $"source of '{effectKey}' not resolved; this owner is the source");
            return this;
        }

        /// <summary>Explicit tag counts minus the grants of non-inhibited effects and active abilities.</summary>
        private Dictionary<GameplayTag, int> CollectLooseTagCounts()
        {
            var explicitTags = new List<GameplayTag>();
            Tags.GetExplicitTags(explicitTags);

            var counts = new Dictionary<GameplayTag, int>(explicitTags.Count);
            for (var i = 0; i < explicitTags.Count; i++)
                counts[explicitTags[i]] = Tags.GetExplicitCount(explicitTags[i]);

            for (var i = 0; i < activeEffects.Count; i++)
            {
                if (!activeEffects[i].IsInhibited)
                    SubtractGrants(counts, activeEffects[i].Spec.Definition.GrantedTags);
            }

            for (var i = 0; i < grantedAbilities.Count; i++)
            {
                if (grantedAbilities[i].IsActive)
                    SubtractGrants(counts, grantedAbilities[i].Definition.ActivationOwnedTags);
            }

            var loose = new Dictionary<GameplayTag, int>(counts.Count);
            foreach (var pair in counts)
            {
                if (pair.Value > 0)
                    loose.Add(pair.Key, pair.Value);
            }

            return loose;
        }

        private static void SubtractGrants(Dictionary<GameplayTag, int> counts, GameplayTagContainer granted)
        {
            var tags = granted.Tags;
            for (var i = 0; i < tags.Count; i++)
            {
                var tag = tags[i];
                if (tag != null && counts.TryGetValue(tag, out var count))
                    counts[tag] = count - 1;
            }
        }

        private static string KeyOf(Func<Object, string> keyOf, Object asset, SnapshotEntryKind kind, AbilitySnapshotReport report)
        {
            var key = asset != null ? keyOf(asset) : null;
            if (!string.IsNullOrEmpty(key))
                return key;

            report.Skip(kind, asset != null ? asset.name : "<null>", "no key for this object; left out of the snapshot");
            return null;
        }

        private string SourceKeyOf(Func<AbilitySystemCore, string> sourceKeyOf, AbilitySystemCore source, string effectKey, AbilitySnapshotReport report)
        {
            if (source == null || source == this)
                return string.Empty;

            var key = sourceKeyOf?.Invoke(source);
            if (!string.IsNullOrEmpty(key))
                return key;

            report.Adjust(SnapshotEntryKind.Source, effectKey, "source owner has no key; the effect will restore with its target as source");
            return string.Empty;
        }

        private static T Resolve<T>(Func<string, Object> resolve, string key, SnapshotEntryKind kind, AbilitySnapshotReport report)
            where T : Object
        {
            if (string.IsNullOrEmpty(key))
            {
                report.Skip(kind, key ?? string.Empty, "empty key");
                return null;
            }

            var resolved = resolve(key);
            if (resolved == null)
            {
                report.Skip(kind, key, "unknown key");
                return null;
            }

            if (resolved is T typed)
                return typed;

            report.Skip(kind, key, $"key resolves to a {resolved.GetType().Name}, expected a {typeof(T).Name}");
            return null;
        }

        /// <summary>
        /// A saved timer as this build reads it. Version 1 stored floats: its numbers are rounded back to the
        /// float they were written from, so text a serializer wrote with float digits restores the same value.
        /// </summary>
        private static double ReadTimer(double saved, int version) =>
            version < 2 ? (float)saved : saved;

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
