using System;
using System.Collections.Generic;
using FurnitureAnimations;
using UnityEngine;

namespace CompanionSomatic
{
    public static class ButtockJiggleModule
    {
        private const string ShapeLUpDown = "CS_Bum_L_UpDown";
        private const string ShapeLSide = "CS_Bum_L_Side";
        private const string ShapeRUpDown = "CS_Bum_R_UpDown";
        private const string ShapeRSide = "CS_Bum_R_Side";

        // Точные имена донорских блендшейпов ягодиц и бёдер в меше тела
        public const string MorphGluteSize = "Genesis8Female__mine glute size";
        public const string MorphHipSize = "Genesis8Female__mine hip size";

        private class MeshShapeIndices
        {
            public SkinnedMeshRenderer Renderer;
            public int LUpDown = -1;
            public int LSide = -1;
            public int RUpDown = -1;
            public int RSide = -1;
        }

        private class ButtockOscillator
        {
            public CharacterCustomization Character;
            public Transform Pelvis;
            public MeshShapeIndices Shapes;

            // Состояние левой и правой ягодиц по двум осям (UpDown, Side)
            public float LPosY, LVelY, LPosX, LVelX;
            public float RPosY, RVelY, RPosX, RVelX;
            public bool IsActive;
        }

        private static bool _initialized;
        private static readonly Dictionary<int, MeshShapeIndices> _meshCache = new Dictionary<int, MeshShapeIndices>();
        private static readonly Dictionary<int, ButtockOscillator> _oscillators = new Dictionary<int, ButtockOscillator>();
        private static readonly List<int> _inactiveCleanup = new List<int>();

        // Настройки пружины (можно позже вынести в SomaticConfig)
        public static bool EnableButtockSlapJiggle = true;
        public static float Stiffness = 190f;       // Жёсткость упругости (частота колебаний)
        public static float Damping = 10.5f;        // Затухание (время успокоения ~0.55 сек)
        public static float ImpulseScale = 420.0f;  // Амплитуда отклика на шлепок (в единицах веса 0..100)
        public static float MaxWeight = 85f;        // Максимальный вес блендшейпа

        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            LoveKinematicBridge.OnDetailedImpactSample -= HandleDetailedImpact;
            LoveKinematicBridge.OnDetailedImpactSample += HandleDetailedImpact;
            PluginSomatic.Log?.LogInfo("[ButtockJiggle] Subscribed to LoveKinematicBridge.OnDetailedImpactSample.");
        }

        public static void Shutdown()
        {
            LoveKinematicBridge.OnDetailedImpactSample -= HandleDetailedImpact;
            foreach (var kvp in _oscillators)
            {
                if (kvp.Value != null && kvp.Value.Shapes != null && kvp.Value.Shapes.Renderer != null)
                {
                    ResetWeights(kvp.Value);
                }
            }
            _oscillators.Clear();
        }

