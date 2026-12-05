using UnityEngine;

namespace CompanionSomatic
{
    public class EmotionVfxController : MonoBehaviour
    {
        private GameObject _heartsInstance;
        private ParticleSystem _heartsPs;
        private Vector3 _baseLocalScale = Vector3.one;

        private float _prevArousal;
        private float _smoothedVelocity;
        private float _surgeCooldown;
        private float _surgeDisplayHold;
        private bool _isDecaying;
        private bool _wasInPeak;

        // Множители цвета поверх штатного Color over Lifetime префаба:
        // Color.white оставляет родной цвет префаба без изменений
        private static readonly Color AmbientTint = Color.white;
        private static readonly Color SurgeTint = new Color(1.00f, 0.72f, 0.78f, 1.00f); // Чуть более насыщенный тёплый оттенок
        private static readonly Color PeakTint = new Color(0.85f, 0.15f, 0.25f, 1.00f); // Глубокий пунцовый множитель поверх префаба

        public bool IsInitialized => _heartsPs != null;

        private string _lastLoggedState = "";
        private bool _initFailed;

        public void Initialize(Transform headBone)
        {
            if (IsInitialized || _initFailed) return;
            if (EmotionVfxAssets.HeartsPrefab == null || headBone == null)
            {
                if (EmotionVfxAssets.HeartsPrefab == null) _initFailed = true;
                PluginSomatic.Log?.LogWarning($"[EmotionVfx] Initialize skipped: prefab={EmotionVfxAssets.HeartsPrefab != null}, headBone={headBone != null}");
                return;
            }

            _heartsInstance = Instantiate(EmotionVfxAssets.HeartsPrefab, headBone);
            _heartsInstance.name = "CompanionEmotionHearts_VFX";
            _heartsInstance.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            _heartsInstance.transform.localRotation = Quaternion.identity;
            _baseLocalScale = _heartsInstance.transform.localScale;

            SetLayerRecursively(_heartsInstance, 0);

            _heartsPs = _heartsInstance.GetComponentInChildren<ParticleSystem>(true);
            if (_heartsPs != null)
            {
                var main = _heartsPs.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.playOnAwake = false;

                var emission = _heartsPs.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.burstCount = 0; // Отключаем штатные Bursts префаба из Unity

                _heartsPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                PluginSomatic.Log?.LogInfo($"[EmotionVfx] Initialized on {headBone.root.name} (bone: {headBone.name})");
            }
            else
            {
                _initFailed = true;
                PluginSomatic.Log?.LogError("[EmotionVfx] ParticleSystem not found in HeartsPrefab!");
            }
        }

