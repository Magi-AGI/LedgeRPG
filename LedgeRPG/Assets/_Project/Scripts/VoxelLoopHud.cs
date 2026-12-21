using System;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// LANE 3 (narrow 4X loop), slice 2: draws the loop's panel, and only draws it. Every word is VoxelLoopPanel's, tested in .NET.
    /// Its place on the screen is worked out from the demo's own panels: bottom left, above the hint panel.
    ///
    /// INERT BY DEFAULT. Nothing in the game calls Create yet: the cube planet's demo has no line for it. VoxelLoopSelfTest calls it, when
    /// the launch also names a scaling, to photograph it offscreen. Called without VoxelLoopPanel.FlagArg in the launch, Create makes
    /// nothing and returns null. This file installs nothing by itself, reads no key and no pointer, and takes no clicks. The component
    /// added by hand, without Create, draws nothing either.
    public sealed class VoxelLoopHud : MonoBehaviour
    {
        // bottom left, 8 px above the demo's hint panel (three lines: 8 to 72 px up), growing upwards
        private static readonly Vector2 PanelAt = new Vector2(8, 80), TextAt = new Vector2(16, 88), TextBox = new Vector2(480, 400);

        private VoxelWalker _unit;
        private VoxelLoopPanel _words;
        private Canvas _canvas;
        private RectTransform _back;
        private Text _text;

        /// The loop on show, built with the scaling the launch named: the panel's label and the rule in force cannot disagree.
        public VoxelLoop Loop { get; private set; }
        public Canvas PanelCanvas => _canvas;
        public string PanelText => _text != null ? _text.text : "";
        /// The panel's box in the canvas's units, from its bottom left corner: pixels, at the canvas's default scale of 1.
        public Rect PanelRect => _back != null ? new Rect(_back.anchoredPosition, _back.sizeDelta) : default;

        /// The panel with a loop of its own on this planet, or null when the launch did not ask for it. The unit is only read.
        public static VoxelLoopHud Create(Transform parent, VoxelPlanet planet, VoxelWalker unit)
        {
            if (!VoxelLoopPanel.Asked(Environment.GetCommandLineArgs(), out string scaling, out LoopYieldRule rule, out string why))
            {
                if (why.Length > 0) Debug.LogWarning("[VoxelLoopHud] " + why); // asked for, but not fully: say so
                return null;
            }
            var go = new GameObject(nameof(VoxelLoopHud));
            go.transform.SetParent(parent, false);
            var hud = go.AddComponent<VoxelLoopHud>();
            hud.Loop = new VoxelLoop(planet, rule);
            hud._unit = unit;
            hud._words = new VoxelLoopPanel(scaling);
            hud.Build();
            return hud;
        }

        /// Shown or hidden, as the demo's own info panels are.
        public void SetShown(bool shown) { if (_canvas != null) _canvas.enabled = shown; }

        private void LateUpdate()
        {
            if (_words == null || !_words.Refresh(Loop, _unit)) return; // an unchanged frame ends here
            _text.text = _words.Text;
            _back.sizeDelta = new Vector2(Mathf.Min(TextBox.x, _text.preferredWidth) + 16f, _text.preferredHeight + 16f);
        }

        // ------------------------------------------------------------------ the demo's panel style: a translucent box, white 14 px text

        private void Build()
        {
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 4; // above the demo's canvas (0), below the Wheel overlay's (5)
            gameObject.AddComponent<CanvasScaler>();

            _back = Box("Loop panel", PanelAt, Vector2.zero);
            var image = _back.gameObject.AddComponent<Image>();
            image.color = BrickChunkBootstrap.HudPanelColor;
            image.raycastTarget = false;

            _text = Box("Loop text", TextAt, TextBox).gameObject.AddComponent<Text>();
            _text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _text.fontSize = 14;
            _text.color = Color.white;
            _text.alignment = TextAnchor.LowerLeft;
            _text.horizontalOverflow = HorizontalWrapMode.Wrap;
            _text.verticalOverflow = VerticalWrapMode.Overflow;
            _text.raycastTarget = false;
            var shadow = _text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
        }

        private RectTransform Box(string name, Vector2 at, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
            rt.anchoredPosition = at;
            rt.sizeDelta = size;
            return rt;
        }
    }
}
