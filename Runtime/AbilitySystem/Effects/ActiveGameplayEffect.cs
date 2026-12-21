using System;

namespace toolbox.AbilitySystem
{
    /// <summary>
    /// Bookkeeping for one Duration/Infinite effect on its target: remaining lifetime, stack count,
    /// the periodic timer, and inhibition state. This instance is also the source key its attribute
    /// modifiers are applied under, so removing the effect removes exactly its modifiers.
    /// <para>
    /// Timers are <c>double</c> and compared against a tolerance (see <see cref="AbilitySystemCore.TimeEpsilon"/>),
    /// so effects lasting many thousands of ticks still end, and periodic effects still fire, on the exact tick.
    /// </para>
    /// </summary>
    public sealed class ActiveGameplayEffect
    {
        /// <summary>
        /// Relative precision of a float32 authored value (half an ulp, 2^-24). A duration or period authored
        /// as a float is only known to this fraction of itself, so timers allow it on top of
        /// <see cref="AbilitySystemCore.TimeEpsilon"/>.
        /// </summary>
        internal const double AuthoredPrecision = 1.0 / (1 << 24);

        /// <summary>Continuous-modifier magnitudes snapshot at application (one per modifier row, per stack).</summary>
        internal float[] snapshotMagnitudes;

        internal double timeUntilPeriodTick;

        /// <summary>Set on removal so re-entrant callbacks and the tick loop can skip this instance.</summary>
        internal bool isRemoved;

        internal ActiveGameplayEffect(GameplayEffectSpec spec)
        {
            Spec = spec;
            TotalTime = spec.Definition.DurationPolicy == EffectDurationPolicy.Duration
                ? spec.EvaluateDuration()
                : double.PositiveInfinity;
            RemainingTime = TotalTime;
            timeUntilPeriodTick = spec.EvaluatePeriod();
        }

        public GameplayEffectSpec Spec { get; }

        /// <summary>Time left, in the unit passed to <see cref="AbilitySystemCore.Tick(double)"/>, or positive infinity for Infinite effects.</summary>
        public double RemainingTime { get; internal set; }

        /// <summary>The effect's full duration (restored by a refresh on stack), or positive infinity for Infinite effects.</summary>
        public double TotalTime { get; internal set; }

        /// <summary>Time until the next periodic execution (meaningful for periodic effects only).</summary>
        public double TimeUntilPeriodTick => timeUntilPeriodTick;

        /// <summary>Time left rounded to float, or positive infinity for Infinite effects.</summary>
        [Obsolete("Rounded to float. Use RemainingTime (double).")]
        public float RemainingDuration => (float)RemainingTime;

        /// <summary>Full duration rounded to float, or positive infinity for Infinite effects.</summary>
        [Obsolete("Rounded to float. Use TotalTime (double).")]
        public float TotalDuration => (float)TotalTime;

        /// <summary>True for Infinite effects (no duration).</summary>
        public bool IsInfinite => double.IsPositiveInfinity(TotalTime);

        public int StackCount { get; internal set; } = 1;

        /// <summary>True while the effect's ongoing tag requirements are unmet: modifiers, granted tags
        /// and periodic executions are suspended, but the duration keeps ticking.</summary>
        public bool IsInhibited { get; internal set; }

        /// <summary>
        /// Runs the timers down by <paramref name="deltaTime"/>. The effect expires when its remaining time is
        /// within the tolerance of zero (<paramref name="epsilon"/> plus <see cref="AuthoredPrecision"/> of the total
        /// duration); a period is due when its timer is. A period that lands within the tolerance of zero
        /// re-arms to exactly one period, so rounding never carries from one period into the next.
        /// </summary>
        internal void Tick(double deltaTime, double epsilon, out bool expired, out int periodicExecutions)
        {
            periodicExecutions = 0;
            expired = false;

            if (!IsInfinite)
            {
                var remaining = RemainingTime - deltaTime;
                if (remaining <= epsilon + TotalTime * AuthoredPrecision)
                {
                    remaining = 0d;
                    expired = true;
                }

                RemainingTime = remaining;
            }

            var definition = Spec.Definition;
            if (!definition.IsPeriodic || IsInhibited)
                return;

            double period = Spec.EvaluatePeriod();
            if (!(period > 0d))
                return;

            // A period at or below the tolerance would re-arm inside it forever: no tolerance for those.
            var tolerance = epsilon + period * AuthoredPrecision;
            if (period <= 2d * tolerance)
                tolerance = 0d;

            timeUntilPeriodTick -= deltaTime;
            while (timeUntilPeriodTick <= tolerance)
            {
                periodicExecutions++;
                if (timeUntilPeriodTick >= -tolerance)
                    timeUntilPeriodTick = 0d; // landed on the boundary: drop the rounding residue
                timeUntilPeriodTick += period;
            }
        }
    }
}