        private static void HandleDetailedImpact(
            CharacterCustomization source,
            string sourceZone,
            CharacterCustomization target,
            string targetZone,
            string exactSubZone,
            float intensity,
            Vector3 impactVelocity)
        {
            PluginSomatic.Log?.LogInfo($"[ButtockJiggle][Entry] en={EnableButtockSlapJiggle} tgt={(target != null)} z='{targetZone}' sub='{exactSubZone}' int={intensity:F2}");

            if (!EnableButtockSlapJiggle || target == null || intensity <= 0.01f) return;
            if (targetZone != "Pelvis" && targetZone != "Thighs") return;

            if (!ClothingStateCache.AreButtocksExposed(target))
            {
                PluginSomatic.Log?.LogInfo($"[ButtockJiggle][Skip] Buttocks not exposed for {target.characterName}");
                return;
            }

            var osc = GetOrCreateOscillator(target);
            if (osc == null || osc.Shapes == null)
            {
                PluginSomatic.Log?.LogInfo(
                    $"[ButtockJiggle][Skip] osc={(osc != null)}, shapes={(osc != null && osc.Shapes != null)}, " +
                    $"body={(target.body != null)}, mesh={(target.body != null && target.body.sharedMesh != null)}"
                );
                return;
            }

            bool isLeft = exactSubZone == "LeftPelvis" || exactSubZone == "LeftThigh";
            if (exactSubZone == "Pelvis" && source != null)
            {
                // Запасное определение стороны по положению руки относительно центра таза
                Vector3 localDelta = osc.Pelvis != null
                    ? osc.Pelvis.InverseTransformPoint(source.transform.position)
                    : Vector3.zero;
                isLeft = localDelta.x < 0f;
            }

            // Проецируем вектор скорости удара на локальные оси таза
            Transform refBone = osc.Pelvis != null ? osc.Pelvis : target.transform;
            Vector3 dir = impactVelocity.sqrMagnitude > 0.001f ? impactVelocity.normalized : refBone.forward;

            float upDot = Vector3.Dot(dir, refBone.up);
            float rightDot = Vector3.Dot(dir, refBone.right);

            // При шлепке ягодица всегда получает основной подскок вверх (upDot + базовый импульс) и волну в сторону удара
            float vY = (0.75f + Mathf.Clamp(upDot, -0.5f, 1.0f) * 0.6f) * intensity * ImpulseScale;
            float outSign = isLeft ? -1f : 1f;
            float vX = (outSign * 0.45f + Mathf.Clamp(rightDot, -1.0f, 1.0f) * 0.75f) * intensity * ImpulseScale;

            // Удары по верхней части бедра дают 55% от импульса по ягодицам
            if (targetZone == "Thighs")
            {
                vY *= 0.55f;
                vX *= 0.55f;
            }

            if (isLeft)
            {
                osc.LVelY += vY;
                osc.LVelX += vX;
                // Лёгкая передача волны (15%) на соседнюю ягодицу
                osc.RVelY += vY * 0.15f;
            }
            else
            {
                osc.RVelY += vY;
                osc.RVelX += vX;
                osc.LVelY += vY * 0.15f;
            }

            osc.IsActive = true;

            PluginSomatic.Log?.LogInfo(
                $"[ButtockJiggle] Impulse applied to {target.characterName} ({(isLeft ? "Left" : "Right")}): " +
                $"intensity={intensity:F2}, vY={vY:F1}, vX={vX:F1}"
            );
        }

        public static void UpdateAll(float dt)
        {
            if (_oscillators.Count == 0) return;

            float clampedDt = Mathf.Clamp(dt, 0.001f, 0.05f);
            const int subSteps = 3;
            float subDt = clampedDt / subSteps;

            _inactiveCleanup.Clear();

            foreach (var kvp in _oscillators)
            {
                var osc = kvp.Value;
                if (osc == null || osc.Character == null || osc.Shapes == null || osc.Shapes.Renderer == null)
                {
                    _inactiveCleanup.Add(kvp.Key);
                    continue;
                }

                if (!osc.IsActive) continue;

                // Если во время колебаний персонаж оделся — плавно гасим вес в 0
                if (!ClothingStateCache.AreButtocksExposed(osc.Character))
                {
                    ResetWeights(osc);
                    osc.IsActive = false;
                    continue;
                }

                for (int s = 0; s < subSteps; s++)
                {
                    StepSpring(ref osc.LPosY, ref osc.LVelY, subDt);
                    StepSpring(ref osc.LPosX, ref osc.LVelX, subDt);
                    StepSpring(ref osc.RPosY, ref osc.RVelY, subDt);
                    StepSpring(ref osc.RPosX, ref osc.RVelX, subDt);
                }

                ApplyWeights(osc);

                float totalEnergy =
                    Mathf.Abs(osc.LPosY) + Mathf.Abs(osc.LVelY) * 0.05f +
                    Mathf.Abs(osc.LPosX) + Mathf.Abs(osc.LVelX) * 0.05f +
                    Mathf.Abs(osc.RPosY) + Mathf.Abs(osc.RVelY) * 0.05f +
                    Mathf.Abs(osc.RPosX) + Mathf.Abs(osc.RVelX) * 0.05f;

                if (totalEnergy < 0.02f)
                {
                    ResetWeights(osc);
                    osc.IsActive = false;
                }
            }

            for (int i = 0; i < _inactiveCleanup.Count; i++)
                _oscillators.Remove(_inactiveCleanup[i]);
        }

