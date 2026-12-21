using BepInEx.Configuration;
using UnityEngine;

namespace CompanionSomatic
{
    public static class SomaticConfig
    {
        // === Общие настройки и баланс эмоций ===
        public static ConfigEntry<bool> IncludePlayerCharacter;
        public static ConfigEntry<bool> ShowDebugOverlay;
        public static ConfigEntry<KeyCode> ToggleDebugKey;
        public static ConfigEntry<float> BaseGainSpeed;
        public static ConfigEntry<float> BaseDecaySpeed;
        public static ConfigEntry<bool> EnableCastleLifeFix;
        public static ConfigEntry<float> MinRoutineInterval;
        public static ConfigEntry<float> MaxRoutineInterval;

        // === Визуал лица и пота ===
        public static ConfigEntry<Color> BlushColorConfig;
        public static ConfigEntry<float> MaxBlushAlpha;
        public static ConfigEntry<float> SweatGlossBoost;
        public static ConfigEntry<float> MinPeakSweatGloss;

        // === Покраснение тела от шлепков (Body Blush) ===
        public static ConfigEntry<bool> EnableBodyBlush;
        public static ConfigEntry<Color> BodyBlushColor;
        public static ConfigEntry<float> MaxBodyBlushAlpha;
        public static ConfigEntry<float> BodyBlushRiseDuration;
        public static ConfigEntry<float> BodyBlushCooldownDuration;

        // === VFX (Сердечки) ===
        public static ConfigEntry<bool> EnableHeartVfx;
        public static ConfigEntry<float> HeartVfxMinArousal;
        public static ConfigEntry<float> HeartVfxPeakArousal;
        public static ConfigEntry<float> HeartVfxAmbientMinRate;
        public static ConfigEntry<float> HeartVfxAmbientMaxRate;
        public static ConfigEntry<float> HeartVfxPeakRate;
        public static ConfigEntry<float> HeartVfxDecayVelocityThreshold;
        public static ConfigEntry<float> HeartVfxSurgeVelocityThreshold;
        public static ConfigEntry<Color> HeartVfxSurgeTint;
        public static ConfigEntry<Color> HeartVfxPeakTint;

        // === Аудио (Дыхание и стоны от Arousal) ===
        public static ConfigEntry<bool> EnableArousalMoans;

        // === Физика груди (DuckType.Jiggle) ===
        public static ConfigEntry<bool> EnableBreastPhysics;
        public static ConfigEntry<int> BreastUpdateMode;
        
        // === Физика груди при касаниях и шлепках ===
        public static ConfigEntry<float> BreastCaressCoupling;
        public static ConfigEntry<float> BreastImpactCoupling;

        // === Гравитация груди и Morph74 ===
        public static ConfigEntry<bool> EnableGravityAddon;
        public static ConfigEntry<bool> DisableVanillaJiggle;
        public static ConfigEntry<float> GravityStrength;
        public static ConfigEntry<float> InertiaStrength;
        public static ConfigEntry<float> VerticalStiffness;
        public static ConfigEntry<float> VerticalDamping;
        public static ConfigEntry<float> MaxAngleDown;
        public static ConfigEntry<float> MaxAngleUp;
        public static ConfigEntry<float> MaxAngleSide;
        public static ConfigEntry<bool> CompensateStandingPose;

        public static ConfigEntry<bool> EnableMorph74;
        public static ConfigEntry<float> Morph74Sensitivity;
        public static ConfigEntry<float> Morph74MaxDelta;
        public static ConfigEntry<bool> OnlyWhenTopless;

        // === Фильтры одежды (Clothing State) ===
        public static ConfigEntry<string> OpenChestOutfitsList;
        public static ConfigEntry<string> ButtocksCoveringOutfitsList;

