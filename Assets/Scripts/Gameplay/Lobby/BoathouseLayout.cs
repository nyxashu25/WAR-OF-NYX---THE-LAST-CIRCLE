using UnityEngine;

namespace WarOfNyx.Gameplay.Lobby
{
    /// <summary>
    /// Shared measurements of the Tideglass Boathouse, the lobby's ferry boathouse on Nacre Basin. The editor builder
    /// bakes the room's light with exactly the lights the runtime stage creates, so both read them from here.
    /// Metres. Origin = the apron floor beside the slipway; +Z runs down the slipway, through the open doors and out
    /// onto the basin; +X toward the pier. An original layout (no real building is copied).
    /// </summary>
    public static class BoathouseLayout
    {
        // ---------------------------------------------------------------- room (inner faces of the walls)
        public const float MinX = -7f, MaxX = 7f, MinZ = -9f, MaxZ = 7f;
        public const float Eaves = 4.6f, Ridge = 7.0f, WallThickness = 0.25f;

        // ---------------------------------------------------------------- slipway channel: runs +Z under the doors into the basin
        public const float SlipMinX = 1.2f, SlipMaxX = 5.0f;
        public const float SlipHeadZ = -5f;
        public const float SlipHeadY = -0.3f;      // channel floor at its head
        public const float SlipSlope = 0.14f;      // drop per metre toward the basin
        public const float WaterY = -1.05f;        // tide level (inside and out)

        /// <summary>Height of the slipway floor at <paramref name="z"/>.</summary>
        public static float SlipFloorY(float z) => SlipHeadY - Mathf.Max(0f, z - SlipHeadZ) * SlipSlope;

        /// <summary>Where the slipway floor dips under the water.</summary>
        public static float WaterlineZ => SlipHeadZ + (SlipHeadY - WaterY) / SlipSlope;

        // ---------------------------------------------------------------- doorway in the back wall (roller shutter rolled up)
        public const float DoorMinX = 0.6f, DoorMaxX = 6.4f, DoorTop = 4.3f;

        // ---------------------------------------------------------------- pier (timber deck right of the slipway, out through the doorway)
        public const float PierMinX = 5.0f, PierMaxX = 6.4f, PierEndZ = 17f, PierDeckY = 0f;

        // ---------------------------------------------------------------- the operator and the lobby camera
        public static readonly Vector3 OperatorMark = new Vector3(0.45f, 0f, 0.1f);
        /// <summary>Facing the camera, turned a third of the way toward the doorway light (three-quarter view).</summary>
        public const float OperatorYaw = 148f;
        public static readonly Vector3 CameraPosition = new Vector3(-0.8f, 1.4f, -5.2f);
        public static readonly Vector3 CameraTarget = new Vector3(1.9f, 1.05f, 1.2f);
        public const float CameraFov = 34f;

        // ---------------------------------------------------------------- lights (the bake uses the same values)
        /// <summary>Cool dawn daylight through the doorway, low and a little from the right.</summary>
        public static readonly Vector3 DaylightEuler = new Vector3(18f, 191f, 0f);
        public static readonly Color DaylightColor = new Color(0.8f, 0.88f, 1.0f);
        public const float DaylightIntensity = 1.75f;

        /// <summary>The caged inspection lamp: hook on the truss, bulb at the end of its cable.</summary>
        public static readonly Vector3 LampHook = new Vector3(-0.8f, 4.48f, -0.9f);
        public const float LampCable = 2.15f;
        public static Vector3 LampBulb => LampHook + Vector3.down * LampCable;
        public static readonly Color LampColor = new Color(1.0f, 0.62f, 0.32f);
        public const float LampIntensity = 3.2f, LampRange = 6.5f;

        /// <summary>Sky seen through the doorway (radiance used for the baked bounce, and the sky material).</summary>
        public static readonly Color SkyRadiance = new Color(0.72f, 0.8f, 0.95f);

        /// <summary>Frosted skylights in the roof (centre of each panel; the bake treats them as soft sky emitters).</summary>
        public static readonly Vector3[] Skylights =
        {
            new Vector3(-3.6f, 0f, -3.2f), new Vector3(-3.6f, 0f, 2.6f), new Vector3(3.6f, 0f, -3.2f), new Vector3(3.6f, 0f, 2.6f),
        };

        /// <summary>Roof underside height at <paramref name="x"/> (gable: eaves at the walls, ridge in the middle).</summary>
        public static float RoofY(float x) => Mathf.Lerp(Eaves, Ridge, 1f - Mathf.Abs(x) / MaxX);

        /// <summary>Fluorescent work light over the bench (baked only: its pool of light is in the room's vertices).</summary>
        public static readonly Vector3 BenchLightA = new Vector3(-0.85f, 2.5f, 6.86f), BenchLightB = new Vector3(0.32f, 2.5f, 6.86f);
        public static readonly Color BenchLightColor = new Color(1f, 0.9f, 0.74f);

        // ---------------------------------------------------------------- reflection probe (box projected to the room)
        public static readonly Vector3 ProbeCenter = new Vector3(2.4f, 1.3f, -0.5f);
        public static readonly Bounds ProbeBox = new Bounds(new Vector3(0f, 2.2f, -1f), new Vector3(14f, 8.8f, 16f));

        // ---------------------------------------------------------------- animated dressing
        public static readonly Vector3 RingPost = new Vector3(5.2f, 0f, 7.7f);
        public static readonly Vector3 RingEye = new Vector3(5.04f, 0.62f, 7.7f);
        /// <summary>The red survey flag: in a weighted bucket on the pier-side apron, its cloth over the slipway (back-lit by the doors).</summary>
        public static readonly Vector3 FlagBase = new Vector3(5.28f, 0f, 3.1f);
        public const float FlagDirection = -1f;
        public static readonly Vector3 TideBoardBase = new Vector3(-1.35f, 0.25f, 6.985f);

        // ---------------------------------------------------------------- render layers
        /// <summary>The lobby operator: drawn by the lobby camera, left out of the reflection probe.</summary>
        public const int OperatorLayer = 30;
    }

    /// <summary>Material ids of the WarOfNyx/NyxBoathouse shader (uv2.x).</summary>
    public static class BoathouseSurface
    {
        public const float Concrete = 0f, Timber = 1f, Corrugated = 2f, Rust = 3f, Chrome = 4f, Enamel = 5f, Cloth = 6f,
            Rope = 7f, Rubber = 8f, Glass = 9f, Water = 10f, Brass = 11f, FarTerrain = 12f;

        /// <summary>Pattern variant: cloth that flutters in the wind (the survey flag).</summary>
        public const float Flutters = 1f;
    }
}
