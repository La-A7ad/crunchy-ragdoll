using OnTwos.Runtime;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Bridges CrunchyRagdoll's BepInEx/PluginConfigurator config layer to the
    /// OnTwos runtime by maintaining a single, mod-owned <see cref="OnTwosProfile"/>
    /// ScriptableObject instance.
    ///
    /// Why a singleton profile:
    /// OnTwos was designed for Unity Editor authoring — you create a Profile
    /// asset, drop it onto an OnTwosAuthoring component, and rigs share it. In
    /// a BepInEx mod we can't ship .asset files cleanly, so we materialise the
    /// profile at runtime via <see cref="ScriptableObject.CreateInstance{T}"/>
    /// and keep its fields in sync with the live config every frame (cheap —
    /// a handful of float writes per Update).
    ///
    /// Every enemy that the mod attaches steppers to gets a reference to this
    /// same profile instance. OnTwos's AnimationStepper/RagdollStepper read τ
    /// live from the profile on every frame, so slider edits propagate without
    /// any wiring beyond what's here.
    /// </summary>
    internal static class ProfileBridge
    {
        private static OnTwosProfile _profile;

        // ULTRAKILL-specific transforms that live inside the enemy hierarchy
        // but are NOT skinned bones. The mod has confirmed these on Filth via
        // UnityExplorer; they're hitboxes, effect anchors, and cosmetic
        // attachment points that get visibly broken if stepping touches them.
        //
        // The match is substring + case-insensitive (see OnTwos BoneFilter),
        // so "Melee" alone catches "Melee_Husk", "Melee_Stray", etc.
        private static readonly string[] DefaultExcludeKeywords =
        {
            "foot", "toe", "heel",          // ground-contact bones (clip on hold)
            "Melee", "BiteTrail", "Swing",  // ULTRAKILL hitboxes / logic transforms
            "Seasonal Hats", "Hat",         // cosmetic attachments
            "Effect", "Particle", "Trail",  // generic VFX anchor names
        };

        /// <summary>
        /// Lazily construct (or return the cached) shared profile.
        /// Safe to call on the main thread at any point after Plugin.Awake.
        /// </summary>
        internal static OnTwosProfile Get()
        {
            if (_profile != null) return _profile;

            _profile = ScriptableObject.CreateInstance<OnTwosProfile>();
            _profile.name = "CrunchyRagdoll.RuntimeProfile";
            // ScriptableObject.CreateInstance constructs all serialised nested
            // settings (Global, LiveAnimation, Ragdoll, Settling, Proxy) using
            // their parameterless constructors — fields are already at their
            // documented defaults, we only need to override what the mod tunes.

            _profile.LiveAnimation.ExcludeKeywords = DefaultExcludeKeywords;

            SyncFromConfig();
            Plugin.Log?.LogInfo("[CrunchyRagdoll] OnTwosProfile materialised.");
            return _profile;
        }

        /// <summary>
        /// Copy current config values into the shared profile. Called every
        /// frame from <see cref="Plugin.Update"/> so PluginConfigurator slider
        /// edits propagate immediately. A no-op until <see cref="Get"/> has
        /// been called at least once.
        /// </summary>
        internal static void SyncFromConfig()
        {
            if (_profile == null) return;

            _profile.Global.Enabled        = Plugin.MasterEnabled;

            _profile.LiveAnimation.AnimTau     = Plugin.AnimTau;
            _profile.LiveAnimation.GaussPoints = Plugin.GaussPoints;

            _profile.Ragdoll.RagdollTau    = Plugin.RagdollTau;
            _profile.Ragdoll.RagdollPosTau = Plugin.RagdollPosTau;
            _profile.Ragdoll.MinHoldFrames = Plugin.MinHoldFrames;
            _profile.Ragdoll.MaxHoldFrames = Plugin.MaxHoldFrames;
        }
    }
}
