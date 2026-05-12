using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Reads Animator-driven bone rotations each LateUpdate, feeds them through
    /// the PCHIP + arc-length hold scheduler, and writes back the stepped pose.
    ///
    /// Fixes vs. previous version:
    ///   - Default tau lowered to 5° (was 15°) — reduces foot/ground clipping and
    ///     gives the stepper enough resolution to not miss fast rotations.
    ///   - ExcludeKeywords: bones whose name contains any of these strings are
    ///     skipped (remain smooth). Default excludes foot/toe bones which clip
    ///     into the ground when their rotation is held while the root moves.
    ///   - Animator state flush: when the Animator transitions to a new state
    ///     (e.g. idle → jump-attack), all held poses are reset immediately to the
    ///     current bone rotation. This prevents the filth visually facing the
    ///     wrong direction when the attack animation fires.
    /// </summary>
    public class AnimationStepper : MonoBehaviour
    {
        public float  Tau                  = 5f;   // degrees — lower = more accurate, more frequent steps
        public int    CandidatesPerSegment = 2;    // 1-4 arc-length candidates per monotone segment

        // Bones whose name contains any of these strings (case-insensitive) are
        // excluded from stepping and remain at their Animator-driven rotation.
        // Foot and toe bones cause ground-clipping when held while the root moves.
        public string[] ExcludeKeywords = { "foot", "toe", "heel" };

        private Transform[]          _bones;
        private HoldFrameScheduler[] _schedulers;
        private bool[]               _excluded;
        private float                _startTime;
        private bool                 _ready;

        // Animator state flush
        private Animator             _animator;
        private int                  _lastStateHash = -1;

        private void Start()
        {
            _bones      = GetComponentsInChildren<Transform>();
            _schedulers = new HoldFrameScheduler[_bones.Length];
            _excluded   = new bool[_bones.Length];
            _animator   = GetComponentInChildren<Animator>();

            for (int i = 0; i < _bones.Length; i++)
            {
                _excluded[i]   = IsExcluded(_bones[i].name);
                _schedulers[i] = _excluded[i]
                    ? null
                    : new HoldFrameScheduler(Tau, CandidatesPerSegment);
            }

            _startTime = Time.time;
            _ready     = true;

            int active = 0;
            foreach (var e in _excluded) if (!e) active++;
            Plugin.Log.LogInfo(
                $"[AnimationStepper] {gameObject.name} — " +
                $"{active}/{_bones.Length} bones active, τ={Tau}°, n={CandidatesPerSegment}");
        }

        private void LateUpdate()
        {
            if (!_ready) return;

            float t = Time.time - _startTime;

            // Pull the live config value every frame. The PluginConfigurator slider
            // writes to Plugin.AnimTau; reading it here means the effect is
            // visible on the very next frame with no restart required.
            float liveTau = Plugin.AnimTau;

            // Flush holds when Animator changes state (e.g. idle → jump-attack).
            if (_animator != null)
            {
                int hash = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
                if (hash != _lastStateHash)
                {
                    FlushAllHolds();
                    _lastStateHash = hash;
                }
            }

            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] == null || _excluded[i]) continue;

                // Sync tau before each update so the scheduler uses the current
                // slider value, not the value it was constructed with.
                _schedulers[i].Tau = liveTau;

                Quaternion held = _schedulers[i].Update(t, _bones[i].localRotation);
                _bones[i].localRotation = held;
            }
        }

        // Reset every scheduler to the bone's current rotation.
        // Called on Animator state transitions so new animations start clean.
        private void FlushAllHolds()
        {
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] == null || _excluded[i]) continue;
                _schedulers[i].Reset(_bones[i].localRotation);
            }
        }

        private bool IsExcluded(string boneName)
        {
            if (ExcludeKeywords == null) return false;
            string lower = boneName.ToLowerInvariant();
            foreach (string kw in ExcludeKeywords)
                if (lower.Contains(kw.ToLowerInvariant())) return true;
            return false;
        }

        public void Deactivate()
        {
            enabled = false;
        }
    }
}
