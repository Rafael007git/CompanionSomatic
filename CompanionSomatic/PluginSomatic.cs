using BepInEx;
using BepInEx.Logging;
using CompanionSomatic;
using HarmonyLib;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using static CompanionSomatic.EmotionVfxController;

namespace CompanionSomatic
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("com.lorifel007.furnitureanimations", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("aedenthorn.Tattoos", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInProcess("She Will Punish Them.exe")]
    public class PluginSomatic : BaseUnityPlugin
    {
        public const string PluginGuid = "com.lorifel007.companionsomatic";
        public const string PluginName = "Companion Somatic";
        public const string PluginVersion = "0.1.6";

        public static ManualLogSource Log;
        private Harmony harmony;

        public struct SavedEmotionState
        {
            public float Embarrassment;
            public float Arousal;
        }

        public static readonly Dictionary<string, SavedEmotionState> EmotionMemory =
            new Dictionary<string, SavedEmotionState>();

        public static Texture2D BlushTexture;
        public static Texture2D BodyBlushTopTexture;
        public static Texture2D BodyBlushBottomTexture;
        public static Texture2D BodyBlushBothTexture;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo($"[{PluginName}] Initializing v{PluginVersion}...");

            try
            {
                SomaticConfig.Initialize(Config);
                LoadAssets();

                harmony = new Harmony(PluginGuid);
                foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
                {
                    try
                    {
                        harmony.CreateClassProcessor(type).Patch();
                    }
                    catch (System.Exception patchEx)
                    {
                        Log.LogWarning($"[Harmony] Skipped patch {type.FullName}: {patchEx.Message}");
                    }
                }

                Log.LogInfo($"[{PluginName}] Successfully loaded and patched!");
            }
            catch (System.Exception ex)
            {
                Log.LogError($"[{PluginName}] Failed to initialize: {ex.Message}\n{ex.StackTrace}");
            }

            LoveInteractionInterpreter.Initialize();
            ButtockJiggleModule.Initialize();
            BreastPhysicsModule.InitializeKinematicReactions();

            string pluginDir = System.IO.Path.GetDirectoryName(Info.Location);
            BarkLocalization.Initialize(pluginDir);
            gameObject.AddComponent<FloatingBarkManager>();

            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, mode) =>
            {
                StartCoroutine(RecordEntryAfterLoad());
            };
        }

        private void LoadAssets()
        {
            string modFolder = Path.Combine(Paths.PluginPath, "CompanionSomatic");
            string texturesFolder = Path.Combine(modFolder, "textures");
            string posesFolder = Path.Combine(modFolder, "poses");

            if (!Directory.Exists(texturesFolder))
                Directory.CreateDirectory(texturesFolder);

            BlushTexture = LoadTextureAsset(texturesFolder, "face_blush.png", isRequired: true);
            BodyBlushTopTexture = LoadTextureAsset(texturesFolder, "body_blush_top.png", isRequired: false);
            BodyBlushBottomTexture = LoadTextureAsset(texturesFolder, "body_blush_bottom.png", isRequired: false);
            BodyBlushBothTexture = LoadTextureAsset(texturesFolder, "body_blush_both.png", isRequired: false);

            PoseLoader.LoadAllCoverPoses(posesFolder);
            EmotionVfxAssets.LoadAll(modFolder);
        }

        private Texture2D LoadTextureAsset(string texturesFolder, string fileName, bool isRequired)
        {
            string fullPath = Path.Combine(texturesFolder, fileName);
            if (File.Exists(fullPath))
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.LoadImage(File.ReadAllBytes(fullPath));
                Log.LogInfo($"[{PluginName}] Successfully loaded {fileName} from: {fullPath}");
                return tex;
            }

            if (isRequired)
                Log.LogWarning($"[{PluginName}] {fileName} not found at: {fullPath}");
            else
                Log.LogInfo($"[{PluginName}] Optional texture {fileName} not found at: {fullPath}");

            return null;
        }

        private System.Collections.IEnumerator RecordEntryAfterLoad()
        {
            yield return null;
            yield return new WaitForSeconds(0.15f);
            if (Player.code != null)
            {
                FollowManager.RecordLocationEntry(Player.code.transform.position, Player.code.transform.rotation);
            }
        }

        private void Update()
        {
            BreastPhysicsModule.UpdatePerFrame();

            if (UnityEngine.Input.GetKeyDown(SomaticConfig.ToggleDebugKey.Value))
            {
                SomaticConfig.ShowDebugOverlay.Value = !SomaticConfig.ShowDebugOverlay.Value;
                Log.LogInfo($"[{PluginName}] Debug overlay toggled: {SomaticConfig.ShowDebugOverlay.Value}");
            }

            FollowManager.UpdatePlayerEntry();
        }

        private void OnDestroy()
        {
            ButtockJiggleModule.Shutdown();
            harmony?.UnpatchSelf();
        }
    }
}
