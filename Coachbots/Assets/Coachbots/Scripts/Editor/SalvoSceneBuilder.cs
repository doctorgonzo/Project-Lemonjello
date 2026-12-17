using System.Collections.Generic;
using System.IO;
using System.Linq;
using Coachbots.SalvoViewer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Coachbots.EditorTools
{
    /// <summary>
    /// Builds (or rebuilds) Assets/Scenes/Salvo.unity: a camera and the SALVO viewer with its flat-colour material, and
    /// adds it to the build settings after the arena. The scene is made alongside whatever is open, saved and closed, so
    /// the open scene is left as it was.
    /// </summary>
    public static class SalvoSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Salvo.unity";
        private const string MaterialPath = "Assets/Coachbots/Materials/SalvoFlat.mat";
        private const string ArenaPath = "Assets/Scenes/Arena.unity";

        [MenuItem("Coachbots/Build Salvo Scene")]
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
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = SalvoColors.SkyTop;
            cam.transform.position = new Vector3(1200f, 400f, -10f);
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            SceneManager_Move(camGo, scene);

            var viewerGo = new GameObject("Salvo Viewer");
            SalvoViewer.SalvoViewer viewer = viewerGo.AddComponent<SalvoViewer.SalvoViewer>();
            var so = new SerializedObject(viewer);
            so.FindProperty("flatMaterial").objectReferenceValue = mat;
            so.ApplyModifiedPropertiesWithoutUndo();
            SceneManager_Move(viewerGo, scene);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorSceneManager.CloseScene(scene, true);

            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            if (!scenes.Any(s => s.path == ArenaPath) && File.Exists(ArenaPath)) scenes.Insert(0, new EditorBuildSettingsScene(ArenaPath, true));
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[Coachbots] SALVO scene built at " + ScenePath);
        }

        private static void SceneManager_Move(GameObject go, UnityEngine.SceneManagement.Scene scene) =>
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
    }
}
