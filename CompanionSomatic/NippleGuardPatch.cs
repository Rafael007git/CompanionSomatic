using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CompanionSomatic
{
    [HarmonyPatch(typeof(CharacterCustomization))]
    public static class NippleGuardPatch
    {
        private static readonly AccessTools.FieldRef<CharacterCustomization, float> CachedNippleSizeRef =
            AccessTools.FieldRefAccess<CharacterCustomization, float>("cachedNippleSize");

        private static readonly AccessTools.FieldRef<CharacterCustomization, float> CachedNippleHeightRef =
            AccessTools.FieldRefAccess<CharacterCustomization, float>("cachedNippleHeight");

        private static readonly AccessTools.FieldRef<CharacterCustomization, bool> NippleStatsCachedRef =
            AccessTools.FieldRefAccess<CharacterCustomization, bool>("nippleStatsCached");

        private static readonly AccessTools.FieldRef<CharacterCustomization, float> NippleSizeRef =
            AccessTools.FieldRefAccess<CharacterCustomization, float>("nippleSize");

        private static readonly AccessTools.FieldRef<CharacterCustomization, float> NippleHeightRef =
            AccessTools.FieldRefAccess<CharacterCustomization, float>("nippleHeight");

        private struct SavedNippleStats
        {
            public bool HadCached;
            public float Size;
            public float Height;
        }

        private static readonly Dictionary<CharacterCustomization, SavedNippleStats> _savedStats =
            new Dictionary<CharacterCustomization, SavedNippleStats>();

        /// <summary>
        /// Страховка: если игра ещё не запомнила базовые морфы сосков персонажа до надевания одежды,
        /// считываем их напрямую из полей или SkinnedMeshRenderer тела.
        /// </summary>
        private static void EnsureNippleStatsCached(CharacterCustomization cc)
        {
            if (cc == null || NippleStatsCachedRef(cc)) return;

            float baseSize = NippleSizeRef(cc);
            float baseHeight = NippleHeightRef(cc);

            if (cc.body != null && cc.body.sharedMesh != null)
            {
                int idxSize = cc.body.sharedMesh.GetBlendShapeIndex("PBMNippleSize");
                if (idxSize < 0) idxSize = cc.body.sharedMesh.GetBlendShapeIndex("NippleSize");
                if (idxSize >= 0) baseSize = cc.body.GetBlendShapeWeight(idxSize);

                int idxHeight = cc.body.sharedMesh.GetBlendShapeIndex("PBMNippleHeight");
                if (idxHeight < 0) idxHeight = cc.body.sharedMesh.GetBlendShapeIndex("NippleHeight");
                if (idxHeight >= 0) baseHeight = cc.body.GetBlendShapeWeight(idxHeight);
            }

            CachedNippleSizeRef(cc) = baseSize;
            CachedNippleHeightRef(cc) = baseHeight;
            NippleStatsCachedRef(cc) = true;
        }

        private static readonly System.Reflection.MethodInfo FixNipplesMethod =
            AccessTools.Method(typeof(CharacterCustomization), "fixNipples");

        [HarmonyPatch("RefreshClothesVisibility")]
        [HarmonyPostfix]
        private static void RefreshClothesVisibility_Postfix(CharacterCustomization __instance)
        {
            ClothingStateCache.Invalidate(__instance);
            if (__instance != null && FixNipplesMethod != null)
            {
                FixNipplesMethod.Invoke(__instance, null);
            }
        }

        [HarmonyPatch("RefreshAppearence")]
        [HarmonyPostfix]
        private static void RefreshAppearence_Postfix(CharacterCustomization __instance)
        {
            ClothingStateCache.Invalidate(__instance);
            if (__instance != null && FixNipplesMethod != null)
            {
                FixNipplesMethod.Invoke(__instance, null);
            }
        }

        [HarmonyPatch("fixNipples")]
        [HarmonyPrefix]
        private static void FixNipples_Prefix(CharacterCustomization __instance)
        {
            if (__instance == null) return;

            EnsureNippleStatsCached(__instance);

            if (ClothingStateCache.IsChestCovered(__instance))
            {
                _savedStats[__instance] = new SavedNippleStats
                {
                    HadCached = NippleStatsCachedRef(__instance),
                    Size = CachedNippleSizeRef(__instance),
                    Height = CachedNippleHeightRef(__instance)
                };

                CachedNippleSizeRef(__instance) = 0f;
                CachedNippleHeightRef(__instance) = 0f;
                NippleStatsCachedRef(__instance) = true;
            }
        }

        [HarmonyPatch("fixNipples")]
        [HarmonyPostfix]
        private static void FixNipples_Postfix(CharacterCustomization __instance)
        {
            if (__instance == null) return;

            if (_savedStats.TryGetValue(__instance, out var saved))
            {
                CachedNippleSizeRef(__instance) = saved.Size;
                CachedNippleHeightRef(__instance) = saved.Height;
                NippleStatsCachedRef(__instance) = saved.HadCached;
                _savedStats.Remove(__instance);
            }
        }
    }
}
