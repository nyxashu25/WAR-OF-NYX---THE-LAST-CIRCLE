using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarOfNyx.Gameplay.Effects;
using WarOfNyx.Gameplay.Lobby;
using Debug = UnityEngine.Debug;
using L = WarOfNyx.Gameplay.Lobby.BoathouseLayout;
using S = WarOfNyx.Gameplay.Lobby.BoathouseSurface;

namespace WarOfNyx.EditorTools.Lobby
{
    /// <summary>
    /// Generates the Tideglass Boathouse (the lobby's 3-D room) into Assets/Generated: code-built meshes for the shell
    /// (apron, slipway, walls, roof and trusses, roller-shutter doorway, the basin and far shore) and the dressing
    /// (workbench, tide board, drums, crates, bollards with chrome shackles, chain hoist, survey flag, inspection lamp,
    /// mooring ring), a procedural roughness map, the materials, and two prefabs the lobby loads from Resources.
    ///
    /// Lighting is BAKED here, per vertex, by ray casting against the room: ambient occlusion and sky visibility,
    /// and bounce light from the bright doorway, from the patch of floor the low daylight reaches through the doors,
    /// and from the lamp's pool of light. The direct daylight and the lamp stay realtime (the operator needs them and
    /// the lamp swings), so the room costs one material and a handful of static batches at runtime.
    /// </summary>
    public static class BoathouseBuilder
    {
        public const int Version = 4;
        public const string GeneratedRoot = "Assets/Generated/Boathouse";
        public const string ResourcesRoot = "Assets/Generated/Resources/WarOfNyx/Boathouse";
        public const string ShellPrefabPath = ResourcesRoot + "/BoathouseShell.prefab";
        public const string DressingPrefabPath = ResourcesRoot + "/BoathouseDressing.prefab";

        // Bake tuning (indirect light multipliers; the shader adds _BakedStrength on top).
        // The project renders in gamma space: the room needs this much fill to read on screen (an art-directed bake,
        // not a physical one). Ambient stands in for the many bounces between the walls.
        private const float DoorBounce = 2.5f, SunBounce = 2.0f, LampBounce = 2.0f, SkylightBounce = 2.5f, BenchLight = 22f, Ambient = 0.9f;
        private const float AoRadius = 2.2f;
        private const int AoRays = 24, DoorSamples = 24, SunSamples = 48, LampSamples = 20;

        private sealed class Piece
        {
            public readonly string Name;
            public readonly MeshKit Kit = new MeshKit();
            public bool Dressing, Outlined, Occludes = true, Baked = true;
            public Vector3? Pivot; // moving parts: rebuilt around their pivot
            public Mesh Mesh;
            public Piece(string name, bool dressing) { Name = name; Dressing = dressing; }
        }

        [MenuItem("War of Nyx/Lobby/Build Tideglass Boathouse", priority = 40)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Debug.Log("[WarOfNyx] " + Build());
        }

        /// <summary>Builds and bakes everything; returns a one-line report.</summary>
        public static string Build()
        {
            var timer = Stopwatch.StartNew();
            // An empty scene for the bake's temporary colliders (nothing else may cast shadows or block rays). Opened
            // first so no scene change happens while the new meshes exist only in memory.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EnsureFolder(GeneratedRoot);
            EnsureFolder(ResourcesRoot);

            var pieces = new List<Piece>();
            BuildShell(pieces);
            BuildDressing(pieces);
            foreach (var p in pieces)
            {
                p.Mesh = p.Kit.ToMesh("Boathouse_" + p.Name);
                p.Mesh.RecalculateTangents(); // tangents along uv.x (ribs, planks, rope twist)
                // A single NaN vertex poisons the bounds and the renderer is culled everywhere: refuse it here.
                var b = p.Mesh.bounds;
                if (float.IsNaN(b.center.x + b.center.y + b.center.z) || float.IsInfinity(b.extents.x + b.extents.y + b.extents.z))
                    throw new InvalidOperationException($"Boathouse part '{p.Name}' has invalid geometry (NaN / infinite bounds).");
            }

            var bakeTimer = Stopwatch.StartNew();
            int rays = Bake(pieces);
            float bakeSeconds = (float)bakeTimer.Elapsed.TotalSeconds;

            // Moving parts are modelled in place, then re-centred on their pivot.
            foreach (var p in pieces)
                if (p.Pivot.HasValue)
                    Recentre(p.Mesh, p.Pivot.Value);

            var roughness = SaveRoughnessMap();
            var shader = Shader.Find("WarOfNyx/NyxBoathouse");
            if (shader == null)
                throw new InvalidOperationException("WarOfNyx/NyxBoathouse shader missing.");
            var plain = SaveMaterial(new Material(shader) { name = "Boathouse" }, roughness, outline: false, $"{GeneratedRoot}/Boathouse.mat");
            var props = SaveMaterial(new Material(shader) { name = "BoathouseProps" }, roughness, outline: true, $"{GeneratedRoot}/BoathouseProps.mat");
            var sky = SaveSky($"{GeneratedRoot}/BoathouseSky.mat");

            int vertices = 0;
            foreach (var p in pieces)
            {
                vertices += p.Mesh.vertexCount;
                SaveAsset(p.Mesh, $"{GeneratedRoot}/{p.Mesh.name}.asset");
            }
            SavePrefab(pieces, dressing: false, ShellPrefabPath, plain, props, sky);
            SavePrefab(pieces, dressing: true, DressingPrefabPath, plain, props, null);
            AssetDatabase.SaveAssets();
            return $"Tideglass Boathouse: {pieces.Count} parts, {vertices} vertices, light baked with {rays:N0} rays in {bakeSeconds:0.0} s " +
                   $"(total {timer.Elapsed.TotalSeconds:0.0} s).";
        }

        /// <summary>True when the generated prefabs exist and were made by this version of the builder.</summary>
        public static bool IsCurrent()
        {
            var shell = AssetDatabase.LoadAssetAtPath<GameObject>(ShellPrefabPath);
            var dressing = AssetDatabase.LoadAssetAtPath<GameObject>(DressingPrefabPath);
            return shell != null && dressing != null && shell.TryGetComponent<BoathouseRoom>(out var room) && room.builderVersion == Version;
        }

        // ================================================================== palette (linear vertex colours)

        private static readonly Color ConcreteCol = new Color(0.40f, 0.39f, 0.37f);
        private static readonly Color AlgaeCol = new Color(0.20f, 0.25f, 0.19f);
        private static readonly Color WallTimber = new Color(0.33f, 0.28f, 0.22f);
        private static readonly Color DarkTimber = new Color(0.22f, 0.16f, 0.11f);
        private static readonly Color DeckTimber = new Color(0.36f, 0.30f, 0.23f);
        private static readonly Color RoofPaint = new Color(0.24f, 0.33f, 0.35f);
        private static readonly Color SteelCol = new Color(0.32f, 0.32f, 0.34f);
        private static readonly Color ChromeCol = new Color(0.86f, 0.87f, 0.9f);
        private static readonly Color BrassCol = new Color(0.86f, 0.62f, 0.28f);
        private static readonly Color EnamelWhite = new Color(0.86f, 0.85f, 0.8f);
        private static readonly Color EnamelRed = new Color(0.72f, 0.07f, 0.05f);
        private static readonly Color EnamelBlack = new Color(0.04f, 0.04f, 0.045f);
        private static readonly Color EnamelBlue = new Color(0.08f, 0.2f, 0.38f);
        private static readonly Color EnamelYellow = new Color(0.85f, 0.6f, 0.08f);
        private static readonly Color FlagRed = new Color(0.86f, 0.05f, 0.03f);
        private static readonly Color RopeCol = new Color(0.55f, 0.45f, 0.3f);
        private static readonly Color RubberCol = new Color(0.05f, 0.05f, 0.055f);
        private static readonly Color WaterCol = new Color(0.035f, 0.08f, 0.085f);
        private static readonly Color ShoreFar = new Color(0.26f, 0.31f, 0.38f);
        private static readonly Color ShoreNear = new Color(0.16f, 0.2f, 0.2f);

        // ================================================================== geometry helpers

        /// <summary>
        /// A parametric patch at(s, t), s and t in 0..1, subdivided so cells are about <paramref name="cell"/> metres
        /// (fine enough for the per-vertex bake). Normals point toward <paramref name="facing"/>.
        /// </summary>
        private static void Patch(MeshKit k, Func<float, float, Vector3> at, float cell, Func<Vector3, Color> color,
            Func<Vector3, Vector2> uv, Vector3 facing)
        {
            float lenS = 0f, lenT = 0f;
            for (int i = 0; i < 4; i++)
            {
                float a = i / 3f;
                lenS = Mathf.Max(lenS, Vector3.Distance(at(0f, a), at(1f, a)));
                lenT = Mathf.Max(lenT, Vector3.Distance(at(a, 0f), at(a, 1f)));
            }
            int ns = Mathf.Clamp(Mathf.CeilToInt(lenS / cell), 1, 400);
            int nt = Mathf.Clamp(Mathf.CeilToInt(lenT / cell), 1, 400);
            var surf = new Vector4(k.Material, 1f, k.Outline, k.Pattern);
            int start = k.VertexCount;
            for (int j = 0; j <= nt; j++)
            for (int i = 0; i <= ns; i++)
            {
                float s = i / (float)ns, t = j / (float)nt;
                var p = at(s, t);
                var ds = at(Mathf.Min(1f, s + 0.01f), t) - at(Mathf.Max(0f, s - 0.01f), t);
                var dt = at(s, Mathf.Min(1f, t + 0.01f)) - at(s, Mathf.Max(0f, t - 0.01f));
                var n = Vector3.Cross(ds, dt);
                if (n.sqrMagnitude < 1e-12f)
                    n = facing;
                n.Normalize();
                if (Vector3.Dot(n, facing) < 0f)
                    n = -n;
                k.AddVertex(p, n, color(p), uv(p), surf);
            }
            for (int j = 0; j < nt; j++)
            for (int i = 0; i < ns; i++)
            {
                int a = start + j * (ns + 1) + i, b = a + 1, c = a + ns + 1, d = c + 1;
                k.AddTriangle(a, c, b);
                k.AddTriangle(b, c, d);
            }
        }

