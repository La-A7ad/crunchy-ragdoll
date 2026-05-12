# CrunchyRagdoll

A BepInEx 5 mod for **ULTRAKILL** that gives enemy animations and death ragdolls a low-framerate, stepped aesthetic — think Spider-Man: Into the Spider-Verse or old-school stop-motion.

> **Status:** Live animation stepping works. Ragdoll stepping (Phase B) is implemented as a visual-proxy system — physics are correct and the ragdoll is visible, but the stepped hold-frame scheduling on ragdoll motion is still being tuned. The mod is usable and open-sourced in its current state.

---

## What it does

### Live animation (works)
Enemies animate at their native framerate by default. CrunchyRagdoll intercepts the animation output every frame via a `LateUpdate` hook, fits a PCHIP curve to recent bone rotation history, and holds poses until the deviation from the fitted curve exceeds a threshold τ. The result is a choppy, stylized motion reminiscent of hand-drawn animation.

### Death ragdolls (visual proxy, in progress)
When an enemy dies, ULTRAKILL activates a pre-configured Unity ragdoll (CharacterJoints + Rigidbodies) on the enemy skeleton. CrunchyRagdoll:
1. Clones the enemy mesh into a separate "visual proxy" at scene root
2. Strips the proxy of all physics components, leaving only SkinnedMeshRenderers
3. Records the physics rig's state each FixedUpdate into a circular snapshot buffer
4. Drives the proxy bone transforms from those snapshots, applying a stepped hold-frame scheduler

The physics simulation is left completely untouched — no force modifications, no transform write-backs into the physics rig. This was a hard requirement: early prototypes that wrote `localRotation` to physics-driven bones caused CharacterJoint constraint errors to accumulate and launch bodies across the level.

---

## Technical approach

### PCHIP interpolation
Bone rotation trajectories are fitted with Piecewise Cubic Hermite Interpolating Polynomials (PCHIP, Fritsch–Carlson 1980). PCHIP guarantees monotone segments and C1 continuity — it doesn't overshoot between keyframes the way natural cubic splines do, which is important for bone rotations that must stay within joint limits.

### Arc-length candidate placement
Hold-frame candidates are placed by arc-length rather than Gauss–Legendre quadrature nodes. GL nodes minimize numerical integration error, which is the right objective for polynomial integration but wrong here. Arc-length distributes candidates uniformly in value-space (rotation-space), which is the correct objective for piecewise-constant approximation. Empirical testing on 10,000 random PCHIP segments showed arc-length reduced median max-error by ~49% over GL at the same candidate count.

### Deviation-threshold scheduler
A pose is held until the angle between the current physics/animation state and the held pose exceeds τ degrees, OR until a maximum hold count is reached. τ is configurable. Lower values = more frames sampled = smoother but less stylized. Higher values = longer holds = more "stop-motion" feel.

---

## Install (r2modman — recommended)

