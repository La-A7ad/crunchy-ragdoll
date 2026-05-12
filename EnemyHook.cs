using HarmonyLib;
using UnityEngine;

namespace CrunchyRagdoll
{
    [HarmonyPatch(typeof(Enemy), "Awake")]
    public static class EnemyAwakePatch
    {
        static void Postfix(Enemy __instance)
        {
            if (!__instance.isZombie) return;
            __instance.gameObject.AddComponent<AnimationStepper>();
        }
    }

    [HarmonyPatch(typeof(Enemy), "GoLimp", new System.Type[] { typeof(bool) })]
    public static class EnemyGoLimpPatch
    {
        static void Postfix(Enemy __instance)
        {
            // Disable live-animation stepper first — it must not fight the ragdoll.
            var stepper = __instance.gameObject.GetComponent<AnimationStepper>();
            if (stepper != null) stepper.Deactivate();

            // Attach ragdoll stepper. It records full Rigidbody snapshots in
            // FixedUpdate and restores them atomically until the body settles,
            // then sleeps until an external force (punch, explosion) wakes it.
            if (__instance.gameObject.GetComponent<RagdollStepper>() == null)
                __instance.gameObject.AddComponent<RagdollStepper>();

            // Diagnostic logger — remove before shipping.
            if (__instance.gameObject.GetComponent<RagdollLogger>() == null)
                __instance.gameObject.AddComponent<RagdollLogger>();
        }
    }
}
