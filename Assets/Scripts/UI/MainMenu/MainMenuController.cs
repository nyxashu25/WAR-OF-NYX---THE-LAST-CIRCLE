using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WarOfNyx.App;
using WarOfNyx.Core.Events;
using WarOfNyx.Core.Flow;
using WarOfNyx.Core.Match;
using WarOfNyx.Core.Networking;
using WarOfNyx.Core.Offline;
using WarOfNyx.Platform;
using WarOfNyx.Settings;
using WarOfNyx.UI.Common;
using WarOfNyx.UI.Lobby;

namespace WarOfNyx.UI.MainMenu
{
    /// <summary>
    /// Main menu (spec 19 + 38.1/38.2/38.3). Builds its UI from code at startup.
    ///
    /// Purely client-side presentation. Features that do not exist yet are shown disabled
    /// or answer with an explicit "arrives in Phase N" notice — nothing pretends to work.
    ///
    /// Screens: Home (the Tideglass Boathouse lobby when its generated room exists, otherwise the flat menu),
    /// Offline setup (Ghost Protocol), Settings, Online, Characters (the suit panel), Profile.
    /// </summary>
    public sealed class MainMenuController : MonoBehaviour
    {
        private enum MenuScreen { Home, OfflineSetup, Settings, Online, Characters, Profile }

        /// <summary>Lobby play modes (UserSettingsData.lobbyMode).</summary>
        private const int ModeOffline = 0, ModeOnline = 1, ModePractice = 2, ModeCount = 3;
        private static readonly string[] ModeNames = { "OFFLINE BATTLE ROYALE", "ONLINE BATTLE ROYALE", "PRACTICE ARENA" };

        private static readonly string[] DifficultyBlurbs =
        {
            "Basic tactics, slow reactions, rare cover use. Good for learning the circle.",
            "Moderate tactics, some cover and limited flanking.",
            "Fast, proactive bots that flank, use cover and plan the circle early.",
            "Very high tactical intelligence. Strategic flanking, excellent healing and circle planning. " +
            "Fast but humanly plausible reactions, high but imperfect aim. No wallhacks, no infinite ammo.",
        };

        private readonly Dictionary<MenuScreen, GameObject> _screens = new Dictionary<MenuScreen, GameObject>();
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        private MenuScreen _current;
        private Text _connectionText;
        private Text _noticeText;
        private float _noticeHideAt;
        private MenuButton _onlineButton;
        private MenuBackgroundAnimator _background;

        // The boathouse lobby (null when the generated room is missing: the flat menu is used instead).
        private BoathouseStage _stage;
        private LobbyHome _lobby;
        private Image _panelBackdrop, _suitBackdrop;
        private bool _launching;

        // Offline setup state
        private OfflineMatchSettings _offline;
        private int _maxBots;
        private readonly List<(int count, MenuButton button)> _botButtons = new List<(int, MenuButton)>();
        private readonly List<(BotDifficulty difficulty, MenuButton button)> _difficultyButtons = new List<(BotDifficulty, MenuButton)>();
        private Text _offlineSummary;
        private Text _difficultyBlurb;
        private Text _capacityNote;

        // Online state
        private InputField _nameInput;
        private InputField _roomInput;
        private Text _onlineStatus;
        private readonly List<MenuButton> _onlineActions = new List<MenuButton>();
        private MenuButton _quickMatchButton;
        private MenuButton _cancelQueueButton;
        private MenuButton _offlineOfferButton;
        private GameObject _queueRow;
        private Text _queueStatus;
        private MatchmakingQueue _queue;
        private bool _attemptInFlight;

        // Settings state
        private readonly List<(GraphicsQualityTier tier, MenuButton button)> _qualityButtons = new List<(GraphicsQualityTier, MenuButton)>();
        private readonly List<Action> _settingsRefreshers = new List<Action>();

        private void Start()
        {
            AppServices.EnsureInitialized();
            UiFactory.EnsureEventSystem();

            _maxBots = DeviceCapabilityService.MaxOfflineBots;
            _offline = AppServices.UserSettings
                .GetOfflineSettings(AppServices.Config.DefaultOfflineSettings)
                .ClampToCapacity(_maxBots);

            BuildUi();
            Show(MenuScreen.Home);

            _subscriptions.Add(AppServices.Events.Subscribe<ConnectivityChanged>(_ => RefreshConnectivity()));
            _subscriptions.Add(AppServices.Events.Subscribe<BackRequested>(_ => OnBack()));
            RefreshConnectivity();

            var session = OnlineServices.Session;
            if (session != null)
            {
                session.StateChanged += OnSessionStateChanged;
                // Back from a session that ended badly (kicked, server gone, failed join): say why.
                if (session.State == OnlineSessionState.Failed && !string.IsNullOrEmpty(session.LastError))
                    Notify(session.LastError, 7f);
            }
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions)
                s.Dispose();
            _subscriptions.Clear();
            if (OnlineServices.Session != null)
                OnlineServices.Session.StateChanged -= OnSessionStateChanged;
        }

        private void OnSessionStateChanged(OnlineSessionState state)
        {
            if (_current == MenuScreen.Online)
                RefreshOnline();
        }

        private void Update()
        {
            if (_noticeText != null && _noticeText.enabled && Time.unscaledTime >= _noticeHideAt)
                _noticeText.enabled = false;

            UpdateQuickMatch();
        }

        // ------------------------------------------------------------------ Quick Match queue (Phase 4)

        private void OnQuickMatchPressed()
        {
            if (!OnlineServices.IsAvailable || (_queue != null && _queue.IsActive))
                return;

            SaveName();
            _queue = new MatchmakingQueue(AppServices.Config.matchmakingOfflineOfferSeconds);
            _queue.Start(Time.unscaledTime);
            _queueRow.SetActive(true);
            _offlineOfferButton.Button.gameObject.SetActive(false);
            RefreshOnline();
        }

        private void UpdateQuickMatch()
        {
            if (_queue == null || !_queue.IsActive || _queueStatus == null)
                return;

            float now = Time.unscaledTime;
            if (_queue.ShouldAttempt(now) && !_attemptInFlight)
            {
                _queue.ReportAttemptStarted();
                RunQuickMatchAttempt();
            }

            int seconds = Mathf.FloorToInt(_queue.Elapsed(now));
            _queueStatus.text = $"SEARCHING FOR A MATCH  {seconds / 60}:{seconds % 60:00}   (attempt {_queue.Attempts})" +
                                (string.IsNullOrEmpty(_queue.LastFailure) ? string.Empty : "\n" + _queue.LastFailure);
            if (_lobby != null)
                _lobby.SetQueue(true, $"SEARCHING  {seconds / 60}:{seconds % 60:00}" + (string.IsNullOrEmpty(_queue.LastFailure) ? string.Empty : "\n" + _queue.LastFailure));

            // Spec 38.2: offer offline play, but never switch on the player's behalf.
            bool offer = _queue.ShouldOfferOffline(now);
            if (_offlineOfferButton.Button.gameObject.activeSelf != offer)
                _offlineOfferButton.Button.gameObject.SetActive(offer);
        }

