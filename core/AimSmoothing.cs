using System;
using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    internal struct AimSmoothing
    {
        public const float DefaultMs = 30, DefaultTurnRate = 96, DefaultTravelRate = .48f;
        Vec3 position, direction, rawPosition, rawDirection;
        float last;
        bool ready;

        // LOCAL space, before any UI or world picks. Only the laser pose
        // changes. Grip, sticks and button samples keep their original timing.
        public HandSample Apply(HandSample sample, float now, float milliseconds = DefaultMs,
            float turnRate = DefaultTurnRate, float travelRate = DefaultTravelRate)
        {
            if (!sample.Active || !sample.AimValid || !(milliseconds > 0 && turnRate > 0 && travelRate > 0))
            {
                this = default;
                return sample;
            }

            var origin = sample.AimPosition;
            var forward = sample.AimRotation * Vec3.Forward;
            float dt = now - last;
            if (ready && dt > 0)
            {
                // Measure actual controller speed. Measuring against the
                // filtered output would mistake filter lag for acceleration.
                var step = origin - rawPosition;
                var turn = forward - rawDirection;
                // At typical frame intervals the chord approximates radians.
                float angle = turnRate * dt * ((float)Math.PI / 180);
                float metres = travelRate * dt;
                float speed2 = Math.Max(Vec3.Dot(turn,turn)/(angle*angle),
                    Vec3.Dot(step,step)/(metres*metres));
                if (speed2 < 1)
                {
                    float remaining = 1 - speed2;
                    float keep = (float)Math.Exp(-1000 * dt / (milliseconds * remaining * remaining));
                    sample.AimPosition += (position - origin) * keep;
                    // Correct just the pointing direction. Wrist roll and the
                    // sign of an equivalent OpenXR quaternion cannot move it.
                    var to = (forward + (direction - forward) * keep).Normalized;
                    var axis = Vec3.Cross(forward,to);
                    var correction = new Quat(axis.X,axis.Y,axis.Z,1 + Vec3.Dot(forward,to)).Normalized;
                    sample.AimRotation = correction * sample.AimRotation;
                }
            }
            rawPosition = origin;
            rawDirection = forward;
            position = sample.AimPosition;
            direction = sample.AimRotation * Vec3.Forward;
            last = now;
            ready = true;
            return sample;
        }
    }
}
