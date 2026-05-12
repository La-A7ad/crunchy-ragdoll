using System;
using System.Collections.Generic;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Crunchy ragdoll driver.
    ///
    /// The physics rig stays authoritative and invisible. On death we clone the
    /// hierarchy, strip the clone down to renderers only, and then drive that
    /// visible proxy with stepped hold frames sampled from the live rigidbodies.
    ///
    /// That keeps Unity physics clean while still producing the low-framerate,
    /// chunky motion the tech spec calls for.
    /// </summary>
    public class RagdollStepper : MonoBehaviour
    {
        [Header("Crunch feel")]
        public float Tau = 12f;                     // degrees before the visual proxy snaps.
        public float PositionTau = 0.08f;           // world units before the proxy snaps.
        public int MinimumHoldFrames = 2;           // minimum physics frames to hold a pose.
        public int MaximumHoldFrames = 4;           // maximum hold before forcing a snap.

        [Header("Physics settle")]
        public float SettleVelocityThreshold = 0.75f;
        public float SettleAngularThreshold = 25f;  // deg/s
        public float SettleTime = 0.35f;
        public float WakeVelocityThreshold = 3.0f;

        [Header("Proxy rig")]
        public int SnapshotBufferSize = 120;
        public bool HideSourceRenderers = true;
        public bool StripProxyComponents = true;

        private Rigidbody[] _sourceBodies;
        private Transform[] _visualBones;
        private TrajectoryRecorder _recorder;
        private RigidbodySnapshotFrame _heldFrame;
        private GameObject _visualProxyRoot;

        private int _anchorIndex;
        private bool _initialized;
        private bool _settled;
        private float _settleTimer;
        private int _framesSinceSnap;
        private float _startTime;
        private Renderer[] _sourceRenderers;
        private Animator _sourceAnimator;

        private void Start()
        {
            _startTime = Time.fixedTime;

            _sourceAnimator = GetComponentInChildren<Animator>(true);

            BuildVisualProxy();   // MUST be first — Instantiate copies component state

            if (_sourceAnimator != null)
                _sourceAnimator.enabled = false;

            if (HideSourceRenderers)
            {
                _sourceRenderers = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < _sourceRenderers.Length; i++)
                {
                    if (_sourceRenderers[i] != null)
                        _sourceRenderers[i].enabled = false;
                }
            }

            CacheTrackedBodiesAndBones();

            if (_sourceBodies == null || _sourceBodies.Length == 0 || _visualBones == null || _visualBones.Length == 0)
            {
                Plugin.Log.LogWarning($"[RagdollStepper] {gameObject.name} — no tracked ragdoll bodies found.");
                enabled = false;
                return;
            }

            _anchorIndex = PickAnchorIndex(_sourceBodies);
            _recorder = new TrajectoryRecorder(Mathf.Max(8, SnapshotBufferSize), _sourceBodies.Length);

            Plugin.Log.LogInfo(
                $"[RagdollStepper] {gameObject.name} — {_sourceBodies.Length} tracked bones, crunchy visual proxy enabled");
        }

        private void FixedUpdate()
        {
            if (_sourceBodies == null || _sourceBodies.Length == 0 || _visualBones == null)
                return;

            // Prune bones destroyed or deactivated by ULTRAKILL's dismemberment system.
            // Must run before Capture — a destroyed Rigidbody records default(snapshot)
            // which has position (0,0,0). ApplyToTransforms would then snap that proxy
            // bone to world origin, causing the visible drift on dead-body hits.
            PruneDestroyedBodies();
            if (_sourceBodies.Length == 0) return;

            RigidbodySnapshotFrame rawFrame = _recorder.Capture(_sourceBodies, Time.fixedTime);

            if (!_initialized)
            {
                _heldFrame = rawFrame.Clone();
                _framesSinceSnap = 0;
                _settled = false;
                _settleTimer = 0f;
                _initialized = true;
                ApplyHeldFrame();
                return;
            }

            if (_settled)
            {
                if (AnchorWoke(rawFrame))
                {
                    _settled = false;
                    _settleTimer = 0f;
                    _heldFrame.CopyFrom(rawFrame);
                    _framesSinceSnap = 0;
                    Plugin.Log.LogInfo($"[RagdollStepper] {gameObject.name} woke at t+{Time.fixedTime - _startTime:F2}s");
                }
                else
                {
                    ApplyHeldFrame();
                    return;
                }
            }

            UpdateSettleState(rawFrame);

            if (ShouldSnap(rawFrame))
            {
                _heldFrame.CopyFrom(rawFrame);
                _framesSinceSnap = 0;
            }
            else
            {
                _framesSinceSnap++;
            }

            ApplyHeldFrame();
        }

        private void LateUpdate()
        {
            // Keep the proxy visually locked even if the render frame lands after
            // one or more FixedUpdates. The proxy is separate from the physics rig,
            // so this is safe.
            if (_initialized)
                ApplyHeldFrame();
        }

        private void ApplyHeldFrame()
        {
            if (_heldFrame == null || _visualBones == null)
                return;

            _heldFrame.ApplyToTransforms(_visualBones);
        }

        private bool ShouldSnap(RigidbodySnapshotFrame rawFrame)
        {
            // Read live config values every call — slider changes take effect
            // on the next FixedUpdate with no restart.
            int   minHold   = Plugin.MinHoldFrames;
            int   maxHold   = Plugin.MaxHoldFrames;
            float rotTau    = Plugin.RagdollTau;
            float posTau    = Plugin.RagdollPosTau;

            if (_framesSinceSnap < minHold)
                return false;

            if (_framesSinceSnap >= maxHold)
                return true;

            RigidbodySnapshot heldAnchor = _heldFrame[_anchorIndex];
            RigidbodySnapshot rawAnchor  = rawFrame[_anchorIndex];

            float positionDelta = Vector3.Distance(heldAnchor.Position, rawAnchor.Position);
            float rotationDelta = Quaternion.Angle(heldAnchor.Rotation, rawAnchor.Rotation);

            return positionDelta >= posTau || rotationDelta >= rotTau;
        }

        private void UpdateSettleState(RigidbodySnapshotFrame rawFrame)
        {
            if (AnchorStill(rawFrame))
            {
                _settleTimer += Time.fixedDeltaTime;
                if (_settleTimer >= SettleTime)
                {
                    _settled = true;
                    Plugin.Log.LogInfo($"[RagdollStepper] {gameObject.name} settled at t+{Time.fixedTime - _startTime:F2}s");
                }
            }
            else
            {
                _settleTimer = 0f;
            }
        }

        private bool AnchorStill(RigidbodySnapshotFrame rawFrame)
        {
            // Require ALL tracked bones to be below threshold before settling.
            // Checking only the anchor (heaviest bone, typically hips) caused premature
            // settle when the torso stopped but limbs were still flailing — the proxy
            // would freeze mid-tumble with arms outstretched, looking drifted.
            for (int i = 0; i < _sourceBodies.Length; i++)
            {
                RigidbodySnapshot snap = rawFrame[i];
                if (snap.Velocity.magnitude > SettleVelocityThreshold ||
                    snap.AngularVelocity.magnitude * Mathf.Rad2Deg > SettleAngularThreshold)
                    return false;
            }
            return true;
        }

        private bool AnchorWoke(RigidbodySnapshotFrame rawFrame)
        {
            RigidbodySnapshot snap = rawFrame[_anchorIndex];
            return snap.Velocity.magnitude >= WakeVelocityThreshold ||
                   snap.AngularVelocity.magnitude * Mathf.Rad2Deg >= (WakeVelocityThreshold * 6f);
        }

        private void BuildVisualProxy()
        {
            // Parent to null (scene root) — the proxy must NOT be a child of the source
            // enemy. If ULTRAKILL disables or destroys the source (e.g. pooling, hit
            // reactions, dismemberment), the proxy would be taken with it. Scene root
            // means the proxy outlives the source and we control its lifetime explicitly.
            GameObject clone = Instantiate(gameObject, transform.position, transform.rotation, null);
            clone.name = gameObject.name + " [CrunchProxy]";
            clone.SetActive(false);

            // CRITICAL — kill our own component types on the clone immediately, before
            // SetActive(true) gives them a chance to run Start(). Destroy() is deferred
            // to end-of-frame, so it does NOT prevent Start() from firing on the same
            // frame — that would cause the clone's RagdollStepper to spawn another proxy,
            // and so on until the cascade hits the Destroy wave. DestroyImmediate is safe
            // here because the object is still inactive.
            var cloneSteppers = clone.GetComponentsInChildren<RagdollStepper>(true);
            foreach (var c in cloneSteppers)
                if (c != null) DestroyImmediate(c);

            var cloneLoggers = clone.GetComponentsInChildren<RagdollLogger>(true);
            foreach (var c in cloneLoggers)
                if (c != null) DestroyImmediate(c);

            var cloneAnimSteppers = clone.GetComponentsInChildren<AnimationStepper>(true);
            foreach (var c in cloneAnimSteppers)
                if (c != null) DestroyImmediate(c);

            if (StripProxyComponents)
                StripToRenderersOnly(clone);

            clone.SetActive(true);

            // Force-enable all proxy renderers. ULTRAKILL OnDestroy callbacks
            // (EnemyIdentifier, Zombie, etc.) fire during DestroyImmediate in
            // StripToRenderersOnly and may disable renderers as cleanup. This
            // overrides whatever state they left behind.
            foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
            {
                r.enabled = true;
                var smr = r as SkinnedMeshRenderer;
                if (smr != null) smr.updateWhenOffscreen = true;
            }

            _visualProxyRoot = clone;
        }

        private void CacheTrackedBodiesAndBones()
{
    Rigidbody[] allBodies = GetComponentsInChildren<Rigidbody>(true);
    Transform proxyRoot = _visualProxyRoot.transform;
    Transform[] proxyTransforms = _visualProxyRoot.GetComponentsInChildren<Transform>(true);

    var proxyLookup = new Dictionary<string, Transform>(proxyTransforms.Length);
    for (int i = 0; i < proxyTransforms.Length; i++)
    {
        Transform t = proxyTransforms[i];
        if (t == null) continue;

        string path = GetPath(proxyRoot, t);
        proxyLookup[path] = t;
    }

    var sourceList = new List<Rigidbody>(allBodies.Length);
    var visualList = new List<Transform>(allBodies.Length);

    for (int i = 0; i < allBodies.Length; i++)
    {
        Rigidbody rb = allBodies[i];
        if (rb == null)
            continue;

        string path = GetPath(transform, rb.transform);
        if (!proxyLookup.TryGetValue(path, out Transform proxyBone) || proxyBone == null)
        {
            Plugin.Log.LogWarning($"[RagdollStepper] Missing proxy match for bone path '{path}'");
            continue;
        }

        sourceList.Add(rb);
        visualList.Add(proxyBone);
    }

    _sourceBodies = sourceList.ToArray();
    _visualBones = visualList.ToArray();

    Plugin.Log.LogInfo(
        $"[RagdollStepper] {gameObject.name} mapping complete: {_sourceBodies.Length} tracked bones, {_visualBones.Length} visual bones");
}
        private static string GetPath(Transform root, Transform target)
        {
            if (root == null || target == null)
                return string.Empty;

            if (root == target)
                return string.Empty;

            var stack = new Stack<string>(8);
            Transform current = target;
            while (current != null && current != root)
            {
                stack.Push(current.name);
                current = current.parent;
            }

            if (current == null)
                return string.Empty;

            return string.Join("/", stack.ToArray());
        }

       private static void StripToRenderersOnly(GameObject root)
{
    // Physics — use Destroy (deferred) for joints/rigidbodies/colliders because
    // Unity enforces the CharacterJoint→Rigidbody dependency at destruction time.
    // Deferring lets the engine resolve the dependency graph in the right order.
    var joints = root.GetComponentsInChildren<Joint>(true);
    for (int i = 0; i < joints.Length; i++)
    {
        if (joints[i] != null)
            UnityEngine.Object.Destroy(joints[i]);
    }

    var rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
    for (int i = 0; i < rigidbodies.Length; i++)
    {
        if (rigidbodies[i] != null)
            UnityEngine.Object.Destroy(rigidbodies[i]);
    }

    var colliders = root.GetComponentsInChildren<Collider>(true);
    for (int i = 0; i < colliders.Length; i++)
    {
        if (colliders[i] != null)
            UnityEngine.Object.Destroy(colliders[i]);
    }

    // MonoBehaviours and Animators — use DestroyImmediate because the object is
    // currently inactive (SetActive(false) was called before this). Deferred Destroy
    // would let ULTRAKILL's game scripts (Enemy, EnemyIdentifier, etc.) run Awake/Start
    // on the next SetActive(true), registering the proxy as a live enemy with the
    // game's systems before the Destroy wave fires. That causes hit-detection, pooling,
    // and damage callbacks to fire on the proxy. DestroyImmediate on an inactive object
    // is safe and has no frame-ordering side effects.
    var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
    for (int i = 0; i < behaviours.Length; i++)
    {
        if (behaviours[i] != null)
            UnityEngine.Object.DestroyImmediate(behaviours[i]);
    }

    var animators = root.GetComponentsInChildren<Animator>(true);
    for (int i = 0; i < animators.Length; i++)
    {
        if (animators[i] != null)
            UnityEngine.Object.DestroyImmediate(animators[i]);
    }
}

        private static int PickAnchorIndex(Rigidbody[] bodies)
        {
            if (bodies == null || bodies.Length == 0)
                return 0;

            int best = 0;
            float bestMass = bodies[0] != null ? bodies[0].mass : float.MinValue;

            for (int i = 1; i < bodies.Length; i++)
            {
                Rigidbody rb = bodies[i];
                if (rb == null) continue;
                if (rb.mass > bestMass)
                {
                    bestMass = rb.mass;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>
        /// Removes bones that ULTRAKILL has destroyed or deactivated (dismemberment, decapitation).
        /// When a limb is shot, ULTRAKILL calls Object.Destroy(rb) and SetActive(false) on the
        /// source bone. We must detect this before Capture so we never record a default snapshot
        /// (position 0,0,0) and snap a proxy bone to world origin.
        ///
        /// For destroyed Rigidbodies (Limb tag): rb == null after Destroy fires.
        /// For deactivated GameObjects (Head/EndLimb tag): rb != null but rb.gameObject is inactive.
        /// Both cases hide the proxy bone and remove the pair from tracking.
        ///
        /// When any bone is pruned the TrajectoryRecorder is rebuilt to match the new body count,
        /// and the stepper reinitializes from the current physics state.
        /// </summary>
        private void PruneDestroyedBodies()
        {
            bool dirty = false;
            for (int i = 0; i < _sourceBodies.Length; i++)
            {
                if (_sourceBodies[i] == null || !_sourceBodies[i].gameObject.activeInHierarchy)
                {
                    dirty = true;
                    break;
                }
            }
            if (!dirty) return;

            var newBodies = new List<Rigidbody>(_sourceBodies.Length);
            var newBones  = new List<Transform>(_visualBones.Length);

            for (int i = 0; i < _sourceBodies.Length; i++)
            {
                bool sourceGone = _sourceBodies[i] == null ||
                                  !_sourceBodies[i].gameObject.activeInHierarchy;

                if (sourceGone)
                {
                    // Hide the matching proxy bone so it disappears with the source.
                    // Don't destroy it — the proxy hierarchy must stay intact for
                    // sibling bones whose transforms we're still driving.
                    if (_visualBones[i] != null)
                        _visualBones[i].gameObject.SetActive(false);
                }
                else
                {
                    newBodies.Add(_sourceBodies[i]);
                    newBones.Add(_visualBones[i]);
                }
            }

            int removedCount = _sourceBodies.Length - newBodies.Count;
            _sourceBodies = newBodies.ToArray();
            _visualBones  = newBones.ToArray();

            Plugin.Log.LogInfo(
                $"[RagdollStepper] {gameObject.name} pruned {removedCount} destroyed bone(s), " +
                $"{_sourceBodies.Length} remaining");

            if (_sourceBodies.Length == 0) return;

            // Rebuild anchor and recorder to match the new body count.
            // TrajectoryRecorder validates body count on every Capture call, so
            // the old recorder would throw if we kept using it with fewer bodies.
            _anchorIndex = PickAnchorIndex(_sourceBodies);
            _recorder    = new TrajectoryRecorder(Mathf.Max(8, SnapshotBufferSize), _sourceBodies.Length);

            // Reinitialize so the first Capture after pruning seeds _heldFrame cleanly
            // rather than trying to CopyFrom a frame with the old (larger) body count.
            _heldFrame    = null;
            _initialized  = false;
        }

        private void OnDestroy()
        {
            CleanupProxy();
        }

        private void OnDisable()
        {
            // The source enemy being disabled does NOT mean the ragdoll is done —
            // ULTRAKILL may disable the GameObject for hit reactions, pooling prep,
            // or other game logic while the body is still in the middle of a fall.
            // Since the proxy is at scene root, it won't be destroyed automatically.
            // We stop updating here (FixedUpdate/LateUpdate won't run while disabled),
            // so the proxy freezes at its last held pose. That is correct behavior.
            //
            // When the source is actually destroyed, OnDestroy handles cleanup.
            // If you need pool-reuse support (re-enable after disable), add an
            // OnEnable that calls Start() to reinitialize.
            if (_sourceRenderers != null)
            {
                for (int i = 0; i < _sourceRenderers.Length; i++)
                {
                    if (_sourceRenderers[i] != null)
                        _sourceRenderers[i].enabled = true;
                }
            }
        }

        private void CleanupProxy()
        {
            if (_visualProxyRoot != null)
            {
                Destroy(_visualProxyRoot);
                _visualProxyRoot = null;
            }

            if (_sourceRenderers != null)
            {
                for (int i = 0; i < _sourceRenderers.Length; i++)
                {
                    if (_sourceRenderers[i] != null)
                        _sourceRenderers[i].enabled = true;
                }
            }
        }
    }
}
