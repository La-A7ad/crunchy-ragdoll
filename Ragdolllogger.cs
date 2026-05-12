using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Diagnostic logger attached alongside RagdollStepper on enemy death.
    /// Captures the data needed to tune RagdollStepper thresholds:
    ///   - Per-bone mass and initial velocity snapshot at death
    ///   - Ground impact events (bone name, impact speed, timestamp)
    ///   - Per-bone velocity magnitude sampled every LogInterval seconds
    ///   - Final settled velocities
    ///
    /// Disable or remove this component before shipping — it allocates strings
    /// every LogInterval seconds and generates verbose log output.
    /// </summary>
    public class RagdollLogger : MonoBehaviour
    {
        // How often to emit a velocity sample line (seconds).
        public float LogInterval = 0.1f;

        // Stop sampling after this many seconds to avoid logspam on long deaths.
        public float MaxLogDuration = 5f;

        private Rigidbody[] _rigidbodies;
        private float        _deathTime;
        private float        _lastLogTime;
        private bool         _done;

        private void Start()
        {
            _rigidbodies = GetComponentsInChildren<Rigidbody>();
            _deathTime   = Time.time;
            _lastLogTime = _deathTime;

            LogDeathSnapshot();

            // Attach ground contact listeners to every rigidbody.
            foreach (Rigidbody rb in _rigidbodies)
            {
                if (rb == null) continue;
                var listener = rb.gameObject.AddComponent<CollisionListener>();
                listener.BoneName  = rb.name;
                listener.DeathTime = _deathTime;
            }
        }

        private void FixedUpdate()
        {
            if (_done) return;

            float elapsed = Time.fixedTime - _deathTime;
            if (elapsed > MaxLogDuration)
            {
                LogFinalSnapshot();
                _done = true;
                return;
            }

            if (Time.fixedTime - _lastLogTime < LogInterval) return;
            _lastLogTime = Time.fixedTime;

            // One line per sample: t, then per-bone linear+angular speed.
            var sb = new StringBuilder();
            sb.Append($"[RagdollLogger] {gameObject.name} t={elapsed:F3}s |");

            foreach (Rigidbody rb in _rigidbodies)
            {
                if (rb == null) continue;
                float linSpeed = rb.velocity.magnitude;
                float angSpeed = rb.angularVelocity.magnitude * Mathf.Rad2Deg;
                sb.Append($" {rb.name}: lin={linSpeed:F3} ang={angSpeed:F1}deg/s |");
            }

            Plugin.Log.LogInfo(sb.ToString());
        }

        private void LogDeathSnapshot()
        {
            Plugin.Log.LogInfo(
                $"[RagdollLogger] === DEATH SNAPSHOT: {gameObject.name} at t={_deathTime:F3} ===");
            Plugin.Log.LogInfo(
                $"[RagdollLogger] gravity={Physics.gravity}");

            foreach (Rigidbody rb in _rigidbodies)
            {
                if (rb == null) continue;
                Plugin.Log.LogInfo(
                    $"[RagdollLogger]   bone={rb.name} " +
                    $"mass={rb.mass:F3} " +
                    $"vel={rb.velocity} (mag={rb.velocity.magnitude:F3}) " +
                    $"angVel={rb.angularVelocity} (mag={rb.angularVelocity.magnitude * Mathf.Rad2Deg:F1}deg/s)");
            }
        }

        private void LogFinalSnapshot()
        {
            float elapsed = Time.time - _deathTime;
            Plugin.Log.LogInfo(
                $"[RagdollLogger] === FINAL SNAPSHOT: {gameObject.name} at t+{elapsed:F3}s ===");

            foreach (Rigidbody rb in _rigidbodies)
            {
                if (rb == null) continue;
                Plugin.Log.LogInfo(
                    $"[RagdollLogger]   bone={rb.name} " +
                    $"vel={rb.velocity.magnitude:F3}m/s " +
                    $"ang={rb.angularVelocity.magnitude * Mathf.Rad2Deg:F1}deg/s");
            }
        }
    }

    /// <summary>
    /// Attached to individual ragdoll bones to capture ground contact events.
    /// Logs bone name, impact speed, and time since death on first collision.
    /// </summary>
    public class CollisionListener : MonoBehaviour
    {
        public string BoneName;
        public float  DeathTime;

        private void OnCollisionEnter(Collision collision)
        {
            float impactSpeed = collision.relativeVelocity.magnitude;
            float elapsed     = Time.time - DeathTime;

            Plugin.Log.LogInfo(
                $"[RagdollLogger] IMPACT: {BoneName} hit '{collision.gameObject.name}' " +
                $"speed={impactSpeed:F3}m/s at t+{elapsed:F3}s");

            // Log post-impact velocity so we can see the bounce magnitude.
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
                Plugin.Log.LogInfo(
                    $"[RagdollLogger]   post-impact vel={rb.velocity.magnitude:F3}m/s " +
                    $"ang={rb.angularVelocity.magnitude * Mathf.Rad2Deg:F1}deg/s");
        }
    }
}