        /// <summary>Axis-aligned rectangle: corner <paramref name="o"/>, edges <paramref name="u"/> and <paramref name="v"/>.</summary>
        private static void Rect(MeshKit k, Vector3 o, Vector3 u, Vector3 v, float cell, Func<Vector3, Color> color, Func<Vector3, Vector2> uv, Vector3 facing) =>
            Patch(k, (s, t) => o + u * s + v * t, cell, color, uv, facing);

        private static Vector2 UvXZ(Vector3 p) => new Vector2(p.x, p.z);
        private static Vector2 UvXY(Vector3 p) => new Vector2(p.x, p.y);
        private static Vector2 UvZY(Vector3 p) => new Vector2(p.z, p.y);
        private static Func<Vector3, Color> Flat(Color c) => _ => c;

        /// <summary>A box from <paramref name="min"/> to <paramref name="max"/> with subdivided faces (bakes smoothly).</summary>
        private static void Slab(MeshKit k, Vector3 min, Vector3 max, float cell, Func<Vector3, Color> color, bool bottom = false)
        {
            var d = max - min;
            Rect(k, new Vector3(min.x, max.y, min.z), new Vector3(d.x, 0, 0), new Vector3(0, 0, d.z), cell, color, UvXZ, Vector3.up);
            if (bottom)
                Rect(k, min, new Vector3(d.x, 0, 0), new Vector3(0, 0, d.z), cell, color, UvXZ, Vector3.down);
            Rect(k, min, new Vector3(d.x, 0, 0), new Vector3(0, d.y, 0), cell, color, UvXY, Vector3.back);
            Rect(k, new Vector3(min.x, min.y, max.z), new Vector3(d.x, 0, 0), new Vector3(0, d.y, 0), cell, color, UvXY, Vector3.forward);
            Rect(k, min, new Vector3(0, 0, d.z), new Vector3(0, d.y, 0), cell, color, UvZY, Vector3.left);
            Rect(k, new Vector3(max.x, min.y, min.z), new Vector3(0, 0, d.z), new Vector3(0, d.y, 0), cell, color, UvZY, Vector3.right);
        }

        /// <summary>A beam between two points (square section <paramref name="w"/> x <paramref name="h"/>, h along <paramref name="up"/>).</summary>
        private static void Beam(MeshKit k, Vector3 a, Vector3 b, float w, float h, Color color, Vector3? up = null)
        {
            var dir = b - a;
            var rot = Quaternion.LookRotation(dir.normalized, up ?? Vector3.up);
            k.Box(new Vector3(w, h, dir.magnitude), color, Matrix4x4.TRS((a + b) * 0.5f, rot, Vector3.one));
        }

        /// <summary>Upright cylinder (optionally open at the top), centre of the base at <paramref name="b"/>.</summary>
        private static void Cylinder(MeshKit k, Vector3 b, float radius, float height, Color color, int sides = 16, bool capTop = true)
        {
            var rings = new List<Ring> { new Ring(0f, radius, radius), new Ring(height, radius, radius) };
            k.Loft(rings, sides, color, MeshKit.At(b), capBottom: false, capTop: capTop);
        }

        /// <summary>Torus with a colour per angle (life ring segments), axis = <paramref name="axis"/>.</summary>
        private static void Torus(MeshKit k, Vector3 centre, Quaternion rotation, float major, float minor, Func<float, Color> color, int segments = 32, int sides = 10)
        {
            var p = new Vector3[segments + 1, sides];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var c = new Vector3(Mathf.Sin(a) * major, 0f, Mathf.Cos(a) * major);
                var outward = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                for (int j = 0; j < sides; j++)
                {
                    float b = j * Mathf.PI * 2f / sides;
                    p[i, j] = c + outward * (Mathf.Cos(b) * minor) + Vector3.up * (Mathf.Sin(b) * minor);
                }
            }
            k.Grid(p, (r, _) => color(r / (float)segments * 360f), wrap: true, Matrix4x4.TRS(centre, rotation, Vector3.one), flip: true);
        }

        private static float Hash(float x, float y) => Mathf.Abs(Mathf.Sin(x * 127.1f + y * 311.7f) * 43758.5453f) % 1f;

        private static float ValueNoise(float x, float y)
        {
            float ix = Mathf.Floor(x), iy = Mathf.Floor(y), fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            return Mathf.Lerp(Mathf.Lerp(Hash(ix, iy), Hash(ix + 1, iy), fx), Mathf.Lerp(Hash(ix, iy + 1), Hash(ix + 1, iy + 1), fx), fy);
        }

        private static Color Vary(Color c, Vector3 p, float amount, float scale = 0.6f)
        {
            float n = ValueNoise(p.x * scale + p.y * 0.37f, p.z * scale - p.y * 0.21f) - 0.5f;
            return new Color(c.r * (1f + n * amount), c.g * (1f + n * amount), c.b * (1f + n * amount), 1f);
        }

        // ================================================================== shell

