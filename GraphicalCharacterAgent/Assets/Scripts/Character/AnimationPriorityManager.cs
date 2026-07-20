using System.Collections.Generic;
using UnityEngine;

namespace IAVA.Character
{
    /// <summary>
    /// Priority channel, matching Table 3 of the dissertation report.
    /// Lower enum value = higher priority (channel 1 wins over channel 4).
    /// </summary>
    public enum AnimationChannel
    {
        InterruptOverride = 1, // highest - blend-to-neutral during interruption
        LipSync = 2,           // viseme poses from phoneme timing
        ExplicitBehaviour = 3, // head nods, eyebrow raises from API
        Idle = 4               // blinking, breathing, gaze shifts - lowest
    }

    /// <summary>
    /// A single requested blendshape weight from some channel. Channels submit
    /// these every frame (or on change); the manager composites per-blendshape
    /// by taking the highest-priority NON-ZERO request for each blendshape name.
    ///
    /// This is the Phase 1 skeleton only. Right now only the Idle channel is
    /// populated (by IdleBehaviour). InterruptOverride, LipSync, and
    /// ExplicitBehaviour channels are wired in but unused until Phase 3/4/6 -
    /// this is intentional so later phases don't require touching this class.
    /// </summary>
    public class AnimationPriorityManager : MonoBehaviour
    {
        [SerializeField] private BlendshapeController blendshapeController;

        // Per-channel requested weights: channel -> (blendshapeName -> weight 0-100)
        private readonly Dictionary<AnimationChannel, Dictionary<string, float>> _channelRequests
            = new Dictionary<AnimationChannel, Dictionary<string, float>>
            {
                { AnimationChannel.InterruptOverride, new Dictionary<string, float>() },
                { AnimationChannel.LipSync,           new Dictionary<string, float>() },
                { AnimationChannel.ExplicitBehaviour, new Dictionary<string, float>() },
                { AnimationChannel.Idle,              new Dictionary<string, float>() }
            };

        // Ordered highest priority first
        private static readonly AnimationChannel[] PriorityOrder =
        {
            AnimationChannel.InterruptOverride,
            AnimationChannel.LipSync,
            AnimationChannel.ExplicitBehaviour,
            AnimationChannel.Idle
        };

        private void Awake()
        {
            if (blendshapeController == null)
            {
                Debug.LogError("[AnimationPriorityManager] BlendshapeController not assigned.");
            }
        }

        /// <summary>
        /// A channel submits/updates its desired weight for a blendshape.
        /// Set weight to 0 (or call ClearRequest) when the channel no longer
        /// wants to influence that blendshape, so lower-priority channels can
        /// take over.
        /// </summary>
        public void SubmitRequest(AnimationChannel channel, string blendshapeName, float weight)
        {
            _channelRequests[channel][blendshapeName] = Mathf.Clamp(weight, 0f, 100f);
        }

        /// <summary>
        /// Explicitly remove a channel's request for a blendshape (rather than
        /// setting to 0) — useful when "no opinion" should differ from "force to zero",
        /// e.g. InterruptOverride forcing neutral vs. simply not caring about a shape.
        /// </summary>
        public void ClearRequest(AnimationChannel channel, string blendshapeName)
        {
            _channelRequests[channel].Remove(blendshapeName);
        }

        /// <summary>
        /// Clear every request a channel currently holds — e.g. when the
        /// behaviour queue is cancelled during the interrupt cascade (FR-10).
        /// </summary>
        public void ClearChannel(AnimationChannel channel)
        {
            _channelRequests[channel].Clear();
        }

        private void LateUpdate()
        {
            Composite();
        }

        /// <summary>
        /// For each blendshape name that ANY channel has an opinion on, resolve
        /// to the value from the highest-priority channel that has a request for it.
        /// </summary>
        private void Composite()
        {
            if (blendshapeController == null) return;

            // Reset ALL blendshapes to 0 first, then apply active requests on top.
            // This guarantees no stale values persist when a channel stops requesting a shape.
            blendshapeController.ResetAll();

            var namesToResolve = new HashSet<string>();
            foreach (AnimationChannel channel in PriorityOrder)
            {
                foreach (string name in _channelRequests[channel].Keys)
                    namesToResolve.Add(name);
            }

            foreach (string name in namesToResolve)
            {
                float resolvedWeight = 0f;
                foreach (AnimationChannel channel in PriorityOrder)
                {
                    if (_channelRequests[channel].TryGetValue(name, out float weight))
                    {
                        resolvedWeight = weight;
                        break;
                    }
                }
                blendshapeController.SetWeight(name, resolvedWeight);
            }
        }
    }
}
