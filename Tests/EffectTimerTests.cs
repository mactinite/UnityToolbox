using System;
using System.Collections.Generic;
using NUnit.Framework;
using toolbox.AbilitySystem;
using toolbox.AbilitySystem.Authoring;
using UnityEngine;
using Object = UnityEngine.Object;

namespace toolbox.Tests
{
    /// <summary>
    /// Effect timers over long runs of fixed steps: durations end, and periods fire, on the exact tick.
    /// The step used throughout is one minute in hours (1/60, which no binary float represents exactly).
    /// </summary>
    public class EffectTimerTests
    {
        private const double Minute = 1.0 / 60.0;

        private AuthoringScope scope;
        private AttributeDefinition health;
        private AbilitySystemCore core;

        [SetUp]
        public void SetUp()
        {
            scope = new AuthoringScope();
            health = scope.Attribute("Attr_Health");
            core = new AbilitySystemCore();
            core.Attributes.AddAttribute(health, 100f);
        }

        [TearDown]
        public void TearDown() => scope.Dispose();

        // --- Duration effects ---------------------------------------------------------------------

        [TestCase(1f)]
        [TestCase(72f)]
        [TestCase(300f)]
        [TestCase(720f)]
        [TestCase(2000f)]
        public void Tick_DoubleMinuteSteps_DurationEffectEndsOnExactTick(float hours)
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", hours)));

            var ticks = TickUntilNoEffects(() => core.Tick(Minute), (long)hours * 60 + 10);

            Assert.That(ticks, Is.EqualTo((long)hours * 60));
        }

        [TestCase(1f)]
        [TestCase(72f)]
        [TestCase(300f)]
        [TestCase(720f)]
        [TestCase(2000f)]
        public void Tick_FloatMinuteSteps_DurationEffectEndsOnExactTick(float hours)
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", hours)));

            var ticks = TickUntilNoEffects(() => core.Tick(1f / 60f), (long)hours * 60 + 10);

