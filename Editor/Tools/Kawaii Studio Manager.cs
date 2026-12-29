// Studio Manager -- the Kawaii Studio hub.
//
// This used to double as a package manager: it downloaded individual .cs files from
// raw.githubusercontent and overwrote them in place to "update" tools. That mechanism is
// gone. Installation and updates are the VRChat Creator Companion's job now (the package
// is published to a VPM listing), so the Manager is a launcher plus the one place that
// shows the state of the WORKSPACE: "Assets/Kawaii Studio", where the package installs its
// shaders and materials and where every tool writes (see KawaiiStudioWorkspace). No
// network calls.
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    public class KawaiiStudioManager : EditorWindow
    {
        private const string VERSION = KawaiiStudioVersion.Current;
        private const string GITHUB_URL = "https://github.com/kawaiistudio/KSUnityTools";
        private const string DISCORD_URL = "https://discord.gg/xAeJrSAgqG";
        private const string LISTING_URL = "https://kawaiistudio.github.io/KSUnityTools/";

        private struct Tool
        {
            public string Name;
            public string Description;
            public string MenuPath;
            public Tool(string name, string description, string menuPath)
            {
                Name = name; Description = description; MenuPath = menuPath;
            }
        }

        // Core tools compile without the VRChat SDK.
        private static readonly Tool[] CoreTools =
        {
            new Tool("Kawaii Studio Link", "Connect this project to the Kawaii Studio app",
                "Kawaii Studio/Kawaii Studio Link"),
            new Tool("Desktop Avatar", "Your avatar alive on your desktop: check it, build it and send it there in one click",
                "Kawaii Studio/Desktop Avatar"),
            new Tool("Prefab Optimizer", "Make an avatar lighter without breaking it: textures, audio, polygons",
                "Kawaii Studio/Prefab Optimizer"),
            new Tool("Video Animator", "Put a looping video on an avatar or an object",
                "Kawaii Studio/Video Animator"),
            new Tool("Controller To Anim", "Turn several animations of a controller into a single one",
                "Kawaii Studio/Universal Tools/Controller To Anim"),
            new Tool("Texture Asset To PNG", "Turn .asset textures into PNG files you can edit, and back",
                "Kawaii Studio/Universal Tools/Texture Asset To PNG"),
            new Tool("Missing Script Remover", "Remove the missing scripts that stop an avatar upload",
                "Kawaii Studio/Universal Tools/Missing Script Remover"),
            new Tool("Mesh Bone Extractor", "Take hair, clothing or a prop out of an avatar (by WiLLi)",
                "Kawaii Studio/Universal Tools/Mesh Bone Extractor"),
            new Tool("Transform Mirror", "Copy a pose or an object to the other side of an avatar (by WiLLi)",
                "Kawaii Studio/Universal Tools/Transform Mirror"),
            new Tool("GLB to FBX Converter", "Convert .glb models to .fbx through Blender",
                "Kawaii Studio/GLB to FBX Converter"),
            new Tool("Kawaii Exporter", "Export a prefab and its dependencies to a .unitypackage",
                "Kawaii Studio/Universal Tools/Kawaii Exporter"),
        };

        // These live in the VRChat-gated assembly; their menu items only exist when the SDK is.
        private static readonly Tool[] VrcTools =
        {
            new Tool("Radial Menu Builder", "Build and test your avatar's menu on the wheel of the game (by WiLLi)",
                "Kawaii Studio/VRC/Radial Menu Builder"),
            new Tool("Skin Touch", "Skin that gives way where a hand presses it, on any shader",
                "Kawaii Studio/VRC/Skin Touch"),
            new Tool("Clothes Folds", "Clothes that crease where the body bends, on any shader",
                "Kawaii Studio/VRC/Clothes Folds"),
            new Tool("Clothes Slide", "Clothes you can pull with your hand in VR: sleeves, gloves, socks, stockings",
                "Kawaii Studio/VRC/Clothes Slide"),
            new Tool("IK Grab", "Friends take you by the head, the hands, the feet or the torso, and pose you",
                "Kawaii Studio/VRC/IK Grab"),
            new Tool("Menu Colorizer", "Gradient, rainbow and bold labels for your VRChat menu",
                "Kawaii Studio/VRC/Menu Colorizer"),
            new Tool("PC to Quest Converter", "Make a Quest version of your avatar",
                "Kawaii Studio/VRC/PC to Quest Converter"),
            new Tool("KS Anti-Rip", "Protects your avatar against theft. You set it in the Kawaii Studio app",
                "Kawaii Studio/VRC/KS Anti-Rip"),
            new Tool("NSFW Detector", "Scan an avatar for NSFW content before upload",
                "Kawaii Studio/VRC/NSFW Detector"),
            new Tool("Contact Scanner", "Lists everything on an avatar that reacts to touch (contacts)",
                "Kawaii Studio/VRC/Contact Scanner"),
            new Tool("Ultimate Constraint Tool", "Copy the constraints of an avatar to another one",
                "Kawaii Studio/VRC/Ultimate Constraint Tool"),
            new Tool("Tail to PhysBones", "Turn Tail Animator tails and hair into VRChat PhysBones",
                "Kawaii Studio/VRC/Tail to PhysBones"),
        };

        /// <summary>A place under the banner for a part of the package this assembly does not know (Desktop/Editor: the desktop avatar's switch).</summary>
        public static Action<EditorWindow> Top;

        private Vector2 _scroll;
        private bool _sdkPresent;

        // workspace state, read once per focus (the stamp is a file) and after every action here
        private bool _wsInstalled;
        private string _wsVersion = "";
        private KawaiiStudioWorkspace.Report _wsReport;

        [MenuItem("Kawaii Studio/Studio Manager", priority = 0)]
        public static void ShowWindow()
        {
            var window = GetWindow<KawaiiStudioManager>("Kawaii Studio");
            window.minSize = new Vector2(420, 560);
            window.Show();
        }

        private void OnEnable()
        {
            // The SDK ships its editor code in an assembly named "VRC.SDK3.*". If one is
            // loaded, the VRChat tools' menu items are registered and safe to invoke.
            _sdkPresent = AppDomain.CurrentDomain.GetAssemblies()
                .Any(a => a.GetName().Name.StartsWith("VRC.SDK3", StringComparison.Ordinal));
            RefreshWorkspaceState();
        }

        private void OnFocus() => RefreshWorkspaceState();

        private void RefreshWorkspaceState()
        {
            try
            {
                _wsReport = KawaiiStudioWorkspace.EnsureInstalled();   // a no-op once checked this session
                _wsInstalled = KawaiiStudioWorkspace.IsInstalled;
                _wsVersion = KawaiiStudioWorkspace.InstalledVersion;
            }
            catch (Exception e)
            {
                _wsInstalled = false;
                _wsVersion = "";
                Debug.LogWarning("[Kawaii Studio] workspace state unavailable: " + e.Message);
            }
        }

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            KawaiiStudioGUI.DrawBanner(
                "STUDIO MANAGER",
                T("Your Kawaii Studio toolbox"),
                VERSION,
                KawaiiStudioBranding.Logo,
                KawaiiStudioBranding.Banner);

            LanguagePopup();
            GUILayout.Space(4);

            Top?.Invoke(this);

            // the tools are what one comes for; the workspace is only first when it needs something
            bool attention = NeedsAttention();
            if (attention)
                KawaiiStudioGUI.DrawSection(T("Workspace"), KawaiiStudioGUI.AccentPurple, DrawWorkspace);

            KawaiiStudioGUI.DrawSection(T("VRChat Tools"), KawaiiStudioGUI.AccentPink, () =>
            {
                if (!_sdkPresent)
                    KawaiiStudioGUI.Banner(
                        T("These tools need the VRChat SDK. Install it (via VCC) and they light up here."),
                        KawaiiStudioGUI.MessageKind.Info);

                foreach (var tool in VrcTools)
                    DrawToolRow(tool, _sdkPresent);
            });

            KawaiiStudioGUI.DrawSection(T("Tools"), KawaiiStudioGUI.AccentCyan, () =>
            {
                foreach (var tool in CoreTools)
                    DrawToolRow(tool, true);
            });

            if (!attention)
                KawaiiStudioGUI.DrawSection(T("Workspace"), KawaiiStudioGUI.AccentPurple, DrawWorkspace);

            KawaiiStudioGUI.DrawSection(T("Updates"), KawaiiStudioGUI.AccentOrange, () =>
            {
                KawaiiStudioGUI.Banner(
                    T("Updates are handled by the VRChat Creator Companion. When a new version ships, VCC offers it automatically -- nothing to download here."),
                    KawaiiStudioGUI.MessageKind.Info);

                if (KawaiiStudioGUI.SecondaryButton(T("Open Install Page")))
                    Application.OpenURL(LISTING_URL);
            });

            KawaiiStudioGUI.DrawSection(T("Community"), KawaiiStudioGUI.AccentGreen, () =>
            {
                EditorGUILayout.BeginHorizontal();
                if (KawaiiStudioGUI.PrimaryButton("Discord"))
                    Application.OpenURL(DISCORD_URL);
                if (KawaiiStudioGUI.SecondaryButton("GitHub"))
                    Application.OpenURL(GITHUB_URL);
                EditorGUILayout.EndHorizontal();
            });

            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ workspace

        private bool NeedsAttention()
        {
            var scan = KawaiiStudioProjectRepair.LastScan ?? _wsReport?.Project;
            return !_wsInstalled || _wsVersion != VERSION || (_wsReport != null && _wsReport.Errors.Count > 0) || (scan != null && scan.FixableCount > 0);
        }

        private void DrawWorkspace()
        {
            bool upToDate = _wsInstalled && _wsVersion == VERSION;
            string status = !_wsInstalled ? T("Not installed")
                : upToDate ? T("Installed, up to date")
                : TF("Installed from {0}, package is {1}", _wsVersion, VERSION);

            KawaiiStudioGUI.KeyValueRow(T("Folder"), KawaiiStudioPaths.Workspace);
            KawaiiStudioGUI.KeyValueRow(T("Status"), status, upToDate ? KawaiiStudioGUI.SuccessColor : KawaiiStudioGUI.WarningColor);
            KawaiiStudioGUI.KeyValueRow(T("Package"),
                KawaiiStudioPaths.IsLegacyLayout ? T(".unitypackage install (the package is the workspace)") : KawaiiStudioPaths.PackageRoot);

            GUILayout.Space(4);
            KawaiiStudioGUI.Banner(
                T("Everything the tools make is saved in this folder. Your own materials are never replaced. For the Video Animator, put ffmpeg in ThirdParty/FFMPEG."),
                KawaiiStudioGUI.MessageKind.Info);

            if (_wsReport != null && _wsReport.Errors.Count > 0)
                KawaiiStudioGUI.Banner(TF("Last check reported: {0}", string.Join(" | ", _wsReport.Errors)), KawaiiStudioGUI.MessageKind.Error);

            // what the last look inside the project found (older installs, duplicate shaders,
            // pink materials, stray output folders, FFMPEG in the old place)
            var scan = KawaiiStudioProjectRepair.LastScan ?? _wsReport?.Project;
            if (scan != null && !scan.Clean)
            {
                KawaiiStudioGUI.Banner(scan.Summary(),
                    scan.FixableCount > 0 ? KawaiiStudioGUI.MessageKind.Warning : KawaiiStudioGUI.MessageKind.Info);
                foreach (var f in scan.Findings.Take(8))
                    GUILayout.Label("• " + f.Path + (f.Fixable ? "" : "  " + T("(left as is)")), KawaiiStudioGUI.InfoLabelStyle);
                if (scan.Findings.Count > 8)
                    GUILayout.Label("… " + TF("and {0} more (the Console has the full list)", scan.Findings.Count - 8), KawaiiStudioGUI.InfoLabelStyle);
            }
            else if (scan != null)
            {
                KawaiiStudioGUI.Banner(T("Project scan: nothing left behind by older installs."), KawaiiStudioGUI.MessageKind.Success);
            }

            GUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (KawaiiStudioGUI.PrimaryButton(_wsInstalled ? T("Repair / Update") : T("Install")))
            {
                _wsReport = KawaiiStudioWorkspace.Reinstall();
                _wsInstalled = KawaiiStudioWorkspace.IsInstalled;
                _wsVersion = KawaiiStudioWorkspace.InstalledVersion;
                Debug.Log(_wsReport.ToString());
            }
            if (KawaiiStudioGUI.SecondaryButton(T("Scan Project")))
            {
                var s = KawaiiStudioProjectRepair.Scan();
                Debug.Log("[Kawaii Studio] " + s);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();   // two rows: four buttons do not fit side by side in every language
            using (new EditorGUI.DisabledScope(scan == null || scan.FixableCount == 0))
            {
                if (KawaiiStudioGUI.SecondaryButton(scan != null && scan.FixableCount > 0 ? TF("Repair {0}", scan.FixableCount) : T("Repair")))
                {
                    var rep = KawaiiStudioProjectRepair.Repair(scan);
                    KawaiiStudioProjectRepair.Scan();
                    EditorUtility.DisplayDialog("Kawaii Studio", rep.ToString(), "OK");
                }
            }
            using (new EditorGUI.DisabledScope(!_wsInstalled))
            {
                if (KawaiiStudioGUI.SecondaryButton(T("Open Folder")))
                    KawaiiStudioWorkspace.MenuOpenFolder();
            }
            EditorGUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------------ tools

        private void DrawToolRow(Tool tool, bool enabled)
        {
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.BeginVertical();
            GUILayout.Label(tool.Name, KawaiiStudioGUI.H3);
            GUILayout.Label(T(tool.Description), KawaiiStudioGUI.InfoLabelStyle);
            EditorGUILayout.EndVertical();

            GUILayout.FlexibleSpace();

            using (new EditorGUI.DisabledScope(!enabled))
            {
                if (KawaiiStudioGUI.SecondaryButton(T("Open"), GUILayout.MinWidth(84), GUILayout.ExpandWidth(false)))
                {
                    if (!EditorApplication.ExecuteMenuItem(tool.MenuPath))
                        Debug.LogWarning($"[Kawaii Studio] Could not open \"{tool.Name}\". " +
                                         "Its menu item wasn't found -- is the VRChat SDK installed?");
                }
            }

            EditorGUILayout.EndHorizontal();
            KawaiiStudioGUI.Separator();
        }
    }
}
