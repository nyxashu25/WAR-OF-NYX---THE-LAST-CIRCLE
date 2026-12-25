using System;
using System.Collections.Generic;
using UnityEngine;

namespace WarOfNyx.UI.Lobby
{
    /// <summary>
    /// The lobby's own visual language, drawn in code (no image files): enamel-sign plates (nine-sliced rounded
    /// panels with a brass rim), the tide-gauge rule, and a set of original line icons (gear, speaker, signal, suit,
    /// armory, brass tag, reset, chevrons). Signed distance fields rasterised once with anti-aliasing, then cached.
    /// </summary>
    public static class LobbyArt
    {
        // ---------------------------------------------------------------- palette: harbour enamel, brass, survey red
        public static readonly Color Enamel = new Color(0.035f, 0.075f, 0.085f, 0.86f);
        public static readonly Color EnamelSolid = new Color(0.05f, 0.1f, 0.11f, 0.96f);
        public static readonly Color EnamelLight = new Color(0.1f, 0.17f, 0.18f, 0.92f);
        public static readonly Color Brass = new Color(0.87f, 0.68f, 0.38f, 1f);
        public static readonly Color BrassDim = new Color(0.62f, 0.48f, 0.28f, 1f);
        public static readonly Color Cream = new Color(0.96f, 0.93f, 0.85f, 1f);
        public static readonly Color Muted = new Color(0.62f, 0.68f, 0.68f, 1f);
        public static readonly Color SurveyRed = new Color(0.9f, 0.26f, 0.18f, 1f);
        public static readonly Color Tide = new Color(0.36f, 0.8f, 0.76f, 1f);
        public static readonly Color PlayAmber = new Color(0.97f, 0.7f, 0.27f, 1f);
        public static readonly Color Ink = new Color(0.06f, 0.045f, 0.035f, 1f);

        public static Color WithAlpha(Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);

        private static Sprite _plate, _rim, _ring, _disc, _gauge;
        private static readonly Dictionary<string, Sprite> Icons = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, float> Coverage = new Dictionary<string, float>();

        /// <summary>Fraction of an icon's pixels that are drawn (0..1); tests use it, the textures are not CPU-readable.</summary>
        public static float IconCoverage(string name)
        {
            Icon(name);
            return Coverage.TryGetValue("LobbyIcon_" + name, out float c) ? c : 0f;
        }

        /// <summary>Rounded enamel panel (nine-sliced; tint with Image.color).</summary>
        public static Sprite Plate => _plate != null ? _plate : _plate = Sliced("LobbyPlate", 64, 22f, 0f);

        /// <summary>The brass rim of a plate (outline only, nine-sliced).</summary>
        public static Sprite Rim => _rim != null ? _rim : _rim = Sliced("LobbyRim", 64, 22f, 2.6f);

        public static Sprite Ring => _ring != null ? _ring : _ring = Make("LobbyRing", 128, p => Mathf.Abs(p.magnitude - 0.9f) - 0.06f);

        public static Sprite Disc => _disc != null ? _disc : _disc = Make("LobbyDisc", 128, p => p.magnitude - 0.94f);

        /// <summary>Tide-gauge rule (a vertical strip of ticks, long every fifth), tiled vertically.</summary>
        public static Sprite Gauge
        {
            get
            {
                if (_gauge != null)
                    return _gauge;
                const int w = 32, h = 160;
                var tex = NewTexture("LobbyGauge", w, h);
                var px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int tick = y % 16;
                    bool major = (y / 16) % 5 == 0;
                    float len = major ? w : w * 0.45f;
                    bool on = (tick < 2 && x < len) || x < 2;
                    px[y * w + x] = new Color32(255, 255, 255, on ? (byte)255 : (byte)0);
                }
                tex.SetPixels32(px);
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.Apply(false, true);
                _gauge = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                _gauge.name = "LobbyGauge";
                return _gauge;
            }
        }

