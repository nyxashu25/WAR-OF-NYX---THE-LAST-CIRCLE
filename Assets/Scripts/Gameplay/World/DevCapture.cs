using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using WarOfNyx.App;
using WarOfNyx.Core.Weather;
using WarOfNyx.Gameplay.Offline;

namespace WarOfNyx.Gameplay.World
{
    /// <summary>
    /// Developer screenshot run of the real game (not the editor), for checking how the island looks
    /// in a built player: grass, weather, shadows, HUD. Started with
    ///   WarOfNyx.exe -devCapture &lt;folder&gt; [-screen-width 1600 -screen-height 900 -screen-fullscreen 0]
    /// It starts an OFFLINE NYX ISLAND match (fixed seed, 11 bots), captures the player's view under
    /// several times of day / weathers and a few fixed viewpoints, then quits. Offline only: it never
    /// touches online play, accounts or results (offline results are never ranked anyway).
    /// </summary>
    public sealed class DevCapture : MonoBehaviour
    {
        private static readonly string[] PreservedPrefs = { "won.settings.v1", "won.profile.v1", "won.history.v1" };
        private readonly System.Collections.Generic.Dictionary<string, string> _savedPrefs = new System.Collections.Generic.Dictionary<string, string>();

        private void OnApplicationQuit()
        {
            foreach (var pair in _savedPrefs)
            {
                if (pair.Value == null)
                    PlayerPrefs.DeleteKey(pair.Key);
                else
                    PlayerPrefs.SetString(pair.Key, pair.Value);
            }
            PlayerPrefs.Save();
            Debug.Log("[WarOfNyx][DevCapture] saved settings, profile and history restored");
        }

        private string _folder;
        private string _only = "all";
        private int _index;
        private float _lobbySoak = 30f;
        private int _lobbyTrips = 3;
        private int _cutout;

