using System.Collections.Generic;
using UnityEngine;

namespace IAVA.Character
{
    /// <summary>
    /// Low-level wrapper around a SkinnedMeshRenderer's blendshapes.
    /// This is the ONLY class that should ever call SetBlendShapeWeight directly.
    /// Everything else (idle behaviour, lip sync, explicit behaviours, interrupt
    /// override) goes through AnimationPriorityManager, which calls into this.
    ///
    /// Built for Ready Player Me ARKit exports, where blendshape names look like:
    /// "eyeBlinkLeft", "eyeBlinkRight", "jawOpen", "mouthSmileLeft",
    /// "viseme_aa", "viseme_E", "viseme_PP", etc.
    /// </summary>
    public class BlendshapeController : MonoBehaviour
    {
        [Tooltip("The SkinnedMeshRenderer holding the face mesh with blendshapes. " +
                 "On a Ready Player Me avatar this is usually on a child object named 'Renderer_Head' or similar.")]
        [SerializeField] private SkinnedMeshRenderer faceRenderer;

        private Mesh _mesh;
        private readonly Dictionary<string, int> _nameToIndex = new Dictionary<string, int>();

        // Cache of current weights, indexed by blendshape index, 0-100 range (Unity convention)
        private float[] _currentWeights;

        public int BlendshapeCount => _mesh != null ? _mesh.blendShapeCount : 0;

        private void Awake()
        {
            if (faceRenderer == null)
            {
                Debug.LogError("[BlendshapeController] No SkinnedMeshRenderer assigned. " +
                                "Drag the face mesh renderer into the inspector field.");
                return;
            }

            _mesh = faceRenderer.sharedMesh;
            if (_mesh == null)
            {
                Debug.LogError("[BlendshapeController] Assigned renderer has no mesh.");
                return;
            }

            BuildNameLookup();
            _currentWeights = new float[_mesh.blendShapeCount];
        }

        private void BuildNameLookup()
        {
            _nameToIndex.Clear();
            for (int i = 0; i < _mesh.blendShapeCount; i++)
            {
                string shapeName = _mesh.GetBlendShapeName(i);
                _nameToIndex[shapeName] = i;
            }
            Debug.Log($"[BlendshapeController] Indexed {_nameToIndex.Count} blendshapes from '{faceRenderer.name}'.");
        }

        /// <summary>
        /// Set a blendshape weight by name. Weight expected in 0-100 range (Unity's native range).
        /// Returns false if the name isn't found (logs a warning once).
        /// </summary>
        public bool SetWeight(string blendshapeName, float weight)
        {
            if (!_nameToIndex.TryGetValue(blendshapeName, out int index))
            {
                Debug.LogWarning($"[BlendshapeController] Unknown blendshape '{blendshapeName}'.");
                return false;
            }

            weight = Mathf.Clamp(weight, 0f, 100f);
            faceRenderer.SetBlendShapeWeight(index, weight);
            _currentWeights[index] = weight;
            return true;
        }

        public float GetWeight(string blendshapeName)
        {
            if (!_nameToIndex.TryGetValue(blendshapeName, out int index))
                return 0f;
            return _currentWeights[index];
        }

        public bool HasBlendshape(string blendshapeName) => _nameToIndex.ContainsKey(blendshapeName);

        /// <summary>
        /// All blendshape names found on the mesh, for debug UI population.
        /// </summary>
        public IEnumerable<string> AllBlendshapeNames => _nameToIndex.Keys;

        /// <summary>
        /// Reset every blendshape to 0. Used by the interrupt override channel.
        /// </summary>
        public void ResetAll()
        {
            for (int i = 0; i < _mesh.blendShapeCount; i++)
            {
                faceRenderer.SetBlendShapeWeight(i, 0f);
                _currentWeights[i] = 0f;
            }
        }
    }
}