        private static void StepSpring(ref float pos, ref float vel, float dt)
        {
            float force = -Stiffness * pos - Damping * vel;
            vel += force * dt;
            pos += vel * dt;
        }

        private static void ApplyWeights(ButtockOscillator osc)
        {
            var smr = osc.Shapes.Renderer;
            if (osc.Shapes.LUpDown >= 0) smr.SetBlendShapeWeight(osc.Shapes.LUpDown, SoftClampWeight(osc.LPosY));
            if (osc.Shapes.LSide >= 0) smr.SetBlendShapeWeight(osc.Shapes.LSide, SoftClampWeight(osc.LPosX));
            if (osc.Shapes.RUpDown >= 0) smr.SetBlendShapeWeight(osc.Shapes.RUpDown, SoftClampWeight(osc.RPosY));
            if (osc.Shapes.RSide >= 0) smr.SetBlendShapeWeight(osc.Shapes.RSide, SoftClampWeight(osc.RPosX));
        }

        private static void ResetWeights(ButtockOscillator osc)
        {
            osc.LPosY = osc.LVelY = osc.LPosX = osc.LVelX = 0f;
            osc.RPosY = osc.RVelY = osc.RPosX = osc.RVelX = 0f;
            ApplyWeights(osc);
        }

        private static float SoftClampWeight(float raw)
        {
            // Мягкое насыщение через гиперболический тангенс, допускает и положительный (вверх/наружу), и отрицательный (вниз/внутрь) ход
            float normalized = (float)Math.Tanh(raw / MaxWeight);
            return normalized * MaxWeight;
        }

        private static ButtockOscillator GetOrCreateOscillator(CharacterCustomization cc)
        {
            int id = cc.GetInstanceID();
            if (_oscillators.TryGetValue(id, out var existing) && existing.Shapes != null && existing.Shapes.Renderer != null)
                return existing;

            if (cc.body == null || cc.body.sharedMesh == null) return null;

            var shapes = EnsureProceduralShapes(cc.body);
            if (shapes == null) return null;

            Transform pelvis = null;
            if (cc.bonesNeedSave != null)
            {
                for (int i = 0; i < cc.bonesNeedSave.Count; i++)
                {
                    if (cc.bonesNeedSave[i] != null && cc.bonesNeedSave[i].name.EndsWith("pelvis"))
                    {
                        pelvis = cc.bonesNeedSave[i];
                        break;
                    }
                }
            }

            var osc = new ButtockOscillator
            {
                Character = cc,
                Pelvis = pelvis,
                Shapes = shapes
            };
            _oscillators[id] = osc;
            return osc;
        }

        private static MeshShapeIndices EnsureProceduralShapes(SkinnedMeshRenderer smr)
        {
            Mesh mesh = smr.sharedMesh;
            if (mesh == null) return null;

            int meshId = mesh.GetInstanceID();
            if (_meshCache.TryGetValue(meshId, out var cached))
            {
                cached.Renderer = smr;
                return cached;
            }

            int idxLUp = mesh.GetBlendShapeIndex(ShapeLUpDown);
            if (idxLUp < 0)
            {
                BuildBlendShapesOnMesh(mesh);
            }

            var indices = new MeshShapeIndices
            {
                Renderer = smr,
                LUpDown = mesh.GetBlendShapeIndex(ShapeLUpDown),
                LSide = mesh.GetBlendShapeIndex(ShapeLSide),
                RUpDown = mesh.GetBlendShapeIndex(ShapeRUpDown),
                RSide = mesh.GetBlendShapeIndex(ShapeRSide)
            };
            _meshCache[meshId] = indices;
            return indices;
        }

