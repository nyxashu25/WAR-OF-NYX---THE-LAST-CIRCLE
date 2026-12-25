using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using WarOfNyx.App;
using WarOfNyx.Characters;
using WarOfNyx.Gameplay.Effects;
using WarOfNyx.Gameplay.Lobby;
using WarOfNyx.Settings;
using L = WarOfNyx.Gameplay.Lobby.BoathouseLayout;

namespace WarOfNyx.UI.Lobby
{
    /// <summary>
    /// The Tideglass Boathouse behind the lobby UI: a live dawn scene inside a working ferry boathouse on Nacre Basin,
    /// with the player's operator standing on the wet apron. Loads in priority order: the room shell, the lights and
    /// the operator first (the lobby is interactive once they are on screen), then the dressing streams in, the
    /// reflection probe captures the finished room and the ambience starts. Leaving the menu scene destroys all of it;
    /// nothing here survives into a match.
    ///
    /// Lighting: cool daylight through the open slipway doors (realtime, shadows), a warm caged inspection lamp
    /// (realtime point light, swings gently), the room's bounce light and occlusion baked into the meshes at setup,
    /// and a box-projected reflection probe for the wet floor, water and chrome.
    /// Interaction: drag free space to turn the operator, tap the operator (raised as <see cref="OperatorTapped"/>),
    /// <see cref="ResetView"/>. Reduced motion turns off the camera drift and the lamp's swing.
    /// </summary>
    public sealed class BoathouseStage : MonoBehaviour
    {
        public const string ShellResource = "WarOfNyx/Boathouse/BoathouseShell";
        public const string DressingResource = "WarOfNyx/Boathouse/BoathouseDressing";

        public static BoathouseStage Current { get; private set; }

        /// <summary>Shell, lights and operator are on screen (the lobby can take input).</summary>
        public bool Loaded { get; private set; }

        /// <summary>Dressing streamed in and reflections captured.</summary>
        public bool Dressed { get; private set; }

        /// <summary>Seconds since the app started when the boathouse first showed (cold launch to interactive lobby).</summary>
        public float InteractiveAt { get; private set; } = -1f;

        /// <summary>Raised when the player taps the operator (opens the suit / operator panel).</summary>
        public event Action OperatorTapped;

        public Transform Operator => _operator;
        public float OperatorYaw => _yaw;

        private Camera _camera;
        private Light _daylight, _lamp;
        private ReflectionProbe _probe;
        private Volume _volume;
        private VolumeProfile _profile;
        private BoathouseRoom _shell, _dressing;
        private Transform _operator;
        private int _operatorId = -1;
        private float _yaw = L.OperatorYaw, _yawTarget = L.OperatorYaw;
        private float _ringSwing, _ringPeriod = 4f, _ringAmplitude = 8f, _ringPhase;
        private AudioSource _ambience, _ringAudio;
        private AudioClip _waterClip, _tapClip;
        private float _shownAt = -1f;
        private bool _showcasePlayed;
        private UniversalRenderPipelineAsset _raisedLightsAsset;
        private int _savedMaxLights = -1;
        private System.Random _random = new System.Random(1337);

        private static bool ReducedMotion => AppServices.IsInitialized && AppServices.UserSettings.Data.reduceMotion;
        private static GraphicsQualityTier Tier => AppServices.IsInitialized ? AppServices.Graphics.CurrentTier : GraphicsQualityTier.Medium;

        /// <summary>
        /// Builds the boathouse for <paramref name="camera"/>; null (and a warning) when the generated room is missing
        /// (project setup not run) or there is no GPU (batch tests): the menu then keeps its flat background.
        /// </summary>
        public static BoathouseStage TryCreate(Camera camera)
        {
            if (camera == null || StyleKit.Headless)
                return null;
            var shellPrefab = Resources.Load<GameObject>(ShellResource);
            if (shellPrefab == null)
            {
                Debug.LogWarning("[WarOfNyx][Lobby] Boathouse not generated (run War of Nyx > Setup > Run Project Setup): flat menu background.");
                return null;
            }
            var go = new GameObject("Tideglass Boathouse");
            var stage = go.AddComponent<BoathouseStage>();
            stage.Build(camera, shellPrefab);
            return stage;
        }

