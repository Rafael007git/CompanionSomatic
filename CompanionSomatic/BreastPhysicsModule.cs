using Assets.DuckType.Jiggle;
using FurnitureAnimations;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace CompanionSomatic
{
    public static partial class BreastPhysicsModule
    {
        public static readonly string[] Names = new string[]
        {
            "Jelly", "Spring", "Hold", "Mass", "Angle", "Limit", "Gravity", "Inertia", "Free3D"
        };

        public static readonly Dictionary<string, float> Values = new Dictionary<string, float>();
        public static readonly Dictionary<string, Slider> Sliders = new Dictionary<string, Slider>();
        public static readonly HashSet<Jiggle> Jiggles = new HashSet<Jiggle>();
        public static Transform Viewport = null;

        private static bool _kinematicSubscribed;

        public static void InitializeKinematicReactions()
        {
            if (_kinematicSubscribed) return;
            _kinematicSubscribed = true;

            LoveKinematicBridge.OnDetailedProximitySample -= HandleDetailedProximity;
            LoveKinematicBridge.OnDetailedProximitySample += HandleDetailedProximity;

            LoveKinematicBridge.OnDetailedImpactSample -= HandleDetailedImpact;
            LoveKinematicBridge.OnDetailedImpactSample += HandleDetailedImpact;

            PluginSomatic.Log?.LogInfo("[BreastPhysics] Subscribed to LoveKinematicBridge (Caress + Impact).");
        }

        private static void HandleDetailedProximity(
            CharacterCustomization source,
            string sourceZone,
            CharacterCustomization target,
            string targetZone,
            string exactSubZone,
            float distance,
            float maxContactRadius,
            Vector3 worldRelativeVelocity)
        {
            bool isPectoral = targetZone == "Pectorals" || targetZone == "LeftPectoral" || targetZone == "RightPectoral";
            if (target == null || !isPectoral) return;
            if (worldRelativeVelocity.sqrMagnitude < 0.0004f) return;

            float coupling = SomaticConfig.BreastCaressCoupling != null
                ? SomaticConfig.BreastCaressCoupling.Value
                : 0.35f;
            if (coupling <= 0.001f) return;

            float depthFactor = maxContactRadius > 0.001f
                ? Mathf.Clamp01(1f - (distance / maxContactRadius))
                : 1f;

            string sideZone = !string.IsNullOrEmpty(exactSubZone) ? exactSubZone : targetZone;
            float scale = coupling * (0.35f + 0.65f * depthFactor) * Time.deltaTime * 28f;
            BreastGravityAddon.AddExternalImpulse(target, sideZone, worldRelativeVelocity * scale);
        }

        private static void HandleDetailedImpact(
            CharacterCustomization source,
            string sourceZone,
            CharacterCustomization target,
            string targetZone,
            string exactSubZone,
            float intensity,
            Vector3 impactVelocity)
        {
            bool isPectoral = targetZone == "Pectorals" || targetZone == "LeftPectoral" || targetZone == "RightPectoral";
            if (target == null || !isPectoral || intensity <= 0.01f) return;

            float coupling = SomaticConfig.BreastImpactCoupling != null
                ? SomaticConfig.BreastImpactCoupling.Value
                : 1.15f;
            if (coupling <= 0.001f) return;

            string sideZone = !string.IsNullOrEmpty(exactSubZone) ? exactSubZone : targetZone;
            Vector3 impulse = impactVelocity * (coupling * intensity);
            BreastGravityAddon.AddExternalImpulse(target, sideZone, impulse);
        }

        public static void ApplyValue(Jiggle jiggle, string key, float val)
        {
            switch (key)
            {
                case "Jelly": jiggle.Dampening = 1f - val; break;
                case "Spring": jiggle.SpringStrength = val; break;
                case "Hold": jiggle.SoftLimitInfluence = 1f - val; break;
                case "Mass": jiggle.SoftLimitStrength = 1f - val; break;
                case "Angle": jiggle.HingeAngle = 150f * val; break;
                case "Limit": jiggle.AngleLimit = 90f * val; break;
                case "Gravity":
                    jiggle.Gravity = 2f * val;
                    jiggle.UseCenterOfMass = (jiggle.Gravity > 0.001f || jiggle.CenterOfMassInertia > 0.001f);
                    if (jiggle.UseCenterOfMass)
                        jiggle.CenterOfMass = new Vector3(0f, 0f, 1f);
                    break;
                case "Inertia":
                    jiggle.CenterOfMassInertia = 5f * val;
                    jiggle.UseCenterOfMass = (jiggle.Gravity > 0.001f || jiggle.CenterOfMassInertia > 0.001f);
                    if (jiggle.UseCenterOfMass)
                        jiggle.CenterOfMass = new Vector3(0f, 0f, 1f);
                    break;
                case "Free3D":
                    jiggle.Hinge = (val < 0.5f);
                    break;
                default: break;
            }
        }

        public static float GetValue(Jiggle jiggle, string key)
        {
            switch (key)
            {
                case "Jelly": return 1f - jiggle.Dampening;
                case "Spring": return jiggle.SpringStrength;
                case "Hold": return 1f - jiggle.SoftLimitInfluence;
                case "Mass": return 1f - jiggle.SoftLimitStrength;
                case "Angle": return jiggle.HingeAngle / 150f;
                case "Limit": return jiggle.AngleLimit / 90f;
                case "Gravity": return jiggle.UseCenterOfMass ? (jiggle.Gravity / 2f) : 0f;
                case "Inertia": return jiggle.UseCenterOfMass ? (jiggle.CenterOfMassInertia / 5f) : 0f;
                case "Free3D": return jiggle.Hinge ? 0f : 1f;
                default: return 0f;
            }
        }

        public static void UpdatePerFrame()
        {
            if (!SomaticConfig.EnableBreastPhysics.Value || SomaticConfig.BreastUpdateMode.Value != 1) return;
            foreach (var jiggle in Jiggles)
            {
                if (jiggle == null) continue;
                jiggle.ScheduledUpdate(Time.deltaTime);
                BreastGravityAddon.ProcessBone(jiggle, Time.deltaTime);
            }
        }

        public static void ApplyValue(string key, float val)
        {
            var cc = Global.code != null && Global.code.uiCustomization != null
                ? Global.code.uiCustomization.curCharacterCustomization
                : null;
            if (!cc) return;

            foreach (var jiggle in cc.body.rootBone.GetComponentsInChildren<Jiggle>())
            {
                if (jiggle.name.EndsWith("Pectoral"))
                {
                    ApplyValue(jiggle, key, val);
                }
            }
            Values[$"{cc.name}/{key}"] = val;
        }

        public static void AddSlider(UICustomization __instance, Transform viewport, string key, float init)
        {
            var template = __instance.panelSkin.GetComponentInChildren<Slider>();
            var displayName = key.Replace('_', ' ');
            var slider = UnityEngine.Object.Instantiate(template, viewport);
            slider.onValueChanged = new Slider.SliderEvent();
            slider.name = displayName;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = init;
            slider.onValueChanged.AddListener((float val) => ApplyValue(key, val));
            slider.transform.GetComponentInChildren<Text>().text = displayName;
            UnityEngine.Object.Destroy(slider.GetComponentInChildren<LocalizationText>());
            Sliders[key] = slider;
        }

        [HarmonyPatch(typeof(UICustomization), "Start")]
        public static class UICustomization_Start_Patch
        {
            public static void Postfix(UICustomization __instance)
            {
                var cc = __instance.curCharacterCustomization;
                if (!SomaticConfig.EnableBreastPhysics.Value || cc == null) return;

                Viewport = __instance.panelBreasts.transform.GetChild(0).GetChild(0).GetChild(0);
                var title = UnityEngine.Object.Instantiate(Viewport.GetChild(0), Viewport);
                title.GetComponent<Text>().text = "Breast Physics";
                title.name = "Breast Physics";
                UnityEngine.Object.Destroy(title.GetComponentInChildren<LocalizationText>());

                Sliders.Clear();
                foreach (var jiggle in cc.body.rootBone.GetComponentsInChildren<Jiggle>())
                {
                    if (jiggle.name.EndsWith("Pectoral"))
                    {
                        AddSlider(__instance, Viewport, "Jelly", 1f - jiggle.Dampening);
                        AddSlider(__instance, Viewport, "Spring", jiggle.SpringStrength);
                        AddSlider(__instance, Viewport, "Hold", 1f - jiggle.SoftLimitInfluence);
                        AddSlider(__instance, Viewport, "Mass", 1f - jiggle.SoftLimitStrength);
                        AddSlider(__instance, Viewport, "Angle", jiggle.HingeAngle / 150f);
                        AddSlider(__instance, Viewport, "Limit", jiggle.AngleLimit / 90f);
                        AddSlider(__instance, Viewport, "Gravity", GetValue(jiggle, "Gravity"));
                        AddSlider(__instance, Viewport, "Inertia", GetValue(jiggle, "Inertia"));
                        AddSlider(__instance, Viewport, "Free3D", GetValue(jiggle, "Free3D"));
                        break;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(UICustomization), "Open")]
        public static class UICustomization_Open_Patch
        {
            public static void Postfix(CharacterCustomization customization, bool isOpenChangeName = true)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value || customization == null) return;

                foreach (var jiggle in customization.body.rootBone.GetComponentsInChildren<Jiggle>())
                {
                    if (jiggle.name.EndsWith("Pectoral"))
                    {
                        foreach (var slider in Sliders)
                        {
                            slider.Value.value = GetValue(jiggle, slider.Key);
                        }
                        break;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Mainframe), "SaveCharacterCustomization")]
        public static class Mainframe_SaveCharacterCustomization_Patch
        {
            public static void Postfix(Mainframe __instance, CharacterCustomization customization)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value || customization == null) return;
                try
                {
                    foreach (var entry in Values)
                    {
                        var key = entry.Key.Split('/');
                        if (customization.name != key[0]) continue;
                        var id = $"{__instance.foldername}/BreastPhysics/{customization.name}.txt?tag={key[1]}";
                        ES2.Save(entry.Value, id);
                    }
                }
                catch (Exception e)
                {
                    PluginSomatic.Log?.LogError("BreastPhysics OnSave: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(Mainframe), "LoadCharacterCustomization")]
        public static class Mainframe_LoadCharacterCustomization_Patch
        {
            public static void Postfix(Mainframe __instance, CharacterCustomization gen)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value || gen == null) return;

                var item = $"{__instance.foldername}/BreastPhysics/{gen.name}.txt";
                if (ES2.Exists(item))
                {
                    var data = ES2.LoadAll(item);
                    foreach (var jiggle in gen.body.rootBone.GetComponentsInChildren<Jiggle>())
                    {
                        if (jiggle.name.EndsWith("Pectoral"))
                        {
                            foreach (var d in data.loadedData)
                            {
                                ApplyValue(jiggle, d.Key, (float)d.Value);
                                Values[$"{gen.name}/{d.Key}"] = (float)d.Value;
                            }
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Mainframe), "SaveCharacterPreset")]
        public static class Mainframe_SaveCharacterPreset_Patch
        {
            public static void Postfix(CharacterCustomization customization, string presetname, string creator, Texture2D profile)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value || customization == null) return;
                try
                {
                    foreach (var jiggle in customization.body.rootBone.GetComponentsInChildren<Jiggle>())
                    {
                        if (jiggle.name.EndsWith("Pectoral"))
                        {
                            foreach (var name in Names)
                            {
                                var val = GetValue(jiggle, name);
                                ES2.Save(val, $"Character Presets/{presetname}/BreastPhysics.txt?tag={name}");
                            }
                            break;
                        }
                    }
                }
                catch (Exception e)
                {
                    PluginSomatic.Log?.LogError(e);
                }
            }
        }

        [HarmonyPatch(typeof(Mainframe), "LoadCharacterPreset")]
        public static class Mainframe_LoadCharacterPreset_Patch
        {
            public static void Postfix(CharacterCustomization gen, string presetname)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value || gen == null) return;
                var item = $"Character Presets/{presetname}/BreastPhysics.txt";
                if (ES2.Exists(item))
                {
                    var data = ES2.LoadAll(item);
                    foreach (var jiggle in gen.body.rootBone.GetComponentsInChildren<Jiggle>())
                    {
                        if (jiggle.name.EndsWith("Pectoral"))
                        {
                            foreach (var d in data.loadedData)
                            {
                                ApplyValue(jiggle, d.Key, (float)d.Value);
                                if (Sliders.TryGetValue(d.Key, out Slider slider) && slider != null)
                                {
                                    slider.value = (float)d.Value;
                                }
                            }
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Jiggle), "Start")]
        public static class Jiggle_Start_Patch
        {
            public static void Prefix(Jiggle __instance)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value) return;
                var cc = __instance.GetComponentInParent<CharacterCustomization>();
                if (cc && __instance.name.EndsWith("Pectoral"))
                {
                    foreach (var name in Names)
                    {
                        if (Values.TryGetValue($"{cc.name}/{name}", out float val))
                        {
                            ApplyValue(__instance, name, val);
                        }
                    }
                    __instance.transform.localRotation = Quaternion.identity;
                }
            }
            public static void Postfix(Jiggle __instance)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value) return;
                Jiggles.Add(__instance);
                JiggleScheduler.Deregister(__instance);
            }
        }

        [HarmonyPatch(typeof(Jiggle), "OnDestroy")]
        public static class Jiggle_OnDestroy_Patch
        {
            public static void Postfix(Jiggle __instance)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value) return;
                Jiggles.Remove(__instance);
                BreastGravityAddon.Unregister(__instance);
            }
        }

        [HarmonyPatch(typeof(Jiggle), "LateUpdate")]
        public static class Jiggle_LateUpdate_Patch
        {
            public static bool Prefix(Jiggle __instance)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value) return true;
                if (SomaticConfig.BreastUpdateMode.Value == 0 || SomaticConfig.BreastUpdateMode.Value == 2)
                {
                    __instance.ScheduledUpdate(Time.deltaTime);
                    BreastGravityAddon.ProcessBone(__instance, Time.deltaTime);
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(Jiggle), "FixedUpdate")]
        public static class Jiggle_FixedUpdate_Patch
        {
            public static bool Prefix(Jiggle __instance)
            {
                if (!SomaticConfig.EnableBreastPhysics.Value) return true;
                if (SomaticConfig.BreastUpdateMode.Value == 3)
                {
                    __instance.ScheduledUpdate(Time.deltaTime);
                    BreastGravityAddon.ProcessBone(__instance, Time.deltaTime);
                }
                return false;
            }
        }
    }
}