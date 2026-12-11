using System.Text;
using LedgeRPG.Core.World;
using LedgeRPG.Scaled;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Two screen-space texts: the game state in the top-left ("HudText"), and the
    /// mouse controls plus the latest hint in the top-right ("HudHelp").
    /// Round 4 removed the old "Q/W/E/A/S/D move" line. The mouse is the primary
    /// control now; the movement keys still work as a fallback but aren't advertised.
    public sealed class HudView : MonoBehaviour
    {
        public const string HelpText =
            "MOUSE\n" +
            "Click your unit (blue) to select it.\n" +
            "Click a highlighted hex next to it to move.\n" +
            "Click your unit again: eat (on food) or rest.\n" +
            "Right-click: deselect.    Scroll: zoom.\n" +
            "Keys: X eat · Space rest · R new map (after game over)";

        private Text _text;
        private Text _help;

        private void Awake()
        {
            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(transform, worldPositionStays: false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();

            _text = MakeText(canvasGo.transform, "HudText", new Vector2(0, 1), new Vector2(16, -16),
                             new Vector2(560, 380), TextAnchor.UpperLeft, HorizontalWrapMode.Overflow);
            _help = MakeText(canvasGo.transform, "HudHelp", new Vector2(1, 1), new Vector2(-16, -16),
                             new Vector2(440, 300), TextAnchor.UpperRight, HorizontalWrapMode.Wrap);
        }

        private static Text MakeText(Transform parent, string name, Vector2 corner, Vector2 offset,
                                     Vector2 size, TextAnchor alignment, HorizontalWrapMode wrap)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = corner;
            rt.anchorMax = corner;
            rt.pivot = corner;
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;

            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 16;
            text.color = Color.white;
            text.alignment = alignment;
            text.horizontalOverflow = wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return text;
        }

        public void Refresh(ScaledWorld scaled, ScaleLevel level, UnitMouseController picker)
        {
            var world = scaled.Source;

            var sb = new StringBuilder();
            sb.Append("Seed: ").Append(world.Seed).Append('\n');
            sb.Append("Step: ").Append(world.Step).Append('/').Append(world.StepLimit).Append('\n');
            sb.Append("Energy: ").Append(world.Energy.ToString("F3")).Append('\n');
            sb.Append("Agent: (").Append(world.AgentPos.Q).Append(", ").Append(world.AgentPos.R).Append(")\n");
            sb.Append("Food: ").Append(world.FoodRemaining).Append('/').Append(world.FoodCount).Append(" remaining\n");
            sb.Append("Visited: ").Append(world.VisitedCount).Append('/').Append(world.TotalPassable).Append('\n');
            AppendScaleReadout(sb, scaled, level);
            sb.Append("Unit: ").Append(picker != null && picker.Selected ? "selected" : "not selected").Append('\n');
            sb.Append("Status: ").Append(world.Done
                ? "GAME OVER - " + Outcome(world) + " Press R for a new map."
                : "Playing");
            _text.text = sb.ToString();

            string message = picker != null ? picker.Message : "";
            _help.text = string.IsNullOrEmpty(message) ? HelpText : HelpText + "\n\n" + message;
        }

        private static string Outcome(World world)
        {
            switch (world.TerminalReason)
            {
                case TerminalReason.TargetReached: return "all food eaten, you win!";
                case TerminalReason.EnergyDepleted: return "out of energy.";
                case TerminalReason.StepLimit: return "out of steps.";
                default: return world.TerminalReason + ".";
            }
        }

        private static void AppendScaleReadout(StringBuilder sb, ScaledWorld scaled, ScaleLevel level)
        {
            sb.Append("Scale: ").Append(level);
            switch (level)
            {
                case ScaleLevel.Scale0:
                    sb.Append(" (").Append(scaled.Source.TotalPassable).Append(" open, ");
                    sb.Append(scaled.Source.FoodRemaining).Append(" food, ");
                    sb.Append(CountObstacles(scaled.Source)).Append(" rocks)\n");
                    break;
                case ScaleLevel.Scale1:
                    var regions = scaled.GetRegions();
                    sb.Append("  Regions: ").Append(regions.Count).Append(" (size ").Append(scaled.RegionSize).Append(")\n");
                    foreach (var r in regions)
                    {
                        sb.Append("  (").Append(r.Coord.Q).Append(',').Append(r.Coord.R).Append("): ");
                        sb.Append(r.TileCount).Append(" tiles, ");
                        sb.Append(r.FoodCount).Append(" food, ");
                        sb.Append(r.ObstacleCount).Append(" obs");
                        if (r.HasAgent) sb.Append(" [AGENT]");
                        sb.Append('\n');
                    }
                    break;
                case ScaleLevel.Scale2:
                    var zones = scaled.GetZones();
                    sb.Append("  Zones: ").Append(zones.Count).Append(" (size ").Append(scaled.ZoneSize).Append(")\n");
                    foreach (var z in zones)
                    {
                        sb.Append("  (").Append(z.Coord.Q).Append(',').Append(z.Coord.R).Append("): ");
                        sb.Append(z.RegionCount).Append(" regions, ");
                        sb.Append(z.TotalTiles).Append(" tiles, ");
                        sb.Append(z.TotalFood).Append(" food");
                        if (z.HasAgent) sb.Append(" [AGENT]");
                        sb.Append('\n');
                    }
                    break;
                default:
                    sb.Append('\n');
                    break;
            }
        }

        private static int CountObstacles(World world)
        {
            int n = 0;
            foreach (var cell in world.GridSnapshot())
                if (cell.Type == TileType.Obstacle) n++;
            return n;
        }
    }
}