        private void Build(Camera camera, GameObject shellPrefab)
        {
            Current = this;
            _camera = camera;
            _shell = Instantiate(shellPrefab, transform).GetComponent<BoathouseRoom>();
            Combine(_shell);

            // Camera: three-quarter view of the operator, centre-left, the bright doorway behind.
            _camera.transform.SetPositionAndRotation(L.CameraPosition, Quaternion.LookRotation(L.CameraTarget - L.CameraPosition));
            _camera.fieldOfView = L.CameraFov;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 900f;
            _camera.clearFlags = CameraClearFlags.Skybox;
            _camera.cullingMask |= 1 << L.OperatorLayer;
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.renderShadows = true;

            // Atmosphere: the dawn sky through the doors, a cool ambient, haze over the basin.
            if (_shell.sky != null)
                RenderSettings.skybox = _shell.sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.44f, 0.49f, 0.58f);
            RenderSettings.ambientEquatorColor = new Color(0.33f, 0.32f, 0.33f);
            RenderSettings.ambientGroundColor = new Color(0.27f, 0.24f, 0.21f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.62f, 0.68f, 0.77f); // blue haze: the far shore sits back
            RenderSettings.fogStartDistance = 60f;
            RenderSettings.fogEndDistance = 900f;
            Shader.SetGlobalFloat("_NyxLobbyWind", 1f);
            Shader.SetGlobalVector("_NyxSunDir", new Vector4(0f, 0f, 0f, 0f)); // overcast dawn: no sun disc
            Shader.SetGlobalFloat("_NyxCloudCover", 0.5f);
            DynamicGI.UpdateEnvironment();

            // Lights.
            _daylight = new GameObject("Daylight (doorway)").AddComponent<Light>();
            _daylight.transform.SetParent(transform, false);
            _daylight.type = LightType.Directional;
            _daylight.transform.rotation = Quaternion.Euler(L.DaylightEuler);
            _daylight.color = L.DaylightColor;
            _daylight.intensity = L.DaylightIntensity;
            _daylight.shadows = Tier == GraphicsQualityTier.Low ? LightShadows.Hard : LightShadows.Soft;
            _daylight.shadowStrength = 0.9f;
            RenderSettings.sun = _daylight;

            _lamp = new GameObject("Inspection lamp").AddComponent<Light>();
            _lamp.transform.SetParent(transform, false);
            _lamp.transform.position = L.LampBulb;
            _lamp.type = LightType.Point;
            _lamp.color = L.LampColor;
            _lamp.intensity = L.LampIntensity;
            _lamp.range = L.LampRange;
            _lamp.shadows = LightShadows.None;
            _lamp.renderMode = LightRenderMode.ForcePixel;
            EnsureLampOnThisTier();

            BuildGrade();
            ShowOperator(AppServices.IsInitialized ? AppServices.UserSettings.Data.characterId : 0);

            Loaded = true;
            InteractiveAt = Time.realtimeSinceStartup;
            Debug.Log($"[WarOfNyx][Lobby] boathouse shell + operator on screen at {InteractiveAt:0.00} s since launch " +
                      $"({_shell.vertexCount} shell vertices)");
            StartCoroutine(StreamDressing());
        }