        public void UpdateVfx(float currentArousal, float impulseDelta, bool allowDisplay)
        {
            if (!IsInitialized) return;

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float instantVel = (currentArousal - _prevArousal) / dt;
            _prevArousal = currentArousal;

            // Экспоненциальное сглаживание скорости роста/падения (окно ~0.6 сек)
            _smoothedVelocity = Mathf.Lerp(_smoothedVelocity, instantVel, 1f - Mathf.Exp(-dt * 2.0f));

            if (_surgeCooldown > 0f) _surgeCooldown -= dt;
            if (_surgeDisplayHold > 0f) _surgeDisplayHold -= dt;

            if (!allowDisplay)
            {
                LogStateTransition("Blocked", currentArousal, _smoothedVelocity, impulseDelta);
                StopEmittingSafely();
                _heartsInstance.transform.localScale = _baseLocalScale;
                return;
            }

            float ambientMin = SomaticConfig.HeartVfxMinArousal != null ? SomaticConfig.HeartVfxMinArousal.Value : 25f;
            float peakThreshold = SomaticConfig.HeartVfxPeakArousal != null ? SomaticConfig.HeartVfxPeakArousal.Value : 92f;
            float ambientMinRate = SomaticConfig.HeartVfxAmbientMinRate != null ? SomaticConfig.HeartVfxAmbientMinRate.Value : 0.25f;
            float ambientMaxRate = SomaticConfig.HeartVfxAmbientMaxRate != null ? SomaticConfig.HeartVfxAmbientMaxRate.Value : 1.8f;
            float peakRate = SomaticConfig.HeartVfxPeakRate != null ? SomaticConfig.HeartVfxPeakRate.Value : 9.5f;
            float decayVelThresh = SomaticConfig.HeartVfxDecayVelocityThreshold != null ? SomaticConfig.HeartVfxDecayVelocityThreshold.Value : 1.2f;
            float surgeVelThresh = SomaticConfig.HeartVfxSurgeVelocityThreshold != null ? SomaticConfig.HeartVfxSurgeVelocityThreshold.Value : 2.2f;

            Color surgeTint = SomaticConfig.HeartVfxSurgeTint != null ? SomaticConfig.HeartVfxSurgeTint.Value : SurgeTint;
            Color peakTint = SomaticConfig.HeartVfxPeakTint != null ? SomaticConfig.HeartVfxPeakTint.Value : PeakTint;

            var main = _heartsPs.main;
            var emission = _heartsPs.emission;

            // 1. ПРИОРИТЕТ 1: Разрядка / Пик (Peak)
            if (currentArousal >= peakThreshold)
            {
                LogStateTransition("Peak", currentArousal, _smoothedVelocity, impulseDelta);
                _isDecaying = false;
                if (!_heartsPs.isPlaying) _heartsPs.Play();

                main.startColor = peakTint;
                emission.rateOverTime = peakRate;

                float pulse = 1f + 0.22f * Mathf.Sin(Time.time * 14f);
                _heartsInstance.transform.localScale = _baseLocalScale * pulse;

                if (!_wasInPeak)
                {
                    EmitCustom(5, peakTint, 0.062f);
                    _wasInPeak = true;
                }
                return;
            }

            _wasInPeak = false;
            _heartsInstance.transform.localScale = _baseLocalScale;

            // 2. ПРИОРИТЕТ 2: Быстрый спад (Decay) — полная блокировка даже фоновых сердечек
            if (_isDecaying)
            {
                if (_smoothedVelocity > -decayVelThresh * 0.25f)
                    _isDecaying = false;
            }
            else if (_smoothedVelocity < -decayVelThresh)
            {
                _isDecaying = true;
            }

            if (_isDecaying)
            {
                LogStateTransition("Decay", currentArousal, _smoothedVelocity, impulseDelta);
                StopEmittingSafely();
                return;
            }

            // 3. ПРИОРИТЕТ 3: Всплеск (Surge) — только при реальном скачке скорости роста
            bool triggerSurge = currentArousal >= 10f
                                && _surgeCooldown <= 0f
                                && _smoothedVelocity >= surgeVelThresh;

            if (triggerSurge)
            {
                if (!_heartsPs.isPlaying) _heartsPs.Play();

                int surgeCount = Mathf.Clamp(Mathf.RoundToInt(_smoothedVelocity / 1.5f), 2, 4);
                EmitCustom(surgeCount, surgeTint, 0.055f);

                _surgeCooldown = 1.5f;
                _surgeDisplayHold = 0.8f;
                LogStateTransition("Surge", currentArousal, _smoothedVelocity, impulseDelta);
            }

            // 4. ПРИОРИТЕТ 4: Фоновый повышенный Arousal (Ambient) — скупые 1–2 сердечка
            if (currentArousal >= ambientMin)
            {
                if (_surgeDisplayHold <= 0f)
                    LogStateTransition("Ambient", currentArousal, _smoothedVelocity, impulseDelta);

                if (!_heartsPs.isPlaying) _heartsPs.Play();
                main.startColor = AmbientTint;

                float t = Mathf.InverseLerp(ambientMin, peakThreshold, currentArousal);
                emission.rateOverTime = Mathf.Lerp(ambientMinRate, ambientMaxRate, t * t);
            }
            else
            {
                if (_surgeDisplayHold <= 0f)
                {
                    LogStateTransition("Idle", currentArousal, _smoothedVelocity, impulseDelta);
                    StopEmittingSafely();
                }
                else
                {
                    emission.rateOverTime = 0f;
                }
            }
        }

