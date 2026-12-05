using System.Collections.Generic;
using UnityEngine;

namespace CompanionSomatic
{
    public class FaceExpressions
    {
        private struct ExpressionBinding
        {
            public SkinnedMeshRenderer BodyRenderer;
            public int BodyIndex;
            public SkinnedMeshRenderer EyelashRenderer;
            public int EyelashIndex;
        }

        private SkinnedMeshRenderer _bodyRenderer;
        private SkinnedMeshRenderer _eyelashRenderer;
        private readonly Dictionary<string, ExpressionBinding> _bindings = new Dictionary<string, ExpressionBinding>();

        // Константы всех доступных лицевых выражений в SWPT
        public const string Ashamed = "head__eCTRL_i3DMHAshamed";
        public const string Loving = "head__eCTRL_i3DMHLoving";
        public const string Pleasure = "head__IG UE Pleasure";
        public const string Judgemental = "head__IG UE Judgemental";
        public const string Hopeless = "head__IG UE Hopeless";
        public const string Annoyed = "head__IG UE Annoyed";
        public const string SubtleSmile = "head__Z SB Subtle Smile Squint";
        public const string CheekyGrin = "head__Z KNO Cheeky Grin";
        public const string ModelStare = "head__Z KNO Model Stare";
        public const string Sweet = "head__Z FL Sweet";
        public const string Pain = "head__Z HAI Pain";
        public const string InPain = "head__Z HAW In Pain G8F";
        public const string AgonizingPain = "head__Z HAW Agonizing Pain G8F";
        public const string EyesClosed = "head__eCTRLEyesClosed";
        public const string EyesClosedL = "head__eCTRLEyesClosedL";
        public const string EyesClosedR = "head__eCTRLEyesClosedR";

        // Белый список морфов, попадающих в словарь _bindings (закомментируй ненужные)
        private static readonly string[] AllowedExpressions = new[]
        {
            Ashamed,
            Loving,
            Pleasure,
            SubtleSmile,
            Sweet,
            EyesClosed,
            Pain,
            InPain,
            AgonizingPain,
            CheekyGrin,
            ModelStare,
            Judgemental,
            Hopeless,
            Annoyed,
            // EyesClosedL,
            // EyesClosedR,
        };

        public void Initialize(CharacterCustomization customization)
        {
            _bindings.Clear();
            _bodyRenderer = null;
            _eyelashRenderer = null;

            if (customization == null || customization.body == null || customization.body.sharedMesh == null)
                return;

            _bodyRenderer = customization.body;
            Mesh bodyMesh = _bodyRenderer.sharedMesh;

            _eyelashRenderer = customization.eyelash;
            if (_eyelashRenderer == null)
            {
                foreach (var smr in customization.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr != null && smr != _bodyRenderer && smr.sharedMesh != null &&
                        smr.name.IndexOf("Eyelash", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _eyelashRenderer = smr;
                        break;
                    }
                }
            }

            Dictionary<string, int> eyelashBySuffix = null;
            if (_eyelashRenderer != null && _eyelashRenderer.sharedMesh != null)
            {
                Mesh eyelashMesh = _eyelashRenderer.sharedMesh;
                eyelashBySuffix = new Dictionary<string, int>(eyelashMesh.blendShapeCount);
                for (int i = 0; i < eyelashMesh.blendShapeCount; i++)
                {
                    string rawName = eyelashMesh.GetBlendShapeName(i);
                    string suffix = ExtractSuffix(rawName);
                    if (!eyelashBySuffix.ContainsKey(suffix))
                    {
                        eyelashBySuffix[suffix] = i;
                    }
                }
            }

            foreach (string exprName in AllowedExpressions)
            {
                int bodyIdx = bodyMesh.GetBlendShapeIndex(exprName);
                int eyelashIdx = -1;
                if (eyelashBySuffix != null && eyelashBySuffix.TryGetValue(ExtractSuffix(exprName), out int foundIdx))
                {
                    eyelashIdx = foundIdx;
                }

                if (bodyIdx >= 0 || eyelashIdx >= 0)
                {
                    _bindings[exprName] = new ExpressionBinding
                    {
                        BodyRenderer = _bodyRenderer,
                        BodyIndex = bodyIdx,
                        EyelashRenderer = _eyelashRenderer,
                        EyelashIndex = eyelashIdx
                    };
                }
            }
        }

