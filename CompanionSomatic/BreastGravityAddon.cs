using System.Collections.Generic;
using UnityEngine;
using Assets.DuckType.Jiggle;

namespace CompanionSomatic
{
    public static class BreastGravityAddon
    {
        private class BoneState
        {
            public Transform Chest;
            public Vector3 BobWorldPos;
            public Vector3 BobWorldVel;
            public Vector3 ContactOffsetPos;
            public Vector3 ContactOffsetVel;
            public bool Initialized;
        }

        private static readonly Dictionary<Jiggle, BoneState> _states = new Dictionary<Jiggle, BoneState>();
        private const float LeverLength = 0.12f;

        public static void AddExternalImpulse(CharacterCustomization cc, string sideZone, Vector3 worldVelocityDelta)
        {
            if (cc == null || worldVelocityDelta.sqrMagnitude < 0.000001f) return;

            bool isLeft = sideZone == "LeftPectoral" || sideZone == "Pectorals";
            bool isRight = sideZone == "RightPectoral" || sideZone == "Pectorals";

            foreach (var kvp in _states)
            {
                Jiggle jiggle = kvp.Key;
                BoneState state = kvp.Value;
                if (jiggle == null || !state.Initialized) continue;
                if (jiggle.GetComponentInParent<CharacterCustomization>() != cc) continue;

                if ((isLeft && jiggle.name == "lPectoral") || (isRight && jiggle.name == "rPectoral"))
                {
                    state.ContactOffsetVel += worldVelocityDelta;
                }
            }
        }

        public static void ProcessBone(Jiggle jiggle, float dt)
        {
            if (jiggle == null || !jiggle.name.EndsWith("Pectoral")) return;

            bool enableGravityAddon = SomaticConfig.EnableGravityAddon != null && SomaticConfig.EnableGravityAddon.Value;
            bool hasContactMotion = _states.TryGetValue(jiggle, out var existingState) &&
                                    (existingState.ContactOffsetPos.sqrMagnitude > 0.0000001f ||
                                     existingState.ContactOffsetVel.sqrMagnitude > 0.0000001f);

            // Если гравитация выключена и нет активного импульса от касаний/ударов — выходим
            if (!enableGravityAddon && !hasContactMotion) return;

            Transform bone = jiggle.transform;
            Transform chest = bone.parent;
            if (chest == null) return;

            // Если включен тестовый режим отключения ванильного Jiggle — сбрасываем его поворот перед расчетом
            if (SomaticConfig.DisableVanillaJiggle.Value)
            {
                bone.localRotation = Quaternion.identity;
            }

            if (!_states.TryGetValue(jiggle, out BoneState state))
            {
                state = new BoneState { Chest = chest };
                _states[jiggle] = state;
            }

            dt = Mathf.Clamp(dt, 0.0001f, 0.033f);
            Vector3 targetPos = bone.position + chest.forward * LeverLength;

            if (!state.Initialized || state.Chest != chest || Vector3.Distance(targetPos, state.BobWorldPos) > 0.4f)
            {
                state.Chest = chest;
                state.BobWorldPos = targetPos;
                state.BobWorldVel = Vector3.zero;
                state.ContactOffsetPos = Vector3.zero;
                state.ContactOffsetVel = Vector3.zero;
                state.Initialized = true;
                return;
            }

            if (!enableGravityAddon)
            {
                state.BobWorldPos = targetPos;
                state.BobWorldVel = Vector3.zero;
            }
            else
            {
                float gravStrength = SomaticConfig.GravityStrength.Value;
                float inertiaStrength = SomaticConfig.InertiaStrength.Value;
                float stiffness = SomaticConfig.VerticalStiffness.Value;
                float damping = SomaticConfig.VerticalDamping.Value;

                // Если включена компенсация позы стоя, вычитаем базовый вектор -chest.up
                Vector3 effectiveGravityDir = SomaticConfig.CompensateStandingPose.Value
                    ? (Vector3.down + chest.up)
                    : Vector3.down;

                Vector3 gravityOffset = effectiveGravityDir * (0.022f * gravStrength * (180f / Mathf.Max(stiffness, 20f)));
                Vector3 equilibriumPos = targetPos + gravityOffset;

                if (inertiaStrength <= 0.001f)
                {
                    state.BobWorldPos = equilibriumPos;
                    state.BobWorldVel = Vector3.zero;
                }
                else
                {
                    Vector3 displacement = equilibriumPos - state.BobWorldPos;
                    Vector3 accel = (displacement * stiffness) - (state.BobWorldVel * damping);
                    state.BobWorldVel += accel * dt;
                    state.BobWorldPos += state.BobWorldVel * dt;

                    state.BobWorldPos = Vector3.Lerp(equilibriumPos, state.BobWorldPos, Mathf.Clamp01(inertiaStrength));
                }
            }

            // Пружина внешних касаний/ударов в мировых координатах
            float contactStiffness = 140f;
            float contactDamping = 10f;
            Vector3 contactAccel = (-state.ContactOffsetPos * contactStiffness) - (state.ContactOffsetVel * contactDamping);
            state.ContactOffsetVel += contactAccel * dt;
            state.ContactOffsetPos += state.ContactOffsetVel * dt;
            state.ContactOffsetPos = Vector3.ClampMagnitude(state.ContactOffsetPos, LeverLength * 0.65f);

            Vector3 localRestDir = chest.InverseTransformPoint(targetPos) - chest.InverseTransformPoint(bone.position);
            Vector3 localCurrentDir = chest.InverseTransformPoint(state.BobWorldPos) - chest.InverseTransformPoint(bone.position);

            // 1. Сначала считаем rawAnglePitch только по гравитации/инерции, чтобы Morph74 не трогать
            float gravDeltaY = (localCurrentDir.y - localRestDir.y) / LeverLength;
            float rawAnglePitch = Mathf.Asin(Mathf.Clamp(gravDeltaY, -0.9f, 0.9f)) * Mathf.Rad2Deg;

            // 2. Затем примешиваем смещение от касаний/ударов в локальном пространстве грудной клетки
            Vector3 localContactOffset = chest.InverseTransformVector(state.ContactOffsetPos);
            float totalDeltaY = (localCurrentDir.y + localContactOffset.y - localRestDir.y) / LeverLength;
            float totalDeltaX = (localCurrentDir.x + localContactOffset.x - localRestDir.x) / LeverLength;

            float contactAnglePitch = Mathf.Asin(Mathf.Clamp(totalDeltaY, -0.9f, 0.9f)) * Mathf.Rad2Deg;
            float anglePitch = Mathf.Clamp(contactAnglePitch, -SomaticConfig.MaxAngleDown.Value, SomaticConfig.MaxAngleUp.Value);
            float angleYaw = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(totalDeltaX, -0.9f, 0.9f)) * Mathf.Rad2Deg, -SomaticConfig.MaxAngleSide.Value, SomaticConfig.MaxAngleSide.Value);

