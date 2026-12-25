using UnityEngine;

namespace WarOfNyx.Gameplay.Lobby
{
    /// <summary>
    /// Root of a generated boathouse prefab (Assets/Generated/Resources/WarOfNyx/Boathouse): the shell (floor, walls,
    /// roof, slipway, water, the basin beyond) or the dressing (props, lamp, mooring ring). Holds what the lobby stage
    /// needs at runtime; everything here is visual only (no colliders).
    /// </summary>
    public sealed class BoathouseRoom : MonoBehaviour
    {
        /// <summary>Dawn sky for the doorway (shell only).</summary>
        public Material sky;

        /// <summary>The caged inspection lamp, pivoting at its hook (dressing only; swings gently).</summary>
        public Transform lamp;

        /// <summary>Mooring ring hanging from its eye on a pier post (dressing only; taps the post).</summary>
        public Transform ring;

        /// <summary>Renderers that may be combined into static batches (everything that never moves).</summary>
        public GameObject[] staticParts;

        /// <summary>Total vertices, for the load log.</summary>
        public int vertexCount;

        /// <summary>Version of the builder that made this prefab (setup rebuilds when it changes).</summary>
        public int builderVersion;
    }
}