        private async void RunQuickMatchAttempt()
        {
            var session = OnlineServices.Session;
            _attemptInFlight = true;
            bool joined = false;
            try
            {
                joined = await session.QuickMatchAsync();
            }
            finally
            {
                _attemptInFlight = false;
            }

            if (this == null)
                return; // joined: the lobby scene replaced the menu

            if (_queue == null || !_queue.IsActive)
            {
                if (joined)
                    await session.LeaveAsync(); // cancelled while the join was in flight
                return;
            }

            if (joined)
                _queue.ReportJoined();
            else
                _queue.ReportAttemptFailed(Time.unscaledTime, string.IsNullOrEmpty(session.LastError) ? "No open match yet." : session.LastError);
        }

        private void CancelQuickMatch()
        {
            _queue?.Cancel();
            if (_lobby != null)
                _lobby.SetQueue(false, string.Empty);
            if (_queueRow != null)
                _queueRow.SetActive(false);
            if (_queueStatus != null)
                _queueStatus.text = string.Empty;
            RefreshOnline();
        }

        private void OnOfflineOfferPressed()
        {
            CancelQuickMatch();
            Show(MenuScreen.OfflineSetup);
        }

        // ------------------------------------------------------------------ UI construction

        private void BuildUi()
        {
            var canvas = UiFactory.CreateCanvas("MainMenuCanvas");
            canvas.transform.SetParent(transform, false);

            // The 3-D boathouse first: the lobby is interactive as soon as the room and the operator are on screen.
            _stage = BoathouseStage.TryCreate(Camera.main);

            var bg = UiFactory.CreatePanel("Background", canvas.transform, NyxPalette.HudBackground);
            UiFactory.Stretch(bg.rectTransform);

            _background = gameObject.AddComponent<MenuBackgroundAnimator>();
            _background.ReduceFlashing = AppServices.UserSettings.Data.reduceFlashing;
            _background.Build(bg.rectTransform);
            if (_stage != null)
            {
                bg.gameObject.SetActive(false);
                _background.enabled = false;
            }

            // Panels open over the live boathouse: a dim backdrop, or only the right side for the suit panel so the
            // operator stays in view while gear is browsed.
            _panelBackdrop = UiFactory.CreatePanel("PanelBackdrop", canvas.transform, new Color(0.015f, 0.03f, 0.035f, 0.82f), raycastTarget: true);
            UiFactory.Stretch(_panelBackdrop.rectTransform);
            _panelBackdrop.gameObject.SetActive(false);
            _suitBackdrop = UiFactory.CreatePanel("SuitBackdrop", canvas.transform, new Color(0.015f, 0.03f, 0.035f, 0.84f), raycastTarget: true);
            UiFactory.Anchor(_suitBackdrop.rectTransform, new Vector2(0.42f, 0f), Vector2.one);
            _suitBackdrop.gameObject.SetActive(false);

            var safe = UiFactory.CreateRect("SafeArea", canvas.transform);
            UiFactory.Stretch(safe);
            safe.gameObject.AddComponent<SafeAreaFitter>();

            _screens[MenuScreen.Home] = _stage != null ? BuildLobbyHome(safe) : BuildHome(safe);
            _screens[MenuScreen.OfflineSetup] = BuildOfflineSetup(safe);
            _screens[MenuScreen.Settings] = BuildSettings(safe);
            _screens[MenuScreen.Online] = BuildOnline(safe);
            _screens[MenuScreen.Characters] = BuildCharacters(safe);
            _screens[MenuScreen.Profile] = BuildProfile(safe);

            _noticeText = UiFactory.CreateText(safe, string.Empty, 30, NyxPalette.VictoryGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            var noticeRect = _noticeText.rectTransform;
            // Over the boathouse the bottom strip belongs to PLAY: notices sit high in the middle instead.
            noticeRect.anchorMin = _stage != null ? new Vector2(0.3f, 0.8f) : new Vector2(0.05f, 0.01f);
            noticeRect.anchorMax = _stage != null ? new Vector2(0.7f, 0.9f) : new Vector2(0.95f, 0.09f);
            noticeRect.offsetMin = noticeRect.offsetMax = Vector2.zero;
            var noticeShadow = _noticeText.gameObject.AddComponent<Outline>();
            noticeShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            noticeShadow.effectDistance = new Vector2(2f, -2f);
            _noticeText.enabled = false;
        }

        private GameObject BuildHome(RectTransform parent)
        {
            var root = UiFactory.CreateRect("HomeScreen", parent);
            UiFactory.Stretch(root);

            // Left: logo, taglines, connection status.
            var brand = UiFactory.CreateRect("Brand", root);
            UiFactory.Anchor(brand, new Vector2(0.05f, 0.12f), new Vector2(0.50f, 0.92f));
            UiFactory.AddVerticalLayout(brand.gameObject, 8f, null, TextAnchor.MiddleLeft);

            var cfg = AppServices.Config;
            var logo = UiFactory.CreateText(brand, cfg.gameTitle, 120, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 140f);
            var outline = logo.gameObject.AddComponent<Outline>();
            outline.effectColor = NyxPalette.NyxPurple;
            outline.effectDistance = new Vector2(4f, -4f);

            UiFactory.CreateText(brand, cfg.subtitle, 64, NyxPalette.Crimson, TextAnchor.MiddleLeft, FontStyle.Bold, 80f);
            UiFactory.CreateText(brand, cfg.tagline, 40, NyxPalette.ElectricCyan, TextAnchor.MiddleLeft, FontStyle.Bold, 56f);
            UiFactory.CreateText(brand, cfg.secondaryTagline, 28, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Italic, 44f);
            UiFactory.CreateRect("Spacer", brand).gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
            _connectionText = UiFactory.CreateText(brand, "Checking connection...", 28, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal, 90f);
            UiFactory.CreateText(brand, $"v{Application.version}  |  Development build - online battle royale (Fusion) + Practice Arena",
                22, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal, 34f);

            // Right: mode buttons and secondary menu.
            var menu = UiFactory.CreateRect("Menu", root);
            UiFactory.Anchor(menu, new Vector2(0.56f, 0.10f), new Vector2(0.95f, 0.92f));
            UiFactory.AddVerticalLayout(menu.gameObject, 14f, null, TextAnchor.MiddleCenter);

            _onlineButton = UiFactory.CreateButton(menu, "ONLINE BATTLE ROYALE", OnOnlinePressed, 110f, 38);
            UiFactory.CreateButton(menu, "OFFLINE BATTLE ROYALE", () => Show(MenuScreen.OfflineSetup), 110f, 38);
            UiFactory.CreateButton(menu, "PRACTICE ARENA", OnPracticePressed, 96f, 34);

            var row = UiFactory.CreateRow("SecondaryRow", menu, 80f, 14f);
            UiFactory.CreateButton(row, "CHARACTERS", () => Show(MenuScreen.Characters), 80f, 26);
            UiFactory.CreateButton(row, "LOADOUTS", null, 80f, 26).Interactable = false;
            UiFactory.CreateButton(row, "PROFILE", null, 80f, 26).Interactable = false;

            var row2 = UiFactory.CreateRow("SystemRow", menu, 80f, 14f);
            UiFactory.CreateButton(row2, "SETTINGS", () => Show(MenuScreen.Settings), 80f, 28);
            UiFactory.CreateButton(row2, "EXIT", Quit, 80f, 28);

            return root.gameObject;
        }

        // ------------------------------------------------------------------ Tideglass Boathouse lobby (home)

        private GameObject BuildLobbyHome(RectTransform parent)
        {
            var actions = new LobbyHome.Actions
            {
                Play = OnLobbyPlay,
                Cancel = CancelQuickMatch,
                Suit = () => Show(MenuScreen.Characters),
                Armory = () => Notify("ARMORY: the level-gated arsenal and the gun builder come next. Not available yet.", 6f),
                Achievements = () => Notify("BADGES: achievements arrive with the match results screen. Not available yet.", 6f),
                Profile = () => Show(MenuScreen.Profile),
                Settings = () => Show(MenuScreen.Settings),
                ToggleAudio = ToggleMute,
                ModeOptions = OnModeOptions,
                CycleMode = CycleMode,
                CycleMap = CycleMap,
            };
            _lobby = LobbyHome.Build(parent, _stage, actions);
            _lobby.SetTileReady(0, true);
            _lobby.SetTileReady(1, false);
            _lobby.SetTileReady(2, false);
            _stage.OperatorTapped += () =>
            {
                if (_current == MenuScreen.Home)
                    Show(MenuScreen.Characters);
            };
            RefreshLobby();
            return _lobby.gameObject;
        }

        private int LobbyMode
        {
            get
            {
                int mode = AppServices.UserSettings.Data.lobbyMode;
                return mode >= 0 && mode < ModeCount ? mode : ModeOffline;
            }
        }

        private void RefreshLobby()
        {
            if (_lobby == null)
                return;
            var data = AppServices.UserSettings.Data;
            var profile = PlayerProfileStore.Load();
            _lobby.SetProfile(data.playerName, profile.Level, !string.IsNullOrEmpty(profile.equippedBadge));
            _lobby.SetAudio(data.masterVolume <= 0.001f);
            bool online = AppServices.Connectivity != null && AppServices.Connectivity.Status == ConnectivityStatus.Online;
            switch (LobbyMode)
            {
                case ModeOnline:
                    _lobby.SetMode(ModeNames[ModeOnline], "SERVER MAP ROTATION",
                        !OnlineServices.IsAvailable ? "ONLINE MODULE NOT INSTALLED (Photon Fusion SDK)"
                        : online ? "QUICK MATCH  ·  PUBLIC DEDICATED SERVERS" : "NEEDS AN INTERNET CONNECTION");
                    _lobby.SetPlayAvailable(OnlineServices.IsAvailable && online, OnlineServices.IsAvailable && online ? "PLAY" : "UNAVAILABLE");
                    break;
                case ModePractice:
                    _lobby.SetMode(ModeNames[ModePractice], "PRACTICE ARENA", "SOLO  ·  MOVEMENT AND TARGETS  ·  NO RESULTS RECORDED");
                    _lobby.SetPlayAvailable(Application.CanStreamedLevelBeLoaded(AppServices.Config.practiceArenaScene), "PLAY");
                    break;
                default:
                    _offline = AppServices.UserSettings.GetOfflineSettings(AppServices.Config.DefaultOfflineSettings).ClampToCapacity(_maxBots);
                    _lobby.SetMode(ModeNames[ModeOffline], data.offlineMap == 1 ? "TRAINING ARENA  ·  120 m" : "NYX ISLAND  ·  1.2 km",
                        $"{_offline.BotCount} BOTS  ·  {_offline.Difficulty.DisplayName().ToUpperInvariant()}  ·  PRACTICE, NOT RANKED   >");
                    string scene = data.offlineMap == 1 ? AppServices.Config.ghostProtocolScene : AppServices.Config.nyxIslandScene;
                    _lobby.SetPlayAvailable(Application.CanStreamedLevelBeLoaded(scene), "PLAY");
                    break;
            }
        }

        private void CycleMode(int step)
        {
            if (_queue != null && _queue.IsActive)
                return; // the mode is locked while searching
            var data = AppServices.UserSettings.Data;
            data.lobbyMode = ((LobbyMode + step) % ModeCount + ModeCount) % ModeCount;
            AppServices.UserSettings.Save();
            RefreshLobby();
        }

        private void CycleMap(int step)
        {
            if (_queue != null && _queue.IsActive)
                return;
            switch (LobbyMode)
            {
                case ModeOffline:
                    var data = AppServices.UserSettings.Data;
                    data.offlineMap = data.offlineMap == 1 ? 0 : 1;
                    AppServices.UserSettings.Save();
                    RefreshLobby();
                    break;
                case ModeOnline:
                    Notify("Online matches use the servers' map rotation.");
                    break;
                default:
                    Notify("The practice arena has one map.");
                    break;
            }
        }

        private void OnModeOptions()
        {
            if (LobbyMode == ModeOffline)
                Show(MenuScreen.OfflineSetup);
            else if (LobbyMode == ModeOnline)
                OnOnlinePressed();
        }

        /// <summary>PLAY: starts the selected mode once (a second tap or a tap during the load does nothing).</summary>
        private void OnLobbyPlay()
        {
            if (_launching || (_queue != null && _queue.IsActive))
                return;
            switch (LobbyMode)
            {
                case ModeOnline:
                    if (!OnlineServices.IsAvailable)
                    {
                        Notify(OnlineServices.UnavailableMessage, 7f);
                        return;
                    }
                    OnQuickMatchPressed();
                    if (_queue != null && _queue.IsActive)
                        _lobby.SetQueue(true, "SEARCHING  0:00");
                    break;
                case ModePractice:
                    OnPracticePressed();
                    break;
                default:
                    OnStartOffline();
                    break;
            }
        }

        /// <summary>Audio button: mutes everything, or restores the volume it had before.</summary>
        private void ToggleMute()
        {
            var data = AppServices.UserSettings.Data;
            if (data.masterVolume > 0.001f)
            {
                PlayerPrefs.SetFloat("won.audio.unmute", data.masterVolume);
                data.masterVolume = 0f;
            }
            else
            {
                data.masterVolume = Mathf.Clamp(PlayerPrefs.GetFloat("won.audio.unmute", 1f), 0.1f, 1f);
            }
            AudioListener.volume = data.masterVolume;
            AppServices.UserSettings.Save();
            RefreshLobby();
            RefreshSettings();
        }

        // ------------------------------------------------------------------ PROFILE screen

        private InputField _callsignInput;
        private Text _profileLevel, _profileBadge, _profileOffline, _profileOnline;

        private GameObject BuildProfile(RectTransform parent)
        {
            var root = UiFactory.CreateRect("ProfileScreen", parent);
            UiFactory.Anchor(root, new Vector2(0.08f, 0.08f), new Vector2(0.92f, 0.95f));
            UiFactory.AddVerticalLayout(root.gameObject, 12f, null, TextAnchor.UpperCenter);
            UiFactory.CreateText(root, "PROFILE", 64, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 80f);
            UiFactory.CreateText(root, "CALLSIGN", 26, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 36f);
            var row = UiFactory.CreateRow("CallsignRow", root, 84f, 14f);
            _callsignInput = UiFactory.CreateInputField(row, "YOUR CALLSIGN", PlayerNames.MaxLength);
            UiFactory.AddLayoutElement(_callsignInput.gameObject, 84f, 3f);
            var save = UiFactory.CreateButton(row, "SAVE", SaveCallsign, 84f, 30);
            UiFactory.AddLayoutElement(save.Button.gameObject, 84f, 1f);
            _profileLevel = UiFactory.CreateText(root, string.Empty, 34, NyxPalette.VictoryGold, TextAnchor.MiddleLeft, FontStyle.Bold, 50f);
            _profileBadge = UiFactory.CreateText(root, string.Empty, 24, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Normal, 40f);
            UiFactory.CreateText(root, "OFFLINE PRACTICE RECORD (this device, not ranked)", 24, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 36f);
            _profileOffline = UiFactory.CreateText(root, string.Empty, 24, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Normal, 40f);
            UiFactory.CreateText(root, "ONLINE RECORD (server-reported results)", 24, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 36f);
            _profileOnline = UiFactory.CreateText(root, string.Empty, 24, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Normal, 40f);
            UiFactory.CreateText(root, "XP and badges come from match results; the results screen that grants them is being built next.",
                22, NyxPalette.TextMuted, TextAnchor.UpperLeft, FontStyle.Italic, 40f);
            var actions = UiFactory.CreateRow("Actions", root, 90f, 20f);
            UiFactory.CreateButton(actions, "BACK", () => Show(MenuScreen.Home), 90f, 32);
            return root.gameObject;
        }

        private void RefreshProfile()
        {
            if (_profileLevel == null)
                return;
            var profile = PlayerProfileStore.Load();
            var level = profile.Level;
            _callsignInput.text = AppServices.UserSettings.Data.playerName ?? string.Empty;
            _profileLevel.text = level.Needed > 0
                ? $"LEVEL {level.Level}  ·  {level.Into:N0} / {level.Needed:N0} XP TO LEVEL {level.Level + 1}"
                : $"LEVEL {level.Level}  ·  MAX LEVEL";
            _profileBadge.text = string.IsNullOrEmpty(profile.equippedBadge) ? "BADGE: none equipped yet." : "BADGE: " + profile.equippedBadge;
            _profileOffline.text = MatchHistoryStore.Summary("offline");
            _profileOnline.text = MatchHistoryStore.Summary("online");
        }

        private void SaveCallsign()
        {
            // Same rule the server applies; an unusable name is stored empty (the server assigns NYX-<id>).
            string clean = PlayerNames.Sanitize(_callsignInput.text, 0);
            bool unusable = clean == PlayerNames.Fallback(0);
            AppServices.UserSettings.Data.playerName = unusable ? string.Empty : clean;
            AppServices.UserSettings.Save();
            _callsignInput.text = AppServices.UserSettings.Data.playerName;
            if (_nameInput != null)
                _nameInput.text = AppServices.UserSettings.Data.playerName;
            Notify(unusable ? "That callsign can't be used; servers will assign one." : "Callsign saved.");
            RefreshLobby();
        }

        private GameObject BuildOfflineSetup(RectTransform parent)
        {
            var root = UiFactory.CreateRect("OfflineSetupScreen", parent);
            UiFactory.Anchor(root, new Vector2(0.08f, 0.10f), new Vector2(0.92f, 0.95f));
            UiFactory.AddVerticalLayout(root.gameObject, 14f, null, TextAnchor.UpperCenter);

            UiFactory.CreateText(root, "OFFLINE BATTLE ROYALE", 64, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 80f);
            UiFactory.CreateText(root, "GHOST PROTOCOL  -  1 human vs AI bots. No internet or server required.",
                28, NyxPalette.ElectricCyan, TextAnchor.MiddleLeft, FontStyle.Bold, 44f);

            UiFactory.CreateText(root, "BOTS", 30, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 40f);
            var botRow = UiFactory.CreateRow("BotRow", root, 90f, 14f);
            foreach (int count in OfflineMatchSettings.AllowedBotCounts)
            {
                int captured = count;
                var button = UiFactory.CreateButton(botRow, $"{count} BOTS", () => SelectBots(captured), 90f, 32);
                button.Interactable = count <= _maxBots;
                _botButtons.Add((count, button));
            }

            _capacityNote = UiFactory.CreateText(root, string.Empty, 24, NyxPalette.Crimson, TextAnchor.MiddleLeft, FontStyle.Normal, 36f);

            UiFactory.CreateText(root, "DIFFICULTY", 30, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 40f);
            var diffRow = UiFactory.CreateRow("DifficultyRow", root, 90f, 14f);
            foreach (var difficulty in BotDifficultyCatalog.All)
            {
                var captured = difficulty;
                var button = UiFactory.CreateButton(diffRow, difficulty.DisplayName(), () => SelectDifficulty(captured), 90f, 32);
                _difficultyButtons.Add((difficulty, button));
            }

            _difficultyBlurb = UiFactory.CreateText(root, string.Empty, 26, NyxPalette.TextPrimary, TextAnchor.UpperLeft, FontStyle.Normal, 76f);
            _offlineSummary = UiFactory.CreateText(root, string.Empty, 40, NyxPalette.VictoryGold, TextAnchor.MiddleLeft, FontStyle.Bold, 60f);

            var actions = UiFactory.CreateRow("Actions", root, 100f, 20f);
            UiFactory.CreateButton(actions, "BACK", () => Show(MenuScreen.Home), 100f, 34);
            UiFactory.CreateButton(actions, "START MATCH", OnStartOffline, 100f, 38);
            MenuButton mapButton = null;
            string MapLabel() => AppServices.UserSettings.Data.offlineMap == 1 ? "MAP: TRAINING ARENA (120 m)" : "MAP: NYX ISLAND (1.2 km)";
            mapButton = UiFactory.CreateButton(actions, MapLabel(), () =>
            {
                AppServices.UserSettings.Data.offlineMap = AppServices.UserSettings.Data.offlineMap == 1 ? 0 : 1;
                AppServices.UserSettings.Save();
                mapButton.SetLabel(MapLabel());
            }, 100f, 26);

            RefreshOffline();
            return root.gameObject;
        }

        private GameObject BuildSettings(RectTransform parent)
        {
            var root = UiFactory.CreateRect("SettingsScreen", parent);
            UiFactory.Anchor(root, new Vector2(0.08f, 0.08f), new Vector2(0.92f, 0.95f));
            UiFactory.AddVerticalLayout(root.gameObject, 12f, null, TextAnchor.UpperCenter);

            var data = AppServices.UserSettings.Data;

            UiFactory.CreateText(root, "SETTINGS", 64, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 80f);

            UiFactory.CreateText(root, "GRAPHICS QUALITY", 28, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 38f);
            var qualityRow = UiFactory.CreateRow("QualityRow", root, 80f, 14f);
            foreach (GraphicsQualityTier tier in Enum.GetValues(typeof(GraphicsQualityTier)))
            {
                var captured = tier;
                int fps = GraphicsQualityService.TargetFrameRate(tier);
                var button = UiFactory.CreateButton(qualityRow, $"{tier.ToString().ToUpperInvariant()} ({fps} FPS)", () =>
                {
                    AppServices.Graphics.Apply(captured);
                    AppServices.UserSettings.Data.graphicsTier = (int)captured;
                    AppServices.UserSettings.Save();
                    RefreshSettings();
                }, 80f, 28);
                _qualityButtons.Add((tier, button));
            }

            var audioRow = UiFactory.CreateRow("AudioRow", root, 80f, 14f);
            AddStepper(audioRow, "MASTER", () => data.masterVolume, v =>
            {
                data.masterVolume = v;
                AudioListener.volume = v;
            }, 0f, 1f, 0.1f, true);
            AddStepper(audioRow, "MUSIC", () => data.musicVolume, v => data.musicVolume = v, 0f, 1f, 0.1f, true);
            AddStepper(audioRow, "SFX", () => data.sfxVolume, v => data.sfxVolume = v, 0f, 1f, 0.1f, true);
            AddStepper(audioRow, "UI", () => data.uiVolume, v => data.uiVolume = v, 0f, 1f, 0.1f, true);

            var sensRow = UiFactory.CreateRow("SensitivityRow", root, 80f, 14f);
            AddStepper(sensRow, "AIM SENS", () => data.aimSensitivity, v => data.aimSensitivity = v,
                UserSettingsService.MinSensitivity, UserSettingsService.MaxSensitivity, 0.1f, false);
            AddStepper(sensRow, "STICK SENS", () => data.joystickSensitivity, v => data.joystickSensitivity = v,
                UserSettingsService.MinSensitivity, UserSettingsService.MaxSensitivity, 0.1f, false);

            var toggleRow = UiFactory.CreateRow("ComfortRow", root, 80f, 14f);
            AddToggle(toggleRow, "REDUCE SHAKE", () => data.reduceCameraShake, v => data.reduceCameraShake = v);
            AddToggle(toggleRow, "REDUCE FLASHING", () => data.reduceFlashing, v =>
            {
                data.reduceFlashing = v;
                _background.ReduceFlashing = v;
            });
            AddToggle(toggleRow, "GYRO AIM", () => data.gyroAim, v => data.gyroAim = v);

            var perfRow = UiFactory.CreateRow("PerformanceRow", root, 80f, 14f);
            AddToggle(perfRow, "SHOW FPS", () => data.showPerformance, v => data.showPerformance = v);
            AddToggle(perfRow, "RECORD PERFORMANCE (CSV)", () => data.recordPerformance, v => data.recordPerformance = v);
            AddToggle(perfRow, "BLOOD EFFECTS", () => data.bloodEffects, v => data.bloodEffects = v);
            AddToggle(perfRow, "REDUCED MOTION", () => data.reduceMotion, v => data.reduceMotion = v);

            // Cosmetic character (spec 17): same hitboxes, speed and health for everyone.
            var characterRow = UiFactory.CreateRow("CharacterRow", root, 80f, 14f);
            string CharacterLabel()
            {
                var look = WarOfNyx.Characters.CharacterRoster.Get(data.characterId);
                return $"CHARACTER: {look.Name} - {look.Title.ToUpperInvariant()}  >";
            }
            MenuButton characterButton = null;
            characterButton = UiFactory.CreateButton(characterRow, CharacterLabel(), () =>
            {
                data.characterId = (data.characterId + 1) % WarOfNyx.Characters.CharacterRoster.Count;
                AppServices.UserSettings.Save();
                characterButton.SetLabel(CharacterLabel());
            }, 80f, 26);

            UiFactory.CreateText(root,
                "Comfort options only change visuals; outside-circle and camping penalties still apply. " +
                "Characters are cosmetic only. Gyro aim arrives with the Android controls phase.",
                22, NyxPalette.TextMuted, TextAnchor.UpperLeft, FontStyle.Normal, 64f);

            var actions = UiFactory.CreateRow("Actions", root, 90f, 20f);
            UiFactory.CreateButton(actions, "BACK", () => Show(MenuScreen.Home), 90f, 32);

            RefreshSettings();
            return root.gameObject;
        }

        /// <summary>"- LABEL 80% +" control. Touch-friendly and avoids building uGUI sliders by hand.</summary>
        private void AddStepper(RectTransform row, string label, Func<float> get, Action<float> set,
            float min, float max, float step, bool asPercent)
        {
            var group = UiFactory.CreateRect("Stepper_" + label, row);
            UiFactory.AddHorizontalLayout(group.gameObject, 4f);

            MenuButton valueButton = null; // assigned before any click can call Change()
            var minus = UiFactory.CreateButton(group, "-", () => Change(-step), 80f, 36);
            valueButton = UiFactory.CreateButton(group, label, null, 80f, 24);
            valueButton.Button.interactable = false;
            valueButton.Label.color = NyxPalette.TextPrimary;
            var plus = UiFactory.CreateButton(group, "+", () => Change(step), 80f, 36);

            // Give the value label most of the width; the +/- buttons stay compact.
            UiFactory.AddLayoutElement(minus.Button.gameObject, 80f, 1f);
            UiFactory.AddLayoutElement(valueButton.Button.gameObject, 80f, 3f);
            UiFactory.AddLayoutElement(plus.Button.gameObject, 80f, 1f);

            void Refresh()
            {
                float v = get();
                valueButton.SetLabel(asPercent ? $"{label} {Mathf.RoundToInt(v * 100f)}%" : $"{label} {v:0.0}x");
            }

            void Change(float delta)
            {
                set(Mathf.Clamp(Mathf.Round((get() + delta) * 100f) / 100f, min, max));
                AppServices.UserSettings.Save();
                Refresh();
            }

            _settingsRefreshers.Add(Refresh);
        }

        private void AddToggle(RectTransform row, string label, Func<bool> get, Action<bool> set)
        {
            MenuButton button = null;
            button = UiFactory.CreateButton(row, label, () =>
            {
                set(!get());
                AppServices.UserSettings.Save();
                Refresh();
            }, 80f, 26);

            void Refresh()
            {
                bool on = get();
                button.SetLabel($"{label}: {(on ? "ON" : "OFF")}");
                button.SetSelected(on);
            }

            _settingsRefreshers.Add(Refresh);
        }

        // ------------------------------------------------------------------ Behaviour

        private void Show(MenuScreen screen)
        {
            _current = screen;
            foreach (var pair in _screens)
                pair.Value.SetActive(pair.Key == screen);
            if (_panelBackdrop != null)
                _panelBackdrop.gameObject.SetActive(_stage != null && screen != MenuScreen.Home && screen != MenuScreen.Characters);
            if (_suitBackdrop != null)
                _suitBackdrop.gameObject.SetActive(_stage != null && screen == MenuScreen.Characters);
            // The operator wears what is selected, except while the suit panel browses the roster.
            if (_stage != null && screen != MenuScreen.Characters)
                _stage.ShowOperator(AppServices.UserSettings.Data.characterId);
            if (screen == MenuScreen.Home)
                RefreshLobby();
            if (screen == MenuScreen.Profile)
                RefreshProfile();

            if (screen == MenuScreen.OfflineSetup)
                RefreshOffline();
            else if (screen == MenuScreen.Online)
                RefreshOnline();
            else if (screen == MenuScreen.Settings)
                RefreshSettings();
            if (screen == MenuScreen.Characters)
            {
                _browsedCharacter = AppServices.UserSettings.Data.characterId;
                RefreshCharacters();
            }
            _preview?.SetActive(screen == MenuScreen.Characters);
        }

        // ------------------------------------------------------------------ CHARACTERS screen

        private CharacterPreviewStage _preview;
        private int _browsedCharacter;
        private Text _characterName, _characterTitle, _characterRole, _characterStory, _characterGear, _characterCredit;
        private MenuButton _selectCharacterButton;

        /// <summary>
        /// Roster browser: 3-D preview (drag to turn), name, title, role, story and gear, and SELECT. Characters are
        /// cosmetic only (same hitboxes, speed and health), which the screen says.
        /// </summary>
        private GameObject BuildCharacters(RectTransform parent)
        {
            var root = UiFactory.CreateRect("CharactersScreen", parent);
            UiFactory.Anchor(root, new Vector2(0.04f, 0.06f), new Vector2(0.96f, 0.95f));

            var previewArea = UiFactory.CreateRect("PreviewArea", root);
            UiFactory.Anchor(previewArea, new Vector2(0f, 0.1f), new Vector2(0.4f, 1f));
            if (_stage != null)
            {
                // The boathouse operator is the preview: drag the free space to turn them.
                var drag = UiFactory.CreatePanel("OperatorDragArea", previewArea, new Color(0f, 0f, 0f, 0f), raycastTarget: true);
                UiFactory.Stretch(drag.rectTransform);
                drag.gameObject.AddComponent<OperatorDragArea>().Stage = _stage;
            }
            else
            {
                _preview = CharacterPreviewStage.Create(previewArea);
                var previewRect = (RectTransform)_preview.transform;
                UiFactory.Stretch(previewRect);
                previewRect.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                previewRect.GetComponent<AspectRatioFitter>().aspectRatio = 900f / 1200f;
            }

            var arrows = UiFactory.CreateRow("Arrows", (RectTransform)previewArea.parent, 70f, 14f);
            UiFactory.Anchor(arrows, new Vector2(0.02f, 0f), new Vector2(0.38f, 0.09f));
            UiFactory.CreateButton(arrows, "<", () => BrowseCharacter(-1), 70f, 34);
            UiFactory.CreateButton(arrows, ">", () => BrowseCharacter(1), 70f, 34);

            var info = UiFactory.CreateRect("Info", root);
            UiFactory.Anchor(info, new Vector2(0.44f, 0f), new Vector2(1f, 1f));
            UiFactory.AddVerticalLayout(info.gameObject, 8f, null, TextAnchor.UpperLeft);
            _characterName = UiFactory.CreateText(info, string.Empty, 84, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 100f);
            _characterTitle = UiFactory.CreateText(info, string.Empty, 38, NyxPalette.ElectricCyan, TextAnchor.MiddleLeft, FontStyle.Bold, 50f);
            _characterRole = UiFactory.CreateText(info, string.Empty, 28, NyxPalette.VictoryGold, TextAnchor.MiddleLeft, FontStyle.Bold, 40f);
            _characterStory = UiFactory.CreateText(info, string.Empty, 26, NyxPalette.TextPrimary, TextAnchor.UpperLeft, FontStyle.Normal, 150f);
            UiFactory.CreateText(info, "SIGNATURE GEAR", 26, NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold, 36f);
            _characterGear = UiFactory.CreateText(info, string.Empty, 24, NyxPalette.TextPrimary, TextAnchor.UpperLeft, FontStyle.Normal, 190f);
            UiFactory.CreateText(info, "Cosmetic only: every character has the same hitboxes, speed and health. Drag the preview to turn.",
                22, NyxPalette.TextMuted, TextAnchor.UpperLeft, FontStyle.Italic, 40f);
            // Attribution of imported character art (CC-BY and similar licences require it).
            _characterCredit = UiFactory.CreateText(info, string.Empty, 20, NyxPalette.TextMuted, TextAnchor.UpperLeft, FontStyle.Normal, 30f);
            var actions = UiFactory.CreateRow("Actions", info, 90f, 20f);
            _selectCharacterButton = UiFactory.CreateButton(actions, "SELECT", SelectBrowsedCharacter, 90f, 32);
            UiFactory.CreateButton(actions, "BACK", () => Show(MenuScreen.Home), 90f, 32);
            return root.gameObject;
        }

        /// <summary>Opens the CHARACTERS screen (also used by the developer screenshot run).</summary>
        public void ShowCharacters() => Show(MenuScreen.Characters);

        // Developer screenshot run: the same entry points the buttons use.
        public void ShowHome() => Show(MenuScreen.Home);
        public void ShowSettingsScreen() => Show(MenuScreen.Settings);
        public void ShowProfileScreen() => Show(MenuScreen.Profile);
        public void PressPlay() => OnLobbyPlay();
        public bool HasLobby => _lobby != null;

        /// <summary>Shows the previous / next roster character on the CHARACTERS screen.</summary>
        public void BrowseCharacter(int step)
        {
            int n = WarOfNyx.Characters.CharacterRoster.Count;
            _browsedCharacter = ((_browsedCharacter + step) % n + n) % n;
            RefreshCharacters();
        }

        private void SelectBrowsedCharacter()
        {
            AppServices.UserSettings.Data.characterId = _browsedCharacter;
            AppServices.UserSettings.Save();
            RefreshCharacters();
            Notify($"{WarOfNyx.Characters.CharacterRoster.Get(_browsedCharacter).Name} selected.");
        }

        private void RefreshCharacters()
        {
            if (_characterName == null)
                return;
            var look = WarOfNyx.Characters.CharacterRoster.Get(_browsedCharacter);
            _characterName.text = look.Name;
            _characterTitle.text = look.Title.ToUpperInvariant();
            _characterRole.text = look.Role.ToUpperInvariant();
            _characterStory.text = look.Story;
            // An imported model describes its own outfit and carries its credit.
            var profile = Gameplay.Characters.SkinnedCharacterLoader.ProfileFor(look);
            var gear = profile != null && profile.gearOverride != null && profile.gearOverride.Length > 0 ? profile.gearOverride : look.Gear;
            _characterGear.text = gear != null ? "•  " + string.Join("\n•  ", gear) : string.Empty;
            if (_characterCredit != null)
                _characterCredit.text = profile != null ? profile.credit : string.Empty;
            bool selected = AppServices.UserSettings.Data.characterId == look.Id;
            _selectCharacterButton.SetLabel(selected ? "SELECTED" : "SELECT");
            _selectCharacterButton.SetSelected(selected);
            if (_preview != null)
                _preview.Show(look);
            if (_stage != null)
                _stage.ShowOperator(look.Id);
        }

        private void OnBack()
        {
            if (_current == MenuScreen.Online)
                CancelQuickMatch();
            if (_current != MenuScreen.Home)
                Show(MenuScreen.Home);
            else if (_queue != null && _queue.IsActive)
                CancelQuickMatch(); // back on the lobby cancels a search (it never starts one)
        }

        private void RefreshConnectivity()
        {
            var status = AppServices.Connectivity != null ? AppServices.Connectivity.Status : ConnectivityStatus.Unknown;
            if (_lobby != null)
            {
                switch (status)
                {
                    case ConnectivityStatus.Online:
                        _lobby.SetConnection("ONLINE", OnlineServices.IsAvailable ? "Servers reachable" : "Online module not installed", OnlineServices.IsAvailable ? LobbyArt.Tide : LobbyArt.Brass);
                        break;
                    case ConnectivityStatus.Offline:
                        _lobby.SetConnection("NO CONNECTION", "Offline play only", LobbyArt.SurveyRed);
                        break;
                    default:
                        _lobby.SetConnection("CHECKING", "Looking for the network", LobbyArt.Muted);
                        break;
                }
                RefreshLobby();
            }
            if (_connectionText == null)
                return;
            switch (status)
            {
                case ConnectivityStatus.Online:
                    _connectionText.text = OnlineServices.IsAvailable
                        ? "INTERNET: CONNECTED\nOnline test sessions available (private rooms / dev server). Matchmaking: Phase 4."
                        : "INTERNET: CONNECTED\nOnline module not installed (needs Photon Fusion 2 SDK + App ID).";
                    _connectionText.color = NyxPalette.ElectricCyan;
                    _onlineButton.Interactable = true;
                    break;
                case ConnectivityStatus.Offline:
                    _connectionText.text = "INTERNET: NOT AVAILABLE\nOnline matchmaking disabled. Offline Battle Royale is always available.";
                    _connectionText.color = NyxPalette.Crimson;
                    _onlineButton.Interactable = false;
                    break;
                default:
                    _connectionText.text = "INTERNET: CHECKING...";
                    _connectionText.color = NyxPalette.TextMuted;
                    _onlineButton.Interactable = false;
                    break;
            }
        }

        private void OnOnlinePressed()
        {
            if (!OnlineServices.IsAvailable)
            {
                Notify(OnlineServices.UnavailableMessage, 7f);
                return;
            }
            Show(MenuScreen.Online);
        }

        // ------------------------------------------------------------------ Online (Phase 3 test sessions)

        private GameObject BuildOnline(RectTransform parent)
        {
            var root = UiFactory.CreateRect("OnlineScreen", parent);
            UiFactory.Anchor(root, new Vector2(0.08f, 0.04f), new Vector2(0.92f, 0.97f));
            UiFactory.AddVerticalLayout(root.gameObject, 12f, null, TextAnchor.UpperCenter);

            UiFactory.CreateText(root, "ONLINE BATTLE ROYALE", 60, NyxPalette.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold, 72f);
            UiFactory.CreateText(root,
                "QUICK MATCH joins an open public match on a dedicated server. Private rooms are for testing with friends (your device hosts).",
                22, NyxPalette.TextMuted, TextAnchor.UpperLeft, FontStyle.Normal, 50f);

            _nameInput = UiFactory.CreateInputField(root, "YOUR NAME", PlayerNames.MaxLength);
            _nameInput.text = AppServices.UserSettings.Data.playerName ?? string.Empty;

            _quickMatchButton = UiFactory.CreateButton(root, "QUICK MATCH", OnQuickMatchPressed, 104f, 40);
            _queueStatus = UiFactory.CreateText(root, string.Empty, 28, NyxPalette.ElectricCyan, TextAnchor.MiddleLeft, FontStyle.Bold, 44f);
            var queueRow = UiFactory.CreateRow("QueueActions", root, 80f, 16f);
            _cancelQueueButton = UiFactory.CreateButton(queueRow, "CANCEL SEARCH", CancelQuickMatch, 80f, 28);
            _offlineOfferButton = UiFactory.CreateButton(queueRow, "PLAY OFFLINE WITH BOTS", OnOfflineOfferPressed, 80f, 28);
            _queueRow = queueRow.gameObject;
            _queueRow.SetActive(false);

            _roomInput = UiFactory.CreateInputField(root, "ROOM CODE (empty = new code when hosting)", SessionCodes.MaxLength);

            var row = UiFactory.CreateRow("OnlineActions", root, 96f, 16f);
            _onlineActions.Add(UiFactory.CreateButton(row, "HOST PRIVATE ROOM", OnHostPressed, 96f, 30));
            _onlineActions.Add(UiFactory.CreateButton(row, "JOIN ROOM", OnJoinPressed, 96f, 30));
            _onlineActions.Add(UiFactory.CreateButton(row, $"JOIN DEV SERVER ({AppServices.Config.devServerSession})", OnJoinDevPressed, 96f, 26));

            _onlineStatus = UiFactory.CreateText(root, string.Empty, 28, NyxPalette.VictoryGold, TextAnchor.MiddleLeft, FontStyle.Bold, 60f);
            // Local record of finished online matches (server-reported results; display only, spec 23).
            UiFactory.CreateText(root, "YOUR ONLINE RECORD:  " + WarOfNyx.Settings.MatchHistoryStore.Summary("online"), 22,
                NyxPalette.TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal, 36f);

            var back = UiFactory.CreateRow("Back", root, 90f, 16f);
            UiFactory.CreateButton(back, "BACK", () =>
            {
                CancelQuickMatch();
                Show(MenuScreen.Home);
            }, 90f, 32);

            return root.gameObject;
        }

        private void RefreshOnline()
        {
            var session = OnlineServices.Session;
            bool busy = session != null && (session.State == OnlineSessionState.Starting || session.State == OnlineSessionState.Running);
            foreach (var button in _onlineActions)
                button.Interactable = session != null && !busy && !(_queue != null && _queue.IsActive);
            _quickMatchButton.Interactable = session != null && !busy && !(_queue != null && _queue.IsActive);

            if (session == null)
                _onlineStatus.text = OnlineServices.UnavailableMessage;
            else if (session.State == OnlineSessionState.Starting)
                _onlineStatus.text = $"CONNECTING TO {session.SessionName}...";
            else if (!string.IsNullOrEmpty(session.LastError))
                _onlineStatus.text = session.LastError;
            else
                _onlineStatus.text = string.Empty;
        }

        private void SaveName()
        {
            // Same rule the server applies; an unusable name is stored empty so the server assigns NYX-<id>.
            string clean = PlayerNames.Sanitize(_nameInput.text, 0);
            bool unusable = clean == PlayerNames.Fallback(0);
            AppServices.UserSettings.Data.playerName = unusable ? string.Empty : clean;
            _nameInput.text = AppServices.UserSettings.Data.playerName;
            AppServices.UserSettings.Save();
        }

        private async void OnHostPressed()
        {
            SaveName();
            string code = _roomInput.text;
            if (string.IsNullOrWhiteSpace(code))
            {
                code = SessionCodes.Generate(new System.Random());
                _roomInput.text = code;
            }
            else if (!SessionCodes.TrySanitize(code, out code))
            {
                _onlineStatus.text = "Room codes use 4-16 letters, digits or '-'.";
                return;
            }

            await RunOnline(() => OnlineServices.Session.HostPrivateRoomAsync(code, AppServices.Config.privateRoomMaxPlayers));
        }

        private async void OnJoinPressed()
        {
            SaveName();
            if (!SessionCodes.TrySanitize(_roomInput.text, out string code))
            {
                _onlineStatus.text = "Enter the room code you were given (4-16 letters, digits or '-').";
                return;
            }

            await RunOnline(() => OnlineServices.Session.JoinAsync(code));
        }

        private async void OnJoinDevPressed()
        {
            SaveName();
            await RunOnline(() => OnlineServices.Session.JoinAsync(AppServices.Config.devServerSession));
        }

        private async System.Threading.Tasks.Task RunOnline(Func<System.Threading.Tasks.Task<bool>> start)
        {
            var task = start();
            RefreshOnline();
            await task;
            // On success Fusion loads the BattleArena scene and this menu is destroyed.
            if (this != null)
                RefreshOnline();
        }

        private void OnPracticePressed()
        {
            string scene = AppServices.Config.practiceArenaScene;
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Notify("Practice Arena scene missing. Run War of Nyx > Setup > Run Project Setup in the Unity Editor.");
                return;
            }

            if (_launching)
                return;
            if (AppServices.Flow.TryStartSession(GameMode.PracticeArena))
            {
                _launching = true;
                SceneManager.LoadScene(scene);
            }
        }

