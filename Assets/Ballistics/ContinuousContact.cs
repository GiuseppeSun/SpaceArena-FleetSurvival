using System;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    public static class ContinuousContact
    {
        public const double Step = 0.02;
        public const double Arena = 25000;
        const double Miss = double.PositiveInfinity;

        public static double ArenaExit(double3 position, double3 velocity, double arenaRadius = Arena)
        {
            double speed2 = math.lengthsq(velocity);
            if (speed2 == 0) return Miss;
            double inward = arenaRadius*arenaRadius - math.lengthsq(position);
            double along = math.dot(position,velocity);
            double root = Math.Sqrt(Math.Max(0,along*along + speed2*inward));
            // Rationalized outward root avoids cancellation close to the surface.
            if (along > 0) return inward/(root+along);
            return (root-along)/speed2;
        }

        internal static double FirstInsideArena(in Projectile shot, in Body body, double limit, double radius)
        {
            double radiusSquared = radius * radius;
            var velocity = (body.End - body.Start) / Step;
            double startOffset = math.lengthsq(body.Start) - radiusSquared;
            if (startOffset <= 0)
            {
                if (math.lengthsq(body.Start + velocity * limit) > radiusSquared)
                    limit = Math.Min(limit, ArenaExit(body.Start, velocity, radius));
                return First(shot, body, limit);
            }

            double speedSquared = math.lengthsq(velocity);
            double approach = -math.dot(body.Start, velocity);
            double discriminant = approach * approach - speedSquared * startOffset;
            if (approach <= 0 || discriminant < 0)
                return Miss;
            double root = Math.Sqrt(discriminant);
            double entry = startOffset / (approach + root);
            if (entry > limit)
                return Miss;
            double exit = (approach + root) / speedSquared;
            var shiftedShot = shot;
            shiftedShot.Position += shot.Velocity * entry;
            var shiftedBody = body;
            shiftedBody.Start += velocity * entry;
            shiftedBody.End += velocity * entry;
            shiftedBody.Axis = AxisAt(body, entry);
            return entry + First(shiftedShot, shiftedBody, Math.Min(limit, exit) - entry);
        }

        public static double First(in Projectile shot, in Body body, double limit)
        {
            if (body.IsOrientedBox)
                return OrientedBoxContact.First(shot, body, limit);
            if (body.IsBox)
            {
                double lo=0, hi=limit;
                for (int k=0; k<3; k++)
                {
                    double v=shot.Velocity[k], p=shot.Position[k];
                    if (v==0)
                    {
                        if (p<body.Min[k] || p>body.Max[k]) return Miss;
                        continue;
                    }
                    double a=(body.Min[k]-p)/v, b=(body.Max[k]-p)/v;
                    lo=Math.Max(lo,Math.Min(a,b));
                    hi=Math.Min(hi,Math.Max(a,b));
                    if (lo>hi) return Miss;
                }
                return lo;
            }

            double3 p0=shot.Position-body.Start, speed=shot.Velocity-(body.End-body.Start)/Step;
            if (body.Angle==0 || body.HalfSegment==0 || math.lengthsq(math.cross(body.Spin,body.Axis))==0)
                return Capsule(p0,speed,body.Axis,body.HalfSegment,body.Radius,limit);

            // A spine perpendicular to the spin axis stays in one plane. With
            // constant normal offset, the sphere cross-section is an exact disk.
            // Reducing before squaring preserves even a one-ULP normal separation.
            var shape=body;
            if (math.dot(body.Axis,body.Spin)==0 && math.dot(speed,body.Spin)==0)
            {
                double height=math.dot(p0,body.Spin);
                double offset=Math.Abs(height);
                if (offset>shape.Radius) return Miss;
                p0-=height*body.Spin;
                shape.Radius=Math.Sqrt((shape.Radius-offset)*(shape.Radius+offset));
                if (shape.Radius==0)
                    return SpineCrossing(p0,speed,shape,0,limit,0);
            }
            if (math.lengthsq(speed)==0)
                return RotatingAtRest(p0,shape,limit);

            int remaining=32768;
            double bound=math.length(speed)+body.HalfSegment*body.Angle/Step;
            double width=Math.Min(1e-9, 1e-5/Math.Max(1,bound));
            double possible=Miss;
            double witness=Subdivide(p0,speed,shape,0,limit,width,ref possible,ref remaining,0);
            if (!double.IsPositiveInfinity(possible) && !(witness-possible <= width))
                throw new ArithmeticException($"Unresolved rotating contact shot={shot.Id.Value} body={body.Id.Value} interval={possible:R}..{witness:R}");
            return witness;
        }

        // Zero-radius planar section. Its signed perpendicular coordinate crosses
        // zero at a contact with the rotating segment. A second-derivative bound
        // certifies monotonic intervals, so a sign change is a root certificate.
        static double SpineCrossing(double3 p,double3 v,in Body b,double lo,double hi,int depth)
        {
            // Inclusion at the closed left endpoint is known even when the signed
            // coordinate and every derivative vanish (e.g. the centre of the spine).
            double3 atStart=p+v*lo;
            double3 startNormal=math.cross(b.Spin,AxisAt(b,lo));
            if(math.dot(atStart,startNormal)==0 && math.lengthsq(atStart)<=b.HalfSegment*b.HalfSegment)
                return lo;
            if(hi==lo) return Miss;
            double mid=(lo+hi)/2, half=(hi-lo)/2, omega=b.Angle/Step;
            double3 point=p+v*mid, axis=AxisAt(b,mid), normal=math.cross(b.Spin,axis);
            double f=math.dot(point,normal);
            double derivative=math.dot(v,normal)-omega*math.dot(point,axis);
            double speed=math.length(v), maxRadius=math.length(point)+speed*half;
            double curvature=2*omega*speed+omega*omega*maxRadius;
            double variation=Math.Abs(derivative)*half+curvature*half*half/2;
            double rounding=4e-14*(1+maxRadius);
            if(Math.Abs(f)>variation+rounding) return Miss;
            if(Math.Abs(derivative)>curvature*half+rounding)
            {
                double a=math.dot(p+v*lo,math.cross(b.Spin,AxisAt(b,lo)));
                double z=math.dot(p+v*hi,math.cross(b.Spin,AxisAt(b,hi)));
                if(a!=0 && z!=0 && Math.Sign(a)==Math.Sign(z)) return Miss;
                if(a==0) hi=lo;
                else if(z==0) lo=hi;
                else
                    for(int i=0;i<60;i++)
                    {
                        mid=(lo+hi)/2;
                        if(mid==lo || mid==hi) break;
                        double y=math.dot(p+v*mid,math.cross(b.Spin,AxisAt(b,mid)));
                        if(y==0) { lo=hi=mid; break; }
                        if(Math.Sign(y)==Math.Sign(a)) lo=mid; else hi=mid;
                    }
                double root=(lo+hi)/2;
                // At a normal-coordinate root the planar point is on the axis.
                return math.lengthsq(p+v*root)<=b.HalfSegment*b.HalfSegment ? root : Miss;
            }
            if(depth>=48 || lo==hi)
                throw new ArithmeticException("Unresolved stationary root of rotating spine projection.");
            double left=SpineCrossing(p,v,b,lo,mid,depth+1);
            return double.IsPositiveInfinity(left)?SpineCrossing(p,v,b,mid,hi,depth+1):left;
        }

        // For a point fixed relative to the capsule centre, contact is exactly a
        // threshold on the absolute axial projection. Under slerp it is sinusoidal.
        static double RotatingAtRest(double3 point,in Body b,double limit)
        {
            if(Distance2(point,b.Axis,b.HalfSegment)<=b.Radius*b.Radius) return 0;
            double radial=math.lengthsq(point)-b.Radius*b.Radius;
            double threshold=radial<=b.HalfSegment*b.HalfSegment ? Math.Sqrt(radial) :
                (radial+b.HalfSegment*b.HalfSegment)/(2*b.HalfSegment);
            double baseline=math.dot(point,b.Spin)*math.dot(b.Axis,b.Spin);
            double a=math.dot(point,b.Axis)-baseline, c=math.dot(point,math.cross(b.Spin,b.Axis));
            double amplitude=Math.Sqrt(a*a+c*c);
            if(amplitude==0) return Miss;
            double phase=Math.Atan2(c,a), earliest=Miss;
            for(int sign=-1;sign<=1;sign+=2)
            {
                double ratio=(sign*threshold-baseline)/amplitude;
                if(Math.Abs(ratio)>1) continue;
                double offset=Math.Acos(ratio);
                for(int root=-1;root<=1;root+=2)
                {
                    double angle=phase+root*offset;
                    angle-=2*Math.PI*Math.Floor(angle/(2*Math.PI));
                    double t=angle*(Step/b.Angle);
                    if(t<=limit) earliest=Math.Min(earliest,t);
                }
            }
            return earliest;
        }

        static double3 AxisAt(in Body body,double time)
        {
            double angle=body.Angle*(time/Step);
            double c=Math.Cos(angle), s=Math.Sin(angle);
            return body.Axis*c+math.cross(body.Spin,body.Axis)*s+body.Spin*(math.dot(body.Spin,body.Axis)*(1-c));
        }

        static double Distance2(double3 p,double3 axis,double half) =>
            math.lengthsq(p-axis*math.clamp(math.dot(p,axis),-half,half));

        static double Subdivide(double3 p,double3 v,in Body b,double lo,double hi,double width,
            ref double possible,ref int remaining,int depth)
        {
            if (--remaining<0) throw new ArithmeticException("Unresolved rotation interval: subdivision budget reached.");
            var start=p+v*lo;
            if (Distance2(start,AxisAt(b,lo),b.HalfSegment)<=b.Radius*b.Radius) return lo;
            if (hi==lo) return Miss;
            double mid=(lo+hi)/2;
            var axis=AxisAt(b,mid);
            // Freeze orientation at the midpoint. Every spine point stays within the
            // arc-length bound; translation remains exact over the entire interval.
            double inflation=b.HalfSegment*b.Angle*(hi-lo)/(2*Step);
            double roundoff=2e-13*(1+math.length(start)+math.length(v)*(hi-lo)+b.HalfSegment);
            if (double.IsPositiveInfinity(Capsule(start,v,axis,b.HalfSegment,b.Radius+inflation+roundoff,hi-lo)))
                return Miss;
            if (hi-lo<=width/4)
            {
                if (Distance2(p+v*mid,axis,b.HalfSegment)<=b.Radius*b.Radius) return mid;
                if (Distance2(p+v*hi,AxisAt(b,hi),b.HalfSegment)<=b.Radius*b.Radius) return hi;
                if (depth>=48 || mid==lo || mid==hi)
                {
                    possible=Math.Min(possible,lo);
                    return Miss;
                }
            }
            double left=Subdivide(p,v,b,lo,mid,width,ref possible,ref remaining,depth+1);
            if (!double.IsPositiveInfinity(left)) return left;
            return Subdivide(p,v,b,mid,hi,width,ref possible,ref remaining,depth+1);
        }

        static double Capsule(double3 p,double3 v,double3 axis,double half,double radius,double limit)
        {
            double along=math.dot(p,axis), rate=math.dot(v,axis);
            if (Distance2(p,axis,half)<=radius*radius) return 0;
            double best=Ball(p-axis*half,v,radius,limit);
            if (half==0) return best;
            best=Math.Min(best,Ball(p+axis*half,v,radius,limit));
            double side=Ball(p-axis*along,v-axis*rate,radius,limit);
            if (side<best && Math.Abs(along+rate*side)<=half) best=side;
            return best;
        }

        // The distance at closest approach also covers a double root (tangency).
        static double Ball(double3 p,double3 v,double radius,double limit)
        {
            double vv=math.lengthsq(v), c=math.lengthsq(p)-radius*radius;
            if (c<=0) return 0;
            if (vv==0) return Miss;
            double toward=-math.dot(p,v);
            if (toward<=0) return Miss;
            double clearance=radius*radius-math.lengthsq(p+v*(toward/vv));
            if (clearance<0) return Miss;
            double entry=c/(toward+Math.Sqrt(vv*clearance));
            return entry<=limit ? entry : Miss;
        }
    }
}
