using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace CompanionSomatic
{
    [DefaultExecutionOrder(9500)]
    public class SomaticGesturePlayer : MonoBehaviour
    {
        private static readonly Dictionary<string, CoverPoseData> _poseCache =
            new Dictionary<string, CoverPoseData>(StringComparer.OrdinalIgnoreCase);

        private CoverPoseData _currentPose;
        private Dictionary<string, Transform> _boneMap;
        private float _timer;
        private float _fadeInDuration = 0.35f;
        private float _holdDuration = 2.2f;
        private float _fadeOutDuration = 0.45f;

        private static readonly Dictionary<string, List<string>> _prefixFilesCache = 
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public static void PlayRandomPoseByPrefix(Companion comp, string prefix, float holdDuration = 1.0f, float fadeIn = 0.35f, float fadeOut = 0.45f)
        {
            if (comp == null || string.IsNullOrWhiteSpace(prefix)) return;

            if (!_prefixFilesCache.TryGetValue(prefix, out var matchingNames))
            {
                matchingNames = new List<string>();
                string posesFolder = Path.Combine(Paths.PluginPath, "CompanionSomatic", "poses");
                if (Directory.Exists(posesFolder))
                {
                    string[] allFiles = Directory.GetFiles(posesFolder);
                    for (int i = 0; i < allFiles.Length; i++)
                    {
                        string fileNameNoExt = Path.GetFileNameWithoutExtension(allFiles[i]);
                        if (fileNameNoExt.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                            !matchingNames.Contains(fileNameNoExt))
                        {
                            matchingNames.Add(fileNameNoExt);
                        }
                    }
                }
                _prefixFilesCache[prefix] = matchingNames;
            }

            if (matchingNames == null || matchingNames.Count == 0)
            {
                PluginSomatic.Log?.LogWarning($"[SomaticGesturePlayer] Не найдено ни одной позы с префиксом '{prefix}'.");
                return;
            }

            string chosenName = matchingNames[UnityEngine.Random.Range(0, matchingNames.Count)];
            PlayPose(comp, chosenName, holdDuration, fadeIn, fadeOut);
        }

        public static void PlayPose(Companion comp, string poseBaseName, float holdDuration = 2.2f, float fadeIn = 0.35f, float fadeOut = 0.45f)
        {
            if (comp == null || string.IsNullOrWhiteSpace(poseBaseName)) return;

            CoverPoseData pose = GetOrLoadPose(poseBaseName);
            if (pose == null) return;

            var player = comp.GetComponent<SomaticGesturePlayer>() ?? comp.gameObject.AddComponent<SomaticGesturePlayer>();
            player.StartGesture(pose, holdDuration, fadeIn, fadeOut);
        }

        public static void StopPose(Companion comp)
        {
            if (comp == null) return;
            var player = comp.GetComponent<SomaticGesturePlayer>();
            if (player != null)
            {
                player.CancelGesture();
            }
        }

        private static CoverPoseData GetOrLoadPose(string baseName)
        {
            string cleanName = Path.GetFileNameWithoutExtension(baseName);
            if (_poseCache.TryGetValue(cleanName, out var cached))
                return cached;

            string posesFolder = Path.Combine(Paths.PluginPath, "CompanionSomatic", "poses");
            string[] candidates =
            {
                Path.Combine(posesFolder, cleanName + ".bytes"),
                Path.Combine(posesFolder, baseName),
                Path.Combine(posesFolder, cleanName + ".pose"),
                Path.Combine(posesFolder, cleanName + ".txt")
            };

            string foundPath = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    foundPath = candidates[i];
                    break;
                }
            }

            if (foundPath == null)
            {
                PluginSomatic.Log?.LogWarning($"[SomaticGesturePlayer] Файл позы '{cleanName}' не найден в {posesFolder}");
                _poseCache[cleanName] = null;
                return null;
            }

            var poseData = new CoverPoseData();

            foreach (string bone in PoseLoader.UpperBodyBones)
            {
                string tagPath = foundPath + "?tag=rotation" + bone;
                if (global::ES2.Exists(tagPath))
                    poseData.BoneRotations[bone] = global::ES2.Load<Quaternion>(tagPath);
            }

            foreach (string bone in PoseLoader.LowerBodyBones)
            {
                string tagPath = foundPath + "?tag=rotation" + bone;
                if (global::ES2.Exists(tagPath))
                    poseData.BoneRotations[bone] = global::ES2.Load<Quaternion>(tagPath);
            }

            string hipPosTag = foundPath + "?tag=poship";
            if (global::ES2.Exists(hipPosTag))
            {
                poseData.HipLocalPosition = global::ES2.Load<Vector3>(hipPosTag);
                poseData.HasHipPosition = true;
            }

            if (poseData.BoneRotations.Count == 0)
            {
                PluginSomatic.Log?.LogWarning($"[SomaticGesturePlayer] В файле '{Path.GetFileName(foundPath)}' не найдено костей.");
                _poseCache[cleanName] = null;
                return null;
            }

            PluginSomatic.Log?.LogInfo($"[SomaticGesturePlayer] Загружена поза '{Path.GetFileName(foundPath)}' ({poseData.BoneRotations.Count} костей, HipPos: {poseData.HasHipPosition}).");
            _poseCache[cleanName] = poseData;
            return poseData;
        }

        private void StartGesture(CoverPoseData pose, float hold, float fadeIn, float fadeOut)
        {
            _currentPose = pose;
            _holdDuration = Mathf.Max(0.1f, hold);
            _fadeInDuration = Mathf.Max(0.05f, fadeIn);
            _fadeOutDuration = Mathf.Max(0.05f, fadeOut);
            _timer = 0f;

            if (_boneMap == null || _boneMap.Count == 0)
            {
                _boneMap = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    if (!_boneMap.ContainsKey(t.name))
                        _boneMap.Add(t.name, t);
                }
            }

            enabled = true;
        }

        public void CancelGesture()
        {
            _currentPose = null;
            enabled = false;
        }

        private void LateUpdate()
        {
            if (_currentPose == null || _boneMap == null)
            {
                enabled = false;
                return;
            }

            _timer += Time.deltaTime;
            float totalTime = _fadeInDuration + _holdDuration + _fadeOutDuration;

            if (_timer >= totalTime)
            {
                CancelGesture();
                return;
            }

            // Плавный вход (0 -> 1), удержание (1) и плавный выход (1 -> 0)
            float weight = 1f;
            if (_timer < _fadeInDuration)
            {
                weight = Mathf.SmoothStep(0f, 1f, _timer / _fadeInDuration);
            }
            else if (_timer > _fadeInDuration + _holdDuration)
            {
                float outElapsed = _timer - (_fadeInDuration + _holdDuration);
                weight = Mathf.SmoothStep(1f, 0f, outElapsed / _fadeOutDuration);
            }

            if (weight <= 0.001f) return;

            foreach (var kvp in _currentPose.BoneRotations)
            {
                if (_boneMap.TryGetValue(kvp.Key, out Transform bone) && bone != null)
                {
                    bone.localRotation = Quaternion.Slerp(bone.localRotation, kvp.Value, weight);
                }
            }

            if (_currentPose.HasHipPosition && _boneMap.TryGetValue("hip", out Transform hipBone) && hipBone != null)
            {
                hipBone.localPosition = Vector3.Lerp(hipBone.localPosition, _currentPose.HipLocalPosition, weight);
            }
        }
    }
}
