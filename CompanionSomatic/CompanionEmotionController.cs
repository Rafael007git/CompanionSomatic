using System;
using System.Collections.Generic;
using UnityEngine;

namespace CompanionSomatic
{
    [DefaultExecutionOrder(10000)]
    public class CompanionEmotionController : MonoBehaviour
    {
        // Main emotion scales (0..100)
        public float Embarrassment { get; private set; }
        public float TargetEmbarrassment { get; private set; }
        public float Arousal { get; private set; }
        public float Pain { get; private set; }
        private float _painDecayDelay;

        // Threshold for the hands-covering idle pose
        public float CoverThreshold => 55f;

        // References to vanilla game components
        private CharacterCustomization _customization;
        private AudioSource _audioSource;
        private Animator _animator;

        // Key skeletal bones for look calculation
        private Transform _centerTargetBone; // chestLower or hip
        private Transform _headBone;
        private Transform _lowerJawBone;
        private Quaternion _lowerJawBaseRot;
        private float _jawOpenWeight;
        private EmotionVfxController _vfxController;
        private EmotionAudioController _audioController;

        private float _pendingArousalBurst;

        // Facemorph blendshape index
        private float _sensorTimer;

        // Nipples size change
        private int _idxNipplesLarge = -2; // -2 = ещё не искали, -1 = не найден
        private int _idxNipplesDepth = -2;
        private Mesh _cachedBodyMesh;

        private float _appliedNipplesLargeDelta;
        private float _appliedNipplesDepthDelta;

        // Diagnostic states
        private bool _isTopNaked;
        private bool _isBottomNaked;
        private bool _isLookedAtByCamera;
        private bool _canSeeCamera;
        private bool _isCoveringSelf;

        private static readonly HashSet<string> CoreBoneNames = new HashSet<string>
        {
            "hip", "pelvis", "abdomenLower", "abdomenUpper", "chestLower", "chestUpper",
            "neckLower", "neckUpper", "head"
        };

        // Индексы всех материалов кожи из CharacterCustomization.RefreshAppearence()
        private static readonly int[] SkinMaterialIndices = { 0, 1, 2, 4, 5, 8, 16, 17, 18, 19, 20 };

        // Параметры процедурного дыхания через блендшейпы
        private float _breathPhase;
        private float _baseStomachWeight;
        private float _baseChestWeight;
        private bool _breathBaseCaptured;

        // Body blush
        private float _topFlushPending;
        private float _topFlushCurrent;
        private float _bottomFlushPending;
        private float _bottomFlushCurrent;
        private Texture2D _activeBodyBlushTex;

        // Сохранение татуировок
        private bool _hasSavedFaceTattoo;
        private Texture _savedFaceTattooTex;
        private Color _savedFaceTattooColor;
        private bool _hasSavedTorsoTattoo;
        private Texture _savedTorsoTattooTex;
        private Color _savedTorsoTattooColor;

        // Вспомогательное свойство внутри CompanionEmotionController:
        private bool IsDisabledForPlayer => _customization != null && _customization._Player != null && (SomaticConfig.IncludePlayerCharacter == null || !SomaticConfig.IncludePlayerCharacter.Value);

        // Advanced lingerie state caching
        private bool _braHidesPanties;

        // Кэш трансформов костей скелета и выбранный вариант позы ENF
        private readonly Dictionary<string, Transform> _boneTransforms = new Dictionary<string, Transform>();
        private readonly FaceExpressions _faceExpressions = new FaceExpressions();
        private CoverPoseData _assignedCoverPose;
        private float _coverBlendWeight;
        private float _standingPoseWeight;
        private float _stopDelayTimer;
        private UnityEngine.AI.NavMeshAgent _navAgent;
        private Rigidbody _rigidbody;
        private Vector3 _lastPosition;
        private Patches.CastleWanderTracker _wanderTracker;

        private void Awake()
        {
            _customization = GetComponent<CharacterCustomization>();
        }

        private void Start()
        {
            if (_customization == null)
            {
                _customization = GetComponent<CharacterCustomization>();
            }
            if (_customization == null)
            {
                Destroy(this);
                return;
            }

            _audioSource = _customization.aud;
            _animator = _customization.anim;
            _rigidbody = GetComponent<Rigidbody>();
            _lastPosition = transform.position;

            _faceExpressions.Initialize(_customization);

            _navAgent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            CacheAllPoseBones();
            AssignCoverPoseVariant();

            _vfxController = gameObject.AddComponent<EmotionVfxController>();
            _vfxController.Initialize(_headBone);

            _audioController = new EmotionAudioController();

            string charKey = GetCharacterKey();
            if (!string.IsNullOrEmpty(charKey) && PluginSomatic.EmotionMemory.TryGetValue(charKey, out var saved))
            {
                Embarrassment = saved.Embarrassment;
                Arousal = saved.Arousal;
            }

            bool isMainPlayer = _customization != null && _customization._Player != null;
            if (!isMainPlayer)
            {
                _wanderTracker = GetComponent<Patches.CastleWanderTracker>();
                if (_wanderTracker == null)
                {
                    _wanderTracker = gameObject.AddComponent<Patches.CastleWanderTracker>();
                }
            }

            if (_animator != null)
            {
                for (int i = 0; i < _animator.layerCount; i++)
                {
                    PluginSomatic.Log.LogInfo($"[CompanionEmotions] {gameObject.name} Animator Layer {i}: {_animator.GetLayerName(i)} (Weight: {_animator.GetLayerWeight(i)})");
                }
            }
        }

