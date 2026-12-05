using FurnitureAnimations;
using System.Collections.Generic;
using UnityEngine;

namespace CompanionSomatic
{
    public enum PhysicalInteractionType
    {
        None = 0,
        MutualKiss,       // Mouth <-> Mouth
        OralToVagina,     // Mouth -> Vagina / Clitoris
        OralToBreast,     // Mouth -> Pectorals
        HandToMouth,      // Hands -> Mouth
        HandToBreast,     // Hands -> Pectorals
        HandToGroin,      // Hands -> Vagina / Clitoris / Pelvis
        HandToThigh,      // Hands -> Thighs
        PelvicContact,    // Clitoris / Pelvis <-> Clitoris / Pelvis
        FootStimulation   // Feet -> Vagina / Pelvis / Pectorals
    }

    public class InteractionRule
    {
        public PhysicalInteractionType Type;
        public string SourceZone;
        public string TargetZone;
        public float EnterRadius;
        public float ExitRadius;
        public int Priority;
        public float ArousalGainPerSec;
        public float EmbarrassmentGainPerSec;
        public float MotionArousalMultiplier = 3.0f;
        public float MotionEmbarrassmentMultiplier = 1.2f;
    }

    public class ImpactRule
    {
        public string SourceZone;
        public string TargetZone;
        public float PainMultiplier = 1.0f;       // Множитель базовой силы удара
        public float EmbarrassmentFactor = 0.35f; // Доля боли, переходящая в смущение
        public float ArousalGain = 2.5f;          // Прибавка Arousal при полном ударе (intensity = 1)
        public float BlushGain = 0f;              // Задел под покраснение зоны (BodyBlush)
    }

    public static class LoveInteractionInterpreter
    {
        private class ActiveContactState
        {
            public PhysicalInteractionType Type;
            public bool IsEngaged;
            public float EngagedDuration;
            public bool WasMoving;
        }

        private struct PendingImpact
        {
            public CharacterCustomization Source;
            public string SourceZone;
            public CharacterCustomization Target;
            public ImpactRule Rule;
            public float RawIntensity;
            public float EffectiveStrength;
            public float ExpireTime;
        }

        private static readonly Dictionary<string, InteractionRule> _rules = new Dictionary<string, InteractionRule>();
        private static readonly Dictionary<string, ActiveContactState> _activeContacts = new Dictionary<string, ActiveContactState>();

        private static readonly Dictionary<string, ImpactRule> _impactRules = new Dictionary<string, ImpactRule>();
        private static readonly Dictionary<int, PendingImpact> _pendingImpacts = new Dictionary<int, PendingImpact>();
        private static readonly List<int> _flushedTargetIds = new List<int>();

        private const float CaressSpeedThreshold = 0.035f; // 3.5 см/сек — порог нежного скольжения/движения

        public static void Initialize()
        {
            RegisterDefaultRules();
            RegisterDefaultImpactRules();

            LoveKinematicBridge.OnProximitySample -= HandleProximitySample;
            LoveKinematicBridge.OnProximitySample += HandleProximitySample;

            LoveKinematicBridge.OnImpactSample -= HandleImpactSample;
            LoveKinematicBridge.OnImpactSample += HandleImpactSample;

            PluginSomatic.Log?.LogInfo("[LoveInterpreter] Subscribed to LoveKinematicBridge (Proximity + Impact).");
        }

