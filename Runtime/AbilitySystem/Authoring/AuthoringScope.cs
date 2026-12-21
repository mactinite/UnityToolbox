using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace toolbox.AbilitySystem.Authoring
{
    /// <summary>
    /// Owns the definition assets created through it and destroys them all on <see cref="Dispose"/>
    /// (in reverse creation order). Typical test use: create in SetUp, dispose in TearDown.
    /// Not thread-safe; Unity objects must be created on the main thread anyway.
    /// </summary>
    public sealed class AuthoringScope : IDisposable
    {
        private readonly List<Object> created = new();

        /// <summary>Number of live objects this scope will destroy.</summary>
        public int Count => created.Count;

        /// <summary>Adds an object created elsewhere to this scope and returns it.</summary>
        public T Track<T>(T asset) where T : Object
        {
            if (asset != null)
                created.Add(asset);
            return asset;
        }

        /// <inheritdoc cref="AbilityAuthoring.Attribute"/>
        public AttributeDefinition Attribute(string name, float? min = null, float? max = null) =>
            Track(AbilityAuthoring.Attribute(name, min, max));

        /// <inheritdoc cref="AbilityAuthoring.Tag"/>
        public GameplayTag Tag(string name, GameplayTag parent = null) =>
            Track(AbilityAuthoring.Tag(name, parent));

        /// <inheritdoc cref="AbilityAuthoring.AttributeMagnitude(AttributeDefinition, CaptureSource, CaptureTiming, float, string)"/>
        public AttributeBackedMagnitude AttributeMagnitude(
            AttributeDefinition attribute,
            CaptureSource captureFrom = CaptureSource.Source,
            CaptureTiming captureWhen = CaptureTiming.OnApplication,
            float coefficient = 1f,
            string name = null) =>
            Track(AbilityAuthoring.AttributeMagnitude(attribute, captureFrom, captureWhen, coefficient, name));

        /// <summary>Builds the effect and tracks it.</summary>
        public GameplayEffectDefinition Effect(EffectBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            return Track(builder.Build());
        }

        /// <summary>Destroys every tracked object that still exists. Safe to call more than once.</summary>
        public void Dispose()
        {
            for (var i = created.Count - 1; i >= 0; i--)
            {
                var asset = created[i];
                if (asset == null)
                    continue;

                if (Application.isPlaying)
                    Object.Destroy(asset);
                else
                    Object.DestroyImmediate(asset);
            }

            created.Clear();
        }
    }
}
