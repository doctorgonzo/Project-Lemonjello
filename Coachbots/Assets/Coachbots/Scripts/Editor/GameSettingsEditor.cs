using System;
using System.Reflection;
using Object = UnityEngine.Object;
using System.Collections.Generic;
using System.IO;
using Coachbots.GameSettings;
using Coachbots.Settings;
using UnityEditor;
using UnityEngine;

namespace Coachbots.EditorTools
{
    /// <summary>
    /// The Inspector for the Arena and SALVO settings assets: every setting (minus those each room or arena layout
    /// picks), and the server's settings file kept in step: any change here rewrites it, ready for the next restart.
    /// </summary>
    [CustomEditor(typeof(GameSettingsAsset), true)]
    public sealed class GameSettingsEditor : Editor
    {
        /// <summary>
        /// One setting with its tooltip (Settings/SettingTips.cs), and the settings inside it (a gun, a part, a chassis)
        /// each with theirs. Lists show their own tooltip on every element.
        /// </summary>
        private static void DrawWithTips(SerializedProperty p, Type owner, string inheritedTip = null)
        {
            FieldInfo field = owner?.GetField(p.name, BindingFlags.Public | BindingFlags.Instance);
            string tip = (field != null ? SettingTips.For(owner.Name, field.Name) : null) ?? inheritedTip ?? "";
            var label = new GUIContent(p.displayName, tip);
            Type type = field?.FieldType;
            if (p.propertyType == SerializedPropertyType.Generic && !p.isArray)
            {
                p.isExpanded = EditorGUILayout.Foldout(p.isExpanded, label, true);
                if (!p.isExpanded) return;
                EditorGUI.indentLevel++;
                foreach (SerializedProperty child in ChildrenByName(p)) DrawWithTips(child, type);
                EditorGUI.indentLevel--;
            }
            else if (p.isArray && p.propertyType == SerializedPropertyType.Generic)
            {
                p.isExpanded = EditorGUILayout.Foldout(p.isExpanded, label, true);
                if (!p.isExpanded) return;
                EditorGUI.indentLevel++;
                p.arraySize = EditorGUILayout.DelayedIntField(new GUIContent("Size", tip), p.arraySize);
                Type element = type == null ? null : type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments()[0] : null;
                for (int i = 0; i < p.arraySize; i++)
                {
                    SerializedProperty e = p.GetArrayElementAtIndex(i);
                    if (e.propertyType == SerializedPropertyType.Generic) DrawElement(e, element, tip);
                    else EditorGUILayout.PropertyField(e, new GUIContent(e.displayName, tip), true);
                }
                EditorGUI.indentLevel--;
            }
            else EditorGUILayout.PropertyField(p, label, true);
        }

        /// <summary>The settings inside a group setting (a gun, a part, a chassis), alphabetical.</summary>
        private static List<SerializedProperty> ChildrenByName(SerializedProperty parent)
        {
            var list = new List<SerializedProperty>();
            SerializedProperty child = parent.Copy(), end = parent.GetEndProperty();
            bool enter = true;
            while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
            {
                enter = false;
                list.Add(child.Copy());
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        private static void DrawElement(SerializedProperty e, Type type, string tip)
        {
            e.isExpanded = EditorGUILayout.Foldout(e.isExpanded, new GUIContent(e.displayName, tip), true);
            if (!e.isExpanded) return;
            EditorGUI.indentLevel++;
            foreach (SerializedProperty child in ChildrenByName(e)) DrawWithTips(child, type);
            EditorGUI.indentLevel--;
        }

        public override void OnInspectorGUI()
        {
            var asset = (GameSettingsAsset)target;
            string file = GameSettingsFiles.ServerFile(asset.Slot);
            EditorGUILayout.HelpBox(
                "Local play uses these settings as soon as you press Play.\n" +
                "Online games use the server's settings file, which is rewritten whenever you change something here. " +
                "Restart the server to use it. Players' games follow the server's settings while connected.\n" +
                "Anyone hosting a server can edit that text file instead (no Unity needed).\n\n" +
                (file != null ? "Server file: " + file : "No server folder (Coachbots.Dev/Server) was found next to this project, so no file is written."),
                MessageType.Info);

            serializedObject.Update();
            SerializedProperty values = serializedObject.FindProperty("Settings");
            EditorGUI.BeginChangeCheck();
            // Grouped by category, alphabetical inside each group (Settings/SettingGroups.cs).
            foreach (SettingGroups.Group g in SettingGroups.Ordered(asset.ValuesType, asset.Slot.PerRoom))
            {
                if (g.Name != null)
                {
                    string key = "Coachbots.Settings.Group." + asset.Slot.Game + "." + g.Name;
                    EditorGUILayout.Space(4f);
                    bool open = EditorGUILayout.Foldout(SessionState.GetBool(key, true), g.Name, true, EditorStyles.foldoutHeader);
                    SessionState.SetBool(key, open);
                    if (!open) continue;
                }
                EditorGUI.indentLevel++;
                foreach (FieldInfo f in g.Fields)
                {
                    SerializedProperty sp = values.FindPropertyRelative(f.Name);
                    if (sp != null) DrawWithTips(sp, asset.ValuesType);
                }
                EditorGUI.indentLevel--;
            }
            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                GameSettingsFiles.Changed(asset);
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Reset to built-in defaults") &&
                    EditorUtility.DisplayDialog("Reset settings", $"Put every {asset.name} value back to the built-in default?", "Reset", "Cancel"))
                {
                    Undo.RecordObject(asset, "Reset settings");
                    asset.ResetToDefaults();
                    EditorUtility.SetDirty(asset);
                    GameSettingsFiles.Changed(asset);
                }
                using (new EditorGUI.DisabledScope(file == null || !File.Exists(file)))
                {
                    if (GUILayout.Button("Import the server's file")) GameSettingsFiles.Import(asset, true);
                    if (GUILayout.Button("Show the server's file")) EditorUtility.RevealInFinder(file);
                }
            }
            if (file != null && GUILayout.Button("Write the server's file now")) GameSettingsFiles.Write(asset);
        }
    }

