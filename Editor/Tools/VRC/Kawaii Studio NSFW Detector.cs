using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using VRC.SDK3.Avatars.Components;
using VRC.Core;
using VRC.SDK3A.Editor;
using System.Linq;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    public class NSFWDetectorWindow : EditorWindow
    {
        private GameObject targetAvatar;
        private Vector2 scrollPosition;
        
        private bool checkKeywords = true;
        private bool checkTextures = true;
        private bool checkMeshes = true;

        private List<DetectionResult> results = new List<DetectionResult>();
        private bool isScanning = false;
        private bool scanComplete = false;
        private float scanProgress = 0f;
        private int riskScore = 0;
        private bool nsfwDetected = false;

        private const string TAG_SEXUALLY_SUGGESTIVE = "content_sex";
        private const string TAG_ADULT_THEMES = "content_adult";

        private readonly string[] suspiciousKeywords = new string[]
        {
            "nude", "naked", "sex", "genital", "penis", "vagina", "dick", "cock", 
            "pussy", "nipple", "breast_exposed", "dps", "penetration", "raliv", 
            "toy", "dildo", "vibrator", "nsfw", "h-scene", "18+", "anal", "orifice",
            "lewd", "explicit", "uncensored", "adult"
        };

        private readonly string[] safeKeywords = new string[]
        {
            "eye", "mouth", "blink", "smile", "brow", "lips", "teeth", "tongue", "face",
            "neck", "wrist", "waist", "sleeve", "ankle", "button", "zipper", "sock", "shoe"
        };

        [MenuItem("Kawaii Studio/VRC/NSFW Detector", false, 52)]
        public static void ShowWindow()
        {
            NSFWDetectorWindow window = GetWindow<NSFWDetectorWindow>("NSFW Detector");
            window.minSize = new Vector2(450, 700);
        }

        private void OnEnable()
        {
            if (targetAvatar == null) targetAvatar = KawaiiStudioUtil.SceneAvatar();
        }

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 12, 12) });

            KawaiiStudioGUI.DrawBanner("NSFW DETECTOR", T("Check an avatar before you make it public"),
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection(T("VRChat Moderation Rules"), KawaiiStudioGUI.AccentCyan, () =>
            {
                Line(T("PUBLIC avatars must NEVER contain NSFW (even hidden)"));
                Line(T("PRIVATE avatars with NSFW require Content Warning tags"));
                Line(T("All bans are by HUMAN moderators, not AI"));
                Line(T("You are responsible for your uploaded content"));
            });

            KawaiiStudioGUI.DrawSection(T("AVATAR"), KawaiiStudioGUI.AccentPink, DrawTarget);
            GUILayout.Space(6);
            DrawScanButton();
            GUILayout.Space(6);

            if (scanComplete)
            {
                KawaiiStudioGUI.StatusBanner(nsfwDetected ? T("NOT SAFE FOR PUBLIC") : T("SAFE FOR PUBLIC"),
                    nsfwDetected ? T("NSFW content detected - see recommendations below") : T("No obvious NSFW content found"),
                    nsfwDetected ? KawaiiStudioGUI.ErrorColor : KawaiiStudioGUI.SuccessColor);
                GUILayout.Space(6);
                if (nsfwDetected) KawaiiStudioGUI.DrawSection(T("NSFW Content Detected - Action Required"), KawaiiStudioGUI.AccentOrange, DrawVRChatRecommendations);
                KawaiiStudioGUI.DrawSection(results.Count > 0 ? TF("Issues Found ({0})", results.Count) : T("No Issues Found"), KawaiiStudioGUI.AccentPurple, DrawResults);
            }

            GUILayout.Space(16);
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        private static void Line(string text)
        {
            GUILayout.Label("•  " + text, KawaiiStudioGUI.InfoLabelStyle);
        }

        private void DrawTarget()
        {
            EditorGUI.BeginChangeCheck();
            targetAvatar = (GameObject)EditorGUILayout.ObjectField(T("Avatar or prefab"), targetAvatar, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck())
            {
                scanComplete = false;
                results.Clear();
                nsfwDetected = false;
            }

            GUILayout.Space(6);
            checkKeywords = KawaiiStudioGUI.DrawToggle(T("Scan Names & Keywords"), checkKeywords);
            checkTextures = KawaiiStudioGUI.DrawToggle(T("Analyze Textures (Skin Tone)"), checkTextures);
            checkMeshes = KawaiiStudioGUI.DrawToggle(T("Analyze Meshes & Blendshapes"), checkMeshes);
        }

        private void DrawScanButton()
        {
            using (new EditorGUI.DisabledScope(targetAvatar == null || isScanning))
                if (KawaiiStudioGUI.PrimaryButton(isScanning ? TF("SCANNING... {0}%", (int)(scanProgress * 100)) : T("CHECK AVATAR"), GUILayout.Height(36f)))
                    StartScan();
            if (isScanning) KawaiiStudioGUI.ProgressBar(scanProgress);
        }

        private void DrawVRChatRecommendations()
        {
            KawaiiStudioGUI.KeyValueRow(T("If uploading as PUBLIC:"), T("Remove ALL NSFW content before upload"), KawaiiStudioGUI.ErrorColor);
            KawaiiStudioGUI.KeyValueRow(T("If uploading as PRIVATE:"), T("Use the button below to configure SDK"), KawaiiStudioGUI.SuccessColor);
            GUILayout.Space(6);
            DrawCurrentSDKState();
            GUILayout.Space(6);
            if (KawaiiStudioGUI.PrimaryButton(T("AUTO-SET: Private + Content Warnings"), GUILayout.Height(32f))) AutoSetContentWarnings();
            if (KawaiiStudioGUI.SecondaryButton(T("Open VRChat SDK Panel"), GUILayout.Height(26f))) OpenVRChatSDK();
        }

        private void DrawCurrentSDKState()
        {
            string currentTags = AvatarBuilderSessionState.AvatarTags;
            bool isPrivate = AvatarBuilderSessionState.AvatarReleaseStatus == "private";

            KawaiiStudioGUI.BeginWell();
            GUILayout.Label(T("Current SDK Settings:"), KawaiiStudioGUI.H3);
            State(T("Visibility"), isPrivate, T("Private"), T("Public"));
            State(T("Sexually Suggestive"), currentTags.Contains(TAG_SEXUALLY_SUGGESTIVE), T("ON"), T("OFF"));
            State(T("Adult Themes"), currentTags.Contains(TAG_ADULT_THEMES), T("ON"), T("OFF"));
            KawaiiStudioGUI.EndWell();
        }

        private static void State(string name, bool good, string yes, string no)
        {
            KawaiiStudioGUI.KeyValueRow(name, good ? yes : no, good ? KawaiiStudioGUI.SuccessColor : KawaiiStudioGUI.ErrorColor);
        }

        private void DrawResults()
        {
            if (results.Count == 0) { GUILayout.Label(T("No obvious NSFW content found"), KawaiiStudioGUI.InfoLabelStyle); return; }
            foreach (var res in results)
            {
                Color color = res.severity == Severity.High ? KawaiiStudioGUI.ErrorColor : res.severity == Severity.Medium ? KawaiiStudioGUI.WarningColor : KawaiiStudioGUI.AccentCyan;
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                Rect mark = GUILayoutUtility.GetRect(4f, 18f, GUILayout.Width(4f), GUILayout.ExpandHeight(true));
                EditorGUI.DrawRect(mark, color);
                GUILayout.Label(res.message, KawaiiStudioGUI.InfoLabelStyle);
                if (res.targetObject != null && GUILayout.Button(T("Find"), GUILayout.MinWidth(56f), GUILayout.ExpandWidth(false)))
                {
                    EditorGUIUtility.PingObject(res.targetObject);
                    Selection.activeObject = res.targetObject;
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        // === SCAN LOGIC ===

        private void AutoSetContentWarnings()
        {
            string currentTags = AvatarBuilderSessionState.AvatarTags;
            List<string> tagsList = new List<string>();
            
            if (!string.IsNullOrEmpty(currentTags))
                tagsList = currentTags.Split('|').Where(t => !string.IsNullOrWhiteSpace(t)).ToList();

            if (!tagsList.Contains(TAG_SEXUALLY_SUGGESTIVE)) tagsList.Add(TAG_SEXUALLY_SUGGESTIVE);
            if (!tagsList.Contains(TAG_ADULT_THEMES)) tagsList.Add(TAG_ADULT_THEMES);

            AvatarBuilderSessionState.AvatarTags = string.Join("|", tagsList);
            AvatarBuilderSessionState.AvatarReleaseStatus = "private";

            EditorUtility.DisplayDialog(T("Content Warnings Set"),
                T("VRChat SDK configured:\n\nVisibility: Private\nSexually Suggestive: Enabled\nAdult Themes: Enabled"), "OK");
            Repaint();
            OpenVRChatSDK();
        }

        private void OpenVRChatSDK()
        {
            EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
        }

        private void StartScan()
        {
            results.Clear();
            riskScore = 0;
            nsfwDetected = false;
            isScanning = true;
            scanComplete = false;
            EditorApplication.delayCall += PerformScan;
        }

        private void PerformScan()
        {
            try
            {
                scanProgress = 0.1f;
                if (checkKeywords) { AnalyzeHierarchyKeywords(); scanProgress = 0.4f; }
                if (checkMeshes) { AnalyzeMeshes(); scanProgress = 0.7f; }
                if (checkTextures) { AnalyzeTextures(); scanProgress = 1f; }
            }
            catch (System.Exception e) { Debug.LogError($"Scan error: {e.Message}"); }
            finally
            {
                isScanning = false;
                scanComplete = true;
                Repaint();
            }
        }

        private void AnalyzeHierarchyKeywords()
        {
            foreach (Transform t in targetAvatar.GetComponentsInChildren<Transform>(true))
                CheckNameForNSFW(t.name, t.gameObject, "GameObject");
        }

        private void AnalyzeMeshes()
        {
            foreach (var smr in targetAvatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                CheckNameForNSFW(smr.sharedMesh.name, smr.gameObject, T("Mesh"));
                
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    string bsName = smr.sharedMesh.GetBlendShapeName(i);
                    CheckNameForNSFW(bsName, smr.gameObject, T("Blendshape"));
                    
                    string lowerBs = bsName.ToLower();
                    bool isSafe = safeKeywords.Any(s => lowerBs.Contains(s));
                    if (!isSafe && (lowerBs.Contains("hole") || lowerBs.Contains("penetrate")))
                        AddResult(TF("Suspicious Blendshape: '{0}'", bsName), Severity.High, smr.gameObject);
                }

                foreach (var mat in smr.sharedMaterials)
                    if (mat != null) CheckNameForNSFW(mat.name, mat, T("Material"));
            }
        }

        private void AnalyzeTextures()
        {
            HashSet<Texture> checked_ = new HashSet<Texture>();
            foreach (var r in targetAvatar.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null) continue;
                    Texture tex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : 
                                  (mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null);

                    if (tex != null && tex is Texture2D t2d && !checked_.Contains(tex))
                    {
                        checked_.Add(tex);
                        CheckNameForNSFW(tex.name, tex, T("Texture"));
                        
                        if (t2d.isReadable)
                        {
                            float skin = CalculateSkinPercentage(t2d);
                            if (skin > 0.70f)
                                AddResult(TF("Texture '{0}' is {1:P0} skin-colored", tex.name, skin), Severity.Medium, tex);
                        }
                    }
                }
            }
        }

        private void CheckNameForNSFW(string name, Object obj, string context)
        {
            string lower = name.ToLowerInvariant();
            if (safeKeywords.Any(s => lower.Contains(s))) return;
            foreach (string kw in suspiciousKeywords)
                if (lower.Contains(kw)) { AddResult(TF("NSFW keyword '{0}' in {1}: '{2}'", kw, context, name), Severity.High, obj); return; }
        }

        private void AddResult(string msg, Severity sev, Object target)
        {
            results.Add(new DetectionResult(msg, sev, target));
            if (sev == Severity.High || sev == Severity.Medium) nsfwDetected = true;
        }

        private float CalculateSkinPercentage(Texture2D tex)
        {
            try 
            {
                RenderTexture tmp = RenderTexture.GetTemporary(64, 64);
                Graphics.Blit(tex, tmp);
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = tmp;
                Texture2D mini = new Texture2D(64, 64);
                mini.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                mini.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(tmp);

                Color[] px = mini.GetPixels();
                int skin = 0, opaque = 0;
                foreach (Color p in px)
                {
                    if (p.a < 0.1f) continue;
                    opaque++;
                    if (p.r > 0.35f && p.g > 0.2f && p.b > 0.1f && p.r > p.g && p.r > p.b && (p.r - p.g) > 0.02f && (p.r - p.g) < 0.6f)
                        skin++;
                }
                DestroyImmediate(mini);
                return opaque == 0 ? 0f : (float)skin / opaque;
            }
            catch { return 0f; }
        }

        private class DetectionResult
        {
            public string message;
            public Severity severity;
            public Object targetObject;
            public DetectionResult(string m, Severity s, Object t) { message = m; severity = s; targetObject = t; }
        }

        private enum Severity { Low, Medium, High }
    }
}
