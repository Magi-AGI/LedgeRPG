using LedgeRPG.Core;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using LedgeRPG.Scaled;
using UnityEngine;

namespace Magi.LedgeRPG
{
    /// Single-entry-point MonoBehaviour for the paper-mirror scene.
    /// Drop onto a GameObject in LedgeRPGMain.unity (Main Camera + Directional
    /// Light expected alongside) and press Play. The bootstrap builds the hex grid,
    /// agent and HUD at runtime, and positions the main camera. Mouse-wheel zoom
    /// snaps the camera between the three scales ScaledWorld exposes.
    ///
    /// Input (round 4): the mouse is the primary control (UnitMouseController:
    /// select the unit, click a neighbouring hex to move, click the unit to eat or
    /// rest). The keyboard keys still work as a fallback. Both produce existing
    /// RPGActionKind values, and both go through the one TryApply ->
    /// IRpgActionSubmitter.Submit path, so every cost is the paper rules' own.
    public sealed class LedgeRPGBootstrap : MonoBehaviour
    {
        [Header("Seeding (mirrors paper-server defaults)")]
        public long Seed = 42;
        public int GridSize = 8;
        public int FoodCount = 5;
        public int ObstacleCount = 8;
        public int StepLimit = 100;

        [Header("Rendering")]
        public float TileSize = 0.55f;

        private IRpgActionSubmitter _submitter;
        private ScaledWorld _scaled;
        private HexGridRenderer _renderer;
        private AgentView _agent;
        private HudView _hud;
        private ScaleZoomController _zoom;
        private UnitMouseController _mouse;
        private int _hudMouseVersion = -1;

        /// Observation-only seam (used by LedgeRPGSelfTest). Returns a deep copy
        /// of the live episode, or null before Start() has built it. Because it is
        /// a clone, nothing can advance the episode through this accessor. The only
        /// ways to act are still input -> KeyboardInputHandler / UnitMouseController
        /// -> TryApply -> IRpgActionSubmitter.Submit.
        public World SnapshotWorld() => _submitter?.World.Clone();

        private void Start()
        {
            BuildChildren();
            NewRun();
        }

        private void BuildChildren()
        {
            var rGo = new GameObject("HexGrid");
            rGo.transform.SetParent(transform, worldPositionStays: false);
            _renderer = rGo.AddComponent<HexGridRenderer>();
            _renderer.TileSize = TileSize;

            var aGo = new GameObject("Agent");
            aGo.transform.SetParent(transform, worldPositionStays: false);
            _agent = aGo.AddComponent<AgentView>();
            _agent.TileSize = TileSize;

            var hGo = new GameObject("Hud");
            hGo.transform.SetParent(transform, worldPositionStays: false);
            _hud = hGo.AddComponent<HudView>();

            var zGo = new GameObject("ZoomController");
            zGo.transform.SetParent(transform, worldPositionStays: false);
            _zoom = zGo.AddComponent<ScaleZoomController>();
            _zoom.OnScaleChanged += OnScaleChanged;

            var mGo = new GameObject("MouseController");
            mGo.transform.SetParent(transform, worldPositionStays: false);
            _mouse = mGo.AddComponent<UnitMouseController>();
            _mouse.TileSize = TileSize;
        }

        private void NewRun()
        {
            var world = new World(Seed, GridSize, FoodCount, ObstacleCount, StepLimit);
            _submitter = new LocalRpgActionSubmitter(world);
            _scaled = new ScaledWorld(world);
            _renderer.Build(world);
            _renderer.MarkVisited(world.AgentPos);
            _agent.SetPosition(world.AgentPos);
            ConfigureZoom();
            _mouse.Configure(Camera.main, _renderer, _agent);
            _mouse.ResetForNewRun(world);
            RefreshHud();
        }

        private void ConfigureZoom()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.fieldOfView = 60f;
            var centroid = _renderer.GridCentroid(_submitter.World.GridSize);
            float span = GridSize * TileSize;
            _zoom.Configure(cam, centroid, span);
        }

        private void OnScaleChanged(ScaleLevel level)
        {
            if (_scaled != null) RefreshHud();
        }

        private void RefreshHud()
        {
            _hud.Refresh(_scaled, _zoom.Current, _mouse);
            _hudMouseVersion = _mouse.Version;
        }

        private void Update()
        {
            if (_submitter == null) return;
            var world = _submitter.World;

            if (!world.Done)
            {
                var action = KeyboardInputHandler.ReadActionThisFrame()
                             ?? _mouse.ReadActionThisFrame(world);
                if (action.HasValue) TryApply(action.Value);
            }
            else if (KeyboardInputHandler.ResetPressedThisFrame())
            {
                Seed++;
                NewRun();
            }

            if (_mouse.Version != _hudMouseVersion) RefreshHud();
        }

        private void TryApply(RPGActionKind action)
        {
            try
            {
                var deltas = _submitter.Submit(action);
                _scaled.Invalidate();
                var world = _submitter.World;
                foreach (var d in deltas)
                    if (d is TileDiscoveredDelta td) _renderer.MarkVisited(td.At);
                _renderer.Refresh(world);
                _agent.SetPosition(world.AgentPos);
                _mouse.AfterApply(world);
                RefreshHud();
            }
            catch (InvalidActionException)
            {
                // Unknown enum or post-terminal: surface nothing, because the HUD already reports state.
            }
        }
    }
}