        private void SelectBots(int count)
        {
            if (count > _maxBots)
                return;
            _offline = _offline.WithBotCount(count);
            AppServices.UserSettings.SetOfflineSettings(_offline);
            RefreshOffline();
        }

        private void SelectDifficulty(BotDifficulty difficulty)
        {
            _offline = _offline.WithDifficulty(difficulty);
            AppServices.UserSettings.SetOfflineSettings(_offline);
            RefreshOffline();
        }

        private void RefreshOffline()
        {
            if (_offlineSummary == null)
                return;

            foreach (var (count, button) in _botButtons)
                button.SetSelected(count == _offline.BotCount);
            foreach (var (difficulty, button) in _difficultyButtons)
                button.SetSelected(difficulty == _offline.Difficulty);

            _offlineSummary.text =
                $"PLAYERS ALIVE AT START: {_offline.TotalCompetitors}/{_offline.TotalCompetitors}  (YOU + {_offline.BotCount} BOTS)  -  {_offline.Difficulty.DisplayName()}";
            _difficultyBlurb.text = DifficultyBlurbs[(int)_offline.Difficulty];

            var requested = AppServices.UserSettings.GetOfflineSettings(AppServices.Config.DefaultOfflineSettings);
            _capacityNote.text = requested.BotCount > _maxBots
                ? $"{requested.BotCount} bots needs a higher-tier device; this device is limited to {_maxBots} bots."
                : _maxBots < OfflineMatchSettings.AllowedBotCounts[OfflineMatchSettings.AllowedBotCounts.Length - 1]
                    ? $"Larger bot counts are disabled on this device (limit {_maxBots})."
                    : string.Empty;
        }