        /// <summary>Starts a capture run when <c>-devCapture</c> is on the command line.</summary>
        public static bool TryStart(string[] args)
        {
            string folder = null;
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-devCapture")
                    folder = args[i + 1];
            if (string.IsNullOrEmpty(folder))
                return false;
            // Keep running when the window loses focus: a capture or soak must not pause because someone clicked elsewhere.
            Application.runInBackground = true;
            var go = new GameObject("DevCapture");
            DontDestroyOnLoad(go);
            var capture = go.AddComponent<DevCapture>();
            capture._folder = folder;
            // The player's own saved settings, profile and history are put back when the run ends: a capture run
            // presses buttons that save (map, mode, character), and it must not leave this PC's game changed.
            foreach (var key in PreservedPrefs)
                capture._savedPrefs[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-devCaptureOnly")
                    capture._only = args[i + 1]; // world | characters | imported | all
                if (args[i] == "-devCharacter" && int.TryParse(args[i + 1], out int id) && AppServices.UserSettings != null)
                    AppServices.UserSettings.Data.characterId = id; // this run only (not saved)
                if (args[i] == "-devLobbySoak" && float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float soak))
                    capture._lobbySoak = soak;
                if (args[i] == "-devLobbyTrips" && int.TryParse(args[i + 1], out int trips))
                    capture._lobbyTrips = trips;
                if (args[i] == "-devCutout" && int.TryParse(args[i + 1], out int cutout))
                    capture._cutout = cutout;
            }
            return true;
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(_folder);
            Debug.Log($"[WarOfNyx][DevCapture] Writing screenshots to {Path.GetFullPath(_folder)}");
            if (_only == "lobby")
            {
                yield return LobbyShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "menu")
            {
                yield return MenuShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            OfflineMatchRequest.Reset();
            OfflineMatchRequest.Bots = 11;
            OfflineMatchRequest.Seed = 20261014;
            yield return SceneManager.LoadSceneAsync(AppServices.Config.nyxIslandScene, LoadSceneMode.Single);
            yield return new WaitForSeconds(5f);

            var weather = WeatherSystem.Current;
            if (_only == "places")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                var placesCam = Camera.main;
                var placesFollow = placesCam != null ? placesCam.GetComponent<ThirdPersonCamera>() : null;
                if (placesFollow != null)
                    placesFollow.enabled = false;
                if (placesCam != null)
                {
                    yield return View(placesCam, 160f, -230f, 230f, -300f, 1.7f, "view_meadow");
                    yield return View(placesCam, -265f, 172f, -265f, 270f, 1.8f, "view_neon_street");
                    yield return View(placesCam, -265f, 196f, -282f, 240f, 15f, "view_neon_rooftops");
                    yield return View(placesCam, 280f, 168f, 280f, 238f, 3f, "view_temple_approach");
                    yield return View(placesCam, 330f, -185f, 330f, -110f, 3f, "view_fortress_gate");
                    yield return View(placesCam, 30f, -415f, -10f, -470f, 5f, "view_docks");
                    yield return View(placesCam, 34f, -48f, 0f, 0f, 4f, "view_core");
                    weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Night, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                    yield return new WaitForSeconds(0.5f);
                    yield return View(placesCam, -265f, 172f, -265f, 270f, 1.8f, "view_neon_street_night");
                    yield return View(placesCam, 280f, 168f, 280f, 238f, 3f, "view_temple_night");
                }
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "blood")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return BloodShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "arsenal")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return ArsenalShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "vehicles")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return VehicleShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "roster")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return RosterShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "freelook")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return FreeLookShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "movement")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return MovementShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "imported")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return ImportedShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (_only == "characters")
            {
                weather?.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                yield return CharacterShowcase();
                Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
                Application.Quit(0);
                yield break;
            }
            if (weather != null)
            {
                foreach (var (time, kind) in new[]
                         {
                             (TimeOfDay.Day, WeatherKind.Clear), (TimeOfDay.Dusk, WeatherKind.Clear), (TimeOfDay.Night, WeatherKind.Clear),
                             (TimeOfDay.Dawn, WeatherKind.Fog), (TimeOfDay.Day, WeatherKind.Rain), (TimeOfDay.Dusk, WeatherKind.Storm),
                         })
                {
                    weather.Begin(new AtmospherePlan { Time = time, Start = kind, Later = kind, ChangeAt = float.PositiveInfinity });
                    yield return new WaitForSeconds(2.5f); // let rain fill the air
                    yield return Capture($"player_{time}_{kind}");
                }
                weather.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
            }

            // Fixed viewpoints (the follow camera is switched off).
            var cam = Camera.main;
            if (cam != null)
            {
                var follow = cam.GetComponent<ThirdPersonCamera>();
                if (follow != null)
                    follow.enabled = false;
                yield return View(cam, 160f, -230f, 230f, -300f, 1.7f, "view_meadow");
                yield return View(cam, -260f, -95f, -330f, -120f, 1.7f, "view_shadow_forest");
                yield return View(cam, 255f, 150f, 280f, 240f, 2f, "view_crimson_temple");
                yield return View(cam, -60f, 230f, 20f, 330f, 2.5f, "view_eclipse_valley");
                // Buildings and props (detail pass).
                yield return View(cam, -265f, 172f, -265f, 270f, 1.8f, "view_neon_street");
                yield return View(cam, -265f, 196f, -282f, 240f, 15f, "view_neon_rooftops");
                yield return View(cam, 280f, 168f, 280f, 238f, 3f, "view_temple_approach");
                yield return View(cam, 330f, -185f, 330f, -110f, 3f, "view_fortress_gate");
                yield return View(cam, 30f, -415f, -10f, -470f, 5f, "view_docks");
                yield return View(cam, 34f, -48f, 0f, 0f, 4f, "view_core");
                if (weather != null)
                {
                    weather.Begin(new AtmospherePlan { Time = TimeOfDay.Night, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                    yield return new WaitForSeconds(0.5f);
                    yield return View(cam, -265f, 172f, -265f, 270f, 1.8f, "view_neon_street_night");
                    yield return View(cam, 280f, 168f, 280f, 238f, 3f, "view_temple_night");
                    weather.Begin(new AtmospherePlan { Time = TimeOfDay.Day, Start = WeatherKind.Clear, Later = WeatherKind.Clear, ChangeAt = float.PositiveInfinity });
                }
            }
            if (_only == "all")
                yield return CharacterShowcase();
            Debug.Log($"[WarOfNyx][DevCapture] Done: {_index} screenshots.");
            Application.Quit(0);
        }

        /// <summary>Screen blood: a critical hit, a second hit (badly hurt), then healing clears it.</summary>
        private IEnumerator BloodShowcase()
        {
            var match = OfflineMatch.Instance;
            var human = match != null ? match.Human : null;
            if (human == null)
                yield break;
            OfflineCombatant attacker = null;
            foreach (var c in FindObjectsByTypeSafe<OfflineCombatant>())
                if (c != human)
                    attacker = c;
            if (attacker == null)
                yield break;
            human.Protection = default; // spawn protection would block the test hits
            yield return Capture("blood_0_unhurt");
            match.ApplyWeaponDamage(attacker, human, 35f, true, human.Slots[0].WeaponId);
            yield return new WaitForSeconds(0.4f);
            Debug.Log($"[WarOfNyx][DevCapture] after headshot: health {human.Health.Health:0}");
            yield return Capture("blood_1_headshot");
            match.ApplyWeaponDamage(attacker, human, 40f, false, human.Slots[0].WeaponId);
            yield return new WaitForSeconds(1.5f);
            Debug.Log($"[WarOfNyx][DevCapture] badly hurt: health {human.Health.Health:0}");
            yield return Capture("blood_2_badly_hurt");
            Core.Combat.HealthRules.Heal(ref human.Health, 75f);
            yield return new WaitForSeconds(1.6f);
            Debug.Log($"[WarOfNyx][DevCapture] healed: health {human.Health.Health:0}");
            yield return Capture("blood_3_healed");
        }

        /// <summary>The main menu's CHARACTERS screen for every roster character.</summary>
        private IEnumerator MenuShowcase()
        {
            yield return SceneManager.LoadSceneAsync(AppServices.Config.mainMenuScene, LoadSceneMode.Single);
            yield return new WaitForSeconds(1.5f);
            var menu = FindObjectsByTypeSafe<UI.MainMenu.MainMenuController>();
            if (menu.Length == 0)
                yield break;
            yield return Capture("menu_home");
            menu[0].ShowCharacters();
            for (int i = 0; i < WarOfNyx.Characters.CharacterRoster.Count; i++)
            {
                yield return new WaitForSeconds(1.2f);
                yield return Capture($"menu_characters_{WarOfNyx.Characters.CharacterRoster.Get(i).Name}");
                menu[0].BrowseCharacter(1);
            }
        }

        /// <summary>
        /// The Tideglass Boathouse lobby on this PC: cold launch to interactive lobby, the home layout, the operator's
        /// showcase idle, turning the operator, the suit panel (tap on the operator), settings and profile panels,
        /// reduced motion (camera drift off), an optional display-cutout layout, frame time after an idle soak, and
        /// memory across lobby -> offline match -> lobby round trips. Windows numbers, not a phone measurement.
        /// </summary>
        private IEnumerator LobbyShowcase()
        {
            yield return SceneManager.LoadSceneAsync(AppServices.Config.mainMenuScene, LoadSceneMode.Single);
            var stage = UI.Lobby.BoathouseStage.Current;
            for (int i = 0; i < 900 && (stage == null || !stage.Loaded); i++)
            {
                yield return null;
                stage = UI.Lobby.BoathouseStage.Current;
            }
            if (stage == null)
            {
                Debug.LogError("[WarOfNyx][DevCapture] lobby: no boathouse (generated room missing: run project setup)");
                yield break;
            }
            Debug.Log($"[WarOfNyx][DevCapture] lobby: cold launch to interactive lobby {stage.InteractiveAt:0.00} s " +
                      $"(screen {Screen.width}x{Screen.height}, tier {AppServices.Graphics.CurrentTier})");
            while (!stage.Dressed)
                yield return null;
            Debug.Log($"[WarOfNyx][DevCapture] lobby: dressing and reflections done at {Time.realtimeSinceStartup:0.00} s; {MemoryLine()}");
            var menus = FindObjectsByTypeSafe<UI.MainMenu.MainMenuController>();
            if (menus.Length == 0 || !menus[0].HasLobby)
            {
                Debug.LogError("[WarOfNyx][DevCapture] lobby: the menu did not build the boathouse lobby");
                yield break;
            }
            var menu = menus[0];
            float shownAt = Time.time;
            yield return new WaitForSeconds(1.0f);
            yield return Capture("lobby_home");

            // The showcase idle starts 2.5 s after the operator appears: catch the wrist check.
            while (Time.time - shownAt < 3.9f)
                yield return null;
            yield return Capture("lobby_showcase_wrist");
            while (Time.time - shownAt < 4.6f)
                yield return null;
            yield return Capture("lobby_showcase_seal");
            yield return new WaitForSeconds(2.5f);

            // Drag-to-turn and reset.
            for (int i = 0; i < 20; i++)
            {
                stage.Rotate(-22f);
                yield return null;
            }
            yield return new WaitForSeconds(0.8f);
            yield return Capture("lobby_turned");
            stage.ResetView();
            yield return new WaitForSeconds(1.0f);

            // A tap on the operator opens the suit panel; browsing updates the live model.
            var cam = Camera.main;
            bool tapped = cam != null && stage.Operator != null && stage.TryTap(cam.WorldToScreenPoint(stage.Operator.position + Vector3.up * 1.1f));
            Debug.Log($"[WarOfNyx][DevCapture] lobby: tap on the operator opened the suit panel: {tapped}");
            yield return new WaitForSeconds(1.0f);
            yield return Capture("lobby_suit");
            menu.BrowseCharacter(1);
            yield return new WaitForSeconds(1.5f);
            yield return Capture("lobby_suit_browse");
            menu.ShowHome();
            yield return new WaitForSeconds(1.0f);
            Debug.Log($"[WarOfNyx][DevCapture] lobby: back on the home screen the operator is {(stage.Operator != null ? stage.Operator.name : "missing")}");
            menu.ShowSettingsScreen();
            yield return new WaitForSeconds(0.6f);
            yield return Capture("lobby_settings");
            menu.ShowProfileScreen();
            yield return new WaitForSeconds(0.6f);
            yield return Capture("lobby_profile");
            menu.ShowHome();
            yield return new WaitForSeconds(0.6f);

            // Reduced motion: the camera holds still (drift measured over 3 s with it off and on).
            var settings = AppServices.UserSettings.Data;
            bool savedReduce = settings.reduceMotion;
            foreach (bool reduce in new[] { false, true })
            {
                settings.reduceMotion = reduce;
                yield return null;
                var start = cam.transform.position;
                float drift = 0f;
                for (float t = 0f; t < 3f; t += Time.unscaledDeltaTime)
                {
                    drift = Mathf.Max(drift, Vector3.Distance(start, cam.transform.position));
                    yield return null;
                }
                Debug.Log($"[WarOfNyx][DevCapture] lobby: camera drift over 3 s with reduced motion {(reduce ? "ON" : "OFF")}: {drift * 100f:0.00} cm");
            }
            settings.reduceMotion = savedReduce;

            // A display cutout (simulated safe area): the layout stays inside it.
            if (_cutout > 0)
            {
                UI.Common.SafeAreaFitter.Simulated = new Rect(_cutout, 0f, Screen.width - _cutout - _cutout * 0.35f, Screen.height);
                var overlay = new GameObject("Simulated cutout", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.Image));
                var canvas = overlay.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 999;
                var notch = new GameObject("Notch", typeof(RectTransform), typeof(UnityEngine.UI.Image)).GetComponent<UnityEngine.UI.Image>();
                notch.transform.SetParent(overlay.transform, false);
                notch.color = Color.black;
                notch.rectTransform.anchorMin = new Vector2(0f, 0.38f);
                notch.rectTransform.anchorMax = new Vector2(0f, 0.62f);
                notch.rectTransform.pivot = new Vector2(0f, 0.5f);
                notch.rectTransform.sizeDelta = new Vector2(_cutout * 0.8f, 0f);
                overlay.GetComponent<UnityEngine.UI.Image>().color = new Color(0f, 0f, 0f, 0f);
                yield return new WaitForSeconds(0.5f);
                yield return Capture("lobby_cutout");
                Destroy(overlay);
                UI.Common.SafeAreaFitter.Simulated = null;
                yield return null;
            }

            // Frame time after an idle soak (the last 10 s of it), at the tier's frame cap.
            if (_lobbySoak > 0f)
            {
                float soakEnd = Time.realtimeSinceStartup + _lobbySoak;
                var frames = new System.Collections.Generic.List<float>();
                while (Time.realtimeSinceStartup < soakEnd)
                {
                    if (soakEnd - Time.realtimeSinceStartup < 10f)
                        frames.Add(Time.unscaledDeltaTime * 1000f);
                    yield return null;
                }
                frames.Sort();
                float mean = 0f;
                foreach (float f in frames)
                    mean += f;
                mean /= Mathf.Max(1, frames.Count);
                Debug.Log($"[WarOfNyx][DevCapture] lobby: frame time after a {_lobbySoak:0} s idle (last 10 s): mean {mean:0.0} ms, " +
                          $"95th {frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * 0.95f))]:0.0} ms, max {frames[frames.Count - 1]:0.0} ms " +
                          $"(target {Application.targetFrameRate} FPS); {MemoryLine()}");
                yield return Capture("lobby_after_soak");
            }

            // Lobby -> match -> lobby round trips through PLAY (the training arena, offline), memory after each return.
            yield return Resources.UnloadUnusedAssets();
            System.GC.Collect();
            Debug.Log($"[WarOfNyx][DevCapture] lobby: before round trips: {MemoryLine()}");
            settings.lobbyMode = 0;
            settings.offlineMap = 1;
            for (int trip = 1; trip <= _lobbyTrips; trip++)
            {
                menu = FindObjectsByTypeSafe<UI.MainMenu.MainMenuController>()[0];
                menu.PressPlay();
                menu.PressPlay(); // a double tap must not start a second match
                float loadStart = Time.realtimeSinceStartup;
                while (FindObjectsByTypeSafe<Offline.OfflineMatch>().Length == 0 && Time.realtimeSinceStartup - loadStart < 60f)
                    yield return null;
                var matches = FindObjectsByTypeSafe<Offline.OfflineMatch>();
                Debug.Log($"[WarOfNyx][DevCapture] lobby: trip {trip}: match scene up after {Time.realtimeSinceStartup - loadStart:0.00} s ({matches.Length} match)");
                yield return new WaitForSeconds(6f);
                if (trip == 1)
                    yield return Capture("lobby_trip_match");
                AppServices.Flow.AbortToMainMenu();
                float back = Time.realtimeSinceStartup;
                yield return SceneManager.LoadSceneAsync(AppServices.Config.mainMenuScene, LoadSceneMode.Single);
                stage = UI.Lobby.BoathouseStage.Current;
                while (stage == null || !stage.Dressed)
                {
                    yield return null;
                    stage = UI.Lobby.BoathouseStage.Current;
                }
                float returned = Time.realtimeSinceStartup - back;
                yield return Resources.UnloadUnusedAssets();
                System.GC.Collect();
                yield return new WaitForSeconds(0.5f);
                Debug.Log($"[WarOfNyx][DevCapture] lobby: trip {trip}: back in the lobby (dressed) after {returned:0.00} s; {MemoryLine()}");
            }
            yield return Capture("lobby_after_trips");
        }

        private static string MemoryLine()
        {
            const float mb = 1f / (1024f * 1024f);
            return $"memory allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() * mb:0.0} MB, " +
                   $"reserved {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() * mb:0.0} MB, " +
                   $"managed {System.GC.GetTotalMemory(false) * mb:0.0} MB, textures {Texture.currentTextureMemory * mb:0.0} MB";
        }

        /// <summary>Every roster character close up: front, three-quarter, back, face, and running (cloth in motion).</summary>
        private IEnumerator RosterShowcase()
        {
            var cam = Camera.main;
            if (cam == null)
                yield break;
            var follow = cam.GetComponent<ThirdPersonCamera>();
            if (follow != null)
                follow.enabled = false;
            foreach (var c in FindObjectsByTypeSafe<Offline.OfflineCombatant>())
                c.gameObject.SetActive(false);
            var start = new Vector3(-30f, Ground(-30f, -60f), -60f);
            float fov = cam.fieldOfView;
            for (int id = 0; id < WarOfNyx.Characters.CharacterRoster.Count; id++)
            {
                var look = WarOfNyx.Characters.CharacterRoster.Get(id);
                var (root, rig) = Puppet(id, look.SignatureWeapon, start);
                cam.fieldOfView = 32f;
                yield return new WaitForSeconds(0.6f);
                foreach (var (label, offset, height) in new[]
                         {
                             ("front", new Vector3(0f, 0f, 3.2f), 1.0f), ("three_quarter", new Vector3(2.3f, 0f, 2.3f), 1.0f),
                             ("back", new Vector3(0.6f, 0f, -3.2f), 1.0f), ("face", new Vector3(0.25f, 0f, 1.0f), 1.6f),
                         })
                {
                    cam.transform.position = root.position + offset + Vector3.up * (height + (label == "face" ? 0.05f : 0.15f));
                    cam.transform.LookAt(root.position + Vector3.up * height);
                    yield return new WaitForSeconds(0.25f);
                    yield return Capture($"roster_{look.Name}_{label}");
                }
                // Running: cloth trails behind.
                float t = 0f;
                while (t < 1.4f)
                {
                    t += Time.deltaTime;
                    root.position += Vector3.forward * 4.4f * Time.deltaTime;
                    root.position = new Vector3(root.position.x, Ground(root.position.x, root.position.z), root.position.z);
                    cam.transform.position = root.position + new Vector3(2.6f, 1.2f, 0.6f);
                    cam.transform.LookAt(root.position + Vector3.up * 1.0f);
                    yield return null;
                }
                yield return Capture($"roster_{look.Name}_running");
                Destroy(root.gameObject);
            }
            cam.fieldOfView = fov;
        }

        /// <summary>The EYE: normal view, holding free look turned ~150° (looking behind), and the view after release.</summary>
        private IEnumerator FreeLookShowcase()
        {
            var human = Offline.OfflineMatch.Instance != null ? Offline.OfflineMatch.Instance.Human : null;
            var router = human != null ? human.Router : null;
            if (router == null)
                yield break;
            yield return new WaitForSeconds(1f);
            yield return Capture("freelook_0_normal");
            router.SetTouchFreeLook(true);
            for (int i = 0; i < 30; i++)
            {
                // ~150° to the right in total, through the same path as a swipe.
                router.AddTouchLook(new Vector2(150f / 30f / 180f * Screen.height * 1f, 0f));
                yield return null;
            }
            yield return new WaitForSeconds(0.2f);
            Debug.Log($"[WarOfNyx][DevCapture] free look offset {router.FreeLookYaw:0}°, aim yaw {router.Yaw:0}°, camera yaw {router.CameraYaw:0}°");
            yield return Capture("freelook_1_behind");
            router.SetTouchFreeLook(false);
            yield return new WaitForSeconds(0.6f);
            Debug.Log($"[WarOfNyx][DevCapture] after release: free look offset {router.FreeLookYaw:0}°");
            yield return Capture("freelook_2_released");
        }

        // ------------------------------------------------------------------ arsenal and vehicles

        /// <summary>Every firearm and the war axe side-on in close-up, then two characters holding new weapons.</summary>
        private IEnumerator ArsenalShowcase()
        {
            var cam = Camera.main;
            if (cam == null)
                yield break;
            var follow = cam.GetComponent<ThirdPersonCamera>();
            if (follow != null)
                follow.enabled = false;
            foreach (var c in FindObjectsByTypeSafe<Offline.OfflineCombatant>())
                c.gameObject.SetActive(false);
            var stage = new Vector3(-30f, Ground(-30f, -60f) + 1.4f, -60f);
            foreach (var w in Core.Combat.WeaponCatalog.All)
            {
                if (w.IsMelee && w.id != Core.Combat.WeaponCatalog.WarAxe)
                    continue;
                var holder = new GameObject("Arsenal " + w.id).transform;
                holder.position = stage;
                holder.rotation = Quaternion.Euler(0f, 90f, w.IsMelee ? 90f : 0f);
                Effects.WeaponModelFactory.Build(w, holder, out _);
                float length = w.IsMelee ? 0.8f : w.id == Core.Combat.WeaponCatalog.ArcSniper ? 1.6f : w.id == Core.Combat.WeaponCatalog.NeonPistol || w.id == Core.Combat.WeaponCatalog.ViperRevolver ? 0.5f : 1.1f;
                var centre = stage + Vector3.right * (w.IsMelee ? 0f : length * 0.35f);
                cam.transform.position = centre + new Vector3(0.15f, 0.12f, -length * 0.95f);
                cam.transform.LookAt(centre);
                yield return new WaitForSeconds(0.25f);
                yield return Capture("arsenal_" + w.id);
                Destroy(holder.gameObject);
            }
            foreach (var (look, weaponId) in new[] { (1, Core.Combat.WeaponCatalog.VortexLmg), (3, Core.Combat.WeaponCatalog.TalonAutoShotgun),
                         (2, Core.Combat.WeaponCatalog.ArcSniper), (0, Core.Combat.WeaponCatalog.WarAxe) })
            {
                var (root, rig) = Puppet(look, weaponId, stage - Vector3.up * 1.4f);
                rig?.SetAiming(true);
                Frame(cam, root, 2.6f, frontish: true);
                yield return new WaitForSeconds(0.6f);
                yield return Capture($"arsenal_held_{weaponId}");
                Destroy(root.gameObject);
            }
        }

        /// <summary>
        /// The three vehicles parked (detail views), then the human drives a buggy (chase camera, speed log), runs over a
        /// bot placed in its path (health log), gets out, and a truck is destroyed (explosion and wreck).
        /// </summary>
        private IEnumerator VehicleShowcase()
        {
            var match = Offline.OfflineMatch.Instance;
            var cam = Camera.main;
            if (match == null || cam == null || match.Human == null)
                yield break;
            Debug.Log($"[WarOfNyx][DevCapture] vehicles parked on the map: {match.Vehicles.Count}, supply caches: {match.Crates.Count}");
            var follow = cam.GetComponent<ThirdPersonCamera>();
            var human = match.Human;
            human.Protection = default;
            while (!match.Unlocked)
                yield return null;

            // Parked showcase on open ground near the human.
            if (follow != null)
                follow.enabled = false;
            var basePos = human.Feet + human.transform.forward * 12f;
            var shown = new System.Collections.Generic.List<Offline.OfflineVehicle>();
            for (int type = 0; type < 3; type++) // the NYX ISLAND roster (the Nacre Basin vehicles get their own showcase)
            {
                var spot = basePos + human.transform.right * (type - 1) * 7f;
                var v = match.SpawnVehicle(type, type, new Vector3(spot.x, Ground(spot.x, spot.z), spot.z), human.Yaw + 30f);
                shown.Add(v);
            }
            yield return new WaitForSeconds(2f);
            foreach (var v in shown)
            {
                var c = v.transform.position + Vector3.up * 0.9f;
                foreach (var (label, offset) in new[] { ("front", new Vector3(3.2f, 1.2f, 5.2f)), ("rear", new Vector3(-3.6f, 1.6f, -5.4f)), ("detail", new Vector3(1.8f, 0.5f, 1.6f)) })
                {
                    cam.transform.position = c + v.transform.rotation * offset;
                    cam.transform.LookAt(c + (label == "detail" ? v.transform.rotation * new Vector3(0.9f, -0.3f, 1.2f) : Vector3.zero));
                    yield return new WaitForSeconds(0.3f);
                    yield return Capture($"vehicle_{v.Stats.Id}_{label}");
                }
            }

            // Drive the buggy with the chase camera.
            var buggy = shown[0];
            if (follow != null)
                follow.enabled = true;
            // Walk up to the driver's door (the authority checks the distance).
            human.Movement.Teleport(buggy.ExitPosition(0), buggy.Yaw);
            yield return new WaitForSeconds(0.2f);
            string reason = match.TryEnterVehicle(human, buggy);
            Debug.Log($"[WarOfNyx][DevCapture] enter buggy: {(reason ?? "ok")}, seat {human.Seat}");
            yield return new WaitForSeconds(0.6f);
            yield return Capture("drive_0_seated");
            // A bot stands 30 m ahead in the buggy's path.
            Offline.OfflineCombatant target = null;
            foreach (var c in match.Combatants)
                if (c != human && c.Alive)
                {
                    target = c;
                    break;
                }
            if (target != null)
            {
                var ahead = buggy.transform.position + buggy.transform.forward * 30f;
                target.Movement.Teleport(new Vector3(ahead.x, Ground(ahead.x, ahead.z) + 0.1f, ahead.z), 0f);
                target.Protection = default;
            }
            float health0 = target != null ? target.Health.Health : 0f;
            match.DevDriveInput = new Vector2(0f, 1f);
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSeconds(0.9f);
                Debug.Log($"[WarOfNyx][DevCapture] driving: {buggy.Kmh} km/h, grounded {buggy.Grounded}");
                yield return Capture($"drive_{i + 1}_speed_{buggy.Kmh}kmh");
            }
            // Hold the target still 14 m ahead of the moving buggy (bots dodge) and drive through it.
            if (target != null && target.Alive)
            {
                health0 = target.Health.Health;
                var hold = buggy.transform.position + buggy.transform.forward * 14f;
                hold.y = Ground(hold.x, hold.z) + 0.05f;
                for (float t = 0f; t < 2f && target.Alive && target.Health.Health >= health0; t += Time.deltaTime)
                {
                    target.Movement.Teleport(hold, 0f);
                    yield return null;
                }
                yield return Capture("drive_4b_run_over");
                Debug.Log($"[WarOfNyx][DevCapture] run-over at {buggy.Kmh} km/h: target health {health0:0} -> {target.Health.Health:0}, alive {target.Alive}");
            }
            match.DevDriveInput = new Vector2(0.8f, 0.7f);
            yield return new WaitForSeconds(1.2f);
            yield return Capture("drive_5_turning");
            match.DevDriveInput = new Vector2(0f, -1f);
            yield return new WaitForSeconds(2.5f);
            match.DevDriveInput = null;
            Debug.Log($"[WarOfNyx][DevCapture] braked to {buggy.Kmh} km/h");
            reason = match.TryExitVehicle(human);
            Debug.Log($"[WarOfNyx][DevCapture] exit: {(reason ?? "ok")}, in vehicle {human.Vehicle != null}, controller {human.Movement.Controller.enabled}");
            yield return new WaitForSeconds(0.8f);
            yield return Capture("drive_6_got_out");

            // Destroy the truck (damage from the human's gun, as if shot to pieces).
            var truck = shown[1];
            if (follow != null)
                follow.enabled = false;
            var tc = truck.transform.position + Vector3.up;
            cam.transform.position = tc + new Vector3(9f, 4f, 9f);
            cam.transform.LookAt(tc);
            match.ApplyVehicleDamage(human, truck, truck.Health - 1f);
            Debug.Log($"[WarOfNyx][DevCapture] truck health {truck.Health:0}, destroyed {truck.Destroyed}");
            match.ApplyVehicleDamage(human, truck, 50f);
            Debug.Log($"[WarOfNyx][DevCapture] truck health {truck.Health:0}, destroyed {truck.Destroyed}");
            yield return new WaitForSeconds(0.12f);
            yield return Capture("explosion_0");
            yield return new WaitForSeconds(0.35f);
            yield return Capture("explosion_1");
            yield return new WaitForSeconds(2.5f);
            yield return Capture("explosion_2_wreck");
        }

        // ------------------------------------------------------------------ character showcase

        /// <summary>A display character (styled body, animator, weapon rig) with no gameplay components.</summary>
        private static (Transform root, Effects.WeaponVisualRig rig) Puppet(int look, string weaponId, Vector3 position)
        {
            var root = new GameObject("Showcase puppet").transform;
            root.position = position;
            var visual = new GameObject("Visual (PLACEHOLDER)").transform;
            visual.SetParent(root, false);
            Effects.CharacterStyler.Apply(visual, WarOfNyx.Characters.CharacterRoster.Get(look));
            var rig = Effects.WeaponVisualRig.Attach(root, visual);
            rig?.ShowWeapon(Core.Combat.WeaponCatalog.Get(weaponId));
            return (root, rig);
        }

        /// <summary>
        /// The movement upgrade in a running match, on the real player through the match's own command path: sprint and
        /// the coast after releasing it, forward and sideways dodge-rolls filmed side-on frame by frame, rolls and jumps at
        /// 30 and 60 render FPS with the travel measured on the simulation ticks, how far the real follow camera moves
        /// vertically through a roll, and a hard landing.
        /// </summary>
        private IEnumerator MovementShowcase()
        {
            var match = Offline.OfflineMatch.Instance;
            var cam = Camera.main;
            if (match == null || cam == null || match.Human == null)
                yield break;
            var human = match.Human;
            var movement = human.Movement;
            var follow = cam.GetComponent<ThirdPersonCamera>();
            while (!match.Unlocked)
                yield return null;
            foreach (var c in FindObjectsByTypeSafe<Offline.OfflineCombatant>())
                if (c != human)
                    c.gameObject.SetActive(false); // only the player on the stage
            human.Protection = default;

            var stage = new Vector3(-30f, Ground(-30f, -60f), -60f);
            Vector3 previous = human.transform.position, rollFrom = Vector3.zero;
            float rollDistance = -1f, peak = float.MinValue, landImpact = 0f, landRecovery = 0f;
            int rollSteps = 0;
            System.Action<Core.Movement.MovementState> onStep = st =>
            {
                var now = human.transform.position;
                if (st.RollStartedThisStep)
                {
                    rollFrom = previous; // the start step already moved: measure from before it
                    rollSteps = 0;
                }
                if (st.Mode == Core.Movement.LocomotionMode.Rolling)
                    rollSteps++;
                if (st.RollEndedThisStep)
                {
                    var d = previous - rollFrom; // the roll's last move was the previous step
                    d.y = 0f;
                    rollDistance = d.magnitude;
                }
                if (st.LandedThisStep)
                {
                    landImpact = st.LandingImpact;
                    landRecovery = st.LandingRecoveryRemaining;
                }
                peak = Mathf.Max(peak, now.y);
                previous = now;
            };
            movement.Stepped += onStep;
            Core.Movement.MovementCommand Cmd(float x = 0f, float y = 0f, bool sprint = false, bool roll = false, bool jump = false) =>
                new Core.Movement.MovementCommand { MoveX = x, MoveY = y, SprintHeld = sprint, RollPressed = roll, JumpPressed = jump, Yaw = 0f, Pitch = 5f };
            void SideView(float distance = 4.2f)
            {
                var p = human.transform.position;
                cam.transform.position = p + new Vector3(distance, 1.15f, 0.6f);
                cam.transform.LookAt(p + Vector3.up * 0.75f);
            }
            void Reset()
            {
                match.DevMoveInput = Cmd();
                movement.Teleport(stage + Vector3.up * 0.05f, 0f);
                human.Router?.SetAim(0f, 5f);
            }

            if (follow != null)
                follow.enabled = false;
            Reset();
            yield return new WaitForSeconds(0.8f);
            SideView();
            yield return Capture("movement_01_stand");

            // Sprint, then release the stick: momentum carries.
            match.DevMoveInput = Cmd(y: 1f, sprint: true);
            for (float t = 0f; t < 1.6f; t += Time.deltaTime)
            {
                SideView();
                yield return null;
            }
            yield return Capture("movement_02_sprint");
            var releasedAt = human.transform.position;
            match.DevMoveInput = Cmd();
            for (float t = 0f; t < 1.2f; t += Time.deltaTime)
            {
                SideView();
                yield return null;
            }
            var coast = human.transform.position - releasedAt;
            coast.y = 0f;
            Debug.Log($"[WarOfNyx][DevCapture] movement: coast after releasing a sprint {coast.magnitude:0.00} m (target about 1.5 m)");

            // Forward roll, side-on, every frame (the frames make the roll clip).
            Reset();
            yield return new WaitForSeconds(0.6f);
            rollDistance = -1f;
            match.DevMoveInput = Cmd(roll: true);
            for (int k = 0; k < 26; k++)
            {
                SideView();
                yield return Capture($"movement_roll_forward_{k:00}");
                yield return new WaitForSeconds(0.03f);
            }
            Debug.Log($"[WarOfNyx][DevCapture] movement: forward roll {rollDistance:0.000} m over {rollSteps} ticks (target 2.0 m, 0.65 s = 39 ticks)");

            // Sideways roll (stick right, facing forward): the body turns to the roll and tumbles forward.
            Reset();
            yield return new WaitForSeconds(0.6f);
            rollDistance = -1f;
            match.DevMoveInput = Cmd(x: 1f, roll: true);
            for (int k = 0; k < 14; k++)
            {
                var p = human.transform.position;
                cam.transform.position = p + new Vector3(0.8f, 1.2f, 4.6f);
                cam.transform.LookAt(p + Vector3.up * 0.75f);
                yield return Capture($"movement_roll_side_{k:00}");
                yield return new WaitForSeconds(0.05f);
            }
            Debug.Log($"[WarOfNyx][DevCapture] movement: sideways roll {rollDistance:0.000} m");

            // The same roll and a jump at 30 and 60 render FPS (the simulation tick stays 60 Hz).
            int vSync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            foreach (int fps in new[] { 30, 60 })
            {
                Application.targetFrameRate = fps;
                Reset();
                yield return new WaitForSeconds(0.6f);
                rollDistance = -1f;
                int frames = 0;
                match.DevMoveInput = Cmd(roll: true);
                for (float t = 0f; t < 1f; t += Time.deltaTime)
                {
                    frames++;
                    SideView();
                    yield return null;
                }
                Debug.Log($"[WarOfNyx][DevCapture] movement: at {fps} FPS ({frames} frames in 1 s) the roll travelled {rollDistance:0.000} m");
                Reset();
                yield return new WaitForSeconds(0.6f);
                float floor = human.transform.position.y;
                peak = float.MinValue;
                match.DevMoveInput = Cmd(jump: true);
                for (float t = 0f; t < 1.2f; t += Time.deltaTime)
                {
                    SideView();
                    yield return null;
                }
                Debug.Log($"[WarOfNyx][DevCapture] movement: at {fps} FPS the jump peaked {peak - floor:0.000} m above the ground (setting {movement.Settings.jumpHeight:0.00} m)");
            }
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = vSync;

            // The real follow camera through a roll: how much does it move vertically?
            if (follow != null)
            {
                Reset();
                follow.enabled = true;
                yield return new WaitForSeconds(1f);
                float camLow = float.MaxValue, camHigh = float.MinValue;
                match.DevMoveInput = Cmd(roll: true);
                for (float t = 0f; t < 0.9f; t += Time.deltaTime)
                {
                    float y = cam.transform.position.y - human.transform.position.y;
                    camLow = Mathf.Min(camLow, y);
                    camHigh = Mathf.Max(camHigh, y);
                    if (t > 0.3f && t - Time.deltaTime <= 0.3f)
                        yield return Capture("movement_ingame_roll");
                    yield return null;
                }
                Debug.Log($"[WarOfNyx][DevCapture] movement: follow camera height range during a roll {(camHigh - camLow) * 100f:0.0} cm");
                follow.enabled = false;
            }

            // A hard landing from 6 m.
            Reset();
            yield return new WaitForSeconds(0.5f);
            landImpact = 0f;
            movement.Teleport(stage + Vector3.up * 6f, 0f);
            for (float t = 0f; t < 1.6f; t += Time.deltaTime)
            {
                SideView(5f);
                if (landImpact > 0f && t > 0f)
                {
                    yield return Capture("movement_hard_landing");
                    break;
                }
                yield return null;
            }
            Debug.Log($"[WarOfNyx][DevCapture] movement: landing from 6 m: impact {landImpact:0.0} m/s, recovery {landRecovery:0.00} s");

            movement.Stepped -= onStep;
            match.DevMoveInput = null;
        }

        /// <summary>
        /// Characters whose look comes from a supplied model (ArtSource import), in the running game: the player as
        /// that character with the HUD, then each one close up (front, three-quarter, back, face) and in motion with a
        /// rifle (walk, run, sprint, aiming), a pistol, and a katana combo.
        /// </summary>
        private IEnumerator ImportedShowcase()
        {
            var cam = Camera.main;
            if (cam == null)
                yield break;
            yield return new WaitForSeconds(1.5f);
            yield return Capture("imported_player_ingame");
            var follow = cam.GetComponent<ThirdPersonCamera>();
            if (follow != null)
                follow.enabled = false;
            foreach (var c in FindObjectsByTypeSafe<Offline.OfflineCombatant>())
                c.gameObject.SetActive(false);
            var start = new Vector3(-30f, Ground(-30f, -60f), -60f);
            float fov = cam.fieldOfView;
            for (int id = 0; id < WarOfNyx.Characters.CharacterRoster.Count; id++)
            {
                var look = WarOfNyx.Characters.CharacterRoster.Get(id);
                var profile = Characters.SkinnedCharacterLoader.ProfileFor(look);
                if (profile == null || profile.artSource == null || !profile.artSource.StartsWith("Imported"))
                    continue;
                Debug.Log($"[WarOfNyx][DevCapture] imported look {look.Name}: {profile.artSource}; {profile.credit}");
                var (root, rig) = Puppet(id, Core.Combat.WeaponCatalog.Nx7AssaultRifle, start);
                cam.fieldOfView = 32f;
                yield return new WaitForSeconds(0.8f);
                foreach (var (label, offset, height) in new[]
                         {
                             ("front", new Vector3(0f, 0f, 3.4f), 1.0f), ("three_quarter", new Vector3(2.4f, 0f, 2.4f), 1.0f),
                             ("side", new Vector3(3.4f, 0f, 0.2f), 1.0f), ("back", new Vector3(0.6f, 0f, -3.4f), 1.0f),
                             ("face", new Vector3(0.2f, 0f, 1.0f), profile.headHeight),
                         })
                {
                    cam.transform.position = root.position + offset + Vector3.up * (height + (label == "face" ? 0.03f : 0.15f));
                    cam.transform.LookAt(root.position + Vector3.up * height);
                    yield return new WaitForSeconds(0.3f);
                    yield return Capture($"imported_{look.Name}_{label}");
                }
                Destroy(root.gameObject);
                foreach (var (label, speed, weapon, aim) in new[]
                         {
                             ("walk_rifle", 1.8f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                             ("run_rifle", 4.2f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                             ("sprint_rifle", 6.6f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                             ("aim_walk_rifle", 1.6f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, true),
                             ("run_pistol", 4.2f, Core.Combat.WeaponCatalog.NeonPistol, false),
                             ("run_katana", 4.2f, Core.Combat.WeaponCatalog.Katana, false),
                         })
                {
                    var (mover, moverRig) = Puppet(id, weapon, start);
                    moverRig?.SetAiming(aim);
                    float t = 0f;
                    while (t < 1.3f)
                    {
                        t += Time.deltaTime;
                        mover.position += Vector3.forward * speed * Time.deltaTime;
                        mover.position = new Vector3(mover.position.x, Ground(mover.position.x, mover.position.z), mover.position.z);
                        cam.transform.position = mover.position + new Vector3(3.2f, 1.15f, 1.1f);
                        cam.transform.LookAt(mover.position + Vector3.up * 0.95f);
                        yield return null;
                    }
                    yield return Capture($"imported_{look.Name}_{label}");
                    Destroy(mover.gameObject);
                }
                var katana = Core.Combat.WeaponCatalog.Get(Core.Combat.WeaponCatalog.Katana);
                var combo = Core.Combat.MeleeRules.Combo(katana);
                {
                    var (fighter, fighterRig) = Puppet(id, Core.Combat.WeaponCatalog.Katana, start);
                    Frame(cam, fighter, 3.4f, frontish: true);
                    yield return new WaitForSeconds(0.5f);
                    yield return Capture($"imported_{look.Name}_katana_guard");
                    fighterRig?.PlaySwing(combo[0], katana);
                    yield return new WaitForSeconds(katana.meleeWindup * combo[0].WindupMultiplier + 0.07f);
                    yield return Capture($"imported_{look.Name}_katana_strike");
                    Destroy(fighter.gameObject);
                }
            }
            cam.fieldOfView = fov;
        }

        /// <summary>
        /// Gaits and combat poses on display characters on the core plaza, filmed side-on: idle / walk / run /
        /// sprint with a rifle, running with a katana, aiming, reloading, and every katana combo attack.
        /// </summary>
        private IEnumerator CharacterShowcase()
        {
            var cam = Camera.main;
            if (cam == null)
                yield break;
            var follow = cam.GetComponent<ThirdPersonCamera>();
            if (follow != null)
                follow.enabled = false;
            // Clear the stage: hide the match's characters so only the puppet is filmed.
            foreach (var c in FindObjectsByTypeSafe<Offline.OfflineCombatant>())
                c.gameObject.SetActive(false);

            var start = new Vector3(-30f, Ground(-30f, -60f), -60f);
            foreach (var (label, speed, weapon, aim) in new[]
                     {
                         ("idle_rifle", 0f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                         ("walk_rifle", 1.8f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                         ("run_rifle", 4.2f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                         ("sprint_rifle", 6.6f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, false),
                         ("aim_walk_rifle", 1.6f, Core.Combat.WeaponCatalog.Nx7AssaultRifle, true),
                         ("run_katana", 4.2f, Core.Combat.WeaponCatalog.Katana, false),
                         ("sprint_katana", 6.6f, Core.Combat.WeaponCatalog.Katana, false),
                         ("run_pistol", 4.2f, Core.Combat.WeaponCatalog.NeonPistol, false),
                     })
            {
                var (root, rig) = Puppet(_index % 4, weapon, start);
                rig?.SetAiming(aim);
                float t = 0f;
                int shot = 0;
                while (shot < 3)
                {
                    float dt = Time.deltaTime;
                    t += dt;
                    root.position += Vector3.forward * speed * dt;
                    root.position = new Vector3(root.position.x, Ground(root.position.x, root.position.z), root.position.z);
                    var side = root.position + new Vector3(3.6f, 1.1f, 0.4f);
                    cam.transform.position = side;
                    cam.transform.LookAt(root.position + Vector3.up * 0.95f);
                    if (t > 1.2f + shot * 0.13f)
                    {
                        yield return Capture($"char_{label}_{shot}");
                        shot++;
                    }
                    else
                    {
                        yield return null;
                    }
                }
                Destroy(root.gameObject);
            }

            // Reload and the katana / energy blade combos, standing.
            {
                var (root, rig) = Puppet(1, Core.Combat.WeaponCatalog.Nx7AssaultRifle, start);
                Frame(cam, root, 3.2f);
                yield return new WaitForSeconds(0.5f);
                rig?.PlayReload();
                yield return new WaitForSeconds(0.45f);
                yield return Capture("char_reload");
                Destroy(root.gameObject);
            }
            foreach (var weaponId in new[] { Core.Combat.WeaponCatalog.Katana, Core.Combat.WeaponCatalog.EnergyBlade })
            {
                var weaponStats = Core.Combat.WeaponCatalog.Get(weaponId);
                var combo = Core.Combat.MeleeRules.Combo(weaponStats);
                for (int step = 0; step < combo.Length; step++)
                {
                    var (root, rig) = Puppet(2, weaponId, start);
                    Frame(cam, root, 3.4f, frontish: true);
                    yield return new WaitForSeconds(0.4f);
                    rig?.PlaySwing(combo[step], weaponStats);
                    float windup = weaponStats.meleeWindup * combo[step].WindupMultiplier;
                    yield return new WaitForSeconds(windup * 0.9f);
                    yield return Capture($"char_{weaponId}_{combo[step].Pattern}_a_windup");
                    yield return new WaitForSeconds(windup * 0.1f + 0.07f);
                    yield return Capture($"char_{weaponId}_{combo[step].Pattern}_b_strike");
                    yield return new WaitForSeconds(0.1f);
                    yield return Capture($"char_{weaponId}_{combo[step].Pattern}_c_follow");
                    Destroy(root.gameObject);
                }
            }
        }

        private static void Frame(Camera cam, Transform target, float distance, bool frontish = false)
        {
            var offset = frontish ? new Vector3(distance * 0.75f, 1.2f, distance * 0.65f) : new Vector3(distance, 1.1f, 0.4f);
            cam.transform.position = target.position + offset;
            cam.transform.LookAt(target.position + Vector3.up * 1f);
        }

        private static T[] FindObjectsByTypeSafe<T>() where T : Component
        {
            var list = new System.Collections.Generic.List<T>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                list.AddRange(root.GetComponentsInChildren<T>(true));
            return list.ToArray();
        }

        private IEnumerator View(Camera cam, float x, float z, float tx, float tz, float eye, string name)
        {
            cam.transform.position = new Vector3(x, Ground(x, z) + eye, z);
            cam.transform.LookAt(new Vector3(tx, Ground(tx, tz) + 1.2f, tz));
            yield return new WaitForSeconds(0.5f);
            yield return Capture(name);
        }

        /// <summary>24-bit bottom-up BMP from RGB24 rows (Unity's ReadPixels rows are bottom-up too).</summary>
        private static void WriteBmp(string path, int width, int height, byte[] rgb)
        {
            int stride = (width * 3 + 3) & ~3;
            int size = 54 + stride * height;
            using var stream = new FileStream(path, FileMode.Create);
            using var w = new BinaryWriter(stream);
            w.Write((byte)'B'); w.Write((byte)'M'); w.Write(size); w.Write(0); w.Write(54);
            w.Write(40); w.Write(width); w.Write(height); w.Write((short)1); w.Write((short)24);
            w.Write(0); w.Write(stride * height); w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);
            var row = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 3;
                    row[x * 3] = rgb[i + 2];     // B
                    row[x * 3 + 1] = rgb[i + 1]; // G
                    row[x * 3 + 2] = rgb[i];     // R
                }
                w.Write(row);
            }
        }

        private static float Ground(float x, float z) =>
            Physics.Raycast(new Vector3(x, 300f, z), Vector3.down, out var hit, 600f, ~(1 << 2 | World.EnvironmentLayers.FoliageMask), QueryTriggerInteraction.Ignore)
                ? hit.point.y
                : 6f;

        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_folder, $"{++_index:00}_{name}.bmp");
            // Read the back buffer and write an uncompressed BMP: the ScreenCapture / ImageConversion
            // modules aren't part of the game, and a developer tool shouldn't add them.
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            texture.Apply();
            WriteBmp(path, texture.width, texture.height, texture.GetRawTextureData());
            Destroy(texture);
            Debug.Log($"[WarOfNyx][DevCapture] {path}");
        }
    }
}