        /// <summary>Lobby grading over the scene's volume: ACES, gentle bloom, cool shadows and warm highlights.</summary>
        private void BuildGrade()
        {
            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _profile.name = "Boathouse grade (runtime)";
            var tone = _profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            var bloom = _profile.Add<Bloom>(true);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.45f);
            bloom.scatter.Override(0.62f);
            bloom.tint.Override(new Color(1f, 0.93f, 0.86f));
            var grading = _profile.Add<ColorAdjustments>(true);
            grading.postExposure.Override(0.1f);
            grading.contrast.Override(8f);
            grading.saturation.Override(-4f);
            grading.colorFilter.Override(Color.white);
            var split = _profile.Add<SplitToning>(true);
            split.shadows.Override(new Color(0.36f, 0.5f, 0.6f));
            split.highlights.Override(new Color(0.92f, 0.78f, 0.62f));
            split.balance.Override(12f);
            var vignette = _profile.Add<Vignette>(true);
            vignette.intensity.Override(0.26f);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(new Color(0.02f, 0.03f, 0.04f));
            var go = new GameObject("Boathouse grade");
            go.transform.SetParent(transform, false);
            _volume = go.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 10f;
            _volume.sharedProfile = _profile;
            go.AddComponent<QualityAwareVolume>(); // off on Low, like every scene's grade
        }

        /// <summary>
        /// The Low tier allows no per-object point lights; the lobby asks for one (its lamp) while it is open and gives
        /// it back when it closes, so the operator's warm side survives on every phone. Matches are unaffected; the
        /// change is in memory only (never saved).
        /// </summary>
        private void EnsureLampOnThisTier()
        {
            // Players only: in the editor this would edit the project's render asset on disk (Low just lacks the lamp there).
            if (Application.isEditor)
                return;
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null || asset == _raisedLightsAsset)
                return;
            RestoreLights();
            if (asset.maxAdditionalLightsCount < 1)
            {
                _raisedLightsAsset = asset;
                _savedMaxLights = asset.maxAdditionalLightsCount;
                asset.maxAdditionalLightsCount = 1;
            }
        }

        private void RestoreLights()
        {
            if (_raisedLightsAsset != null && _savedMaxLights >= 0)
                _raisedLightsAsset.maxAdditionalLightsCount = _savedMaxLights;
            _raisedLightsAsset = null;
            _savedMaxLights = -1;
        }

        /// <summary>Streams the props in after the first interactive frame, then captures reflections and starts the sound.</summary>
        private IEnumerator StreamDressing()
        {
            yield return null; // the lobby renders and takes input first
            var request = Resources.LoadAsync<GameObject>(DressingResource);
            yield return request;
            if (request.asset is GameObject prefab)
            {
                _dressing = Instantiate(prefab, transform).GetComponent<BoathouseRoom>();
                Combine(_dressing);
            }
            yield return null;
            CaptureReflections();
            yield return null;
            StartAmbience();
            Dressed = true;
            Debug.Log($"[WarOfNyx][Lobby] dressing streamed in, reflections captured at {Time.realtimeSinceStartup:0.00} s");
        }

        /// <summary>Static batching for the parts that never move (one material: a handful of draw calls).</summary>
        private static void Combine(BoathouseRoom room)
        {
            if (room == null || room.staticParts == null || room.staticParts.Length == 0)
                return;
            StaticBatchingUtility.Combine(room.staticParts, room.gameObject);
        }

        private void CaptureReflections()
        {
            var go = new GameObject("Boathouse reflections");
            go.transform.SetParent(transform, false);
            go.transform.position = L.ProbeCenter;
            _probe = go.AddComponent<ReflectionProbe>();
            _probe.mode = ReflectionProbeMode.Realtime;
            _probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            _probe.boxProjection = true;
            _probe.center = L.ProbeBox.center - L.ProbeCenter;
            _probe.size = L.ProbeBox.size;
            _probe.resolution = Tier == GraphicsQualityTier.High ? 256 : 128;
            _probe.hdr = false;
            _probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            _probe.cullingMask = ~(1 << L.OperatorLayer) & ~(1 << UI.Common.UiFactory.UiLayer);
            _probe.nearClipPlane = 0.1f;
            _probe.farClipPlane = 600f;
            _probe.shadowDistance = 20f;
            _probe.importance = 1;
            _probe.RenderProbe();
        }

        // ------------------------------------------------------------------ operator

        /// <summary>Shows the roster character <paramref name="id"/> as the operator (rebuilds only when it changes).</summary>
        public void ShowOperator(int id)
        {
            if (id == _operatorId && _operator != null)
                return;
            var look = CharacterRoster.Get(id);
            if (look == null)
                return;
            _operatorId = look.Id;
            if (_operator != null)
                Destroy(_operator.gameObject);
            _operator = new GameObject("Operator " + look.Name).transform;
            _operator.SetParent(transform, false);
            _operator.SetPositionAndRotation(L.OperatorMark, Quaternion.Euler(0f, _yaw, 0f));
            var visual = new GameObject("Visual").transform;
            visual.SetParent(_operator, false);
            CharacterStyler.Apply(visual, look);
            WeaponVisualRig.Attach(_operator, visual); // empty hands: the lobby pose is unarmed
            SetLayer(_operator);
            _shownAt = Time.time;
            _showcasePlayed = false;
        }

        private const string ShowcaseTrigger = "Showcase";

        private static bool HasTrigger(Animator animator, string name)
        {
            if (animator.runtimeAnimatorController == null)
                return false;
            foreach (var p in animator.parameters)
                if (p.type == AnimatorControllerParameterType.Trigger && p.name == name)
                    return true;
            return false;
        }

        private static void SetLayer(Transform t)
        {
            t.gameObject.layer = L.OperatorLayer;
            foreach (Transform child in t)
                SetLayer(child);
        }

        /// <summary>Turns the operator by a horizontal drag (screen pixels).</summary>
        public void Rotate(float deltaPixels) => _yawTarget -= deltaPixels * 0.35f;

        /// <summary>Back to the framed three-quarter view.</summary>
        public void ResetView() => _yawTarget = L.OperatorYaw + Mathf.Round((_yawTarget - L.OperatorYaw) / 360f) * 360f;

        /// <summary>True when <paramref name="screenPoint"/> is on the operator (their on-screen bounds, a little padded).</summary>
        public bool HitsOperator(Vector2 screenPoint)
        {
            if (_operator == null || _camera == null)
                return false;
            var renderers = _operator.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return false;
            var bounds = renderers[0].bounds;
            foreach (var r in renderers)
                bounds.Encapsulate(r.bounds);
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var s = _camera.WorldToScreenPoint(corner);
                if (s.z <= 0f)
                    continue;
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }
            float pad = Screen.height * 0.02f;
            return screenPoint.x >= min.x - pad && screenPoint.x <= max.x + pad && screenPoint.y >= min.y - pad && screenPoint.y <= max.y + pad;
        }

        /// <summary>Called by the lobby when a tap lands on free space: opens the operator panel if it hit the operator.</summary>
        public bool TryTap(Vector2 screenPoint)
        {
            if (!HitsOperator(screenPoint))
                return false;
            OperatorTapped?.Invoke();
            return true;
        }

        // ------------------------------------------------------------------ ambience

        private void StartAmbience()
        {
            float sfx = AppServices.IsInitialized ? AppServices.UserSettings.Data.sfxVolume : 1f;
            _waterClip = WaterLoop();
            _ambience = gameObject.AddComponent<AudioSource>();
            _ambience.clip = _waterClip;
            _ambience.loop = true;
            _ambience.spatialBlend = 0f;
            _ambience.volume = 0.32f * sfx;
            _ambience.Play();

            _tapClip = RingTap();
            if (_dressing != null && _dressing.ring != null)
            {
                _ringAudio = _dressing.ring.gameObject.AddComponent<AudioSource>();
                _ringAudio.spatialBlend = 1f;
                _ringAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                _ringAudio.minDistance = 7f;
                _ringAudio.maxDistance = 45f;
                _ringAudio.playOnAwake = false;
            }
        }

        /// <summary>Water lapping on the slipway and piles: a 6 s seamless loop of filtered surges and small slaps.</summary>
        private static AudioClip WaterLoop()
        {
            const float loopSeconds = 6f, fadeSeconds = 0.5f;
            const int rate = 22050;
            var synth = new Synth(loopSeconds + fadeSeconds, rate, 9071);
            for (int i = 0; i < 10; i++)
            {
                float start = i * loopSeconds / 9f + synth.Rand() * 0.3f;
                synth.Noise(start, 1.6f, 0.5f, 0.45f, 0.5f, 520f + synth.Rand() * 260f, 60f);
            }
            for (int i = 0; i < 15; i++)
                synth.Noise(synth.Rand() * (loopSeconds + fadeSeconds - 0.2f), 0.18f, 0.22f, 0.006f, 0.05f, 1800f, 240f);
            synth.Normalize(0.7f);
            // The tail past the loop length cross-fades into the head: no seam when it repeats.
            int n = (int)(loopSeconds * rate), fade = (int)(fadeSeconds * rate);
            var loop = new float[n];
            Array.Copy(synth.Data, loop, n);
            for (int i = 0; i < fade; i++)
            {
                float w = i / (float)fade;
                loop[i] = synth.Data[i] * w + synth.Data[n + i] * (1f - w);
            }
            var clip = AudioClip.Create("Boathouse water (procedural)", n, 1, rate, false);
            clip.SetData(loop, 0);
            return clip;
        }

        /// <summary>A steel mooring ring knocking on its post: a dull knock and a short inharmonic ring.</summary>
        private static AudioClip RingTap()
        {
            var synth = new Synth(0.7f, 22050, 4410);
            synth.Noise(0f, 0.03f, 0.6f, 0.0005f, 0.006f, 2600f, 300f);
            synth.Ring(0f, new[] { 1170f, 2290f, 3410f, 4980f }, 0.5f, 0.09f);
            synth.Tone(0f, 210f, 190f, 0.08f, 0.35f, 0.02f);
            synth.Normalize(0.8f);
            return synth.ToClip("Mooring ring tap");
        }

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            if (!Loaded)
                return;
            float dt = Time.unscaledDeltaTime;
            float t = Time.unscaledTime;
            bool still = ReducedMotion;
            EnsureLampOnThisTier();

            // Operator: drag to turn (eased), keep new parts (weapon, cloth) on the operator layer.
            _yaw = Mathf.LerpAngle(_yaw, _yawTarget, 1f - Mathf.Exp(-12f * dt));
            if (_operator != null)
            {
                _operator.rotation = Quaternion.Euler(0f, _yaw, 0f);
                if (Time.frameCount % 20 == 0)
                    SetLayer(_operator);
                if (!_showcasePlayed && _shownAt >= 0f && Time.time - _shownAt > 2.5f)
                {
                    _showcasePlayed = true;
                    // Once: a weight shift and a check of the wrist seal (the operator's showcase idle), when the
                    // character's controller has it; reduced motion keeps the steady pose.
                    var animator = _operator.GetComponentInChildren<Animator>();
                    if (!still && animator != null && HasTrigger(animator, ShowcaseTrigger))
                        animator.SetTrigger(ShowcaseTrigger);
                }
            }

            // Steady camera with a breath of drift (off with reduced motion).
            var basePosition = L.CameraPosition;
            var look = Quaternion.LookRotation(L.CameraTarget - L.CameraPosition);
            if (!still)
            {
                basePosition += new Vector3(Mathf.Sin(t * 0.21f) * 0.022f, Mathf.Sin(t * 0.17f + 1f) * 0.012f, Mathf.Sin(t * 0.13f + 2f) * 0.015f);
                look *= Quaternion.Euler(Mathf.Sin(t * 0.19f + 0.5f) * 0.18f, Mathf.Sin(t * 0.15f) * 0.25f, 0f);
            }
            _camera.transform.SetPositionAndRotation(basePosition, look);

            // The lamp swings a little on its cable; its light follows the bulb.
            if (_dressing != null && _dressing.lamp != null)
            {
                var lamp = _dressing.lamp;
                lamp.localRotation = still ? Quaternion.identity
                    : Quaternion.Euler(Mathf.Sin(t * 2.17f) * 1.4f, 0f, Mathf.Sin(t * 1.69f + 0.7f) * 1.0f);
                _lamp.transform.position = lamp.TransformPoint(Vector3.down * L.LampCable);
            }

            // The mooring ring swings out on the swell and knocks back against its post.
            if (_dressing != null && _dressing.ring != null)
            {
                _ringPhase += dt / _ringPeriod;
                if (_ringPhase >= 1f)
                {
                    _ringPhase -= 1f;
                    if (_ringAudio != null && _tapClip != null)
                    {
                        float sfx = AppServices.IsInitialized ? AppServices.UserSettings.Data.sfxVolume : 1f;
                        _ringAudio.pitch = 0.94f + (float)_random.NextDouble() * 0.12f;
                        _ringAudio.PlayOneShot(_tapClip, (0.35f + _ringAmplitude / 24f) * sfx);
                    }
                    _ringPeriod = 2.8f + (float)_random.NextDouble() * 3.2f;
                    _ringAmplitude = 5f + (float)_random.NextDouble() * 6f;
                }
                float s = Mathf.Sin(_ringPhase * Mathf.PI);
                _ringSwing = -_ringAmplitude * s * s;
                _dressing.ring.localRotation = Quaternion.Euler(0f, 0f, _ringSwing);
            }
        }

        /// <summary>
        /// Back from the background (Android suspend / resume): some phones drop GPU-side textures while the app is
        /// paused, so the room's reflections are captured again (one probe render, hidden behind the resume).
        /// </summary>
        private void OnApplicationPause(bool paused)
        {
            if (!paused && Dressed && _probe != null)
                _probe.RenderProbe();
        }

        private void OnDestroy()
        {
            if (Current == this)
                Current = null;
            RestoreLights();
            Shader.SetGlobalFloat("_NyxLobbyWind", 0f);
            if (_profile != null)
                Destroy(_profile);
            if (_waterClip != null)
                Destroy(_waterClip);
            if (_tapClip != null)
                Destroy(_tapClip);
        }
    }
}