        public static void Initialize(ConfigFile config)
        {
            // General & Castle AI
            IncludePlayerCharacter = config.Bind("General Settings", "Include Player Character", true,
                "True: enable emotional reactions and ENF poses for the main player character. False: companions only.");
            EnableCastleLifeFix = config.Bind("General Settings", "Enable Castle Life Fix", true,
                "Fixes companion animation freeze after Free Pose Mode and restores autonomous castle behavior.");
            ShowDebugOverlay = config.Bind("Debug Settings", "Show Debug Overlay", false,
                "Show the diagnostic emotion overlay above companions.");
            ToggleDebugKey = config.Bind("Debug Settings", "Toggle Overlay Key", KeyCode.F8,
                "Key to toggle the debug overlay on/off.");

            BaseGainSpeed = config.Bind("Balance Settings", "Base Gain Speed", 25f,
                "Base speed of embarrassment increase per second.");
            BaseDecaySpeed = config.Bind("Balance Settings", "Base Decay Speed", 15f,
                "Base speed of embarrassment decrease per second.");

            MinRoutineInterval = config.Bind("Castle AI Settings", "Min Routine Interval", 60f,
                "Minimum time in seconds before a companion changes her activity or furniture in the castle.");
            MaxRoutineInterval = config.Bind("Castle AI Settings", "Max Routine Interval", 180f,
                "Maximum time in seconds before a companion changes her activity or furniture in the castle.");

            // Skin Visual Settings
            BlushColorConfig = config.Bind("Visual Settings", "Blush Color", new Color(0.99f, 0.0f, 0.106f, 1.0f),
                "Tint color for the dynamic cheek blush decal.");
            MaxBlushAlpha = config.Bind("Visual Settings", "Max Blush Intensity", 0.99f,
                "Maximum alpha transparency (0.0 to 1.0) of the blush decal at 100 Embarrassment.");
            SweatGlossBoost = config.Bind("Visual Settings", "Sweat Gloss Boost", 0.30f,
                "Additional skin smoothness added at 100% emotional stress.");
            MinPeakSweatGloss = config.Bind("Visual Settings", "Min Peak Sweat Gloss", 0.12f,
                "Minimum target skin smoothness at 100% stress.");

            // Body Blush (Slap Marks & Flush)
            EnableBodyBlush = config.Bind("Visual Settings", "Enable Body Blush", true,
                "Enable gradual skin redness on chest/buttocks after physical impacts.");
            BodyBlushColor = config.Bind("Visual Settings", "Body Blush Color", new Color(0.97f, 0.0f, 0.106f, 1.0f),
                "Tint color for body slap redness.");
            MaxBodyBlushAlpha = config.Bind("Visual Settings", "Max Body Blush Alpha", 0.99f,
                "Maximum alpha transparency (0.0 to 1.0) of body redness at peak.");
            BodyBlushRiseDuration = config.Bind("Visual Settings", "Body Blush Rise Seconds", 10f,
                "Time in seconds for skin redness to bloom after an impact (test default: 4s; realistic: 10-15s).");
            BodyBlushCooldownDuration = config.Bind("Visual Settings", "Body Blush Cooldown Seconds", 800.0f,
                "Time in seconds for body redness to completely fade away (test default: 45s; realistic: 300-900s).");

            // Hearts VFX
            EnableHeartVfx = config.Bind("Visual Settings", "Enable Arousal Hearts VFX", true,
                "Spawn floating heart particles above characters when their arousal increases.");
            HeartVfxMinArousal = config.Bind("Visual Settings", "Hearts VFX Min Arousal", 25f,
                "Minimum Arousal level (0-100) required for background (ambient) floating hearts.");
            HeartVfxPeakArousal = config.Bind("Visual Settings", "Hearts VFX Peak Arousal", 92f,
                "Arousal level (0-100) that triggers the peak/climax heart emission mode.");
            HeartVfxAmbientMinRate = config.Bind("Visual Settings", "Hearts VFX Ambient Min Rate", 0.25f,
                "Minimum background hearts per second right above the Min Arousal threshold.");
            HeartVfxAmbientMaxRate = config.Bind("Visual Settings", "Hearts VFX Ambient Max Rate", 1.8f,
                "Maximum background hearts per second just below Peak Arousal.");
            HeartVfxPeakRate = config.Bind("Visual Settings", "Hearts VFX Peak Spawn Rate", 9.5f,
                "Hearts per second spawned during Peak Arousal.");
            HeartVfxDecayVelocityThreshold = config.Bind("Visual Settings", "Hearts VFX Decay Block Speed", 1.2f,
                "Arousal drop speed (units/sec) above which even background hearts are suppressed.");
            HeartVfxSurgeVelocityThreshold = config.Bind("Visual Settings", "Hearts VFX Surge Speed Threshold", 2.2f,
                "Arousal gain speed (units/sec) that triggers a surge burst of hearts.");
            HeartVfxSurgeTint = config.Bind("Visual Settings", "Hearts VFX Surge Tint", new Color(1.00f, 0.72f, 0.78f, 1.00f),
                "Color multiplier applied to surge burst hearts.");
            HeartVfxPeakTint = config.Bind("Visual Settings", "Hearts VFX Peak Tint", new Color(0.85f, 0.15f, 0.25f, 1.00f),
                "Crimson color multiplier applied to hearts during Peak Arousal.");

            // Audio Settings
            EnableArousalMoans = config.Bind("Audio Settings", "Enable Arousal Breathing & Moans", false,
                "Enable continuous breathing and soft moan audio clips driven by character Arousal (disabled by default).");

            // Breast Physics
            EnableBreastPhysics = config.Bind("Breast Physics", "Enabled", true,
                "Enable custom breast jiggle sliders and physics.");
            BreastUpdateMode = config.Bind("Breast Physics", "Update Mode", 0,
                "0 = Auto, 1 = Per Frame, 2 = Post Frame, 3 = On Physics Update");
            BreastCaressCoupling = config.Bind("Breast Physics", "Caress Velocity Coupling", 0.35f,
                "How strongly gentle caressing hands pull the breast Jiggle bone along (0.0 = off, 0.35 = soft, 0.8 = strong).");
            BreastImpactCoupling = config.Bind("Breast Physics", "Impact Velocity Coupling", 1.15f,
                "How strongly physical slaps/impacts transfer velocity to the breast Jiggle bone.");


            // Gravity Addon & Morph 74
            EnableGravityAddon = config.Bind("GravityAddon", "EnableAddon", true,
                "Enable custom breast gravity and linear inertia simulation.");
            DisableVanillaJiggle = config.Bind("GravityAddon", "DisableVanillaJiggle", false,
                "Disable built-in DuckType.Jiggle physics (for testing).");
            GravityStrength = config.Bind("GravityAddon", "GravityStrength", 1.0f,
                "Gravity strength multiplier (0 = off, 1 = normal).");
            InertiaStrength = config.Bind("GravityAddon", "InertiaStrength", 0.0f,
                "Linear inertia multiplier (0 = static gravity sag only, 1 = full dynamic bounce).");
            VerticalStiffness = config.Bind("GravityAddon", "VerticalStiffness", 180.0f,
                "Spring stiffness for vertical bounce.");
            VerticalDamping = config.Bind("GravityAddon", "VerticalDamping", 10.0f,
                "Damping factor for oscillation decay.");
            MaxAngleDown = config.Bind("GravityAddon", "MaxAngleDown", 14.0f,
                "Maximum downward/forward sag angle in degrees.");
            MaxAngleUp = config.Bind("GravityAddon", "MaxAngleUp", 10.0f,
                "Maximum upward bounce angle in degrees.");
            MaxAngleSide = config.Bind("GravityAddon", "MaxAngleSide", 5.0f,
                "Maximum lateral gravity shift angle in degrees.");
            CompensateStandingPose = config.Bind("GravityAddon", "CompensateStandingPose", true,
                "Subtract baseline standing gravity offset so the default pose remains unchanged.");

            EnableMorph74 = config.Bind("Morph74Experiment", "EnableMorph74", true,
                "Drive blendshape 74 (breast lift/compression) when breasts move upward.");
            Morph74Sensitivity = config.Bind("Morph74Experiment", "Morph74Sensitivity", 4.0f,
                "Blendshape weight sensitivity per degree of upward lift.");
            Morph74MaxDelta = config.Bind("Morph74Experiment", "Morph74MaxDelta", 45.0f,
                "Maximum additional blendshape weight added above the character's base value.");
            OnlyWhenTopless = config.Bind("Morph74Experiment", "OnlyWhenTopless", true,
                "Apply Morph74 only when the chest is uncovered to prevent clipping through clothing.");

            // Clothing Filters
            OpenChestOutfitsList = config.Bind("Clothing Filters", "Open Chest Outfits", "Body Harness, Christmas Style Red Corset, Valentina Bra",
                "Comma-separated item names in armor/bra slots that leave the chest uncovered (for embarrassment, Morph74, and nipple visibility).");
            ButtocksCoveringOutfitsList = config.Bind("Clothing Filters", "Buttocks Covering Outfits", "",
                "Comma-separated item names (checked across armor, leggings, bra, panties, stockings, suspenders) that cover or block buttocks jiggle on slap. Empty = buttocks exposed by default.");

        }
    }
}
