using CompanionSomatic;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CompanionEmotionsMod
{
    public static class BarkLocalization
    {
        private static readonly Dictionary<string, List<string>> _lines = new Dictionary<string, List<string>>();
        private static bool _initialized;

        public static void Initialize(string pluginFolder)
        {
            if (_initialized) return;
            _initialized = true;

            _lines.Clear();

            try
            {
                string filePath = Path.Combine(pluginFolder, "CompanionSomatic", "Dialogue", "barks_en.json");
                if (!File.Exists(filePath))
                {
                    PluginSomatic.Log?.LogWarning($"[BarkLocalization] Файл реплик не найден: {filePath}. Всплывающие реплики отключены.");
                    return;
                }

                LoadFromJson(filePath);
                PluginSomatic.Log?.LogInfo($"[BarkLocalization] Загружено категорий реплик: {_lines.Count} из {filePath}");
            }
            catch (Exception ex)
            {
                PluginSomatic.Log?.LogError($"[BarkLocalization] Ошибка чтения JSON реплик: {ex.Message}");
            }
        }

        public static string GetRandom(string key, CharacterCustomization targetComp = null)
        {
            if (!_initialized || string.IsNullOrEmpty(key))
                return string.Empty;

            if (!_lines.TryGetValue(key, out var list) || list == null || list.Count == 0)
                return string.Empty;

            string raw = list[UnityEngine.Random.Range(0, list.Count)];
            return FormatLine(raw, targetComp);
        }

        public static string FormatLine(string template, CharacterCustomization targetComp)
        {
            if (string.IsNullOrEmpty(template)) return string.Empty;

            string compName = GetCompanionName(targetComp);
            string title = GetEtiquetteTitle(targetComp);

            return template
                .Replace("{name}", compName)
                .Replace("{title}", title);
        }

        public static string GetCompanionName(CharacterCustomization cc)
        {
            if (cc == null) return "Companion";

            if (!string.IsNullOrWhiteSpace(cc.characterName))
                return cc.characterName.Trim();

            string rawName = cc.name.Replace("(Clone)", "").Trim();
            return string.IsNullOrWhiteSpace(rawName) ? "Companion" : rawName;
        }

        // Задел под будущую систему этикета и характеров (My Liege / Your Highness / etc.)
        public static string GetEtiquetteTitle(CharacterCustomization cc)
        {
            return "My Liege";
        }

        private static void LoadFromJson(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            int pos = 0;
            while (pos < json.Length)
            {
                int keyStart = json.IndexOf('"', pos);
                if (keyStart < 0) break;
                int keyEnd = json.IndexOf('"', keyStart + 1);
                if (keyEnd < 0) break;

                string key = UnescapeJson(json.Substring(keyStart + 1, keyEnd - keyStart - 1));

                int arrStart = json.IndexOf('[', keyEnd);
                if (arrStart < 0) break;
                int arrEnd = json.IndexOf(']', arrStart);
                if (arrEnd < 0) break;

                string arrBody = json.Substring(arrStart + 1, arrEnd - arrStart - 1);
                List<string> items = new List<string>();
                int itemPos = 0;
                while (itemPos < arrBody.Length)
                {
                    int s = arrBody.IndexOf('"', itemPos);
                    if (s < 0) break;
                    int e = s + 1;
                    while (e < arrBody.Length)
                    {
                        if (arrBody[e] == '"' && arrBody[e - 1] != '\\') break;
                        e++;
                    }
                    if (e >= arrBody.Length) break;

                    string val = UnescapeJson(arrBody.Substring(s + 1, e - s - 1));
                    if (!string.IsNullOrWhiteSpace(val))
                        items.Add(val);

                    itemPos = e + 1;
                }

                if (items.Count > 0)
                {
                    _lines[key] = items;
                }

                pos = arrEnd + 1;
            }
        }

        private static string UnescapeJson(string s)
        {
            return s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n");
        }
    }
}
