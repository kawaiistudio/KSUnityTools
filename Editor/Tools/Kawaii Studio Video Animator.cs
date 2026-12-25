// Kawaii Studio - Video Animator v2.0
// Convertissez vos vidéos en animations texturées Unity
// Tout-en-un : Pas besoin de shaders externes !

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    [Serializable]
    public struct VideoInfo
    {
        public float Duration;
        public float FrameRate;
        public Vector2Int FrameSize;
        public bool IsValid;
        public float AspectRatio;
        public string Format;
        public string VideoCodec;
        public string AudioCodec;
        public int AudioChannels;
        public int AudioSampleRate;
        public long Bitrate;
        public bool HasAudio;
        public int Width => FrameSize.x;
        public int Height => FrameSize.y;

        public VideoInfo(float duration, float frameRate, int width, int height)
        {
            Duration = duration;
            FrameRate = frameRate;
            FrameSize = new Vector2Int(width, height);
            IsValid = true;
            AspectRatio = (float)width / height;

            // Init des nouveaux champs pour satisfaire CS0171 (structs doivent tout assigner)
            Format = null;
            VideoCodec = null;
            AudioCodec = null;
            AudioChannels = 0;
            AudioSampleRate = 0;
            Bitrate = 0;
            HasAudio = false;
        }
    }

    [Serializable]
    public class CustomShaderTextures
    {
        public string[] Names = new string[0];
        public string[] PropertyNames = new string[0];
    }

    // Helpers de parsing pour les sorties ffprobe
    internal static class StringParseExtensions
    {
        public static int AsInt(this string s, int def = 0)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            if (int.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out int v)) return v;
            if (float.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out float f)) return Mathf.RoundToInt(f);
            return def;
        }

        public static float AsFloat(this string s, float def = 0f)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            if (float.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out float v)) return v;
            return def;
        }

        public static long AsLong(this string s, long def = 0L)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            if (long.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out long v)) return v;
            if (double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double d)) return (long)Math.Round(d);
            return def;
        }
    }

    public class VideoAnimatorWindow : EditorWindow
    {
        // ========== CONFIGURATION ==========
        const int MAX_TEXTURE_SIZE = 8192;
        const int MAX_ATLAS_COUNT = 64;
        const string DISCORD_URL = "https://discord.gg/xAeJrSAgqG";
        const string LOGO_URL = "https://github.com/kawaiistudio/KSUnityTools/blob/main/logo_v2.png?raw=true";
        // 3.4.0: the decoder shader, the overlay material and the output folder all live in the
        // Kawaii Studio workspace (Assets/Kawaii Studio), installed by the package -- never in the
        // package folder itself, which VCC keeps under Packages/ where no shader is imported.
        const string DECODER_SHADER = "KSVideoDecoder";
        const string OVERLAY_MATERIAL = "Video Screen Overlay";
        static string DEFAULT_OUTPUT_PATH => KawaiiStudioPaths.Videos;
        
        // Variables principales
        private string inputVideoPath = "";
        private string outputDirectory = "";
        private string ffmpegPath = "";
        private AudioClip audioClip;
        
        // Info vidéo
        private VideoInfo videoInfo = new VideoInfo();
        private Vector2Int targetFrameSize = new Vector2Int(512, 512);
        private float frameRate = 30f;
        private float timeStart = 0f;
        private float timeEnd = 0f;
        private string timeStartStr = "Start position [00:00.000]";
        private string timeEndStr = "End position [00:00.000]";
        private int totalFrames = 0;
        
        // Paramètres atlas
        private Vector2Int limitAtlasSize = new Vector2Int(4096, 4096);
        // The most atlases a conversion may produce: the frames are scaled down to fit. 8 x 4096² is the sane
        // budget for an avatar; KSVideoDecoder tops out at 64 (MAX_ATLAS_COUNT), a custom material has no limit but
        // swaps one material per atlas.
        private int maxAtlases = 8;
        private bool headless;   // CommandLineConvert: no dialogs, no delayCall, synchronous frame loop
        private Vector2Int atlasSize;
        private Vector2Int slices;
        private Vector2Int actualFrameSize;
        private int atlasCount = 1;
        private int framesPerAtlas = 1;
        private bool useSingleAtlas = false;
        private bool useAtlasMode = true;
        
        // Paramètres de compression
        private bool useCrunchCompression = true;
        private bool saveAsJPEG = false;
        private int jpegQuality = 90;
        private bool loopAnimation = true;
        private bool generateMipmaps = false;
        
        // Custom Material
        private bool useCustomMaterial = false;
        private Material customMaterial;
        private int customShaderTexture = 0;
        private CustomShaderTextures customShaderTextures = new CustomShaderTextures();
        
        // État
        private bool isEncoding = false;
        private int currentFrame = 0;
        private int currentAtlas = 0;
        private Process ffmpegProcess;
        private Stream ffmpegStream;
        private Texture2D outputTexture;
        private Color32[] frameBuffer;
        private byte[] imageDataBuffer;
        private List<string> atlasPaths = new List<string>();
        
        // UI State
        private Vector2 scrollPosition;
        private Vector2 logScrollPosition;
        private string logOutput = "";
        private bool showAdvancedSettings = false;
        private string lastOpenedDirectory = "";
        private Texture2D logoTexture;
        private bool isDownloadingLogo = false;
        
        // UI Styles
        private GUIStyle headerStyle;
        private GUIStyle subHeaderStyle;
        private GUIStyle buttonStyle;
        private GUIStyle logStyle;
        private GUIStyle discordButtonStyle;
        private Texture2D purpleTexture;
        private Texture2D redTexture;
        private Texture2D blackTexture;
        private Texture2D greenTexture;
        private Texture2D discordTexture;
        private bool stylesInitialized = false;
        
        // ========== MENU UNITY ==========
        [MenuItem("Kawaii Studio/Video Animator")]
        public static void ShowWindow()
        {
            VideoAnimatorWindow window = GetWindow<VideoAnimatorWindow>("Video Animator v2.0");
            window.minSize = new Vector2(500, 700);
            window.Show();
        }
        
        // ========== INITIALISATION ==========
        private void OnEnable()
        {
            FindFFMPEG();
            LoadPreferences();
            DownloadLogo();
            AutoPickCustomMaterial();
        }
        
        private void OnDisable()
        {
            SavePreferences();
            if (isEncoding)
                StopEncoding();
        }
        
        private void OnDestroy()
        {
            if (isEncoding)
                StopEncoding();
        }

        private void DownloadLogo()
        {
            if (isDownloadingLogo || logoTexture != null) return;
            
            isDownloadingLogo = true;
            
            UnityWebRequest request = UnityWebRequestTexture.GetTexture(LOGO_URL);
            var operation = request.SendWebRequest();
            
            operation.completed += (op) =>
            {
                if (request.result == UnityWebRequest.Result.Success)
                {
                    logoTexture = DownloadHandlerTexture.GetContent(request);
                    Repaint();
                }
                else
                {
                    Debug.LogWarning("Failed to download logo: " + request.error);
                }
                isDownloadingLogo = false;
                request.Dispose();
            };
        }
        
        private void InitializeStyles()
        {
            if (stylesInitialized) return;

            purpleTexture = MakeTex(2, 2, new Color(0.486f, 0.227f, 0.929f, 1f));
            redTexture = MakeTex(2, 2, new Color(1f, 0.278f, 0.341f, 1f));
            blackTexture = MakeTex(2, 2, new Color(0.039f, 0.039f, 0.059f, 1f));
            greenTexture = MakeTex(2, 2, new Color(0f, 1f, 0.255f, 1f));
            discordTexture = MakeTex(2, 2, new Color(0.345f, 0.396f, 0.949f, 1f));

            headerStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 20,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };

            subHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12,
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };

            buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { background = redTexture, textColor = Color.white },
                hover = { background = MakeTex(2, 2, new Color(1f, 0.42f, 0.506f, 1f)), textColor = Color.white },
                active = { background = redTexture, textColor = Color.white },
                padding = new RectOffset(20, 20, 10, 10),
                fixedHeight = 40
            };

            discordButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { background = discordTexture, textColor = Color.white },
                hover = { background = MakeTex(2, 2, new Color(0.4f, 0.45f, 1f, 1f)), textColor = Color.white },
                active = { background = discordTexture, textColor = Color.white },
                padding = new RectOffset(15, 15, 8, 8),
                alignment = TextAnchor.MiddleCenter
            };

            logStyle = new GUIStyle(EditorStyles.textArea)
            {
                normal = { background = blackTexture, textColor = new Color(0f, 1f, 0.255f, 1f) },
                fontSize = 10,
                wordWrap = true
            };

            stylesInitialized = true;
        }
        
        // Shared cached implementation; the local copy leaked a Texture2D per style rebuild.
        private Texture2D MakeTex(int width, int height, Color col) => KawaiiStudioUtil.MakeTex(width, height, col);
        
        private void FindFFMPEG()
        {
            // 1. the workspace: Assets/Kawaii Studio/ThirdParty/FFMPEG (ffmpeg.exe, or bin/ffmpeg.exe)
            // 2. the pre-3.4 location: Assets/ThirdParty/FFMPEG
            // 3. any folder called "ffmpeg" in the project
            // When none holds the executable the workspace folder is kept, so the error message
            // tells the user exactly where to drop FFMPEG.
            string workspace = KawaiiStudioPaths.ToAbsolute(KawaiiStudioPaths.FFmpeg);
            string legacy = Path.Combine(Application.dataPath, "ThirdParty", "FFMPEG");
            var candidates = new List<string> { workspace, legacy };
            foreach (string guid in AssetDatabase.FindAssets("ffmpeg t:folder"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) candidates.Add(Path.GetFullPath(path));
            }
            string firstWithExe = null;
            foreach (string dir in candidates)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                if (File.Exists(Path.Combine(dir, "ffmpeg.exe")) || File.Exists(Path.Combine(dir, "ffmpeg")) ||
                    File.Exists(Path.Combine(dir, "bin", "ffmpeg.exe")) || File.Exists(Path.Combine(dir, "bin", "ffmpeg")))
                {
                    if (firstWithExe == null) firstWithExe = dir;
                    // the executable must actually answer: a copy without its DLLs (avcodec, avformat...) starts and
                    // exits silently, and every probe then reads "w=0, h=0" -- seen with a stray Assets/ThirdParty/FFMPEG
                    if (FfmpegAnswers(dir))
                    {
                        ffmpegPath = dir;
                        return;
                    }
                }
            }
            ffmpegPath = firstWithExe ?? workspace ?? legacy;
            if (firstWithExe != null)
                AddLog("⚠️ " + TF("FFMPEG in {0} does not run (missing DLLs next to ffmpeg.exe?). Put the full FFMPEG build in {1}.", firstWithExe, workspace));
        }

        /// <summary>True when "ffprobe -version" (or ffmpeg's) prints something within 3 s.</summary>
        private static bool FfmpegAnswers(string dir)
        {
            foreach (string exe in new[] { "ffprobe.exe", "ffprobe", "ffmpeg.exe", "ffmpeg" })
            {
                foreach (string p in new[] { Path.Combine(dir, exe), Path.Combine(dir, "bin", exe) })
                {
                    if (!File.Exists(p)) continue;
                    try
                    {
                        var psi = new ProcessStartInfo(p, "-version") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var proc = Process.Start(psi))
                        {
                            if (proc == null) return false;
                            string head = proc.StandardOutput.ReadLine();
                            if (!proc.WaitForExit(3000)) { try { proc.Kill(); } catch { } }
                            return !string.IsNullOrEmpty(head) && head.IndexOf("version", StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                    }
                    catch { return false; }
                }
            }
            return false;
        }
        
        // MODIFIÉ : Nouveau chemin par défaut avec création automatique du dossier
        private void LoadPreferences()
        {
            lastOpenedDirectory = EditorPrefs.GetString("KawaiiStudio.VideoAnimator.LastDirectory", Application.dataPath);
            outputDirectory = EditorPrefs.GetString("KawaiiStudio.VideoAnimator.OutputDirectory", DEFAULT_OUTPUT_PATH);

            // the workspace (shaders, materials, the Videos folder) is installed by the package
            KawaiiStudioWorkspace.EnsureInstalled();
            if (string.IsNullOrEmpty(outputDirectory) || !outputDirectory.StartsWith(KawaiiStudioPaths.Workspace, StringComparison.Ordinal))
            {
                outputDirectory = DEFAULT_OUTPUT_PATH;
                SavePreferences();
            }
        }
        
        private void SavePreferences()
        {
            EditorPrefs.SetString("KawaiiStudio.VideoAnimator.LastDirectory", lastOpenedDirectory);
            EditorPrefs.SetString("KawaiiStudio.VideoAnimator.OutputDirectory", outputDirectory);
        }
        
        // ========== INTERFACE GRAPHIQUE ==========
        private void OnGUI()
        {
            InitializeStyles();

            // Visual shell only -- every field binding and logic call below is the
            // original code, just re-housed in the shared design system's colour-coded
            // sections. The conversion pipeline is untouched.
            KawaiiStudioGUI.DrawWindowBackground(position);
            EditorGUIUtility.labelWidth = 180f;

            scrollPosition = GUILayout.BeginScrollView(scrollPosition);

            KawaiiStudioGUI.DrawBanner(
                "VIDEO ANIMATOR",
                T("Convert videos into Unity texture animations"),
                KawaiiStudioVersion.Current,
                KawaiiStudioBranding.Logo,
                KawaiiStudioBranding.Banner);

            using (new EditorGUI.DisabledGroupScope(isEncoding))
            {
                KawaiiStudioGUI.DrawSection(T("SOURCE"), KawaiiStudioGUI.AccentCyan, () =>
                {
                    DrawVideoInputSection();
                    DrawAudioSection();
                });

                KawaiiStudioGUI.DrawSection(T("FRAME & TIMING"), KawaiiStudioGUI.AccentPink, () =>
                {
                    DrawFrameSizeSection();
                    DrawTimeSection();
                    DrawFrameRateSection();
                });

                KawaiiStudioGUI.DrawSection(T("ADVANCED"), KawaiiStudioGUI.AccentPurple, () =>
                {
                    DrawAdvancedSettings();
                });

                KawaiiStudioGUI.DrawSection(T("OUTPUT"), KawaiiStudioGUI.AccentOrange, () =>
                {
                    DrawStatsSection();
                    DrawOutputSection();
                });
            }

            KawaiiStudioGUI.DrawSection(T("ACTIONS"), KawaiiStudioGUI.AccentGreen, () =>
            {
                DrawActionButtons();
                if (isEncoding)
                {
                    GUILayout.Space(6);
                    DrawProgressBar();
                }
            });

            KawaiiStudioGUI.DrawSection(T("CONVERSION LOG"), KawaiiStudioGUI.AccentBlue, () =>
            {
                DrawLog();
            });

            KawaiiStudioGUI.DrawFooter();

            GUILayout.EndScrollView();
        }

        private void DrawLogo()
        {
            if (logoTexture != null)
            {
                Rect logoRect = new Rect(10, 10, 60, 60);
                GUI.DrawTexture(logoRect, logoTexture, ScaleMode.ScaleToFit);
                
                Rect discordRect = new Rect(80, 20, 120, 40);
                if (GUI.Button(discordRect, "💬 Discord", discordButtonStyle))
                {
                    Application.OpenURL(DISCORD_URL);
                }
            }
        }
        
        private void DrawHeader()
        {
            GUILayout.Space(logoTexture != null ? 50 : 0);
            GUILayout.Label("⚡ VIDEO ANIMATOR v2.0 ⚡", headerStyle);
            
            GUIStyle subtitleStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.278f, 0.341f, 1f) }
            };
            GUILayout.Label("Convert Videos to Unity Texture Animations", subtitleStyle);
            
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(position.width - 40, 2), new Color(0.486f, 0.227f, 0.929f, 1f));
        }
        
        private void DrawVideoInputSection()
        {
            GUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            inputVideoPath = EditorGUILayout.TextField(T("Video"), inputVideoPath);
            if (EditorGUI.EndChangeCheck() && File.Exists(inputVideoPath))
            {
                AnalyzeVideo();
            }
            
            if (GUILayout.Button("...", GUILayout.Width(30), GUILayout.Height(18)))
            {
                BrowseVideoFile();
            }
            GUILayout.EndHorizontal();
            
            if (videoInfo.IsValid)
            {
                GUIStyle infoStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
                };
                GUILayout.Label("✓ " + TF("Duration: {0:F1}s | {1:F1} fps | {2}x{3}", videoInfo.Duration, videoInfo.FrameRate, videoInfo.FrameSize.x, videoInfo.FrameSize.y), infoStyle);
                if (!string.IsNullOrEmpty(videoInfo.Format))
                    GUILayout.Label(TF("Format: {0}", videoInfo.Format), infoStyle);
                if (videoInfo.Bitrate > 0)
                    GUILayout.Label(TF("Bitrate: {0}", FormatBitsPerSecond(videoInfo.Bitrate)), infoStyle);
                if (!string.IsNullOrEmpty(videoInfo.VideoCodec))
                    GUILayout.Label(TF("Video: {0}", videoInfo.VideoCodec), infoStyle);
                if (videoInfo.HasAudio)
                {
                    string audioLine = TF("Audio: {0}", videoInfo.AudioCodec);
                    if (videoInfo.AudioChannels > 0 || videoInfo.AudioSampleRate > 0)
                    {
                        string ch = videoInfo.AudioChannels > 0 ? $" {videoInfo.AudioChannels}ch" : string.Empty;
                        string sr = videoInfo.AudioSampleRate > 0 ? $" @ {videoInfo.AudioSampleRate} Hz" : string.Empty;
                        audioLine += ch + sr;
                    }
                    GUILayout.Label(audioLine, infoStyle);
                }
            }
        }
        
        private void DrawAudioSection()
        {
            audioClip = (AudioClip)EditorGUILayout.ObjectField(T("Audio"), audioClip, typeof(AudioClip), false);
        }
        
        private void DrawFrameSizeSection()
        {
            targetFrameSize = EditorGUILayout.Vector2IntField(T("Frame size"), targetFrameSize);
            if (videoInfo.IsValid)
            {
                targetFrameSize.x = Mathf.Clamp(targetFrameSize.x, 32, videoInfo.FrameSize.x);
                targetFrameSize.y = Mathf.Clamp(targetFrameSize.y, 32, videoInfo.FrameSize.y);
            }
        }
        
        private void DrawTimeSection()
        {
            if (!videoInfo.IsValid) return;
            
            EditorGUILayout.MinMaxSlider(T("Time"), ref timeStart, ref timeEnd, 0f, videoInfo.Duration);
            
            TimeSpan t1 = TimeSpan.FromSeconds(timeStart);
            TimeSpan t2 = TimeSpan.FromSeconds(timeEnd);
            timeStartStr = TF("Start position [{0:D2}:{1:D2}.{2:D3}]", t1.Minutes, t1.Seconds, t1.Milliseconds);
            timeEndStr = TF("End position [{0:D2}:{1:D2}.{2:D3}]", t2.Minutes, t2.Seconds, t2.Milliseconds);
            
            timeStart = EditorGUILayout.FloatField(timeStartStr, timeStart);
            timeEnd = EditorGUILayout.FloatField(timeEndStr, timeEnd);
        }
        
        private void DrawFrameRateSection()
        {
            if (videoInfo.IsValid)
            {
                frameRate = EditorGUILayout.Slider(T("Frame rate"), frameRate, 1f, videoInfo.FrameRate);
            }
            else
            {
                frameRate = EditorGUILayout.Slider(T("Frame rate"), frameRate, 1f, 60f);
            }
        }
        
        private void DrawAdvancedSettings()
        {
            showAdvancedSettings = EditorGUILayout.Foldout(showAdvancedSettings, T("Advanced settings"), true);
            if (showAdvancedSettings)
            {
                EditorGUI.indentLevel++;
                
                loopAnimation = EditorGUILayout.Toggle(T("Loop animation"), loopAnimation);
                useCrunchCompression = EditorGUILayout.Toggle(T("Crunch compression"), useCrunchCompression);
                
                useCustomMaterial = EditorGUILayout.Toggle(T("Use custom material"), useCustomMaterial);
                if (useCustomMaterial)
                {
                    EditorGUI.indentLevel++;
                    
                    EditorGUI.BeginChangeCheck();
                    customMaterial = (Material)EditorGUILayout.ObjectField(T("Material"), customMaterial, typeof(Material), false);
                    if (EditorGUI.EndChangeCheck())
                    {
                        customShaderTextures = GetCustomShaderTextures(customMaterial);
                        customShaderTexture = 0;
                    }
                    
                    if (customMaterial == null)
                    {
                        EditorGUILayout.HelpBox(T("If there is no custom material, KSVideoDecoder shader will be used"), MessageType.Info);
                    }
                    else if (customShaderTextures.Names.Length == 0)
                    {
                        EditorGUILayout.HelpBox(T("The shader has no 2D texture: the KSVideoDecoder shader will be used"), MessageType.Warning);
                    }
                    else
                    {
                        customShaderTexture = EditorGUILayout.Popup("Texture2D", customShaderTexture, customShaderTextures.Names);
                    }
                    
                    EditorGUI.indentLevel--;
                }
                
                saveAsJPEG = EditorGUILayout.Toggle(T("Save in JPEG"), saveAsJPEG);
                if (saveAsJPEG)
                {
                    EditorGUI.indentLevel++;
                    jpegQuality = EditorGUILayout.IntSlider(T("Quality"), jpegQuality, 1, 100);
                    EditorGUI.indentLevel--;
                }
                
                useAtlasMode = EditorGUILayout.Toggle(T("Use atlases"), useAtlasMode);
                
                EditorGUI.BeginDisabledGroup(!useAtlasMode);
                useSingleAtlas = EditorGUILayout.Toggle(T("Single atlas"), useSingleAtlas);
                limitAtlasSize = EditorGUILayout.Vector2IntField(T("Limit Atlas size"), limitAtlasSize);
                limitAtlasSize.x = Mathf.Clamp(limitAtlasSize.x, 512, MAX_TEXTURE_SIZE);
                limitAtlasSize.y = Mathf.Clamp(limitAtlasSize.y, 512, MAX_TEXTURE_SIZE);
                EditorGUI.BeginDisabledGroup(useSingleAtlas);
                maxAtlases = EditorGUILayout.IntSlider(new GUIContent(T("Max atlases"), T("Frames are scaled down so the whole video fits in this many atlases. 8 is a sane avatar budget; the KSVideoDecoder shader supports up to 64.")), maxAtlases, 1, MAX_ATLAS_COUNT);
                EditorGUI.EndDisabledGroup();
                EditorGUI.EndDisabledGroup();
                
                EditorGUI.indentLevel--;
            }
            
            CalculateAtlasLayout();
        }
        
        private void DrawStatsSection()
        {
            GUIStyle statsStyle = new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
            };
            
            EditorGUILayout.LabelField(TF("Total frames = {0}", totalFrames), statsStyle);
            
            if (useAtlasMode)
            {
                EditorGUILayout.LabelField(TF("Columns|Rows = {0}x{1}", slices.x, slices.y), statsStyle);
                EditorGUILayout.LabelField(TF("Result frame size = {0}x{1}", actualFrameSize.x, actualFrameSize.y), statsStyle);
                EditorGUILayout.LabelField(TF("Atlas size = {0}x{1}x{2}", atlasSize.x, atlasSize.y, atlasCount), statsStyle);
                if (actualFrameSize.x < targetFrameSize.x || actualFrameSize.y < targetFrameSize.y)
                    EditorGUILayout.HelpBox(TF("Frames scaled from {0}x{1} to {2}x{3} so the {4} frames fit in {5} atlas(es) of {6}x{7}. Raise \"Max atlases\" or the atlas size limit for sharper frames, shorten the clip or lower the frame rate for fewer of them.", targetFrameSize.x, targetFrameSize.y, actualFrameSize.x, actualFrameSize.y, totalFrames, atlasCount, limitAtlasSize.x, limitAtlasSize.y), MessageType.Info);
            }
            
            long vram = (long)atlasSize.x * atlasSize.y * atlasCount / 2;
            float vramMB = vram / (1024f * 1024f);
            EditorGUILayout.LabelField(TF("Using VRAM = {0}", FormatBytes(vram)), statsStyle);
            
            if (vramMB > 512f)
            {
                EditorGUILayout.HelpBox(T("Too much memory use. May cause performance drop on some systems. Try to reduce frame size, frame rate or length of strip"), MessageType.Warning);
            }
            
            if (atlasCount > MAX_ATLAS_COUNT && !useCustomMaterial)
            {
                EditorGUILayout.HelpBox(T("Too many textures (max 64). Use a custom material or a shorter video."), MessageType.Warning);
            }
        }
        
        private void DrawOutputSection()
        {
            GUILayout.BeginHorizontal();
            outputDirectory = EditorGUILayout.TextField(T("Output folder"), outputDirectory);
            if (GUILayout.Button("...", GUILayout.Width(30), GUILayout.Height(18)))
            {
                BrowseOutputFolder();
            }
            GUILayout.EndHorizontal();
        }
        
        private void DrawActionButtons()
        {
            bool canProcess = videoInfo.IsValid && totalFrames > 0 && !isEncoding;
            
            using (new EditorGUI.DisabledGroupScope(!canProcess))
            {
                GUILayout.BeginHorizontal();

                if (KawaiiStudioGUI.SecondaryButton(T("Preview"), GUILayout.MinWidth(120), GUILayout.ExpandWidth(false), GUILayout.Height(40)))
                {
                    PreviewVideo();
                }

                if (KawaiiStudioGUI.ActionButton("▶  " + T("Create Animation"), KawaiiStudioGUI.AccentPink))
                {
                    StartConversion();
                }

                GUILayout.EndHorizontal();
            }
        }
        
        private void DrawProgressBar()
        {
            Rect rect = GUILayoutUtility.GetRect(position.width - 40, 24);
            float progress = totalFrames > 0 ? (float)(currentFrame + 1) / totalFrames : 0f;
            int percents = Mathf.FloorToInt(progress * 100f);
            EditorGUI.ProgressBar(rect, progress, TF("{0}% Frame {1}/{2}", percents, currentFrame + 1, totalFrames));
        }
        
        private void DrawLog()
        {
            // Header now comes from the enclosing coloured section; just the log body here.
            logScrollPosition = GUILayout.BeginScrollView(logScrollPosition, GUILayout.Height(120));
            GUILayout.Label(string.IsNullOrEmpty(logOutput) ? T("No output yet.") : logOutput, logStyle);
            GUILayout.EndScrollView();
        }
        
        private void DrawFooter()
        {
            GUIStyle footerStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 10,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.278f, 0.341f, 1f) }
            };
            
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(position.width - 40, 1), new Color(0.486f, 0.227f, 0.929f, 1f));
            GUILayout.Label("★ Kawaii Studio ★", footerStyle);
        }
        
        // ========== LOGIQUE ==========
        private void AddLog(string message)
        {
            logOutput += message + "\n";
            logScrollPosition = new Vector2(0, float.MaxValue);
            Repaint();
        }
        
        private void BrowseVideoFile()
        {
            string path = EditorUtility.OpenFilePanel(T("Select Video"), lastOpenedDirectory, "mp4,m4v,webm,mkv,mov,ogv,swf,flv,3gp,mjpeg,avi,ts,gif");
            if (!string.IsNullOrEmpty(path))
            {
                inputVideoPath = path;
                lastOpenedDirectory = Path.GetDirectoryName(path);
                AnalyzeVideo();
            }
        }
        
        private void BrowseOutputFolder()
        {
            string folder = EditorUtility.SaveFolderPanel(T("Save to"), string.IsNullOrEmpty(outputDirectory) ? "Assets" : outputDirectory, "");
            if (!string.IsNullOrEmpty(folder))
            {
                if (folder.StartsWith(Application.dataPath))
                {
                    outputDirectory = "Assets" + folder.Substring(Application.dataPath.Length);
                }
                else
                {
                    EditorUtility.DisplayDialog(T("Invalid folder path"), T("Selected folder must be in unity assets"), "Ok");
                }
            }
        }
        
        private void AnalyzeVideo()
        {
            if (!File.Exists(inputVideoPath))
                return;
            
            AddLog("╔════════════════════════════════════");
            AddLog("🔍 " + T("Analyzing video..."));
            
            videoInfo = GetVideoInfo(inputVideoPath);
            
            if (videoInfo.IsValid)
            {
                timeStart = 0f;
                timeEnd = videoInfo.Duration;
                frameRate = Mathf.Min(30f, videoInfo.FrameRate);

                // the frame size follows the video (3.4.1; it stayed at 512x512 before): the atlas
                // packer scales it down later when the frames do not fit the atlas limit
                if (videoInfo.FrameSize.x > 0 && videoInfo.FrameSize.y > 0)
                    targetFrameSize = videoInfo.FrameSize;

                // the overlay material of the workspace is the default custom material
                AutoPickCustomMaterial();

                // MODIFIÉ : Créer le chemin dans Assets/Kawaii Studio/Videos/NomVideo
                string videoName = OutputName();
                outputDirectory = DEFAULT_OUTPUT_PATH + "/" + videoName;

                AddLog("✓ " + TF("Video: {0}x{1}", videoInfo.Width, videoInfo.Height));
                AddLog("✓ " + TF("Duration: {0:F2}s", videoInfo.Duration));
                AddLog("✓ " + TF("Frame Rate: {0:F3} FPS (target {1:F3})", videoInfo.FrameRate, frameRate));
                AddLog("✓ " + TF("Frame size set to {0}x{1}", targetFrameSize.x, targetFrameSize.y));
                if (useCustomMaterial && customMaterial != null)
                    AddLog("✓ " + TF("Custom material: {0} ({1})", customMaterial.name, (customMaterial.shader != null ? customMaterial.shader.name : T("no shader"))));
                else
                    AddLog("✓ " + T("Output: quad with the KSVideoDecoder material (tick \"Use custom material\" for the screen overlay)"));
                AddLog("📁 " + TF("Output: {0}", outputDirectory));
                AddLog("╚════════════════════════════════════");
            }
            else
            {
                AddLog("✗ " + T("Failed to analyze video!"));
                AddLog("╚════════════════════════════════════");
            }
        }
        
        /// <summary>
        /// The base name of everything the conversion writes: the video's file name, cut down only when the full
        /// path of "<output>/<name>/<name> Atlas 00.png" would pass Windows' 260-character limit (File.WriteAllBytes
        /// then fails with "could not find a part of the path"). A name that fits is never changed, so a conversion
        /// re-run over an existing folder keeps its files and their GUIDs.
        /// </summary>
        private string OutputName()
        {
            string name = KawaiiStudioPaths.SafeName(Path.GetFileNameWithoutExtension(inputVideoPath ?? ""));
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string parent = outputDirectory != null && outputDirectory.StartsWith("Assets/") && !outputDirectory.EndsWith("/" + name, StringComparison.Ordinal)
                ? outputDirectory : DEFAULT_OUTPUT_PATH;
            while (name.Length > 16 && Path.Combine(root, parent, name, name + " Atlas 00.png").Length > 250)
                name = name.Substring(0, name.Length - 8).TrimEnd();
            return name;
        }

        /// <summary>
        /// The "Material" field of "Use custom material" is prefilled with the workspace's "Video Screen
        /// Overlay" (KSScreenShader), so ticking the box is one click -- but the box stays OFF: the default
        /// output is a quad with the KSVideoDecoder material (3.4.1 switched the overlay on by itself and
        /// every new video came out as a full-screen overlay). Nothing is touched when a material is set.
        /// </summary>
        private void AutoPickCustomMaterial()
        {
            if (customMaterial != null) return;
            Material overlay = KawaiiStudioPaths.Material(OVERLAY_MATERIAL);
            if (overlay == null) return;
            var textures = GetCustomShaderTextures(overlay);
            if (textures.Names.Length == 0) return;
            customMaterial = overlay;
            customShaderTextures = textures;
            customShaderTexture = 0;
        }

        private VideoInfo GetVideoInfo(string filename)
        {
            string ffprobePath = ResolveFFProbe();
            if (string.IsNullOrEmpty(ffprobePath))
            {
                AddLog("✗ " + T("ffprobe not found! Please install FFmpeg/ffprobe or add it to PATH."));
                return new VideoInfo();
            }

            // 1) Infos vidéo (stream v:0)
            string argsVideo = $"-v error -select_streams v:0 -show_entries stream=width,height,r_frame_rate,duration,codec_name -of default=noprint_wrappers=1:nokey=0 \"{filename}\"";
            // 2) Infos audio (stream a:0)
            string argsAudio = $"-v error -select_streams a:0 -show_entries stream=codec_name,channels,sample_rate -of default=noprint_wrappers=1:nokey=0 \"{filename}\"";
            // 3) Infos format global
            string argsFormat = $"-v error -show_entries format=format_name,bit_rate,duration -of default=noprint_wrappers=1:nokey=0 \"{filename}\"";

            string outVideo = RunTool(ffprobePath, argsVideo, out string errVideo, 6000);
            string outAudio = RunTool(ffprobePath, argsAudio, out string errAudio, 4000);
            string outFormat = RunTool(ffprobePath, argsFormat, out string errFormat, 4000);

            if (!string.IsNullOrEmpty(errVideo)) AddLog($"ffprobe v: {errVideo}");
            if (!string.IsNullOrEmpty(errAudio)) AddLog($"ffprobe a: {errAudio}");
            if (!string.IsNullOrEmpty(errFormat)) AddLog($"ffprobe f: {errFormat}");

            // Parse vidéo
            int width = GetValueFromKv(outVideo, "width").AsInt();
            int height = GetValueFromKv(outVideo, "height").AsInt();
            string rr = GetValueFromKv(outVideo, "r_frame_rate");
            float fps = ParseFps(rr);
            float durationV = GetValueFromKv(outVideo, "duration").AsFloat();
            string vcodec = GetValueFromKv(outVideo, "codec_name");

            // Parse format
            float durationF = GetValueFromKv(outFormat, "duration").AsFloat();
            string fmt = GetValueFromKv(outFormat, "format_name");
            long br = GetValueFromKv(outFormat, "bit_rate").AsLong();

            // Parse audio
            string acodec = GetValueFromKv(outAudio, "codec_name");
            int ach = GetValueFromKv(outAudio, "channels").AsInt();
            int asr = GetValueFromKv(outAudio, "sample_rate").AsInt();

            float duration = durationV > 0 ? durationV : durationF;

            if (width > 0 && height > 0 && fps > 0 && duration > 0)
            {
                var info = new VideoInfo(duration, fps, width, height)
                {
                    Format = fmt,
                    VideoCodec = vcodec,
                    AudioCodec = acodec,
                    AudioChannels = ach,
                    AudioSampleRate = asr,
                    Bitrate = br,
                    HasAudio = !string.IsNullOrEmpty(acodec) || ach > 0 || asr > 0
                };
                return info;
            }

            AddLog("✗ " + TF("Could not parse video info (w={0},h={1},fps={2},dur={3}).", width, height, fps, duration));
            return new VideoInfo();
        }

        private string ResolveFFProbe()
        {
            try
            {
                var candidates = new List<string>();
                if (!string.IsNullOrEmpty(ffmpegPath))
                {
                    candidates.Add(Path.Combine(ffmpegPath, "ffprobe.exe"));
                    candidates.Add(Path.Combine(ffmpegPath, "bin", "ffprobe.exe"));
                    candidates.Add(Path.Combine(ffmpegPath, "ffprobe"));
                    candidates.Add(Path.Combine(ffmpegPath, "bin", "ffprobe"));
                }
                foreach (var c in candidates)
                {
                    if (File.Exists(c)) return c;
                }
                // where ffprobe (PATH)
                var psi = new ProcessStartInfo("cmd.exe", "/c where ffprobe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(2000);
                    var line = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (!string.IsNullOrEmpty(line) && File.Exists(line)) return line.Trim();
                }
            }
            catch { }
            return "ffprobe"; // laisser l'OS résoudre (échec si non présent)
        }

        private string RunTool(string fileName, string arguments, out string stderr, int timeoutMs)
        {
            stderr = null;
            try
            {
                var psi = new ProcessStartInfo(fileName, arguments)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        stderr = TF("Could not start '{0}'.", fileName);
                        return string.Empty;
                    }

                    // Drain stderr asynchronously while stdout is read on this thread.
                    // Reading stdout to completion first and only then stderr deadlocks as
                    // soon as the child fills the ~4 KB stderr pipe buffer: it blocks writing
                    // stderr, therefore never closes stdout, so ReadToEnd() never returns and
                    // the WaitForExit timeout below is never reached - the editor hangs for good.
                    StringBuilder errorBuilder = new StringBuilder();
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) errorBuilder.AppendLine(e.Data); };
                    p.BeginErrorReadLine();

                    string stdout = p.StandardOutput.ReadToEnd();

                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        errorBuilder.AppendLine("(timeout)");
                    }
                    else
                    {
                        // Lets the async stderr handler flush; the process has already exited.
                        p.WaitForExit();
                    }

                    stderr = errorBuilder.ToString();
                    return stdout;
                }
            }
            catch (Exception e)
            {
                stderr = e.Message;
                return string.Empty;
            }
        }

        private string GetValueFromKv(string output, string key)
        {
            if (string.IsNullOrEmpty(output)) return null;
            // lignes de type: key=value
            using (var sr = new StringReader(output))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    if (!string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) continue;
                    return line.Substring(eq + 1).Trim();
                }
            }
            return null;
        }

        private float ParseFps(string fraction)
        {
            if (string.IsNullOrEmpty(fraction)) return 0f;
            if (fraction.Contains("/"))
            {
                var parts = fraction.Split('/');
                if (parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float num) && float.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float den) && den != 0)
                    return num / den;
            }
            if (float.TryParse(fraction, NumberStyles.Any, CultureInfo.InvariantCulture, out float v)) return v;
            return 0f;
        }

        private string GetFFMPEGExecutable(string name)
        {
            // <folder>/ffmpeg.exe, <folder>/bin/ffmpeg.exe (the layout of the official zips), or the unix names
            string exePath = Path.Combine(ffmpegPath, name + ".exe");
            foreach (string candidate in new[]
            {
                exePath, Path.Combine(ffmpegPath, "bin", name + ".exe"),
                Path.Combine(ffmpegPath, name), Path.Combine(ffmpegPath, "bin", name),
            })
            {
                if (File.Exists(candidate))
                    return candidate;
            }

            return exePath;
        }
        
        private float ParseFloatFromJson(string json, string key)
        {
            string pattern = $"\"{key}\"\\s*:\\s*\"?([0-9\\.]+)\"?";
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(json, pattern);
            if (match.Success)
            {
                return float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            return 0f;
        }

        private float ParseFrameRateFromJson(string json)
        {
            string pattern = "\"r_frame_rate\"\\s*:\\s*\"([0-9]+)/([0-9]+)\"";
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(json, pattern);
            if (match.Success)
            {
                float numerator = float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                float denominator = float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                return numerator / denominator;
            }
            return 0f;
        }
        
        private int ParseIntFromJson(string json, string key)
        {
            string pattern = $"\"{key}\"\\s*:\\s*([0-9]+)";
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(json, pattern);
            if (match.Success)
            {
                return int.Parse(match.Groups[1].Value);
            }
            return 0;
        }

        private string ParseStringFromJson(string json, string key)
        {
            string pattern = $"\"{key}\"\\s*:\\s*\"([^\"]+)\"";
            var match = System.Text.RegularExpressions.Regex.Match(json, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success) return match.Groups[1].Value;
            return null;
        }

        private long ParseLongFromJson(string json, string key)
        {
            string pattern = $"\"{key}\"\\s*:\\s*\"?([0-9]+)\"?";
            var match = System.Text.RegularExpressions.Regex.Match(json, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && long.TryParse(match.Groups[1].Value, out long val)) return val;
            return 0;
        }

        private string ExtractStreamValue(string json, string streamType, string key)
        {
            // Cherche un bloc de stream contenant codec_type: streamType puis extrait la clé demandée
            string pattern = $"\"codec_type\"\\s*:\\s*\"{streamType}\"[\\s\\S]*?\"{key}\"\\s*:\\s*\"?([^\\\",\\}}\\n]+)\"?";
            var match = System.Text.RegularExpressions.Regex.Match(json, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success) return match.Groups[1].Value;
            return null;
        }

        private int ParseIntFromStream(string json, string streamType, string key)
        {
            var s = ExtractStreamValue(json, streamType, key);
            if (string.IsNullOrEmpty(s)) return 0;
            // sample_rate peut être string
            if (int.TryParse(s, out int val)) return val;
            return 0;
        }

        private string FormatBitsPerSecond(long bps)
        {
            if (bps >= 1_000_000)
                return $"{(bps / 1_000_000f):0.##} Mb/s";
            if (bps >= 1_000)
                return $"{(bps / 1_000f):0.##} kb/s";
            return bps + " b/s";
        }

        private string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "\n...";
        }
        
        private void CalculateAtlasLayout()
        {
            if (!videoInfo.IsValid)
                return;
            
            timeStart = Mathf.Clamp(timeStart, 0f, videoInfo.Duration);
            timeEnd = Mathf.Clamp(timeEnd, timeStart, videoInfo.Duration);
            totalFrames = Mathf.CeilToInt((timeEnd - timeStart) * frameRate);
            
            if (totalFrames <= 0 || targetFrameSize.x <= 0 || targetFrameSize.y <= 0)
                return;
            
            if (!useAtlasMode)
            {
                actualFrameSize = AlignToMultipleOf4(targetFrameSize);
                atlasCount = totalFrames;
                slices = Vector2Int.one;
                atlasSize = actualFrameSize;
                framesPerAtlas = 1;
                return;
            }
            
            if (useSingleAtlas)
            {
                atlasCount = 1;
                actualFrameSize = PackSingleAtlas(targetFrameSize, limitAtlasSize, totalFrames, out slices);
            }
            else
            {
                actualFrameSize = ComputePackedFrameSize(targetFrameSize, limitAtlasSize, totalFrames, out slices, out atlasCount);
            }
            
            atlasSize = Vector2Int.Scale(slices, actualFrameSize);
            framesPerAtlas = slices.x * slices.y;
        }
        
        private Vector2Int PackSingleAtlas(Vector2Int frameSize, Vector2Int limitAtlasSize, int frames, out Vector2Int slices)
        {
            float aspect = (float)frameSize.x / frameSize.y;
            slices = Vector2Int.zero;

            // A frame larger than the atlas limit yields 0 slices, which then divides by
            // zero below. One slice is the only meaningful floor.
            slices.x = Mathf.Max(1, limitAtlasSize.x / frameSize.x);
            slices.y = Mathf.Max(1, limitAtlasSize.y / frameSize.y);
            int framesPerAtlas = slices.x * slices.y;

            if (frames > framesPerAtlas)
            {
                slices.x = Mathf.Max(1, Mathf.RoundToInt(Mathf.Sqrt(frames / aspect)));
                slices.y = Mathf.Max(1, Mathf.CeilToInt((float)frames / slices.x));

                frameSize.x = limitAtlasSize.x / slices.x;
                frameSize.y = limitAtlasSize.y / slices.y;
            }
            else
            {
                int minPerimeter = int.MaxValue;
                int minEmptySprites = int.MaxValue;
                Vector2Int bestCounts = Vector2Int.one;

                int minColumns = (frames - 1) / slices.y + 1;
                for (int x = minColumns; x <= slices.x; x++)
                {
                    int y = (frames - 1) / x + 1;
                    int emptySprites = x * y - frames;
                    int perimeter = x * frameSize.x + y * frameSize.y;
                    if (emptySprites < minEmptySprites || (emptySprites == minEmptySprites && perimeter < minPerimeter))
                    {
                        bestCounts.x = x;
                        bestCounts.y = y;
                        minEmptySprites = emptySprites;
                        minPerimeter = perimeter;
                    }
                }
                slices = bestCounts;
            }
            
            int strideX = LCM(slices.x, 4);
            int strideY = LCM(slices.y, 4);

            frameSize.x = frameSize.x * slices.x / strideX * strideX / slices.x;
            frameSize.y = frameSize.y * slices.y / strideY * strideY / slices.y;

            return frameSize;
        }
        
        private Vector2Int ComputePackedFrameSize(Vector2Int frameSize, Vector2Int limitAtlasSize, int totalFrames, out Vector2Int slices, out int atlases)
        {
            slices = Vector2Int.zero;
            // Same guard as PackSingleAtlas: a frame bigger than the atlas limit gave
            // framesPerAtlas == 0 and threw DivideByZeroException on the next line.
            slices.x = Mathf.Max(1, limitAtlasSize.x / frameSize.x);
            slices.y = Mathf.Max(1, limitAtlasSize.y / frameSize.y);
            int framesPerAtlas = slices.x * slices.y;
            atlases = (totalFrames - 1) / framesPerAtlas + 1;

            // The budget: a 100 s video at full resolution used to come out as 800+ atlases (3.4.0 and the
            // tool before it) -- unusable, and the decoder shader stops at 64. The frame shrinks, aspect
            // kept, until the whole video fits in maxAtlases.
            int budget = Mathf.Clamp(maxAtlases, 1, MAX_ATLAS_COUNT);
            for (int guard = 0; guard < 64 && atlases > budget; guard++)
            {
                float k = Mathf.Sqrt((float)budget / atlases) * 0.97f;
                frameSize.x = Mathf.Max(8, (int)(frameSize.x * k) & ~3);
                frameSize.y = Mathf.Max(8, (int)(frameSize.y * k) & ~3);
                slices.x = Mathf.Max(1, limitAtlasSize.x / frameSize.x);
                slices.y = Mathf.Max(1, limitAtlasSize.y / frameSize.y);
                framesPerAtlas = slices.x * slices.y;
                atlases = (totalFrames - 1) / framesPerAtlas + 1;
            }

            if (atlases <= 8)
            {
                int minPerimeter = int.MaxValue;
                int minEmptySprites = int.MaxValue;
                int bestAtlasCount = int.MaxValue;
                Vector2Int bestCounts = Vector2Int.one;
                
                for (int s = atlases; s <= 8; s++)
                {
                    int frames = (totalFrames - 1) / s + 1;
                    int minColumns = (frames - 1) / slices.y + 1;
                    for (int x = minColumns; x <= slices.x; x++)
                    {
                        int y = (frames - 1) / x + 1;
                        int emptySprites = x * y * s - totalFrames;
                        int perimeter = x * frameSize.x + y * frameSize.y + s * frameSize.x * frameSize.y;
                        if (emptySprites < minEmptySprites || (emptySprites == minEmptySprites && perimeter < minPerimeter))
                        {
                            bestCounts.x = x;
                            bestCounts.y = y;
                            bestAtlasCount = s;
                            minEmptySprites = emptySprites;
                            minPerimeter = perimeter;
                        }
                    }
                }
                atlases = bestAtlasCount;
                slices = bestCounts;
            }
            
            int strideX = LCM(slices.x, 4);
            int strideY = LCM(slices.y, 4);

            frameSize.x = frameSize.x * slices.x / strideX * strideX / slices.x;
            frameSize.y = frameSize.y * slices.y / strideY * strideY / slices.y;

            return frameSize;
        }
        
        private Vector2Int AlignToMultipleOf4(Vector2Int size)
        {
            return new Vector2Int(
                Mathf.RoundToInt(size.x / 4.0f) * 4,
                Mathf.RoundToInt(size.y / 4.0f) * 4
            );
        }
        
        private int GCD(int x, int y)
        {
            // The subtractive form looped forever whenever either argument was 0 or
            // negative (GCD(0,4) never terminates), hard-freezing the editor.
            x = Mathf.Abs(x);
            y = Mathf.Abs(y);
            while (y != 0)
            {
                int remainder = x % y;
                x = y;
                y = remainder;
            }
            return x;
        }

        private int LCM(int x, int y)
        {
            int gcd = GCD(x, y);
            // Callers divide by the result, so never return 0.
            if (gcd == 0) return 1;
            return Mathf.Max(1, Mathf.Abs(x * y) / gcd);
        }
        
        private void PreviewVideo()
        {
            string ffplayPath = GetFFMPEGExecutable("ffplay");
            
            if (!File.Exists(ffplayPath))
            {
                AddLog("✗ " + T("ffplay not found!"));
                EditorUtility.DisplayDialog(T("Preview Error"), 
                    TF("ffplay not found at:\n{0}\n\nMake sure FFMPEG is installed correctly.", ffmpegPath), 
                    "OK");
                return;
            }
            
            string filename = EscapeFilterGraph(EscapeFilterOption(inputVideoPath));
            string arguments;
            
            if (audioClip != null)
            {
                string audioFilename = EscapeFilterGraph(EscapeFilterOption(AssetDatabase.GetAssetPath(audioClip)));
                arguments = string.Format(CultureInfo.InvariantCulture,
                    "-window_title Preview -volume 25 -f lavfi \"movie={0}:sp={1}, fps={5}:round=down, scale={3}x{4}, loop=-1:size={2}, setpts=N/({5}*TB)[out0]; amovie=filename={6}:loop=0, asetpts=N/SR/TB[out1]\"",
                    filename, timeStart, totalFrames, actualFrameSize.x, actualFrameSize.y, frameRate, audioFilename);
            }
            else
            {
                arguments = string.Format(CultureInfo.InvariantCulture,
                    "-window_title Preview -volume 25 -f lavfi \"movie={0}:sp={1}, fps={5}:round=down, scale={3}x{4}, loop=-1:size={2}, setpts=N/({5}*TB)\"",
                    filename, timeStart, totalFrames, actualFrameSize.x, actualFrameSize.y, frameRate);
            }
            
            try
            {
                Process ffplay = new Process();
                ffplay.StartInfo.FileName = ffplayPath;
                ffplay.StartInfo.Arguments = arguments;
                ffplay.StartInfo.WorkingDirectory = Environment.CurrentDirectory;
                ffplay.StartInfo.UseShellExecute = false;
                ffplay.StartInfo.CreateNoWindow = true;
                ffplay.Start();
                
                AddLog("▶ " + T("Preview started!"));
            }
            catch (Exception ex)
            {
                AddLog("✗ " + TF("Preview error: {0}", ex.Message));
            }
        }
        
        private void StartConversion()
        {
            if (!videoInfo.IsValid)
            {
                EditorUtility.DisplayDialog(T("Error"), T("Please select a valid video file first!"), "OK");
                return;
            }
            
            if (string.IsNullOrEmpty(outputDirectory))
            {
                EditorUtility.DisplayDialog(T("Error"), T("Please select a valid output folder in Assets!"), "OK");
                return;
            }
            
            AddLog("╔════════════════════════════════════");
            AddLog("🚀 " + T("Starting video conversion..."));
            AddLog("🎹 " + TF("Input: {0}", Path.GetFileName(inputVideoPath)));
            AddLog("⏱️ " + TF("Duration: {0}", FormatTime(timeEnd - timeStart)));
            AddLog("📊 " + TF("Frames: {0} @ {1} fps", totalFrames, frameRate));
            AddLog("╚════════════════════════════════════");
            
            CalculateAtlasLayout();
            if (useAtlasMode && atlasCount > MAX_ATLAS_COUNT && !(useCustomMaterial && customMaterial != null))
            {
                AddLog("✗ " + TF("{0} atlases: the KSVideoDecoder shader plays at most {1}. Lower \"Max atlases\", shorten the clip or use a custom material.", atlasCount, MAX_ATLAS_COUNT));
                if (!headless) EditorUtility.DisplayDialog(T("Too many atlases"), TF("{0} atlases would be needed; the KSVideoDecoder shader plays at most {1}.\n\nLower \"Max atlases\" (frames get smaller), shorten the clip, lower the frame rate, or use a custom material.", atlasCount, MAX_ATLAS_COUNT), "OK");
                return;
            }

            SetupConversion();

            if (useAtlasMode)
            {
                StartAtlasConversion();
            }
            else
            {
                StartFrameConversion();
            }
        }
        
        private void SetupConversion()
        {
            string videoName = OutputName();
            
            // MODIFIÉ : S'assurer que outputDirectory pointe vers Assets/Kawaii Studio/Videos/NomVideo
            if (!outputDirectory.Contains(videoName))
            {
                outputDirectory = DEFAULT_OUTPUT_PATH + "/" + videoName;
            }
            
            // the output folder, created level by level through the AssetDatabase
            outputDirectory = KawaiiStudioPaths.EnsureFolder(outputDirectory);
            
            // MODIFIÉ : Les fichiers sont maintenant dans le dossier de la vidéo
            string basePath = outputDirectory + "/" + videoName;
            
            // Créer les textures placeholder
            atlasPaths.Clear();
            string extension = saveAsJPEG ? "jpg" : "png";
            byte[] placeholderBytes = saveAsJPEG ? Texture2D.blackTexture.EncodeToJPG(jpegQuality) : Texture2D.blackTexture.EncodeToPNG();
            
            for (int i = 0; i < atlasCount; i++)
            {
                string atlasPath = $"{basePath} Atlas {i}.{extension}";
                File.WriteAllBytes(atlasPath, placeholderBytes);
                atlasPaths.Add(atlasPath);
            }
            
            AssetDatabase.Refresh();
            
            // Configurer les importeurs de texture
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in atlasPaths)
                {
                    TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
                    if (importer != null)
                    {
                        importer.alphaSource = TextureImporterAlphaSource.None;
                        importer.npotScale = TextureImporterNPOTScale.None;
                        importer.wrapMode = TextureWrapMode.Clamp;
                        importer.maxTextureSize = MAX_TEXTURE_SIZE;
                        importer.crunchedCompression = useCrunchCompression;
                        importer.compressionQuality = 100;
                        importer.mipmapEnabled = generateMipmaps;
                        importer.SaveAndReimport();
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }
        
        private void StartAtlasConversion()
        {
            string ffmpegExe = GetFFMPEGExecutable("ffmpeg");
            if (!File.Exists(ffmpegExe))
            {
                AddLog("✗ " + T("ffmpeg not found!"));
                return;
            }
            
            string arguments = string.Format(CultureInfo.InvariantCulture,
                "-nostdin -ss {1} -to {2} -i \"{0}\" -filter_complex \"fps=fps={5}, format=pix_fmts=rgb24, scale={3}x{4}:flags=area:out_range=full, vflip\" -f rawvideo -frames {6} pipe:1",
                inputVideoPath, timeStart, timeEnd, actualFrameSize.x, actualFrameSize.y, frameRate, totalFrames);
            
            try
            {
                ffmpegProcess = new Process();
                ffmpegProcess.StartInfo.FileName = ffmpegExe;
                ffmpegProcess.StartInfo.Arguments = arguments;
                ffmpegProcess.StartInfo.CreateNoWindow = true;
                ffmpegProcess.StartInfo.UseShellExecute = false;
                ffmpegProcess.StartInfo.RedirectStandardOutput = true;
                ffmpegProcess.StartInfo.RedirectStandardError = true;
                ffmpegProcess.StartInfo.WorkingDirectory = Environment.CurrentDirectory;
                ffmpegProcess.EnableRaisingEvents = true;
                ffmpegProcess.ErrorDataReceived += OnFFMPEGError;
                ffmpegProcess.Exited += OnFFMPEGExited;
                
                ffmpegProcess.Start();
                ffmpegProcess.BeginErrorReadLine();
                
                ffmpegStream = ffmpegProcess.StandardOutput.BaseStream;
                
                outputTexture = new Texture2D(atlasSize.x, atlasSize.y, TextureFormat.RGB24, false);
                ClearCurrentAtlas();
                
                frameBuffer = new Color32[actualFrameSize.x * actualFrameSize.y];
                imageDataBuffer = new byte[actualFrameSize.x * actualFrameSize.y * 3];
                
                isEncoding = true;
                currentAtlas = 0;
                currentFrame = -1;
                
                EditorApplication.update += UpdateFFMPEGEncoding;
                
                AddLog("▶ " + T("Atlas conversion started..."));
            }
            catch (Exception ex)
            {
                AddLog("✗ " + TF("FFMPEG error: {0}", ex.Message));
                StopEncoding();
            }
        }
        
        private void StartFrameConversion()
        {
            string ffmpegExe = GetFFMPEGExecutable("ffmpeg");
            string extension = saveAsJPEG ? "jpg" : "png";
            string quality = saveAsJPEG ? $"-qscale:v {QualityToQScale(jpegQuality)}" : "";
            
            string videoName = OutputName();
            string arguments = string.Format(CultureInfo.InvariantCulture,
                "-nostdin -y -ss {1} -to {2} -i \"{0}\" -filter_complex \"fps=fps={5}, format=pix_fmts=rgb24, scale={3}x{4}:flags=area:out_range=full\" -f image2 -start_number 0 -frames {6} {7} \"{8}/{9} Atlas %d.{10}\"",
                inputVideoPath, timeStart, timeEnd, actualFrameSize.x, actualFrameSize.y, frameRate, totalFrames, quality, outputDirectory, videoName, extension);
            
            try
            {
                ffmpegProcess = new Process();
                ffmpegProcess.StartInfo.FileName = ffmpegExe;
                ffmpegProcess.StartInfo.Arguments = arguments;
                ffmpegProcess.StartInfo.CreateNoWindow = true;
                ffmpegProcess.StartInfo.UseShellExecute = false;
                ffmpegProcess.StartInfo.RedirectStandardOutput = true;
                ffmpegProcess.StartInfo.RedirectStandardError = true;
                ffmpegProcess.StartInfo.WorkingDirectory = Environment.CurrentDirectory;
                ffmpegProcess.EnableRaisingEvents = true;
                ffmpegProcess.ErrorDataReceived += OnFFMPEGError;
                ffmpegProcess.Exited += OnFFMPEGFrameExited;
                
                ffmpegProcess.Start();
                ffmpegProcess.BeginErrorReadLine();
                
                isEncoding = true;
                
                AddLog("▶ " + T("Frame conversion started..."));
            }
            catch (Exception ex)
            {
                AddLog("✗ " + TF("FFMPEG error: {0}", ex.Message));
                StopEncoding();
            }
        }
        
        private void UpdateFFMPEGEncoding()
        {
            if (!isEncoding || ffmpegProcess == null || ffmpegStream == null)
                return;
            
            int bytesPerFrame = imageDataBuffer.Length;
            float updateStartTime = Time.realtimeSinceStartup;
            
            do
            {
                int position = 0;
                int bytes = 0;
                
                try
                {
                    while (position < bytesPerFrame)
                    {
                        bytes = ffmpegStream.Read(imageDataBuffer, position, bytesPerFrame - position);
                        if (bytes == 0)
                            break;
                        position += bytes;
                    }
                }
                catch (Exception ex)
                {
                    AddLog("✗ " + TF("Stream read error: {0}", ex.Message));
                    StopEncoding();
                    return;
                }
                
                bool endOfStream = bytes == 0;
                bool flushAtlas = false;
                
                if (position == bytesPerFrame)
                {
                    currentFrame++;
                    
                    for (int i = 0, j = 0; j < bytesPerFrame; i++, j += 3)
                    {
                        frameBuffer[i].r = imageDataBuffer[j];
                        frameBuffer[i].g = imageDataBuffer[j + 1];
                        frameBuffer[i].b = imageDataBuffer[j + 2];
                        frameBuffer[i].a = 255;
                    }
                    
                    endOfStream = endOfStream || (currentFrame + 1) >= totalFrames;
                    
                    int frameIndex = currentFrame % framesPerAtlas;
                    int column = frameIndex % slices.x;
                    int row = slices.y - 1 - frameIndex / slices.x;
                    
                    outputTexture.SetPixels32(column * actualFrameSize.x, row * actualFrameSize.y, actualFrameSize.x, actualFrameSize.y, frameBuffer, 0);
                    
                    flushAtlas = (frameIndex + 1) % framesPerAtlas == 0;
                }
                
                if (flushAtlas || endOfStream)
                {
                    FlushCurrentAtlas(endOfStream);
                }
                
                if (endOfStream)
                {
                    return;
                }
                
            } while ((Time.realtimeSinceStartup - updateStartTime) < 1f / 20f);
            
            Repaint();
        }
        
        private void FlushCurrentAtlas(bool endOfStream)
        {
            try
            {
                outputTexture.Apply();
                
                byte[] bytes;
                if (saveAsJPEG)
                {
                    bytes = outputTexture.EncodeToJPG(jpegQuality);
                }
                else
                {
                    bytes = outputTexture.EncodeToPNG();
                }
                
                File.WriteAllBytes(atlasPaths[currentAtlas], bytes);
                AddLog("✓ " + TF("Atlas {0}/{1} saved", currentAtlas + 1, atlasCount));
                
                if (endOfStream)
                {
                    StopEncoding();
                    if (headless)
                    {
                        AssetDatabase.Refresh();
                        AddLog("✅ " + T("Atlas conversion completed!"));
                        FinalizeConversion();
                    }
                    else
                    {
                        EditorApplication.delayCall += () =>
                        {
                            AssetDatabase.Refresh();
                            AddLog("✅ " + T("Atlas conversion completed!"));
                            FinalizeConversion();
                        };
                    }
                }
                else
                {
                    ClearCurrentAtlas();
                    currentAtlas++;
                }
            }
            catch (Exception ex)
            {
                AddLog("✗ " + TF("Error flushing atlas: {0}", ex.Message));
                StopEncoding();
            }
        }
        
        private Color32[] _blackAtlas;

        private void ClearCurrentAtlas()
        {
            int n = atlasSize.x * atlasSize.y;
            if (_blackAtlas == null || _blackAtlas.Length != n) _blackAtlas = new Color32[n];
            outputTexture.SetPixels32(_blackAtlas);
        }
        
        private void StopEncoding()
        {
            isEncoding = false;
            currentFrame = 0;
            
            EditorApplication.update -= UpdateFFMPEGEncoding;
            
            if (ffmpegProcess != null)
            {
                try
                {
                    if (!ffmpegProcess.HasExited)
                        ffmpegProcess.Kill();
                    ffmpegProcess.Dispose();
                }
                catch { }
                ffmpegProcess = null;
            }
            
            if (ffmpegStream != null)
            {
                try
                {
                    ffmpegStream.Dispose();
                }
                catch { }
                ffmpegStream = null;
            }
            
            if (outputTexture != null)
            {
                DestroyImmediate(outputTexture);
                outputTexture = null;
            }
        }
        
        private void OnFFMPEGError(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null && !string.IsNullOrEmpty(e.Data))
            {
                if (e.Data.Contains("Error") || e.Data.Contains("Invalid") || e.Data.Contains("failed"))
                {
                    AddLog($"⚠️ FFMPEG: {e.Data}");
                }
            }
        }
        
        private void OnFFMPEGExited(object sender, EventArgs e)
        {
            EditorApplication.delayCall += () =>
            {
                if (isEncoding)
                {
                    StopEncoding();
                    AddLog("✅ " + T("FFMPEG process completed."));
                }
            };
        }
        
        private void OnFFMPEGFrameExited(object sender, EventArgs e)
        {
            // Process.Exited fires on a threadpool thread. StopEncoding() touches
            // EditorApplication.update and DestroyImmediate, which are main-thread only,
            // so it has to run inside delayCall - exactly like OnFFMPEGExited above.
            EditorApplication.delayCall += () =>
            {
                StopEncoding();
                AssetDatabase.Refresh();
                AddLog("✅ " + T("Frame conversion completed!"));
                FinalizeConversion();
            };
        }
        
        private void FinalizeConversion()
        {
            try
            {
                string videoName = OutputName();
                string basePath = outputDirectory + "/" + videoName;
                
                AddLog("📦 " + T("Creating animation assets..."));

                InjectVideoMetadataIntoOverlayMaterial();
                AnimationClip animClip = CreateAnimationClip(basePath);
                GameObject videoPrefab = CreateVideoPrefab(basePath, animClip);
                
                Selection.activeObject = videoPrefab;
                
                AddLog("🎉 " + TF("Conversion finished! Prefab created at: {0}.prefab", basePath));
                if (!headless) EditorUtility.DisplayDialog(T("Success! 🎉"), TF("Video conversion completed successfully!\n\nPrefab: {0}.prefab", basePath), "OK");
            }
            catch (Exception ex)
            {
                AddLog("✗ " + TF("Error finalizing: {0}", ex));
                if (!headless) EditorUtility.DisplayDialog(T("Error"), TF("Failed to finalize conversion: {0}", ex.Message), "OK");
            }
        }
        
        private AnimationClip CreateAnimationClip(string basePath)
        {
            string animPath = basePath + ".anim";
            AnimationClip anim = AssetDatabase.LoadAssetAtPath<AnimationClip>(animPath);
            
            if (anim == null)
            {
                anim = new AnimationClip();
                AssetDatabase.CreateAsset(anim, animPath);
            }
            
            anim.ClearCurves();
            anim.frameRate = frameRate;
            
            if (useCustomMaterial && customMaterial != null && customShaderTextures.Names.Length > 0)
            {
                AnimateCustomMaterial(anim, basePath);
            }
            else
            {
                AnimateKSVideoDecoder(anim, basePath);
            }
            
            // Apply loop settings last to ensure they persist and affect all curves
            float timeLength = Mathf.Max(0.0001f, totalFrames / Mathf.Max(1f, frameRate));
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(anim);
            settings.startTime = 0f;
            settings.stopTime = timeLength;
            settings.loopTime = loopAnimation;
            AnimationUtility.SetAnimationClipSettings(anim, settings);
            anim.legacy = false;
            anim.wrapMode = loopAnimation ? WrapMode.Loop : WrapMode.Once;
            
            EditorUtility.SetDirty(anim);
            AssetDatabase.SaveAssets();
            
            return anim;
        }
        
        private void AnimateCustomMaterial(AnimationClip anim, string basePath)
        {
            if (atlasCount == 1)
            {
                AnimateSingleAtlasUV(anim);
            }
            else
            {
                AnimateMultiAtlasMaterial(anim, basePath);
                if (framesPerAtlas > 1)
                {
                    AnimateMultiAtlasUV(anim);
                }
            }
        }
        
        private void AnimateKSVideoDecoder(AnimationClip anim, string basePath)
        {
            Shader decoderShader = KawaiiStudioPaths.Shader(DECODER_SHADER);
            if (decoderShader == null)
            {
                AddLog("✗ " + TF("{0} shader not found in {1} -- run Kawaii Studio > Workspace > Install or Repair", DECODER_SHADER, KawaiiStudioPaths.Shaders));
                return;
            }
            
            string matPath = basePath + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(decoderShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = decoderShader;
            }
            
            mat.SetFloat("_FrameRate", frameRate);
            mat.SetFloat("_AtlasSizeX", slices.x);
            mat.SetFloat("_AtlasSizeY", slices.y);
            
            for (int i = 0; i < atlasCount && i < MAX_ATLAS_COUNT; i++)
            {
                string texProp = i == 0 ? "_MainTex" : $"_MainTex{i}";
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPaths[i]);
                if (tex != null)
                {
                    mat.SetTexture(texProp, tex);
                }
            }
            
            float timeLength = totalFrames / frameRate;
            AnimationCurve timeCurve = AnimationCurve.Linear(0, 0, timeLength, timeLength);
            anim.SetCurve("", typeof(MeshRenderer), "material._CustomTime", timeCurve);
            
            EditorUtility.SetDirty(mat);
        }
        
        /// <summary>
        /// The "Video Screen Overlay" material (KSScreenShader) corrects a screen's aspect ratio from
        /// _VideoWidth / _VideoHeight: the converted video's size is written into it, so a screen using
        /// the overlay shows this video undistorted. The material is the user's (a package update never
        /// replaces it), which is why it lives in the workspace and not in the package.
        /// </summary>
        private void InjectVideoMetadataIntoOverlayMaterial()
        {
            if (videoInfo.Width <= 0 || videoInfo.Height <= 0) return;
            Material overlay = KawaiiStudioPaths.Material(OVERLAY_MATERIAL);
            if (overlay == null)
            {
                AddLog("⚠️ " + TF("{0}.mat not found in {1}; video size not written.", OVERLAY_MATERIAL, KawaiiStudioPaths.Materials));
                return;
            }
            if (!overlay.HasProperty("_VideoWidth") || !overlay.HasProperty("_VideoHeight"))
            {
                AddLog("⚠️ " + TF("{0}.mat does not use KSScreenShader; video size not written.", OVERLAY_MATERIAL));
                return;
            }
            overlay.SetFloat("_VideoWidth", videoInfo.Width);
            overlay.SetFloat("_VideoHeight", videoInfo.Height);
            EditorUtility.SetDirty(overlay);
            AddLog("✓ " + TF("Video size {0}x{1} written into {2}.mat", videoInfo.Width, videoInfo.Height, OVERLAY_MATERIAL));
        }

        private GameObject CreateVideoPrefab(string basePath, AnimationClip anim)
        {
            string prefabPath = basePath + ".prefab";
            string videoName = OutputName();
            
            GameObject tempObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            tempObj.name = videoName + " Video";
            tempObj.transform.localScale = new Vector3(videoInfo.AspectRatio, 1, 1);
            
            DestroyImmediate(tempObj.GetComponent<MeshCollider>());
            
            MeshRenderer renderer = tempObj.GetComponent<MeshRenderer>();
            if (useCustomMaterial && customMaterial != null)
            {
                renderer.sharedMaterial = customMaterial;
            }
            else
            {
                renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(basePath + ".mat");
            }
            
            Animator animator = tempObj.AddComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            
            if (audioClip != null)
            {
                AudioSource audioSource = tempObj.AddComponent<AudioSource>();
                audioSource.clip = audioClip;
                audioSource.loop = loopAnimation;
                audioSource.playOnAwake = true;
                audioSource.dopplerLevel = 0;
            }
            
            string controllerPath = basePath + ".controller";
            // An existing controller is reused (its GUID stays, so references hold) and REPAIRED: a conversion
            // that died before this point (the pre-3.4 tool created the controller first) left it with no
            // layer and no state, and the old code then never assigned the clip -- the video stayed still.
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
                controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            if (controller.layers.Length == 0)
                controller.AddLayer("Base Layer");
            {
                AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
                AnimatorState state = stateMachine.states.Length > 0 ? stateMachine.states[0].state : stateMachine.AddState("Play");
                state.motion = anim;
                state.writeDefaultValues = false;
                stateMachine.defaultState = state;
                EditorUtility.SetDirty(controller);
            }

            animator.runtimeAnimatorController = controller;
            
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(tempObj, prefabPath);
            DestroyImmediate(tempObj);
            
            return prefab;
        }
        
        private void AnimateSingleAtlasUV(AnimationClip anim)
        {
            float timeLength = totalFrames / frameRate;
            Vector2 tileSize = new Vector2(1f / slices.x, 1f / slices.y);
            Vector2 frameSize = new Vector2(actualFrameSize.x, actualFrameSize.y);
            Vector2 pixelSize = new Vector2(1f / atlasSize.x, 1f / atlasSize.y);
            
            tileSize.x *= (frameSize.x - 1f) / frameSize.x;
            tileSize.y *= (frameSize.y - 1f) / frameSize.y;
            
            AnimationCurve scaleX = AnimationCurve.Constant(0, timeLength, tileSize.x);
            AnimationCurve scaleY = AnimationCurve.Constant(0, timeLength, tileSize.y);
            AnimationCurve offsetX = AnimationCurve.Linear(0, 0, timeLength, 1);
            AnimationCurve offsetY = AnimationCurve.Linear(0, 0, timeLength, 1);
            
            Keyframe[] offsetXKeys = new Keyframe[totalFrames];
            Keyframe[] offsetYKeys = new Keyframe[(totalFrames - 1) / slices.x + 1];
            Keyframe k = new Keyframe();
            
            int frameX = 0;
            int frameY = 0;
            
            for (int y = slices.y - 1; y >= 0 && frameX < totalFrames; y--, frameY++)
            {
                float pixelOffsetY = y * frameSize.y + 0.5f;
                float offsetYValue = pixelOffsetY * pixelSize.y;
                k.time = frameY * slices.x / frameRate;
                k.value = offsetYValue;
                offsetYKeys[frameY] = k;
                
                for (int x = 0; x < slices.x && frameX < totalFrames; x++, frameX++)
                {
                    float pixelOffsetX = x * frameSize.x + 0.5f;
                    float offsetXValue = pixelOffsetX * pixelSize.x;
                    k.time = frameX / frameRate;
                    k.value = offsetXValue;
                    offsetXKeys[frameX] = k;
                }
            }
            
            offsetX.keys = offsetXKeys;
            offsetY.keys = offsetYKeys;
            
            for (int i = 0; i < offsetX.keys.Length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(offsetX, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(offsetX, i, AnimationUtility.TangentMode.Constant);
            }
            for (int i = 0; i < offsetY.keys.Length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(offsetY, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(offsetY, i, AnimationUtility.TangentMode.Constant);
            }
            
            string property = customShaderTextures.PropertyNames[customShaderTexture];
            string stProperty = property + "_ST";
            
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.x", scaleX);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.y", scaleY);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.z", offsetX);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.w", offsetY);
        }
        
        private void AnimateMultiAtlasMaterial(AnimationClip anim, string basePath)
        {
            string property = customShaderTextures.PropertyNames[customShaderTexture];
            ObjectReferenceKeyframe[] matKeyframes = new ObjectReferenceKeyframe[atlasCount];
            
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < atlasCount; i++)
                {
                    string matPath = basePath + $" Mat {i}.mat";
                    Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                    if (mat == null)
                    {
                        mat = new Material(customMaterial);
                        AssetDatabase.CreateAsset(mat, matPath);
                    }
                    else
                    {
                        // an existing file is reused for its GUID, but it is rebuilt from the custom material:
                        // left as it was, it kept whatever shader an older conversion gave it
                        mat.shader = customMaterial.shader;
                        mat.CopyPropertiesFromMaterial(customMaterial);
                        EditorUtility.SetDirty(mat);
                    }

                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPaths[i]);
                    mat.SetTexture(property, tex);
                    
                    matKeyframes[i].time = i * framesPerAtlas / frameRate;
                    matKeyframes[i].value = mat;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            
            EditorCurveBinding binding = EditorCurveBinding.PPtrCurve("", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(anim, binding, matKeyframes);
        }
        
        private void AnimateMultiAtlasUV(AnimationClip anim)
        {
            float timeLength = totalFrames / frameRate;
            Vector2 tileSize = new Vector2(1f / slices.x, 1f / slices.y);
            Vector2 frameSize = new Vector2(actualFrameSize.x, actualFrameSize.y);
            Vector2 pixelSize = new Vector2(1f / atlasSize.x, 1f / atlasSize.y);
            
            tileSize.x *= (frameSize.x - 1f) / frameSize.x;
            tileSize.y *= (frameSize.y - 1f) / frameSize.y;
            
            AnimationCurve scaleX = AnimationCurve.Constant(0, timeLength, tileSize.x);
            AnimationCurve scaleY = AnimationCurve.Constant(0, timeLength, tileSize.y);
            AnimationCurve offsetX = AnimationCurve.Linear(0, 0, timeLength, 1);
            AnimationCurve offsetY = AnimationCurve.Linear(0, 0, timeLength, 1);
            
            List<Keyframe> offsetXKeysList = new List<Keyframe>();
            List<Keyframe> offsetYKeysList = new List<Keyframe>();
            
            int globalFrame = 0;
            for (int atlasIdx = 0; atlasIdx < atlasCount && globalFrame < totalFrames; atlasIdx++)
            {
                int frameY = 0;
                for (int y = slices.y - 1; y >= 0 && globalFrame < totalFrames; y--, frameY++)
                {
                    float pixelOffsetY = y * frameSize.y + 0.5f;
                    float offsetYValue = pixelOffsetY * pixelSize.y;
                    
                    Keyframe kY = new Keyframe();
                    kY.time = globalFrame / frameRate;
                    kY.value = offsetYValue;
                    offsetYKeysList.Add(kY);
                    
                    for (int x = 0; x < slices.x && globalFrame < totalFrames; x++, globalFrame++)
                    {
                        float pixelOffsetX = x * frameSize.x + 0.5f;
                        float offsetXValue = pixelOffsetX * pixelSize.x;
                        
                        Keyframe kX = new Keyframe();
                        kX.time = globalFrame / frameRate;
                        kX.value = offsetXValue;
                        offsetXKeysList.Add(kX);
                    }
                }
            }
            
            offsetX.keys = offsetXKeysList.ToArray();
            offsetY.keys = offsetYKeysList.ToArray();
            
            for (int i = 0; i < offsetX.keys.Length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(offsetX, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(offsetX, i, AnimationUtility.TangentMode.Constant);
            }
            for (int i = 0; i < offsetY.keys.Length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(offsetY, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(offsetY, i, AnimationUtility.TangentMode.Constant);
            }
            
            string property = customShaderTextures.PropertyNames[customShaderTexture];
            string stProperty = property + "_ST";
            
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.x", scaleX);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.y", scaleY);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.z", offsetX);
            anim.SetCurve("", typeof(MeshRenderer), $"material.{stProperty}.w", offsetY);
        }
        
        private CustomShaderTextures GetCustomShaderTextures(Material mat)
        {
            CustomShaderTextures textures = new CustomShaderTextures();
            if (mat == null || mat.shader == null)
                return textures;
            
            int propCount = ShaderUtil.GetPropertyCount(mat.shader);
            List<string> names = new List<string>();
            List<string> propNames = new List<string>();
            
            for (int i = 0; i < propCount; i++)
            {
                if (ShaderUtil.GetPropertyType(mat.shader, i) == ShaderUtil.ShaderPropertyType.TexEnv &&
                    ShaderUtil.GetTexDim(mat.shader, i) == UnityEngine.Rendering.TextureDimension.Tex2D)
                {
                    names.Add(ShaderUtil.GetPropertyDescription(mat.shader, i));
                    propNames.Add(ShaderUtil.GetPropertyName(mat.shader, i));
                }
            }
            
            textures.Names = names.ToArray();
            textures.PropertyNames = propNames.ToArray();
            
            return textures;
        }
        
        private string EscapeFilterGraph(string str)
        {
            return str.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace(",", "\\,").Replace(";", "\\;").Replace("[", "\\[").Replace("]", "\\]");
        }
        
        private string EscapeFilterOption(string str)
        {
            return str.Replace("'", "\\'").Replace(":", "\\:");
        }
        
        private float QualityToQScale(float quality)
        {
            float q = 0.025f * quality - 1.68f;
            return -9.07557f * q - 5.37507f * q * q - 0.135614f * q * q * q + 9.78417f * q * q * q * q + 8.71064f;
        }
        
        private string FormatTime(float seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(seconds);
            return $"{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds:D3}";
        }
        
        private string FormatBytes(long bytes) => KawaiiStudioUtil.FormatBytes(bytes);
    
        // ================================================================== headless
        /// <summary>
        /// Unity.exe -batchmode -executeMethod KawaiiStudio.VideoAnimatorWindow.CommandLineConvert
        /// Environment: KS_VIDEO (absolute path), optional KS_OUTPUT (Assets/... folder), KS_MAX_ATLASES, KS_FPS,
        /// KS_FRAME (WxH), KS_AUDIO (asset path of an AudioClip), KS_NO_CUSTOM_MATERIAL=1 (KSVideoDecoder instead of
        /// the workspace overlay). Runs the whole conversion synchronously and writes video-report.txt next to the project.
        /// </summary>
        public static void CommandLineConvert()
        {
            string video = Environment.GetEnvironmentVariable("KS_VIDEO");
            var lines = new List<string>();
            var w = CreateInstance<VideoAnimatorWindow>();
            try
            {
                w.headless = true;
                w.inputVideoPath = video;
                if (string.IsNullOrEmpty(video) || !File.Exists(video)) throw new Exception("KS_VIDEO not found: " + video);
                w.AnalyzeVideo();
                if (!w.videoInfo.IsValid) throw new Exception("video could not be analyzed (ffprobe at " + w.ffmpegPath + ")");
                string output = Environment.GetEnvironmentVariable("KS_OUTPUT");
                if (!string.IsNullOrEmpty(output)) w.outputDirectory = output;
                int maxA; if (int.TryParse(Environment.GetEnvironmentVariable("KS_MAX_ATLASES"), out maxA)) w.maxAtlases = Mathf.Clamp(maxA, 1, MAX_ATLAS_COUNT);
                float fps; if (float.TryParse(Environment.GetEnvironmentVariable("KS_FPS"), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out fps)) w.frameRate = Mathf.Clamp(fps, 1f, w.videoInfo.FrameRate);
                string frame = Environment.GetEnvironmentVariable("KS_FRAME");
                if (!string.IsNullOrEmpty(frame) && frame.Contains("x"))
                {
                    var p = frame.Split('x');
                    int fx, fy;
                    if (int.TryParse(p[0], out fx) && int.TryParse(p[1], out fy)) w.targetFrameSize = new Vector2Int(fx, fy);
                }
                string audio = Environment.GetEnvironmentVariable("KS_AUDIO");
                if (!string.IsNullOrEmpty(audio)) w.audioClip = AssetDatabase.LoadAssetAtPath<AudioClip>(audio);
                if (Environment.GetEnvironmentVariable("KS_NO_CUSTOM_MATERIAL") == "1") { w.useCustomMaterial = false; w.customMaterial = null; }
                w.CalculateAtlasLayout();
                lines.Add($"video {video}: {w.videoInfo.Width}x{w.videoInfo.Height} {w.videoInfo.FrameRate:F3} fps {w.videoInfo.Duration:F2} s");
                lines.Add($"plan: {w.totalFrames} frames @ {w.frameRate:F3} fps, frame {w.targetFrameSize.x}x{w.targetFrameSize.y} -> {w.actualFrameSize.x}x{w.actualFrameSize.y}, slices {w.slices.x}x{w.slices.y}, {w.atlasCount} atlas(es) of {w.atlasSize.x}x{w.atlasSize.y}, custom material {(w.useCustomMaterial && w.customMaterial != null ? w.customMaterial.name : "none (KSVideoDecoder)")}, output {w.outputDirectory}");
                w.StartConversion();
                int guard = 0;
                while (w.isEncoding && guard++ < 10000000) w.UpdateFFMPEGEncoding();
                lines.Add("---- log");
                lines.Add(w.logOutput);
                string basePath = w.outputDirectory + "/" + Path.GetFileNameWithoutExtension(video);
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(basePath + ".anim");
                if (clip != null)
                {
                    lines.Add($"clip {basePath}.anim: length {clip.length:F2} s, frameRate {clip.frameRate}, float curves {AnimationUtility.GetCurveBindings(clip).Length}, object curves {AnimationUtility.GetObjectReferenceCurveBindings(clip).Length}, loop {AnimationUtility.GetAnimationClipSettings(clip).loopTime}");
                    foreach (var b in AnimationUtility.GetCurveBindings(clip)) lines.Add($"  float {b.type.Name} {b.propertyName} keys={AnimationUtility.GetEditorCurve(clip, b).length}");
                    foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip)) lines.Add($"  object {b.type.Name} {b.propertyName} keys={AnimationUtility.GetObjectReferenceCurve(clip, b).Length}");
                }
                else lines.Add("clip MISSING");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath + ".prefab");
                if (prefab != null)
                {
                    var an = prefab.GetComponent<Animator>();
                    var mr = prefab.GetComponent<MeshRenderer>();
                    lines.Add($"prefab: controller {(an != null && an.runtimeAnimatorController != null ? an.runtimeAnimatorController.name : "NONE")}, material {(mr != null && mr.sharedMaterial != null ? mr.sharedMaterial.name + " / " + (mr.sharedMaterial.shader != null ? mr.sharedMaterial.shader.name : "no shader") : "NONE")}, audio {(prefab.GetComponent<AudioSource>() != null && prefab.GetComponent<AudioSource>().clip != null ? prefab.GetComponent<AudioSource>().clip.name : "none")}");
                    var ctrl = an != null ? an.runtimeAnimatorController as UnityEditor.Animations.AnimatorController : null;
                    if (ctrl != null && ctrl.layers.Length > 0 && ctrl.layers[0].stateMachine.defaultState != null)
                        lines.Add($"controller: default state '{ctrl.layers[0].stateMachine.defaultState.name}' motion {(ctrl.layers[0].stateMachine.defaultState.motion != null ? ctrl.layers[0].stateMachine.defaultState.motion.name : "NONE")}");
                }
                else lines.Add("prefab MISSING");
            }
            catch (Exception e)
            {
                lines.Add("EXCEPTION " + e);
                try { lines.Add(w.logOutput); } catch { }
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "video-report.txt"), string.Join("\n", lines));
            DestroyImmediate(w);
        }
}
}