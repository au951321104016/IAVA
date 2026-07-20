using UnityEngine;

namespace IAVA.Character
{
    /// <summary>
    /// Implements FR-17 (blinking), FR-18 (breathing), FR-19 (gaze shifts).
    /// All output goes through AnimationPriorityManager on the Idle channel,
    /// so higher-priority channels (lip sync, explicit behaviours, interrupt
    /// override) can override these shapes once those phases exist.
    ///
    /// Blendshape names below assume Ready Player Me / ARKit naming. If your
    /// export uses different names, update the constants in the inspector or
    /// here. Use ManualBlendshapeUI to confirm exact names on your model first.
    /// </summary>
    public class IdleBehaviour : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private AnimationPriorityManager priorityManager;
        [SerializeField] private BlendshapeController blendshapeController;

        [Header("Blink (FR-17)")]
        [SerializeField] private string blinkLeftShape = "eyeBlinkLeft";
        [SerializeField] private string blinkRightShape = "eyeBlinkRight";
        [SerializeField] private Vector2 blinkIntervalRange = new Vector2(3f, 6f);
        [SerializeField] private float blinkDuration = 0.15f; // full close-open cycle

        [Header("Breathing (FR-18)")]
        [SerializeField] private Transform headOrNeckBone; // optional: subtle vertical oscillation
        [SerializeField] private float breathingAmplitude = 0.003f; // metres, keep tiny
        [SerializeField] private float breathingPeriodSeconds = 4f;

        [Header("Gaze Shifts (FR-19)")]
        [SerializeField] private string gazeLeftShape = "eyeLookOutLeft";
        [SerializeField] private string gazeRightShape = "eyeLookOutRight";
        [SerializeField] private Vector2 gazeIntervalRange = new Vector2(5f, 10f);
        [SerializeField] private float gazeMaxWeight = 30f; // small movement, not a full look-away
        [SerializeField] private float gazeTransitionSeconds = 0.4f;

        private float _nextBlinkTime;
        private float _nextGazeTime;
        private Vector3 _headRestLocalPos;
        private bool _hasHeadBone;

        private void Start()
        {
            ScheduleNextBlink();
            ScheduleNextGaze();

            if (headOrNeckBone != null)
            {
                _headRestLocalPos = headOrNeckBone.localPosition;
                _hasHeadBone = true;
            }

            if (priorityManager == null)
                Debug.LogError("[IdleBehaviour] AnimationPriorityManager not assigned.");
        }

        private void Update()
        {
            UpdateBreathing();

            if (Time.time >= _nextBlinkTime)
            {
                StartCoroutine(DoBlink());
                ScheduleNextBlink();
            }

            if (Time.time >= _nextGazeTime)
            {
                StartCoroutine(DoGazeShift());
                ScheduleNextGaze();
            }
        }

        private void ScheduleNextBlink()
        {
            _nextBlinkTime = Time.time + Random.Range(blinkIntervalRange.x, blinkIntervalRange.y);
        }

        private void ScheduleNextGaze()
        {
            _nextGazeTime = Time.time + Random.Range(gazeIntervalRange.x, gazeIntervalRange.y);
        }

        private System.Collections.IEnumerator DoBlink()
        {
            float half = blinkDuration / 2f;

            // Close
            float t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                float w = Mathf.Lerp(0f, 100f, t / half);
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkLeftShape, w);
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkRightShape, w);
                yield return null;
            }

            // Open
            t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                float w = Mathf.Lerp(100f, 0f, t / half);
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkLeftShape, w);
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkRightShape, w);
                yield return null;
            }

            priorityManager.ClearRequest(AnimationChannel.Idle, blinkLeftShape);
            priorityManager.ClearRequest(AnimationChannel.Idle, blinkRightShape);
        }

        private System.Collections.IEnumerator DoGazeShift()
        {
            bool lookRight = Random.value > 0.5f;
            string activeShape = lookRight ? gazeRightShape : gazeLeftShape;
            float targetWeight = Random.Range(gazeMaxWeight * 0.5f, gazeMaxWeight);

            // Ease toward target
            float t = 0f;
            while (t < gazeTransitionSeconds)
            {
                t += Time.deltaTime;
                float w = Mathf.SmoothStep(0f, targetWeight, t / gazeTransitionSeconds);
                priorityManager.SubmitRequest(AnimationChannel.Idle, activeShape, w);
                yield return null;
            }

            // Hold briefly
            yield return new WaitForSeconds(Random.Range(0.5f, 1.5f));

            // Ease back to centre
            t = 0f;
            while (t < gazeTransitionSeconds)
            {
                t += Time.deltaTime;
                float w = Mathf.SmoothStep(targetWeight, 0f, t / gazeTransitionSeconds);
                priorityManager.SubmitRequest(AnimationChannel.Idle, activeShape, w);
                yield return null;
            }

            priorityManager.ClearRequest(AnimationChannel.Idle, activeShape);
        }

        private void UpdateBreathing()
        {
            if (!_hasHeadBone) return;

            float offset = Mathf.Sin(Time.time * (2f * Mathf.PI / breathingPeriodSeconds)) * breathingAmplitude;
            headOrNeckBone.localPosition = _headRestLocalPos + new Vector3(0f, offset, 0f);
        }
    }
}