            Quaternion chestSpaceDelta = Quaternion.Euler(-anglePitch, angleYaw, 0f);
            bone.rotation = chest.rotation * chestSpaceDelta * Quaternion.Inverse(chest.rotation) * bone.rotation;

            // Передаём rawAnglePitch (без влияния касаний), чтобы морф плавно работал только от гравитации
            if (enableGravityAddon)
            {
                UpdateCharacterMorph74(jiggle, rawAnglePitch);
            }
        }

        private static readonly Dictionary<SkinnedMeshRenderer, float> _baseMorph74 = new Dictionary<SkinnedMeshRenderer, float>();
        private const int TargetMorphIndex = 74;

        // Обновление Морфа-74
        private static void UpdateCharacterMorph74(Jiggle jiggle, float anglePitch)
        {
            if (SomaticConfig.EnableMorph74 == null || !SomaticConfig.EnableMorph74.Value) return;
            if (jiggle.name != "lPectoral") return; // Считаем один раз на персонажа за кадр

            var cc = jiggle.GetComponentInParent<CharacterCustomization>();
            if (cc == null || cc.body == null || cc.body.sharedMesh == null) return;

            SkinnedMeshRenderer bodySmr = cc.body;
            if (bodySmr.sharedMesh.blendShapeCount <= TargetMorphIndex) return;

            // Кэшируем исходный вес морфа из кастомизации персонажа (обычно 50)
            if (!_baseMorph74.TryGetValue(bodySmr, out float baseWeight))
            {
                baseWeight = bodySmr.GetBlendShapeWeight(TargetMorphIndex);
                _baseMorph74[bodySmr] = baseWeight;
            }

            // Если надеты armor или bra — возвращаем базовый вес и не трогаем морф (защита от клиппинга)
            if (SomaticConfig.OnlyWhenTopless != null && SomaticConfig.OnlyWhenTopless.Value && IsTopCovered(cc))
            {
                if (!Mathf.Approximately(bodySmr.GetBlendShapeWeight(TargetMorphIndex), baseWeight))
                {
                    bodySmr.SetBlendShapeWeight(TargetMorphIndex, baseWeight);
                }
                return;
            }

            // Реагируем только на положительный угол (подъём вверх)
            float upwardAngle = Mathf.Max(0f, anglePitch);
            float deltaWeight = Mathf.Clamp(upwardAngle * SomaticConfig.Morph74Sensitivity.Value, 0f, SomaticConfig.Morph74MaxDelta.Value);
            float finalWeight = Mathf.Clamp(baseWeight + deltaWeight, 0f, 100f);

            bodySmr.SetBlendShapeWeight(TargetMorphIndex, finalWeight);

            // Точечно синхронизируем 74-й индекс с оставшимися рендерерами (на случай украшений/аксессуаров)
            var appeal = cc.GetComponent<Appeal>();
            if (appeal != null && appeal.allRenderers != null)
            {
                foreach (var renderer in appeal.allRenderers)
                {
                    if (renderer != null && renderer.sharedMesh != null && renderer.sharedMesh.blendShapeCount > TargetMorphIndex)
                    {
                        renderer.SetBlendShapeWeight(TargetMorphIndex, finalWeight);
                    }
                }
            }
        }

        public static void Unregister(Jiggle jiggle)
        {
            if (jiggle == null) return;

            _states.Remove(jiggle);

            // Находим меш тела персонажа и удаляем его из кэша базовых весов
            var cc = jiggle.GetComponentInParent<CharacterCustomization>();
            if (cc != null && cc.body != null)
            {
                _baseMorph74.Remove(cc.body);
            }

            // На случай, если CharacterCustomization уже уничтожен раньше кости — чистим все мёртвые ссылки
            var deadKeys = new List<SkinnedMeshRenderer>();
            foreach (var kvp in _baseMorph74)
            {
                if (kvp.Key == null) deadKeys.Add(kvp.Key);
            }
            foreach (var key in deadKeys)
            {
                _baseMorph74.Remove(key);
            }
        }

        private static bool IsTopCovered(CharacterCustomization cc)
        {
            return ClothingStateCache.IsChestCovered(cc);
        }

    }
}