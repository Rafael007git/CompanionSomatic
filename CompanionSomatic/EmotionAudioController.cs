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
        // === Константы калибровки дыхания и стонов ===
        private const float ThresholdSlow = 35f;
        private const float ThresholdMedium = 65f;
        private const float MinSlowVolume = 0.10f;
        private const float MaxVolume = 1.00f;
        private const float MinPitch = 1.00f;
        private const float MaxPitch = 1.35f;
        private const float VolumeFadeSpeed = 1.5f;
        private const float PitchLerpSpeed = 2.0f;

        // Общий пул загруженных сэмплов (загружается один раз при старте мода)
        private static readonly List<AudioClip> _slapClips = new List<AudioClip>();
        private static bool _isLoading;

        // Разведка игровых клипов дыхания/стонов из ресурсов SWPT
        private static readonly List<AudioClip> _slowMoanClips = new List<AudioClip>();
        private static readonly List<AudioClip> _mediumMoanClips = new List<AudioClip>();
        private static bool _moanClipsScanned;
        private static float _nextMoanScanTime;

        public static void ScanGameMoanClips()
        {
            if (_moanClipsScanned || Time.unscaledTime < _nextMoanScanTime)
                return;

            _nextMoanScanTime = Time.unscaledTime + 5.0f;

            AudioClip[] allClips = Resources.FindObjectsOfTypeAll<AudioClip>();
            if (allClips == null || allClips.Length == 0)
                return;

            int prevSlow = _slowMoanClips.Count;
            int prevMed = _mediumMoanClips.Count;

            for (int i = 0; i < allClips.Length; i++)
            {
                AudioClip clip = allClips[i];
                if (clip == null || string.IsNullOrEmpty(clip.name))
                    continue;

                if (clip.name.StartsWith("Slow Moan", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_slowMoanClips.Contains(clip))
                        _slowMoanClips.Add(clip);
                }
                else if (clip.name.StartsWith("Medium Moan", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_mediumMoanClips.Contains(clip))
                        _mediumMoanClips.Add(clip);
                }
            }

            if (_slowMoanClips.Count != prevSlow || _mediumMoanClips.Count != prevMed)
            {
                _slowMoanClips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                _mediumMoanClips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));

                PluginSomatic.Log?.LogInfo(
                    $"[EmotionAudio] Scan result -> Slow ({_slowMoanClips.Count}): [{string.Join(", ", _slowMoanClips.ConvertAll(c => $"{c.name} ({c.length:F1}s)"))}] | " +
                    $"Medium ({_mediumMoanClips.Count}): [{string.Join(", ", _mediumMoanClips.ConvertAll(c => $"{c.name} ({c.length:F1}s)"))}]"
                );
            }

            if (_slowMoanClips.Count >= 4 && _mediumMoanClips.Count >= 3)
                _moanClipsScanned = true;
        }

        // Персональный источник звука конкретного персонажа
        private AudioSource _audioSource;
        private int _lastClipIndex = -1;
        private AudioSource _moanSource;
        private int _lastMoanClipIndex = -1;
        private bool _lastMoanWasMedium;

        public bool IsInitialized => _audioSource != null;

        /// <summary>
        /// Однократная загрузка всех .ogg/.wav файлов из BepInEx\plugins\CompanionSomatic\sfx.
        /// Вызывать в Plugin.Awake().
        /// </summary>
        public static void LoadSfxPool(MonoBehaviour coroutineHost)
        {
            if (_isLoading || _slapClips.Count > 0 || coroutineHost == null)
                return;

            string sfxDir = Path.Combine(Paths.PluginPath, "CompanionSomatic", "sfx");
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

            ScanGameMoanClips();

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

            _moanSource = audioGo.AddComponent<AudioSource>();
            _moanSource.playOnAwake = false;
            _moanSource.loop = false;
            _moanSource.spatialBlend = 0.65f;
            _moanSource.minDistance = 1.0f;
            _moanSource.maxDistance = 18.0f;
            _moanSource.rolloffMode = AudioRolloffMode.Logarithmic;
            _moanSource.volume = 0f;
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

        public void UpdateArousalAudio(float arousal, float dt)
        {
            if (_moanSource == null)
                return;

            bool enabled = SomaticConfig.EnableArousalMoans != null && SomaticConfig.EnableArousalMoans.Value;
            if (!enabled || arousal < ThresholdSlow)
            {
                if (_moanSource.isPlaying)
                {
                    _moanSource.volume = Mathf.MoveTowards(_moanSource.volume, 0f, VolumeFadeSpeed * dt);
                    if (_moanSource.volume <= 0.005f)
                    {
                        _moanSource.Stop();
                        _moanSource.clip = null;
                    }
                }
                return;
            }

            ScanGameMoanClips();

            bool useMedium = arousal >= ThresholdMedium && _mediumMoanClips.Count > 0;
            List<AudioClip> pool = useMedium ? _mediumMoanClips : _slowMoanClips;
            if (pool.Count == 0)
                return;

            // Запускаем новый 20-секундный трек только по завершении текущего, чтобы не рвать ритм дыхания
            if (!_moanSource.isPlaying)
            {
                if (_lastMoanWasMedium != useMedium)
                {
                    _lastMoanClipIndex = -1;
                    _lastMoanWasMedium = useMedium;
                }

                int idx = 0;
                if (pool.Count > 1)
                {
                    idx = UnityEngine.Random.Range(0, pool.Count);
                    if (idx == _lastMoanClipIndex)
                        idx = (idx + 1) % pool.Count;
                }
                _lastMoanClipIndex = idx;

                _moanSource.clip = pool[idx];
                _moanSource.Play();
            }

            float targetVolume;
            float targetPitch;

            if (arousal < ThresholdMedium)
            {
                float t = Mathf.InverseLerp(ThresholdSlow, ThresholdMedium, arousal);
                targetVolume = Mathf.Lerp(MinSlowVolume, MaxVolume, t);
                targetPitch = MinPitch;
            }
            else
            {
                float t = Mathf.InverseLerp(ThresholdMedium, 100f, arousal);
                targetVolume = MaxVolume;
                targetPitch = Mathf.Lerp(MinPitch, MaxPitch, t);
            }

            _moanSource.volume = Mathf.MoveTowards(_moanSource.volume, targetVolume, VolumeFadeSpeed * dt);
            _moanSource.pitch = Mathf.Lerp(_moanSource.pitch, targetPitch, 1f - Mathf.Exp(-PitchLerpSpeed * dt));
        }

    }
}
