using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace IAVA.DebugTools
{
    using IAVA.Character;

    /// <summary>
    /// Phase 1 deliverable: runtime IMGUI panel with a slider per blendshape,
    /// so you can manually pose the face before any TTS/lip-sync/behaviour
    /// system exists. Useful for: confirming blendshape names match what your
    /// scripts expect, sanity-checking viseme shapes look right, demoing to
    /// supervisor.
    ///
    /// Writes go through AnimationPriorityManager on the ExplicitBehaviour
    /// channel so idle behaviours don't fight the sliders, and so this UI
    /// keeps working once lip sync exists later (manual override still wins
    /// over idle, loses to lip sync/interrupt as expected).
    ///
    /// Attach to any GameObject in the scene. Press Tab (or the configured
    /// key) to toggle visibility.
    /// </summary>
    public class ManualBlendshapeUI : MonoBehaviour
    {
        [SerializeField] private BlendshapeController blendshapeController;
        [SerializeField] private AnimationPriorityManager priorityManager;
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;

        private bool _visible = true;
        private Vector2 _scrollPos;
        private string _filter = "";
        private readonly Dictionary<string, float> _sliderValues = new Dictionary<string, float>();
        private List<string> _allNames;

        private void Start()
        {
            if (blendshapeController == null || priorityManager == null)
            {
                Debug.LogError("[ManualBlendshapeUI] Missing BlendshapeController or AnimationPriorityManager reference.");
                enabled = false;
                return;
            }

            _allNames = blendshapeController.AllBlendshapeNames.OrderBy(n => n).ToList();
            foreach (string name in _allNames)
                _sliderValues[name] = 0f;

            Debug.Log($"[ManualBlendshapeUI] Loaded {_allNames.Count} blendshapes. Press {toggleKey} to toggle UI.");
        }

        private void Update()
        {
            if (Input.GetKeyDown(toggleKey))
                _visible = !_visible;
        }

        private void OnGUI()
        {
            if (!_visible || _allNames == null) return;

            const float panelWidth = 340f;
            GUILayout.BeginArea(new Rect(10, 10, panelWidth, Screen.height - 20), GUI.skin.box);

            GUILayout.Label($"Manual Blendshape Controls  ({_allNames.Count} shapes)  [Tab to hide]", GUI.skin.box);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Filter:", GUILayout.Width(40));
            _filter = GUILayout.TextField(_filter);
            if (GUILayout.Button("X", GUILayout.Width(24))) _filter = "";
            GUILayout.EndHorizontal();

            if (GUILayout.Button("Reset All"))
            {
                foreach (string name in _allNames)
                {
                    _sliderValues[name] = 0f;
                    priorityManager.ClearRequest(AnimationChannel.ExplicitBehaviour, name);
                }
                blendshapeController.ResetAll();
            }

            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            foreach (string name in _allNames)
            {
                if (!string.IsNullOrEmpty(_filter) &&
                    name.ToLowerInvariant().IndexOf(_filter.ToLowerInvariant()) < 0)
                    continue;

                GUILayout.BeginHorizontal();
                GUILayout.Label(name, GUILayout.Width(160));

                float current = _sliderValues[name];
                float updated = GUILayout.HorizontalSlider(current, 0f, 1f, GUILayout.Width(120));
                GUILayout.Label(updated.ToString("F0"), GUILayout.Width(30));

                if (!Mathf.Approximately(current, updated))
                {
                    _sliderValues[name] = updated;
                    // Always submit, even at 0 - this actively forces the shape back to
                    // neutral rather than just removing this channel's opinion, which would
                    // leave whatever weight was last rendered stuck in place.
                    priorityManager.SubmitRequest(AnimationChannel.ExplicitBehaviour, name, updated);
                }

                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}