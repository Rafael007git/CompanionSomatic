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

        private const float MaxVerticalDisplacement = 5f;
        private const float MaxBackDisplacement = 3f;
        private const float MaxLateralDisplacement = 4f;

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
            public List<MeshShapeIndices> Renderers = new List<MeshShapeIndices>();

            // Состояние левой и правой ягодиц по двум осям (UpDown, Side)
            public float LPosY, LVelY, LPosX, LVelX;
            public float RPosY, RVelY, RPosX, RVelX;
            public bool IsActive;

            public float PeakWeightL;
            public float PeakWeightR;
            public bool LoggedReadback;
        }

        private static bool _initialized;
        private static readonly Dictionary<int, ButtockOscillator> _oscillators = new Dictionary<int, ButtockOscillator>();
        private static readonly List<int> _inactiveCleanup = new List<int>();

        // Настройки пружины (можно позже вынести в SomaticConfig)
        public static bool EnableButtockSlapJiggle = true;
        public static float Stiffness = 190f;       // Жёсткость упругости (частота колебаний)
        public static float Damping = 7.5f;        // Затухание (время успокоения ~0.55 сек)
        public static float ImpulseScale = 900.0f;  // Амплитуда отклика на шлепок (в единицах веса 0..100)
        public static float MaxWeight = 95f;        // Максимальный вес блендшейпа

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
                if (kvp.Value != null)
                {
                    ResetWeights(kvp.Value);
                }
            }
            _oscillators.Clear();
            _initialized = false;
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
            try
            {
                if (!EnableButtockSlapJiggle || target == null || intensity <= 0.01f) return;
                if (targetZone != "Pelvis" && targetZone != "Thighs") return;

                if (!ClothingStateCache.AreButtocksExposed(target))
                {
                    PluginSomatic.Log?.LogInfo($"[ButtockJiggle][Skip] Buttocks covered for {target.characterName}");
                    return;
                }

                var osc = GetOrCreateOscillator(target);
                if (osc == null || osc.Renderers == null || osc.Renderers.Count == 0)
                {
                    PluginSomatic.Log?.LogInfo(
                        $"[ButtockJiggle][Skip] osc={(osc != null)}, renderers={(osc?.Renderers?.Count ?? 0)}, " +
                        $"body={(target.body != null)}, mesh={(target.body != null && target.body.sharedMesh != null)}"
                    );
                    return;
                }

                bool isLeft = exactSubZone == "LeftPelvis" || exactSubZone == "LeftThigh";
                if (exactSubZone == "Pelvis" && source != null)
                {
                    Vector3 localDelta = osc.Pelvis != null
                        ? osc.Pelvis.InverseTransformPoint(source.transform.position)
                        : Vector3.zero;
                    isLeft = localDelta.x < 0f;
                }

                Transform refBone = osc.Pelvis != null ? osc.Pelvis : target.transform;
                Vector3 dir = impactVelocity.sqrMagnitude > 0.001f ? impactVelocity.normalized : refBone.forward;

                float upDot = Vector3.Dot(dir, refBone.up);
                float rightDot = Vector3.Dot(dir, refBone.right);

                float vY = (0.75f + Mathf.Clamp(upDot, -0.5f, 1.0f) * 0.6f) * intensity * ImpulseScale;
                float outSign = isLeft ? -1f : 1f;
                float vX = (outSign * 0.45f + Mathf.Clamp(rightDot, -1.0f, 1.0f) * 0.75f) * intensity * ImpulseScale;

                if (targetZone == "Thighs")
                {
                    vY *= 0.55f;
                    vX *= 0.55f;
                }

                if (isLeft)
                {
                    osc.LVelY += vY;
                    osc.LVelX += vX;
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
            catch (Exception ex)
            {
                PluginSomatic.Log?.LogError($"[ButtockJiggle] Exception in HandleDetailedImpact: {ex}");
            }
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
                if (osc == null || osc.Character == null || osc.Renderers == null || osc.Renderers.Count == 0)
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

                float curL = Mathf.Max(Mathf.Abs(osc.LPosY), Mathf.Abs(osc.LPosX));
                float curR = Mathf.Max(Mathf.Abs(osc.RPosY), Mathf.Abs(osc.RPosX));
                if (curL > osc.PeakWeightL) osc.PeakWeightL = curL;
                if (curR > osc.PeakWeightR) osc.PeakWeightR = curR;

                float totalEnergy =
                    Mathf.Abs(osc.LPosY) + Mathf.Abs(osc.LVelY) * 0.05f +
                    Mathf.Abs(osc.LPosX) + Mathf.Abs(osc.LVelX) * 0.05f +
                    Mathf.Abs(osc.RPosY) + Mathf.Abs(osc.RVelY) * 0.05f +
                    Mathf.Abs(osc.RPosX) + Mathf.Abs(osc.RVelX) * 0.05f;

                if (totalEnergy < 0.02f)
                {
                    float peakCmL = (Mathf.Min(osc.PeakWeightL, MaxWeight) / 100f) * MaxVerticalDisplacement * 100f;
                    float peakCmR = (Mathf.Min(osc.PeakWeightR, MaxWeight) / 100f) * MaxVerticalDisplacement * 100f;
                    PluginSomatic.Log?.LogInfo(
                        $"[ButtockJiggle] Wave finished on {osc.Character.characterName}: " +
                        $"PeakL={osc.PeakWeightL:F1}% (~{peakCmL:F2} cm), PeakR={osc.PeakWeightR:F1}% (~{peakCmR:F2} cm)"
                    );
                    osc.PeakWeightL = 0f;
                    osc.PeakWeightR = 0f;
                    osc.LoggedReadback = false;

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
            float wLUp = Mathf.Clamp(osc.LPosY, 0f, MaxWeight);
            float wLSide = Mathf.Clamp(osc.LPosX, 0f, MaxWeight);
            float wRUp = Mathf.Clamp(osc.RPosY, 0f, MaxWeight);
            float wRSide = Mathf.Clamp(osc.RPosX, 0f, MaxWeight);

            for (int i = 0; i < osc.Renderers.Count; i++)
            {
                var s = osc.Renderers[i];
                if (s == null || s.Renderer == null) continue;

                s.Renderer.SetBlendShapeWeight(s.LUpDown, wLUp);
                s.Renderer.SetBlendShapeWeight(s.LSide, wLSide);
                s.Renderer.SetBlendShapeWeight(s.RUpDown, wRUp);
                s.Renderer.SetBlendShapeWeight(s.RSide, wRSide);

                if (!osc.LoggedReadback && (wLUp > 5f || wRUp > 5f))
                {
                    osc.LoggedReadback = true;
                    float actualL = s.Renderer.GetBlendShapeWeight(s.LUpDown);
                    float actualR = s.Renderer.GetBlendShapeWeight(s.RUpDown);
                    PluginSomatic.Log?.LogInfo(
                        $"[ButtockJiggle][Readback] smr='{s.Renderer.name}' active={s.Renderer.gameObject.activeInHierarchy} " +
                        $"set=({wLUp:F1}, {wRUp:F1}) -> readback=({actualL:F1}, {actualR:F1})"
                    );
                }
            }
        }

        private static void ResetWeights(ButtockOscillator osc)
        {
            if (osc == null || osc.Renderers == null) return;
            for (int i = 0; i < osc.Renderers.Count; i++)
            {
                var s = osc.Renderers[i];
                if (s == null || s.Renderer == null) continue;
                s.Renderer.SetBlendShapeWeight(s.LUpDown, 0f);
                s.Renderer.SetBlendShapeWeight(s.LSide, 0f);
                s.Renderer.SetBlendShapeWeight(s.RUpDown, 0f);
                s.Renderer.SetBlendShapeWeight(s.RSide, 0f);
            }
            osc.LPosY = osc.LVelY = 0f;
            osc.LPosX = osc.LVelX = 0f;
            osc.RPosY = osc.RVelY = 0f;
            osc.RPosX = osc.RVelX = 0f;
        }

        private static ButtockOscillator GetOrCreateOscillator(CharacterCustomization cc)
        {
            if (cc == null) return null;
            int id = cc.GetInstanceID();

            if (_oscillators.TryGetValue(id, out var existing) && existing != null && existing.Renderers.Count > 0)
            {
                return existing;
            }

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
                Pelvis = pelvis
            };

            var allSmrs = cc.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            for (int i = 0; i < allSmrs.Length; i++)
            {
                var smr = allSmrs[i];
                if (smr == null || smr.sharedMesh == null) continue;
                if (smr.sharedMesh.GetBlendShapeIndex(MorphGluteSize) < 0 &&
                    smr.sharedMesh.GetBlendShapeIndex(MorphHipSize) < 0) continue;

                var shapes = EnsureProceduralShapes(smr);
                if (shapes != null)
                {
                    osc.Renderers.Add(shapes);
                    PluginSomatic.Log?.LogInfo(
                        $"[ButtockJiggle] Attached to active SMR '{smr.name}' on {cc.characterName} (mesh='{smr.sharedMesh.name}', verts={smr.sharedMesh.vertexCount})"
                    );
                }
            }

            if (osc.Renderers.Count == 0) return null;

            _oscillators[id] = osc;
            return osc;
        }

        private static MeshShapeIndices EnsureProceduralShapes(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return null;
            Mesh mesh = smr.sharedMesh;

            int idxLUp = mesh.GetBlendShapeIndex(ShapeLUpDown);
            if (idxLUp < 0)
            {
                BuildBlendShapesOnMesh(smr);
            }

            int lUp = mesh.GetBlendShapeIndex(ShapeLUpDown);
            int lSide = mesh.GetBlendShapeIndex(ShapeLSide);
            int rUp = mesh.GetBlendShapeIndex(ShapeRUpDown);
            int rSide = mesh.GetBlendShapeIndex(ShapeRSide);

            if (lUp < 0 || lSide < 0 || rUp < 0 || rSide < 0) return null;

            return new MeshShapeIndices
            {
                Renderer = smr,
                LUpDown = lUp,
                LSide = lSide,
                RUpDown = rUp,
                RSide = rSide
            };
        }

        private static void BuildBlendShapesOnMesh(SkinnedMeshRenderer smr)
        {
            Mesh mesh = smr.sharedMesh;
            int vCount = mesh.vertexCount;

            // 1. Временно обнуляем веса блендшейпов и запекаем меш текущей позы
            int bsCount = mesh.blendShapeCount;
            float[] savedWeights = new float[bsCount];
            for (int b = 0; b < bsCount; b++)
            {
                savedWeights[b] = smr.GetBlendShapeWeight(b);
                if (savedWeights[b] != 0f) smr.SetBlendShapeWeight(b, 0f);
            }

            Mesh baked = new Mesh();
            smr.BakeMesh(baked);
            Vector3[] posedVerts = baked.vertices;

            for (int b = 0; b < bsCount; b++)
            {
                if (savedWeights[b] != 0f) smr.SetBlendShapeWeight(b, savedWeights[b]);
            }
            UnityEngine.Object.Destroy(baked);

            // 2. Математически возвращаем вершины из текущей позы в идеальную T-позу (Bind Pose)
            // через обратные матрицы скиннинга, не трогая живые кости в сцене
            Vector3[] bindVerts = new Vector3[vCount];
            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = mesh.bindposes;
            BoneWeight[] weights = mesh.boneWeights;

            bool hasSkinData = bones != null && bindposes != null && weights != null &&
                               bones.Length == bindposes.Length && weights.Length == vCount;

            if (hasSkinData)
            {
                Matrix4x4 smrLocalToWorld = smr.transform.localToWorldMatrix;
                Matrix4x4[] skinMatrices = new Matrix4x4[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                {
                    skinMatrices[b] = bones[b] != null
                        ? bones[b].localToWorldMatrix * bindposes[b]
                        : smrLocalToWorld;
                }

                for (int i = 0; i < vCount; i++)
                {
                    BoneWeight bw = weights[i];
                    Matrix4x4 m = new Matrix4x4();
                    if (bw.weight0 > 0f) AccumulateMatrix(ref m, ref skinMatrices[bw.boneIndex0], bw.weight0);
                    if (bw.weight1 > 0f) AccumulateMatrix(ref m, ref skinMatrices[bw.boneIndex1], bw.weight1);
                    if (bw.weight2 > 0f) AccumulateMatrix(ref m, ref skinMatrices[bw.boneIndex2], bw.weight2);
                    if (bw.weight3 > 0f) AccumulateMatrix(ref m, ref skinMatrices[bw.boneIndex3], bw.weight3);

                    Vector3 worldPos = smrLocalToWorld.MultiplyPoint3x4(posedVerts[i]);
                    bindVerts[i] = m.inverse.MultiplyPoint3x4(worldPos);
                }
            }
            else
            {
                bindVerts = posedVerts;
            }

            // 3. Строим строгий локальный базис таза в Bind Pose по реальным костям (pelvis, lThighBend, rThighBend)
            Vector3 pelvisOrigin = Vector3.zero;
            Vector3 axisRight = Vector3.right;
            Vector3 axisUp = Vector3.up;
            Vector3 axisForward = Vector3.forward;

            if (hasSkinData)
            {
                int idxPelvis = -1, idxLThigh = -1, idxRThigh = -1;
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] == null) continue;
                    string bName = bones[b].name;
                    if (bName.EndsWith("pelvis", StringComparison.OrdinalIgnoreCase)) idxPelvis = b;
                    else if (bName.IndexOf("lThighBend", StringComparison.OrdinalIgnoreCase) >= 0) idxLThigh = b;
                    else if (bName.IndexOf("rThighBend", StringComparison.OrdinalIgnoreCase) >= 0) idxRThigh = b;
                }

                if (idxPelvis >= 0)
                {
                    Matrix4x4 pBind = bindposes[idxPelvis].inverse;
                    pelvisOrigin = pBind.MultiplyPoint3x4(Vector3.zero);
                    axisUp = pBind.MultiplyVector(Vector3.up).normalized;
                    axisForward = pBind.MultiplyVector(Vector3.forward).normalized;
                    axisRight = Vector3.Cross(axisUp, axisForward).normalized;

                    if (idxLThigh >= 0 && idxRThigh >= 0)
                    {
                        Vector3 lPos = bindposes[idxLThigh].inverse.MultiplyPoint3x4(Vector3.zero);
                        Vector3 rPos = bindposes[idxRThigh].inverse.MultiplyPoint3x4(Vector3.zero);
                        Vector3 lr = rPos - lPos;
                        if (lr.sqrMagnitude > 0.0001f)
                        {
                            axisRight = lr.normalized;
                            axisForward = Vector3.Cross(axisRight, axisUp).normalized;
                        }
                    }
                }
            }

            // 4. Считываем дельты донорского морфа (Genesis8Female__mine glute size / hip size)
            Vector3[] gluteDelta = new Vector3[vCount];
            Vector3[] dummyN = new Vector3[vCount];
            Vector3[] dummyT = new Vector3[vCount];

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

            int leftVerts = 0;
            int rightVerts = 0;

            Vector3 upDir = new Vector3(0f, MaxVerticalDisplacement, -MaxBackDisplacement);
            Vector3 sideDirL = (-axisRight * MaxLateralDisplacement) + new Vector3(0f, MaxVerticalDisplacement * 0.25f, MaxBackDisplacement * 0.6f);
            Vector3 sideDirR = (axisRight * MaxLateralDisplacement) + new Vector3(0f, MaxVerticalDisplacement * 0.25f, MaxBackDisplacement * 0.6f);

            for (int i = 0; i < vCount; i++)
            {
                Vector3 rel = bindVerts[i] - pelvisOrigin;
                float x = Vector3.Dot(rel, axisRight);

                float weight = 0f;
                if (sourceShape >= 0)
                {
                    float mag = gluteDelta[i].magnitude;
                    if (mag > 0.0005f)
                    {
                        weight = Mathf.Clamp01(mag / 0.025f);
                    }
                }
                else
                {
                    float y = Vector3.Dot(rel, axisUp);
                    float z = rel.z;
                    Vector3 center = new Vector3(x < 0f ? -0.085f : 0.085f, -0.04f, -0.09f);
                    float d = Vector3.Distance(new Vector3(x, y, z), center);
                    if (d < 0.14f)
                    {
                        float t = 1f - (d / 0.14f);
                        weight = t * t * (3f - 2f * t);
                    }
                }

                if (weight <= 0.001f) continue;

                float centerMask = Mathf.SmoothStep(0.004f, 0.028f, Mathf.Abs(x));
                float finalW = weight * centerMask;
                if (finalW <= 0.001f) continue;

                Vector3 upDisp = upDir * finalW;

                if (x < 0f)
                {
                    lUp[i] = upDisp;
                    lSide[i] = sideDirL * finalW;
                    leftVerts++;
                }
                else
                {
                    rUp[i] = upDisp;
                    rSide[i] = sideDirR * finalW;
                    rightVerts++;
                }
            }

            Vector3[] zeroNormals = new Vector3[vCount];
            Vector3[] zeroTangents = new Vector3[vCount];

            // Строго по ОДНОМУ фрейму (100f) на каждый блендшейп — так же, как в первой рабочей версии!
            mesh.AddBlendShapeFrame(ShapeLUpDown, 100f, lUp, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeLSide, 100f, lSide, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeRUpDown, 100f, rUp, zeroNormals, zeroTangents);
            mesh.AddBlendShapeFrame(ShapeRSide, 100f, rSide, zeroNormals, zeroTangents);
            mesh.UploadMeshData(false);

            string foundName = sourceShape >= 0 ? mesh.GetBlendShapeName(sourceShape) : "NONE";
            PluginSomatic.Log?.LogInfo(
                $"[ButtockJiggle] Built 4 single-frame BindPose morphs on '{mesh.name}' (donor='{foundName}', L_verts={leftVerts}, R_verts={rightVerts})."
            );
        }

        private static void AccumulateMatrix(ref Matrix4x4 target, ref Matrix4x4 source, float weight)
        {
            target.m00 += source.m00 * weight; target.m01 += source.m01 * weight; target.m02 += source.m02 * weight; target.m03 += source.m03 * weight;
            target.m10 += source.m10 * weight; target.m11 += source.m11 * weight; target.m12 += source.m12 * weight; target.m13 += source.m13 * weight;
            target.m20 += source.m20 * weight; target.m21 += source.m21 * weight; target.m22 += source.m22 * weight; target.m23 += source.m23 * weight;
            target.m30 += source.m30 * weight; target.m31 += source.m31 * weight; target.m32 += source.m32 * weight; target.m33 += source.m33 * weight;
        }
    }

}