        private static void BuildBlendShapesOnMesh(Mesh mesh)
        {
            int vCount = mesh.vertexCount;
            Vector3[] verts = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector3[] gluteDelta = new Vector3[vCount];
            Vector3[] dummyN = new Vector3[vCount];
            Vector3[] dummyT = new Vector3[vCount];
            // Точный поиск донорского морфа ягодиц по известным именам в меше тела
            int sourceShape = mesh.GetBlendShapeIndex(MorphGluteSize);
            if (sourceShape < 0)
            {
                sourceShape = mesh.GetBlendShapeIndex(MorphHipSize);
            }
            if (sourceShape >= 0)
            {
                int frame = mesh.GetBlendShapeFrameCount(sourceShape) - 1;
                mesh.GetBlendShapeFrameVertices(sourceShape, frame, gluteDelta, dummyN, dummyT);
            }
            Vector3[] lUp = new Vector3[vCount];
            Vector3[] lSide = new Vector3[vCount];
            Vector3[] rUp = new Vector3[vCount];
            Vector3[] rSide = new Vector3[vCount];
            // Локальные координаты меша персонажа в SWPT: X < 0 (левая сторона или правая в зависимости от рига, разделяем строго по знаку X),
            // Y — высота таза (~0.80 - 1.05м), Z < 0 — задняя полусфера
            for (int i = 0; i < vCount; i++)
            {
                Vector3 v = verts[i];
                float weight = 0f;
                if (sourceShape >= 0)
                {
                    // Используем реальную дельту морфа ягодиц как весовую маску (плавный спад к краям)
                    float mag = gluteDelta[i].magnitude;
                    if (mag > 0.0005f && v.z < 0.02f)
                    {
                        weight = Mathf.Clamp01(mag / 0.025f);
                    }
                }
                else
                {
                    // Запасная гауссова маска вокруг центров ягодиц, если морф не найден
                    Vector3 center = new Vector3(v.x < 0f ? -0.085f : 0.085f, 0.92f, -0.09f);
                    float d = Vector3.Distance(v, center);
                    if (d < 0.14f)
                    {
                        float t = 1f - (d / 0.14f);
                        weight = t * t * (3f - 2f * t);
                    }
                }
                if (weight <= 0.001f) continue;
                // Смещение: вверх (+Y) + лёгкий выступ назад (-Z), и в сторону (+X/-X) + сжатие внутрь (+Z)
                Vector3 upDisp = new Vector3(0f, 0.018f, -0.008f) * weight;
                Vector3 sideDispL = new Vector3(-0.016f, 0.004f, 0.007f) * weight;
                Vector3 sideDispR = new Vector3(0.016f, 0.004f, 0.007f) * weight;
                if (v.x < -0.002f)
                {
                    lUp[i] = upDisp;
                    lSide[i] = sideDispL;
                }
                else if (v.x > 0.002f)
                {
                    rUp[i] = upDisp;
                    rSide[i] = sideDispR;
                }
            }
            Vector3[] zeroNormals = new Vector3[vCount];
            Vector3[] zeroTangents = new Vector3[vCount];
            mesh.AddBlendShapeFrame(ShapeLUpDown, 100f, lUp, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeLSide, 100f, lSide, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeRUpDown, 100f, rUp, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeRSide, 100f, rSide, zeroNormals, zeroTangents);
            string foundName = sourceShape >= 0 ? mesh.GetBlendShapeName(sourceShape) : "NONE (fallback mask)";
            PluginSomatic.Log?.LogInfo(
                $"[ButtockJiggle] Morphs ready on '{mesh.name}': donor='{foundName}' (idx={sourceShape}), " +
                $"new indices=[{mesh.GetBlendShapeIndex(ShapeLUpDown)}, {mesh.GetBlendShapeIndex(ShapeLSide)}, " +
                $"{mesh.GetBlendShapeIndex(ShapeRUpDown)}, {mesh.GetBlendShapeIndex(ShapeRSide)}]"
            );
        }
    }
}