        private static string ExtractSuffix(string blendShapeName)
        {
            if (string.IsNullOrEmpty(blendShapeName)) return string.Empty;
            int sep = blendShapeName.IndexOf("__");
            return sep >= 0 ? blendShapeName.Substring(sep + 2) : blendShapeName;
        }

        public void UpdateExpressions(float embarrassment, float arousal, float pain = 0f, bool isSpeakingOrMoaning = false)
        {
            if (_bodyRenderer == null) return;

            if (_debugPresetIndex >= 0 && _debugPresetIndex < CompiledPresets.Length)
            {
                ResetAll();
                var preset = CompiledPresets[_debugPresetIndex];
                foreach (var layer in preset.Layers)
                {
                    SetWeight(layer.Shape, layer.Weight * _debugIntensity);
                }
                return;
            }

            // Боль временно подавляет улыбку и влюблённость
            float painSuppression = 1f - Mathf.Clamp01(pain / 30f);

            SetWeight(Ashamed, Mathf.Clamp(embarrassment * 0.8f, 0f, 80f));

            float smileFactor = Mathf.Sin(Mathf.Clamp01(arousal / 75f) * Mathf.PI) * painSuppression;
            SetWeight(SubtleSmile, smileFactor * 40f);
            SetWeight(Sweet, smileFactor * 30f);

            float lovingNorm = Mathf.InverseLerp(30f, 80f, arousal) * painSuppression;
            SetWeight(Loving, lovingNorm * 50f);

            float pleasureNorm = Mathf.InverseLerp(25f, 100f, arousal) * painSuppression;
            float maxPleasure = isSpeakingOrMoaning ? 55f : 80f;
            SetWeight(Pleasure, pleasureNorm * maxPleasure);

            // Гримаса боли (от лёгкой к сильной)
            SetWeight(Pain, Mathf.Sin(Mathf.Clamp01(pain / 65f) * Mathf.PI) * 75f);
            SetWeight(InPain, Mathf.InverseLerp(35f, 95f, pain) * 75f);
            SetWeight(AgonizingPain, Mathf.InverseLerp(65f, 100f, pain) * 60f);

            // Прикрытие век от высокого Arousal или от боли
            float arousalEyes = Mathf.InverseLerp(70f, 100f, arousal) * 65f;
            float painEyes = Mathf.InverseLerp(15f, 85f, pain) * 75f;
            SetWeight(EyesClosed, Mathf.Max(arousalEyes, painEyes));
        }

        public void SetWeight(string shapeName, float weight)
        {
            if (_bindings.TryGetValue(shapeName, out var binding))
            {
                float clamped = Mathf.Clamp(weight, 0f, 100f);
                if (binding.BodyRenderer != null && binding.BodyIndex >= 0)
                {
                    binding.BodyRenderer.SetBlendShapeWeight(binding.BodyIndex, clamped);
                }
                if (binding.EyelashRenderer != null && binding.EyelashIndex >= 0)
                {
                    binding.EyelashRenderer.SetBlendShapeWeight(binding.EyelashIndex, clamped);
                }
            }
        }

        public void ResetAll()
        {
            foreach (var kvp in _bindings)
            {
                var binding = kvp.Value;
                if (binding.BodyRenderer != null && binding.BodyIndex >= 0)
                {
                    binding.BodyRenderer.SetBlendShapeWeight(binding.BodyIndex, 0f);
                }
                if (binding.EyelashRenderer != null && binding.EyelashIndex >= 0)
                {
                    binding.EyelashRenderer.SetBlendShapeWeight(binding.EyelashIndex, 0f);
                }
            }
        }

        private struct CompositePreset
        {
            public string Name;
            public (string Shape, float Weight)[] Layers;

            public CompositePreset(string name, params (string Shape, float Weight)[] layers)
            {
                Name = name;
                Layers = layers;
            }
        }

