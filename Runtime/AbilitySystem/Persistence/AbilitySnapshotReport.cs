using System.Collections.Generic;

namespace toolbox.AbilitySystem
{
    /// <summary>What part of a snapshot an issue is about.</summary>
    public enum SnapshotEntryKind
    {
        Snapshot,
        Attribute,
        Tag,
        Effect,
        CapturedAttribute,
        Source,
    }

    /// <summary>One entry that was skipped or adjusted while capturing or restoring a snapshot.</summary>
    public readonly struct SnapshotIssue
    {
        public readonly SnapshotEntryKind Kind;

        /// <summary>The key involved (on capture, the object's name when it had no key).</summary>
        public readonly string Key;

        public readonly string Message;

        public SnapshotIssue(SnapshotEntryKind kind, string key, string message)
        {
            Kind = kind;
            Key = key;
            Message = message;
        }

        public override string ToString() => $"{Kind} '{Key}': {Message}";
    }

    /// <summary>
    /// The outcome of <c>AbilitySystemCore.CaptureSnapshot</c>
    /// or <see cref="AbilitySystemCore.RestoreSnapshot"/>. Unknown keys never throw; they land in
    /// <see cref="Skipped"/>. Entries that were kept but changed (for example magnitudes re-evaluated
    /// because a definition's modifier list changed) land in <see cref="Adjusted"/>.
    /// </summary>
    public sealed class AbilitySnapshotReport
    {
        private readonly List<SnapshotIssue> skipped = new();
        private readonly List<SnapshotIssue> adjusted = new();

        /// <summary>Entries left out entirely.</summary>
        public IReadOnlyList<SnapshotIssue> Skipped => skipped;

        /// <summary>Entries kept with a change.</summary>
        public IReadOnlyList<SnapshotIssue> Adjusted => adjusted;

        public bool HasIssues => skipped.Count > 0 || adjusted.Count > 0;

        /// <summary>Attribute base values written (capture) or set (restore).</summary>
        public int AttributeCount { get; internal set; }
        /// <summary>Loose tag entries written or granted.</summary>
        public int TagCount { get; internal set; }
        /// <summary>Active effects written or re-created.</summary>
        public int EffectCount { get; internal set; }

        internal void Skip(SnapshotEntryKind kind, string key, string message) =>
            skipped.Add(new SnapshotIssue(kind, key, message));

        internal void Adjust(SnapshotEntryKind kind, string key, string message) =>
            adjusted.Add(new SnapshotIssue(kind, key, message));

        public override string ToString() =>
            $"{AttributeCount} attributes, {TagCount} tags, {EffectCount} effects; " +
            $"{skipped.Count} skipped, {adjusted.Count} adjusted";
    }
}
