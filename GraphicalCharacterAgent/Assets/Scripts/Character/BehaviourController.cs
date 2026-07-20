using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace IAVA.Character
{
    /// <summary>
    /// Phase 6 — FR-13, FR-14: Explicit behaviour controller.
    /// Handles head nods and eyebrow raises triggered via the /stream API.
    /// All blendshape writes go through AnimationPriorityManager on the
    /// ExplicitBehaviour channel (priority 3).
    /// Head nod uses direct bone transform on the Head bone.
    /// </summary>
    public class BehaviourController : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private AnimationPriorityManager priorityManager;

        [Header("Head Bone")]
        [SerializeField] private Transform headBone; // Drag 'Head' bone from Hierarchy

        [Header("Head Nod Settings")]
        [SerializeField] private float nodAngle     = 15f;  // degrees down
        [SerializeField] private float nodDuration  = 0.4f; // seconds per nod
        [SerializeField] private int   nodCount     = 2;    // number of nods

        [Header("Eyebrow Settings")]
        [SerializeField] private string browInnerShape     = "browInnerUp";
        [SerializeField] private string browOuterLeftShape = "browOuterUpLeft";
        [SerializeField] private string browOuterRightShape= "browOuterUpRight";
        [SerializeField] private float  browMaxWeight      = 0.6f;
        [SerializeField] private float  browDuration       = 0.5f;

        // Active behaviour coroutines
        private Coroutine _nodRoutine;
        private Coroutine _browRoutine;

        // Head rest rotation
        private Quaternion _headRestRotation;
        private bool _hasHeadBone;

        private void Start()
        {
            if (headBone != null)
            {
                _headRestRotation = headBone.localRotation;
                _hasHeadBone = true;
            }
        }

        // ── Public API — called by AgentHTTPServer ────────────────────────────

        /// <summary>
        /// Trigger a head nod. intensity 0-1 scales the nod angle.
        /// </summary>
        public void TriggerNod(float intensity = 1.0f)
        {
            if (_nodRoutine != null) StopCoroutine(_nodRoutine);
            _nodRoutine = StartCoroutine(DoNod(intensity));
        }

        /// <summary>
        /// Trigger an eyebrow raise. intensity 0-1 scales the weight.
        /// </summary>
        public void TriggerEyebrowRaise(float intensity = 1.0f)
        {
            if (_browRoutine != null) StopCoroutine(_browRoutine);
            _browRoutine = StartCoroutine(DoEyebrowRaise(intensity));
        }

        /// <summary>
        /// Cancel all active behaviours — called during interrupt cascade (FR-10).
        /// </summary>
        public void CancelAll()
        {
            if (_nodRoutine != null)
            {
                StopCoroutine(_nodRoutine);
                _nodRoutine = null;
                if (_hasHeadBone)
                    headBone.localRotation = _headRestRotation;
            }

            if (_browRoutine != null)
            {
                StopCoroutine(_browRoutine);
                _browRoutine = null;
                ClearEyebrows();
            }
        }

        // ── Behaviour coroutines ──────────────────────────────────────────────

        private IEnumerator DoNod(float intensity)
        {
            if (!_hasHeadBone) yield break;

            float angle = nodAngle * intensity;

            for (int i = 0; i < nodCount; i++)
            {
                // Nod down
                float t = 0f;
                while (t < nodDuration * 0.5f)
                {
                    t += Time.deltaTime;
                    float progress = Mathf.Clamp01(t / (nodDuration * 0.5f));
                    float currentAngle = Mathf.Lerp(0f, angle, progress);
                    headBone.localRotation = _headRestRotation *
                        Quaternion.Euler(currentAngle, 0f, 0f);
                    yield return null;
                }

                // Nod up
                t = 0f;
                while (t < nodDuration * 0.5f)
                {
                    t += Time.deltaTime;
                    float progress = Mathf.Clamp01(t / (nodDuration * 0.5f));
                    float currentAngle = Mathf.Lerp(angle, 0f, progress);
                    headBone.localRotation = _headRestRotation *
                        Quaternion.Euler(currentAngle, 0f, 0f);
                    yield return null;
                }
            }

            // Return to rest
            headBone.localRotation = _headRestRotation;
            _nodRoutine = null;
        }

        private IEnumerator DoEyebrowRaise(float intensity)
        {
            float targetWeight = browMaxWeight * intensity;

            // Raise
            float t = 0f;
            while (t < browDuration * 0.4f)
            {
                t += Time.deltaTime;
                float w = Mathf.Lerp(0f, targetWeight,
                    Mathf.Clamp01(t / (browDuration * 0.4f)));
                SetEyebrows(w);
                yield return null;
            }

            // Hold
            SetEyebrows(targetWeight);
            yield return new WaitForSeconds(browDuration * 0.3f);

            // Lower
            t = 0f;
            while (t < browDuration * 0.3f)
            {
                t += Time.deltaTime;
                float w = Mathf.Lerp(targetWeight, 0f,
                    Mathf.Clamp01(t / (browDuration * 0.3f)));
                SetEyebrows(w);
                yield return null;
            }

            ClearEyebrows();
            _browRoutine = null;
        }

        private void SetEyebrows(float weight)
        {
            if (priorityManager == null) return;
            priorityManager.SubmitRequest(AnimationChannel.ExplicitBehaviour,
                browInnerShape, weight);
            priorityManager.SubmitRequest(AnimationChannel.ExplicitBehaviour,
                browOuterLeftShape, weight);
            priorityManager.SubmitRequest(AnimationChannel.ExplicitBehaviour,
                browOuterRightShape, weight);
        }

        private void ClearEyebrows()
        {
            if (priorityManager == null) return;
            priorityManager.ClearRequest(AnimationChannel.ExplicitBehaviour, browInnerShape);
            priorityManager.ClearRequest(AnimationChannel.ExplicitBehaviour, browOuterLeftShape);
            priorityManager.ClearRequest(AnimationChannel.ExplicitBehaviour, browOuterRightShape);
        }
    }
}