        private static int _debugPresetIndex = -1; // -1 = обычный автоматический режим
        private static float _debugIntensity = 1.0f; // Множитель силы (0.2 .. 1.5)

        // Наши скомпилированные выражения лица для тестов и тонкой настройки весов
        private static readonly CompositePreset[] CompiledPresets = new[]
        {
            // Alt + 1: Смущение (ENF)
            new CompositePreset("1. Embarrassed (ENF)",
                (Ashamed, 80f)),

            // Alt + 2: Начальное возбуждение (мягкая улыбка + нежность)
            new CompositePreset("2. Soft Arousal (Smile + Sweet)",
                (SubtleSmile, 40f),
                (Sweet, 30f)),

            // Alt + 3: Среднее возбуждение (влюблённость + лёгкое удовольствие)
            new CompositePreset("3. Mid Arousal (Loving + Pleasure)",
                (Loving, 50f),
                (Pleasure, 40f)),

            // Alt + 4: Высокое возбуждение / Пик (удовольствие + влюблённость + прикрытые веки)
            new CompositePreset("4. High Arousal / Peak (Pleasure + Loving + EyesClosed)",
                (Pleasure, 75f),
                (Loving, 40f),
                (EyesClosed, 25f)),

            // Alt + 5: Смущение + удовольствие (конфликт эмоций при ласках)
            new CompositePreset("5. Shy Pleasure (Ashamed + Pleasure + EyesClosed)",
                (Ashamed, 50f),
                (Pleasure, 45f),
                (EyesClosed, 20f)),

            // Alt + 6: Лёгкая боль / резкий импульс
            new CompositePreset("6. Sharp Impulse / Light Pain",
                (Pain, 50f),
                (EyesClosed, 20f)),

            // Alt + 7: Сильная боль / агония
            new CompositePreset("7. Heavy Pain / Agony",
                (InPain, 60f),
                (AgonizingPain, 45f),
                (EyesClosed, 25f))
        };

        /// <summary>
        /// Вызывай в Plugin.Update():
        /// Alt + 1..7 — включить скомпилированный пресет мимики
        /// Alt + ] / [ — листать пресеты по кругу
        /// Alt + Up / Down — изменить общую интенсивность (масштаб весов)
        /// Alt + 0 — вернуть автоматический режим мода
        /// </summary>
        public static void HandleDebugInput()
        {
            bool modHeld = Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.LeftAlt);
            if (!modHeld) return;

            int prevIndex = _debugPresetIndex;
            float prevIntensity = _debugIntensity;

            if (Input.GetKeyDown(KeyCode.Alpha0))
            {
                _debugPresetIndex = -1;
            }
            else if (Input.GetKeyDown(KeyCode.RightBracket))
            {
                _debugPresetIndex++;
                if (_debugPresetIndex >= CompiledPresets.Length) _debugPresetIndex = -1;
            }
            else if (Input.GetKeyDown(KeyCode.LeftBracket))
            {
                _debugPresetIndex--;
                if (_debugPresetIndex < -1) _debugPresetIndex = CompiledPresets.Length - 1;
            }
            else
            {
                for (int i = 0; i < CompiledPresets.Length && i < 9; i++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    {
                        _debugPresetIndex = i;
                        break;
                    }
                }
            }

            if (_debugPresetIndex >= 0)
            {
                if (Input.GetKeyDown(KeyCode.UpArrow))
                    _debugIntensity = Mathf.Clamp(_debugIntensity + 0.15f, 0.2f, 1.5f);
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                    _debugIntensity = Mathf.Clamp(_debugIntensity - 0.15f, 0.2f, 1.5f);
            }

            if (_debugPresetIndex != prevIndex || !Mathf.Approximately(_debugIntensity, prevIntensity))
            {
                if (_debugPresetIndex < 0)
                {
                    PluginSomatic.Log?.LogInfo("[FaceDebug] Auto expression mode restored.");
                }
                else
                {
                    var p = CompiledPresets[_debugPresetIndex];
                    PluginSomatic.Log?.LogInfo($"[FaceDebug] Preset: {p.Name} (intensity x{_debugIntensity:F2})");
                }
            }
        }

    }
}