        private static void BuildShell(List<Piece> pieces)
        {
            // --- apron floors (concrete), around the slipway
            var floor = new Piece("Floor", false);
            floor.Kit.Use(S.Concrete);
            Func<Vector3, Color> concrete = p => Vary(ConcreteCol, p, 0.25f);
            Rect(floor.Kit, new Vector3(L.MinX, 0, L.MinZ), new Vector3(L.SlipMinX - L.MinX, 0, 0), new Vector3(0, 0, L.MaxZ + L.WallThickness - L.MinZ), 0.3f, concrete, UvXZ, Vector3.up);
            Rect(floor.Kit, new Vector3(L.SlipMinX, 0, L.MinZ), new Vector3(L.SlipMaxX - L.SlipMinX, 0, 0), new Vector3(0, 0, L.SlipHeadZ - L.MinZ), 0.3f, concrete, UvXZ, Vector3.up);
            Rect(floor.Kit, new Vector3(L.SlipMaxX, 0, L.MinZ), new Vector3(L.MaxX - L.SlipMaxX, 0, 0), new Vector3(0, 0, L.MaxZ + L.WallThickness - L.MinZ), 0.3f, concrete, UvXZ, Vector3.up);
            // Edge kerbs of the slipway: the apron's vertical faces down to the sloping channel floor.
            float zEnd = L.MaxZ + L.WallThickness;
            Func<Vector3, Color> kerb = p => Color.Lerp(Vary(ConcreteCol * 0.85f, p, 0.3f), AlgaeCol, Mathf.Clamp01((0.15f - p.y) / 0.9f));
            Patch(floor.Kit, (s, t) => { float z = Mathf.Lerp(L.SlipHeadZ, zEnd, s); return new Vector3(L.SlipMinX, Mathf.Lerp(0f, L.SlipFloorY(z), t), z); }, 0.3f, kerb, UvZY, Vector3.right);
            Patch(floor.Kit, (s, t) => { float z = Mathf.Lerp(L.SlipHeadZ, zEnd, s); return new Vector3(L.SlipMaxX, Mathf.Lerp(0f, L.SlipFloorY(z), t), z); }, 0.3f, kerb, UvZY, Vector3.left);
            Rect(floor.Kit, new Vector3(L.SlipMinX, L.SlipHeadY, L.SlipHeadZ), new Vector3(L.SlipMaxX - L.SlipMinX, 0, 0), new Vector3(0, -L.SlipHeadY, 0), 0.3f, kerb, UvXY, Vector3.forward);
            // Painted steel nosing along the kerb tops: yellow and black safety bands every 30 cm.
            floor.Kit.Use(S.Enamel);
            foreach (float x in new[] { L.SlipMinX - 0.045f, L.SlipMaxX + 0.045f })
            {
                int band = 0;
                for (float z = L.SlipHeadZ; z < zEnd - 0.01f; z += 0.3f, band++)
                    floor.Kit.Box(new Vector3(0.09f, 0.022f, Mathf.Min(0.3f, zEnd - z)), band % 2 == 0 ? EnamelYellow : EnamelBlack,
                        MeshKit.At(new Vector3(x, 0.011f, z + Mathf.Min(0.3f, zEnd - z) * 0.5f)));
            }
            pieces.Add(floor);

            // --- the slipway channel floor (wet, weed toward the water) and its rails
            var slip = new Piece("Slipway", false);
            slip.Kit.Use(S.Concrete);
            float slipEnd = L.WaterlineZ + 1.2f;
            Patch(slip.Kit, (s, t) => { float z = Mathf.Lerp(L.SlipHeadZ, slipEnd, t); return new Vector3(Mathf.Lerp(L.SlipMinX, L.SlipMaxX, s), L.SlipFloorY(z), z); }, 0.25f,
                p => Color.Lerp(Vary(ConcreteCol * 0.8f, p, 0.3f), AlgaeCol, Mathf.Clamp01((L.SlipHeadY - 0.2f - p.y) / 0.6f)), UvXZ, Vector3.up);
            slip.Kit.Use(S.Rust);
            foreach (float x in new[] { 2.15f, 4.05f })
                for (float z = L.SlipHeadZ + 0.1f; z < slipEnd; z += 1.5f)
                {
                    float z1 = Mathf.Min(slipEnd, z + 1.5f);
                    Beam(slip.Kit, new Vector3(x, L.SlipFloorY(z) + 0.05f, z), new Vector3(x, L.SlipFloorY(z1) + 0.05f, z1), 0.07f, 0.1f, SteelCol);
                }
            pieces.Add(slip);

            // --- walls: timber boarding over a concrete plinth; the doorway in the back wall
            var walls = new Piece("Walls", false);
            const float plinth = 0.55f;
            Func<Vector3, Color> boards = p => Vary(WallTimber, p, 0.3f, 1.3f) * Mathf.Lerp(0.72f, 1f, Mathf.Clamp01((p.y - plinth) / 1.2f));
            Func<Vector3, Color> plinthCol = p => Vary(ConcreteCol * 0.8f, p, 0.25f);
            // Left (x = MinX) and right (x = MaxX).
            foreach (float side in new[] { -1f, 1f })
            {
                float x = side < 0 ? L.MinX : L.MaxX;
                var facing = side < 0 ? Vector3.right : Vector3.left;
                walls.Kit.Use(S.Concrete);
                Rect(walls.Kit, new Vector3(x, 0, L.MinZ), new Vector3(0, 0, L.MaxZ - L.MinZ), new Vector3(0, plinth, 0), 0.35f, plinthCol, UvZY, facing);
                walls.Kit.Use(S.Timber);
                Rect(walls.Kit, new Vector3(x, plinth, L.MinZ), new Vector3(0, 0, L.MaxZ - L.MinZ), new Vector3(0, L.Eaves - plinth, 0), 0.35f, boards, UvZY, facing);
            }
            // Front wall (behind the camera; seen in reflections) with its gable.
            walls.Kit.Use(S.Concrete);
            Rect(walls.Kit, new Vector3(L.MinX, 0, L.MinZ), new Vector3(L.MaxX - L.MinX, 0, 0), new Vector3(0, plinth, 0), 0.4f, plinthCol, UvXY, Vector3.forward);
            walls.Kit.Use(S.Timber);
            Rect(walls.Kit, new Vector3(L.MinX, plinth, L.MinZ), new Vector3(L.MaxX - L.MinX, 0, 0), new Vector3(0, L.Eaves - plinth, 0), 0.4f, boards, UvXY, Vector3.forward);
            Gable(walls.Kit, L.MinZ, Vector3.forward, boards);
            // Back wall: left of the doorway, right of it, the lintel band above, the gable; jambs and lintel soffit.
            walls.Kit.Use(S.Concrete);
            Rect(walls.Kit, new Vector3(L.MinX, 0, L.MaxZ), new Vector3(L.DoorMinX - L.MinX, 0, 0), new Vector3(0, plinth, 0), 0.35f, plinthCol, UvXY, Vector3.back);
            Rect(walls.Kit, new Vector3(L.DoorMaxX, 0, L.MaxZ), new Vector3(L.MaxX - L.DoorMaxX, 0, 0), new Vector3(0, plinth, 0), 0.35f, plinthCol, UvXY, Vector3.back);
            walls.Kit.Use(S.Timber);
            Rect(walls.Kit, new Vector3(L.MinX, plinth, L.MaxZ), new Vector3(L.DoorMinX - L.MinX, 0, 0), new Vector3(0, L.Eaves - plinth, 0), 0.35f, boards, UvXY, Vector3.back);
            Rect(walls.Kit, new Vector3(L.DoorMaxX, plinth, L.MaxZ), new Vector3(L.MaxX - L.DoorMaxX, 0, 0), new Vector3(0, L.Eaves - plinth, 0), 0.35f, boards, UvXY, Vector3.back);
            Rect(walls.Kit, new Vector3(L.DoorMinX, L.DoorTop, L.MaxZ), new Vector3(L.DoorMaxX - L.DoorMinX, 0, 0), new Vector3(0, L.Eaves - L.DoorTop, 0), 0.35f, boards, UvXY, Vector3.back);
            Gable(walls.Kit, L.MaxZ, Vector3.back, boards);
            walls.Kit.Use(S.Rust);
            Rect(walls.Kit, new Vector3(L.DoorMinX, 0, L.MaxZ), new Vector3(0, 0, L.WallThickness), new Vector3(0, L.DoorTop, 0), 0.3f, Flat(SteelCol), UvZY, Vector3.right);
            Rect(walls.Kit, new Vector3(L.DoorMaxX, 0, L.MaxZ), new Vector3(0, 0, L.WallThickness), new Vector3(0, L.DoorTop, 0), 0.3f, Flat(SteelCol), UvZY, Vector3.left);
            Rect(walls.Kit, new Vector3(L.DoorMinX, L.DoorTop, L.MaxZ), new Vector3(L.DoorMaxX - L.DoorMinX, 0, 0), new Vector3(0, 0, L.WallThickness), 0.3f, Flat(SteelCol), UvXZ, Vector3.down);
            pieces.Add(walls);

            // --- roof: corrugated sheet under two slopes, king-post trusses every 3 m, purlins and ridge beam
            var roof = new Piece("Roof", false);
            roof.Kit.Use(S.Corrugated);
            Func<Vector3, Color> sheet = p => Vary(RoofPaint, p, 0.2f, 0.4f);
            float zA = L.MinZ - 0.3f, zB = L.MaxZ + L.WallThickness + 0.3f;
            Patch(roof.Kit, (s, t) => new Vector3(Mathf.Lerp(L.MinX - 0.2f, 0f, t), Mathf.Lerp(L.Eaves - 0.04f, L.Ridge, t), Mathf.Lerp(zA, zB, s)), 0.5f, sheet,
                p => new Vector2(p.z, p.y * 1.25f + p.x * 0.6f), new Vector3(0.3f, -1f, 0f));
            Patch(roof.Kit, (s, t) => new Vector3(Mathf.Lerp(L.MaxX + 0.2f, 0f, t), Mathf.Lerp(L.Eaves - 0.04f, L.Ridge, t), Mathf.Lerp(zA, zB, s)), 0.5f, sheet,
                p => new Vector2(p.z, p.y * 1.25f - p.x * 0.6f), new Vector3(-0.3f, -1f, 0f));
            pieces.Add(roof);

            // Frosted skylights set into both slopes: soft top light (baked as sky emitters, glowing panels).
            var skylights = new Piece("Skylights", false) { Occludes = false };
            skylights.Kit.Use(S.Glass);
            foreach (var c in L.Skylights)
            {
                float side = Mathf.Sign(c.x);
                Patch(skylights.Kit, (s, t) =>
                {
                    float x = c.x + (s - 0.5f) * 1.3f * side;
                    return new Vector3(x, L.RoofY(x) - 0.035f, c.z + (t - 0.5f) * 2.4f);
                }, 0.4f, Flat(MeshKit.Glow(new Color(0.72f, 0.8f, 0.9f), 0.55f)), UvXZ, new Vector3(-0.3f * side, -1f, 0f));
            }
            pieces.Add(skylights);

            var trusses = new Piece("Trusses", false);
            trusses.Kit.Use(S.Timber);
            float rafterDrop = 0.16f;
            for (float z = L.MinZ + 1.5f; z < L.MaxZ; z += 3f)
            {
                var tieL = new Vector3(L.MinX, L.Eaves, z);
                var tieR = new Vector3(L.MaxX, L.Eaves, z);
                Beam(trusses.Kit, tieL, tieR, 0.16f, 0.26f, DarkTimber);
                var ridge = new Vector3(0f, L.Ridge - rafterDrop, z);
                Beam(trusses.Kit, new Vector3(L.MinX, L.Eaves - 0.02f, z), ridge, 0.15f, 0.22f, DarkTimber);
                Beam(trusses.Kit, new Vector3(L.MaxX, L.Eaves - 0.02f, z), ridge, 0.15f, 0.22f, DarkTimber);
                Beam(trusses.Kit, new Vector3(0f, L.Eaves, z), ridge, 0.16f, 0.16f, DarkTimber);
                Beam(trusses.Kit, new Vector3(0f, L.Eaves + 0.25f, z), new Vector3(-3.3f, Mathf.Lerp(L.Eaves, L.Ridge, 3.7f / 7f) - rafterDrop, z), 0.12f, 0.14f, DarkTimber);
                Beam(trusses.Kit, new Vector3(0f, L.Eaves + 0.25f, z), new Vector3(3.3f, Mathf.Lerp(L.Eaves, L.Ridge, 3.7f / 7f) - rafterDrop, z), 0.12f, 0.14f, DarkTimber);
                // Steel straps at the joints.
                trusses.Kit.Use(S.Rust);
                trusses.Kit.Box(new Vector3(0.22f, 0.3f, 0.18f), SteelCol, MeshKit.At(new Vector3(0f, L.Eaves, z)));
                trusses.Kit.Use(S.Timber);
            }
            foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = side * L.MaxX * (1f - f);
                    float y = Mathf.Lerp(L.Eaves, L.Ridge, f) - 0.2f;
                    Beam(trusses.Kit, new Vector3(x, y, L.MinZ), new Vector3(x, y, L.MaxZ), 0.12f, 0.16f, DarkTimber, new Vector3(-side * 0.33f, 1f, 0f));
                }
            Beam(trusses.Kit, new Vector3(0f, L.Ridge - 0.22f, L.MinZ), new Vector3(0f, L.Ridge - 0.22f, L.MaxZ), 0.14f, 0.2f, DarkTimber);
            pieces.Add(trusses);

