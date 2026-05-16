using PluginConfig.API;
using PluginConfig.API.Decorators;
using PluginConfig.API.Fields;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Optional in-game configuration UI via PluginConfigurator.
    /// Accessible from Main Menu → Mod Configs → CrunchyRagdoll.
    ///
    /// If PluginConfigurator is not installed, the .ctor throws (caught in
    /// Plugin.Awake) and the mod falls back to the BepInEx .cfg file at
    /// BepInEx/config/com.crunchyragdoll.mod.cfg.
    /// </summary>
    internal sealed class PluginConfig
    {
        private readonly BoolField  _masterEnabled;
        private readonly FloatField _animTau;
        private readonly IntField   _gaussPoints;
        private readonly FloatField _ragdollTau;
        private readonly FloatField _ragdollPosTau;
        private readonly IntField   _minHoldFrames;
        private readonly IntField   _maxHoldFrames;

        internal bool  MasterEnabled => _masterEnabled.value;
        internal float AnimTau       => _animTau.value;
        internal int   GaussPoints   => _gaussPoints.value;
        internal float RagdollTau    => _ragdollTau.value;
        internal float RagdollPosTau => _ragdollPosTau.value;
        internal int   MinHoldFrames => _minHoldFrames.value;
        internal int   MaxHoldFrames => _maxHoldFrames.value;

        internal PluginConfig(bool masterEnabled,
                              float animTau, int gaussPoints,
                              float ragdollTau, float ragdollPosTau,
                              int minHold, int maxHold)
        {
            PluginConfigurator config = PluginConfigurator.Create(
                Plugin.PluginName, Plugin.PluginGuid);

            new ConfigHeader(config.rootPanel, "General");

            _masterEnabled = new BoolField(
                config.rootPanel, "Enable stepped animation", "master_enabled", masterEnabled);

            new ConfigHeader(config.rootPanel, "Animation (Live Enemies)");

            _animTau = new FloatField(
                config.rootPanel, "Crunchiness τ (degrees)", "anim_tau", animTau)
            {
                minimumValue = 0.5f,
                maximumValue = 45f,
                setToNearestValidValueOnUnvalidInput = true
            };

            _gaussPoints = new IntField(
                config.rootPanel, "Hold candidates per segment (1-4)", "anim_gauss", gaussPoints)
            {
                minimumValue = 1,
                maximumValue = 4,
                setToNearestValidValueOnUnvalidInput = true
            };

            new ConfigHeader(config.rootPanel, "Ragdoll (Death Physics)");

            _ragdollTau = new FloatField(
                config.rootPanel, "Ragdoll crunchiness τ (degrees)", "ragdoll_tau", ragdollTau)
            {
                minimumValue = 1f,
                maximumValue = 45f,
                setToNearestValidValueOnUnvalidInput = true
            };

            _ragdollPosTau = new FloatField(
                config.rootPanel, "Ragdoll position threshold (world units)", "ragdoll_pos_tau", ragdollPosTau)
            {
                minimumValue = 0.01f,
                maximumValue = 1f,
                setToNearestValidValueOnUnvalidInput = true
            };

            _minHoldFrames = new IntField(
                config.rootPanel, "Ragdoll min hold frames", "ragdoll_min_hold", minHold)
            {
                minimumValue = 1,
                maximumValue = 8,
                setToNearestValidValueOnUnvalidInput = true
            };

            _maxHoldFrames = new IntField(
                config.rootPanel, "Ragdoll max hold frames", "ragdoll_max_hold", maxHold)
            {
                minimumValue = 2,
                maximumValue = 16,
                setToNearestValidValueOnUnvalidInput = true
            };
        }
    }
}
