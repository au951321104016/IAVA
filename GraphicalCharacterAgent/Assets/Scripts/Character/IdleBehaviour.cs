using UnityEngine;

namespace IAVA.Character
{
    public class IdleBehaviour : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private AnimationPriorityManager priorityManager;
        [SerializeField] private BlendshapeController blendshapeController;

        [Header("Blink (FR-17)")]
        [SerializeField] private string blinkLeftShape = "eyeBlinkLeft";
        [SerializeField] private string blinkRightShape = "eyeBlinkRight";
        [SerializeField] private Vector2 blinkIntervalRange = new Vector2(3f, 6f);
        [SerializeField] private float blinkDuration = 0.12f;

        [Header("Breathing (FR-18)")]
        [SerializeField] private Transform headOrNeckBone;
        [SerializeField] private float breathingAmplitude = 0.003f;
        [SerializeField] private float breathingPeriodSeconds = 4f;

        [Header("Gaze Shifts (FR-19)")]
        [SerializeField] private string gazeLeftShape = "eyeLookOutLeft";
        [SerializeField] private string gazeRightShape = "eyeLookOutRight";
        [SerializeField] private Vector2 gazeIntervalRange = new Vector2(5f, 10f);
        [SerializeField] private float gazeMaxWeight = 30f;
        [SerializeField] private float gazeTransitionSeconds = 0.4f;

        // Blink state
        private float _nextBlinkTime;
        private bool _blinking;
        private float _blinkTimer;

        // Gaze state
        private float _nextGazeTime;
        private bool _gazing;
        private float _gazeTimer;
        private float _gazeHoldTime;
        private float _gazeTargetWeight;
        private string _gazeActiveShape;
        private int _gazePhase; // 0=ease-in, 1=hold, 2=ease-out

        // Breathing state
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
            UpdateBlink();
            UpdateGaze();
            UpdateBreathing();
        }

        // ── Blink ────────────────────────────────────────────────────────────
        private void UpdateBlink()
        {
            if (!_blinking)
            {
                if (Time.time < _nextBlinkTime) return;
                _blinking = true;
                _blinkTimer = 0f;
            }

            _blinkTimer += Time.deltaTime;
            float half = blinkDuration * 0.5f;
            float w;

            if (_blinkTimer < half)
            {
                w = Mathf.Lerp(0f, 1f, _blinkTimer / half);
            }
            else if (_blinkTimer < blinkDuration)
            {
                w = Mathf.Lerp(1f, 0f, (_blinkTimer - half) / half);
            }
            else
            {
                // Finished — force to 0, clear, schedule next
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkLeftShape, 0f);
                priorityManager.SubmitRequest(AnimationChannel.Idle, blinkRightShape, 0f);
                priorityManager.ClearRequest(AnimationChannel.Idle, blinkLeftShape);
                priorityManager.ClearRequest(AnimationChannel.Idle, blinkRightShape);
                _blinking = false;
                ScheduleNextBlink();
                return;
            }

            priorityManager.SubmitRequest(AnimationChannel.Idle, blinkLeftShape, w);
            priorityManager.SubmitRequest(AnimationChannel.Idle, blinkRightShape, w);
        }

        private void ScheduleNextBlink()
        {
            _nextBlinkTime = Time.time + Random.Range(blinkIntervalRange.x, blinkIntervalRange.y);
        }

        // ── Gaze ─────────────────────────────────────────────────────────────
        private void UpdateGaze()
        {
            if (!_gazing)
            {
                // Always keep both shapes at 0 when not gazing
                priorityManager.SubmitRequest(AnimationChannel.Idle, gazeLeftShape, 0f);
                priorityManager.SubmitRequest(AnimationChannel.Idle, gazeRightShape, 0f);

                if (Time.time < _nextGazeTime) return;

                bool lookRight = Random.value > 0.5f;
                _gazeActiveShape = lookRight ? gazeRightShape : gazeLeftShape;
                _gazeTargetWeight = Random.Range(gazeMaxWeight * 0.5f, gazeMaxWeight);
                _gazeHoldTime = Random.Range(0.5f, 1.5f);
                _gazeTimer = 0f;
                _gazePhase = 0;
                _gazing = true;
            }

            _gazeTimer += Time.deltaTime;
            float w = 0f;

            switch (_gazePhase)
            {
                case 0: // ease-in
                    w = Mathf.SmoothStep(0f, _gazeTargetWeight,
                            Mathf.Clamp01(_gazeTimer / gazeTransitionSeconds));
                    if (_gazeTimer >= gazeTransitionSeconds) { _gazeTimer = 0f; _gazePhase = 1; }
                    break;

                case 1: // hold
                    w = _gazeTargetWeight;
                    if (_gazeTimer >= _gazeHoldTime) { _gazeTimer = 0f; _gazePhase = 2; }
                    break;

                case 2: // ease-out
                    w = Mathf.SmoothStep(_gazeTargetWeight, 0f,
                            Mathf.Clamp01(_gazeTimer / gazeTransitionSeconds));
                    if (_gazeTimer >= gazeTransitionSeconds)
                    {
                        priorityManager.SubmitRequest(AnimationChannel.Idle, _gazeActiveShape, 0f);
                        priorityManager.ClearRequest(AnimationChannel.Idle, _gazeActiveShape);
                        _gazing = false;
                        ScheduleNextGaze();
                        return;
                    }
                    break;
            }

            priorityManager.SubmitRequest(AnimationChannel.Idle, _gazeActiveShape, w);
        }

        private void ScheduleNextGaze()
        {
            _nextGazeTime = Time.time + Random.Range(gazeIntervalRange.x, gazeIntervalRange.y);
        }

        // ── Breathing ────────────────────────────────────────────────────────
        private void UpdateBreathing()
        {
            if (!_hasHeadBone) return;
            float offset = Mathf.Sin(Time.time * (2f * Mathf.PI / breathingPeriodSeconds))
                           * breathingAmplitude;
            headOrNeckBone.localPosition = _headRestLocalPos + new Vector3(0f, offset, 0f);
        }
    }
}