using System.Collections.Generic;
using NUnit.Framework;
using toolbox.EventBus;

namespace toolbox.Tests
{
    public struct TestEvent : IEvent
    {
        public int value;
    }

    // Only touched by Bus_FirstUsedAfterStartup_IsRegisteredAndCleared, so its bus is created mid-session.
    public struct LateTestEvent : IEvent { }

    public class EventBusTests
    {
        private readonly List<EventBinding<TestEvent>> bindings = new List<EventBinding<TestEvent>>();

        [SetUp]
        public void SetUp() => EventBusUtil.ResetAll();

        [TearDown]
        public void TearDown()
        {
            foreach (var binding in bindings) EventBus<TestEvent>.Deregister(binding);
            bindings.Clear();
            EventBusUtil.ResetAll();
        }

        private EventBinding<TestEvent> Bind(System.Action<TestEvent> onEvent)
        {
            var binding = new EventBinding<TestEvent>(onEvent);
            bindings.Add(binding);
            EventBus<TestEvent>.Register(binding);
            return binding;
        }

        private EventBinding<TestEvent> Bind(System.Action onEvent)
        {
            var binding = new EventBinding<TestEvent>(onEvent);
            bindings.Add(binding);
            EventBus<TestEvent>.Register(binding);
            return binding;
        }

        [Test]
        public void Raise_RegisteredBinding_DeliversEvent()
        {
            int received = 0;
            Bind(e => received = e.value);

            EventBus<TestEvent>.Raise(new TestEvent { value = 42 });

            Assert.That(received, Is.EqualTo(42));
        }

        [Test]
        public void Raise_NoArgsBinding_IsInvoked()
        {
            int calls = 0;
            Bind(() => calls++);

            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void Raise_NoBindings_DoesNothing()
        {
            Assert.DoesNotThrow(() => EventBus<TestEvent>.Raise(new TestEvent()));
        }

        [Test]
        public void Raise_AfterDeregister_DoesNotDeliver()
        {
            int calls = 0;
            var binding = Bind(_ => calls++);
            EventBus<TestEvent>.Deregister(binding);

            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(0));
        }

        [Test]
        public void Raise_HandlerDeregistersItself_IsSafeAndOthersStillReceive()
        {
            int selfCalls = 0;
            int otherCalls = 0;
            EventBinding<TestEvent> self = null;
            self = Bind(_ =>
            {
                selfCalls++;
                EventBus<TestEvent>.Deregister(self);
            });
            Bind(_ => otherCalls++);

            Assert.DoesNotThrow(() => EventBus<TestEvent>.Raise(new TestEvent()));
            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(selfCalls, Is.EqualTo(1));
            Assert.That(otherCalls, Is.EqualTo(2));
        }

        [Test]
        public void Raise_HandlerDeregistersAnother_OtherIsNotInvokedAfterwards()
        {
            int firstCalls = 0;
            int secondCalls = 0;
            EventBinding<TestEvent> first = null;
            EventBinding<TestEvent> second = null;
            // Whichever runs first removes the other, so exactly one handler runs.
            first = Bind(_ => { firstCalls++; EventBus<TestEvent>.Deregister(second); });
            second = Bind(_ => { secondCalls++; EventBus<TestEvent>.Deregister(first); });

            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(firstCalls + secondCalls, Is.EqualTo(1));
        }

        [Test]
        public void Raise_HandlerRaisesSameEvent_ReentrantRaiseDelivers()
        {
            var values = new List<int>();
            Bind(e =>
            {
                values.Add(e.value);
                if (e.value == 0) EventBus<TestEvent>.Raise(new TestEvent { value = 1 });
            });

            EventBus<TestEvent>.Raise(new TestEvent { value = 0 });

            Assert.That(values, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void Raise_HandlerCallsResetAll_RemainingHandlersAreSkipped()
        {
            int calls = 0;
            Bind(_ => { calls++; EventBusUtil.ResetAll(); });
            Bind(_ => { calls++; EventBusUtil.ResetAll(); });

            EventBus<TestEvent>.Raise(new TestEvent());
            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void ResetAll_RegisteredBinding_IsNoLongerInvoked()
        {
            int calls = 0;
            Bind(_ => calls++);

            EventBusUtil.ResetAll();
            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(0));
        }

        [Test]
        public void ClearAllBuses_RegisteredBinding_IsNoLongerInvoked()
        {
            int calls = 0;
            Bind(_ => calls++);

            EventBusUtil.ClearAllBuses();
            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(0));
        }

        [Test]
        public void ResetAll_ThenRegisterAgain_Delivers()
        {
            int calls = 0;
            Bind(_ => calls++);
            EventBusUtil.ResetAll();
            Bind(_ => calls++);

            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void EventBusTypes_EventTypeFromTestAssembly_IsRegistered()
        {
            EventBus<TestEvent>.Raise(new TestEvent());

            Assert.That(EventBusUtil.EventTypes, Has.Member(typeof(TestEvent)));
            Assert.That(EventBusUtil.EventBusTypes, Has.Member(typeof(EventBus<TestEvent>)));
        }

        [Test]
        public void Bus_FirstUsedAfterStartup_IsRegisteredAndCleared()
        {
            int calls = 0;
            var binding = new EventBinding<LateTestEvent>(() => calls++);
            EventBus<LateTestEvent>.Register(binding);

            Assert.That(EventBusUtil.EventTypes, Has.Member(typeof(LateTestEvent)));

            EventBusUtil.ResetAll();
            EventBus<LateTestEvent>.Raise(new LateTestEvent());

            Assert.That(calls, Is.EqualTo(0));
        }

        [Test]
        public void RegisterBus_SameBusUsedRepeatedly_IsRegisteredOnce()
        {
            EventBus<TestEvent>.Raise(new TestEvent());
            EventBus<TestEvent>.Raise(new TestEvent());

            int count = 0;
            foreach (var type in EventBusUtil.EventTypes)
            {
                if (type == typeof(TestEvent)) count++;
            }

            Assert.That(count, Is.EqualTo(1));
        }
    }
}
