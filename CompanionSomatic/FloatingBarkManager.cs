using System.Collections.Generic;
using UnityEngine;

namespace CompanionEmotionsMod
{
    public class FloatingBarkManager : MonoBehaviour
    {
        public static FloatingBarkManager Instance { get; private set; }

        private class ActiveBark
        {
            public Transform Speaker;
            public Transform HeadBone;
            public string Text;
            public Color TextColor;
            public float DelayRemaining;
            public float TimeRemaining;
            public float TotalDuration;
            public bool IsCompanion;
        }

        private static readonly List<ActiveBark> _barks = new List<ActiveBark>();
        private static GUIStyle _textStyle;
        private static GUIStyle _outlineStyle;

        // Готическая приглушённая палитра
        private static readonly Color PlayerColor = new Color(0.93f, 0.87f, 0.72f, 1f);    // Тёплый пергамент
        private static readonly Color CompanionColor = new Color(0.84f, 0.88f, 0.96f, 1f); // Серебристо-лунный
        private static readonly Color OutlineColor = new Color(0.06f, 0.05f, 0.07f, 0.92f);

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _barks.Clear();
        }

        /// <summary>
        /// Показывает реплику над головой персонажа (игрока или компаньонки).
        /// </summary>
        public static void ShowBark(Transform speaker, string text, bool isCompanion = true, float duration = 3.2f, float delay = 0f)
        {
            if (speaker == null || string.IsNullOrWhiteSpace(text)) return;

            // Если у этого говорящего уже висит старая реплика без задержки — заменяем её, чтобы не наслаивались
            if (delay <= 0f)
            {
                for (int i = _barks.Count - 1; i >= 0; i--)
                {
                    if (_barks[i].Speaker == speaker && _barks[i].DelayRemaining <= 0f)
                    {
                        _barks.RemoveAt(i);
                    }
                }
            }

            Transform head = FindHeadBone(speaker);

            _barks.Add(new ActiveBark
            {
                Speaker = speaker,
                HeadBone = head,
                Text = text,
                TextColor = isCompanion ? CompanionColor : PlayerColor,
                DelayRemaining = Mathf.Max(0f, delay),
                TimeRemaining = Mathf.Max(0.5f, duration),
                TotalDuration = Mathf.Max(0.5f, duration),
                IsCompanion = isCompanion
            });
        }

        /// <summary>
        /// Запускает двусторонний обмен репликами по ключам из BarkLocalization.
        /// </summary>
        public static void PlayExchange(CharacterCustomization targetComp, string playerOrderKey, string companionReplyKey, float replyDelay = 0.65f)
        {
            if (Player.code != null && !string.IsNullOrEmpty(playerOrderKey))
            {
                string orderText = BarkLocalization.GetRandom(playerOrderKey, targetComp);
                if (!string.IsNullOrEmpty(orderText))
                {
                    ShowBark(Player.code.transform, orderText, isCompanion: false, duration: 3.0f, delay: 0f);
                }
            }

            if (targetComp != null && !string.IsNullOrEmpty(companionReplyKey))
            {
                string replyText = BarkLocalization.GetRandom(companionReplyKey, targetComp);
                if (!string.IsNullOrEmpty(replyText))
                {
                    ShowBark(targetComp.transform, replyText, isCompanion: true, duration: 3.4f, delay: replyDelay);
                }
            }
        }

        private static Transform FindHeadBone(Transform root)
        {
            if (root == null) return null;

            Animator anim = root.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (head != null) return head;
            }

            // Поиск по имени кости в иерархии скелета
            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                string n = children[i].name.ToLowerInvariant();
                if (n == "head" || n.EndsWith("_head") || n.Contains("head"))
                    return children[i];
            }

            return null;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = _barks.Count - 1; i >= 0; i--)
            {
                var b = _barks[i];
                if (b.Speaker == null)
                {
                    _barks.RemoveAt(i);
                    continue;
                }

                if (b.DelayRemaining > 0f)
                {
                    b.DelayRemaining -= dt;
                    continue;
                }

                b.TimeRemaining -= dt;
                if (b.TimeRemaining <= 0f)
                {
                    _barks.RemoveAt(i);
                }
            }
        }

        private static void EnsureStyles()
        {
            if (_textStyle != null) return;

            int scaledFontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 54f), 18, 28);

            _textStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = scaledFontSize,
                fontStyle = FontStyle.Italic,
                wordWrap = false
            };

            _outlineStyle = new GUIStyle(_textStyle);
        }

        private void OnGUI()
        {
            if (_barks.Count == 0) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            EnsureStyles();

            for (int i = 0; i < _barks.Count; i++)
            {
                var b = _barks[i];
                if (b.DelayRemaining > 0f || b.Speaker == null) continue;

                Vector3 worldPos = b.HeadBone != null
                    ? b.HeadBone.position + Vector3.up * 0.34f
                    : b.Speaker.position + Vector3.up * 1.98f;

                Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
                if (screenPos.z <= 0.1f || screenPos.z > 25f) continue;

                // Плавное появление (первые 0.25с) и плавное затухание (последние 0.6с)
                float elapsed = b.TotalDuration - b.TimeRemaining;
                float fadeIn = Mathf.Clamp01(elapsed / 0.25f);
                float fadeOut = Mathf.Clamp01(b.TimeRemaining / 0.6f);
                float alpha = Mathf.Min(fadeIn, fadeOut);

                // Лёгкий плавный подъём вверх по мере затухания
                float floatOffset = (1f - fadeOut) * 14f;

                // Если головы игрока и компаньонки слишком близко (например, при Carry), сдвигаем реплику спутницы чуть ниже
                float overlapShift = 0f;
                if (b.IsCompanion && Player.code != null)
                {
                    float headDist = Vector3.Distance(b.Speaker.position, Player.code.transform.position);
                    if (headDist < 1.1f)
                    {
                        overlapShift = 26f;
                    }
                }

                float guiX = screenPos.x;
                float guiY = (Screen.height - screenPos.y) - floatOffset + overlapShift;

                GUIContent content = new GUIContent(b.Text);
                Vector2 size = _textStyle.CalcSize(content);
                Rect rect = new Rect(guiX - size.x * 0.5f - 10f, guiY - size.y * 0.5f, size.x + 20f, size.y + 6f);

                // 4-сторонний контур 1px
                Color outCol = OutlineColor;
                outCol.a *= alpha;
                _outlineStyle.normal.textColor = outCol;

                float o = 1.5f;
                GUI.Label(new Rect(rect.x - o, rect.y, rect.width, rect.height), content, _outlineStyle);
                GUI.Label(new Rect(rect.x + o, rect.y, rect.width, rect.height), content, _outlineStyle);
                GUI.Label(new Rect(rect.x, rect.y - o, rect.width, rect.height), content, _outlineStyle);
                GUI.Label(new Rect(rect.x, rect.y + o, rect.width, rect.height), content, _outlineStyle);
                GUI.Label(new Rect(rect.x, rect.y + 2.2f, rect.width, rect.height), content, _outlineStyle);

                // Основной текст
                Color mainCol = b.TextColor;
                mainCol.a *= alpha;
                _textStyle.normal.textColor = mainCol;
                GUI.Label(rect, content, _textStyle);
            }
        }
    }
}
