using System;

namespace WarOfNyx.Core.Vehicles
{
    /// <summary>Static definition of a vehicle type (engine-independent: the authority, tests and the Unity controller share it).</summary>
    public sealed class VehicleStats
    {
        public string Id = "vehicle";
        public string DisplayName = "Vehicle";
        public int Seats = 2;
        public float MaxHealth = 1000f;
        /// <summary>Top speed forwards and in reverse (m/s).</summary>
        public float TopSpeed = 30f;
        public float ReverseSpeed = 8f;
        /// <summary>Engine acceleration (m/s²) and braking deceleration (m/s²).</summary>
        public float Acceleration = 8f;
        public float Braking = 16f;
        /// <summary>Front-wheel steering lock at low speed (degrees).</summary>
        public float SteerDegrees = 32f;
        public float Wheelbase = 2.4f;
        public float TrackWidth = 1.6f;
        public float WheelRadius = 0.42f;
        public float Mass = 1200f;
        /// <summary>Body size (m): width, height, length.</summary>
        public float Width = 2f, Height = 1.4f, Length = 3.8f;

        // Handling character (defaults keep the original three vehicles as they were).
        /// <summary>How fast the front wheels follow the stick (degrees per second); a slow van turns in late.</summary>
        public float SteerResponse = 240f;
        /// <summary>Suspension travel (m): long travel soaks up landings and ruts, short travel stays flat.</summary>
        public float SuspensionTravel = 0.25f;
        /// <summary>Suspension damping (0..1 of critical): low bounces, high settles at once.</summary>
        public float SuspensionDamping = 0.55f;
        /// <summary>Tyre grip on loose surfaces relative to road tyres (1 = road tyres, &gt;1 = off-road tread).</summary>
        public float OffRoadGrip = 1f;
        /// <summary>Anti-roll stiffness (1 = flat like a hatchback, lower = visible lean in corners).</summary>
        public float RollStiffness = 1f;
        /// <summary>Centre of mass height above the ground (m): tall vehicles lean and pitch more.</summary>
        public float CentreOfMassHeight = 0.55f;
    }

    /// <summary>The built-in vehicles. The index is the network id: append only.</summary>
    public static class VehicleCatalog
    {
        public const string NyxBuggy = "nyx_buggy";
        public const string RaiderTruck = "raider_truck";
        public const string ScoutQuad = "scout_quad";
        // Nacre Basin roster (2026-12).
        public const string Rill = "rill";
        public const string Fen = "fen";
        public const string Hauler = "hauler";

