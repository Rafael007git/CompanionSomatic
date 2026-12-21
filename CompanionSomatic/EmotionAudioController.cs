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
        private const float ThresholdSlow = 20f;
        private const float ThresholdMedium = 65f;
        private const float MinSlowVolume = 0.04f;       // Едва слышимый шёпот на пороге 20
        private const float MaxSlowVolume = 0.70f;       // Плавный выход к 70% на границе 65
        private const float MaxMediumVolume = 0.90f;     // Максимальная громкость на высоком Arousal
        private const float MinPitch = 0.90f;            // Глубокое медленное дыхание на старте
        private const float MaxPitch = 1.20f;            // Ускорение на пике (без «бурундучка»)
        private const float VolumeFadeSpeed = 1.2f;
        private const float FastDecayFadeSpeed = 2.8f;   // Быстрое затухание при спаде Arousal
        private const float DecayMuteThreshold = -9.0f;  // Скорость падения Arousal (ед/с), при которой звук уходит в ноль
        private const float PitchLerpSpeed = 2.0f;

        // Общий пул загруженных сэмплов (загружается один раз при старте мода)
        private static readonly List<AudioClip> _slapClips = new List<AudioClip>();
        private static bool _isLoading;

        // Разведка игровых клипов дыхания/стонов из ресурсов SWPT
        private static readonly List<AudioClip> _slowMoanClips = new List<AudioClip>();
        private static readonly List<AudioClip> _mediumMoanClips = new List<AudioClip>();
        private static bool _moanClipsScanned;
        private static float _nextMoanScanTime;
        private static readonly float[] _outputSamples = new float[256];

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
                    $"[EmotionAudio] Cached built-in breathing clips: Slow={_slowMoanClips.Count}, Medium={_mediumMoanClips.Count}"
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
        private float _prevArousal;
        private bool _hasPrevArousal;

        public bool IsInitialized => _audioSource != null;
        public bool IsMoaning => _moanSource != null && _moanSource.isPlaying && _moanSource.volume > 0.03f;

        /// <summary>
        /// Возвращает фактическую текущую амплитуду звука дыхания/стонов (0..1) для синхронизации челюсти.
        /// </summary>
        public float GetMoanAmplitude()
        {
            if (_moanSource == null || !_moanSource.isPlaying || _moanSource.volume <= 0.01f)
                return 0f;

            _moanSource.GetOutputData(_outputSamples, 0);

            float sumSq = 0f;
            for (int i = 0; i < _outputSamples.Length; i++)
            {
                float s = _outputSamples[i];
                sumSq += s * s;
            }

            float rms = Mathf.Sqrt(sumSq / _outputSamples.Length);
            return Mathf.Clamp01(rms * 6.5f);
        }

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

            float safeDt = Mathf.Max(dt, 0.0001f);
            float arousalVel = _hasPrevArousal ? (arousal - _prevArousal) / safeDt : 0f;
            _prevArousal = arousal;
            _hasPrevArousal = true;

            bool enabled = SomaticConfig.EnableArousalMoans != null && SomaticConfig.EnableArousalMoans.Value;
            bool isDecaying = arousalVel < DecayMuteThreshold;

            // Выключаем или быстро уводим в ноль при выключенном конфиге, ниже порога 35 или при спаде Arousal
            if (!enabled || arousal < ThresholdSlow || isDecaying)
            {
                if (_moanSource.isPlaying)
                {
                    float fadeSpeed = isDecaying ? FastDecayFadeSpeed : VolumeFadeSpeed;
                    _moanSource.volume = Mathf.MoveTowards(_moanSource.volume, 0f, fadeSpeed * safeDt);
                    if (_moanSource.volume <= 0.003f)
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
                // Квадратичная кривая (t * t) компенсирует логарифмическое восприятие громкости ухом
                float t = Mathf.InverseLerp(ThresholdSlow, ThresholdMedium, arousal);
                targetVolume = Mathf.Lerp(MinSlowVolume, MaxSlowVolume, t * t);
                targetPitch = Mathf.Lerp(MinPitch, 1.00f, t);
            }
            else
            {
                float t = Mathf.InverseLerp(ThresholdMedium, 100f, arousal);
                targetVolume = Mathf.Lerp(MaxSlowVolume, MaxMediumVolume, t);
                targetPitch = Mathf.Lerp(1.00f, MaxPitch, t);
            }

            _moanSource.volume = Mathf.MoveTowards(_moanSource.volume, targetVolume, VolumeFadeSpeed * safeDt);
            _moanSource.pitch = Mathf.Lerp(_moanSource.pitch, targetPitch, 1f - Mathf.Exp(-PitchLerpSpeed * safeDt));
        }

    }
}