        /// <summary>An icon by name: gear, speaker, mute, signal, suit, armory, tag, reset, tidering, left, right.</summary>
        public static Sprite Icon(string name)
        {
            if (Icons.TryGetValue(name, out var sprite) && sprite != null)
                return sprite;
            Func<Vector2, float> sdf = name switch
            {
                "gear" => Gear,
                "speaker" => p => Mathf.Min(Speaker(p), Mathf.Min(Arc(p, new Vector2(0.05f, 0f), 0.42f, 0.07f, -50f, 50f), Arc(p, new Vector2(0.05f, 0f), 0.7f, 0.07f, -50f, 50f))),
                "mute" => p => Mathf.Min(Speaker(p), Mathf.Min(Segment(p, new Vector2(0.3f, -0.28f), new Vector2(0.8f, 0.28f), 0.075f), Segment(p, new Vector2(0.3f, 0.28f), new Vector2(0.8f, -0.28f), 0.075f))),
                "signal" => Signal,
                "suit" => Suit,
                "armory" => Armory,
                "tag" => Tag,
                "reset" => p => Mathf.Min(Arc(p, Vector2.zero, 0.58f, 0.09f, -200f, 80f), Triangle(p, new Vector2(0.1f, 0.88f), new Vector2(0.1f, 0.28f), new Vector2(-0.38f, 0.58f))),
                "tidering" => p => Mathf.Min(Mathf.Abs(p.magnitude - 0.8f) - 0.05f, Mathf.Min(Segment(p, new Vector2(-0.38f, -0.2f), new Vector2(0.38f, -0.2f), 0.04f),
                    Mathf.Min(Segment(p, new Vector2(-0.26f, 0.05f), new Vector2(0.26f, 0.05f), 0.04f), Segment(p, new Vector2(-0.14f, 0.3f), new Vector2(0.14f, 0.3f), 0.04f)))),
                "left" => p => Mathf.Min(Segment(p, new Vector2(0.25f, 0.62f), new Vector2(-0.3f, 0f), 0.11f), Segment(p, new Vector2(-0.3f, 0f), new Vector2(0.25f, -0.62f), 0.11f)),
                "right" => p => Mathf.Min(Segment(p, new Vector2(-0.25f, 0.62f), new Vector2(0.3f, 0f), 0.11f), Segment(p, new Vector2(0.3f, 0f), new Vector2(-0.25f, -0.62f), 0.11f)),
                _ => p => p.magnitude - 0.5f,
            };
            sprite = Make("LobbyIcon_" + name, 96, sdf);
            Icons[name] = sprite;
            return sprite;
        }

        // ---------------------------------------------------------------- icon shapes (unit square -1..1, y up)

