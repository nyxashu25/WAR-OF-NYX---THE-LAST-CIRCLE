using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WarOfNyx.Core.Progression;
using WarOfNyx.UI.Common;

namespace WarOfNyx.UI.Lobby
{
    /// <summary>
    /// The lobby's home layout over the boathouse (landscape, inside the safe area): the profile plate upper left
    /// (callsign, level, XP, equipped badge; tap for the profile), the Suit / Armory / Achievements rail down the left
    /// edge, settings, audio and connection upper right, and the selected mode and map above one large PLAY button
    /// lower right (with the real queue state and CANCEL while searching). Free space turns the operator; a tap on the
    /// operator opens the suit panel. Original enamel-sign styling (see <see cref="LobbyArt"/>), large touch targets.
    /// </summary>
    public sealed class LobbyHome : MonoBehaviour
    {
        public sealed class Actions
        {
            public Action Play, Cancel, Suit, Armory, Achievements, Profile, Settings, ToggleAudio, ModeOptions;
            public Action<int> CycleMode, CycleMap;
        }

        private BoathouseStage _stage;
        private Actions _actions;
        private Text _callsign, _level, _xp, _connection, _connectionDetail, _mode, _map, _details, _playLabel, _queueStatus, _version;
        private Image _xpFill, _badgeIcon, _connectionIcon, _audioIcon, _playPlate;
        private Button _play, _cancel;
        private GameObject _resetButton, _queueRow;
        private readonly List<(Button button, Image icon, Text label, GameObject soon)> _tiles = new List<(Button, Image, Text, GameObject)>();

        public static LobbyHome Build(RectTransform parent, BoathouseStage stage, Actions actions)
        {
            var root = UiFactory.CreateRect("LobbyHome", parent);
            UiFactory.Stretch(root);
            var home = root.gameObject.AddComponent<LobbyHome>();
            home._stage = stage;
            home._actions = actions;
            home.Compose(root);
            return home;
        }

        // ------------------------------------------------------------------ layout

        private void Compose(RectTransform root)
        {
            // Free space: drag to turn the operator, tap the operator for the suit panel. Behind everything else.
            var drag = UiFactory.CreatePanel("OperatorDragArea", root, new Color(0f, 0f, 0f, 0f), raycastTarget: true);
            UiFactory.Stretch(drag.rectTransform);
            var area = drag.gameObject.AddComponent<OperatorDragArea>();
            area.Stage = _stage;

            BuildProfile(root);
            BuildRail(root);
            BuildSystem(root);
            BuildPlay(root);

            // Reset view: under the operator, shown once they have been turned.
            var reset = IconButton(root, "ResetView", "reset", 76f, () => _stage?.ResetView());
            var rr = (RectTransform)reset.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.33f, 0f);
            rr.pivot = new Vector2(0.5f, 0f);
            rr.anchoredPosition = new Vector2(0f, 28f);
            _resetButton = reset.gameObject;
            _resetButton.SetActive(false);

