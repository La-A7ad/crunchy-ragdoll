using HarmonyLib;
using OnTwos.Runtime;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Harmony patches that bolt the OnTwos stepper system onto ULTRAKILL's
    /// Enemy instances.
    ///
    /// Only one patch now: Enemy.Awake.
    /// GoLimp is no longer patched. Instead, <see cref="KinematicWatcher"/>
    /// is added alongside OnTwosAuthoring and detects the ragdoll transition
    /// by watching the physics hierarchy directly — when any tracked
    /// Rigidbody goes non-kinematic, ActivateRagdoll() is called and the
    /// watcher destroys itself.
    ///
    /// This works for any enemy whose ragdoll is activated by the standard
    /// Unity kinematic-flip pattern (isKinematic: true → false on death),
    /// regardless of which method ULTRAKILL uses internally to trigger it.
    ///
    /// What we know about Filth (the only confirmed-working enemy):
    ///   • No Animator — head bob is script-driven. AnySource mode is forced.
    ///   • BoneRoot is taken from SkinnedMeshRenderer.rootBone to exclude
    ///     sibling non-bone transforms (Melee_Husk, BiteTrail, SwingCheck,
    ///     Seasonal Hats) from the stepped set.
    /// </summary>
    [HarmonyPatch(typeof(Enemy), "Awake")]
    public static class EnemyAwakePatch
    {
        private static void Postfix(Enemy __instance)
        {
            if (__instance == null || !__instance.isZombie) return;

            // Idempotency guard — pooling can re-fire Awake on the same object.
            // OnTwosAuthoring is [DisallowMultipleComponent] so AddComponent
            // would throw; check first.
            if (__instance.gameObject.GetComponent<OnTwosAuthoring>() != null) return;

            var authoring = __instance.gameObject.AddComponent<OnTwosAuthoring>();

            // Profile must be set before AttachAnimationStepper so the gate
            // inside OnTwosAuthoring.Awake (Profile?.LiveAnimation != null)
            // passes. AddComponent already fired Awake with a null Profile,
            // which is why we call AttachAnimationStepper explicitly here
            // rather than relying on AutoBindOnAwake.
            authoring.Profile        = ProfileBridge.Get();
            authoring.AddDiagnostics = Plugin.LogDiagnostics;

            // SkinnedMeshRenderer.rootBone is the true skinning hierarchy root.
            // Using it instead of the auto-binder's fallback prevents hitboxes
            // and effect transforms that are siblings of Bone001 from being
            // swept into the stepped bone set.
            var smr = __instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && smr.rootBone != null)
                authoring.BoneRoot = smr.rootBone;

            authoring.AttachAnimationStepper();

            // Add the kinematic watcher. It finds the ragdoll Rigidbodies from
            // authoring.PhysicsRoot (already resolved by AutoResolveBindings in
            // OnTwosAuthoring.Awake), polls them each FixedUpdate, and calls
            // ActivateRagdoll() the moment any of them goes non-kinematic.
            __instance.gameObject.AddComponent<KinematicWatcher>().Authoring = authoring;
        }
    }

    /// <summary>
    /// Watches the ragdoll-skeleton Rigidbodies on the enemy for the
    /// kinematic→dynamic transition that signals real death.
    ///
    /// CRITICAL: the Enemy's own root Rigidbody (the one used by KnockBack /
    /// StopKnockBack / UpdateKnockback for NavMesh-blended physics movement)
    /// flips isKinematic every time the enemy is hit, not just on death. The
    /// per-limb ragdoll bodies under the skeleton only release in
    /// HandleStandardDeath. So the root rb is filtered out of the watch
    /// list at Start — only the joint-chain bodies are observed.
    ///
    /// Bodies are collected from <see cref="OnTwosAuthoring.PhysicsRoot"/> on
    /// Start (one frame after Awake, so AutoResolveBindings has already run
    /// and PhysicsRoot is populated). On death, ULTRAKILL flips every limb
    /// body to non-kinematic in a single foreach loop, so watching any of
    /// them is sufficient — first hit fires the transition.
    /// </summary>
    internal sealed class KinematicWatcher : MonoBehaviour
    {
        internal OnTwosAuthoring Authoring;

        private Rigidbody[] _bodies;

        private void Start()
        {
            Transform physicsRoot = Authoring != null ? Authoring.PhysicsRoot : null;

            if (physicsRoot == null)
            {
                Plugin.Log?.LogWarning(
                    $"[CrunchyRagdoll] KinematicWatcher on {gameObject.name}: " +
                    "PhysicsRoot is null — watcher disabled.");
                Destroy(this);
                return;
            }

            // Collect every Rigidbody under PhysicsRoot, then drop the root rb.
            // The root rb is on the Enemy GameObject itself (same GameObject as
            // this watcher) and is used by KnockBack(rb.isKinematic = false) —
            // a false-positive death signal. Per-limb ragdoll bodies live on
            // child bones and only flip on real death.
            var all = physicsRoot.GetComponentsInChildren<Rigidbody>(true);
            int kept = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                // Filter out the Enemy's NavMesh-blended root rb.
                if (all[i].gameObject == gameObject) continue;
                if (all[i].transform == physicsRoot) continue;
                all[kept++] = all[i];
            }
            System.Array.Resize(ref all, kept);
            _bodies = all;

            if (_bodies.Length == 0)
            {
                Plugin.Log?.LogWarning(
                    $"[CrunchyRagdoll] KinematicWatcher on {gameObject.name}: " +
                    "no ragdoll Rigidbodies found (only the root rb was present) — " +
                    "watcher disabled.");
                Destroy(this);
            }
        }

        private void FixedUpdate()
        {
            if (Authoring == null) { Destroy(this); return; }

            for (int i = 0; i < _bodies.Length; i++)
            {
                // Null check: a body could be destroyed by pooling or
                // dismemberment mid-fight.
                if (_bodies[i] == null) continue;

                if (!_bodies[i].isKinematic)
                {
                    // At least one ragdoll body has gone dynamic — the enemy
                    // is dying. Hand off to OnTwos and stop watching.
                    Authoring.ActivateRagdoll();
                    Destroy(this);
                    return;
                }
            }
        }
    }
}
