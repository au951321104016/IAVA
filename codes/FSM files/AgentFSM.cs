using System;
using UnityEngine;

namespace IAVA.Core
{
    /// <summary>
    /// The six states of the conversational character (FR-09).
    /// </summary>
    public enum AgentState
    {
        Idle,        // Running idle behaviours, accepts /stream requests
        Processing,  // TTS synthesis in progress
        Speaking,    // Audio + lip sync + behaviours active
        Interrupted, // Mid-utterance interrupt received, audio stopped
        Resuming,    // New content after interrupt, transitioning back to Speaking
        Error        // TTS failure or timeout — auto-recovers after ErrorTimeoutSeconds
    }

    /// <summary>
    /// Six-state finite state machine for the conversational character (FR-09).
    /// Reachable from any state: Error (with auto-recovery timeout).
    ///
    /// Valid transitions:
    ///   Idle        → Processing  (on /stream request)
    ///   Processing  → Speaking    (TTS synthesis complete)
    ///   Processing  → Error       (TTS failure or timeout)
    ///   Speaking    → Idle        (speech finished naturally)
    ///   Speaking    → Interrupted (on /interrupt request)
    ///   Speaking    → Error       (unexpected failure)
    ///   Interrupted → Idle        (halt mode — wait for next /stream)
    ///   Interrupted → Resuming    (redirect mode — new content incoming)
    ///   Resuming    → Speaking    (new synthesis complete)
    ///   Resuming    → Error       (synthesis failure after interrupt)
    ///   Error       → Idle        (auto-recovery after ErrorTimeoutSeconds)
    ///   Any         → Error       (on unexpected failure)
    /// </summary>
    public class AgentFSM : MonoBehaviour
    {
        [Header("Timeouts")]
        [SerializeField] private float processingTimeoutSeconds = 10f;
        [SerializeField] private float errorTimeoutSeconds      = 5f;

        public AgentState CurrentState { get; private set; } = AgentState.Idle;

        // Timestamp of last state entry — used for timeout detection
        private float _stateEntryTime;

        // Interrupt state recording (FR-16)
        public int   LastInterruptWordIndex    { get; private set; }
        public float LastInterruptAudioTime    { get; private set; }
        public string LastInterruptPhoneme     { get; private set; }

        // Event fired on every state transition — API server and other
        // systems subscribe to this for real-time state push (Phase 4/6)
        public event Action<AgentState, AgentState> OnStateChanged;

        private void Update()
        {
            CheckTimeouts();
        }

        // ── Transition methods ────────────────────────────────────────────────

        public bool TryTransitionTo(AgentState newState)
        {
            if (!IsValidTransition(CurrentState, newState))
            {
                Debug.LogWarning($"[AgentFSM] Invalid transition: {CurrentState} → {newState}");
                return false;
            }

            AgentState previous = CurrentState;
            CurrentState = newState;
            _stateEntryTime = Time.time;

            Debug.Log($"[AgentFSM] {previous} → {newState}");
            OnStateChanged?.Invoke(previous, newState);
            return true;
        }

        /// <summary>
        /// Force transition to Error from any state.
        /// </summary>
        public void ForceError(string reason = "")
        {
            Debug.LogError($"[AgentFSM] → Error: {reason}");
            AgentState previous = CurrentState;
            CurrentState = AgentState.Error;
            _stateEntryTime = Time.time;
            OnStateChanged?.Invoke(previous, AgentState.Error);
        }

        /// <summary>
        /// Record interrupt state for FR-16 before transitioning to Interrupted.
        /// </summary>
        public void RecordInterrupt(int wordIndex, float audioTime, string phoneme)
        {
            LastInterruptWordIndex = wordIndex;
            LastInterruptAudioTime = audioTime;
            LastInterruptPhoneme   = phoneme;
        }

        // ── Timeout checking ─────────────────────────────────────────────────

        private void CheckTimeouts()
        {
            float elapsed = Time.time - _stateEntryTime;

            switch (CurrentState)
            {
                case AgentState.Processing:
                case AgentState.Resuming:
                    if (elapsed > processingTimeoutSeconds)
                        ForceError($"Processing timeout after {processingTimeoutSeconds}s");
                    break;

                case AgentState.Error:
                    if (elapsed > errorTimeoutSeconds)
                    {
                        Debug.Log("[AgentFSM] Error timeout — recovering to Idle.");
                        CurrentState    = AgentState.Idle;
                        _stateEntryTime = Time.time;
                        OnStateChanged?.Invoke(AgentState.Error, AgentState.Idle);
                    }
                    break;
            }
        }

        // ── Validation ───────────────────────────────────────────────────────

        private bool IsValidTransition(AgentState from, AgentState to)
        {
            // Error is reachable from any state
            if (to == AgentState.Error) return true;

            switch (from)
            {
                case AgentState.Idle:
                    return to == AgentState.Processing;

                case AgentState.Processing:
                    return to == AgentState.Speaking || to == AgentState.Idle;

                case AgentState.Speaking:
                    return to == AgentState.Idle || to == AgentState.Interrupted;

                case AgentState.Interrupted:
                    return to == AgentState.Idle || to == AgentState.Resuming;

                case AgentState.Resuming:
                    return to == AgentState.Speaking;

                case AgentState.Error:
                    return to == AgentState.Idle;

                default:
                    return false;
            }
        }

        // ── Status summary for /poll endpoint ────────────────────────────────

        public string GetStatusJson(string spokenText = "", string pendingText = "",
                                    float audioPosition = 0f)
        {
            return $"{{" +
                   $"\"state\":\"{CurrentState}\"," +
                   $"\"spokenText\":\"{EscapeJson(spokenText)}\"," +
                   $"\"pendingText\":\"{EscapeJson(pendingText)}\"," +
                   $"\"audioPosition\":{audioPosition:F3}," +
                   $"\"lastInterruptWordIndex\":{LastInterruptWordIndex}," +
                   $"\"lastInterruptAudioTime\":{LastInterruptAudioTime:F3}," +
                   $"\"lastInterruptPhoneme\":\"{EscapeJson(LastInterruptPhoneme ?? "")}\"" +
                   $"}}";
        }

        private string EscapeJson(string s) =>
            s?.Replace("\\", "\\\\").Replace("\"", "\\\"") ?? "";
    }
}
