using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace CrunchyRagdoll
{
    [BepInDependency("com.eternalunion.pluginconfig",
        BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid    = "com.crunchyragdoll.mod";
        public const string PluginName    = "CrunchyRagdoll";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log             { get; private set; }
        internal static Harmony         HarmonyInstance { get; private set; }

        // ── BepInEx config (.cfg file, always works) ─────────────────────────────
        // Edit:  BepInEx/config/com.crunchyragdoll.mod.cfg
        // Takes effect on next game launch.

        private static ConfigEntry<float> _cfgAnimTau;
        private static ConfigEntry<int>   _cfgGaussPoints;
        private static ConfigEntry<float> _cfgRagdollTau;
        private static ConfigEntry<float> _cfgRagdollPosTau;
        private static ConfigEntry<int>   _cfgMinHoldFrames;
        private static ConfigEntry<int>   _cfgMaxHoldFrames;

        // ── PluginConfigurator overlay (optional live sliders) ───────────────────
        // Accessible in-game from the main menu → Mod Configs button.
        // If PluginConfigurator is not installed this is silently skipped.
        private static PluginConfig _uiConfig;

        // ── Live-read accessors used by AnimationStepper / RagdollStepper ────────
        internal static float AnimTau
            => _uiConfig?.AnimTau       ?? _cfgAnimTau.Value;
        internal static int   GaussPoints
            => _uiConfig?.GaussPoints   ?? _cfgGaussPoints.Value;
        internal static float RagdollTau
            => _uiConfig?.RagdollTau    ?? _cfgRagdollTau.Value;
        internal static float RagdollPosTau
            => _uiConfig?.RagdollPosTau ?? _cfgRagdollPosTau.Value;
        internal static int   MinHoldFrames
            => _uiConfig?.MinHoldFrames ?? _cfgMinHoldFrames.Value;
        internal static int   MaxHoldFrames
            => _uiConfig?.MaxHoldFrames ?? _cfgMaxHoldFrames.Value;

        private new void Awake()
        {
            Log = Logger;

            // Register BepInEx config entries.
            // These write to BepInEx/config/com.crunchyragdoll.mod.cfg on first run.
            _cfgAnimTau = Config.Bind(
                "Animation", "CrunchinessDegrees", 5f,
                "Rotation deviation (degrees) before animation stepper snaps. Lower = more frames held.");
            _cfgGaussPoints = Config.Bind(
                "Animation", "HoldCandidatesPerSegment", 2,
                "Arc-length candidate points per PCHIP segment (1-4).");
            _cfgRagdollTau = Config.Bind(
                "Ragdoll", "CrunchinessDegrees", 12f,
                "Rotation deviation (degrees) before ragdoll proxy snaps.");
            _cfgRagdollPosTau = Config.Bind(
                "Ragdoll", "PositionThresholdMeters", 0.08f,
                "World-space translation (meters) before ragdoll proxy snaps.");
            _cfgMinHoldFrames = Config.Bind(
                "Ragdoll", "MinHoldFrames", 2,
                "Minimum physics frames to hold a ragdoll pose before snapping.");
            _cfgMaxHoldFrames = Config.Bind(
                "Ragdoll", "MaxHoldFrames", 4,
                "Maximum physics frames before forcing a snap regardless of deviation.");

            // Try to also register the PluginConfigurator live-slider UI.
            try
            {
                _uiConfig = new PluginConfig(_cfgAnimTau.Value,
                                             _cfgGaussPoints.Value,
                                             _cfgRagdollTau.Value,
                                             _cfgRagdollPosTau.Value,
                                             _cfgMinHoldFrames.Value,
                                             _cfgMaxHoldFrames.Value);
            }
            catch (System.Exception e)
            {
                Log.LogInfo($"[CrunchyRagdoll] PluginConfigurator not available, using .cfg file. ({e.GetType().Name})");
                _uiConfig = null;
            }

            HarmonyInstance = new Harmony(PluginGuid);
            HarmonyInstance.PatchAll();
            Log.LogInfo($"{PluginName} v{PluginVersion} loaded. " +
                        $"τ_anim={AnimTau}° τ_ragdoll={RagdollTau}° " +
                        $"hold=[{MinHoldFrames},{MaxHoldFrames}]");
        }
    }
}
