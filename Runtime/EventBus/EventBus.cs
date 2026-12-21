using System.Collections.Generic;

namespace toolbox.EventBus
{
    public static class EventBus<T> where T : IEvent {
        static readonly HashSet<IEventBinding<T>> bindings = new HashSet<IEventBinding<T>>();

        /// <summary>
        /// Runs once, the first time this closed bus is touched. Registering here means every bus
        /// that has ever been used, from any assembly, is known to <see cref="EventBusUtil"/> and is
        /// cleared by <see cref="EventBusUtil.ClearAllBuses"/>, without scanning assemblies.
        /// </summary>
        static EventBus() => EventBusUtil.RegisterBus(typeof(T), Clear);

        public static void Register(EventBinding<T> binding) => bindings.Add(binding);
        public static void Deregister(EventBinding<T> binding) => bindings.Remove(binding);

        public static void Raise(T @event) {
            if (bindings.Count == 0) return;

            // Iterate a snapshot so handlers can register or deregister during the raise.
            var snapshot = new HashSet<IEventBinding<T>>(bindings);

            foreach (var binding in snapshot) {
                if (bindings.Contains(binding)) {
                    binding.OnEvent.Invoke(@event);
                    binding.OnEventNoArgs.Invoke();
                }
            }
        }

        static void Clear() => bindings.Clear();
    }
}