    /// <summary>Creating the settings assets, and the server's settings files that mirror them.</summary>
    [InitializeOnLoad, Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class GameSettingsFiles
    {
        private const string Folder = "Assets/Coachbots/Resources/" + GameSettingsAssets.Folder;
        private static readonly HashSet<GameSettingsAsset> Pending = new HashSet<GameSettingsAsset>();

        static GameSettingsFiles()
        {
            // An undo or redo of a settings change rewrites the file too.
            Undo.undoRedoPerformed += () =>
            {
                foreach (Object o in Selection.objects) if (o is GameSettingsAsset a) Changed(a);
            };
        }

        /// <summary>The server's settings file for a game (Coachbots.Dev/Server/data/settings), or null without a server folder.</summary>
        public static string ServerFile(SettingsSlot slot)
        {
            string server = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Coachbots.Dev", "Server"));
            return Directory.Exists(server) ? Path.Combine(server, "data", "settings", slot.Game + ".json") : null;
        }

        /// <summary>After an edit: the settings in force now (in play mode too), and the server file once the editing pauses.</summary>
        public static void Changed(GameSettingsAsset asset)
        {
            foreach (string problem in asset.Use()) Debug.LogWarning($"[Coachbots] {asset.name}: {problem}");
            if (Pending.Add(asset) && Pending.Count == 1) EditorApplication.delayCall += Flush;
        }

        private static void Flush()
        {
            foreach (GameSettingsAsset a in Pending) if (a != null) Write(a);
            Pending.Clear();
        }

        public static void Write(GameSettingsAsset asset)
        {
            string file = ServerFile(asset.Slot);
            if (file == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, asset.ToText());
        }

        /// <summary>Reads the server's file into the asset (missing entries keep the asset's values).</summary>
        public static void Import(GameSettingsAsset asset, bool report)
        {
            string file = ServerFile(asset.Slot);
            SettingsText.Node node = SettingsText.Parse(File.ReadAllText(file), out string error);
            if (node == null) { EditorUtility.DisplayDialog("Couldn't read the server's file", error, "OK"); return; }
            Undo.RecordObject(asset, "Import settings");
            var problems = new List<string>();
            SettingsText.Apply(node, asset.Values, problems, asset.Slot.PerRoom);
            EditorUtility.SetDirty(asset);
            asset.Use();
            foreach (string p in problems) Debug.LogWarning($"[Coachbots] {file}: {p}");
            if (report) Debug.Log($"[Coachbots] {asset.name}: imported {file}" + (problems.Count > 0 ? $" ({problems.Count} problems, see warnings)" : ""));
        }

        [MenuItem("Coachbots/Create Settings Assets")]
        public static void CreateAssets()
        {
            Create<ArenaSettingsAsset>(GameSettingsAssets.ArenaName);
            Create<SalvoSettingsAsset>(GameSettingsAssets.SalvoName);
            Create<PunchSettingsAsset>(GameSettingsAssets.PunchName);
            AssetDatabase.SaveAssets();
        }

        /// <summary>Makes a settings asset if there isn't one: from the server's file if it has one, else the defaults (and writes the file).</summary>
        private static void Create<T>(string name) where T : GameSettingsAsset
        {
            string path = $"{Folder}/{name}.asset";
            if (AssetDatabase.LoadAssetAtPath<T>(path) != null) { Debug.Log($"[Coachbots] {path} already exists"); return; }
            Directory.CreateDirectory(Folder);
            var asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            string file = ServerFile(asset.Slot);
            if (file != null && File.Exists(file)) Import(asset, true);
            else Write(asset);
            Debug.Log($"[Coachbots] Created {path}");
        }
    }
}
