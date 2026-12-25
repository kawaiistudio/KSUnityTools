using UnityEngine;
using UnityEditor;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    public class GLBtoFBXConverter : EditorWindow
    {
        // Version
        private const string VERSION = KawaiiStudioVersion.Current;
        
        // Configuration
        private string blenderPath = "";
        private string glbFilePath = "";
        private string outputFolder = "";
        private Vector2 scrollPosition;
        private Vector2 consoleScrollPosition;
        private string consoleOutput = "";
        private bool isConverting = false;
        private Process blenderProcess;
        
        // UI Styles
        private GUIStyle headerStyle;
        private GUIStyle buttonStyle;
        private GUIStyle consoleStyle;
        private GUIStyle statusStyle;
        private Texture2D purpleTexture;
        private Texture2D redTexture;
        private Texture2D blackTexture;
        private bool stylesInitialized = false;

        private const string PREFS_BLENDER_PATH = "KawaiiStudio_BlenderPath";

        [MenuItem("Kawaii Studio/GLB to FBX Converter")]
        public static void ShowWindow()
        {
            GLBtoFBXConverter window = GetWindow<GLBtoFBXConverter>("Kawaii Studio Converter");
            window.minSize = new Vector2(800, 600);
            window.Show();
        }

        private void OnEnable()
        {
            // Charger le chemin Blender sauvegardé
            blenderPath = EditorPrefs.GetString(PREFS_BLENDER_PATH, "");
            // default output: the workspace's Models folder (Assets/Kawaii Studio/Models)
            if (string.IsNullOrEmpty(outputFolder))
                outputFolder = KawaiiStudioPaths.ToAbsolute(KawaiiStudioPaths.Models);
            
            // Auto-détecter Blender si pas de chemin sauvegardé
            if (string.IsNullOrEmpty(blenderPath) || !File.Exists(blenderPath))
            {
                AddLog("🔍 " + T("Auto-detecting Blender..."));
                blenderPath = FindBlenderUltra();
                if (!string.IsNullOrEmpty(blenderPath))
                {
                    EditorPrefs.SetString(PREFS_BLENDER_PATH, blenderPath);
                    AddLog("✅ " + TF("Blender found: {0}", blenderPath));
                }
                else
                {
                    AddLog("⚠️ " + T("Blender not found automatically. Please select manually."));
                }
            }
        }

        private void InitializeStyles()
        {
            if (stylesInitialized) return;

            // Créer les textures de couleur
            purpleTexture = MakeTex(2, 2, new Color(0.486f, 0.227f, 0.929f, 1f));
            redTexture = MakeTex(2, 2, new Color(1f, 0.278f, 0.341f, 1f));
            blackTexture = MakeTex(2, 2, new Color(0.039f, 0.039f, 0.059f, 1f));

            // Header Style
            headerStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 20,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };

            // Button Style
            buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { background = redTexture, textColor = Color.white },
                hover = { background = MakeTex(2, 2, new Color(1f, 0.42f, 0.506f, 1f)), textColor = Color.white },
                active = { background = redTexture, textColor = Color.white },
                padding = new RectOffset(20, 20, 10, 10),
                fixedHeight = 50
            };

            // Console Style
            consoleStyle = new GUIStyle(EditorStyles.textArea)
            {
                normal = { background = blackTexture, textColor = new Color(0f, 1f, 0.255f, 1f) },
                fontSize = 11,
                fontStyle = FontStyle.Normal,
                wordWrap = true,
                richText = true
            };

            // Status Style
            statusStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
            };

            stylesInitialized = true;
        }

        // Shared cached implementation. The local copy allocated a brand new Texture2D
        // on every style rebuild, without HideAndDontSave and without ever destroying
        // it, so Unity reported leaked textures on each assembly reload.
        private Texture2D MakeTex(int width, int height, Color col) => KawaiiStudioUtil.MakeTex(width, height, col);

        private void OnGUI()
        {
            InitializeStyles();

            // Visual shell only. Each Draw*Section below is the original field binding and
            // logic call (browse, auto-detect, convert), just re-housed in the shared
            // design system. The Blender conversion pipeline is untouched.
            KawaiiStudioGUI.DrawWindowBackground(position);

            scrollPosition = GUILayout.BeginScrollView(scrollPosition);

            KawaiiStudioGUI.DrawBanner(
                "GLB → FBX CONVERTER",
                T("Material processing & auto-setup"),
                KawaiiStudioVersion.Current,
                KawaiiStudioBranding.Logo,
                KawaiiStudioBranding.Banner);

            KawaiiStudioGUI.DrawSection("BLENDER", KawaiiStudioGUI.AccentCyan, () => DrawBlenderPathSection());
            KawaiiStudioGUI.DrawSection(T("INPUT"), KawaiiStudioGUI.AccentPink, () => DrawGLBFileSection());
            KawaiiStudioGUI.DrawSection(T("OUTPUT"), KawaiiStudioGUI.AccentOrange, () => DrawOutputFolderSection());

            KawaiiStudioGUI.DrawSection(T("CONVERT"), KawaiiStudioGUI.AccentGreen, () =>
            {
                DrawConvertButton();
                GUILayout.Space(4);
                DrawStatus();
            });

            KawaiiStudioGUI.DrawSection(T("CONSOLE"), KawaiiStudioGUI.AccentBlue, () => DrawConsole());

            KawaiiStudioGUI.DrawFooter();

            GUILayout.EndScrollView();
        }

        private void DrawHeader()
        {
            GUILayout.Label("⚡ GLB → FBX CONVERTER ⚡", headerStyle);
            
            GUIStyle subtitleStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.278f, 0.341f, 1f) }
            };
            GUILayout.Label("Material Processing & Auto-Setup", subtitleStyle);
            
            // Separator
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(position.width - 40, 2), new Color(0.486f, 0.227f, 0.929f, 1f));
        }

        private void DrawBlenderPathSection()
        {
            GUILayout.BeginHorizontal();
            
            GUIStyle labelStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };
            GUILayout.Label(T("blender_path"), labelStyle, GUILayout.Width(130));
            
            GUIStyle textFieldStyle = new GUIStyle(EditorStyles.textField)
            {
                normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
            };
            blenderPath = EditorGUILayout.TextField(blenderPath, textFieldStyle);
            
            if (GUILayout.Button(T("browse"), GUILayout.MinWidth(80), GUILayout.ExpandWidth(false)))
            {
                string path = EditorUtility.OpenFilePanel(T("Select Blender.exe"), "", "exe");
                if (!string.IsNullOrEmpty(path))
                {
                    blenderPath = path;
                    EditorPrefs.SetString(PREFS_BLENDER_PATH, blenderPath);
                    AddLog("✔ " + TF("Blender path set: {0}", blenderPath));
                }
            }
            
            if (GUILayout.Button(T("auto_detect"), GUILayout.MinWidth(100), GUILayout.ExpandWidth(false)))
            {
                AddLog("🔍 " + T("Starting auto-detection..."));
                string detected = FindBlenderUltra();
                if (!string.IsNullOrEmpty(detected))
                {
                    blenderPath = detected;
                    EditorPrefs.SetString(PREFS_BLENDER_PATH, blenderPath);
                    AddLog("✅ " + TF("Blender found: {0}", blenderPath));
                }
                else
                {
                    AddLog("❌ " + T("Blender not found automatically"));
                    EditorUtility.DisplayDialog(T("Not Found"), T("Blender was not found automatically. Please select it manually."), "OK");
                }
            }
            
            GUILayout.EndHorizontal();
        }

        private void DrawGLBFileSection()
        {
            GUILayout.BeginHorizontal();
            
            GUIStyle labelStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };
            GUILayout.Label(T("glb_file"), labelStyle, GUILayout.Width(130));
            
            GUIStyle textFieldStyle = new GUIStyle(EditorStyles.textField)
            {
                normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
            };
            glbFilePath = EditorGUILayout.TextField(glbFilePath, textFieldStyle);
            
            if (GUILayout.Button(T("browse"), GUILayout.MinWidth(80), GUILayout.ExpandWidth(false)))
            {
                string path = EditorUtility.OpenFilePanel(T("Select GLB File"), "", "glb");
                if (!string.IsNullOrEmpty(path))
                {
                    glbFilePath = path;
                    AddLog("✔ " + TF("GLB file selected: {0}", Path.GetFileName(glbFilePath)));
                }
            }
            
            GUILayout.EndHorizontal();
        }

        private void DrawOutputFolderSection()
        {
            GUILayout.BeginHorizontal();
            
            GUIStyle labelStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                normal = { textColor = new Color(0.486f, 0.227f, 0.929f, 1f) }
            };
            GUILayout.Label(T("output_folder"), labelStyle, GUILayout.Width(130));
            
            GUIStyle textFieldStyle = new GUIStyle(EditorStyles.textField)
            {
                normal = { textColor = new Color(0f, 1f, 0.255f, 1f) }
            };
            outputFolder = EditorGUILayout.TextField(outputFolder, textFieldStyle);
            
            if (GUILayout.Button(T("browse"), GUILayout.MinWidth(80), GUILayout.ExpandWidth(false)))
            {
                string path = EditorUtility.OpenFolderPanel(T("Select Output Folder"), "", "");
                if (!string.IsNullOrEmpty(path))
                {
                    outputFolder = path;
                    AddLog("✔ " + TF("Output folder set: {0}", outputFolder));
                }
            }
            
            GUILayout.EndHorizontal();
        }

        private void DrawConvertButton()
        {
            bool canConvert = !isConverting && !string.IsNullOrEmpty(blenderPath) &&
                              !string.IsNullOrEmpty(glbFilePath) && !string.IsNullOrEmpty(outputFolder);

            using (new EditorGUI.DisabledGroupScope(!canConvert))
            {
                if (KawaiiStudioGUI.ActionButton($"🚀 {T("convert_glb")}", KawaiiStudioGUI.AccentGreen))
                {
                    StartConversion();
                }
            }
        }

        private void DrawStatus()
        {
            string statusText = isConverting ? "⚡ " + T("Converting...") : "● " + T("READY");
            statusStyle.normal.textColor = isConverting ? 
                new Color(1f, 0.278f, 0.341f, 1f) : 
                new Color(0f, 1f, 0.255f, 1f);
            
            GUILayout.Label(statusText, statusStyle);
        }

        private void DrawConsole()
        {
            // Header now comes from the enclosing coloured section; just the body here.
            consoleScrollPosition = GUILayout.BeginScrollView(consoleScrollPosition, consoleStyle, GUILayout.Height(250));
            GUILayout.Label(string.IsNullOrEmpty(consoleOutput) ? T("No output yet.") : consoleOutput, consoleStyle);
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

        private void AddLog(string message)
        {
            consoleOutput += message + "\n";
            consoleScrollPosition = new Vector2(0, float.MaxValue);
            Repaint();
        }

        private string FindBlenderUltra()
        {
            List<string> possiblePaths = new List<string>();

            try
            {
                // 1. Registry Windows
                AddLog("  → " + T("Scanning Windows Registry..."));
                possiblePaths.AddRange(SearchRegistry());

                // 2. PATH Environment
                AddLog("  → " + T("Scanning PATH..."));
                possiblePaths.AddRange(SearchPath());

                // 3. Standard locations
                AddLog("  → " + T("Scanning standard locations..."));
                possiblePaths.AddRange(SearchStandardLocations());

                // 4. Steam
                AddLog("  → " + T("Scanning Steam..."));
                possiblePaths.AddRange(SearchSteam());

                // Dédupliquer
                possiblePaths = possiblePaths.Distinct().Where(File.Exists).ToList();

                if (possiblePaths.Count > 0)
                {
                    // Trier par date de modification (plus récent en premier)
                    possiblePaths.Sort((a, b) => File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)));
                    AddLog("✅ " + TF("Found {0} Blender installation(s)", possiblePaths.Count));
                    return possiblePaths[0];
                }
            }
            catch (Exception e)
            {
                AddLog("⚠️ " + TF("Error during detection: {0}", e.Message));
            }

            return null;
        }

        private List<string> SearchRegistry()
        {
            List<string> paths = new List<string>();
            
            try
            {
                string[] keyPaths = new string[]
                {
                    @"SOFTWARE\BlenderFoundation\Blender",
                    @"SOFTWARE\WOW6432Node\BlenderFoundation\Blender"
                };

                foreach (string keyPath in keyPaths)
                {
                    try
                    {
                        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath))
                        {
                            if (key != null)
                            {
                                foreach (string subKeyName in key.GetSubKeyNames())
                                {
                                    using (RegistryKey subKey = key.OpenSubKey(subKeyName))
                                    {
                                        object installDir = subKey?.GetValue("InstallDir");
                                        if (installDir != null)
                                        {
                                            string blenderExe = Path.Combine(installDir.ToString(), "blender.exe");
                                            if (File.Exists(blenderExe))
                                            {
                                                paths.Add(blenderExe);
                                                AddLog("    ✔ " + TF("Found in registry: {0}", blenderExe));
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return paths;
        }

        private List<string> SearchPath()
        {
            List<string> paths = new List<string>();
            
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    string[] pathDirs = pathEnv.Split(';');
                    foreach (string dir in pathDirs)
                    {
                        string blenderExe = Path.Combine(dir, "blender.exe");
                        if (File.Exists(blenderExe))
                        {
                            paths.Add(blenderExe);
                            AddLog("    ✔ " + TF("Found in PATH: {0}", blenderExe));
                        }
                    }
                }
            }
            catch { }

            return paths;
        }

        private List<string> SearchStandardLocations()
        {
            List<string> paths = new List<string>();
            
            string[] standardLocations = new string[]
            {
                @"C:\Program Files\Blender Foundation",
                @"C:\Program Files (x86)\Blender Foundation",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Blender Foundation"),
                @"C:\Blender"
            };

            foreach (string location in standardLocations)
            {
                if (Directory.Exists(location))
                {
                    try
                    {
                        string[] files = Directory.GetFiles(location, "blender.exe", SearchOption.AllDirectories);
                        foreach (string file in files)
                        {
                            paths.Add(file);
                            AddLog("    ✔ " + TF("Found: {0}", file));
                        }
                    }
                    catch { }
                }
            }

            return paths;
        }

        private List<string> SearchSteam()
        {
            List<string> paths = new List<string>();
            
            string[] steamPaths = new string[]
            {
                @"C:\Program Files (x86)\Steam\steamapps\common\Blender",
                @"C:\Program Files\Steam\steamapps\common\Blender"
            };

            foreach (string steamPath in steamPaths)
            {
                string blenderExe = Path.Combine(steamPath, "blender.exe");
                if (File.Exists(blenderExe))
                {
                    paths.Add(blenderExe);
                    AddLog("    ✔ " + TF("Found in Steam: {0}", blenderExe));
                }
            }

            return paths;
        }

        private void StartConversion()
        {
            if (string.IsNullOrEmpty(blenderPath) || !File.Exists(blenderPath))
            {
                EditorUtility.DisplayDialog(T("Error"), T("Please select a valid Blender executable."), "OK");
                return;
            }

            if (string.IsNullOrEmpty(glbFilePath) || !File.Exists(glbFilePath))
            {
                EditorUtility.DisplayDialog(T("Error"), T("Please select a valid GLB file."), "OK");
                return;
            }

            if (string.IsNullOrEmpty(outputFolder))
            {
                EditorUtility.DisplayDialog(T("Error"), T("Please select an output folder."), "OK");
                return;
            }

            string assetName = Path.GetFileNameWithoutExtension(glbFilePath);
            string finalFolder = Path.Combine(outputFolder, $"{assetName} Converted to FBX");
            string texturesFolder = Path.Combine(finalFolder, "Textures");

            // Create the output folders BEFORE flipping isConverting: an IO failure here
            // used to escape through OnGUI and leave the window stuck in "converting".
            try
            {
                Directory.CreateDirectory(texturesFolder);
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog(T("Error"),
                    TF("Could not create the output folder:\n{0}\n\n{1}", texturesFolder, ex.Message), "OK");
                return;
            }

            isConverting = true;
            consoleOutput = "";
            AddLog("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            AddLog("🚀 " + T("Starting conversion..."));
            AddLog("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");

            string blenderScript = GenerateBlenderScript(glbFilePath, finalFolder, texturesFolder, assetName);
            
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = blenderPath,
                Arguments = $"--background --python-expr \"{blenderScript}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // Release any previous run's process handle before overwriting the field.
            if (blenderProcess != null)
            {
                try { blenderProcess.Dispose(); } catch (Exception) { }
                blenderProcess = null;
            }

            blenderProcess = new Process { StartInfo = startInfo };
            blenderProcess.OutputDataReceived += (sender, e) => {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    UnityEngine.Debug.Log(e.Data);
                    EditorApplication.delayCall += () => AddLog(e.Data);
                }
            };
            blenderProcess.ErrorDataReceived += (sender, e) => {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    UnityEngine.Debug.LogError(e.Data);
                    EditorApplication.delayCall += () => AddLog(TF("ERROR: {0}", e.Data));
                }
            };

            blenderProcess.EnableRaisingEvents = true;
            string expectedFbx = Path.Combine(finalFolder, $"{assetName}_converted_FBX.fbx");
            blenderProcess.Exited += (sender, e) => {
                // Read the exit code on the event thread; the Process may be disposed
                // by the time delayCall runs.
                int exitCode = -1;
                try { exitCode = blenderProcess.ExitCode; } catch (Exception) { /* already released */ }

                EditorApplication.delayCall += () => {
                    // Previously this branch unconditionally logged "CONVERSION COMPLETED"
                    // and showed the Success dialog, so a Blender crash or a Python error
                    // was reported to the user as a success.
                    isConverting = false;
                    bool succeeded = exitCode == 0 && File.Exists(expectedFbx);

                    AddLog("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
                    if (succeeded)
                    {
                        AddLog("✅ " + T("CONVERSION COMPLETED!"));
                        AddLog("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
                        // Make the result visible if the user exported inside the project.
                        string normalized = finalFolder.Replace("\\", "/");
                        if (normalized.StartsWith(Application.dataPath.Replace("\\", "/"), StringComparison.OrdinalIgnoreCase))
                            AssetDatabase.Refresh();
                        EditorUtility.DisplayDialog(T("Success! 🎉"),
                            TF("Conversion completed successfully!\n\nOutput: {0}", finalFolder), "OK");
                    }
                    else
                    {
                        AddLog("❌ " + TF("CONVERSION FAILED (Blender exit code {0})", exitCode));
                        AddLog("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
                        EditorUtility.DisplayDialog(T("Conversion failed"),
                            TF("Blender exited with code {0} and no FBX was produced.\n\nCheck the log for the Blender error.", exitCode), "OK");
                    }
                };
            };

            try
            {
                blenderProcess.Start();
                blenderProcess.BeginOutputReadLine();
                blenderProcess.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                // A failed Start() used to escape through OnGUI leaving isConverting == true
                // forever, which permanently greyed out the Convert button.
                isConverting = false;
                blenderProcess.Dispose();
                blenderProcess = null;
                AddLog("❌ " + TF("Could not start Blender: {0}", ex.Message));
                EditorUtility.DisplayDialog(T("Error"), TF("Could not start Blender:\n{0}", ex.Message), "OK");
            }
        }

        private string GenerateBlenderScript(string glbPath, string folder, string texturesFolder, string assetName)
        {
            glbPath = glbPath.Replace("\\", "/");
            folder = folder.Replace("\\", "/");
            texturesFolder = texturesFolder.Replace("\\", "/");

            return $@"
import bpy, os

glb_path = r'{glbPath}'
folder = r'{folder}'
textures_folder = r'{texturesFolder}'
asset_name = r'{assetName}'

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=glb_path)

texture_index = 0
for mat in bpy.data.materials:
    if not mat.node_tree:
        continue
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links

    principled = None
    for node in nodes:
        if node.type == 'BSDF_PRINCIPLED':
            principled = node
            break
    if not principled:
        principled = nodes.new('ShaderNodeBsdfPrincipled')
        output = None
        for node in nodes:
            if node.type == 'OUTPUT_MATERIAL':
                output = node
                break
        if output:
            links.new(principled.outputs['BSDF'], output.inputs['Surface'])

    for node in nodes:
        if node.type == 'TEX_IMAGE' and node.image:
            image = node.image
            base_name = os.path.basename(image.filepath)
            if not base_name or base_name.endswith(('/', '\\\\\\\\')):
                base_name = f'texture_{{texture_index:03d}}.png'
                texture_index += 1
            save_path = os.path.join(textures_folder, base_name)
            image.filepath_raw = save_path
            image.file_format = 'PNG'
            image.save()

            lower_name = node.name.lower()
            if 'basecolor' in lower_name or 'diffuse' in lower_name:
                links.new(node.outputs['Color'], principled.inputs['Base Color'])
            elif 'normal' in lower_name:
                normal_node = nodes.new('ShaderNodeNormalMap')
                links.new(node.outputs['Color'], normal_node.inputs['Color'])
                links.new(normal_node.outputs['Normal'], principled.inputs['Normal'])
            elif 'metallic' in lower_name or 'roughness' in lower_name:
                links.new(node.outputs['Color'], principled.inputs['Metallic'])
                links.new(node.outputs['Color'], principled.inputs['Roughness'])
            elif 'emissive' in lower_name:
                links.new(node.outputs['Color'], principled.inputs['Emission'])

fbx_output_path = os.path.join(folder, f'{{asset_name}}_converted_FBX.fbx')
bpy.ops.export_scene.fbx(filepath=fbx_output_path, path_mode='COPY', embed_textures=True)
print('Conversion completed!')
";
        }

        private void OnDestroy()
        {
            // HasExited throws InvalidOperationException when the process was never
            // started (e.g. Start() failed), and the handle was never disposed.
            if (blenderProcess != null)
            {
                try
                {
                    if (!blenderProcess.HasExited)
                    {
                        blenderProcess.Kill();
                        blenderProcess.WaitForExit(2000);
                    }
                }
                catch (Exception) { /* never started, or already gone */ }
                finally
                {
                    blenderProcess.Dispose();
                    blenderProcess = null;
                }
            }
        }
    }
}