        public static readonly VehicleStats[] All =
        {
            // Fast, open two-seat off-roader: the all-rounder.
            new VehicleStats { Id = NyxBuggy, DisplayName = "Nyx Buggy", Seats = 2, MaxHealth = 900f, TopSpeed = 31f, ReverseSpeed = 9f, Acceleration = 9f,
                Braking = 18f, SteerDegrees = 32f, Wheelbase = 2.5f, TrackWidth = 1.7f, WheelRadius = 0.45f, Mass = 1100f, Width = 2.0f, Height = 1.5f, Length = 3.7f },
            // Armoured four-seat pickup: slower, takes much more punishment.
            new VehicleStats { Id = RaiderTruck, DisplayName = "Raider Truck", Seats = 4, MaxHealth = 1600f, TopSpeed = 26f, ReverseSpeed = 8f, Acceleration = 6.5f,
                Braking = 15f, SteerDegrees = 28f, Wheelbase = 3.1f, TrackWidth = 1.85f, WheelRadius = 0.5f, Mass = 2200f, Width = 2.2f, Height = 2.0f, Length = 5.0f },
            // Light one-seat quad: quickest off the line, fragile.
            new VehicleStats { Id = ScoutQuad, DisplayName = "Scout Quad", Seats = 1, MaxHealth = 600f, TopSpeed = 28f, ReverseSpeed = 7f, Acceleration = 11f,
                Braking = 20f, SteerDegrees = 36f, Wheelbase = 1.5f, TrackWidth = 1.2f, WheelRadius = 0.36f, Mass = 380f, Width = 1.3f, Height = 1.2f, Length = 2.1f },
            // Rill: short-wheelbase rally hatchback. Quick to change direction on pavement, stiff and flat, road-biased tyres.
            new VehicleStats { Id = Rill, DisplayName = "Rill", Seats = 4, MaxHealth = 1000f, TopSpeed = 33f, ReverseSpeed = 9f, Acceleration = 10f,
                Braking = 17f, SteerDegrees = 34f, Wheelbase = 2.45f, TrackWidth = 1.55f, WheelRadius = 0.32f, Mass = 1050f, Width = 1.78f, Height = 1.42f, Length = 3.95f,
                SteerResponse = 320f, SuspensionTravel = 0.16f, SuspensionDamping = 0.6f, OffRoadGrip = 0.92f, RollStiffness = 1.15f, CentreOfMassHeight = 0.5f },
            // Fen: wider 4x4. Long suspension travel and predictable grip on dirt and mud; heavier and slower on asphalt.
            new VehicleStats { Id = Fen, DisplayName = "Fen", Seats = 4, MaxHealth = 1400f, TopSpeed = 29f, ReverseSpeed = 8f, Acceleration = 8f,
                Braking = 9.2f, SteerDegrees = 31f, Wheelbase = 2.75f, TrackWidth = 1.72f, WheelRadius = 0.43f, Mass = 1800f, Width = 1.98f, Height = 1.86f, Length = 4.45f,
                SteerResponse = 220f, SuspensionTravel = 0.3f, SuspensionDamping = 0.5f, OffRoadGrip = 1.35f, RollStiffness = 0.85f, CentreOfMassHeight = 0.72f },
            // Hauler: tall utility van. Slow steering response, long braking distance, visible body roll; carries four.
            new VehicleStats { Id = Hauler, DisplayName = "Hauler", Seats = 4, MaxHealth = 1700f, TopSpeed = 25f, ReverseSpeed = 7f, Acceleration = 6f,
                Braking = 7.4f, SteerDegrees = 29f, Wheelbase = 3.25f, TrackWidth = 1.76f, WheelRadius = 0.38f, Mass = 2600f, Width = 2.02f, Height = 2.45f, Length = 5.25f,
                SteerResponse = 120f, SuspensionTravel = 0.2f, SuspensionDamping = 0.45f, OffRoadGrip = 0.85f, RollStiffness = 0.55f, CentreOfMassHeight = 0.95f },
        };

        public static VehicleStats Get(int index) => index >= 0 && index < All.Length ? All[index] : null;

