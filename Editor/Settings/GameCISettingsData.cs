using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Settings
{
    public class GameCISettingsData : ScriptableObject
    {
        public const string k_MyCustomSettingsPath = "Assets/Editor/GameCISettings.asset";

        [SerializeField]
        public Boolean AWS;
        [SerializeField]
        public Boolean K8s;

        [SerializeField]
        public Boolean OverrideEnabled;

        [SerializeField]
        public string CloudRunnerBranch = "main";

        [SerializeField]
        public string CloudRunnerRemoteUrl = "https://github.com/game-ci/unity-builder";

        [SerializeField]
        public string CloudRunnerBaseStack = "game-ci";

        [SerializeField]
        public List<InputOverride> Overrides = new List<InputOverride>();

        [SerializeField]
        public string OverrideCommand = GoogleCloudPullSecretOverride;

        private static readonly string GoogleCloudPullSecretOverride = "gcloud secrets versions access 1 --secret=\"{0}\"";

        internal static GameCISettingsData GetOrCreateSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<GameCISettingsData>(k_MyCustomSettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<GameCISettingsData>();
                settings.AWS = false;
                settings.Overrides = new List<InputOverride>();
                Directory.CreateDirectory(Path.GetDirectoryName(k_MyCustomSettingsPath));
                AssetDatabase.CreateAsset(settings, k_MyCustomSettingsPath);
                AssetDatabase.SaveAssets();
            }
            return settings;
        }

        internal static SerializedObject GetSerializedSettings()
        {
            return new SerializedObject(GetOrCreateSettings());
        }
    }
}
