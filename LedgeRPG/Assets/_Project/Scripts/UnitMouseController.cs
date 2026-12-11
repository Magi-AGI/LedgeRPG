using System;
using System.Collections.Generic;
using System.Linq;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeRPG
{
    /// Mouse control for the paper-rules scene. Added in round 4, when the owner asked
    /// for mouse selection and movement of the unit instead of keyboard hex-stepping.
    ///
    ///   Left-click the unit           -> select it (yellow disc; open neighbours light up).
    ///   Left-click a highlighted hex  -> move there: one ordinary Core move.
    ///   Left-click the selected unit  -> act in place: eat if it stands on food, else rest.
    ///   Right-click or Esc            -> deselect.
    ///
    /// It never touches the rules. Each frame it returns at most one existing
    /// RPGActionKind, and LedgeRPGBootstrap submits it through the same TryApply ->
    /// IRpgActionSubmitter.Submit path the keyboard uses, so every cost is the paper
    /// rules' own. A click that isn't a legal one-hex move (too far, onto a rock, off
    /// the board, or before the unit is selected) submits nothing, so Step doesn't move.
    /// The keyboard fallback differs on purpose: a key pressed toward a rock still
    /// submits that move, and Core charges a Step for the bump.
    ///
    /// Picking: a ray from the camera through the pointer. It is tested first against
    /// the unit's capsule collider and the food and rock colliders. If it hits none of
    /// them, it is intersected with the board plane and turned back into an axial hex
    /// by HexLayout.FromWorld.
    public sealed class UnitMouseController : MonoBehaviour
    {
        public float TileSize = 0.55f;

        public const string HintSelect = "Click your unit (the blue capsule) to select it.";
        public const string HintMove = "Click a highlighted hex to move there.";

        // Tile cylinders are 0.1 tall and centred on y = 0, so their tops are at y = 0.05.
        private const float BoardTopY = 0.05f;
        private const float MaxRayDistance = 500f;

        private static readonly RPGActionKind[] Moves = RPGActions.All.Where(RPGActions.IsMove).ToArray();

        private Camera _cam;
        private HexGridRenderer _grid;
        private AgentView _agent;

        private readonly List<HexCoord> _targets = new List<HexCoord>(6);
        private bool _highlightsDirty = true;
        private bool _shownSelected;
        private HexCoord _shownAgentPos;
        private HexCoord? _shownHover;

        public bool Selected { get; private set; }

        /// Hex under the pointer when the controller last looked (the unit's hex when
        /// the pointer is on the unit; null off the board).
        public HexCoord? Hovered { get; private set; }

        public string Message { get; private set; } = HintSelect;

        /// Bumped whenever Selected or Message changes, so the HUD knows to redraw.
        public int Version { get; private set; }

        /// What the most recent left-click hit, e.g. "unit via capsule collider" or
        /// "hex (6,2) via board plane".
        public string LastPick { get; private set; } = "";

        public IReadOnlyList<HexCoord> Targets => _targets;

        public void Configure(Camera cam, HexGridRenderer grid, AgentView agent)
        {
            _cam = cam;
            _grid = grid;
            _agent = agent;
            _highlightsDirty = true;
        }

        public void ResetForNewRun(World world)
        {
            SetSelected(false);
            Hovered = null;
            LastPick = "";
            SetMessage(HintSelect);
            _highlightsDirty = true;
            UpdateHighlights(world, null);
        }

        /// Called by LedgeRPGBootstrap.Update while the episode is running.
        public RPGActionKind? ReadActionThisFrame(World world)
        {
            var mouse = Mouse.current;
            if (mouse == null || _cam == null || _grid == null || _agent == null) return null;

            var keyboard = Keyboard.current;
            if (mouse.rightButton.wasPressedThisFrame ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame))
            {
                if (Selected)
                {
                    SetSelected(false);
                    SetMessage("Deselected. " + HintSelect);
                }
                UpdateHighlights(world, null);
                return null;
            }

            var pick = Pick(mouse.position.ReadValue(), world);
            Hovered = pick.Hex;
            UpdateHighlights(world, pick.Hex);

            if (!mouse.leftButton.wasPressedThisFrame) return null;
            LastPick = pick.Describe();

            if (pick.IsUnit || (pick.Hex.HasValue && pick.Hex.Value == world.AgentPos))
                return ClickUnit(world);

            if (!Selected)
            {
                SetMessage(HintSelect);
                return null;
            }

            if (!pick.Hex.HasValue)
            {
                SetMessage("That's off the board. " + HintMove);
                return null;
            }

            var target = pick.Hex.Value;
            var move = MoveTowards(world.AgentPos, target);
            if (!move.HasValue)
            {
                SetMessage("Too far: your unit moves one hex at a time. " + HintMove);
                return null;
            }
            if (world.TileAt(target) == TileType.Obstacle)
            {
                SetMessage("Blocked: a rock is on that hex. " + HintMove);
                return null;
            }

            SetMessage(world.TileAt(target) == TileType.Food
                ? "Food here! Click your unit to eat it."
                : HintMove);
            return move;
        }

        /// Called after any action was applied (mouse or keyboard), so the highlights
        /// follow the unit and the message stays true.
        public void AfterApply(World world)
        {
            _highlightsDirty = true;
            if (world.Done)
            {
                SetSelected(false);
                SetMessage("Game over. Press R for a new map.");
            }
            else if (Selected && OnFood(world))
            {
                SetMessage("Food here! Click your unit to eat it.");
            }
            UpdateHighlights(world, Hovered);
        }

        private RPGActionKind? ClickUnit(World world)
        {
            if (!Selected)
            {
                SetSelected(true);
                SetMessage("Unit selected. " + HintMove + " Or click your unit again to " +
                           (OnFood(world) ? "eat the food here." : "rest."));
                UpdateHighlights(world, Hovered);
                return null;
            }
            if (OnFood(world))
            {
                SetMessage("You ate the food. Energy is full again.");
                return RPGActionKind.Examine;
            }
            SetMessage("You rested: one step passed (resting gives no energy back).");
            return RPGActionKind.Rest;
        }

        private static bool OnFood(World world) => world.TileAt(world.AgentPos) == TileType.Food;

        private static HexCoord StepFrom(HexCoord from, RPGActionKind move)
            => from.Translate(Directions.Offset(RPGActions.ToDirection(move)));

        private static RPGActionKind? MoveTowards(HexCoord from, HexCoord target)
        {
            foreach (var move in Moves)
                if (StepFrom(from, move) == target) return move;
            return null;
        }

        private void SetSelected(bool selected)
        {
            if (Selected == selected) return;
            Selected = selected;
            if (_agent != null) _agent.SetSelected(selected);
            _highlightsDirty = true;
            Version++;
        }

        private void SetMessage(string message)
        {
            if (message == Message) return;
            Message = message;
            Version++;
        }

        private void UpdateHighlights(World world, HexCoord? hover)
        {
            if (_grid == null) return;

            HexCoord? shownHover = null;
            if (Selected && !world.Done && hover.HasValue &&
                MoveTowards(world.AgentPos, hover.Value).HasValue &&
                world.InBounds(hover.Value) && world.TileAt(hover.Value) != TileType.Obstacle)
                shownHover = hover;

            if (!_highlightsDirty && _shownSelected == Selected && _shownAgentPos == world.AgentPos &&
                Nullable.Equals(_shownHover, shownHover))
                return;

            _targets.Clear();
            if (Selected && !world.Done)
            {
                foreach (var move in Moves)
                {
                    var t = StepFrom(world.AgentPos, move);
                    if (world.InBounds(t) && world.TileAt(t) != TileType.Obstacle) _targets.Add(t);
                }
            }

            _grid.SetHighlights(_targets, shownHover);
            _shownSelected = Selected;
            _shownAgentPos = world.AgentPos;
            _shownHover = shownHover;
            _highlightsDirty = false;
        }

        private struct PickResult
        {
            public bool IsUnit;
            public HexCoord? Hex;
            public string Via;

            public string Describe() => IsUnit
                ? "unit via " + Via
                : Hex.HasValue ? "hex " + Hex.Value + " via " + Via : "nothing (" + Via + ")";
        }

        private PickResult Pick(Vector2 screen, World world)
        {
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            Physics.SyncTransforms(); // the unit moves by transform; give physics its current pose

            if (Physics.Raycast(ray, out var hit, MaxRayDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (_agent.IsBody(hit.collider))
                    return new PickResult { IsUnit = true, Hex = world.AgentPos, Via = "capsule collider" };
                if (_grid.TryGetDecorationHex(hit.collider.gameObject, out var at))
                    return new PickResult { Hex = at, Via = "food/rock collider" };
            }

            if (Mathf.Abs(ray.direction.y) < 1e-6f)
                return new PickResult { Via = "ray parallel to the board" };
            float t = (BoardTopY - ray.origin.y) / ray.direction.y;
            if (t <= 0f)
                return new PickResult { Via = "ray points away from the board" };

            var hex = HexLayout.FromWorld(ray.origin + ray.direction * t, TileSize);
            return world.InBounds(hex)
                ? new PickResult { Hex = hex, Via = "board plane" }
                : new PickResult { Via = "board plane, off the board at " + hex };
        }
    }
}