        private void CacheAllPoseBones()
        {
            _boneTransforms.Clear();
            _headBone = null;
            _centerTargetBone = null;

            // 1. Самый точный источник в SWPT: список bonesNeedSave прямо на CharacterCustomization
            if (_customization != null && _customization.bonesNeedSave != null)
            {
                foreach (Transform t in _customization.bonesNeedSave)
                {
                    if (t == null) continue;
                    string boneName = t.name;

                    if (PoseLoader.UpperBodyBones.Contains(boneName) || PoseLoader.LowerBodyBones.Contains(boneName))
                    {
                        if (!_boneTransforms.ContainsKey(boneName))
                            _boneTransforms[boneName] = t;
                    }

                    if (boneName == "head")
                        _headBone = t;
                    else if (boneName == "lowerJaw")
                    {
                        _lowerJawBone = t;
                        _lowerJawBaseRot = t.localRotation;
                    }
                    else if (boneName == "chestLower" || (boneName == "hip" && _centerTargetBone == null))
                        _centerTargetBone = t;
                }
            }

            /* // 2. Запасной вариант (если bonesNeedSave пуст)
            if (_headBone == null)
            {
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.GetComponent<Renderer>() != null) continue;
                    if (t.name == "head") { _headBone = t; break; }
                }
            } */
        }

