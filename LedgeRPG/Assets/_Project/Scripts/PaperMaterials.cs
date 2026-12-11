using UnityEngine;

namespace Magi.LedgeRPG
{
    /// One shared, URP-compatible material for every primitive the paper-rules
    /// scene creates at runtime: tiles, food, rocks, the unit and its selection disc.
    ///
    /// Why (round 4, the owner's playtest: "bright pink everywhere"): in a player build,
    /// GameObject.CreatePrimitive hands out Unity's built-in Default-Material, which
    /// this URP project cannot draw. Unity paints such surfaces magenta and logs no
    /// error. So every primitive is switched to this material, and its colour goes
    /// into a MaterialPropertyBlock that writes both _BaseColor (URP/Lit) and _Color
    /// (built-in). HexSliceRenderer and LatticeRenderer already use that pattern.
    ///
    /// Build inclusion: a player only contains the shaders that something in the
    /// build references, so Shader.Find alone cannot be trusted there. The base
    /// material is an asset in a Resources folder
    /// (Assets/_Project/Resources/LedgeRPG/PaperLit.mat, which LedgeRPGBuildEntry
    /// creates before every build). Everything in Resources ships, and that carries
    /// "Universal Render Pipeline/Lit" into the player. Shader.Find is only a
    /// last-resort fallback. <see cref="Source"/> records which path was taken, so
    /// LedgeRPGSelfTest fails loudly instead of a playtest coming back pink.
    public static class PaperMaterials
    {
        public const string ResourcePath = "LedgeRPG/PaperLit";
        public const string UrpLitShaderName = "Universal Render Pipeline/Lit";

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static Material _base;
        private static MaterialPropertyBlock _block;

        /// "Resources/LedgeRPG/PaperLit" when the shipped asset was found; otherwise
        /// a description of the fallback.
        public static string Source { get; private set; } = "not loaded yet";

        public static Material Base
        {
            get
            {
                if (_base != null) return _base;

                _base = Resources.Load<Material>(ResourcePath);
                if (_base != null)
                {
                    Source = "Resources/" + ResourcePath;
                    return _base;
                }

                var shader = Shader.Find(UrpLitShaderName) ?? Shader.Find("Standard");
                _base = new Material(shader) { name = "PaperLit (fallback)" };
                Source = "fallback: Shader.Find -> " + (shader != null ? shader.name : "null");
                Debug.LogWarning("[PaperMaterials] Resources/" + ResourcePath +
                                 " is missing from this build; using " + Source);
                return _base;
            }
        }

        /// Puts a renderer on the shared URP material and gives it a colour.
        public static void Paint(Renderer renderer, Color color)
        {
            if (renderer.sharedMaterial != Base) renderer.sharedMaterial = Base;
            SetColor(renderer, color);
        }

        public static void SetColor(Renderer renderer, Color color)
        {
            if (_block == null) _block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, color);
            _block.SetColor(ColorId, color);
            renderer.SetPropertyBlock(_block);
        }

        /// The colour last set with <see cref="SetColor"/>, which is what the renderer draws.
        public static Color GetColor(Renderer renderer)
        {
            if (_block == null) _block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_block);
            return _block.GetColor(BaseColorId);
        }
    }
}