        private void OnStartOffline()
        {
            AppServices.UserSettings.SetOfflineSettings(_offline);
            string scene = AppServices.UserSettings.Data.offlineMap == 1 ? AppServices.Config.ghostProtocolScene : AppServices.Config.nyxIslandScene;
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Notify($"Scene '{scene}' is not in Build Settings. Run War of Nyx > Setup > Run Project Setup.");
                return;
            }

            // Spec 38: no internet, server or Photon session involved. The local match is the authority.
            if (_launching)
                return; // a second tap (or a tap during the load) never starts a second match
            _launching = true;
            CancelQuickMatch();
            Gameplay.Offline.OfflineMatchRequest.Reset();
            Gameplay.Offline.OfflineMatchRequest.Bots = _offline.BotCount;
            Gameplay.Offline.OfflineMatchRequest.Difficulty = _offline.Difficulty;
            SceneManager.LoadScene(scene);
        }

        private void RefreshSettings()
        {
            var tier = AppServices.Graphics.CurrentTier;
            foreach (var (t, button) in _qualityButtons)
                button.SetSelected(t == tier);
            foreach (var refresh in _settingsRefreshers)
                refresh();
        }

        private void Notify(string message, float seconds = 5f)
        {
            _noticeText.text = message;
            _noticeText.enabled = true;
            _noticeHideAt = Time.unscaledTime + seconds;
            Debug.Log($"[WarOfNyx] {message}");
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
