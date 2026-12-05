using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CompanionSomatic
{
    public static class NippleGuardPatch
    {
        private static readonly Dictionary<CharacterCustomization, Dictionary<string, float>> _savedMorphs =
            new Dictionary<CharacterCustomization, Dictionary<string, float>>();

        private static bool IsNippleMorphKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key.IndexOf("Nipple", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Dictionary<string, float> GetMorphsDict(CharacterCustomization cc)
        {
            if (cc == null) return null;
            return Traverse.Create(cc).Field("morphsDict").GetValue<Dictionary<string, float>>()
                ?? Traverse.Create(cc).Field("morphs").GetValue<Dictionary<string, float>>();
        }

        [HarmonyPatch(typeof(CharacterCustomization), "RefreshAppearence")]
        [HarmonyPriority(Priority.Low)]
        public static class RefreshAppearence_NippleGuard_Patch
        {
            public static void Prefix(CharacterCustomization __instance)
            {
                var dict = GetMorphsDict(__instance);
                if (dict == null) return;

                ClothingStateCache.Invalidate(__instance);
                if (!ClothingStateCache.IsChestCovered(__instance)) return;

                var backup = new Dictionary<string, float>();
                var keys = new List<string>(dict.Keys);

                for (int i = 0; i < keys.Count; i++)
                {
                    string k = keys[i];
                    if (IsNippleMorphKey(k))
                    {
                        float val = dict[k];
                        if (Math.Abs(val) > 0.001f)
                        {
                            backup[k] = val;
                            dict[k] = 0f;
                        }
                    }
                }

                if (backup.Count > 0)
                {
                    _savedMorphs[__instance] = backup;
                }
            }

            public static void Postfix(CharacterCustomization __instance)
            {
                var dict = GetMorphsDict(__instance);
                if (dict == null) return;

                if (_savedMorphs.TryGetValue(__instance, out var backup))
                {
                    foreach (var kv in backup)
                    {
                        dict[kv.Key] = kv.Value;
                    }
                    _savedMorphs.Remove(__instance);
                }
            }
        }

        [HarmonyPatch(typeof(CharacterCustomization), "RefreshClothesVisibility")]
        [HarmonyPriority(Priority.Low)]
        public static class RefreshClothesVisibility_NippleGuard_Patch
        {
            public static void Postfix(CharacterCustomization __instance)
            {
                if (__instance == null) return;
                ClothingStateCache.Invalidate(__instance);
                __instance.RefreshAppearence();
            }
        }
    }
}
