using System;

namespace WarOfNyx.Core.Vehicles
{
    /// <summary>What a wheel (or a foot) is on. Append-only: the value is sent over the network with wheel effects.</summary>
    public enum SurfaceKind : byte
    {
        Asphalt = 0,
        Concrete = 1,
        Dirt = 2,
        Gravel = 3,
        Grass = 4,
        Mud = 5,
        Sand = 6,
        Wood = 7,
        Rock = 8,
        Water = 9,
    }

    /// <summary>How a surface holds a tyre: friction (μ, 1 = dry asphalt), rolling drag (m/s²) and roughness (suspension shake, m).</summary>
    public readonly struct SurfaceTraction
    {
        public readonly float Grip;
        public readonly float RollingDrag;
        public readonly float Roughness;
        /// <summary>Loose surfaces (dirt, gravel, grass, mud, sand) reward off-road tyres and throw spray.</summary>
        public readonly bool Loose;

        public SurfaceTraction(float grip, float rollingDrag, float roughness, bool loose)
        {
            Grip = grip;
            RollingDrag = rollingDrag;
            Roughness = roughness;
            Loose = loose;
        }
    }

    /// <summary>
    /// Tyre traction per surface, the same for the authority, the visuals and the tests. A wheel's friction is the
    /// surface's grip times the vehicle's tyres (off-road tyres grip better on loose ground, never above dry asphalt);
    /// braking and driving force are limited by that friction, so a car on a muddy shoulder stops later and
    /// pulls toward the side with less grip.
    /// </summary>
    public static class Surfaces
    {
        public const float Gravity = 9.81f;

        public static SurfaceTraction Of(SurfaceKind kind)
        {
            switch (kind)
            {
                case SurfaceKind.Asphalt: return new SurfaceTraction(1.0f, 0.25f, 0f, false);
                case SurfaceKind.Concrete: return new SurfaceTraction(0.95f, 0.25f, 0.002f, false);
                case SurfaceKind.Dirt: return new SurfaceTraction(0.72f, 0.7f, 0.012f, true);
                case SurfaceKind.Gravel: return new SurfaceTraction(0.68f, 0.8f, 0.016f, true);
                case SurfaceKind.Grass: return new SurfaceTraction(0.62f, 0.9f, 0.01f, true);
                case SurfaceKind.Mud: return new SurfaceTraction(0.42f, 2.2f, 0.018f, true);
                case SurfaceKind.Sand: return new SurfaceTraction(0.5f, 2.0f, 0.01f, true);
                case SurfaceKind.Wood: return new SurfaceTraction(0.8f, 0.35f, 0.006f, false);
                case SurfaceKind.Rock: return new SurfaceTraction(0.85f, 0.4f, 0.022f, false);
                case SurfaceKind.Water: return new SurfaceTraction(0.25f, 4f, 0.004f, true);
                default: return new SurfaceTraction(0.8f, 0.5f, 0.01f, false);
            }
        }

        /// <summary>Friction of one wheel of this vehicle on this surface (μ).</summary>
        public static float WheelGrip(SurfaceKind kind, VehicleStats vehicle)
        {
            var s = Of(kind);
            float grip = s.Loose ? s.Grip * (vehicle != null ? vehicle.OffRoadGrip : 1f) : s.Grip;
            return Math.Min(1f, grip);
        }

        /// <summary>Best deceleration a vehicle can brake at with this average wheel friction (m/s²): its brakes or its tyres.</summary>
        public static float BrakingLimit(float grip, VehicleStats vehicle) =>
            Math.Min(vehicle.Braking, grip * Gravity * 1.05f); // a touch over 1 g on dry asphalt (arcade-friendly)
    }
}