            _version = Label(root, $"v{Application.version}  ·  development build", 18, LobbyArt.Muted, TextAnchor.LowerLeft, FontStyle.Normal);
            Place(_version.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 10f), new Vector2(620f, 30f));
        }

        private void BuildProfile(RectTransform root)
        {
            var plate = Plate(root, "Profile", LobbyArt.Enamel, LobbyArt.Brass);
            Place(plate, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(26f, -22f), new Vector2(600f, 136f));
            var button = plate.gameObject.AddComponent<Button>();
            button.targetGraphic = plate.GetComponent<Image>();
            button.onClick.AddListener(() => _actions.Profile?.Invoke());

            // Badge medallion: the equipped badge, or an empty tide ring.
            var medal = UiFactory.CreatePanel("Badge", plate, LobbyArt.EnamelLight);
            medal.sprite = LobbyArt.Disc;
            Place(medal.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(104f, 104f), new Vector2(0f, 0.5f));
            var ring = UiFactory.CreatePanel("Ring", medal.rectTransform, LobbyArt.BrassDim);
            ring.sprite = LobbyArt.Ring;
            UiFactory.Stretch(ring.rectTransform);
            _badgeIcon = UiFactory.CreatePanel("Icon", medal.rectTransform, LobbyArt.Muted);
            _badgeIcon.sprite = LobbyArt.Icon("tidering");
            UiFactory.Stretch(_badgeIcon.rectTransform, 20f, 20f, 20f, 20f);

            _callsign = Label(plate, "OPERATOR", 42, LobbyArt.Cream, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(_callsign.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(138f, -10f), new Vector2(-150f, 56f), new Vector2(0f, 1f));

            var chip = UiFactory.CreatePanel("LevelChip", plate, LobbyArt.Brass);
            chip.sprite = LobbyArt.Plate;
            chip.type = Image.Type.Sliced;
            chip.pixelsPerUnitMultiplier = 2.4f;
            Place(chip.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(138f, 22f), new Vector2(92f, 44f), new Vector2(0f, 0f));
            _level = Label(chip.rectTransform, "LV 1", 26, LobbyArt.Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(_level.rectTransform);

            // XP as a tide gauge: a trough, the water level, tick marks every tenth.
            var trough = UiFactory.CreatePanel("XpTrough", plate, LobbyArt.EnamelLight);
            Place(trough.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(244f, 46f), new Vector2(-262f, 20f), new Vector2(0f, 0f));
            // The water level: its right anchor follows the XP fraction.
            _xpFill = UiFactory.CreatePanel("XpLevel", trough.rectTransform, LobbyArt.Tide);
            UiFactory.Stretch(_xpFill.rectTransform);
            _xpFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            for (int i = 1; i < 10; i++)
            {
                var tick = UiFactory.CreatePanel("Tick", trough.rectTransform, new Color(0f, 0f, 0f, 0.45f));
                Place(tick.rectTransform, new Vector2(i / 10f, 0f), new Vector2(i / 10f, i % 5 == 0 ? 1f : 0.55f), Vector2.zero, new Vector2(2f, 0f), new Vector2(0.5f, 0f));
            }
            _xp = Label(plate, "0 / 400 XP", 20, LobbyArt.Muted, TextAnchor.MiddleLeft, FontStyle.Normal);
            Place(_xp.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(244f, 14f), new Vector2(-262f, 28f), new Vector2(0f, 0f));
        }

        private void BuildRail(RectTransform root)
        {
            // A brass tide-gauge rule runs down the left edge behind the tiles.
            var gauge = UiFactory.CreatePanel("TideGauge", root, LobbyArt.WithAlpha(LobbyArt.Brass, 0.32f));
            gauge.sprite = LobbyArt.Gauge;
            gauge.type = Image.Type.Tiled;
            Place(gauge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, -40f), new Vector2(20f, 520f), new Vector2(0f, 0.5f));

            var rail = UiFactory.CreateRect("Rail", root);
            Place(rail, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(40f, -40f), new Vector2(144f, 480f), new Vector2(0f, 0.5f));
            var layout = rail.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 20f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandHeight = layout.childForceExpandWidth = true;
            Tile(rail, "SUIT", "suit", () => _actions.Suit?.Invoke());
            Tile(rail, "ARMORY", "armory", () => _actions.Armory?.Invoke());
            Tile(rail, "BADGES", "tag", () => _actions.Achievements?.Invoke());
        }

        private void BuildSystem(RectTransform root)
        {
            var settings = IconButton(root, "Settings", "gear", 84f, () => _actions.Settings?.Invoke());
            Place((RectTransform)settings.transform, Vector2.one, Vector2.one, new Vector2(-26f, -24f), new Vector2(84f, 84f), Vector2.one);
            var audio = IconButton(root, "Audio", "speaker", 84f, () => _actions.ToggleAudio?.Invoke());
            Place((RectTransform)audio.transform, Vector2.one, Vector2.one, new Vector2(-126f, -24f), new Vector2(84f, 84f), Vector2.one);
            _audioIcon = audio.transform.Find("Icon").GetComponent<Image>();

            var chip = Plate(root, "Connection", LobbyArt.Enamel, LobbyArt.BrassDim);
            Place(chip, Vector2.one, Vector2.one, new Vector2(-226f, -24f), new Vector2(360f, 84f), Vector2.one);
            _connectionIcon = UiFactory.CreatePanel("Icon", chip, LobbyArt.Muted);
            _connectionIcon.sprite = LobbyArt.Icon("signal");
            Place(_connectionIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(48f, 48f), new Vector2(0f, 0.5f));
            _connection = Label(chip, "CHECKING", 24, LobbyArt.Cream, TextAnchor.UpperLeft, FontStyle.Bold);
            Place(_connection.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(76f, -10f), new Vector2(-88f, 32f), new Vector2(0f, 1f));
            _connectionDetail = Label(chip, string.Empty, 17, LobbyArt.Muted, TextAnchor.UpperLeft, FontStyle.Normal);
            Place(_connectionDetail.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(76f, -42f), new Vector2(-88f, 34f), new Vector2(0f, 1f));
        }

        private void BuildPlay(RectTransform root)
        {
            // Mode and map card.
            var card = Plate(root, "ModeCard", LobbyArt.Enamel, LobbyArt.Brass);
            Place(card, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-26f, 178f), new Vector2(620f, 196f), new Vector2(1f, 0f));
            Label(card, "MODE", 18, LobbyArt.Muted, TextAnchor.UpperLeft, FontStyle.Bold).rectTransform.Place(new Vector2(24f, -14f), new Vector2(200f, 24f));
            _mode = Label(card, string.Empty, 32, LobbyArt.Cream, TextAnchor.UpperLeft, FontStyle.Bold);
            _mode.rectTransform.Place(new Vector2(24f, -36f), new Vector2(420f, 44f));
            Fit(_mode, 22);
            Label(card, "MAP", 18, LobbyArt.Muted, TextAnchor.UpperLeft, FontStyle.Bold).rectTransform.Place(new Vector2(24f, -86f), new Vector2(200f, 24f));
            _map = Label(card, string.Empty, 28, LobbyArt.Cream, TextAnchor.UpperLeft, FontStyle.Bold);
            _map.rectTransform.Place(new Vector2(24f, -108f), new Vector2(420f, 38f));
            Fit(_map, 20);
            var details = Label(card, string.Empty, 19, LobbyArt.Tide, TextAnchor.UpperLeft, FontStyle.Bold);
            details.rectTransform.Place(new Vector2(24f, -156f), new Vector2(572f, 30f));
            Fit(details, 14);
            details.raycastTarget = true;
            var detailButton = details.gameObject.AddComponent<Button>();
            detailButton.targetGraphic = details;
            detailButton.onClick.AddListener(() => _actions.ModeOptions?.Invoke());
            _details = details;
            Chevrons(card, -22f, d => _actions.CycleMode?.Invoke(d));
            Chevrons(card, -88f, d => _actions.CycleMap?.Invoke(d));

            // PLAY: one prominent button; while searching it shows the live queue and CANCEL beside it.
            var playPlate = Plate(root, "Play", LobbyArt.PlayAmber, LobbyArt.WithAlpha(LobbyArt.Ink, 0.5f));
            Place(playPlate, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-26f, 26f), new Vector2(620f, 138f), new Vector2(1f, 0f));
            _playPlate = playPlate.GetComponent<Image>();
            _play = playPlate.gameObject.AddComponent<Button>();
            _play.targetGraphic = _playPlate;
            _play.onClick.AddListener(() => _actions.Play?.Invoke());
            _playLabel = Label(playPlate, "PLAY", 66, LobbyArt.Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(_playLabel.rectTransform);

            _queueRow = UiFactory.CreateRect("Queue", root).gameObject;
            var queue = (RectTransform)_queueRow.transform;
            Place(queue, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-26f, 26f), new Vector2(620f, 138f), new Vector2(1f, 0f));
            var status = Plate(queue, "Status", LobbyArt.EnamelSolid, LobbyArt.Tide);
            Place(status, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-196f, 0f), new Vector2(0f, 0f));
            _queueStatus = Label(status, string.Empty, 28, LobbyArt.Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(_queueStatus.rectTransform, 12f, 6f, 12f, 6f);
            var cancel = Plate(queue, "Cancel", LobbyArt.SurveyRed, LobbyArt.WithAlpha(LobbyArt.Ink, 0.5f));
            Place(cancel, new Vector2(1f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(180f, 0f), new Vector2(1f, 0f));
            _cancel = cancel.gameObject.AddComponent<Button>();
            _cancel.targetGraphic = cancel.GetComponent<Image>();
            _cancel.onClick.AddListener(() => _actions.Cancel?.Invoke());
            var cancelLabel = Label(cancel, "CANCEL", 30, LobbyArt.Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(cancelLabel.rectTransform);
            _queueRow.SetActive(false);
        }

        // ------------------------------------------------------------------ state

        public void SetProfile(string callsign, LevelProgress level, bool hasBadge)
        {
            _callsign.text = string.IsNullOrEmpty(callsign) ? "OPERATOR" : callsign.ToUpperInvariant();
            _level.text = "LV " + level.Level;
            _xp.text = level.Needed > 0 ? $"{level.Into:N0} / {level.Needed:N0} XP" : "MAX LEVEL";
            var rect = _xpFill.rectTransform;
            rect.anchorMax = new Vector2(Mathf.Clamp01(level.Fraction), 1f);
            _badgeIcon.sprite = LobbyArt.Icon(hasBadge ? "tag" : "tidering");
            _badgeIcon.color = hasBadge ? LobbyArt.Brass : LobbyArt.Muted;
        }

        public void SetConnection(string headline, string detail, Color color)
        {
            _connection.text = headline;
            _connectionDetail.text = detail;
            _connectionIcon.color = color;
        }

        public void SetAudio(bool muted)
        {
            _audioIcon.sprite = LobbyArt.Icon(muted ? "mute" : "speaker");
            _audioIcon.color = muted ? LobbyArt.SurveyRed : LobbyArt.Cream;
        }

        public void SetMode(string mode, string map, string details)
        {
            _mode.text = mode;
            _map.text = map;
            _details.text = details;
        }

        /// <summary>Shows the queue (status + CANCEL) in place of PLAY while a search is running.</summary>
        public void SetQueue(bool searching, string status)
        {
            _queueRow.SetActive(searching);
            _play.gameObject.SetActive(!searching);
            _queueStatus.text = status;
        }

        public void SetPlayAvailable(bool available, string label)
        {
            _play.interactable = available;
            _playLabel.text = label;
            _playPlate.color = available ? LobbyArt.PlayAmber : LobbyArt.WithAlpha(LobbyArt.BrassDim, 0.7f);
        }

        /// <summary>Marks a rail tile as not built yet (still tappable: it says so instead of pretending).</summary>
        public void SetTileReady(int index, bool ready)
        {
            if (index < 0 || index >= _tiles.Count)
                return;
            var tile = _tiles[index];
            tile.icon.color = ready ? LobbyArt.Cream : LobbyArt.Muted;
            tile.label.color = ready ? LobbyArt.Cream : LobbyArt.Muted;
            tile.soon.SetActive(!ready);
        }

        private void Update()
        {
            if (_stage != null && _resetButton != null)
            {
                bool turned = Mathf.Abs(Mathf.DeltaAngle(_stage.OperatorYaw, Gameplay.Lobby.BoathouseLayout.OperatorYaw)) > 6f;
                if (_resetButton.activeSelf != turned)
                    _resetButton.SetActive(turned);
            }
        }

        // ------------------------------------------------------------------ widgets

        private static RectTransform Plate(Transform parent, string name, Color fill, Color rim)
        {
            var plate = UiFactory.CreatePanel(name, parent, fill, raycastTarget: true);
            plate.sprite = LobbyArt.Plate;
            plate.type = Image.Type.Sliced;
            plate.pixelsPerUnitMultiplier = 1.6f;
            var edge = UiFactory.CreatePanel("Rim", plate.rectTransform, rim);
            edge.sprite = LobbyArt.Rim;
            edge.type = Image.Type.Sliced;
            edge.pixelsPerUnitMultiplier = 1.6f;
            UiFactory.Stretch(edge.rectTransform);
            return plate.rectTransform;
        }

        private static Text Label(Transform parent, string text, int size, Color color, TextAnchor anchor, FontStyle style)
        {
            var label = UiFactory.CreateText(parent, text, size, color, anchor, style);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            var shadow = label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return label;
        }

        /// <summary>Shrinks long text to fit its box (never wraps, never runs under the buttons beside it).</summary>
        private static void Fit(Text text, int minSize)
        {
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = minSize;
            text.resizeTextMaxSize = text.fontSize;
        }

        private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size, Vector2? pivot = null)
        {
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot ?? anchorMin;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static Button IconButton(Transform parent, string name, string icon, float size, Action onClick)
        {
            var disc = UiFactory.CreatePanel(name, parent, LobbyArt.Enamel, raycastTarget: true);
            disc.sprite = LobbyArt.Disc;
            disc.rectTransform.sizeDelta = new Vector2(size, size);
            var ring = UiFactory.CreatePanel("Ring", disc.rectTransform, LobbyArt.BrassDim);
            ring.sprite = LobbyArt.Ring;
            UiFactory.Stretch(ring.rectTransform);
            var image = UiFactory.CreatePanel("Icon", disc.rectTransform, LobbyArt.Cream);
            image.sprite = LobbyArt.Icon(icon);
            UiFactory.Stretch(image.rectTransform, size * 0.24f, size * 0.24f, size * 0.24f, size * 0.24f);
            var button = disc.gameObject.AddComponent<Button>();
            button.targetGraphic = disc;
            button.onClick.AddListener(() => onClick?.Invoke());
            return button;
        }

        private void Tile(RectTransform rail, string label, string icon, Action onClick)
        {
            var plate = Plate(rail, "Tile_" + label, LobbyArt.Enamel, LobbyArt.BrassDim);
            var button = plate.gameObject.AddComponent<Button>();
            button.targetGraphic = plate.GetComponent<Image>();
            button.onClick.AddListener(() => onClick?.Invoke());
            var image = UiFactory.CreatePanel("Icon", plate, LobbyArt.Cream);
            image.sprite = LobbyArt.Icon(icon);
            Place(image.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(66f, 66f), new Vector2(0.5f, 1f));
            var text = Label(plate, label, 21, LobbyArt.Cream, TextAnchor.LowerCenter, FontStyle.Bold);
            Place(text.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 12f), new Vector2(0f, 30f), new Vector2(0.5f, 0f));
            var soon = UiFactory.CreatePanel("NotYet", plate, LobbyArt.SurveyRed);
            soon.sprite = LobbyArt.Plate;
            soon.type = Image.Type.Sliced;
            soon.pixelsPerUnitMultiplier = 4f;
            Place(soon.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(70f, 26f), new Vector2(1f, 1f));
            var soonText = Label(soon.rectTransform, "SOON", 15, LobbyArt.Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(soonText.rectTransform);
            soon.gameObject.SetActive(false);
            _tiles.Add((button, image, text, soon.gameObject));
        }

        private static void Chevrons(RectTransform card, float y, Action<int> step)
        {
            for (int d = -1; d <= 1; d += 2)
            {
                int dir = d;
                var b = IconButton(card, d < 0 ? "Prev" : "Next", d < 0 ? "left" : "right", 60f, () => step(dir));
                Place((RectTransform)b.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(d < 0 ? -92f : -22f, y), new Vector2(60f, 60f), new Vector2(1f, 1f));
            }
        }
    }

    /// <summary>Free space of the lobby: drag turns the operator, a tap on the operator opens the suit panel.</summary>
    public sealed class OperatorDragArea : MonoBehaviour, IDragHandler, IPointerClickHandler
    {
        public BoathouseStage Stage;

        public void OnDrag(PointerEventData eventData)
        {
            if (Stage != null)
                Stage.Rotate(eventData.delta.x * 1080f / Mathf.Max(1, Screen.height));
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (Stage != null && !eventData.dragging)
                Stage.TryTap(eventData.position);
        }
    }

    internal static class LobbyRectExtensions
    {
        /// <summary>Top-left placement inside a parent (anchors and pivot top-left).</summary>
        public static void Place(this RectTransform rect, Vector2 topLeft, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = topLeft;
            rect.sizeDelta = size;
        }
    }
}