            // --- roller shutter rolled up above the doorway (drum, brackets, bottom rail with a chrome latch)
            var shutter = new Piece("Shutter", false) { Outlined = true };
            shutter.Kit.Use(S.Corrugated);
            var drumRings = new List<Ring> { new Ring(0f, 0.26f, 0.26f), new Ring(L.DoorMaxX - L.DoorMinX + 0.3f, 0.26f, 0.26f) };
            shutter.Kit.Loft(drumRings, 18, RoofPaint * 0.8f, Matrix4x4.TRS(new Vector3(L.DoorMinX - 0.15f, L.DoorTop + 0.32f, L.MaxZ - 0.3f), Quaternion.Euler(0, 0, -90f), Vector3.one));
            shutter.Kit.Use(S.Rust);
            foreach (float x in new[] { L.DoorMinX - 0.2f, L.DoorMaxX + 0.2f })
                shutter.Kit.Box(new Vector3(0.06f, 0.7f, 0.42f), SteelCol, MeshKit.At(new Vector3(x, L.DoorTop + 0.3f, L.MaxZ - 0.22f)));
            shutter.Kit.Use(S.Enamel);
            shutter.Kit.Box(new Vector3(L.DoorMaxX - L.DoorMinX, 0.09f, 0.07f), EnamelYellow, MeshKit.At(new Vector3((L.DoorMinX + L.DoorMaxX) * 0.5f, L.DoorTop + 0.02f, L.MaxZ - 0.3f)));
            shutter.Kit.Use(S.Chrome);
            shutter.Kit.RoundBox(new Vector3(0.22f, 0.06f, 0.05f), 0.015f, ChromeCol, MeshKit.At(new Vector3(2.2f, L.DoorTop - 0.04f, L.MaxZ - 0.33f)));
            shutter.Kit.RoundBox(new Vector3(0.22f, 0.06f, 0.05f), 0.015f, ChromeCol, MeshKit.At(new Vector3(4.6f, L.DoorTop - 0.04f, L.MaxZ - 0.33f)));
            pieces.Add(shutter);

            // --- outside: quay to the left of the channel, timber pier on piles to the right
            var outside = new Piece("Outside", false);
            outside.Kit.Use(S.Concrete);
            float quayEnd = L.MaxZ + 4.5f;
            Rect(outside.Kit, new Vector3(-14f, 0, zEnd), new Vector3(14f + L.SlipMinX, 0, 0), new Vector3(0, 0, quayEnd - zEnd), 0.5f, concrete, UvXZ, Vector3.up);
            Rect(outside.Kit, new Vector3(L.SlipMinX, L.WaterY - 0.6f, zEnd), new Vector3(0, 0, quayEnd - zEnd), new Vector3(0, -L.WaterY + 0.6f, 0), 0.4f, kerb, UvZY, Vector3.right);
            Rect(outside.Kit, new Vector3(-14f, L.WaterY - 0.6f, quayEnd), new Vector3(14f + L.SlipMinX, 0, 0), new Vector3(0, -L.WaterY + 0.6f, 0), 0.5f, kerb, UvXY, Vector3.forward);
            outside.Kit.Use(S.Timber, 1f);
            Func<Vector3, Color> deck = p => Vary(DeckTimber, p, 0.3f, 1.6f);
            Rect(outside.Kit, new Vector3(L.PierMinX, L.PierDeckY, zEnd), new Vector3(L.PierMaxX - L.PierMinX, 0, 0), new Vector3(0, 0, L.PierEndZ - zEnd), 0.3f, deck,
                p => new Vector2(p.z, p.x), Vector3.up);
            outside.Kit.Use(S.Timber);
            Beam(outside.Kit, new Vector3(L.PierMinX, L.PierDeckY - 0.12f, zEnd), new Vector3(L.PierMinX, L.PierDeckY - 0.12f, L.PierEndZ), 0.1f, 0.22f, DarkTimber);
            Beam(outside.Kit, new Vector3(L.PierMaxX, L.PierDeckY - 0.12f, zEnd), new Vector3(L.PierMaxX, L.PierDeckY - 0.12f, L.PierEndZ), 0.1f, 0.22f, DarkTimber);
            for (float z = zEnd + 1.2f; z < L.PierEndZ; z += 2.6f)
                foreach (float x in new[] { L.PierMinX + 0.08f, L.PierMaxX - 0.08f })
                    Cylinder(outside.Kit, new Vector3(x, L.WaterY - 1.5f, z), 0.13f, 1.5f - L.WaterY + 0.35f, DarkTimber * 0.9f, 10);
            pieces.Add(outside);

            // --- water: inside the slipway and the open basin
            var water = new Piece("Water", false) { Occludes = false };
            water.Kit.Use(S.Water);
            Rect(water.Kit, new Vector3(L.SlipMinX, L.WaterY, L.WaterlineZ - 0.3f), new Vector3(L.SlipMaxX - L.SlipMinX, 0, 0), new Vector3(0, 0, zEnd - L.WaterlineZ + 0.3f), 0.3f,
                Flat(WaterCol), UvXZ, Vector3.up);
            pieces.Add(water);
            var basin = new Piece("Basin", false) { Occludes = false, Baked = false };
            basin.Kit.Use(S.Water);
            Patch(basin.Kit, (s, t) => new Vector3(Mathf.Lerp(-260f, 260f, s), L.WaterY, Mathf.Lerp(zEnd, 620f, t * t)), 16f, Flat(WaterCol), UvXZ, Vector3.up);
            pieces.Add(basin);

            // --- the far shore of Nacre Basin: a long ridge, a nearer headland, a channel marker
            var shore = new Piece("Shore", false) { Occludes = false, Baked = false };
            shore.Kit.Use(S.FarTerrain); // flat, matte; the haze colours it
            Patch(shore.Kit, (s, t) =>
            {
                float x = Mathf.Lerp(-420f, 420f, s);
                float h = 7f + ValueNoise(x * 0.012f, 1.3f) * 22f + ValueNoise(x * 0.05f, 4.1f) * 6f;
                return new Vector3(x, Mathf.Lerp(L.WaterY - 1f, L.WaterY + h, t), 330f + Mathf.Sin(x * 0.004f) * 40f);
            }, 12f, Flat(ShoreFar), UvXY, Vector3.back);
            Patch(shore.Kit, (s, t) =>
            {
                float x = Mathf.Lerp(30f, 170f, s);
                float edge = Mathf.Max(0f, Mathf.Sin(s * Mathf.PI)); // sin(pi) is a hair below zero: no NaN from Pow
                float h = (3f + ValueNoise(x * 0.05f, 7.7f) * 8f) * Mathf.Pow(edge, 0.4f);
                return new Vector3(x, Mathf.Lerp(L.WaterY - 1f, L.WaterY + h, t), 118f + s * 30f);
            }, 6f, Flat(ShoreNear), UvXY, Vector3.back);
            pieces.Add(shore);

