using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Coachbots.Net;
using Coachbots.Viewer;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Coachbots.BuildTools
{
    /// <summary>
    /// Makes the Windows build that goes to friends (multiplayer phase 8; designer 2026-12-16): the game server's address
    /// is baked in as a small text asset in Resources, the player is built into Builds/CoachbotsFriends (outside Assets,
    /// ignored by git), and the text asset is then put back as it was, so the editor keeps pointing at the local server
    /// and the repo doesn't change. Only what is under Assets goes into a build: nothing from Coachbots.Dev, no keys.
    /// <para>From the menu: Coachbots &gt; Build Friend Build (Windows)...</para>
    /// <para>From a terminal (with the editor closed):
    /// <c>Unity.exe -batchmode -quit -projectPath Coachbots -executeMethod Coachbots.BuildTools.FriendBuild.BuildFromCommandLine -serverUrl https://play.example.com</c></para>
    /// </summary>
    public sealed class FriendBuild : EditorWindow
    {
        private const string LastUrlPref = "Coachbots.FriendBuild.ServerUrl";
        private const string ResourcesFolder = "Assets/Coachbots/Resources";
        private const string BuildName = "Coachbots";
        private static string AssetPath => ResourcesFolder + "/" + ArenaViewer.BakedServerResource + ".txt";
        private static string ProjectFolder => Directory.GetParent(Application.dataPath).FullName;
        /// <summary>Where the build goes: the Unity project's Builds folder, which .gitignore leaves out.</summary>
        public static string OutputFolder => Path.Combine(ProjectFolder, "Builds", "CoachbotsFriends");
        /// <summary>The one file to send (designer 2026-12-16): the whole build, zipped, with a single Coachbots folder inside.</summary>
        public static string ZipPath => Path.Combine(ProjectFolder, "Builds", BuildName + ".zip");

        private string _url = "";
        private string _problem = "";

        [MenuItem("Coachbots/Build Friend Build (Windows)...")]
        private static void Open()
        {
            FriendBuild w = GetWindow<FriendBuild>(true, "Friend Build (Windows)", true);
            w._url = EditorPrefs.GetString(LastUrlPref, "");
            w._problem = "";
            w.minSize = w.maxSize = new Vector2(520f, 170f);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("The game server's address, baked into the build as its default:", EditorStyles.wordWrappedLabel);
            _url = EditorGUILayout.TextField("Server address", _url);
            bool ok = NetClient.TryHttpBase(_url, out string address);
            EditorGUILayout.LabelField(ok ? "Friends will connect to  " + address + "  (" + NetClient.WsUrl(address) + ")"
                : string.IsNullOrWhiteSpace(_url) ? "For example https://play.example.com" : "That isn't a server address.", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Makes one file to send:  " + ZipPath, EditorStyles.miniLabel);
            if (_problem.Length > 0) EditorGUILayout.HelpBox(_problem, MessageType.Warning);
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Cancel", GUILayout.Width(100f))) { Close(); return; }
                using (new EditorGUI.DisabledScope(!ok))
                {
                    if (GUILayout.Button("Build", GUILayout.Width(100f)))
                    {
                        if (EditorApplication.isPlayingOrWillChangePlaymode) { _problem = "Stop play mode first."; return; }
                        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                        EditorPrefs.SetString(LastUrlPref, _url.Trim());
                        Close();
                        // Build after this window's GUI pass has finished.
                        EditorApplication.delayCall += () => BuildAndReport(address);
                    }
                }
            }
            EditorGUILayout.Space(6f);
        }

        private static void BuildAndReport(string address)
        {
            string error = Build(address, out string exe);
            if (error == null)
            {
                EditorUtility.DisplayDialog("Friend build", "Built for " + address + ".\n\nSend friends this one file:\n" + ZipPath
                    + "\n\nThey extract it and run Coachbots.exe in the Coachbots folder.", "Show file");
                EditorUtility.RevealInFinder(ZipPath);
            }
            else EditorUtility.DisplayDialog("Friend build failed", error, "OK");
        }

        /// <summary>
        /// For -executeMethod: reads the address after -serverUrl, builds, and (in batch mode) exits with 0 or 1.
        /// </summary>
        public static void BuildFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.FindIndex(args, a => string.Equals(a, "-serverUrl", StringComparison.OrdinalIgnoreCase));
            string given = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            string error = given == null ? "Give the server address: -serverUrl https://play.example.com"
                : !NetClient.TryHttpBase(given, out string address) ? "Not a server address: " + given
                : Build(address, out _);
            if (error == null) Debug.Log("Friend build: done. Send " + ZipPath);
            else Debug.LogError("Friend build failed: " + error);
            if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
            else if (error != null) throw new InvalidOperationException(error);
        }

        /// <summary>Bakes the address in, builds the Windows player, and puts the project back as it was. Returns what went wrong, or null.</summary>
        public static string Build(string serverAddress, out string exePath)
        {
            exePath = Path.Combine(OutputFolder, BuildName + ".exe");
            if (!NetClient.TryHttpBase(serverAddress, out string address)) return "Not a server address: " + serverAddress;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Stop play mode first.";
            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled && !string.IsNullOrEmpty(s.path)).Select(s => s.path).ToArray();
            if (scenes.Length == 0) return "No scenes are ticked in the Build Profiles / Build Settings scene list.";
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                return "This Unity install has no Windows build support (add it in the Unity Hub).";

            // What was there before, so it can be put back exactly.
            bool hadFolder = AssetDatabase.IsValidFolder(ResourcesFolder);
            bool hadAsset = File.Exists(AssetPath);
            string before = hadAsset ? File.ReadAllText(AssetPath) : null;
            try
            {
                if (!hadFolder) AssetDatabase.CreateFolder(Path.GetDirectoryName(ResourcesFolder).Replace('\\', '/'), Path.GetFileName(ResourcesFolder));
                File.WriteAllText(AssetPath, address + "\n");
                AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceUpdate);

                // Start from an empty folder, so nothing from an older build ends up in the zip.
                if (Directory.Exists(OutputFolder)) Directory.Delete(OutputFolder, true);
                Directory.CreateDirectory(OutputFolder);
                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = exePath,
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None, // a release player: no development console, no script debugging
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;
                if (summary.result != BuildResult.Succeeded)
                    return $"The build {summary.result.ToString().ToLowerInvariant()} with {summary.totalErrors} error(s). The Console has the details.";

                // Unity leaves debugging symbols beside the game that aren't for handing out.
                foreach (string extra in new[] { BuildName + "_BurstDebugInformation_DoNotShip", BuildName + "_BackUpThisFolder_ButDontShipItWithYourGame" })
                {
                    string dir = Path.Combine(OutputFolder, extra);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }

                // One file to send: the folder zipped, as a single "Coachbots" folder inside.
                string staging = Path.Combine(ProjectFolder, "Builds", "zip-staging");
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Directory.CreateDirectory(staging);
                try
                {
                    Directory.Move(OutputFolder, Path.Combine(staging, BuildName));
                    if (File.Exists(ZipPath)) File.Delete(ZipPath);
                    ZipFile.CreateFromDirectory(staging, ZipPath, System.IO.Compression.CompressionLevel.Optimal, false);
                }
                finally
                {
                    string moved = Path.Combine(staging, BuildName);
                    if (Directory.Exists(moved) && !Directory.Exists(OutputFolder)) Directory.Move(moved, OutputFolder);
                    if (Directory.Exists(staging)) Directory.Delete(staging, true);
                }
                return null;
            }
            catch (Exception e) { return e.Message; }
            finally
            {
                try
                {
                    if (hadAsset)
                    {
                        File.WriteAllText(AssetPath, before);
                        AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceUpdate);
                    }
                    else
                    {
                        AssetDatabase.DeleteAsset(AssetPath);
                        if (!hadFolder && AssetDatabase.IsValidFolder(ResourcesFolder) && !Directory.EnumerateFileSystemEntries(ResourcesFolder).Any())
                            AssetDatabase.DeleteAsset(ResourcesFolder);
                    }
                    AssetDatabase.Refresh();
                }
                catch (Exception e) { Debug.LogWarning("Friend build: couldn't put " + AssetPath + " back as it was: " + e.Message); }
            }
        }
    }
}
