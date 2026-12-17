using System.IO;
using System.Linq;
using Coachbots.Viewer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Coachbots.EditorTools
{
    /// <summary>Builds (or rebuilds) Assets/Scenes/Arena.unity: camera, bloom, neon material and the viewer.</summary>
    public static class ArenaSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Arena.unity";
        private const string MaterialPath = "Assets/Coachbots/Materials/Neon.mat";
        private const string ProfilePath = "Assets/Coachbots/Settings/ArenaBloom.asset";

        [MenuItem("Coachbots/Build Arena Scene")]
        public static void Build()
        {
            Directory.CreateDirectory("Assets/Coachbots/Materials");
            Directory.CreateDirectory("Assets/Coachbots/Settings");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Coachbots/NeonAdditive"));
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }

            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
                Bloom bloom = profile.Add<Bloom>(true);
                bloom.intensity.Override(0.84f);
                bloom.threshold.Override(0.55f);
                bloom.scatter.Override(0.65f);
                bloom.highQualityFiltering.Override(true);
                bloom.name = "Bloom";
                AssetDatabase.AddObjectToAsset(bloom, profile);
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            Camera cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = NeonPalette.Background;
            cam.transform.position = new Vector3(800f, 470f, -10f);
            UniversalAdditionalCameraData data = camGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;

            var volGo = new GameObject("Neon Bloom");
            Volume vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            var viewerGo = new GameObject("Arena Viewer");
            ArenaViewer viewer = viewerGo.AddComponent<ArenaViewer>();
            var so = new SerializedObject(viewer);
            so.FindProperty("neonMaterial").objectReferenceValue = mat;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            // The arena first; other scenes (SALVO) stay in the list.
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }
                .Concat(System.Linq.Enumerable.Where(EditorBuildSettings.scenes, s => s.path != ScenePath)).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[Coachbots] Arena scene built at " + ScenePath);
        }
    }
}
