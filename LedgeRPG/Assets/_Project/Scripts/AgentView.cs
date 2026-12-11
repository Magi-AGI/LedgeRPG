using LedgeRPG.Core.World;
using UnityEngine;

namespace Magi.LedgeRPG
{
    public sealed class AgentView : MonoBehaviour
    {
        public float TileSize = 0.55f;

        public static readonly Color AgentColor = new Color(0.25f, 0.55f, 1.00f);
        public static readonly Color SelectionColor = new Color(1.00f, 0.82f, 0.10f);

        private GameObject _body;
        private Collider _bodyCollider;
        private GameObject _selectionDisc;

        public Renderer BodyRenderer { get; private set; }
        public Renderer SelectionRenderer { get; private set; }
        public bool IsSelectedShown => _selectionDisc != null && _selectionDisc.activeSelf;

        private void Awake()
        {
            _body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _body.name = "AgentBody";
            _body.transform.SetParent(transform, worldPositionStays: false);
            _body.transform.localScale = new Vector3(TileSize * 0.8f, TileSize * 0.6f, TileSize * 0.8f);
            BodyRenderer = _body.GetComponent<Renderer>();
            PaperMaterials.Paint(BodyRenderer, AgentColor);
            // Round 4: the collider is kept, because the mouse selects the unit by
            // raycasting it.
            _bodyCollider = _body.GetComponent<Collider>();

            // Selection marker: a flat yellow disc at the unit's feet, shown while it
            // is selected. Its top sits just above the tile tops (y 0.05).
            _selectionDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _selectionDisc.name = "SelectionDisc";
            _selectionDisc.transform.SetParent(transform, worldPositionStays: false);
            _selectionDisc.transform.localPosition = new Vector3(0f, -TileSize * 0.6f + 0.065f, 0f);
            _selectionDisc.transform.localScale = new Vector3(TileSize * 1.35f, 0.01f, TileSize * 1.35f);
            SelectionRenderer = _selectionDisc.GetComponent<Renderer>();
            PaperMaterials.Paint(SelectionRenderer, SelectionColor);
            Destroy(_selectionDisc.GetComponent<Collider>()); // never intercepts a pick
            _selectionDisc.SetActive(false);
        }

        public bool IsBody(Collider collider) => collider != null && collider == _bodyCollider;

        public void SetSelected(bool selected)
        {
            if (_selectionDisc != null && _selectionDisc.activeSelf != selected)
                _selectionDisc.SetActive(selected);
        }

        public void SetPosition(HexCoord at)
        {
            var world = HexLayout.ToWorld(at, TileSize);
            transform.position = world + new Vector3(0, TileSize * 0.6f, 0);
        }
    }
}
