using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace CrunchyRagdoll
{
    /// <summary>
    /// BepInEx entry point.
    ///
    /// Responsibilities (kept deliberately thin):
    ///   - Register BepInEx config entries (the .cfg file source of truth)
    ///   - Optionally register the PluginConfigurator live-slider UI
    ///   - Expose live-read static accessors for every tunable
    ///   - Drive per-frame ProfileBridge sync so config changes propagate
    ///     into the OnTwosProfile that OnTwosAuthoring/AnimationStepper/
    ///     RagdollStepper actually read from
    ///
    /// All algorithm code lives in the OnTwos.* namespaces (compiled into
    /// this same DLL — see CrunchyRagdoll.csproj). This file deliberately
    /// knows nothing about PCHIP, hold-frame scheduling, or proxy building.
    /// </summary>
    [BepInDependency("com.eternalunion.pluginconfig",
        BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid    = "com.crunchyragdoll.mod";
        public const string PluginName    = "CrunchyRagdoll";
        public const string PluginVersion = "0.2.0";

        internal static ManualLogSource Log             { get; private set; }
        internal static Harmony         HarmonyInstance { get; private set; }

        // ── BepInEx config (.cfg file, always works) ─────────────────────────────
        // Edit:  BepInEx/config/com.crunchyragdoll.mod.cfg
        // τ slider changes take effect on the very next frame.

        private static ConfigEntry<bool>  _cfgMasterEnabled;
        private static ConfigEntry<float> _cfgAnimTau;
        private static ConfigEntry<int>   _cfgGaussPoints;
        private static ConfigEntry<float> _cfgRagdollTau;
        private static ConfigEntry<float> _cfgRagdollPosTau;
        private static ConfigEntry<int>   _cfgMinHoldFrames;
        private static ConfigEntry<int>   _cfgMaxHoldFrames;
        private static ConfigEntry<bool>  _cfgLogDiagnostics;

        // ── PluginConfigurator overlay (optional live sliders) ───────────────────
        // Accessible in-game from the main menu → Mod Configs button.
        // If PluginConfigurator is not installed this is silently skipped and
        // the BepInEx .cfg values are used directly.
        private static PluginConfig _uiConfig;

        // ── Live-read accessors used by ProfileBridge.SyncFromConfig ─────────────
        // Order of precedence: PluginConfigurator slider > BepInEx .cfg value.
        // The accessors are read every frame, so any change is visible immediately.

        internal static bool  MasterEnabled
            => _uiConfig?.MasterEnabled ?? _cfgMasterEnabled.Value;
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
        internal static bool  LogDiagnostics
            => _cfgLogDiagnostics.Value;  // not exposed in UI — debug-only

        private new void Awake()
        {
            Log = Logger;

            // ── BepInEx config bindings ──────────────────────────────────────
            _cfgMasterEnabled = Config.Bind(
                "General", "Enabled", true,
                "Master switch. When false, neither animation nor ragdoll stepping is applied.");

            _cfgAnimTau = Config.Bind(
                "Animation", "CrunchinessDegrees", 18f,
                "Rotation deviation (degrees) before animation stepper snaps. Lower = more frames held.");
            _cfgGaussPoints = Config.Bind(
                "Animation", "HoldCandidatesPerSegment", 1,
                "Arc-length candidate points per PCHIP segment (1-4).");

            _cfgRagdollTau = Config.Bind(
                "Ragdoll", "CrunchinessDegrees", 25f,
                "Rotation deviation (degrees) before ragdoll proxy snaps.");
            _cfgRagdollPosTau = Config.Bind(
                "Ragdoll", "PositionThresholdMeters", 0.15f,
                "World-space translation (meters) before ragdoll proxy snaps.");
            _cfgMinHoldFrames = Config.Bind(
                "Ragdoll", "MinHoldFrames", 3,
                "Minimum physics frames to hold a ragdoll pose before snapping.");
            _cfgMaxHoldFrames = Config.Bind(
                "Ragdoll", "MaxHoldFrames", 6,
                "Maximum physics frames before forcing a snap regardless of deviation.");

            _cfgLogDiagnostics = Config.Bind(
                "Debug", "LogDiagnostics", false,
                "Attach OnTwos RagdollLogger to each stepped ragdoll. Verbose — disable in normal play.");

            // ── Optional in-game UI ──────────────────────────────────────────
            try
            {
                _uiConfig = new PluginConfig(_cfgMasterEnabled.Value,
                                             _cfgAnimTau.Value,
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

            // ── Pre-warm the shared OnTwosProfile so first enemy spawn is fast ─
            ProfileBridge.Get();

            // ── Harmony patches (EnemyHook.cs) ───────────────────────────────
            HarmonyInstance = new Harmony(PluginGuid);
            HarmonyInstance.PatchAll();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded. " +
                        $"enabled={MasterEnabled} τ_anim={AnimTau}° τ_ragdoll={RagdollTau}° " +
                        $"hold=[{MinHoldFrames},{MaxHoldFrames}]");
        }

        // Per-frame sync from {BepInEx config, UI sliders} → OnTwosProfile.
        // Cost is a handful of float writes per frame on a single
        // ScriptableObject — trivial. The alternative (wiring
        // ConfigEntry.SettingChanged + PluginConfigurator value-change
        // callbacks) is more code with no measurable benefit.
        private void Update()
        {
            ProfileBridge.SyncFromConfig();
        }
    }
}
