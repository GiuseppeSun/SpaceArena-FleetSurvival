using System;
using System.Collections.Generic;
using FleetSurvival.Movement;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed class SimulationTime
    {
        internal const double BudgetMilliseconds = 16;
        private const double Step = MovementSimulation.StepSeconds;
        private const double MaxSpeed = 8;
        private const double MaxFrameCreditSeconds = 0.25;
        private const double MaxWorkSeconds = 0.032;
        private const double RecoveryDelay = 3;
        private const double RecoveryRate = 0.1;
        private const double RecoveryMargin = 1.03;
        private static readonly double[] Speeds = { 0.25, 0.5, 1, 2, 4, MaxSpeed };

        private readonly Queue<(double time, double cost)> samples = new(512);
        private int speedIndex = 2;
        private double wallTime, reserveSince = double.NaN, estimate = MaxSpeed;
        private double sampleMean, previousCost, lastCost;
        private double credit, creditError, tempoWall, tempoGame;
        private bool skipFrame;

        internal double Requested => Speeds[speedIndex];
        internal double Limit { get; private set; } = MaxSpeed;
        internal double Effective => Paused ? 0 : Math.Min(Requested, Limit);
        internal double? Measured { get; private set; }
        internal bool CpuLimited => Limit < Requested;
        internal bool TacticalPause { get; private set; }
        internal bool MemoryPause { get; private set; }
        internal bool Stopped { get; private set; }
        internal bool Paused => TacticalPause || MemoryPause || Stopped;
        internal double PendingGameSeconds => credit;

        internal void Stop()
        {
            Stopped = true;
            ResetForPause();
        }

        internal void ChangeSpeed(int direction)
        {
            if (Stopped)
                return;
            int next = Math.Clamp(speedIndex + direction, 0, Speeds.Length - 1);
            if (speedIndex == next)
                return;
            speedIndex = next;
            ClearDebt();
            ResetTempo();
        }

        internal void EnterMemoryPause()
        {
            if (Stopped || MemoryPause)
                return;
            MemoryPause = true;
            ResetForPause();
        }

        internal void TogglePause(bool memorySafe)
        {
            if (Stopped)
                return;
            if (MemoryPause)
            {
                if (!memorySafe)
                    return;
                MemoryPause = false;
                TacticalPause = false;
            }
            else
                TacticalPause = !TacticalPause;
            ResetForPause();
        }

        private void ResetForPause()
        {
            credit = creditError = 0;
            reserveSince = double.NaN;
            skipFrame = !Paused;
            ResetTempo();
        }

        internal int Advance(double seconds, Action tick, int stepsRemaining = int.MaxValue)
        {
            if (Paused || !double.IsFinite(seconds) || seconds < 0)
                return 0;
            if (skipFrame)
            {
                skipFrame = false;
                return 0;
            }
            if (seconds == 0)
                return 0;

            double previous = wallTime;
            wallTime += seconds;
            if (!double.IsNaN(reserveSince))
            {
                double recoveryTime = wallTime - Math.Max(previous, reserveSince + RecoveryDelay);
                if (recoveryTime > 0)
                    Limit = Math.Min(Math.Min(MaxSpeed, estimate), Limit + recoveryTime * RecoveryRate);
            }

            double speed = Effective;
            AddCredit(Math.Min(seconds, MaxFrameCreditSeconds) * speed);
            double capacity = Math.Max(Step, MaxFrameCreditSeconds * speed);
            if (credit > capacity)
            {
                credit = capacity;
                creditError = 0;
            }

            long started = Clock.GetTimestamp();
            int steps = 0;
            while (!Paused && credit >= Step && steps < stepsRemaining)
            {
                AddCredit(-Step);
                tick();
                steps++;
                if (Clock.GetTimestamp() - started >= MaxWorkSeconds * Clock.Frequency)
                    break;
            }

            if (Stopped)
                return steps;

            tempoWall += seconds;
            tempoGame += steps * Step;
            if (tempoWall >= 1)
            {
                Measured = tempoGame / tempoWall;
                tempoWall = tempoGame = 0;
            }
            return steps;
        }

        internal void RecordCost(double milliseconds)
        {
            if (Stopped || !double.IsFinite(milliseconds) || milliseconds <= 0)
                return;

            while (samples.Count > 0 && (wallTime - samples.Peek().time >= 1 || samples.Count == 512))
                samples.Dequeue();
            double attack = milliseconds;
            if (samples.Count >= 2)
                attack = Math.Max(Math.Min(previousCost, lastCost),
                    Math.Min(Math.Max(previousCost, lastCost), milliseconds));
            else if (samples.Count == 1)
                attack = Math.Min(lastCost, milliseconds);
            previousCost = lastCost;
            lastCost = milliseconds;
            samples.Enqueue((wallTime, milliseconds));

            // An incremental mean avoids overflow, even for injected extreme samples.
            sampleMean = 0;
            int count = 0;
            foreach (var sample in samples)
                sampleMean += (sample.cost - sampleMean) / ++count;
            estimate = Capacity(sampleMean);
            double attackLimit = Capacity(Math.Max(attack, sampleMean));
            if (attackLimit < Limit)
            {
                double prior = Effective;
                Limit = attackLimit;
                reserveSince = double.NaN;
                if (Effective < prior)
                    ClearDebt();
            }
            else if (estimate <= Limit)
                reserveSince = double.NaN;
            else if (double.IsNaN(reserveSince) && estimate >= Math.Min(MaxSpeed, Limit * RecoveryMargin))
                reserveSince = wallTime;
        }

        private static double Capacity(double milliseconds) =>
            milliseconds <= BudgetMilliseconds / MaxSpeed ? MaxSpeed : BudgetMilliseconds / milliseconds;

        internal static void BurnCpu(double milliseconds)
        {
            long end = Clock.GetTimestamp() + (long)(milliseconds * Clock.Frequency / 1000);
            while (Clock.GetTimestamp() < end)
                System.Threading.Thread.SpinWait(64);
        }

        private void AddCredit(double value)
        {
            double adjusted = value - creditError;
            double sum = credit + adjusted;
            creditError = (sum - credit) - adjusted;
            credit = sum;
        }

        private void ClearDebt()
        {
            credit %= Step;
            creditError = 0;
        }

        private void ResetTempo()
        {
            Measured = null;
            tempoWall = tempoGame = 0;
        }
    }
}
