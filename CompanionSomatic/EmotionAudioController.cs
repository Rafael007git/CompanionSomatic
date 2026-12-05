using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Networking;

namespace CompanionSomatic
{
    public class EmotionAudioController
    {
        // Общий пул загруженных сэмплов (загружается один раз при старте мода)
        private static readonly List<AudioClip> _slapClips = new List<AudioClip>();
        private static bool _isLoading;

        // Персональный источник звука конкретного персонажа
        private AudioSource _audioSource;
        private int _lastClipIndex = -1;

        public bool IsInitialized => _audioSource != null;

        /// <summary>
        /// Однократная загрузка всех .ogg/.wav файлов из BepInEx\plugins\CompanionEmotionsMod\sfx.
        /// Вызывать в Plugin.Awake().
        /// </summary>
        public static void LoadSfxPool(MonoBehaviour coroutineHost)
        {
            if (_isLoading || _slapClips.Count > 0 || coroutineHost == null)
                return;

            string sfxDir = Path.Combine(Paths.PluginPath, "CompanionEmotionsMod", "sfx");
            if (!Directory.Exists(sfxDir))
            {
                PluginSomatic.Log?.LogWarning($"[EmotionAudio] SFX folder not found: {sfxDir}");
                return;
            }

            coroutineHost.StartCoroutine(LoadClipsCoroutine(sfxDir));
        }

        private static IEnumerator LoadClipsCoroutine(string sfxDir)
        {
            _isLoading = true;

            string[] files = Directory.GetFiles(sfxDir);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string filePath in files)
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                AudioType audioType;
                if (ext == ".ogg") audioType = AudioType.OGGVORBIS;
                else if (ext == ".wav") audioType = AudioType.WAV;
                else continue;

                string uri = new Uri(filePath).AbsoluteUri;
                using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
                {
                    yield return req.SendWebRequest();

                    if (req.isNetworkError || req.isHttpError)
                    {
                        PluginSomatic.Log?.LogWarning($"[EmotionAudio] Failed to load {Path.GetFileName(filePath)}: {req.error}");
                        continue;
                    }

                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip != null)
                    {
                        clip.name = Path.GetFileNameWithoutExtension(filePath);
                        _slapClips.Add(clip);
                    }
                }
            }

            _isLoading = false;
            PluginSomatic.Log?.LogInfo($"[EmotionAudio] Loaded {_slapClips.Count} slap SFX clips from {sfxDir}");
        }

        /// <summary>
        /// Инициализирует персональный AudioSource на кости персонажа (по аналогии с EmotionVfxController.Initialize).
        /// </summary>
        public void Initialize(MonoBehaviour coroutineHost, Transform attachBone)
        {
            if (IsInitialized || attachBone == null)
                return;

            // Автоматически запускаем загрузку .ogg файлов при появлении первого персонажа (как LoadAssetBundle в VFX)
            if (!_isLoading && _slapClips.Count == 0 && coroutineHost != null)
            {
                LoadSfxPool(coroutineHost);
            }

            var audioGo = new GameObject("CompanionEmotionAudio");
            audioGo.transform.SetParent(attachBone, false);
            audioGo.transform.localPosition = Vector3.zero;

            _audioSource = audioGo.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.loop = false;
            _audioSource.spatialBlend = 0.25f;
            _audioSource.minDistance = 1.0f;
            _audioSource.maxDistance = 70.0f;
            _audioSource.rolloffMode = AudioRolloffMode.Linear;
        }

        /// <summary>
        /// Проигрывает случайный звук шлепка (без повтора подряд) с громкостью и питчем от intensity (0..1).
        /// </summary>
        public void PlaySlap(float intensity)
        {
            if (!IsInitialized || _slapClips.Count == 0)
                return;

            float t = Mathf.Clamp01(intensity);

            int idx = 0;
            if (_slapClips.Count > 1)
            {
                idx = UnityEngine.Random.Range(0, _slapClips.Count);
                if (idx == _lastClipIndex)
                    idx = (idx + 1) % _slapClips.Count;
            }
            _lastClipIndex = idx;

            _audioSource.pitch = Mathf.Lerp(0.92f, 1.12f, t);
            float volume = Mathf.Lerp(0.30f, 1.00f, t);
            _audioSource.PlayOneShot(_slapClips[idx], volume);
        }
    }
}