        public static int IndexOf(string id)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i].Id == id)
                    return i;
            return -1;
        }
    }

    /// <summary>
    /// Vehicle rules applied by the match authority (offline: the local match; never a client's claim):
    /// entering and seats, the arcade drive model (speed, steering), crash and run-over damage, and the
    /// explosion when a vehicle is destroyed.
    /// </summary>
    public static class VehicleRules
    {
        /// <summary>Distance from a character to the vehicle's centre within which they may get in (m).</summary>
        public const float EnterRange = 3.6f;
        /// <summary>Below this relative speed a vehicle only nudges characters (m/s, 14.4 km/h).</summary>
        public const float RunOverMinSpeed = 4f;
        /// <summary>Collisions softer than this do not damage the vehicle (m/s).</summary>
        public const float CrashMinSpeed = 6f;
        /// <summary>Occupants are hurt by crashes harder than this (m/s, 50 km/h).</summary>
        public const float OccupantCrashMinSpeed = 14f;
        public const float ExplosionRadius = 6f;
        public const float ExplosionDamage = 70f;
        /// <summary>A character can be run over at most once per this many seconds by the same vehicle.</summary>
        public const float RunOverCooldown = 1f;

        /// <summary>The first free seat (0 = driver) or -1.</summary>
        public static int FreeSeat(bool[] occupied, int seats)
        {
            for (int i = 0; i < seats && i < occupied.Length; i++)
                if (!occupied[i])
                    return i;
            return -1;
        }

        /// <summary>Null when the character may get in, otherwise the reason.</summary>
        public static string CanEnter(bool alive, bool alreadyInVehicle, bool vehicleDestroyed, float distance, int freeSeat)
        {
            if (!alive)
                return "Eliminated.";
            if (alreadyInVehicle)
                return "Already in a vehicle.";
            if (vehicleDestroyed)
                return "That vehicle is wrecked.";
            if (distance > EnterRange + 0.5f)
                return "Too far away.";
            if (freeSeat < 0)
                return "No free seat.";
            return null;
        }

        /// <summary>
        /// Arcade longitudinal model: the new forward speed (m/s, negative = reversing) after <paramref name="dt"/>.
        /// Throttle forward accelerates to the top speed; throttle against the motion brakes, then reverses;
        /// no throttle coasts down (rolling drag); the handbrake stops hard.
        /// </summary>
        public static float Accelerate(float speed, float throttle, bool handbrake, VehicleStats v, float dt)
        {
            // The original arcade model, unchanged for the NYX ISLAND roster (not limited by tyre friction).
            throttle = Clamp(throttle, -1f, 1f);
            if (handbrake)
                return MoveTowards(speed, 0f, v.Braking * 1.2f * dt);
            if (Math.Abs(throttle) < 0.05f)
                return MoveTowards(speed, 0f, (2.5f + Math.Abs(speed) * 0.08f) * dt);
            bool braking = speed * throttle < 0f && Math.Abs(speed) > 0.3f;
            if (braking)
                return MoveTowards(speed, 0f, v.Braking * Math.Abs(throttle) * dt);
            float target = throttle > 0f ? v.TopSpeed * throttle : -v.ReverseSpeed * -throttle;
            // Acceleration fades as the engine nears top speed.
            float headroom = 1f - Clamp(Math.Abs(speed) / Math.Max(1f, Math.Abs(target)), 0f, 1f);
            float accel = v.Acceleration * (0.35f + 0.65f * headroom);
            return MoveTowards(speed, target, accel * dt);
        }

        /// <summary>
        /// As above, on the ground under the wheels: <paramref name="grip"/> is the average friction of the wheels in
        /// contact (see <see cref="Surfaces.WheelGrip"/>) and limits braking and drive force; <paramref name="rollingDrag"/>
        /// (m/s²) slows a coasting vehicle (mud and sand drag much more than asphalt).
        /// </summary>
        public static float Accelerate(float speed, float throttle, bool handbrake, VehicleStats v, float dt, float grip, float rollingDrag)
        {
            throttle = Clamp(throttle, -1f, 1f);
            grip = Clamp(grip, 0.05f, 1.2f);
            float brakeLimit = Surfaces.BrakingLimit(grip, v);
            // Ground and air resistance act in every case, and braking never stops slower than coasting would.
            float resist = rollingDrag + Math.Abs(speed) * 0.08f;
            float coast = 2.25f + resist;
            if (handbrake)
                return MoveTowards(speed, 0f, Math.Max(Math.Min(v.Braking * 1.2f, grip * Surfaces.Gravity) + resist, coast) * dt);
            if (Math.Abs(throttle) < 0.05f)
                return MoveTowards(speed, 0f, coast * dt);
            bool braking = speed * throttle < 0f && Math.Abs(speed) > 0.3f;
            if (braking)
                return MoveTowards(speed, 0f, Math.Max(brakeLimit * Math.Abs(throttle) + resist, coast) * dt);
            float target = throttle > 0f ? v.TopSpeed * throttle : -v.ReverseSpeed * -throttle;
            // Acceleration fades as the engine nears top speed; wheelspin caps it on slippery ground; loose ground drags.
            float headroom = 1f - Clamp(Math.Abs(speed) / Math.Max(1f, Math.Abs(target)), 0f, 1f);
            float accel = Math.Min(v.Acceleration * (0.35f + 0.65f * headroom), grip * Surfaces.Gravity * 0.9f);
            // Drag always opposes motion: above the target it helps slow down; where it beats the engine (deep water,
            // soft sand on a heavy van) the vehicle loses speed instead of holding it.
            float drag = Math.Max(0f, rollingDrag - 0.25f);
            if (speed * target >= 0f && Math.Abs(speed) > Math.Abs(target))
                return MoveTowards(speed, target, (accel + drag) * dt);
            float net = accel - drag;
            return net >= 0f ? MoveTowards(speed, target, net * dt) : MoveTowards(speed, 0f, -net * dt);
        }

        /// <summary>
        /// Steering input as the wheels see it: follows the stick at the vehicle's steering response, and returns to
        /// centre faster than it turns in (touch and keyboard steering feel settled, not twitchy).
        /// </summary>
        public static float SteerInput(float current, float target, VehicleStats v, float dt)
        {
            target = Clamp(target, -1f, 1f);
            float rate = v.SteerResponse / Math.Max(1f, v.SteerDegrees); // full lock per second
            bool centring = Math.Abs(target) < Math.Abs(current) || target * current < 0f;
            return MoveTowards(current, target, rate * (centring ? 1.8f : 1f) * dt);
        }

        /// <summary>Distance (m) to stop from <paramref name="speed"/> braking fully at this wheel friction (for tuning and tests).</summary>
        public static float StoppingDistance(float speed, float grip, VehicleStats v, float dt = 1f / 60f)
        {
            float distance = 0f;
            float s = Math.Abs(speed);
            for (int i = 0; i < 100000 && s > 0f; i++)
            {
                float next = Math.Abs(Accelerate(s, -1f, false, v, dt, grip, Surfaces.Of(SurfaceKind.Asphalt).RollingDrag));
                if (s <= 0.3f)
                    next = Math.Max(0f, s - Surfaces.BrakingLimit(grip, v) * dt);
                distance += (s + next) * 0.5f * dt;
                s = next;
            }
            return distance;
        }

        /// <summary>Front-wheel angle (degrees): full lock when slow, less at speed so the vehicle stays controllable.</summary>
        public static float SteerAngle(float steer, float speed, VehicleStats v)
        {
            float factor = 1f - 0.6f * Clamp(Math.Abs(speed) / Math.Max(1f, v.TopSpeed), 0f, 1f);
            return Clamp(steer, -1f, 1f) * v.SteerDegrees * factor;
        }

        /// <summary>Tyres hold about 1.1 g of cornering; turning harder than this would slide or roll the vehicle.</summary>
        public const float MaxLateralAcceleration = 11f;

        /// <summary>
        /// Yaw rate (degrees per second) of a bicycle model at this speed and wheel angle, capped so the cornering
        /// acceleration (speed x yaw rate) never exceeds <see cref="MaxLateralAcceleration"/>.
        /// </summary>
        public static float YawRate(float speed, float steerDegrees, VehicleStats v)
        {
            double rate = speed * Math.Tan(steerDegrees * Math.PI / 180.0) / Math.Max(0.5f, v.Wheelbase);
            double cap = MaxLateralAcceleration / Math.Max(1.0, Math.Abs(speed));
            rate = Math.Max(-cap, Math.Min(cap, rate));
            return (float)(rate * 180.0 / Math.PI);
        }

        /// <summary>Damage to a character hit by a vehicle at this relative speed (m/s): 0 below 4 m/s, lethal around 15 m/s.</summary>
        public static float RunOverDamage(float relativeSpeed)
        {
            if (relativeSpeed < RunOverMinSpeed)
                return 0f;
            return Clamp(15f + (relativeSpeed - RunOverMinSpeed) * 8f, 0f, 150f);
        }

        /// <summary>Damage the vehicle takes from a collision at this impact speed (m/s, along the contact normal).</summary>
        public static float CrashDamage(float impactSpeed)
        {
            if (impactSpeed < CrashMinSpeed)
                return 0f;
            float over = impactSpeed - CrashMinSpeed;
            return over * over * 2.5f;
        }

        /// <summary>Damage each occupant takes from the same crash.</summary>
        public static float OccupantCrashDamage(float impactSpeed) =>
            impactSpeed < OccupantCrashMinSpeed ? 0f : (impactSpeed - OccupantCrashMinSpeed) * 6f;

        /// <summary>Explosion damage at a distance from a destroyed vehicle (linear falloff to 0 at the radius).</summary>
        public static float ExplosionDamageAt(float distance) =>
            distance >= ExplosionRadius ? 0f : ExplosionDamage * (1f - Math.Max(0f, distance) / ExplosionRadius);

        /// <summary>How many vehicles an arena of this radius gets (offline): about one per 70 m of radius, 3 to 14.</summary>
        public static int SpawnCount(float arenaRadius) => (int)Clamp((float)Math.Round(arenaRadius / 70f), 3f, 14f);

        /// <summary>Which vehicle type a spawn slot gets: buggies most often, trucks and quads less (deterministic).</summary>
        public static int TypeFor(int seed, int slot)
        {
            var random = new Random(unchecked(seed * 73 + slot * 9973));
            double r = random.NextDouble();
            return r < 0.5 ? 0 : r < 0.78 ? 1 : 2;
        }

        /// <summary>Nacre Basin's roster: Rill hatchbacks most often, Fen 4x4s, and a few Hauler vans (deterministic).</summary>
        public static int NacreTypeFor(int seed, int slot)
        {
            var random = new Random(unchecked(seed * 131 + slot * 7919));
            double r = random.NextDouble();
            return r < 0.45 ? VehicleCatalog.IndexOf(VehicleCatalog.Rill) : r < 0.8 ? VehicleCatalog.IndexOf(VehicleCatalog.Fen) : VehicleCatalog.IndexOf(VehicleCatalog.Hauler);
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;

        private static float MoveTowards(float current, float target, float maxDelta) =>
            Math.Abs(target - current) <= maxDelta ? target : current + Math.Sign(target - current) * maxDelta;
    }
}