        private void StopEmittingSafely()
        {
            if (_heartsPs == null) return;
            var emission = _heartsPs.emission;
            emission.rateOverTime = 0f;
            if (_heartsPs.isPlaying)
                _heartsPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var parsed))
                return parsed;
            return fallback;
        }

        private void LogStateTransition(string newState, float arousal, float velocity, float impulse)
        {
            if (_lastLoggedState == newState) return;
            _lastLoggedState = newState;
            string ownerName = _heartsInstance != null ? _heartsInstance.transform.root.name : "Unknown";
            PluginSomatic.Log?.LogInfo($"[EmotionVfx] [{ownerName}] State -> {newState} (Arousal={arousal:F1}, Vel={velocity:F2}/s, Impulse={impulse:F2})");
        }

        private void EmitCustom(int count, Color color, float size)
        {
            if (_heartsPs == null || _heartsInstance == null) return;

            var emitParams = new ParticleSystem.EmitParams
            {
                startColor = color,
                startSize = size,
                applyShapeToPosition = true
            };

            _heartsPs.Emit(emitParams, count);

            PluginSomatic.Log?.LogInfo($"[EmotionDebug] EmitCustom: count={count} | instPos={_heartsInstance.transform.position} | parent={_heartsInstance.transform.parent?.name} | parentPos={_heartsInstance.transform.parent?.position} | active={_heartsInstance.activeInHierarchy} | aliveParticles={_heartsPs.particleCount}");
        }

        private static void SetLayerRecursively(GameObject obj, int newLayer)
        {
            if (obj == null) return;
            obj.layer = newLayer;
            foreach (Transform child in obj.transform)
            {
                if (child != null)
                    SetLayerRecursively(child.gameObject, newLayer);
            }
        }
    }

    public static class EmotionVfxAssets
    {
        public static GameObject HeartsPrefab { get; private set; }
        private static bool _loadAttempted;

        public static void LoadAll(string pluginFolder)
        {
            if (_loadAttempted) return;
            _loadAttempted = true;

            try
            {
                string vfxDir = System.IO.Path.Combine(pluginFolder, "vfx");
                if (!System.IO.Directory.Exists(vfxDir))
                {
                    PluginSomatic.Log?.LogWarning($"[EmotionVfxAssets] VFX directory not found at: {vfxDir}");
                    return;
                }

                string bundlePath = null;
                foreach (var file in System.IO.Directory.GetFiles(vfxDir))
                {
                    if (!file.EndsWith(".manifest", System.StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".meta", System.StringComparison.OrdinalIgnoreCase))
                    {
                        bundlePath = file;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(bundlePath))
                {
                    PluginSomatic.Log?.LogWarning($"[EmotionVfxAssets] No AssetBundle file found in: {vfxDir}");
                    return;
                }

                var bundle = AssetBundle.LoadFromFile(bundlePath);
                if (bundle != null)
                {
                    HeartsPrefab = bundle.LoadAsset<GameObject>("HeartsPart");
                    if (HeartsPrefab == null)
                    {
                        var allPrefabs = bundle.LoadAllAssets<GameObject>();
                        if (allPrefabs != null && allPrefabs.Length > 0)
                        {
                            HeartsPrefab = allPrefabs[0];
                        }
                    }

                    if (HeartsPrefab != null)
                        PluginSomatic.Log?.LogInfo($"[EmotionVfxAssets] Successfully loaded prefab '{HeartsPrefab.name}' from: {bundlePath}");
                    else
                        PluginSomatic.Log?.LogError($"[EmotionVfxAssets] Bundle loaded, but no GameObject found inside: {string.Join(", ", bundle.GetAllAssetNames())}");

                    bundle.Unload(false);
                }
            }
            catch (System.Exception ex)
            {
                PluginSomatic.Log?.LogError($"[EmotionVfxAssets] Failed to load bundle: {ex.Message}");
            }
        }
    }


}