1. Install [r2modman](https://github.com/ebkr/r2modmanPlus)
2. Select ULTRAKILL as the game
3. Install **BepInEx** from the mod list
4. Optionally install **PluginConfigurator** by EternalsTeam for in-game sliders
5. Drop `CrunchyRagdoll.dll` into `BepInEx/plugins/CrunchyRagdoll/`

---

## Install (manual)

1. Install BepInEx 5 into your ULTRAKILL folder
2. Create `ULTRAKILL/BepInEx/plugins/CrunchyRagdoll/`
3. Copy `CrunchyRagdoll.dll` there
4. Launch the game

---

## Configuration

On first launch a config file is created at:
```
BepInEx/config/com.crunchyragdoll.mod.cfg
```

Edit it in any text editor and relaunch. The sections are:

```ini
[Animation]
# Degrees of rotation deviation before a new animation frame is sampled.
# Lower = more frames, smoother. Higher = longer holds, choppier.
CrunchinessDegrees = 5

# Arc-length candidate points per PCHIP segment (1–4).
HoldCandidatesPerSegment = 2

[Ragdoll]
# Same concept but for dead-body ragdoll proxy stepping.
CrunchinessDegrees = 12
PositionThresholdMeters = 0.08
MinHoldFrames = 2
MaxHoldFrames = 4
```

If **PluginConfigurator** is installed, all values are also accessible as live sliders from the main menu → **Mod Configs** → CrunchyRagdoll. Changes there take effect immediately without a relaunch.

---

## Build from source

**Prerequisites:** .NET SDK 6+, ULTRAKILL installed

```bash
git clone https://github.com/La-A7ad/crunchy-ragdoll.git
cd crunchy-ragdoll

# Copy and fill in your paths
cp GamePaths.props.example GamePaths.props
# Edit GamePaths.props with your ULTRAKILL and r2modman paths

dotnet build -c Release
# DLL is output to bin/Release/netstandard2.1/CrunchyRagdoll.dll
# If ProfileDir is set, it auto-deploys to your r2modman profile on build
```

**No GamePaths.props?** Set environment variables instead:
```bash
export ULTRAKILL_PATH="/path/to/steamapps/common/ULTRAKILL"
export R2MODMAN_PROFILE="/path/to/r2modmanPlus-local/ULTRAKILL/profiles/Default"
dotnet build -c Release
```

---

## Known issues

**Ragdoll proxy visibility** — During stripping of the visual proxy, ULTRAKILL's own `OnDestroy` callbacks on `EnemyIdentifier` and related scripts can disable mesh renderers. The mod force-enables all renderers after construction, but the timing depends on Unity's component destruction order. If a ragdoll body appears invisible, this is why.

**Phase B stepping not applied** — The snapshot buffer and deviation-threshold scheduler are implemented and wired up, but the step-hold logic runs on the proxy's SkinnedMeshRenderer bones rather than going through the full PCHIP pipeline used for live animation. The physics data is captured correctly; the aesthetic stepping layer is the missing piece.

**Settle detection** — After a ragdoll settles (all bone velocities below threshold for 1.5 seconds), the proxy freezes at the last held pose. ULTRAKILL's CharacterJoint constraints maintain ~4–8 deg/s of angular noise on settled bones indefinitely, so the settle threshold is checked on linear velocity only for structural bones (mass ≥ 5 kg).

**Dismemberment** — When ULTRAKILL severs a limb (Rigidbody destroyed, GameObject deactivated), the corresponding proxy bone is hidden and removed from the tracking array. The recorder is rebuilt to match the new bone count. This works but there is a 1-FixedUpdate gap where the destroyed bone's snapshot defaults to `(0,0,0)` before pruning catches it.

---

## Architecture

```
EnemyHook.cs          — Harmony patches: attaches AnimationStepper on Awake,
                        swaps to RagdollStepper on GoLimp
AnimationStepper.cs   — LateUpdate hook: PCHIP fit → arc-length candidates →
                        deviation-threshold hold scheduler → bone write
RagdollStepper.cs     — Visual proxy system: clone mesh, strip physics,
                        drive proxy transforms from FixedUpdate snapshots
TrajectoryRecorder.cs — Circular buffer of RigidbodySnapshot frames
HoldFrameScheduler.cs — Arc-length candidate placement + deviation check
MonotoneCubicSampler.cs — PCHIP evaluator with LUT-based arc-length inversion
pchip.cs              — Fritsch–Carlson PCHIP coefficient computation
DeviationThreshold.cs — Quaternion angle deviation check
ExtremaDetector.cs    — Local extrema detection for segment boundaries
Plugin.cs             — BepInEx entry point, config registration
PluginConfig.cs       — Optional PluginConfigurator live-slider UI
RagdollLogger.cs      — Diagnostic telemetry (disable before shipping)
```

---

## Why this was harder than expected

ULTRAKILL's husk enemies (Filth, Schism, Stray, etc.) **do** have fully configured ragdolls — CharacterJoints, Rigidbodies, masses, the works. The game just despawns bodies before the player notices. This mod makes that simulation visible.

The main technical hurdle: Unity's `CharacterJoint` reads each bone's `Transform` to compute constraint error. If you write `transform.localRotation` to a non-kinematic Rigidbody's bone to create a stepped effect, the joint sees the bone displaced from where the Rigidbody simulation left it, generates a corrective impulse, and that impulse accumulates every FixedUpdate. In practice, a Spine bone that should be subject to −40 m/s² gravity instead accelerated sideways to 20 m/s within 3 seconds of death. The only correct interfaces for non-kinematic bodies are force/velocity application, or the visual-proxy approach used here.

---

## License

MIT
