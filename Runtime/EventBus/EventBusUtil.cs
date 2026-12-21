using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace toolbox.EventBus
{
    /// <summary>
    /// Keeps track of every <see cref="EventBus{T}"/> in use and clears them all on request.
    /// Each closed bus registers itself here the first time it is used, so event types declared in
    /// any assembly (Assembly-CSharp, asmdefs, packages, test assemblies) are covered, including
    /// buses first used after startup. A bus that has never been touched has no bindings to clear.
    /// </summary>
    public static class EventBusUtil {
        static readonly object registryLock = new object();
        static readonly List<Type> eventTypes = new List<Type>();
        static readonly List<Type> eventBusTypes = new List<Type>();
        static readonly List<Action> clearActions = new List<Action>();

        /// <summary>Event types whose bus has been used since the domain was loaded.</summary>
        public static IReadOnlyList<Type> EventTypes {
            get { lock (registryLock) return eventTypes.ToArray(); }
        }

        /// <summary>Closed <c>EventBus&lt;T&gt;</c> types that have been used since the domain was loaded.</summary>
        public static IReadOnlyList<Type> EventBusTypes {
            get { lock (registryLock) return eventBusTypes.ToArray(); }
        }

#if UNITY_EDITOR
        public static PlayModeStateChange PlayModeState { get; set; }

        /// <summary>
        /// Subscribes to play mode changes so that all buses are cleared when exiting Play mode.
        /// This matters when domain reload is disabled: static bindings would otherwise survive
        /// into the next play session.
        /// </summary>
        [InitializeOnLoadMethod]
        public static void InitializeEditor() {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state) {
            PlayModeState = state;
            if (state == PlayModeStateChange.ExitingPlayMode) {
                ClearAllBuses();
            }
        }
#endif

        /// <summary>
        /// Kept for source compatibility. Buses now register themselves on first use, so there is
        /// nothing to discover up front; calling this has no effect.
        /// </summary>
        public static void Initialize() { }

        /// <summary>
        /// Called by the static constructor of each closed <see cref="EventBus{T}"/>.
        /// </summary>
        internal static void RegisterBus(Type eventType, Action clear) {
            lock (registryLock) {
                eventTypes.Add(eventType);
                eventBusTypes.Add(typeof(EventBus<>).MakeGenericType(eventType));
                clearActions.Add(clear);
            }
        }

        /// <summary>
        /// Clears (removes all listeners from) all event buses in the application.
        /// </summary>
        public static void ClearAllBuses() {
            Action[] actions;
            lock (registryLock) actions = clearActions.ToArray();

            for (int i = 0; i < actions.Length; i++) {
                actions[i]();
            }
        }

        /// <summary>
        /// Removes every binding from every bus. Use it in test set-up/tear-down, or from a
        /// <c>[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]</c>
        /// method to start each play session with empty buses when domain reload is disabled.
        /// </summary>
        public static void ResetAll() => ClearAllBuses();
    }
}