        private static float Gear(Vector2 p)
        {
            float r = p.magnitude;
            float body = r - 0.56f;
            float teeth = 1e9f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                var q = new Vector2(Vector2.Dot(p, dir), Vector2.Dot(p, new Vector2(-dir.y, dir.x)));
                teeth = Mathf.Min(teeth, Box(q, new Vector2(0.66f, 0f), new Vector2(0.18f, 0.13f), 0.04f));
            }
            return Mathf.Max(Mathf.Min(body, teeth), -(r - 0.24f));
        }

        private static float Speaker(Vector2 p)
        {
            float box = Box(p, new Vector2(-0.52f, 0f), new Vector2(0.14f, 0.2f), 0.03f);
            // Cone: a trapezoid from the box to the mouth.
            float cone = Mathf.Max(Mathf.Max(-(p.x + 0.4f), p.x - 0.05f), Mathf.Abs(p.y) - (0.2f + (p.x + 0.4f) * 0.95f));
            return Mathf.Min(box, cone);
        }

        private static float Signal(Vector2 p)
        {
            float d = 1e9f;
            for (int i = 0; i < 4; i++)
            {
                float h = 0.22f + i * 0.2f;
                d = Mathf.Min(d, Box(p, new Vector2(-0.6f + i * 0.4f, -0.75f + h), new Vector2(0.12f, h), 0.03f));
            }
            return d;
        }

        private static float Suit(Vector2 p)
        {
            float helmet = (p - new Vector2(0f, 0.3f)).magnitude - 0.36f;
            float visor = Box(p, new Vector2(0.04f, 0.3f), new Vector2(0.26f, 0.08f), 0.06f);
            float head = Mathf.Max(helmet, -visor);
            float shoulders = Box(p, new Vector2(0f, -0.6f), new Vector2(0.72f, 0.36f), 0.3f);
            float neck = Box(p, new Vector2(0f, -0.12f), new Vector2(0.2f, 0.1f), 0.02f);
            return Mathf.Min(head, Mathf.Max(shoulders, -(neck - 0.04f)));
        }

        private static float Armory(Vector2 p)
        {
            // An original carbine profile, muzzle right: barrel, receiver, stock, magazine and grip.
            float barrel = Box(p, new Vector2(0.5f, 0.12f), new Vector2(0.38f, 0.045f), 0.02f);
            float receiver = Box(p, new Vector2(-0.05f, 0.1f), new Vector2(0.32f, 0.13f), 0.04f);
            float stock = Mathf.Max(Box(p, new Vector2(-0.62f, 0.02f), new Vector2(0.28f, 0.16f), 0.05f), p.y - 0.18f - (p.x + 0.34f) * 0.15f);
            float magazine = Box(Rotate(p - new Vector2(0.08f, -0.18f), 12f), Vector2.zero, new Vector2(0.07f, 0.2f), 0.03f);
            float grip = Box(Rotate(p - new Vector2(-0.22f, -0.14f), -18f), Vector2.zero, new Vector2(0.06f, 0.16f), 0.03f);
            float sight = Box(p, new Vector2(0.06f, 0.29f), new Vector2(0.12f, 0.05f), 0.02f);
            return Mathf.Min(Mathf.Min(Mathf.Min(barrel, receiver), Mathf.Min(stock, magazine)), Mathf.Min(grip, sight));
        }

        private static float Tag(Vector2 p)
        {
            // A brass district tag: a slab with a bevelled left end, an eyelet, and its loop of cord.
            var q = Rotate(p, -18f);
            float slab = Box(q, new Vector2(0.12f, -0.05f), new Vector2(0.5f, 0.3f), 0.08f);
            float bevel = (q.x + 0.38f) * 0.9f - Mathf.Abs(q.y + 0.05f) + 0.12f;
            float shape = Mathf.Max(slab, -bevel);
            float eyelet = (q - new Vector2(-0.22f, -0.05f)).magnitude - 0.09f;
            float cord = Arc(q, new Vector2(-0.5f, 0.15f), 0.3f, 0.035f, -40f, 200f);
            return Mathf.Min(Mathf.Max(shape, -eyelet), cord);
        }

        // ---------------------------------------------------------------- signed distance helpers

        private static Vector2 Rotate(Vector2 p, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(c * p.x + s * p.y, -s * p.x + c * p.y);
        }

        private static float Box(Vector2 p, Vector2 centre, Vector2 half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x - centre.x), Mathf.Abs(p.y - centre.y)) - half + Vector2.one * radius;
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        private static float Segment(Vector2 p, Vector2 a, Vector2 b, float width)
        {
            var pa = p - a;
            var ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude - width;
        }

        /// <summary>Arc of radius r and half-width w between two angles (degrees, counter-clockwise from +X).</summary>
        private static float Arc(Vector2 p, Vector2 centre, float r, float w, float from, float to)
        {
            var d = p - centre;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            float span = Mathf.Repeat(to - from, 360f);
            if (Mathf.Repeat(angle - from, 360f) <= span)
                return Mathf.Abs(d.magnitude - r) - w;
            var e0 = centre + new Vector2(Mathf.Cos(from * Mathf.Deg2Rad), Mathf.Sin(from * Mathf.Deg2Rad)) * r;
            var e1 = centre + new Vector2(Mathf.Cos(to * Mathf.Deg2Rad), Mathf.Sin(to * Mathf.Deg2Rad)) * r;
            return Mathf.Min((p - e0).magnitude, (p - e1).magnitude) - w;
        }

        private static float Triangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float e = Mathf.Min(Segment(p, a, b, 0f), Mathf.Min(Segment(p, b, c, 0f), Segment(p, c, a, 0f)));
            float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(a - c, p - c);
            bool inside = (s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f);
            return inside ? -e : e;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        // ---------------------------------------------------------------- rasterising

        private static Texture2D NewTexture(string name, int w, int h) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

        /// <summary>White shape with anti-aliased edges from a distance field on the unit square.</summary>
        private static Sprite Make(string name, int size, Func<Vector2, float> sdf)
        {
            var tex = NewTexture(name, size, size);
            var px = new Color32[size * size];
            float toPixels = size * 0.5f;
            int drawn = 0;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                float alpha = Mathf.Clamp01(0.5f - sdf(p) * toPixels);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                if (alpha > 0.5f)
                    drawn++;
            }
            Coverage[name] = drawn / (float)(size * size);
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }

        /// <summary>Rounded rectangle (filled, or an outline of <paramref name="outline"/> px) with a nine-slice border.</summary>
        private static Sprite Sliced(string name, int size, float radius, float outline)
        {
            var tex = NewTexture(name, size, size);
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2(x + 0.5f - half, y + 0.5f - half);
                float d = Box(p, Vector2.zero, new Vector2(half - 1f, half - 1f), radius);
                float alpha = outline > 0f ? Mathf.Clamp01(0.5f - (Mathf.Abs(d + outline * 0.5f) - outline * 0.5f)) : Mathf.Clamp01(0.5f - d);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            float border = radius + 2f;
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            sprite.name = name;
            return sprite;
        }
    }
}
