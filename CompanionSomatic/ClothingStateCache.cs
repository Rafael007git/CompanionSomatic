using System;
using System.Collections.Generic;
using UnityEngine;

namespace CompanionSomatic
{
    public struct ClothingState
    {
        public bool IsChestCovered;
        public bool IsBottomCovered;
        public bool AreButtocksExposed;
    }

    public static class ClothingStateCache
    {
        private struct CacheEntry
        {
            public ClothingState State;
            public float NextCheckTime;
        }

        private static readonly Dictionary<CharacterCustomization, CacheEntry> _cache =
            new Dictionary<CharacterCustomization, CacheEntry>();

        private static string _lastOpenChestRaw;
        private static readonly List<string> _openChestKeywords = new List<string>();

        private static string _lastButtocksCoverRaw;
        private static readonly List<string> _buttocksCoverKeywords = new List<string>();

        private const float RefreshInterval = 0.25f;

        public static ClothingState GetState(CharacterCustomization cc)
        {
            if (cc == null) return default;

            SyncConfigLists();

            float now = Time.unscaledTime;
            if (_cache.TryGetValue(cc, out var entry) && now < entry.NextCheckTime)
            {
                return entry.State;
            }

            ClothingState fresh = EvaluateNow(cc);
            _cache[cc] = new CacheEntry
            {
                State = fresh,
                NextCheckTime = now + RefreshInterval
            };
            return fresh;
        }

        public static void Invalidate(CharacterCustomization cc)
        {
            if (cc != null) _cache.Remove(cc);
        }

        public static void ClearAll()
        {
            _cache.Clear();
        }

        public static bool IsChestCovered(CharacterCustomization cc) => GetState(cc).IsChestCovered;
        public static bool IsBottomCovered(CharacterCustomization cc) => GetState(cc).IsBottomCovered;
        public static bool AreButtocksExposed(CharacterCustomization cc) => GetState(cc).AreButtocksExposed;

        private static void SyncConfigLists()
        {
            string chestRaw = SomaticConfig.OpenChestOutfitsList != null ? SomaticConfig.OpenChestOutfitsList.Value : string.Empty;
            if (!string.Equals(_lastOpenChestRaw, chestRaw, StringComparison.Ordinal))
            {
                _lastOpenChestRaw = chestRaw;
                ParseKeywords(chestRaw, _openChestKeywords);
                _cache.Clear();
            }

            string coverRaw = SomaticConfig.ButtocksCoveringOutfitsList != null ? SomaticConfig.ButtocksCoveringOutfitsList.Value : string.Empty;
            if (!string.Equals(_lastButtocksCoverRaw, coverRaw, StringComparison.Ordinal))
            {
                _lastButtocksCoverRaw = coverRaw;
                ParseKeywords(coverRaw, _buttocksCoverKeywords);
                _cache.Clear();
            }
        }

        private static void ParseKeywords(string raw, List<string> target)
        {
            target.Clear();
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (!string.IsNullOrEmpty(trimmed))
                    target.Add(trimmed);
            }
        }

        private static ClothingState EvaluateNow(CharacterCustomization cc)
        {
            // 1. Верх (грудь): стандартная логика + исключения из OpenChestOutfitsList
            bool hasArmorChest = IsTransformVisiblyActive(cc.armor) && !MatchesAnyKeyword(cc.armor.name, _openChestKeywords);
            bool hasBraChest = IsTransformVisiblyActive(cc.bra) && !MatchesAnyKeyword(cc.bra.name, _openChestKeywords);
            bool chestCovered = hasArmorChest || hasBraChest;

            // 2. Низ (интимная зона для смущения): наша старая логика без изменений
            bool braHidesPanties = false;
            if (IsTransformVisiblyActive(cc.bra))
            {
                var braItem = cc.bra.GetComponent<Item>();
                var braAppeal = braItem != null ? braItem.GetAppeal() : null;
                if (braAppeal != null && braAppeal.hidePanties)
                {
                    braHidesPanties = true;
                }
            }

            bool bottomCovered =
                IsTransformVisiblyActive(cc.armor) ||
                IsTransformVisiblyActive(cc.leggings) ||
                IsTransformVisiblyActive(cc.panties) ||
                braHidesPanties;

            // 3. Ягодицы (для джиггла при шлепках): по умолчанию открыты, закрываются только предметами из ButtocksCoveringOutfitsList
            bool buttocksCovered =
                IsSlotInBlockList(cc.armor, _buttocksCoverKeywords) ||
                IsSlotInBlockList(cc.leggings, _buttocksCoverKeywords) ||
                IsSlotInBlockList(cc.bra, _buttocksCoverKeywords) ||
                IsSlotInBlockList(cc.panties, _buttocksCoverKeywords) ||
                IsSlotInBlockList(cc.stockings, _buttocksCoverKeywords) ||
                IsSlotInBlockList(cc.suspenders, _buttocksCoverKeywords);

            return new ClothingState
            {
                IsChestCovered = chestCovered,
                IsBottomCovered = bottomCovered,
                AreButtocksExposed = !buttocksCovered
            };
        }

        private static bool IsSlotInBlockList(Transform slot, List<string> blockKeywords)
        {
            if (blockKeywords == null || blockKeywords.Count == 0) return false;
            if (!IsTransformVisiblyActive(slot)) return false;
            return MatchesAnyKeyword(slot.name, blockKeywords);
        }

        private static bool IsTransformVisiblyActive(Transform tf)
        {
            if (tf == null || !tf.gameObject.activeInHierarchy) return false;
            var renderers = tf.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0) return true;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].enabled)
                    return true;
            }
            return false;
        }

        private static bool MatchesAnyKeyword(string rawName, List<string> keywords)
        {
            if (string.IsNullOrEmpty(rawName) || keywords == null || keywords.Count == 0) return false;
            string clean = rawName.Replace("(Clone)", "").Trim();
            for (int i = 0; i < keywords.Count; i++)
            {
                if (clean.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