        public void LogHeadCandidates()
        {
            PluginSomatic.Log?.LogInfo($"[EmotionDebug] === Character: {name} | rootPos={transform.position} ===");
            PluginSomatic.Log?.LogInfo($"[EmotionDebug] Chosen _headBone: {(_headBone != null ? $"{_headBone.name} at {_headBone.position} (parent: {_headBone.parent?.name})" : "NULL")}");

            if (_customization != null && _customization.bonesNeedSave != null)
            {
                foreach (var b in _customization.bonesNeedSave)
                {
                    if (b != null && b.name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        PluginSomatic.Log?.LogInfo($"[EmotionDebug] [bonesNeedSave] {b.name} | pos={b.position} | active={b.gameObject.activeInHierarchy}");
                    }
                }
            }

            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasRenderer = t.GetComponent<Renderer>() != null;
                    PluginSomatic.Log?.LogInfo($"[EmotionDebug] [Child] {t.name} | pos={t.position} | parent={t.parent?.name} | renderer={hasRenderer} | active={t.gameObject.activeInHierarchy}");
                }
            }
        }

        private void Update()
        {
            bool isFreePose = Global.code != null &&
                  Global.code.uiFreePose != null &&
                  Global.code.uiFreePose.gameObject.activeInHierarchy;

            if (IsDisabledForPlayer && !isFreePose) return;
            LoveInteractionInterpreter.FlushPendingImpacts();
            float dt = Time.deltaTime;

            // Poll sensors 4 times per second to save CPU
            _sensorTimer += dt;
            if (_sensorTimer >= 0.25f)
            {
                _sensorTimer = 0f;
                EvaluateSensors();
            }

            // Universal dampener: high Arousal suppresses Embarrassment growth (up to -75% at peak)
            float arousalDampener = Mathf.Lerp(1.0f, 0.25f, Arousal / 100f);
            float effectiveTargetEmb = TargetEmbarrassment * arousalDampener;

            float embSpeed = (effectiveTargetEmb > Embarrassment)
                ? SomaticConfig.BaseGainSpeed.Value * arousalDampener
                : SomaticConfig.BaseDecaySpeed.Value;

            Embarrassment = Mathf.MoveTowards(Embarrassment, effectiveTargetEmb, embSpeed * dt);

            // Экспоненциальное затухание Arousal: формирует естественное плато для каждой интенсивности стимула
            float arousalDecayRate = Mathf.Max(0.4f, Arousal * 0.06f);
            Arousal = Mathf.MoveTowards(Arousal, 0f, arousalDecayRate * dt);

            // Экспоненциальное затухание Pain (после короткой задержки удержания пика)
            if (_painDecayDelay > 0f)
            {
                _painDecayDelay -= dt;
            }
            else if (Pain > 0f)
            {
                const float painDecayRate = 0.85f;
                Pain = Mathf.Lerp(Pain, 0f, 1f - Mathf.Exp(-painDecayRate * dt));
                if (Pain < 0.1f) Pain = 0f;
            }

            // Белый список: поза ENF разрешена ТОЛЬКО в обычном режиме прогулки по замку
            bool isNormalCastleMode = Global.code != null &&
                                      Global.code.curlocation != null &&
                                      Global.code.curlocation.locationType == LocationType.home &&
                                      !Global.code.onGUI &&
                                      (Global.code.uiFreePose == null || !Global.code.uiFreePose.gameObject.activeInHierarchy) &&
                                      (Global.code.uiPose == null || !Global.code.uiPose.gameObject.activeInHierarchy);

            bool canPose = isNormalCastleMode &&
                           _customization.interactingObject == null &&
                           (_animator == null || (_animator.enabled && _animator.speed > 0.01f));

            bool shouldCover = canPose && (_isTopNaked || _isBottomNaked) && Embarrassment >= CoverThreshold;
            _isCoveringSelf = shouldCover;

            // Плавный переход веса позы за 0.5 секунды (скорость 2.0/сек)
            float targetWeight = _isCoveringSelf ? 1.0f : 0.0f;
            _coverBlendWeight = Mathf.MoveTowards(_coverBlendWeight, targetWeight, 2.0f * dt);

            if (_wanderTracker != null && (SomaticConfig.EnableCastleLifeFix == null || SomaticConfig.EnableCastleLifeFix.Value) &&
                Global.code != null && !Global.code.onGUI && Global.code.curlocation != null && Global.code.curlocation.locationType == LocationType.home)
            {
                _wanderTracker.Tick(Time.deltaTime);
            }

            if (_vfxController != null)
            {
                if (!_vfxController.IsInitialized)
                {
                    if (_headBone == null) CacheAllPoseBones();
                    _vfxController.Initialize(_headBone);
                }

                bool allowHearts = SomaticConfig.EnableHeartVfx == null || SomaticConfig.EnableHeartVfx.Value;
                _vfxController.UpdateVfx(Arousal, _pendingArousalBurst, allowHearts);
                _pendingArousalBurst = 0f;
            }

            if (_audioController != null)
            {
                if (!_audioController.IsInitialized)
                {
                    if (_headBone == null) CacheAllPoseBones();
                    _audioController.Initialize(this, _headBone != null ? _headBone : transform);
                }
                _audioController.UpdateArousalAudio(Arousal, dt);
            }

            string charKey = GetCharacterKey();
            if (!string.IsNullOrEmpty(charKey))
            {
                PluginSomatic.EmotionMemory[charKey] = new PluginSomatic.SavedEmotionState
                {
                    Embarrassment = this.Embarrassment,
                    Arousal = this.Arousal
                };
            }
        }

        private void LateUpdate()
        {
            // 1. Обновляем процедурную физику отдачи ягодиц при шлепках (1 раз за кадр)
            UpdateButtockJiggle();

            if (IsDisabledForPlayer) return;

            // 2. Обновляем мимику в LateUpdate, чтобы перекрывать ванильный аниматор лица
            bool isMoaning = _audioController != null && _audioController.IsMoaning;
            _faceExpressions.UpdateExpressions(Embarrassment, Arousal, Pain, isMoaning);

            // 3. Плавно обновляем декаль румянца на лице, губах и ушах
            UpdateFaceBlush();

            // 4. Плавно обновляем покраснение тела (грудь / таз) от шлепков
            UpdateBodyBlush();

            // 5. Обновляем блеск кожи и частоту дыхания
            UpdatePhysiology();

            // 6. Обновляем позу ENF
            UpdateCoverPose();

            // 7. Изящное приоткрывание нижней челюсти (lowerJaw) в такт фактической амплитуде Moans
            UpdateJawOpen(isMoaning);

        }

        private Color GetSkinAdaptedTint(Color baseColor, float alpha)
        {
            Color skinTint = _customization != null ? _customization.skinColor : Color.white;
            float skinLuma = Mathf.Clamp(skinTint.grayscale, 0.15f, 1.0f);

            // 1. Фильтр прилива крови: сохраняем красный канал (0.62..1.0), но сильно гасим зелёный и синий
            Color flushTint = new Color(
                baseColor.r * Mathf.Lerp(0.62f, 1.0f, skinLuma),
                baseColor.g * Mathf.Lerp(0.06f, 1.0f, skinLuma),
                baseColor.b * Mathf.Lerp(0.10f, 1.0f, skinLuma),
                1f
            );

            // 2. Учитываем собственный пигмент кожи (на тёмной коже смешиваем с умножением на skinTint)
            Color multipliedWithSkin = new Color(
                Mathf.Clamp01(skinTint.r * (0.45f + baseColor.r * 0.75f)),
                Mathf.Clamp01(skinTint.g * (0.20f + baseColor.g * 0.40f)),
                Mathf.Clamp01(skinTint.b * (0.22f + baseColor.b * 0.45f)),
                1f
            );

            // На светлой коже берём чистый flushTint, на тёмной — плавно переходим к multipliedWithSkin
            Color finalRgb = Color.Lerp(multipliedWithSkin, flushTint, Mathf.SmoothStep(0.20f, 0.75f, skinLuma));
            finalRgb.a = alpha;

            return finalRgb;
        }

        private void UpdateFaceBlush()
        {
            if (_customization == null || _customization.body == null || PluginSomatic.BlushTexture == null) return;

            Material[] mats = _customization.body.materials;
            if (mats == null || mats.Length <= 4) return;
            if (mats[1] == null || mats[2] == null || mats[4] == null) return;

            float normalizedEmb = Mathf.Clamp01(Embarrassment / 100f);

            // 1. Если смущение спало — возвращаем исходную лицевую татуировку (если была) и выходим
            if (normalizedEmb <= 0.005f)
            {
                if (_hasSavedFaceTattoo)
                {
                    mats[1].SetTexture("_MakeUpMask2_RGB", _savedFaceTattooTex);
                    mats[2].SetTexture("_MakeUpMask2_RGB", _savedFaceTattooTex);
                    mats[4].SetTexture("_MakeUpMask2_RGB", _savedFaceTattooTex);

                    mats[1].SetColor("_Mask2_Rchannel_ColorAmountA", _savedFaceTattooColor);
                    mats[2].SetColor("_Mask2_Rchannel_ColorAmountA", _savedFaceTattooColor);
                    mats[4].SetColor("_Mask2_Rchannel_ColorAmountA", _savedFaceTattooColor);

                    _hasSavedFaceTattoo = false;
                    _savedFaceTattooTex = null;
                }
                return;
            }

            // 2. Сохраняем исходную лицевую татуировку перед первой подменой
            if (!_hasSavedFaceTattoo)
            {
                _savedFaceTattooTex = mats[1].GetTexture("_MakeUpMask2_RGB");
                _savedFaceTattooColor = mats[1].GetColor("_Mask2_Rchannel_ColorAmountA");
                _hasSavedFaceTattoo = true;
            }

            // 3. Ставим текстуру румянца на лицо, губы и уши
            if (mats[1].GetTexture("_MakeUpMask2_RGB") != PluginSomatic.BlushTexture)
            {
                mats[1].SetTexture("_MakeUpMask2_RGB", PluginSomatic.BlushTexture);
                mats[2].SetTexture("_MakeUpMask2_RGB", PluginSomatic.BlushTexture);
                mats[4].SetTexture("_MakeUpMask2_RGB", PluginSomatic.BlushTexture);
            }

            // 4. Плавно меняем прозрачность и оттенок с учётом тона кожи персонажа
            Color baseColor = SomaticConfig.BlushColorConfig != null
                ? SomaticConfig.BlushColorConfig.Value
                : new Color(0.85f, 0.22f, 0.28f, 1f);
            float alpha = normalizedEmb * (SomaticConfig.MaxBlushAlpha != null ? SomaticConfig.MaxBlushAlpha.Value : 0.75f);

            Color targetColor = GetSkinAdaptedTint(baseColor, alpha);

            mats[1].SetColor("_Mask2_Rchannel_ColorAmountA", targetColor);
            mats[2].SetColor("_Mask2_Rchannel_ColorAmountA", targetColor);
            mats[4].SetColor("_Mask2_Rchannel_ColorAmountA", targetColor);
        }

        private void UpdateBodyBlush()
        {
            if (_customization == null || _customization.body == null) return;
            if (SomaticConfig.EnableBodyBlush != null && !SomaticConfig.EnableBodyBlush.Value) return;

            Material[] mats = _customization.body.materials;
            if (mats == null || mats.Length == 0 || mats[0] == null) return;
            Material bodyMat = mats[0];

            float dt = Time.deltaTime;
            float riseDur = Mathf.Max(0.2f, SomaticConfig.BodyBlushRiseDuration != null ? SomaticConfig.BodyBlushRiseDuration.Value : 4.0f);
            float coolDur = Mathf.Max(1.0f, SomaticConfig.BodyBlushCooldownDuration != null ? SomaticConfig.BodyBlushCooldownDuration.Value : 45.0f);

            float riseRate = 1.0f / riseDur;
            float coolRate = 1.0f / coolDur;

            // 1. Плавный разгон из накопленного импульса в видимое покраснение
            if (_topFlushPending > 0f)
            {
                float step = Mathf.Min(_topFlushPending, riseRate * dt);
                _topFlushPending -= step;
                _topFlushCurrent = Mathf.Clamp01(_topFlushCurrent + step);
            }
            else if (_topFlushCurrent > 0f)
            {
                _topFlushCurrent = Mathf.MoveTowards(_topFlushCurrent, 0f, coolRate * dt);
            }

            if (_bottomFlushPending > 0f)
            {
                float step = Mathf.Min(_bottomFlushPending, riseRate * dt);
                _bottomFlushPending -= step;
                _bottomFlushCurrent = Mathf.Clamp01(_bottomFlushCurrent + step);
            }
            else if (_bottomFlushCurrent > 0f)
            {
                _bottomFlushCurrent = Mathf.MoveTowards(_bottomFlushCurrent, 0f, coolRate * dt);
            }

            float peakFlush = Mathf.Max(_topFlushCurrent, _bottomFlushCurrent);

            // 2. Если покраснение полностью остыло — возвращаем исходную татуировку торса
            if (peakFlush <= 0.002f)
            {
                if (_hasSavedTorsoTattoo)
                {
                    bodyMat.SetTexture("_MakeUpMask2_RGB", _savedTorsoTattooTex);
                    bodyMat.SetColor("_Mask2_Rchannel_ColorAmountA", _savedTorsoTattooColor);
                    _hasSavedTorsoTattoo = false;
                    _savedTorsoTattooTex = null;
                }
                _activeBodyBlushTex = null;
                return;
            }

            // 3. Сохраняем исходную татуировку торса перед первой подменой
            if (!_hasSavedTorsoTattoo)
            {
                _savedTorsoTattooTex = bodyMat.GetTexture("_MakeUpMask2_RGB");
                _savedTorsoTattooColor = bodyMat.GetColor("_Mask2_Rchannel_ColorAmountA");
                _hasSavedTorsoTattoo = true;
            }

            Color baseBlushColor = SomaticConfig.BodyBlushColor != null
                ? SomaticConfig.BodyBlushColor.Value
                : new Color(0.68f, 0.10f, 0.14f, 1f);
            float maxAlpha = SomaticConfig.MaxBodyBlushAlpha != null ? SomaticConfig.MaxBodyBlushAlpha.Value : 0.85f;
            Color targetColor = GetSkinAdaptedTint(baseBlushColor, peakFlush * maxAlpha);

            // 4. Переключение между top / bottom / both с гистерезисом
            Texture2D desiredTex = _activeBodyBlushTex;
            const float bothEnterThreshold = 0.18f;
            const float bothExitThreshold = 0.10f;

            if (_activeBodyBlushTex == PluginSomatic.BodyBlushBothTexture)
            {
                if (_topFlushCurrent < bothExitThreshold && _bottomFlushCurrent >= bothExitThreshold)
                    desiredTex = PluginSomatic.BodyBlushBottomTexture;
                else if (_bottomFlushCurrent < bothExitThreshold && _topFlushCurrent >= bothExitThreshold)
                    desiredTex = PluginSomatic.BodyBlushTopTexture;
            }
            else
            {
                if (_topFlushCurrent >= bothEnterThreshold && _bottomFlushCurrent >= bothEnterThreshold && PluginSomatic.BodyBlushBothTexture != null)
                    desiredTex = PluginSomatic.BodyBlushBothTexture;
                else if (_topFlushCurrent >= _bottomFlushCurrent && PluginSomatic.BodyBlushTopTexture != null)
                    desiredTex = PluginSomatic.BodyBlushTopTexture;
                else if (PluginSomatic.BodyBlushBottomTexture != null)
                    desiredTex = PluginSomatic.BodyBlushBottomTexture;
            }

            if (desiredTex != null)
            {
                if (desiredTex != _activeBodyBlushTex || bodyMat.GetTexture("_MakeUpMask2_RGB") != desiredTex)
                {
                    _activeBodyBlushTex = desiredTex;
                    bodyMat.SetTexture("_MakeUpMask2_RGB", desiredTex);
                }
                bodyMat.SetColor("_Mask2_Rchannel_ColorAmountA", targetColor);
            }
        }

        private void UpdatePhysiology()
        {
            if (_customization == null || _customization.body == null) return;

            // Общий индекс волнения от 0.0 до 1.0 (максимум из смущения и возбуждения)
            float stressFactor = Mathf.Clamp01(Mathf.Max(Embarrassment, Arousal) / 100f);

            // 1. Влажный блеск кожи (_SmoothnessDeviate) с гарантированным порогом для сухой кожи
            Material[] mats = _customization.body.materials;
            if (mats != null && mats.Length > 20)
            {
                float baseGloss = _customization.skinGlossiness;
                float boost = SomaticConfig.SweatGlossBoost != null ? SomaticConfig.SweatGlossBoost.Value : 0.30f;
                float minPeak = SomaticConfig.MinPeakSweatGloss != null ? SomaticConfig.MinPeakSweatGloss.Value : 0.12f;

                float peakGloss = Mathf.Max(baseGloss + boost, minPeak);
                float targetSmoothness = Mathf.Lerp(baseGloss, peakGloss, stressFactor);

                for (int i = 0; i < SkinMaterialIndices.Length; i++)
                {
                    int idx = SkinMaterialIndices[i];
                    if (mats[idx] != null)
                    {
                        mats[idx].SetFloat("_SmoothnessDeviate", targetSmoothness);
                    }
                }
            }

            // 2. Непрерывное дыхание через блендшейпы грудной клетки и живота
            if (Player.code != null)
            {
                int stomachIdx = Player.code.stomachDepthIndex;
                int chestIdx = Player.code.chestWidthIndex;

                // Запоминаем базовый вес блендшейпа из пресета персонажа при первом кадре
                if (!_breathBaseCaptured && stomachIdx >= 0 && chestIdx >= 0)
                {
                    _baseStomachWeight = _customization.body.GetBlendShapeWeight(stomachIdx);
                    _baseChestWeight = _customization.body.GetBlendShapeWeight(chestIdx);
                    _breathBaseCaptured = true;
                }

                if (_breathBaseCaptured)
                {
                    // Частота плавно растёт от 1.8 рад/с (покой) до 4.8 рад/с (пик волнения)
                    float freq = Mathf.Lerp(1.8f, 4.8f, stressFactor);
                    _breathPhase += Time.deltaTime * freq;

                    // Синусоида вдоха (0..1) и глубина вдоха (от 3 до 12 единиц)
                    float wave = (Mathf.Sin(_breathPhase) + 1f) * 0.5f;
                    float amp = Mathf.Lerp(3f, 12f, stressFactor);

                    _customization.body.SetBlendShapeWeight(stomachIdx, _baseStomachWeight + wave * amp);
                    _customization.body.SetBlendShapeWeight(chestIdx, _baseChestWeight + wave * (amp * 0.8f));
                }
            }

            UpdateNippleArousal();
        }

        private void UpdateJawOpen(bool isMoaning)
        {
            if (_lowerJawBone == null) return;

            float targetWeight = 0f;
            if (isMoaning && _audioController != null)
            {
                float audioAmp = _audioController.GetMoanAmplitude();
                // Небольшой базовый зазор (0.15) при активном дыхании + живой отклик на фактическую амплитуду звука
                targetWeight = Mathf.Clamp01(0.15f + audioAmp * 0.85f);
            }

            // Быстрое сглаживание, чтобы челюсть успевала за ритмом голоса без дёрганья
            _jawOpenWeight = Mathf.Lerp(_jawOpenWeight, targetWeight, 1f - Mathf.Exp(-14f * Time.deltaTime));
            if (_jawOpenWeight <= 0.001f) return;

            // В Daz Genesis 8 поворот вокруг локальной оси X опускает нижнюю челюсть вниз
            const float MaxJawOpenDegrees = 6.5f;
            _lowerJawBone.localRotation = _lowerJawBaseRot * Quaternion.Euler(_jawOpenWeight * MaxJawOpenDegrees, 0f, 0f);
        }

        private void UpdateCoverPose()
        {
            if (_coverBlendWeight <= 0.001f || _assignedCoverPose == null)
            {
                _lastPosition = transform.position;
                _standingPoseWeight = 0f;
                _stopDelayTimer = 0f;
                return;
            }

            float dt = Time.deltaTime;
            float movedDistSq = (transform.position - _lastPosition).sqrMagnitude;
            _lastPosition = transform.position;

            bool isMoving = movedDistSq > 0.00005f;
            if (!isMoving && _navAgent != null && _navAgent.enabled)
            {
                isMoving = _navAgent.velocity.sqrMagnitude > 0.01f;
            }
            if (!isMoving && _customization != null && _customization._Player != null)
            {
                isMoving = PMC_Input.forwardHold || PMC_Input.backHold || PMC_Input.leftHold || PMC_Input.rightHold;
            }

            // Если персонаж движется — взводим таймер ожидания 0.3 сек после остановки
            if (isMoving)
            {
                _stopDelayTimer = 0.3f;
            }
            else if (_stopDelayTimer > 0f)
            {
                _stopDelayTimer = Mathf.MoveTowards(_stopDelayTimer, 0f, dt);
            }

            // Ноги и корпус возвращаются в позу только когда движение прекратилось И прошло 0.5 сек
            bool canApplyStandingPose = !isMoving && _stopDelayTimer <= 0.001f;
            float targetStandingWeight = canApplyStandingPose ? _coverBlendWeight : 0f;
            float standBlendSpeed = isMoving ? 8.0f : 2.5f; // Сбрасываем мгновенно при старте бега, возвращаем плавно

            _standingPoseWeight = Mathf.MoveTowards(_standingPoseWeight, targetStandingWeight, standBlendSpeed * dt);

            // Опускаем таз (hip) по высоте из позы, чтобы ступни стояли на полу без левитации
            if (_standingPoseWeight > 0.001f && _assignedCoverPose.HasHipPosition &&
                _boneTransforms.TryGetValue("hip", out Transform hipTransform) && hipTransform != null)
            {
                hipTransform.localPosition = Vector3.Lerp(
                    hipTransform.localPosition,
                    _assignedCoverPose.HipLocalPosition,
                    _standingPoseWeight
                );
            }

            foreach (var kvp in _assignedCoverPose.BoneRotations)
            {
                string boneName = kvp.Key;
                bool isArmBone = PoseLoader.ArmBones.Contains(boneName);

                float weight = isArmBone ? _coverBlendWeight : _standingPoseWeight;
                if (weight <= 0.001f) continue;

                if (_boneTransforms.TryGetValue(boneName, out Transform boneTransform) && boneTransform != null)
                {
                    boneTransform.localRotation = Quaternion.Slerp(
                        boneTransform.localRotation,
                        kvp.Value,
                        weight
                    );
                }
            }
        }

        private static int _lastButtockJiggleFrame = -1;

        private void UpdateButtockJiggle()
        {
            if (_lastButtockJiggleFrame == Time.frameCount) return;
            _lastButtockJiggleFrame = Time.frameCount;

            ButtockJiggleModule.UpdateAll(Time.deltaTime);
        }

        private void EvaluateSensors()
        {
            // --- UNIFIED CLOTHING STATE ---
            var clothes = ClothingStateCache.GetState(_customization);
            _isTopNaked = !clothes.IsChestCovered;
            _isBottomNaked = !clothes.IsBottomCovered;
            _braHidesPanties = clothes.IsBottomCovered && !clothes.IsChestCovered;

            bool isNaked = _isTopNaked || _isBottomNaked;

            // --- CAMERA & LOOK SENSORS ---
            _isLookedAtByCamera = false;
            _canSeeCamera = false;

            Camera cam = Camera.main;
            if (cam != null && _centerTargetBone != null)
            {
                Vector3 toBody = _centerTargetBone.position - cam.transform.position;
                float dist = toBody.magnitude;

                if (dist > 0.2f && dist < 6.0f)
                {
                    float camDot = Vector3.Dot(cam.transform.forward, toBody.normalized);
                    _isLookedAtByCamera = camDot > 0.97f;

                    if (_headBone != null)
                    {
                        Vector3 toCam = (cam.transform.position - _headBone.position).normalized;
                        float headDot = Vector3.Dot(_headBone.forward, toCam);
                        _canSeeCamera = headDot > 0.25f;
                    }
                }
            }

            // --- TARGET CALCULATION ---
            float target = 0f;
            if (_isTopNaked) target += 35f;
            if (_isBottomNaked) target += 40f;

            if (isNaked && _isLookedAtByCamera)
            {
                target += _canSeeCamera ? 35f : 5f;
            }

            TargetEmbarrassment = Mathf.Clamp(target, 0f, 100f);
        }

        private string GetCharacterKey()
        {
            if (_customization == null) return null;
            if (!string.IsNullOrEmpty(_customization.characterName))
                return _customization.characterName;
            return gameObject.name;
        }

        private void AssignCoverPoseVariant()
        {
            if (PoseLoader.CoverPoseVariants.Count == 0) return;

            string key = GetCharacterKey() ?? gameObject.name;
            int index = Mathf.Abs(key.GetHashCode()) % PoseLoader.CoverPoseVariants.Count;
            _assignedCoverPose = PoseLoader.CoverPoseVariants[index];
        }

        public void AddArousal(float amount)
        {
            Arousal = Mathf.Clamp(Arousal + amount, 0f, 100f);
            if (amount > 0f)
            {
                _pendingArousalBurst += amount;
            }
        }

        public void ApplyPainImpulse(float intensity, ImpactRule rule = null)
        {
            bool isFreePose = Global.code != null &&
                              Global.code.uiFreePose != null &&
                              Global.code.uiFreePose.gameObject.activeInHierarchy;

            if (IsDisabledForPlayer && !isFreePose) return;

            float clamped = Mathf.Clamp01(intensity);

            // Звук шлепка зависит от реальной физической скорости удара
            _audioController?.PlaySlap(clamped);

            // Снижение чувствительности при уже высокой боли (защита от каскадного накопления)
            float painNorm = Mathf.Clamp01(Pain / 100f);
            float sensitivity = Mathf.Pow(1f - painNorm, 1.5f);

            float basePainDelta = clamped * 45f;
            float effectivePainDelta = basePainDelta * sensitivity;

            Pain = Mathf.Clamp(Pain + effectivePainDelta, 0f, 100f);
            _painDecayDelay = 0.6f;

            float embFactor = rule != null ? rule.EmbarrassmentFactor : 0.35f;
            float arousalGain = rule != null ? rule.ArousalGain : 2.5f;

            Embarrassment = Mathf.Clamp(Embarrassment + effectivePainDelta * embFactor, 0f, 100f);
            AddArousal(clamped * arousalGain);

            // Локальный прилив крови (покраснение кожи) в зоне удара
            float blushGain = rule != null ? rule.BlushGain : 25f;
            if (blushGain > 0f && rule != null)
            {
                float gain = clamped * (blushGain / 100f);
                if (rule.TargetZone == "Pectorals")
                {
                    _topFlushPending = Mathf.Clamp01(_topFlushPending + gain);
                }
                else if (rule.TargetZone == "Pelvis" || rule.TargetZone == "Thighs")
                {
                    _bottomFlushPending = Mathf.Clamp01(_bottomFlushPending + gain);
                }
            }
        }

        private void UpdateNippleArousal()
        {
            if (_customization == null || _customization.body == null || _customization.body.sharedMesh == null)
                return;

            SkinnedMeshRenderer smr = _customization.body;
            Mesh mesh = smr.sharedMesh;

            // Переинициализируем индексы, если меш сменился
            if (_cachedBodyMesh != mesh)
            {
                _cachedBodyMesh = mesh;
                _idxNipplesLarge = mesh.GetBlendShapeIndex(BodyMorphCatalog.NipplesLarge);
                _idxNipplesDepth = mesh.GetBlendShapeIndex(BodyMorphCatalog.NipplesDepth);
                _appliedNipplesLargeDelta = 0f;
                _appliedNipplesDepthDelta = 0f;
            }

            float arousalRatio = Mathf.Clamp01(Arousal / 100f);
            float targetLargeDelta = arousalRatio * 25f;
            float targetDepthDelta = arousalRatio * 50f;

            // Плавный отклик (~8 единиц/сек при росте, ~4 единиц/сек при спаде возбуждения)
            float speedLarge = targetLargeDelta >= _appliedNipplesLargeDelta ? 6f : 3f;
            float speedDepth = targetDepthDelta >= _appliedNipplesDepthDelta ? 12f : 6f;

            float nextLargeDelta = Mathf.MoveTowards(_appliedNipplesLargeDelta, targetLargeDelta, speedLarge * Time.deltaTime);
            float nextDepthDelta = Mathf.MoveTowards(_appliedNipplesDepthDelta, targetDepthDelta, speedDepth * Time.deltaTime);

            if (_idxNipplesLarge >= 0 && Mathf.Abs(nextLargeDelta - _appliedNipplesLargeDelta) > 0.001f)
            {
                float current = smr.GetBlendShapeWeight(_idxNipplesLarge);
                float baseWeight = current - _appliedNipplesLargeDelta;
                float finalWeight = Mathf.Clamp(baseWeight + nextLargeDelta, 0f, 100f);
                smr.SetBlendShapeWeight(_idxNipplesLarge, finalWeight);
                _appliedNipplesLargeDelta = finalWeight - baseWeight;
            }

            if (_idxNipplesDepth >= 0 && Mathf.Abs(nextDepthDelta - _appliedNipplesDepthDelta) > 0.001f)
            {
                float current = smr.GetBlendShapeWeight(_idxNipplesDepth);
                float baseWeight = current - _appliedNipplesDepthDelta;
                float finalWeight = Mathf.Clamp(baseWeight + nextDepthDelta, 0f, 100f);
                smr.SetBlendShapeWeight(_idxNipplesDepth, finalWeight);
                _appliedNipplesDepthDelta = finalWeight - baseWeight;
            }
        }

        public void AddEmbarrassmentImpulse(float amount) => Embarrassment = Mathf.Clamp(Embarrassment + amount, 0f, 100f);

        private void OnGUI()
        {
            if (!SomaticConfig.ShowDebugOverlay.Value || IsDisabledForPlayer) return;

            Camera cam = Camera.main;
            if (cam == null || _headBone == null) return;
            if (Vector3.Distance(cam.transform.position, _headBone.position) > 5f) return;

            Vector3 screenPos = cam.WorldToScreenPoint(_headBone.position + Vector3.up * 0.3f);
            if (screenPos.z <= 0) return;

            float y = Screen.height - screenPos.y;

            string armorStr = _customization.armor != null ? $"Act:{_customization.armor.gameObject.activeInHierarchy}" : "Null";
            string braStr = _customization.bra != null ? $"Act:{_customization.bra.gameObject.activeInHierarchy} (HidePanty:{_braHidesPanties})" : "Null";
            string pantyStr = _customization.panties != null ? $"Act:{_customization.panties.gameObject.activeInHierarchy}" : "Null";

            string aiStr = _wanderTracker != null ? _wanderTracker.DebugStatus : "Player (No AI)";

            string text = $"{gameObject.name}\n" +
                          $"Emb: {Embarrassment:F1} (Target: {TargetEmbarrassment:F0}) | Arousal: {Arousal:F1} | Pain: {Pain:F1}\n" +
                          $"Top -> Armor: {armorStr} | Bra: {braStr} => [TopNaked: {_isTopNaked}]\n" +
                          $"Bot -> Armor: {armorStr} | Panty: {pantyStr} => [BotNaked: {_isBottomNaked}]\n" +
                          $"CamLook: {_isLookedAtByCamera} | SeesCam: {_canSeeCamera} | Covering: {_isCoveringSelf}\n" +
                          $"CastleAI: {aiStr}";

            GUI.Box(new Rect(screenPos.x - 280, y - 75, 560, 118), text);
        }

    }
}
