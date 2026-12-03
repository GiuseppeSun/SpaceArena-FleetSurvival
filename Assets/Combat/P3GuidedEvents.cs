using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;

namespace FleetSurvival.Combat
{
    internal readonly struct GuidedExplosion
    {
        internal readonly FlightEnd Flight;
        internal GuidedSnapshot Ordnance => Flight.Guided.Value;
        internal double3 Position => Flight.Shot.Position;
        internal float Radius => Ordnance.Launch.Parameters.BlastRadius;
        internal double3 IncomingDirection => Ordnance.Direction;

        internal GuidedExplosion(in FlightEnd flight) => Flight = flight;
    }

    internal readonly struct GuidedImpact
    {
        internal readonly InstanceId Ordnance, Target;
        internal readonly ShipSide Side;
        internal readonly double3 ClosestPoint;
        internal readonly double Distance, Factor;
        internal readonly float ShieldF, HullHP, ShieldLostF, HullLostHP;
        internal readonly bool Destroyed;

        internal GuidedImpact(InstanceId ordnance, in Body body, double3 closestPoint, double distance,
            double factor, float shieldF, float hullHP, CombatDamage? damage)
        {
            Ordnance = ordnance;
            Target = body.Id;
            Side = body.Side;
            ClosestPoint = closestPoint;
            Distance = distance;
            Factor = factor;
            ShieldF = shieldF;
            HullHP = hullHP;
            ShieldLostF = damage?.ShieldLost ?? 0;
            HullLostHP = damage?.HullLost ?? 0;
            Destroyed = damage?.Destroyed ?? false;
        }
    }

    internal struct P3BattleMetrics
    {
        internal int Ordinary, Missiles, Torpedoes, Targets, Explosions, Impacts;
        internal long BlastCandidates, BlastExact, BlastTime, BattleTime;
        internal int Installations, ActiveBeams, BeamImpulses, Charging, Bursts, Sequential, BeamHits;
        internal long BeamCandidates, BeamExact, BeamTime, WeaponTime;
    }
}
