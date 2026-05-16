using HarmonyLib;
using OnTwos.Runtime;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Harmony patches that bolt the OnTwos stepper system onto ULTRAKILL's
    /// <c>Enemy</c> instances. The only files in the mod that touch
    /// ULTRAKILL-specific types (the <c>Enemy</c> class and its
    /// <c>isZombie</c> / <c>GoLimp</c> members).
    ///
    /// What we know about Filth (the only confirmed-working enemy):
    ///   • GameObject name is "ZombieFilth".
    ///   • No Animator — head bob is driven by some script in Assembly-CSharp
    ///     that writes localRotation directly. AnimationStepper therefore runs
    ///     in AnySource mode (read raw localRotation each LateUpdate).
    ///   • Skeleton root is "Bone001". Sibling non-bone transforms include
    ///     Melee_Husk (hitbox), BiteTrail (effect), SwingCheck (logic), and
    ///     Seasonal Hats (cosmetics) — these must not be stepped.
    ///
    /// Our defences against picking up non-bone transforms:
    ///   1. BoneRoot is set to SkinnedMeshRenderer.rootBone, which by Unity
    ///      convention is the actual skinning hierarchy root. Sibling
    ///      hitboxes/effects are excluded automatically.
    ///   2. If a hitbox happens to be parented to a bone (e.g. a weapon
    ///      attach point under the hand bone), the exclude-keyword list in
    ///      ProfileBridge.cs catches it by name.
    /// </summary>
    [HarmonyPatch(typeof(Enemy), "Awake")]
    public static class EnemyAwakePatch
    {
        private static void Postfix(Enemy __instance)
        {
            if (__instance == null || !__instance.isZombie) return;

            // Idempotency: pooling could re-Awake the same GameObject. Don't
            // re-add OnTwosAuthoring (it's marked DisallowMultipleComponent).
            if (__instance.gameObject.GetComponent<OnTwosAuthoring>() != null) return;

            var authoring = __instance.gameObject.AddComponent<OnTwosAuthoring>();

            // AddComponent fires OnTwosAuthoring.Awake before we set Profile,
            // so the gate inside Awake (Profile?.LiveAnimation != null) skips
            // AttachAnimationStepper. AutoResolveBindings does run, which is
            // mostly what we want — it sets PhysicsRoot via heuristics. We
            // override BoneRoot below from the actual SkinnedMeshRenderer
            // because the auto-binder's "no Animator → use sourceRoot"
            // fallback would include hitbox/effect sibling transforms.
            authoring.Profile        = ProfileBridge.Get();
            authoring.AddDiagnostics = Plugin.LogDiagnostics;

            // Set BoneRoot precisely so AnimationStepper doesn't sweep up
            // Melee_Husk, BiteTrail, SwingCheck, Seasonal Hats, etc.
            var smr = __instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && smr.rootBone != null)
            {
                authoring.BoneRoot = smr.rootBone;
            }

            authoring.AttachAnimationStepper();

            // Filth has no Animator. Force AnySource so the stepper doesn't
            // spend a frame warning about the missing Animator, and so the
            // state-transition flush isn't waiting on a watcher that will
            // never fire. AttachAnimationStepper sets Profile/AnimatorRoot/
            // BoneRoot but not Mode — we have to set it directly here.
            var stepper = authoring.GetComponent<AnimationStepper>();
            if (stepper != null)
            {
                stepper.Mode = AnimationStepper.StepperMode.AnySource;
            }
        }
    }

    [HarmonyPatch(typeof(Enemy), "GoLimp", new System.Type[] { typeof(bool) })]
    public static class EnemyGoLimpPatch
    {
        private static void Postfix(Enemy __instance)
        {
            if (__instance == null) return;

            // Bail if the master switch is off — let the vanilla ragdoll behave normally.
            if (!Plugin.MasterEnabled) return;

            // Zombies have an OnTwosAuthoring from Awake. Non-zombies derived
            // from Enemy don't, so attach here. This branch is currently
            // speculative (only Filth is confirmed) — leave it in so any
            // other Enemy subclass that uses GoLimp also gets stepped ragdolls.
            var authoring = __instance.gameObject.GetComponent<OnTwosAuthoring>();
            if (authoring == null)
            {
                authoring = __instance.gameObject.AddComponent<OnTwosAuthoring>();
                authoring.Profile        = ProfileBridge.Get();
                authoring.AddDiagnostics = Plugin.LogDiagnostics;
                // No AttachAnimationStepper — the enemy is dying, animation
                // stepping is irrelevant from here on.
            }

            // ActivateRagdoll is idempotent: safe to call repeatedly.
            authoring.ActivateRagdoll();
        }
    }
}
