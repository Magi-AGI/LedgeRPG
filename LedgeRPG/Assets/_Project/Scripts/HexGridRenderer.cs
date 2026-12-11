using System.Collections.Generic;
using LedgeRPG.Core.World;
using UnityEngine;

namespace Magi.LedgeRPG
{
    public sealed class HexGridRenderer : MonoBehaviour
    {
        public float TileSize = 0.55f;

        public static readonly Color EmptyColor    = new Color(0.90f, 0.85f, 0.70f);
        public static readonly Color VisitedColor  = new Color(0.70f, 0.65f, 0.50f);
        public static readonly Color FoodColor     = new Color(0.30f, 0.90f, 0.30f);
        public static readonly Color ObstacleColor = new Color(0.35f, 0.35f, 0.35f);
        // Round 4 mouse highlights (presentation only): the hexes the selected unit
        // can move to, and a brighter colour for the one under the pointer.
        public static readonly Color TargetColor   = new Color(0.55f, 0.75f, 1.00f);
        public static readonly Color HoverColor    = new Color(0.80f, 0.92f, 1.00f);

        private readonly Dictionary<HexCoord, GameObject> _tiles         = new Dictionary<HexCoord, GameObject>();
        private readonly Dictionary<HexCoord, Renderer>   _tileRenderers = new Dictionary<HexCoord, Renderer>();
        private readonly Dictionary<HexCoord, GameObject> _food          = new Dictionary<HexCoord, GameObject>();
        private readonly Dictionary<HexCoord, GameObject> _obstacles     = new Dictionary<HexCoord, GameObject>();
        private readonly Dictionary<GameObject, HexCoord> _decorationHex = new Dictionary<GameObject, HexCoord>();
        private readonly HashSet<HexCoord>                _visited       = new HashSet<HexCoord>();
        private readonly HashSet<HexCoord>                _targets       = new HashSet<HexCoord>();
        private HexCoord? _hovered;

        public int HighlightedTargetCount => _targets.Count;
        public IEnumerable<HexCoord> FoodHexes => _food.Keys;
        public IEnumerable<HexCoord> ObstacleHexes => _obstacles.Keys;

        public void Build(World world)
        {
            Clear();
            foreach (var cell in world.GridSnapshot())
            {
                var pos = HexLayout.ToWorld(cell.Coord, TileSize);

                var tile = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tile.name = $"Tile {cell.Coord.Q},{cell.Coord.R}";
                tile.transform.SetParent(transform, worldPositionStays: true);
                tile.transform.position = pos;
                tile.transform.localScale = new Vector3(TileSize * 1.7f, 0.05f, TileSize * 1.7f);
                // Tiles are picked mathematically (UnitMouseController inverts
                // HexLayout), so the primitive's capsule-shaped collider would only
                // get in the way.
                Destroy(tile.GetComponent<Collider>());
                var renderer = tile.GetComponent<Renderer>();
                PaperMaterials.Paint(renderer, EmptyColor);
                _tiles[cell.Coord] = tile;
                _tileRenderers[cell.Coord] = renderer;

                if (cell.Type == TileType.Food)
                    _food[cell.Coord] = MakeDecoration(cell.Coord, "Food",
                        PrimitiveType.Sphere, pos + new Vector3(0, 0.25f, 0), TileSize * 0.55f, FoodColor);
                else if (cell.Type == TileType.Obstacle)
                    _obstacles[cell.Coord] = MakeDecoration(cell.Coord, "Obstacle",
                        PrimitiveType.Cube, pos + new Vector3(0, 0.35f, 0), TileSize * 0.95f, ObstacleColor);
            }
            Refresh(world);
        }

        public void MarkVisited(HexCoord at) => _visited.Add(at);

        public void Refresh(World world)
        {
            var consumed = new List<HexCoord>();
            foreach (var kv in _food)
                if (world.TileAt(kv.Key) != TileType.Food)
                    consumed.Add(kv.Key);
            foreach (var at in consumed)
            {
                _decorationHex.Remove(_food[at]);
                Destroy(_food[at]);
                _food.Remove(at);
            }
            ApplyTileColors();
        }

        /// Mouse highlights (presentation only): the move targets get the target
        /// colour, and the hovered one, if it is a target, the brighter hover colour.
        public void SetHighlights(IEnumerable<HexCoord> targets, HexCoord? hovered)
        {
            _targets.Clear();
            if (targets != null)
                foreach (var t in targets) _targets.Add(t);
            _hovered = hovered.HasValue && _targets.Contains(hovered.Value) ? hovered : null;
            ApplyTileColors();
        }

        public bool TryGetDecorationHex(GameObject go, out HexCoord at) => _decorationHex.TryGetValue(go, out at);
        public bool TryGetTileRenderer(HexCoord at, out Renderer renderer) => _tileRenderers.TryGetValue(at, out renderer);
        public bool TryGetFood(HexCoord at, out GameObject go) => _food.TryGetValue(at, out go);
        public bool TryGetObstacle(HexCoord at, out GameObject go) => _obstacles.TryGetValue(at, out go);

        public Vector3 GridCentroid(int gridSize)
        {
            var minCell = HexLayout.ToWorld(new HexCoord(0, 0), TileSize);
            var maxCell = HexLayout.ToWorld(new HexCoord(gridSize - 1, gridSize - 1), TileSize);
            return (minCell + maxCell) * 0.5f;
        }

        private void ApplyTileColors()
        {
            foreach (var kv in _tileRenderers)
            {
                Color color;
                if (_hovered.HasValue && kv.Key == _hovered.Value) color = HoverColor;
                else if (_targets.Contains(kv.Key)) color = TargetColor;
                else color = _visited.Contains(kv.Key) ? VisitedColor : EmptyColor;
                PaperMaterials.SetColor(kv.Value, color);
            }
        }

        private GameObject MakeDecoration(HexCoord at, string kind, PrimitiveType type, Vector3 position, float size, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = $"{kind} {at.Q},{at.R}";
            go.transform.SetParent(transform, worldPositionStays: true);
            go.transform.position = position;
            go.transform.localScale = Vector3.one * size;
            PaperMaterials.Paint(go.GetComponent<Renderer>(), color);
            // Round 4: the collider is kept, so a click on a food sphere or a rock
            // picks the hex it stands on.
            _decorationHex[go] = at;
            return go;
        }

        private void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; --i)
                Destroy(transform.GetChild(i).gameObject);
            _tiles.Clear();
            _tileRenderers.Clear();
            _food.Clear();
            _obstacles.Clear();
            _decorationHex.Clear();
            _visited.Clear();
            _targets.Clear();
            _hovered = null;
        }
    }
}
