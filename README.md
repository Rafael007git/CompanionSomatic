# Companion Somatic (BepInEx)

A **BepInEx** plugin for *She Will Punish Them* that adds dynamic emotional states, physiological skin reactions, particle VFX, procedural soft-body gravity/physics, and autonomous castle behavior to companions and the player character.

---

## Key Features

### 1. Dynamic Emotional & Modesty System
* **Context-Aware Clothing Detection:** Scans equipped armor, bras, panties, and full-body outfits (`hidePanties` support) to evaluate upper and lower body exposure.
* **Camera & Observer Gaze Sensors:** Embarrassment and awareness dynamically scale when a character is unclothed, observed at close range, or facing the camera/other characters.
* **Procedural Covering Poses (`enf_cover-*.bytes`):** When embarrassment exceeds the configured threshold (`55+`), characters smoothly blend into custom covering poses (`ES2` format) with movement-aware blending for walking and running.
* **Multi-Factor Emotional Balance:** Tracks **Embarrassment**, **Arousal**, and **Pain/Stimulation** simultaneously, dynamically influencing facial expressions, breathing, and posture.

### 2. Physiological, Surface & VFX Reactions
* **Dynamic Blush & Body Erythema:** Smoothly blends facial blush (`face_blush.png`) and localized upper/lower body redness overlays (`body_blush_top.png`, `body_blush_bottom.png`, `body_blush_both.png`) driven by emotional state, proximity caresses, and kinematic impacts.
* **Skin Sheen & Emotional VFX:** Dynamically adjusts skin smoothness (`_SmoothnessDeviate`) and triggers custom particle effects (`emotionHearts_vfx`) under elevated emotional intensity.
* **Procedural Breathing:** Modulates chest and abdomen blendshapes in real time, scaling breathing rate and depth with current arousal, stress, and stimulation.

### 3. Procedural Soft-Body Gravity & Kinematic Contact Physics
* **World-Space Breast Gravity & Inertia:** Enhances `DuckType.Jiggle` with configurable downward gravity sag, standing-pose compensation, and spring-damped inertia during movement and rotation.
* **Kinematic Touch & Impact Coupling:** Integrates with `Furniture Animations`' kinematic tracker (`LoveKinematicBridge`) so hand proximity caresses and impacts transfer physical impulses to soft-body bones and play randomized contact audio (`skinslap-01..05.ogg`).

### 4. Living Castle AI & Music Performances
* **Autonomous Castle Navigation:** Replaces static furniture teleportation with real NavMesh pathfinding—companions walk between rooms and interact naturally with castle furniture.
* **Smart Musical Sync:** When a companion performs on an instrument or stage spot with attached 3D audio (via *Furniture Animations Mod*), she finishes the active audio track before moving to her next routine.
* **Free Pose Recovery & Diagnostic HUD (`F8`):** Cleanly restores physics, animator speed, and NavMesh agents after exiting Free Pose Mode, with an optional `F8` debug overlay displaying live emotional and kinematic metrics.

---

## Requirements & Dependencies

* **BepInEx 5.x** (x64) for *She Will Punish Them*
* **Furniture Animations Mod** (`com.lorifel007.furnitureanimations`) — **Required** for autonomous furniture pose playback, audio synchronization, and kinematic proximity/impact tracking.
* **Tattoos Mod** (`aedenthorn.Tattoos`) — *Optional (Soft Dependency).*

---

## Installation

1. Install **BepInEx 5.x** and **Furniture Animations Mod**.
2. Extract the mod files into your `BepInEx\plugins\` directory:
   ```text
   BepInEx/
   └── plugins/
       ├── CompanionSomatic.dll
       └── CompanionEmotionsMod/
           ├── textures/
           │   ├── body_blush_both.png
           │   ├── body_blush_bottom.png
           │   ├── body_blush_top.png
           │   └── face_blush.png
           ├── sfx/
           │   └── skinslap-01.ogg .. skinslap-05.ogg
           ├── vfx/
           │   └── emotionHearts_vfx
           └── poses/
               └── enf_cover-01.bytes
   ```
3. Launch the game once to generate `BepInEx\config\com.lorifel007.companionsomatic.cfg`.

---

## Configuration (`com.lorifel007.companionsomatic.cfg`)

* **General & Castle AI:** Toggle player character inclusion, autonomous NavMesh castle wandering, and routine intervals (`60s` – `180s`).
* **Emotions & Visuals:** Adjust embarrassment gain/decay rates, blush tint and max intensity, skin sheen boost, and localized erythema decay.
* **Soft-Body Gravity & Contact Physics:** Tune gravity strength, vertical stiffness/damping, inertia, max pitch/yaw angles, and caress/impact coupling multipliers.
* **Debug Overlay:** Toggle the floating diagnostic HUD (`F8` by default).

---

## Roadmap

### Short-Term / Polishing
- **Sensor Geometry Calibration:** Fine-tune pectoral sensor anchor offsets and radii across skeleton scales and breast morph sliders.
- **Enhanced Stuck Recovery:** Improve narrow-corridor NavMesh obstacle avoidance and soft unstuck handling.
- **Persistent Emotion Memory:** Save and restore companion emotional baselines and traits across game sessions.

### Gameplay Expansion
- **Companion Awareness & Group Scenes:** Broadcast nearby music playback so idle companions gather around performers, dance, or use easels.
- **Personality Traits & Cross-Mod API:** Add behavioral traits (*Shy*, *Exhibitionist*, *Submissive*, etc.) and public hooks for external roleplay modules.

---

## Credits & Acknowledgments

* **Bugerry** — For the original *Breast Physics* mod logic that inspired the soft-body breast physics integration.
* **Curvaceous** — For generously sharing the buttock jiggle physics code and collaborating on cross-mod jiggle hooks.
* **Aedenthorn** — For *Pose Animations*, *Tattoos*, and the foundational BepInEx plugin patterns for *She Will Punish Them*.
