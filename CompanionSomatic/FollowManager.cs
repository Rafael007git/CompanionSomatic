using CompanionSomatic;
using CompanionSomatic.Patches;
using FurnitureAnimations;
using FurnitureAnimationsMod;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CompanionEmotionsMod
{
    [HarmonyPatch]
    public static class FollowManager
    {
        public static readonly HashSet<Companion> FollowingCompanions = new HashSet<Companion>();

        private const float StopDistance = 2.0f;
        private const float RunStartDistance = 6.0f;
        private const float RunStopDistance = 3.0f;

        private static readonly HashSet<Companion> _runningCompanions = new HashSet<Companion>();
        private static float _repathTimer = 0f;

        public static bool IsFollowing(Companion comp)
        {
            return comp != null && FollowingCompanions.Contains(comp);
        }

        public static bool CanFollow(Companion comp)
        {
            if (comp == null)
                return false;

            ID id = comp.GetComponent<ID>();
            if (id != null && id.isDead)
                return false;

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            if (cc == null || !cc.enabled)
                return false;

            NavMeshAgent agent = comp.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                return false;

            // Если компаньонка взаимодействует с объектом или заблокирована мебелью
            if (cc.interactingObject != null || LoveKinematicBridge.IsFurnitureLocked(cc))
                return false;

            // Если компаньонку несут на руках
            if (comp.transform.parent != null && comp.transform.parent.GetComponentInParent<Player>() != null)
                return false;

            // Проверяем, что персонаж не в позе мебели (PoseControl)
            Animator anim = comp.GetComponent<Animator>();
            if (anim != null && anim.runtimeAnimatorController != null &&
                anim.runtimeAnimatorController.name.Contains("PoseControl"))
                return false;

            return true;
        }

        public static void StartFollowing(Companion comp)
        {
            if (!CanFollow(comp) || Player.code == null) return;

            FollowingCompanions.Add(comp);
            _runningCompanions.Remove(comp);

            CastleWanderTracker tracker = comp.GetComponent<CastleWanderTracker>();
            if (tracker != null)
            {
                tracker.UnfreezePhysics();
            }

            comp.Stop();
            comp.charge = false;
            comp.movingToTarget = Player.code.transform;

            NavMeshAgent agent = comp.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isOnNavMesh)
            {
                agent.stoppingDistance = StopDistance;
                agent.SetDestination(Player.code.transform.position);
            }

            PluginSomatic.Log?.LogInfo($"[FollowManager] {comp.name} теперь следует за игроком.");

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            FloatingBarkManager.PlayExchange(cc, "follow_order", "follow_reply", 0.65f);
        }

        public static void StopFollowing(Companion comp)
        {
            if (comp == null) return;

            FollowingCompanions.Remove(comp);
            _runningCompanions.Remove(comp);

            Animator anim = comp.GetComponent<Animator>();
            if (anim != null)
            {
                anim.speed = 1.0f;
            }

            if (Player.code != null && comp.movingToTarget == Player.code.transform)
            {
                comp.movingToTarget = null;
            }

            comp.Stop();
            PluginSomatic.Log?.LogInfo($"[FollowManager] {comp.name} прекратила следование.");

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            FloatingBarkManager.PlayExchange(cc, "follow_stop_order", "follow_stop_reply", 0.65f);
        }

        public static void ToggleFollow(Companion comp)
        {
            if (IsFollowing(comp))
                StopFollowing(comp);
            else
                StartFollowing(comp);
        }

        public static void RemoveCompanion(Companion comp)
        {
            if (comp == null) return;
            FollowingCompanions.Remove(comp);
            _runningCompanions.Remove(comp);
        }

        public static void ClearAll()
        {
            FollowingCompanions.Clear();
            _runningCompanions.Clear();
        }

        // === HARMONY ПАТЧИ ===

        // 1. Не даём ванильному CS() сбрасывать movingToTarget, когда компаньонка подошла ближе 2 метров
        [HarmonyPatch(typeof(Companion), "CS")]
        [HarmonyPostfix]
        public static void Companion_CS_Postfix(Companion __instance)
        {
            if (!FollowingCompanions.Contains(__instance)) return;

            if (__instance == null || Player.code == null || !CanFollow(__instance))
            {
                StopFollowing(__instance);
                return;
            }

            if (__instance.movingToTarget != Player.code.transform)
            {
                __instance.movingToTarget = Player.code.transform;
                __instance.charge = false;
            }
        }

        // 2. В замке (LocationType.home): перехватываем LateUpdate при беге, чтобы ванильный код не сбрасывал Move в 0.5f
        [HarmonyPatch(typeof(Companion), "LateUpdate")]
        [HarmonyPrefix]
        public static bool Companion_LateUpdate_Prefix(Companion __instance)
        {
            if (!FollowingCompanions.Contains(__instance)) return true;

            if (__instance == null || Player.code == null || Global.code == null || Global.code.onGUI)
                return true;

            if (Global.code.curlocation == null || Global.code.curlocation.locationType != LocationType.home)
                return true;

            NavMeshAgent agent = __instance.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                return true;

            if (__instance.movingToTarget != Player.code.transform)
            {
                __instance.movingToTarget = Player.code.transform;
                __instance.charge = false;
            }

            agent.stoppingDistance = StopDistance;

            float dist = Vector3.Distance(__instance.transform.position, Player.code.transform.position);

            // Обновляем точку назначения к игроку
            _repathTimer -= Time.deltaTime;
            if (_repathTimer <= 0f)
            {
                _repathTimer = 0.25f;
                if (dist > StopDistance)
                {
                    agent.isStopped = false;
                    agent.SetDestination(Player.code.transform.position);
                }
            }

            bool isRunning = _runningCompanions.Contains(__instance);

            if (!isRunning && dist >= RunStartDistance)
            {
                isRunning = true;
                _runningCompanions.Add(__instance);
            }
            else if (isRunning && dist <= RunStopDistance)
            {
                isRunning = false;
                _runningCompanions.Remove(__instance);
            }

            Animator anim = __instance.GetComponent<Animator>();
            ID id = __instance.GetComponent<ID>();
            float baseSpeed = (id != null && id.speed > 0f) ? id.speed : 3.5f;

            if (isRunning && agent.hasPath && dist > StopDistance)
            {
                agent.speed = baseSpeed * 1.3f;
                if (anim != null) anim.speed = 1.15f;

                ThirdPersonCharacter tpc = __instance.GetComponent<ThirdPersonCharacter>();
                if (tpc != null)
                {
                    tpc.Move(agent.desiredVelocity.normalized, false, false);
                }

                // Блокируем ванильный LateUpdate(), чтобы он не перезаписал Move(... * 0.5f)!
                return false;
            }
            else
            {
                agent.speed = baseSpeed * 0.5f;
                if (anim != null) anim.speed = 1.0f;
                return true; // В режиме шага отдаём управление стандартному LateUpdate()
            }
        }

    }
}