            Assert.That(ticks, Is.EqualTo((long)hours * 60));
        }

        [TestCase(1f)]
        [TestCase(72f)]
        [TestCase(2000f)]
        public void Tick_HourSteps_DurationEffectEndsOnExactTick(float hours)
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", hours)));

            var ticks = TickUntilNoEffects(() => core.Tick(1.0), (long)hours + 2);

            Assert.That(ticks, Is.EqualTo((long)hours));
        }

        [Test]
        public void Tick_MinuteStepsThenHourSteps_DurationEffectEndsOnExactHour()
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", 300f)));
            for (var i = 0; i < 90 * 60; i++)
                core.Tick(Minute);  // 90 h on screen

            var hourTicks = TickUntilNoEffects(() => core.Tick(1.0), 300);

            Assert.That(hourTicks, Is.EqualTo(210));
        }

        [Test]
        public void Tick_NonRepresentableAuthoredDuration_EndsOnItsMinute()
        {
            // 100 h 1 min: the authored float rounds up by 3.6e-6 h, more than TimeEpsilon; the relative allowance covers it.
            var hours = (float)(100.0 + 1.0 / 60.0);
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", hours)));

            var ticks = TickUntilNoEffects(() => core.Tick(Minute), 7000);

            Assert.That(ticks, Is.EqualTo(6001));
        }

        [Test]
        public void Tick_EffectEnds_RemainingTimeIsZero()
        {
            core.TryApplyEffect(core.MakeEffectSpec(scope.Effect(EffectBuilder.Duration("GE_Timed", 1f))), out var active);
            ActiveGameplayEffect removed = null;
            core.EffectRemoved += e => removed = e;

            for (var i = 0; i < 60; i++)
                core.Tick(Minute);

            Assert.That(removed, Is.SameAs(active));
            Assert.That(active.RemainingTime, Is.EqualTo(0d));
            Assert.That(active.TotalTime, Is.EqualTo(1d));
        }

        [Test]
        public void Tick_ZeroDuration_EndsOnFirstTickEvenWithZeroDelta()
        {
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Zero", 0f)));

            core.Tick(0d);

            Assert.That(core.ActiveEffects, Is.Empty);
        }

        [Test]
        public void Tick_InfiniteEffect_NeverEndsAndKeepsInfiniteTimes()
        {
            core.TryApplyEffect(core.MakeEffectSpec(scope.Effect(EffectBuilder.Infinite("GE_Trait"))), out var active);

            core.Tick(1e9);

            Assert.That(core.ActiveEffects, Has.Count.EqualTo(1));
            Assert.That(active.IsInfinite, Is.True);
            Assert.That(double.IsPositiveInfinity(active.RemainingTime), Is.True);
#pragma warning disable CS0618 // the float view must still report infinity
            Assert.That(float.IsPositiveInfinity(active.RemainingDuration), Is.True);
            Assert.That(float.IsPositiveInfinity(active.TotalDuration), Is.True);
#pragma warning restore CS0618
        }

        [Test]
        public void ObsoleteFloatViews_DurationEffect_MatchDoubleValuesRounded()
        {
            core.TryApplyEffect(core.MakeEffectSpec(scope.Effect(EffectBuilder.Duration("GE_Timed", 2f))), out var active);
            core.Tick(Minute);

#pragma warning disable CS0618
            Assert.That(active.RemainingDuration, Is.EqualTo((float)active.RemainingTime));
            Assert.That(active.TotalDuration, Is.EqualTo(2f));
#pragma warning restore CS0618
        }

        // --- Periodic effects ---------------------------------------------------------------------

        [Test]
        public void Tick_InfiniteHourlyPeriodicFor60Days_FiresEvery60TicksWithoutDrift()
        {
            var executions = RunPeriodic(1f, 60 * 24 * 60, () => core.Tick(Minute));

            Assert.That(executions, Has.Count.EqualTo(60 * 24));
            for (var i = 0; i < executions.Count; i++)
            {
                if (executions[i] != (i + 1) * 60L)
                    Assert.Fail($"execution {i} on tick {executions[i]}, expected {(i + 1) * 60L}");
            }

            Assert.That(core.ActiveEffects[0].TimeUntilPeriodTick, Is.EqualTo(1d).Within(1e-9));
        }

        [Test]
        public void Tick_FloatMinuteSteps_InfiniteHourlyPeriodicFor60Days_FiresEvery60Ticks()
        {
            var executions = RunPeriodic(1f, 60 * 24 * 60, () => core.Tick(1f / 60f));

            Assert.That(executions, Has.Count.EqualTo(60 * 24));
            Assert.That(executions[executions.Count - 1], Is.EqualTo(60L * 24 * 60));
            for (var i = 0; i < executions.Count; i++)
            {
                if (executions[i] != (i + 1) * 60L)
                    Assert.Fail($"execution {i} on tick {executions[i]}, expected {(i + 1) * 60L}");
            }
        }

        [TestCase(0.25f, 15)]
        [TestCase(1f / 3f, 20)]
        [TestCase(0.5f, 30)]
        [TestCase(24f, 1440)]
        public void Tick_PeriodicFor30Days_FiresOnEveryDueTick(float periodHours, int periodTicks)
        {
            const int ticks = 30 * 24 * 60;
            var executions = RunPeriodic(periodHours, ticks, () => core.Tick(Minute));

            Assert.That(executions, Has.Count.EqualTo(ticks / periodTicks));
            for (var i = 0; i < executions.Count; i++)
            {
                if (executions[i] != (i + 1) * (long)periodTicks)
                    Assert.Fail($"execution {i} on tick {executions[i]}, expected {(i + 1) * (long)periodTicks}");
            }
        }

        [Test]
        public void Tick_HourSteps_QuarterHourPeriod_FiresFourTimesPerTick()
        {
            var executions = RunPeriodic(0.25f, 48, () => core.Tick(1.0));

            Assert.That(executions, Has.Count.EqualTo(48 * 4));
            Assert.That(core.ActiveEffects[0].TimeUntilPeriodTick, Is.EqualTo(0.25d));
        }

        [Test]
        public void Tick_StepsNotDividingThePeriod_CarryTheRemainder()
        {
            // 0.3 + 0.3 + ... ten times is 2.9999999999999996 in double: the third execution is due on tick 10.
            var executions = RunPeriodic(1f, 10, () => core.Tick(0.3));

            CollectionAssert.AreEqual(new long[] { 4, 7, 10 }, executions);
            Assert.That(core.ActiveEffects[0].TimeUntilPeriodTick, Is.EqualTo(1d).Within(1e-9));
        }

        [Test]
        public void Tick_PeriodicDurationEffect_ExecutesOnItsLastTickThenEnds()
        {
            var executions = new List<long>();
            var tick = 0L;
            core.EffectExecuted += _ => executions.Add(tick);
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Bleed", 300f)
                .Periodic(1f)
                .Modifier(health, ModifierChannel.Add, -0.1f)));

            while (core.ActiveEffects.Count > 0 && tick < 300 * 60 + 10)
            {
                tick++;
                core.Tick(Minute);
            }

            Assert.That(tick, Is.EqualTo(300L * 60));
            Assert.That(executions, Has.Count.EqualTo(300));
            Assert.That(executions[executions.Count - 1], Is.EqualTo(300L * 60));
        }

        [Test]
        public void Tick_PeriodBelowTolerance_TerminatesWithoutSnapping()
        {
            // A period inside the tolerance would re-arm inside it forever if it were snapped.
            var executions = RunPeriodic(1e-7f, 1, () => core.Tick(1e-6));

            Assert.That(executions.Count, Is.InRange(9, 10));
        }

        // --- TimeEpsilon --------------------------------------------------------------------------

        [Test]
        public void TimeEpsilon_Default_IsDefaultConstant()
        {
            Assert.That(core.TimeEpsilon, Is.EqualTo(AbilitySystemCore.DefaultTimeEpsilon));
        }

        [TestCase(-1e-9)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void TimeEpsilon_InvalidValue_Throws(double value)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => core.TimeEpsilon = value);
            Assert.That(core.TimeEpsilon, Is.EqualTo(AbilitySystemCore.DefaultTimeEpsilon));
        }

        [Test]
        public void TimeEpsilon_Larger_EndsEffectWithinIt()
        {
            core.TimeEpsilon = 0.5;
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", 1f)));

            var ticks = TickUntilNoEffects(() => core.Tick(Minute), 100);

            Assert.That(ticks, Is.EqualTo(30), "ends once half an hour or less is left");
        }

        [Test]
        public void TimeEpsilon_Zero_StillEndsWhenTimeRunsOut()
        {
            core.TimeEpsilon = 0d;
            core.TryApplyEffect(scope.Effect(EffectBuilder.Duration("GE_Timed", 1f)));

            core.Tick(0.5);
            Assert.That(core.ActiveEffects, Has.Count.EqualTo(1));
            core.Tick(0.5);
            Assert.That(core.ActiveEffects, Is.Empty);
        }

        [Test]
        public void Tick_IntegerLiteral_UsesFloatOverloadAndAdvances()
        {
            core.TryApplyEffect(core.MakeEffectSpec(scope.Effect(EffectBuilder.Duration("GE_Timed", 2f))), out var active);

            core.Tick(1);

            Assert.That(active.RemainingTime, Is.EqualTo(1d));
        }

        // --- Snapshots ----------------------------------------------------------------------------

        [Test]
        public void RoundTrip_LongEffectsMidway_KeepExactTimersAndEndOnTime()
        {
            var timed = scope.Effect(EffectBuilder.Duration("GE_Timed", 720f));
            var hourly = scope.Effect(EffectBuilder.Infinite("GE_Hourly").Periodic(1f).Modifier(health, ModifierChannel.Add, -0.01f));
            core.TryApplyEffect(core.MakeEffectSpec(timed), out var timedActive);
            core.TryApplyEffect(core.MakeEffectSpec(hourly), out var hourlyActive);
            const int before = 400 * 60 + 17;
            for (var i = 0; i < before; i++)
                core.Tick(Minute);

            var registry = new Dictionary<string, Object> { [timed.name] = timed, [hourly.name] = hourly, [health.name] = health };
            var json = JsonUtility.ToJson(core.CaptureSnapshot(o => o.name));
            Assert.That(json, Does.Contain("\"version\":2"));
            Assert.That(json, Does.Not.Contain("Infinity"));

            var restored = new AbilitySystemCore();
            restored.Attributes.AddAttribute(health, 100f);
            var report = restored.RestoreSnapshot(JsonUtility.FromJson<AbilitySystemSnapshot>(json), k => registry.TryGetValue(k, out var o) ? o : null);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            var restoredTimed = Find(restored, timed);
            var restoredHourly = Find(restored, hourly);
            Assert.That(restoredTimed.RemainingTime, Is.EqualTo(timedActive.RemainingTime), "double survives JSON exactly");
            Assert.That(restoredHourly.TimeUntilPeriodTick, Is.EqualTo(hourlyActive.TimeUntilPeriodTick));

            var executions = new List<long>();
            var tick = (long)before;
            restored.EffectExecuted += _ => executions.Add(tick);
            while (restored.ActiveEffects.Count > 1 && tick < 720 * 60 + 10)
            {
                tick++;
                restored.Tick(Minute);
            }

            Assert.That(tick, Is.EqualTo(720L * 60), "duration ends on its minute after the restore");
            Assert.That(executions, Has.Count.EqualTo(320));
            for (var i = 0; i < executions.Count; i++)
                Assert.That(executions[i] % 60, Is.Zero, $"execution {i} on tick {executions[i]}");
        }

        [Test]
        public void Restore_Version1Snapshot_ReadsFloatTimersAndKeepsTicking()
        {
            var timed = scope.Effect(EffectBuilder.Duration("GE_Timed", 10f).Modifier(health, ModifierChannel.Add, -20f));
            var hourly = scope.Effect(EffectBuilder.Infinite("GE_Hourly").Periodic(1f).Modifier(health, ModifierChannel.Add, -1f));
            var registry = new Dictionary<string, Object> { [timed.name] = timed, [hourly.name] = hourly, [health.name] = health };
            // As Toolbox 1.6 wrote it: float timers in JsonUtility's float format.
            const string json = "{\"version\":1," +
                "\"attributes\":[{\"attributeKey\":\"Attr_Health\",\"baseValue\":90.0}]," +
                "\"looseTags\":[]," +
                "\"effects\":[" +
                "{\"definitionKey\":\"GE_Timed\",\"sourceKey\":\"\",\"level\":1.0,\"isInfinite\":false," +
                "\"remainingDuration\":5.3333330154418949,\"totalDuration\":10.0,\"stackCount\":1,\"timeUntilPeriodTick\":0.0," +
                "\"isInhibited\":false,\"modifierMagnitudes\":[-20.0],\"capturedAttributes\":[]}," +
                "{\"definitionKey\":\"GE_Hourly\",\"sourceKey\":\"\",\"level\":1.0,\"isInfinite\":true," +
                "\"remainingDuration\":0.0,\"totalDuration\":0.0,\"stackCount\":1,\"timeUntilPeriodTick\":0.1,\"isInhibited\":false," +
                "\"modifierMagnitudes\":[],\"capturedAttributes\":[]}]}";

            var report = core.RestoreSnapshot(JsonUtility.FromJson<AbilitySystemSnapshot>(json), k => registry.TryGetValue(k, out var o) ? o : null);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            var restoredTimed = Find(core, timed);
            var restoredHourly = Find(core, hourly);
            Assert.That(restoredTimed.RemainingTime, Is.EqualTo((double)5.333333f), "v1 numbers are read as the float they were");
            Assert.That(restoredTimed.TotalTime, Is.EqualTo(10d));
            Assert.That(restoredHourly.IsInfinite, Is.True);
            Assert.That(restoredHourly.TimeUntilPeriodTick, Is.EqualTo((double)0.1f));
            Assert.That(core.Attributes.GetValue(health), Is.EqualTo(70f));

            core.Tick(6 * Minute);
            Assert.That(core.Attributes.GetBaseValue(health), Is.EqualTo(89f), "period due 0.1 h after the restore");

            var ticks = TickUntilFound(() => core.Tick(Minute), timed, 400);
            Assert.That(ticks, Is.EqualTo(314), "5h20m left minus the 6 minutes already ticked");
        }

        [Test]
        public void Restore_Version2Snapshot_KeepsDoubleDigits()
        {
            var timed = scope.Effect(EffectBuilder.Duration("GE_Timed", 10f));
            var snapshot = new AbilitySystemSnapshot();
            snapshot.effects.Add(new ActiveEffectSnapshot { definitionKey = "GE_Timed", remainingDuration = 0.1, totalDuration = 10.0 });

            var report = core.RestoreSnapshot(JsonUtility.FromJson<AbilitySystemSnapshot>(JsonUtility.ToJson(snapshot)),
                k => k == timed.name ? timed : null);

            Assert.That(report.HasIssues, Is.False, report.ToString());
            Assert.That(Find(core, timed).RemainingTime, Is.EqualTo(0.1d));
        }

        // --- Helpers ------------------------------------------------------------------------------

        /// <summary>Ticks until no effect is active; returns the number of ticks (fails past <paramref name="limit"/>).</summary>
        private long TickUntilNoEffects(Action tick, long limit)
        {
            var ticks = 0L;
            while (core.ActiveEffects.Count > 0)
            {
                if (ticks >= limit)
                    Assert.Fail($"still active after {limit} ticks");
                tick();
                ticks++;
            }

            return ticks;
        }

        private long TickUntilFound(Action tick, GameplayEffectDefinition gone, long limit)
        {
            var ticks = 0L;
            while (FindOrNull(core, gone) != null)
            {
                if (ticks >= limit)
                    Assert.Fail($"still active after {limit} ticks");
                tick();
                ticks++;
            }

            return ticks;
        }

        /// <summary>Applies an Infinite periodic effect, runs <paramref name="ticks"/> ticks and returns the tick numbers of each execution.</summary>
        private List<long> RunPeriodic(float period, int ticks, Action tick)
        {
            var executions = new List<long>();
            var current = 0L;
            core.EffectExecuted += _ => executions.Add(current);
            core.TryApplyEffect(scope.Effect(EffectBuilder.Infinite("GE_Periodic")
                .Periodic(period)
                .Modifier(health, ModifierChannel.Add, -0.01f)));

            for (current = 1; current <= ticks; current++)
                tick();

            return executions;
        }

        private static ActiveGameplayEffect Find(AbilitySystemCore owner, GameplayEffectDefinition definition)
        {
            var found = FindOrNull(owner, definition);
            Assert.That(found, Is.Not.Null, $"{definition.name} is not active");
            return found;
        }

        private static ActiveGameplayEffect FindOrNull(AbilitySystemCore owner, GameplayEffectDefinition definition)
        {
            for (var i = 0; i < owner.ActiveEffects.Count; i++)
            {
                if (owner.ActiveEffects[i].Spec.Definition == definition)
                    return owner.ActiveEffects[i];
            }

            return null;
        }
    }
}