        private static void RegisterDefaultRules()
        {
            _rules.Clear();

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.MutualKiss,
                SourceZone = "Mouth",
                TargetZone = "Mouth",
                EnterRadius = 0.10f,
                ExitRadius = 0.15f,
                Priority = 98,
                ArousalGainPerSec = 2.0f,
                EmbarrassmentGainPerSec = 1.5f,
                MotionArousalMultiplier = 2.5f,
                MotionEmbarrassmentMultiplier = 1.1f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.OralToVagina,
                SourceZone = "Mouth",
                TargetZone = "Vagina",
                EnterRadius = 0.12f,
                ExitRadius = 0.19f,
                Priority = 95,
                ArousalGainPerSec = 4.0f,
                EmbarrassmentGainPerSec = 4.0f,
                MotionArousalMultiplier = 3.0f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.OralToBreast,
                SourceZone = "Mouth",
                TargetZone = "Pectorals",
                EnterRadius = 0.18f,
                ExitRadius = 0.23f,
                Priority = 85,
                ArousalGainPerSec = 3.0f,
                EmbarrassmentGainPerSec = 3.0f,
                MotionArousalMultiplier = 3.0f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.PelvicContact,
                SourceZone = "Clitoris",
                TargetZone = "Vagina",
                EnterRadius = 0.10f,
                ExitRadius = 0.15f,
                Priority = 97,
                ArousalGainPerSec = 5.0f,
                EmbarrassmentGainPerSec = 4.0f,
                MotionArousalMultiplier = 3.0f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.HandToMouth,
                SourceZone = "Hands",
                TargetZone = "Mouth",
                EnterRadius = 0.14f,
                ExitRadius = 0.19f,
                Priority = 65,
                ArousalGainPerSec = 1.5f,
                EmbarrassmentGainPerSec = 2.0f,
                MotionArousalMultiplier = 2.2f,
                MotionEmbarrassmentMultiplier = 1.1f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.HandToBreast,
                SourceZone = "Hands",
                TargetZone = "Pectorals",
                EnterRadius = 0.25f,
                ExitRadius = 0.30f,
                Priority = 70,
                ArousalGainPerSec = 2.0f,
                EmbarrassmentGainPerSec = 2.5f,
                MotionArousalMultiplier = 3.0f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

            // Дистанция до Thighs приведена к поверхности кожи (-0.08м)
            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.HandToThigh,
                SourceZone = "Hands",
                TargetZone = "Thighs",
                EnterRadius = 0.12f,
                ExitRadius = 0.17f,
                Priority = 60,
                ArousalGainPerSec = 1.5f,
                EmbarrassmentGainPerSec = 2.0f,
                MotionArousalMultiplier = 2.5f,
                MotionEmbarrassmentMultiplier = 1.1f
            });

            // Дистанция до Pelvis приведена к поверхности кожи (-0.095м, две полусферы ягодиц)
            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.HandToGroin,
                SourceZone = "Hands",
                TargetZone = "Pelvis",
                EnterRadius = 0.15f,
                ExitRadius = 0.23f,
                Priority = 75,
                ArousalGainPerSec = 2.2f,
                EmbarrassmentGainPerSec = 3.0f,
                MotionArousalMultiplier = 2.8f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

