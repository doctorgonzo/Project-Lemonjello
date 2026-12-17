using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Coachbots.EditorTools
{
    /// <summary>
    /// Builds (or rebuilds) Assets/Scenes/Punch.unity: a camera and the Punch! viewer with the alpha-blended flat
    /// material, and adds it to the build settings after the arena. Made alongside whatever is open, saved and closed.
    /// </summary>
    public static class PunchSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Punch.unity";
        private const string MaterialPath = "Assets/Coachbots/Materials/SalvoFlat.mat";
        private const string ArenaPath = "Assets/Scenes/Arena.unity";

        [MenuItem("Coachbots/Build Punch Scene")]
        public static void Build()
        {
            Directory.CreateDirectory("Assets/Coachbots/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Coachbots/SalvoFlat"));
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            Camera cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            cam.orthographic = true;
            cam.orthographicSize = 540f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Viewer.NeonPalette.Background;
            cam.transform.position = new Vector3(0f, 0f, -10f);
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            Move(camGo, scene);

            var viewerGo = new GameObject("Punch Viewer");
            PunchViewer.PunchViewer viewer = viewerGo.AddComponent<PunchViewer.PunchViewer>();
            var so = new SerializedObject(viewer);
            so.FindProperty("flatMaterial").objectReferenceValue = mat;
            so.ApplyModifiedPropertiesWithoutUndo();
            Move(viewerGo, scene);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorSceneManager.CloseScene(scene, true);

            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            if (!scenes.Any(s => s.path == ArenaPath) && File.Exists(ArenaPath)) scenes.Insert(0, new EditorBuildSettingsScene(ArenaPath, true));
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[Coachbots] Punch! scene built at " + ScenePath);
        }

        private static void Move(GameObject go, UnityEngine.SceneManagement.Scene scene) =>
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
    }
}
