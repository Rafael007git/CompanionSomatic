using CompanionSomatic;
using CompanionSomatic.Patches;
using FurnitureAnimations;
using FurnitureAnimationsMod;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CompanionSomatic
{
    [HarmonyPatch]
    public static class FollowManager
    {
        public static readonly HashSet<Companion> FollowingCompanions = new HashSet<Companion>();
        public static readonly HashSet<Companion> CallingCompanions = new HashSet<Companion>();

        public const float CallMinDistance = 7.0f;
        private const float StopDistance = 2.0f;
        private const float ArriveDistance = 2.5f;
        private const float RunStartDistance = 3.5f;
        private const float RunStopDistance = 2.5f;

        // Константы защиты от застревания (Unstuck)
        private const float StuckTimeThreshold = 1.5f;
        private const float StuckMinMoveDistance = 0.85f;
        private const float StuckHopStep = 2.5f;

        private class StuckTrackData
        {
            public Vector3 LastCheckPos;
            public float Timer;
            public int ConsecutiveHops;
        }

        private static readonly Dictionary<Companion, StuckTrackData> _stuckData = new Dictionary<Companion, StuckTrackData>();

        private static readonly HashSet<Companion> _runningCompanions = new HashSet<Companion>();
        private static float _repathTimer = 0f;

        public static bool IsFollowing(Companion comp)
        {
            return comp != null && FollowingCompanions.Contains(comp);
        }

        public static bool IsCalling(Companion comp)
        {
            return comp != null && CallingCompanions.Contains(comp);
        }

        private static bool IsBusyOrOnFurniture(Companion comp, CharacterCustomization cc)
        {
            if (cc == null) return true;

            // Занята объектом или заблокирована мебелью
            if (cc.interactingObject != null || LoveKinematicBridge.IsFurnitureLocked(cc))
                return true;

            // На руках у игрока
            if (comp.transform.parent != null && comp.transform.parent.GetComponentInParent<Player>() != null)
                return true;

            // В позе мебели (PoseControl)
            Animator anim = comp.GetComponent<Animator>();
            if (anim != null && anim.runtimeAnimatorController != null &&
                anim.runtimeAnimatorController.name.Contains("PoseControl"))
                return true;

            return false;
        }

        public static bool CanFollow(Companion comp)
        {
            if (comp == null) return false;

            ID id = comp.GetComponent<ID>();
            if (id != null && id.isDead) return false;

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            if (cc == null || !cc.enabled || !comp.gameObject.activeInHierarchy) return false;

            NavMeshAgent agent = comp.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) return false;

            return !IsBusyOrOnFurniture(comp, cc);
        }

        public static bool CanCall(Companion comp)
        {
            if (comp == null || Player.code == null) return false;

            ID id = comp.GetComponent<ID>();
            if (id != null && id.isDead) return false;

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            if (cc == null) return false;

            // Если компаньонка не активна на локации — её можно призвать (заспавнить у входа)
            if (!comp.gameObject.activeInHierarchy)
                return true;

            // Если уже на локации: пропускаем тех, кто на мебели или ближе CallMinDistance (7м)
            if (!cc.enabled || IsBusyOrOnFurniture(comp, cc))
                return false;

            float dist = Vector3.Distance(comp.transform.position, Player.code.transform.position);
            return dist >= CallMinDistance;
        }

        public static bool HasAnyCallableCompanion()
        {
            if (Global.code == null || Global.code.companions == null || Global.code.companions.items == null)
                return false;

            for (int i = 0; i < Global.code.companions.items.Count; i++)
            {
                Transform t = Global.code.companions.items[i];
                if (t == null) continue;

                Companion comp = t.GetComponent<Companion>();
                if (CanCall(comp))
                    return true;
            }

            return false;
        }

        public static void CallCompanion(Companion comp)
        {
            if (!CanCall(comp) || Player.code == null) return;

            NavMeshAgent agent = comp.GetComponent<NavMeshAgent>();
            bool wasAlreadyActive = comp.gameObject.activeInHierarchy;
            bool canReachPlayerOnFoot = false;

            // Проверяем: активна ли она и есть ли полноценный путь по текущему NavMesh до игрока
            if (wasAlreadyActive && agent != null && agent.enabled && agent.isOnNavMesh)
            {
                NavMeshPath testPath = new NavMeshPath();
                if (NavMesh.CalculatePath(comp.transform.position, Player.code.transform.position, NavMesh.AllAreas, testPath) &&
                    testPath.status == NavMeshPathStatus.PathComplete)
                {
                    canReachPlayerOnFoot = true;
                }
            }

            // Если компаньонки нет на локации ИЛИ она осталась в другой комнате (пути нет) — спавним у входа (Scene.code.spawnPoint)
            if (!canReachPlayerOnFoot)
            {
                if (agent != null) agent.enabled = false;

                Vector3 playerPos = Player.code.transform.position;
                Vector3 targetSpawnPos = playerPos - Player.code.transform.forward * 8f;
                Quaternion targetSpawnRot = Player.code.transform.rotation;
                string spawnSource = "BehindPlayer";

                // 1. Главный приоритет: точная точка входа игрока в текущую локацию (если она в пределах 120м)
                if (_hasLocationEntry && Vector3.Distance(_locationEntryPos, playerPos) <= 120f)
                {
                    targetSpawnPos = _locationEntryPos;
                    targetSpawnRot = _locationEntryRot;
                    spawnSource = "LocationEntryPos";
                }
                // 2. Запасной вариант: домашние спавнеры компаньонок текущей сцены
                else if (Scene.code != null && Scene.code.companionSpawners != null &&
                         Scene.code.companionSpawners.items != null && Scene.code.companionSpawners.items.Count > 0 &&
                         Scene.code.companionSpawners.items[0] != null)
                {
                    targetSpawnPos = Scene.code.companionSpawners.items[0].position;
                    targetSpawnRot = Scene.code.companionSpawners.items[0].rotation;
                    spawnSource = "Scene.code.companionSpawners[0]";
                }

                // Привязываем точку спавна к ближайшей поверхности NavMesh
                if (NavMesh.SamplePosition(targetSpawnPos, out NavMeshHit hit, 15f, NavMesh.AllAreas))
                {
                    targetSpawnPos = hit.position;
                }
                else if (NavMesh.SamplePosition(playerPos, out NavMeshHit fallbackHit, 10f, NavMesh.AllAreas))
                {
                    targetSpawnPos = fallbackHit.position;
                    spawnSource += " (fallback near player)";
                }

                comp.transform.position = targetSpawnPos;
                comp.transform.rotation = targetSpawnRot;
                comp.gameObject.SetActive(true);

                if (agent != null)
                {
                    agent.enabled = true;
                    agent.Warp(targetSpawnPos);
                }

                PluginSomatic.Log?.LogInfo($"[FollowManager] {comp.name} spawned at {spawnSource} ({targetSpawnPos}), dist to player: {Vector3.Distance(targetSpawnPos, playerPos):F1}m");
            }

            FollowingCompanions.Remove(comp);
            CallingCompanions.Add(comp);
            _runningCompanions.Add(comp);

            CastleWanderTracker tracker = comp.GetComponent<CastleWanderTracker>();
            if (tracker != null)
            {
                tracker.UnfreezePhysics();
            }

            if (canReachPlayerOnFoot)
            {
                comp.Stop();
            }

            comp.charge = false;
            comp.movingToTarget = Player.code.transform;

            if (agent != null && agent.enabled && agent.isOnNavMesh)
            {
                agent.isStopped = false;
                agent.stoppingDistance = StopDistance;
                agent.SetDestination(Player.code.transform.position);
            }

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            string orderText = BarkLocalization.GetRandom("call_order", cc);
            if (!string.IsNullOrEmpty(orderText))
            {
                FloatingBarkManager.ShowBark(Player.code.transform, orderText, isCompanion: false, duration: 3.0f, delay: 0f);
            }

            PluginSomatic.Log?.LogInfo($"[FollowManager] Вызвана компаньонка: {comp.name}");
        }

        private static void OnCallArrived(Companion comp)
        {
            CallingCompanions.Remove(comp);
            _runningCompanions.Remove(comp);
            _stuckData.Remove(comp);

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

            // Мягко разворачиваемся лицом к игроку при прибытии
            if (Player.code != null)
            {
                Vector3 lookDir = Player.code.transform.position - comp.transform.position;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.01f)
                {
                    comp.transform.rotation = Quaternion.LookRotation(lookDir);
                }
            }

            CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
            string arriveText = BarkLocalization.GetRandom("call_arrive", cc);
            if (!string.IsNullOrEmpty(arriveText))
            {
                FloatingBarkManager.ShowBark(comp.transform, arriveText, isCompanion: true, duration: 3.4f, delay: 0.15f);
            }

            // Здесь запускаем анимацию приветствия/книксена после прибытия
            float holdTime = UnityEngine.Random.Range(0.5f, 1.5f);
            SomaticGesturePlayer.PlayRandomPoseByPrefix(comp, "curtsy", holdDuration: holdTime);

            PluginSomatic.Log?.LogInfo($"[FollowManager] {comp.name} arrived to the call of player.");
        }

        public static void StartFollowing(Companion comp)
        {
            if (!CanFollow(comp) || Player.code == null) return;

            FollowingCompanions.Add(comp);
            _runningCompanions.Remove(comp);
            CallingCompanions.Remove(comp);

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

            bool wasFollowing = FollowingCompanions.Remove(comp);
            CallingCompanions.Remove(comp);
            _runningCompanions.Remove(comp);
            _stuckData.Remove(comp);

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

            if (wasFollowing)
            {
                PluginSomatic.Log?.LogInfo($"[FollowManager] {comp.name} прекратила следование.");
                CharacterCustomization cc = comp.GetComponent<CharacterCustomization>();
                FloatingBarkManager.PlayExchange(cc, "follow_stop_order", "follow_stop_reply", 0.65f);
            }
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
            CallingCompanions.Remove(comp);
            _runningCompanions.Remove(comp);
            _stuckData.Remove(comp);
        }

        public static void ClearAll()
        {
            FollowingCompanions.Clear();
            CallingCompanions.Clear();
            _runningCompanions.Clear();
            _stuckData.Clear();
        }

        // === HARMONY ПАТЧИ ===

        // 1. Не даём ванильному CS() сбрасывать movingToTarget, когда компаньонка подошла ближе 2 метров
        [HarmonyPatch(typeof(Companion), "CS")]
        [HarmonyPostfix]
        public static void Companion_CS_Postfix(Companion __instance)
        {
            bool isFollowing = FollowingCompanions.Contains(__instance);
            bool isCalling = CallingCompanions.Contains(__instance);
            if (!isFollowing && !isCalling) return;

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
            bool isFollowing = FollowingCompanions.Contains(__instance);
            bool isCalling = CallingCompanions.Contains(__instance);
            if (!isFollowing && !isCalling) return true;

            if (__instance == null || Player.code == null || Global.code == null || Global.code.onGUI)
                return true;

            if (Global.code.curlocation == null || Global.code.curlocation.locationType != LocationType.home)
                return true;

            NavMeshAgent agent = __instance.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                return true;

            float dist = Vector3.Distance(__instance.transform.position, Player.code.transform.position);

            // Если компаньонка бежала по вызову (Call) и добежала — докладываем и переходим в Idle
            if (isCalling && dist <= ArriveDistance)
            {
                OnCallArrived(__instance);
                return true;
            }

            if (__instance.movingToTarget != Player.code.transform)
            {
                __instance.movingToTarget = Player.code.transform;
                __instance.charge = false;
            }

            agent.stoppingDistance = StopDistance;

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

            // При вызове (Call) компаньонка всегда бежит на максимальной скорости; при Follow — по дистанции
            bool isRunning = isCalling || _runningCompanions.Contains(__instance);

            if (!isCalling)
            {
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
            }

            CheckAndResolveStuck(__instance, agent, dist);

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

                return false;
            }
            else
            {
                agent.speed = baseSpeed * 0.5f;
                if (anim != null) anim.speed = 1.0f;
                return true;
            }
        }

        private static Vector3 _locationEntryPos;
        private static Quaternion _locationEntryRot = Quaternion.identity;
        private static bool _hasLocationEntry;
        private static Location _lastPlayerLocation;
        private static Vector3 _lastPlayerPos;
        private static bool _hasPlayerPos;

        public static void RecordLocationEntry(Vector3 pos, Quaternion rot)
        {
            _locationEntryPos = pos;
            _locationEntryRot = rot;
            _hasLocationEntry = true;
            PluginSomatic.Log?.LogInfo($"[FollowManager] Location entry point recorded: {pos}");
        }

        public static void UpdatePlayerEntry()
        {
            if (Player.code == null || Global.code == null) return;

            Vector3 curPos = Player.code.transform.position;
            Location curLoc = Global.code.curlocation;

            if (!_hasPlayerPos)
            {
                _hasPlayerPos = true;
                _lastPlayerPos = curPos;
                _lastPlayerLocation = curLoc;
                RecordLocationEntry(curPos, Player.code.transform.rotation);
                return;
            }

            if (curLoc != _lastPlayerLocation || Vector3.Distance(curPos, _lastPlayerPos) > 15f)
            {
                RecordLocationEntry(curPos, Player.code.transform.rotation);
            }

            _lastPlayerPos = curPos;
            _lastPlayerLocation = curLoc;
        }

        private static void CheckAndResolveStuck(Companion comp, NavMeshAgent agent, float distToPlayer)
        {
            if (Player.code == null || distToPlayer <= StopDistance + 0.6f)
            {
                _stuckData.Remove(comp);
                return;
            }

            if (!_stuckData.TryGetValue(comp, out var data))
            {
                _stuckData[comp] = new StuckTrackData
                {
                    LastCheckPos = comp.transform.position,
                    Timer = 0f,
                    ConsecutiveHops = 0
                };
                return;
            }

            data.Timer += Time.deltaTime;
            if (data.Timer < StuckTimeThreshold)
                return;

            float movedDist = Vector3.Distance(comp.transform.position, data.LastCheckPos);
            data.Timer = 0f;
            data.LastCheckPos = comp.transform.position;

            if (movedDist >= StuckMinMoveDistance)
            {
                data.ConsecutiveHops = 0;
                return;
            }

            data.ConsecutiveHops++;
            PluginSomatic.Log?.LogWarning($"[FollowManager] STUCK detected for {comp.name}: moved={movedDist:F2}m in {StuckTimeThreshold}s, distToPlayer={distToPlayer:F1}m, hop#{data.ConsecutiveHops}, hasPath={agent.hasPath}, pathStatus={agent.pathStatus}");

            Vector3 targetHop;

            if (data.ConsecutiveHops >= 3)
            {
                targetHop = Player.code.transform.position - Player.code.transform.forward * 2.5f;
                data.ConsecutiveHops = 0;
            }
            else if (agent.hasPath && agent.path != null && agent.path.corners != null && agent.path.corners.Length > 1)
            {
                Vector3 nextCorner = agent.path.corners[1];
                Vector3 toCorner = nextCorner - comp.transform.position;
                targetHop = toCorner.magnitude > StuckHopStep
                    ? comp.transform.position + toCorner.normalized * StuckHopStep
                    : nextCorner;
            }
            else
            {
                Vector3 toPlayer = Player.code.transform.position - comp.transform.position;
                targetHop = comp.transform.position + toPlayer.normalized * Mathf.Min(StuckHopStep, toPlayer.magnitude);
            }

            // Приподнимаем точку поиска на +1.5м вверх, чтобы при провале под пол находить поверхность пола над головой
            Vector3 searchOrigin = targetHop + Vector3.up * 1.5f;

            if (NavMesh.SamplePosition(searchOrigin, out NavMeshHit hit, 5.0f, NavMesh.AllAreas))
            {
                bool warped = agent.Warp(hit.position);
                comp.transform.position = hit.position;
                agent.SetDestination(Player.code.transform.position);
                data.LastCheckPos = hit.position;
                PluginSomatic.Log?.LogInfo($"[FollowManager] Unstuck warp SUCCESS for {comp.name}: warped={warped} -> {hit.position}");
            }
            else if (NavMesh.SamplePosition(Player.code.transform.position + Vector3.up * 1.0f, out NavMeshHit playerHit, 5.0f, NavMesh.AllAreas))
            {
                bool warped = agent.Warp(playerHit.position);
                comp.transform.position = playerHit.position;
                agent.SetDestination(Player.code.transform.position);
                data.LastCheckPos = playerHit.position;
                PluginSomatic.Log?.LogWarning($"[FollowManager] Unstuck hop failed, emergency warp near player for {comp.name}: warped={warped} -> {playerHit.position}");
            }
            else
            {
                PluginSomatic.Log?.LogError($"[FollowManager] Unstuck FAILED completely for {comp.name}: no NavMesh near {searchOrigin} or player!");
            }
        }

    }
}
