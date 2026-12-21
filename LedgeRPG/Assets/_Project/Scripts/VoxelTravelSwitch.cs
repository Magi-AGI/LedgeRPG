using System;
using System.Globalization;
using UnityEngine;

namespace Magi.LedgeRPG
{
    /// LANE 3: the launch switch for distance-invariant travel. OFF unless the launch has `--lane3-travel SECONDS`. Then, in the first frame
    /// the cube planet is ready (before the demo reads any input: this runs at the default execution order, the demo at 100), its one unit
    /// is put in travel mode (VoxelWalker.UseTravelSeconds): every turn lasts SECONDS simulated seconds at 1 m/s whatever the zoom, and the
    /// unit stops mid-step where a turn's time runs out. Nothing else changes: not the default, not spawn, not the ledger's turn table
    /// (which the walker keeps using whenever this switch is absent).
    public sealed class VoxelTravelSwitch : MonoBehaviour
    {
        public const string FlagArg = "--lane3-travel";
        /// The longest turn the switch accepts: 10^12 s keeps the walker's decimetre budget far inside a long.
        public const long MaxSeconds = 1_000_000_000_000L;

        public static VoxelTravelSwitch Current { get; private set; }
        public long Seconds { get; private set; }
        public bool Applied { get; private set; }
        private VoxelPlanetDemo _demo;

        /// The seconds named after the flag; 0 with the flag absent, or malformed (then `why` says so).
        public static long Asked(string[] args, out string why)
        {
            why = "";
            int i = args == null ? -1 : Array.IndexOf(args, FlagArg);
            if (i < 0) return 0;
            string v = i + 1 < args.Length ? args[i + 1] : "";
            if (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long s) || s < 1 || s > MaxSeconds)
            {
                why = FlagArg + " needs a whole number of simulated seconds after it, 1 to " + MaxSeconds.ToString(CultureInfo.InvariantCulture) +
                      " (got '" + v + "'): travel mode stays off";
                return 0;
            }
            return s;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // every other launch: nothing happens
            long s = Asked(args, out string why);
            if (s == 0) { Debug.LogWarning("[TravelSwitch] " + why); return; }
            var go = new GameObject(nameof(VoxelTravelSwitch));
            DontDestroyOnLoad(go);
            var sw = go.AddComponent<VoxelTravelSwitch>();
            sw.Seconds = s;
            Current = sw;
        }

        private void Update()
        {
            if (Applied) { enabled = false; return; }
            if (_demo == null) _demo = FindAnyObjectByType<VoxelPlanetDemo>();
            if (_demo == null || !_demo.Ready || _demo.Walker == null) return;
            _demo.Walker.UseTravelSeconds(Seconds);
            Applied = true;
            Debug.Log("[TravelSwitch] travel mode on: every turn " + Seconds.ToString(CultureInfo.InvariantCulture) + " s at 1 m/s, whatever the zoom; the unit on " +
                      _demo.Walker.Position + ", turn " + _demo.Walker.Turn.ToString(CultureInfo.InvariantCulture));
            enabled = false;
        }

        private void OnDestroy() { if (Current == this) Current = null; }
    }
}