            AddRule(new InteractionRule
            {
                Type = PhysicalInteractionType.HandToGroin,
                SourceZone = "Hands",
                TargetZone = "Clitoris",
                EnterRadius = 0.08f,
                ExitRadius = 0.12f,
                Priority = 92,
                ArousalGainPerSec = 4.5f,
                EmbarrassmentGainPerSec = 4.0f,
                MotionArousalMultiplier = 3.2f,
                MotionEmbarrassmentMultiplier = 1.2f
            });

        }

        private static void RegisterDefaultImpactRules()
        {
            _impactRules.Clear();

            AddImpactRule(new ImpactRule
            {
                SourceZone = "Hands",
                TargetZone = "Pelvis",
                PainMultiplier = 0.8f,
                EmbarrassmentFactor = 0.30f,
                ArousalGain = 2.5f,
                BlushGain = 22f
            });

            AddImpactRule(new ImpactRule
            {
                SourceZone = "Hands",
                TargetZone = "Pectorals",
                PainMultiplier = 1.2f,
                EmbarrassmentFactor = 0.40f,
                ArousalGain = 0.6f,
                BlushGain = 25f
            });

            AddImpactRule(new ImpactRule
            {
                SourceZone = "Hands",
                TargetZone = "Thighs",
                PainMultiplier = 0.9f,
                EmbarrassmentFactor = 0.25f,
                ArousalGain = 0.8f,
                BlushGain = 15f
            });

            AddImpactRule(new ImpactRule
            {
                SourceZone = "Hands",
                TargetZone = "Mouth",
                PainMultiplier = 1.1f,
                EmbarrassmentFactor = 0.45f,
                ArousalGain = 0.1f,
                BlushGain = 0f
            });
        }

        private static void AddRule(InteractionRule rule)
        {
            _rules[$"{rule.SourceZone}->{rule.TargetZone}"] = rule;
        }

        private static void AddImpactRule(ImpactRule rule)
        {
            _impactRules[$"{rule.SourceZone}->{rule.TargetZone}"] = rule;
        }

        private static void HandleProximitySample(
            CharacterCustomization source,
            string sourceZone,
            CharacterCustomization target,
            string targetZone,
            float distance,
            float relativeSpeed)
        {
            if (source == null || target == null) return;
            string normalizedSrc = (sourceZone == "LeftHand" || sourceZone == "RightHand") ? "Hands" : sourceZone;
            string normalizedTgt = (targetZone == "LeftThigh" || targetZone == "RightThigh") ? "Thighs" :
            (targetZone == "LeftPectoral" || targetZone == "RightPectoral") ? "Pectorals" : targetZone;
            string ruleKey = $"{normalizedSrc}->{normalizedTgt}";
            if (!_rules.TryGetValue(ruleKey, out var rule)) return;
            string pairKey = $"{source.GetInstanceID()}{sourceZone}{target.GetInstanceID()}_{targetZone}";
            if (!_activeContacts.TryGetValue(pairKey, out var state))
            {
                state = new ActiveContactState { Type = rule.Type };
                _activeContacts[pairKey] = state;
            }
            if (!state.IsEngaged && distance <= rule.EnterRadius)
            {
                state.IsEngaged = true;
                state.EngagedDuration = 0f;
                state.WasMoving = false;
                PluginSomatic.Log?.LogInfo($"[LoveInterpreter] START {rule.Type} ({ruleKey}): {source.characterName} -> {target.characterName} (dist={distance:F3}m)");
            }
            else if (state.IsEngaged && distance > rule.ExitRadius)
            {
                state.IsEngaged = false;
                state.WasMoving = false;
                PluginSomatic.Log?.LogInfo($"[LoveInterpreter] END {rule.Type} ({ruleKey}): {source.characterName} -> {target.characterName} (duration={state.EngagedDuration:F1}s)");
                return;
            }
            if (!state.IsEngaged) return;
            const float dt = 0.05f;
            state.EngagedDuration += dt;
            bool isMoving = relativeSpeed > CaressSpeedThreshold;
            if (isMoving && !state.WasMoving)
            {
                PluginSomatic.Log?.LogInfo($"[LoveInterpreter] CARESS/MOTION {rule.Type}: {source.characterName} -> {target.characterName} (speed={relativeSpeed:F2}m/s)");
            }
            state.WasMoving = isMoving;
            float arousalMult = isMoving ? rule.MotionArousalMultiplier : 1.0f;
            float embMult = isMoving ? rule.MotionEmbarrassmentMultiplier : 1.0f;
            ApplyEmotionalDelta(
            target,
            rule.ArousalGainPerSec * arousalMult * dt,
            rule.EmbarrassmentGainPerSec * embMult * dt
            );
        }
        private static void HandleImpactSample(
        CharacterCustomization source,
        string sourceZone,
        CharacterCustomization target,
        string targetZone,
        float intensity)
        {
            if (target == null || intensity <= 0.01f) return;
            string normalizedSrc = (sourceZone == "LeftHand" || sourceZone == "RightHand") ? "Hands" : sourceZone;
            string ruleKey = $"{normalizedSrc}->{targetZone}";
            if (!_impactRules.TryGetValue(ruleKey, out var rule))
                return;
            float effectiveStrength = intensity * rule.PainMultiplier;
            int targetId = target.GetInstanceID();
            if (_pendingImpacts.TryGetValue(targetId, out var existing))
            {
                if (effectiveStrength > existing.EffectiveStrength)
                {
                    existing.Source = source;
                    existing.SourceZone = sourceZone;
                    existing.Rule = rule;
                    existing.RawIntensity = intensity;
                    existing.EffectiveStrength = effectiveStrength;
                    _pendingImpacts[targetId] = existing;
                }
            }
            else
            {
                _pendingImpacts[targetId] = new PendingImpact
                {
                    Source = source,
                    SourceZone = sourceZone,
                    Target = target,
                    Rule = rule,
                    RawIntensity = intensity,
                    EffectiveStrength = effectiveStrength,
                    ExpireTime = Time.time + 0.045f
                };
            }
        }
        public static void FlushPendingImpacts()
        {
            if (_pendingImpacts.Count == 0) return;
            float now = Time.time;
            _flushedTargetIds.Clear();
            foreach (var kvp in _pendingImpacts)
            {
                var pending = kvp.Value;
                if (now < pending.ExpireTime) continue;
                _flushedTargetIds.Add(kvp.Key);
                if (pending.Target == null) continue;
                var controller = pending.Target.GetComponent<CompanionEmotionController>();
                if (controller == null) continue;
                float clampedStrength = Mathf.Clamp01(pending.EffectiveStrength);
                PluginSomatic.Log?.LogInfo(
                $"[LoveInterpreter] IMPACT (MAX/TICK) {pending.Source?.characterName} ({pending.SourceZone}) -> " +
                $"{pending.Target.characterName} ({pending.Rule.TargetZone}) | raw={pending.RawIntensity:F2} | final={clampedStrength:F2}"
                );
                controller.ApplyPainImpulse(clampedStrength, pending.Rule);
            }
            for (int i = 0; i < _flushedTargetIds.Count; i++)
                _pendingImpacts.Remove(_flushedTargetIds[i]);
        }
        private static void ApplyEmotionalDelta(CharacterCustomization target, float dArousal, float dEmbarrassment)
        {
            if (target == null) return;
            var controller = target.GetComponent<CompanionEmotionController>();
            if (controller != null)
            {
                controller.AddArousal(dArousal);
                controller.AddEmbarrassmentImpulse(dEmbarrassment);
            }
        }
    }
}