            var marker = new Piece("ChannelMarker", false) { Occludes = false, Baked = false, Outlined = true };
            marker.Kit.Use(S.Enamel);
            var post = new Vector3(9.5f, L.WaterY - 0.2f, 31f);
            for (int i = 0; i < 6; i++)
                Cylinder(marker.Kit, post + Vector3.up * (i * 0.5f), 0.16f, 0.5f, i % 2 == 0 ? EnamelRed : EnamelWhite, 12);
            marker.Kit.Ellipsoid(new Vector3(0.28f, 0.28f, 0.28f), 6, 10, EnamelRed, MeshKit.At(post + Vector3.up * 3.3f));
            pieces.Add(marker);
        }

        /// <summary>Gable triangle above the eaves on a wall at <paramref name="z"/>.</summary>
        private static void Gable(MeshKit k, float z, Vector3 facing, Func<Vector3, Color> color)
        {
            Patch(k, (s, t) =>
            {
                float x = Mathf.Lerp(L.MinX, L.MaxX, s);
                float h = (L.Ridge - L.Eaves) * (1f - Mathf.Abs(x) / L.MaxX);
                return new Vector3(x, L.Eaves + h * t, z);
            }, 0.45f, color, UvXY, facing);
        }

        // ================================================================== dressing

        private static void BuildDressing(List<Piece> pieces)
        {
            // --- workbench on the back wall, left of the doorway, with a tool board
            var bench = new Piece("Workbench", true) { Outlined = true };
            var k = bench.Kit;
            // Between the tide board and the doorway: in view beside the operator, lit by its work light.
            float bx0 = -0.95f, bx1 = 0.42f, bz = 6.52f, top = 0.92f;
            k.Use(S.Timber);
            k.Box(new Vector3(bx1 - bx0, 0.07f, 0.82f), DeckTimber * 1.1f, MeshKit.At(new Vector3((bx0 + bx1) * 0.5f, top - 0.035f, bz)));
            k.Box(new Vector3(bx1 - bx0 - 0.1f, 0.04f, 0.7f), DarkTimber, MeshKit.At(new Vector3((bx0 + bx1) * 0.5f, 0.26f, bz)));
            foreach (float x in new[] { bx0 + 0.08f, bx1 - 0.08f })
                foreach (float z in new[] { bz - 0.34f, bz + 0.34f })
                    k.Box(new Vector3(0.08f, top - 0.07f, 0.08f), DarkTimber, MeshKit.At(new Vector3(x, (top - 0.07f) * 0.5f, z)));
            k.Box(new Vector3(bx1 - bx0 + 0.2f, 1.05f, 0.03f), WallTimber * 0.85f, MeshKit.At(new Vector3((bx0 + bx1) * 0.5f, 1.85f, L.MaxZ - 0.02f)));
            k.Use(S.Rust);
            k.Box(new Vector3(0.18f, 0.12f, 0.16f), SteelCol, MeshKit.At(new Vector3(bx1 - 0.25f, top + 0.06f, bz - 0.28f)));
            k.Box(new Vector3(0.05f, 0.05f, 0.24f), SteelCol, MeshKit.At(new Vector3(bx1 - 0.25f, top + 0.1f, bz - 0.42f)));
            k.Use(S.Enamel);
            k.RoundBox(new Vector3(0.5f, 0.22f, 0.24f), 0.02f, EnamelRed, MeshKit.At(new Vector3(bx0 + 0.6f, top + 0.11f, bz - 0.05f)));
            k.Use(S.Chrome);
            k.RoundBox(new Vector3(0.16f, 0.02f, 0.03f), 0.008f, ChromeCol, MeshKit.At(new Vector3(bx0 + 0.6f, top + 0.235f, bz - 0.05f)));
            k.Use(S.Enamel);
            Cylinder(k, new Vector3(bx0 + 0.12f, top, bz + 0.12f), 0.075f, 0.24f, new Color(0.1f, 0.32f, 0.16f), 12);
            // Tools on the board: spanners (chrome) and a hammer (rust head, timber handle).
            for (int i = 0; i < 5; i++)
            {
                k.Use(S.Chrome);
                float x = bx0 + 0.35f + i * 0.16f;
                k.RoundBox(new Vector3(0.025f, 0.26f - i * 0.02f, 0.012f), 0.006f, ChromeCol, MeshKit.At(new Vector3(x, 1.95f, L.MaxZ - 0.045f)));
            }
            k.Use(S.Timber);
            k.Box(new Vector3(0.03f, 0.32f, 0.03f), DeckTimber, MeshKit.At(new Vector3(bx0 + 1.15f, 1.9f, L.MaxZ - 0.05f)));
            k.Use(S.Rust);
            k.Box(new Vector3(0.12f, 0.05f, 0.05f), SteelCol, MeshKit.At(new Vector3(bx0 + 1.15f, 2.07f, L.MaxZ - 0.05f)));
            // Fluorescent work light above the board: enamel housing, a glowing tube (its light is baked).
            var la = L.BenchLightA;
            var lb = L.BenchLightB;
            k.Use(S.Enamel);
            k.RoundBox(new Vector3(lb.x - la.x + 0.12f, 0.07f, 0.12f), 0.02f, EnamelWhite * 0.9f, MeshKit.At((la + lb) * 0.5f + new Vector3(0f, 0.045f, 0.03f)));
            k.Use(S.Glass);
            k.Tube(new List<Vector3> { la + new Vector3(-0.02f, 0f, 0f), lb + new Vector3(0.02f, 0f, 0f) }, 0.018f, MeshKit.Glow(L.BenchLightColor, 1f), Matrix4x4.identity, 8);
            pieces.Add(bench);

            // --- tide board: enamel gauge, 0-3 m, ticks every 0.1 m, red band every metre, chrome screws
            var tide = new Piece("TideBoard", true) { Outlined = true };
            k = tide.Kit;
            var tb = L.TideBoardBase;
            const float boardW = 0.32f, boardH = 3.2f;
            k.Use(S.Enamel);
            k.Box(new Vector3(boardW, boardH, 0.025f), EnamelWhite, MeshKit.At(tb + new Vector3(0f, boardH * 0.5f, 0f)));
            float face = tb.z - 0.0135f;
            for (int i = 0; i <= 30; i++)
            {
                float y = tb.y + 0.05f + i * 0.1f;
                bool metre = i % 10 == 0, half = i % 5 == 0;
                float w = metre ? boardW * 0.86f : half ? boardW * 0.55f : boardW * 0.3f;
                var col = metre ? EnamelRed : EnamelBlack;
                k.Dash(new Vector3(tb.x - boardW * 0.43f, y, face), new Vector3(tb.x - boardW * 0.43f + w, y, face), Vector3.back, metre ? 0.05f : 0.014f, col, Matrix4x4.identity);
            }
            k.Use(S.Chrome);
            foreach (float y in new[] { 0.08f, boardH - 0.08f })
                foreach (float x in new[] { -0.12f, 0.12f })
                    k.Disc(0.012f, 0.012f, 8, ChromeCol, MeshKit.At(tb + new Vector3(x, y, -0.0145f), new Vector3(0f, 180f, 0f)));
            pieces.Add(tide);

            // --- life ring on the left wall
            var ring = new Piece("LifeRing", true) { Outlined = true };
            ring.Kit.Use(S.Enamel);
            Torus(ring.Kit, new Vector3(L.MinX + 0.09f, 1.85f, 2.6f), Quaternion.Euler(0f, 0f, 90f), 0.32f, 0.075f, a => ((int)(a / 45f)) % 2 == 0 ? EnamelRed : EnamelWhite);
            ring.Kit.Use(S.Rope);
            Torus(ring.Kit, new Vector3(L.MinX + 0.09f, 1.85f, 2.6f), Quaternion.Euler(0f, 0f, 90f), 0.4f, 0.012f, _ => RopeCol, 28, 6);
            ring.Kit.Use(S.Rust);
            ring.Kit.Box(new Vector3(0.06f, 0.1f, 0.06f), SteelCol, MeshKit.At(new Vector3(L.MinX + 0.03f, 2.26f, 2.6f)));
            pieces.Add(ring);

            // --- drums and crates in the corners
            var store = new Piece("Store", true) { Outlined = true };
            k = store.Kit;
            var drums = new[] { new Vector3(-6.3f, 0f, 5.9f), new Vector3(-5.65f, 0f, 6.25f), new Vector3(-6.35f, 0f, 5.2f) };
            foreach (var d in drums)
            {
                k.Use(S.Enamel);
                Cylinder(k, d, 0.29f, 0.88f, EnamelBlue, 18);
                k.Use(S.Rust);
                Torus(k, d + Vector3.up * 0.3f, Quaternion.identity, 0.295f, 0.018f, _ => SteelCol, 24, 6);
                Torus(k, d + Vector3.up * 0.6f, Quaternion.identity, 0.295f, 0.018f, _ => SteelCol, 24, 6);
                Torus(k, d + Vector3.up * 0.87f, Quaternion.identity, 0.28f, 0.02f, _ => SteelCol, 24, 6);
            }
            k.Use(S.Timber);
            var crates = new[] { (new Vector3(-6.05f, 0.35f, -1.6f), 0f), (new Vector3(-6.1f, 0.35f, -0.75f), 4f), (new Vector3(-6.0f, 1.05f, -1.2f), -7f) };
            foreach (var (c, yaw) in crates)
            {
                var m = Matrix4x4.TRS(c, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
                k.Box(new Vector3(0.8f, 0.7f, 0.7f), DeckTimber * 0.95f, m);
                foreach (float y in new[] { -0.3f, 0.3f })
                    k.Box(new Vector3(0.82f, 0.08f, 0.72f), DarkTimber, m * Matrix4x4.Translate(new Vector3(0f, y, 0f)));
            }
            // A coil of mooring rope behind the operator.
            k.Use(S.Rope);
            for (int i = 0; i < 4; i++)
                Torus(k, new Vector3(-0.55f, 0.03f + i * 0.045f, 2.7f), Quaternion.identity, 0.28f - i * 0.012f, 0.022f, _ => RopeCol, 26, 6);
            pieces.Add(store);

            // --- bollards on the slipway edge: rusted steel with polished chrome shackles (rough rust beside a mirror finish)
            var bollards = new Piece("Bollards", true) { Outlined = true };
            k = bollards.Kit;
            foreach (var b in new[] { new Vector3(0.95f, 0f, 2.35f), new Vector3(0.95f, 0f, -3.1f) })
            {
                k.Use(S.Rust);
                k.Box(new Vector3(0.34f, 0.04f, 0.34f), SteelCol, MeshKit.At(b + Vector3.up * 0.02f));
                Cylinder(k, b + Vector3.up * 0.04f, 0.115f, 0.36f, SteelCol, 14);
                k.Ellipsoid(new Vector3(0.16f, 0.06f, 0.16f), 5, 14, SteelCol, MeshKit.At(b + Vector3.up * 0.42f));
                k.Box(new Vector3(0.05f, 0.09f, 0.03f), SteelCol, MeshKit.At(b + new Vector3(0.13f, 0.08f, 0f)));
                k.Use(S.Chrome);
                Torus(k, b + new Vector3(0.18f, 0.08f, 0f), Quaternion.Euler(90f, 0f, 0f), 0.045f, 0.011f, _ => ChromeCol, 18, 8);
                k.Box(new Vector3(0.11f, 0.018f, 0.018f), ChromeCol, MeshKit.At(b + new Vector3(0.18f, 0.12f, 0f)));
                k.Use(S.Rope);
                k.Tube(new List<Vector3> { b + new Vector3(0.22f, 0.07f, 0f), b + new Vector3(0.32f, -0.05f, 0.1f), b + new Vector3(0.32f, -0.4f, 0.25f) }, 0.018f, RopeCol, Matrix4x4.identity, 8);
            }
            pieces.Add(bollards);

            // --- tyre fenders on the kerb, hung by ropes
            var fenders = new Piece("Fenders", true) { Outlined = true };
            foreach (float z in new[] { -1.4f, 4.4f })
            {
                fenders.Kit.Use(S.Rubber);
                Torus(fenders.Kit, new Vector3(L.SlipMinX + 0.13f, -0.42f, z), Quaternion.Euler(0f, 0f, 90f), 0.27f, 0.11f, _ => RubberCol, 24, 10);
                fenders.Kit.Use(S.Rope);
                fenders.Kit.Tube(new List<Vector3> { new Vector3(L.SlipMinX + 0.05f, 0.02f, z), new Vector3(L.SlipMinX + 0.13f, -0.15f, z) }, 0.014f, RopeCol, Matrix4x4.identity, 6);
            }
            pieces.Add(fenders);

            // --- chain hoist over the slipway: I-beam, trolley, hoist block, chain of links, chrome hook
            var hoist = new Piece("Hoist", true) { Outlined = true };
            k = hoist.Kit;
            float hx = 3.1f, hy = L.Eaves - 0.25f, hz = 1.6f;
            k.Use(S.Rust);
            Beam(k, new Vector3(hx, hy, -7.4f), new Vector3(hx, hy, L.MaxZ - 0.1f), 0.18f, 0.24f, SteelCol);
            k.Box(new Vector3(0.3f, 0.12f, 0.36f), SteelCol, MeshKit.At(new Vector3(hx, hy - 0.18f, hz)));
            k.Use(S.Enamel);
            k.RoundBox(new Vector3(0.3f, 0.36f, 0.26f), 0.04f, EnamelYellow, MeshKit.At(new Vector3(hx, hy - 0.45f, hz)));
            k.Use(S.Rust);
            float chainTop = hy - 0.65f, chainBottom = 1.85f;
            int links = Mathf.RoundToInt((chainTop - chainBottom) / 0.055f);
            for (int i = 0; i < links; i++)
            {
                var c = new Vector3(hx, chainTop - i * 0.055f, hz);
                Torus(k, c, Quaternion.Euler(90f, i % 2 == 0 ? 0f : 90f, 0f), 0.025f, 0.007f, _ => SteelCol, 8, 4);
            }
            k.Use(S.Chrome);
            var hook = new List<Vector3>();
            for (int i = 0; i <= 10; i++)
            {
                float a = Mathf.Lerp(-30f, 220f, i / 10f) * Mathf.Deg2Rad;
                hook.Add(new Vector3(hx, chainBottom - 0.12f, hz) + new Vector3(0f, -Mathf.Cos(a), Mathf.Sin(a)) * 0.08f + (i == 0 ? Vector3.up * 0.06f : Vector3.zero));
            }
            k.Tube(hook, 0.014f, ChromeCol, Matrix4x4.identity, 8);
            k.Box(new Vector3(0.05f, 0.1f, 0.05f), ChromeCol, MeshKit.At(new Vector3(hx, chainBottom - 0.02f, hz)));
            pieces.Add(hoist);

            // --- the red survey flag in a weighted bucket at the slipway edge (back-lit by the doorway: light scatters through it)
            var flag = new Piece("SurveyFlag", true) { Outlined = true, Occludes = false };
            k = flag.Kit;
            var fb = L.FlagBase;
            k.Use(S.Rust);
            Cylinder(k, fb, 0.15f, 0.3f, SteelCol, 14, capTop: false);
            k.Use(S.Concrete);
            k.Disc(0.14f, 0.14f, 14, ConcreteCol * 0.7f, MeshKit.At(fb + Vector3.up * 0.26f, new Vector3(-90f, 0f, 0f)));
            k.Use(S.Enamel);
            for (int i = 0; i < 7; i++)
                Cylinder(k, fb + Vector3.up * (0.25f + i * 0.21f), 0.016f, 0.21f, i % 2 == 0 ? EnamelRed : EnamelWhite, 8, capTop: i == 6);
            k.Use(S.Cloth, S.Flutters);
            float fy0 = 1.26f, fy1 = 1.68f, fw = 0.62f, flagSide = L.FlagDirection;
            // Two faces (thin cloth seen from both sides); uv.x = metres from the pole so only the free edge flutters.
            Patch(k, (s, t) => fb + new Vector3(flagSide * (0.018f + s * fw), Mathf.Lerp(fy0, fy1, t) - s * 0.03f, -0.002f), 0.06f, Flat(FlagRed),
                p => new Vector2(Mathf.Abs(p.x - fb.x), p.y), Vector3.back);
            Patch(k, (s, t) => fb + new Vector3(flagSide * (0.018f + s * fw), Mathf.Lerp(fy0, fy1, t) - s * 0.03f, 0.002f), 0.06f, Flat(FlagRed),
                p => new Vector2(Mathf.Abs(p.x - fb.x), p.y), Vector3.forward);
            pieces.Add(flag);

            // --- a ladder down the far kerb near the doors
            var ladder = new Piece("Ladder", true) { Outlined = true };
            k = ladder.Kit;
            k.Use(S.Rust);
            float lz = 5.6f, lx = L.SlipMaxX - 0.06f;
            foreach (float dz in new[] { -0.22f, 0.22f })
                k.Tube(new List<Vector3> { new Vector3(lx, L.WaterY - 0.4f, lz + dz), new Vector3(lx, 0.05f, lz + dz), new Vector3(lx + 0.12f, 0.75f, lz + dz), new Vector3(lx + 0.35f, 0.75f, lz + dz), new Vector3(lx + 0.4f, 0.02f, lz + dz) },
                    0.022f, SteelCol, Matrix4x4.identity, 8);
            for (float y = L.WaterY - 0.2f; y < 0f; y += 0.28f)
                Beam(k, new Vector3(lx, y, lz - 0.22f), new Vector3(lx, y, lz + 0.22f), 0.035f, 0.035f, SteelCol);
            pieces.Add(ladder);

            // --- mooring post just outside the doors; the ring itself moves (separate piece)
            var post = new Piece("MooringPost", true) { Outlined = true };
            post.Kit.Use(S.Timber);
            post.Kit.Box(new Vector3(0.26f, 1.0f, 0.26f), DarkTimber, MeshKit.At(L.RingPost + new Vector3(0f, 0.5f, 0f)));
            post.Kit.Use(S.Rust);
            post.Kit.Box(new Vector3(0.04f, 0.06f, 0.06f), SteelCol, MeshKit.At(L.RingEye + new Vector3(0.04f, 0.03f, 0f)));
            pieces.Add(post);

            var ringPiece = new Piece("MooringRing", true) { Outlined = true, Occludes = false, Pivot = L.RingEye };
            ringPiece.Kit.Use(S.Rust);
            Torus(ringPiece.Kit, L.RingEye + new Vector3(-0.01f, -0.12f, 0f), Quaternion.Euler(0f, 0f, 90f), 0.11f, 0.016f, _ => SteelCol * 1.1f, 22, 8);
            pieces.Add(ringPiece);

            // --- the inspection lamp: hook on the truss, cable, steel cap, chrome cage, glowing bulb (moves: own pivot)
            var hookPiece = new Piece("LampHook", true) { Outlined = true };
            hookPiece.Kit.Use(S.Rust);
            hookPiece.Kit.Box(new Vector3(0.06f, 0.08f, 0.06f), SteelCol, MeshKit.At(L.LampHook + Vector3.up * 0.04f));
            pieces.Add(hookPiece);

            var lamp = new Piece("Lamp", true) { Outlined = true, Occludes = false, Pivot = L.LampHook };
            k = lamp.Kit;
            var bulb = L.LampBulb;
            k.Use(S.Rubber);
            k.Tube(new List<Vector3> { L.LampHook, Vector3.Lerp(L.LampHook, bulb, 0.5f), bulb + Vector3.up * 0.2f }, 0.008f, RubberCol, Matrix4x4.identity, 6);
            k.Use(S.Rust);
            k.Loft(new List<Ring> { new Ring(0f, 0.035f, 0.035f), new Ring(0.05f, 0.075f, 0.075f), new Ring(0.07f, 0.08f, 0.08f) }, 14, EnamelBlack,
                MeshKit.TRS(bulb + Vector3.up * 0.2f, new Vector3(180f, 0f, 0f), Vector3.one));
            k.Use(S.Glass);
            k.Ellipsoid(new Vector3(0.05f, 0.07f, 0.05f), 8, 12, MeshKit.Glow(new Color(1f, 0.8f, 0.55f), 1f), MeshKit.At(bulb + Vector3.up * 0.06f));
            k.Use(S.Chrome);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var wire = new List<Vector3>();
                for (int j = 0; j <= 6; j++)
                {
                    float t = j / 6f;
                    wire.Add(bulb + Vector3.up * (0.13f - t * 0.2f) + dir * (0.075f * Mathf.Sin(Mathf.Lerp(0.5f, 2.8f, t))));
                }
                k.Tube(wire, 0.004f, ChromeCol, Matrix4x4.identity, 5);
            }
            Torus(k, bulb + Vector3.up * 0.02f, Quaternion.identity, 0.075f, 0.005f, _ => ChromeCol, 20, 5);
            k.Use(S.Timber);
            k.Box(new Vector3(0.03f, 0.03f, 0.18f), DarkTimber, MeshKit.At(bulb + new Vector3(0f, 0.22f, 0f)));
            pieces.Add(lamp);
        }

        // ================================================================== bake

        /// <summary>
        /// Per-vertex light: occlusion and sky visibility, plus bounce from the doorway sky, the sunlit floor patch and
        /// the lamp's pool, all with ray-cast visibility against the room. Writes uv1 = (material, occlusion, variant,
        /// wetness) and uv2 = (indirect rgb, sky visibility). Returns the number of rays cast.
        /// </summary>
        private static int Bake(List<Piece> pieces)
        {
            var colliders = new List<GameObject>();
            foreach (var p in pieces)
            {
                if (!p.Occludes || p.Mesh.vertexCount == 0)
                    continue;
                var go = new GameObject("Bake_" + p.Name);
                go.AddComponent<MeshCollider>().sharedMesh = p.Mesh;
                colliders.Add(go);
            }
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            Physics.SyncTransforms();
            int rays = 0;
            try
            {
                var random = new System.Random(20261225);
                var sunDir = -(Quaternion.Euler(L.DaylightEuler) * Vector3.forward); // toward the light
                var sun = new Color(L.DaylightColor.r, L.DaylightColor.g, L.DaylightColor.b) * L.DaylightIntensity;

                // Emitters: the doorway (sky above the waterline, basin reflection below it).
                var door = new List<(Vector3 p, Vector3 n, Color radiance, float area)>();
                const int du = 6, dv = 4;
                float doorW = L.DoorMaxX - L.DoorMinX, doorH = L.DoorTop - L.WaterY;
                for (int i = 0; i < du; i++)
                for (int j = 0; j < dv; j++)
                {
                    var q = new Vector3(L.DoorMinX + (i + 0.5f) / du * doorW, L.WaterY + (j + 0.5f) / dv * doorH, L.MaxZ + L.WallThickness + 0.05f);
                    float bright = q.y > 0.5f ? 1f : 0.45f;
                    door.Add((q, Vector3.back, L.SkyRadiance * bright * DoorBounce, doorW * doorH / (du * dv)));
                }

                // Emitters: floor / slipway / water points inside that the low daylight reaches, and those the lamp lights.
                var sunPatch = new List<(Vector3 p, Vector3 n, Color radiance, float area)>();
                var lampPatch = new List<(Vector3 p, Vector3 n, Color radiance, float area)>();
                var lamp = L.LampBulb;
                for (float x = L.MinX + 0.25f; x < L.MaxX; x += 0.5f)
                for (float z = L.MinZ + 0.25f; z < L.MaxZ; z += 0.5f)
                {
                    bool inSlip = x > L.SlipMinX && x < L.SlipMaxX && z > L.SlipHeadZ;
                    float y = inSlip ? Mathf.Max(L.SlipFloorY(z), L.WaterY) : 0f;
                    var q = new Vector3(x, y + 0.02f, z);
                    float albedo = inSlip ? (L.SlipFloorY(z) < L.WaterY ? 0.06f : 0.22f) : 0.33f;
                    rays++;
                    if (!Physics.Raycast(q, sunDir, 80f))
                        sunPatch.Add((q, Vector3.up, sun * Mathf.Max(0f, sunDir.y) * albedo * SunBounce, 0.25f));
                    var toLamp = lamp - q;
                    float d = toLamp.magnitude;
                    if (d < L.LampRange)
                    {
                        rays++;
                        if (!Physics.Raycast(q, toLamp / d, d - 0.15f))
                        {
                            float atten = LampAttenuation(d);
                            lampPatch.Add((q, Vector3.up, L.LampColor * L.LampIntensity * atten * Mathf.Max(0f, toLamp.y / d) * albedo * LampBounce, 0.25f));
                        }
                    }
                }
                var sunSet = Subsample(sunPatch, SunSamples, random);
                var lampSet = Subsample(lampPatch, LampSamples, random);

                // Skylights: 3 x 3 samples per panel, facing into the room.
                var sky = new List<(Vector3 p, Vector3 n, Color radiance, float area)>();
                foreach (var c in L.Skylights)
                {
                    float side = Mathf.Sign(c.x);
                    var n = new Vector3(-0.32f * side, -0.95f, 0f).normalized;
                    for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        float x = c.x + ((i + 0.5f) / 3f - 0.5f) * 1.3f * side;
                        var q = new Vector3(x, L.RoofY(x) - 0.06f, c.z + ((j + 0.5f) / 3f - 0.5f) * 2.4f);
                        sky.Add((q, n, L.SkyRadiance * SkylightBounce, 1.3f * 2.4f / 9f));
                    }
                }

                // The bench work light: a bright tube (direct light, baked with its shadows).
                var benchLight = new List<(Vector3 p, Vector3 n, Color radiance, float area)>();
                for (int i = 0; i < 6; i++)
                {
                    var q = Vector3.Lerp(L.BenchLightA, L.BenchLightB, (i + 0.5f) / 6f) + new Vector3(0f, -0.03f, -0.03f);
                    benchLight.Add((q, new Vector3(0f, -0.6f, -0.8f).normalized, L.BenchLightColor * BenchLight, 0.06f));
                }

                var hemisphere = Hemisphere(AoRays, random);
                foreach (var piece in pieces)
                {
                    var mesh = piece.Mesh;
                    var vertices = mesh.vertices;
                    var normals = mesh.normals;
                    var surf = new List<Vector4>();
                    mesh.GetUVs(1, surf);
                    var colors = mesh.colors;
                    var baked = new Vector4[vertices.Length];
                    var outSurf = new Vector4[vertices.Length];
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        float id = surf[i].x, variant = surf[i].w;
                        var n = normals[i];
                        var p = vertices[i] + n * 0.025f;
                        float ao = 1f, skyVis = 1f;
                        var light = Color.black;
                        if (piece.Baked)
                        {
                            // Occlusion and sky visibility from a cosine-weighted hemisphere.
                            var basis = Quaternion.FromToRotation(Vector3.forward, n);
                            float open = 0f, escaped = 0f;
                            foreach (var h in hemisphere)
                            {
                                var dir = basis * h;
                                rays++;
                                if (Physics.Raycast(p, dir, out var hit, 60f))
                                    open += Mathf.Clamp01(hit.distance / AoRadius);
                                else
                                {
                                    open += 1f;
                                    escaped += 1f;
                                }
                            }
                            ao = open / hemisphere.Length;
                            skyVis = escaped / hemisphere.Length;
                            light += Gather(p, n, door, ref rays);
                            light += Gather(p, n, sunSet, ref rays);
                            light += Gather(p, n, lampSet, ref rays);
                            light += Gather(p, n, sky, ref rays);
                            light += Gather(p, n, benchLight, ref rays);
                            light += L.SkyRadiance * (Ambient * ao * ao + skyVis * 0.3f);
                        }
                        else
                        {
                            light = L.SkyRadiance * 0.6f;
                        }
                        outSurf[i] = new Vector4(id, ao, variant, Wetness(vertices[i], n, id, variant));
                        baked[i] = new Vector4(light.r, light.g, light.b, skyVis);
                    }
                    // Only lamp glass glows: tinted colours (c * 0.8) would otherwise leave alpha below 1 (= glow).
                    for (int i = 0; i < colors.Length; i++)
                        if (Mathf.Abs(surf[i].x - S.Glass) > 0.5f)
                            colors[i].a = 1f;
                    mesh.colors = colors;
                    mesh.SetUVs(1, outSurf);
                    mesh.SetUVs(2, baked);
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                foreach (var go in colliders)
                    UnityEngine.Object.DestroyImmediate(go);
            }
            return rays;
        }

        /// <summary>URP's point-light falloff (inverse square, smoothly cut at the range).</summary>
        private static float LampAttenuation(float d)
        {
            float r2 = L.LampRange * L.LampRange;
            float f = d * d / r2;
            float smooth = Mathf.Clamp01(1f - f * f);
            return smooth * smooth / Mathf.Max(d * d, 0.0001f);
        }

        /// <summary>Irradiance at a point from small emitters (radiance, area), each tested for visibility.</summary>
        private static Color Gather(Vector3 p, Vector3 n, List<(Vector3 p, Vector3 n, Color radiance, float area)> emitters, ref int rays)
        {
            var sum = Color.black;
            foreach (var e in emitters)
            {
                var d = e.p - p;
                float dist2 = d.sqrMagnitude;
                if (dist2 < 0.0004f)
                    continue;
                float dist = Mathf.Sqrt(dist2);
                var dir = d / dist;
                float cosV = Vector3.Dot(n, dir), cosE = Vector3.Dot(e.n, -dir);
                if (cosV <= 0f || cosE <= 0f)
                    continue;
                rays++;
                if (Physics.Raycast(p, dir, dist - 0.06f))
                    continue;
                sum += e.radiance * (cosV * cosE * e.area / (Mathf.PI * Mathf.Max(dist2, 0.25f)));
            }
            return sum;
        }

        private static List<(Vector3 p, Vector3 n, Color radiance, float area)> Subsample(List<(Vector3 p, Vector3 n, Color radiance, float area)> all,
            int count, System.Random random)
        {
            if (all.Count <= count)
                return all;
            var copy = new List<(Vector3 p, Vector3 n, Color radiance, float area)>(all);
            for (int i = 0; i < count; i++)
            {
                int j = i + random.Next(copy.Count - i);
                (copy[i], copy[j]) = (copy[j], copy[i]);
            }
            // Each kept sample stands for the area of the dropped ones.
            float scale = all.Count / (float)count;
            var result = copy.GetRange(0, count);
            for (int i = 0; i < result.Count; i++)
                result[i] = (result[i].p, result[i].n, result[i].radiance, result[i].area * scale);
            return result;
        }

        /// <summary>Cosine-weighted directions on the +Z hemisphere (stratified, fixed seed).</summary>
        private static Vector3[] Hemisphere(int count, System.Random random)
        {
            var dirs = new Vector3[count];
            int side = Mathf.CeilToInt(Mathf.Sqrt(count));
            for (int i = 0; i < count; i++)
            {
                float u = ((i % side) + (float)random.NextDouble()) / side;
                float v = ((i / side) + (float)random.NextDouble()) / side;
                float r = Mathf.Sqrt(u), a = v * Mathf.PI * 2f;
                dirs[i] = new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), Mathf.Sqrt(Mathf.Max(0f, 1f - u)));
            }
            return dirs;
        }

        /// <summary>Standing water: damp floors, wetter toward the slipway and the open doors, weed-slick near the tide line.</summary>
        private static float Wetness(Vector3 p, Vector3 n, float id, float variant)
        {
            if (n.y < 0.7f)
                return 0f;
            if (Mathf.Abs(id - S.Concrete) < 0.5f)
            {
                bool inSlip = p.x > L.SlipMinX + 0.01f && p.x < L.SlipMaxX - 0.01f && p.z > L.SlipHeadZ + 0.01f && p.y < -0.05f;
                if (inSlip)
                    return Mathf.Clamp01(1.15f - (p.y - L.WaterY) * 0.8f);
                float edge = Mathf.Min(Mathf.Abs(p.x - L.SlipMinX), Mathf.Abs(p.x - L.SlipMaxX));
                if (p.x > L.SlipMinX && p.x < L.SlipMaxX)
                    edge = Mathf.Abs(p.z - L.SlipHeadZ);
                float w = 0.1f + 0.55f * Mathf.Exp(-edge / 1.1f) + 0.3f * Mathf.Exp(-Mathf.Abs(L.MaxZ - p.z) / 1.8f);
                w += (ValueNoise(p.x * 0.35f + 11f, p.z * 0.35f) - 0.5f) * 0.25f;
                if (p.z > L.MaxZ + 0.1f)
                    w = 0.75f; // the quay outside: rain and spray
                return Mathf.Clamp01(w);
            }
            if (Mathf.Abs(id - S.Timber) < 0.5f && variant > 0.5f)
                return Mathf.Clamp01(0.4f + (ValueNoise(p.x * 0.8f, p.z * 0.8f) - 0.5f) * 0.5f);
            return 0f;
        }

        private static void Recentre(Mesh mesh, Vector3 pivot)
        {
            var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++)
                v[i] -= pivot;
            mesh.vertices = v;
            mesh.RecalculateBounds();
        }

        // ================================================================== assets

        /// <summary>
        /// 256 px tiling roughness map: R = rust / chip roughness (fbm), G = fine directional scratches, B = smudges.
        /// Linear, mip-mapped, ASTC on Android.
        /// </summary>
        private static Texture2D SaveRoughnessMap()
        {
            const int size = 256;
            string path = $"{GeneratedRoot}/BoathouseRoughness.png";
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var random = new System.Random(77);
            var scratches = new float[size * size];
            for (int s = 0; s < 220; s++)
            {
                float x = random.Next(size), y = random.Next(size);
                float a = (float)(random.NextDouble() * 0.6 - 0.3) + (s % 3 == 0 ? 1.57f : 0f);
                int len = 10 + random.Next(50);
                float depth = 0.3f + (float)random.NextDouble() * 0.7f;
                for (int i = 0; i < len; i++)
                {
                    int px = ((int)(x + Mathf.Cos(a) * i) % size + size) % size;
                    int py = ((int)(y + Mathf.Sin(a) * i) % size + size) % size;
                    scratches[py * size + px] = Mathf.Max(scratches[py * size + px], depth);
                }
            }
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x / (float)size, fy = y / (float)size;
                float r = TileFbm(fx, fy, 6f);
                float b = Mathf.SmoothStep(0.45f, 0.8f, TileFbm(fx + 0.37f, fy + 0.61f, 3f));
                float g = scratches[y * size + x];
                pixels[y * size + x] = new Color32((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f), 255);
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.sRGBTexture = false;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.maxTextureSize = 256;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android", overridden = true, maxTextureSize = 256, format = TextureImporterFormat.ASTC_6x6,
            });
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Tileable fbm on the unit square (periodic value noise).</summary>
        private static float TileFbm(float x, float y, float freq)
        {
            float sum = 0f, amp = 0.55f, norm = 0f;
            for (int o = 0; o < 4; o++)
            {
                float f = freq * (1 << o);
                sum += PeriodicNoise(x * f, y * f, f) * amp;
                norm += amp;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float PeriodicNoise(float x, float y, float period)
        {
            int p = Mathf.Max(1, Mathf.RoundToInt(period));
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float H(int a, int b) => Hash(((a % p) + p) % p, ((b % p) + p) % p + 0.5f);
            return Mathf.Lerp(Mathf.Lerp(H(ix, iy), H(ix + 1, iy), fx), Mathf.Lerp(H(ix, iy + 1), H(ix + 1, iy + 1), fx), fy);
        }

        private static Material SaveMaterial(Material material, Texture2D roughness, bool outline, string path)
        {
            material.SetTexture("_RoughnessMap", roughness);
            material.SetTextureScale("_RoughnessMap", new Vector2(2f, 2f));
            material.SetShaderPassEnabled("SRPDefaultUnlit", outline);
            material.enableInstancing = false;
            return SaveAsset(material, path);
        }

        /// <summary>Dawn sky for the doorway: pale silver-blue, a warm band low on the horizon.</summary>
        private static Material SaveSky(string path)
        {
            var shader = Shader.Find("WarOfNyx/NyxSky") ?? Shader.Find("Skybox/Procedural");
            var sky = new Material(shader) { name = "BoathouseSky" };
            sky.SetColor("_TopColor", new Color(0.33f, 0.45f, 0.62f));
            sky.SetColor("_HorizonColor", new Color(0.74f, 0.73f, 0.74f));
            sky.SetColor("_BottomColor", new Color(0.36f, 0.42f, 0.48f));
            sky.SetColor("_GlowColor", new Color(1.0f, 0.66f, 0.46f));
            sky.SetColor("_GlowColor2", new Color(0.96f, 0.6f, 0.56f));
            sky.SetFloat("_GlowHeight", 0.03f);
            sky.SetFloat("_GlowWidth", 0.08f);
            sky.SetColor("_CloudLit", new Color(0.96f, 0.88f, 0.84f));
            sky.SetColor("_CloudShade", new Color(0.52f, 0.58f, 0.68f));
            sky.SetFloat("_SunSize", 0.025f);
            return SaveAsset(sky, path);
        }

        private static void SavePrefab(List<Piece> pieces, bool dressing, string path, Material plain, Material props, Material sky)
        {
            var root = new GameObject(dressing ? "BoathouseDressing" : "BoathouseShell");
            try
            {
                var room = root.AddComponent<BoathouseRoom>();
                room.builderVersion = Version;
                room.sky = sky;
                var statics = new List<GameObject>();
                foreach (var p in pieces)
                {
                    if (p.Dressing != dressing)
                        continue;
                    var meshAsset = AssetDatabase.LoadAssetAtPath<Mesh>($"{GeneratedRoot}/{p.Mesh.name}.asset");
                    var go = new GameObject(p.Name);
                    go.transform.SetParent(root.transform, false);
                    if (p.Pivot.HasValue)
                        go.transform.localPosition = p.Pivot.Value;
                    go.AddComponent<MeshFilter>().sharedMesh = meshAsset;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = p.Outlined ? props : plain;
                    bool water = p.Name == "Water" || p.Name == "Basin";
                    bool far = p.Name == "Shore" || p.Name == "ChannelMarker" || p.Name == "Basin";
                    renderer.shadowCastingMode = water || far ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
                    renderer.receiveShadows = !far;
                    renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbesAndSkybox;
                    room.vertexCount += meshAsset.vertexCount;
                    if (p.Name == "Lamp")
                        room.lamp = go.transform;
                    else if (p.Name == "MooringRing")
                        room.ring = go.transform;
                    else
                        statics.Add(go);
                }
                room.staticParts = statics.ToArray();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static T SaveAsset<T>(T asset, string path) where T : UnityEngine.Object
        {
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
