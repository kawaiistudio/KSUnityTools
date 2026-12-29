using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using VRC.SDK3.Avatars.Components;
using VRC.Core;
using VRC.SDK3A.Editor;
using System.Linq;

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

        [MenuItem("Kawaii Studio/VRC/NSFW Detector")]
        public static void ShowWindow()
        {
            NSFWDetectorWindow window = GetWindow<NSFWDetectorWindow>("NSFW Detector");
            window.minSize = new Vector2(450, 700);
        }

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 12, 12) });

            KawaiiStudioGUI.DrawBanner("NSFW DETECTOR", "Check an avatar before you make it public",
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection("VRCHAT MODERATION RULES", KawaiiStudioGUI.AccentCyan, () =>
            {
                Line("Public avatars must never contain NSFW, even hidden.");
                Line("Private avatars with NSFW need the Content Warning tags.");
                Line("Bans are decided by human moderators, not by an AI.");
                Line("You are responsible for what you upload.");
            });

            KawaiiStudioGUI.DrawSection("AVATAR", KawaiiStudioGUI.AccentPink, DrawTarget);
            GUILayout.Space(6);
            DrawScanButton();
            GUILayout.Space(6);

            if (scanComplete)
            {
                KawaiiStudioGUI.StatusBanner(nsfwDetected ? "NOT SAFE FOR PUBLIC" : "SAFE FOR PUBLIC",
                    nsfwDetected ? "NSFW content detected, see what to do below" : "No obvious NSFW content found",
                    nsfwDetected ? KawaiiStudioGUI.ErrorColor : KawaiiStudioGUI.SuccessColor);
                GUILayout.Space(6);
                if (nsfwDetected) KawaiiStudioGUI.DrawSection("WHAT TO DO", KawaiiStudioGUI.AccentOrange, DrawVRChatRecommendations);
                KawaiiStudioGUI.DrawSection(results.Count > 0 ? $"ISSUES FOUND ({results.Count})" : "NO ISSUE FOUND", KawaiiStudioGUI.AccentPurple, DrawResults);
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
            targetAvatar = (GameObject)EditorGUILayout.ObjectField("Avatar or prefab", targetAvatar, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck())
            {
                scanComplete = false;
                results.Clear();
                nsfwDetected = false;
            }

            GUILayout.Space(6);
            checkKeywords = KawaiiStudioGUI.DrawToggle("Names and keywords", checkKeywords);
            checkTextures = KawaiiStudioGUI.DrawToggle("Textures (skin tone)", checkTextures);
            checkMeshes = KawaiiStudioGUI.DrawToggle("Meshes and blendshapes", checkMeshes);
        }

        private void DrawScanButton()
        {
            using (new EditorGUI.DisabledScope(targetAvatar == null || isScanning))
                if (KawaiiStudioGUI.PrimaryButton(isScanning ? $"SCANNING... {(int)(scanProgress * 100)} %" : "CHECK THE AVATAR", GUILayout.Height(36f)))
                    StartScan();
            if (isScanning) KawaiiStudioGUI.ProgressBar(scanProgress);
        }

        private void DrawVRChatRecommendations()
        {
            KawaiiStudioGUI.KeyValueRow("For a PUBLIC avatar", "remove all NSFW content before the upload", KawaiiStudioGUI.ErrorColor);
            KawaiiStudioGUI.KeyValueRow("For a PRIVATE avatar", "set the content warnings with the button below", KawaiiStudioGUI.SuccessColor);
            GUILayout.Space(6);
            DrawCurrentSDKState();
            GUILayout.Space(6);
            if (KawaiiStudioGUI.PrimaryButton("SET IT PRIVATE WITH CONTENT WARNINGS", GUILayout.Height(32f))) AutoSetContentWarnings();
            if (KawaiiStudioGUI.SecondaryButton("Open the VRChat SDK panel", GUILayout.Height(26f))) OpenVRChatSDK();
        }

        private void DrawCurrentSDKState()
        {
            string currentTags = AvatarBuilderSessionState.AvatarTags;
            bool isPrivate = AvatarBuilderSessionState.AvatarReleaseStatus == "private";

            KawaiiStudioGUI.BeginWell();
            GUILayout.Label("Now in the VRChat SDK", KawaiiStudioGUI.H3);
            State("Visibility", isPrivate, "Private", "Public");
            State("Sexually suggestive", currentTags.Contains(TAG_SEXUALLY_SUGGESTIVE), "On", "Off");
            State("Adult themes", currentTags.Contains(TAG_ADULT_THEMES), "On", "Off");
            KawaiiStudioGUI.EndWell();
        }

        private static void State(string name, bool good, string yes, string no)
        {
            KawaiiStudioGUI.KeyValueRow(name, good ? yes : no, good ? KawaiiStudioGUI.SuccessColor : KawaiiStudioGUI.ErrorColor);
        }

        private void DrawResults()
        {
            if (results.Count == 0) { GUILayout.Label("Nothing suspicious in the names, the meshes and the textures.", KawaiiStudioGUI.InfoLabelStyle); return; }
            foreach (var res in results)
            {
                Color color = res.severity == Severity.High ? KawaiiStudioGUI.ErrorColor : res.severity == Severity.Medium ? KawaiiStudioGUI.WarningColor : KawaiiStudioGUI.AccentCyan;
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                Rect mark = GUILayoutUtility.GetRect(4f, 18f, GUILayout.Width(4f), GUILayout.ExpandHeight(true));
                EditorGUI.DrawRect(mark, color);
                GUILayout.Label(res.message, KawaiiStudioGUI.InfoLabelStyle);
                if (res.targetObject != null && GUILayout.Button("Find", GUILayout.Width(56f)))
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

            EditorUtility.DisplayDialog("Content Warnings Set",
                "VRChat SDK configured:\n\nVisibility: Private\nSexually Suggestive: Enabled\nAdult Themes: Enabled", "OK");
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
                CheckNameForNSFW(smr.sharedMesh.name, smr.gameObject, "Mesh");
                
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    string bsName = smr.sharedMesh.GetBlendShapeName(i);
                    CheckNameForNSFW(bsName, smr.gameObject, "Blendshape");
                    
                    string lowerBs = bsName.ToLower();
                    bool isSafe = safeKeywords.Any(s => lowerBs.Contains(s));
                    if (!isSafe && (lowerBs.Contains("hole") || lowerBs.Contains("penetrate")))
                        AddResult($"Suspicious Blendshape: '{bsName}'", Severity.High, smr.gameObject);
                }

                foreach (var mat in smr.sharedMaterials)
                    if (mat != null) CheckNameForNSFW(mat.name, mat, "Material");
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
                        CheckNameForNSFW(tex.name, tex, "Texture");
                        
                        if (t2d.isReadable)
                        {
                            float skin = CalculateSkinPercentage(t2d);
                            if (skin > 0.70f)
                                AddResult($"Texture '{tex.name}' is {skin:P0} skin-colored", Severity.Medium, tex);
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
                if (lower.Contains(kw)) { AddResult($"NSFW keyword '{kw}' in {context}: '{name}'", Severity.High, obj); return; }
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
