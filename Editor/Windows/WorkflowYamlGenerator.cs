using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Windows
{
    public class WorkflowYamlGenerator : EditorWindow
    {
        [MenuItem("Window/Game CI/Workflow YAML Generator")]
        public static void ShowWindow()
        {
            var window = GetWindow<WorkflowYamlGenerator>("Workflow Generator");
            window.minSize = new Vector2(500, 600);
        }

        // Basic settings
        private string _workflowName = "Game CI Build";
        private int _triggerIndex = 0;
        private readonly string[] _triggerOptions = { "Push to main", "Pull Request", "Manual Dispatch", "Push + PR", "Scheduled (Cron)" };
        private string _cronExpression = "0 6 * * 1";

        // Build settings
        private int _platformIndex = 0;
        private readonly string[] _platformOptions = { "StandaloneLinux64", "StandaloneWindows64", "StandaloneOSX", "iOS", "Android", "WebGL" };
        private string _unityVersion = "";
        private string _buildMethod = "";
        private bool _manualExit = false;

        // Provider settings
        private int _providerIndex = 0;
        private readonly string[] _providerOptions = { "local", "local-docker", "aws", "k8s", "cli" };

        // Cache settings
        private bool _localCacheEnabled = false;
        private bool _localCacheLibrary = true;
        private bool _localCacheLfs = false;
        private bool _skipCache = false;

        // LFS settings
        private bool _lfsEnabled = true;
        private string _lfsTransferAgent = "";
        private string _lfsStoragePaths = "";

        // Git hooks
        private bool _gitHooksEnabled = false;
        private string _gitHooksSkipList = "";

        // Secrets
        private int _secretSourceIndex = 0;
        private readonly string[] _secretSourceOptions = { "(none)", "aws-ssm", "gcp-secret-manager", "azure-key-vault", "hashicorp-vault" };

        // Submodules
        private string _submoduleProfilePath = "";

        // Advanced
        private bool _asyncOrchestrator = false;
        private string _customJob = "";
        private string _providerExecutable = "";

        // UI state
        private Vector2 _scrollPos;
        private Vector2 _outputScrollPos;
        private string _generatedYaml = "";
        private bool _showAdvanced = false;
        private bool _showOutput = false;

        private void OnGUI()
        {
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            EditorGUILayout.LabelField("Workflow YAML Generator", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Configure your Game CI build workflow visually. The generated YAML can be copied into your .github/workflows/ directory.",
                MessageType.Info);
            EditorGUILayout.Space(8);

            DrawWorkflowSection();
            EditorGUILayout.Space(4);
            DrawBuildSection();
            EditorGUILayout.Space(4);
            DrawProviderSection();
            EditorGUILayout.Space(4);
            DrawCacheSection();
            EditorGUILayout.Space(4);
            DrawLfsSection();
            EditorGUILayout.Space(4);
            DrawHooksSection();
            EditorGUILayout.Space(4);
            DrawSecretsSection();
            EditorGUILayout.Space(4);
            DrawSubmodulesSection();
            EditorGUILayout.Space(4);

            _showAdvanced = EditorGUILayout.Foldout(_showAdvanced, "Advanced", true);
            if (_showAdvanced)
            {
                EditorGUI.indentLevel++;
                _asyncOrchestrator = EditorGUILayout.Toggle("Async Orchestrator", _asyncOrchestrator);
                _providerExecutable = EditorGUILayout.TextField("Provider Executable", _providerExecutable);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(8);

            if (GUILayout.Button("Generate YAML", GUILayout.Height(30)))
            {
                _generatedYaml = GenerateYaml();
                _showOutput = true;
            }

            if (_showOutput && !string.IsNullOrEmpty(_generatedYaml))
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField("Generated Workflow", EditorStyles.boldLabel);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy to Clipboard"))
                {
                    EditorGUIUtility.systemCopyBuffer = _generatedYaml;
                    Debug.Log("[GameCI] Workflow YAML copied to clipboard");
                }
                if (GUILayout.Button("Save to File"))
                {
                    var savePath = EditorUtility.SaveFilePanel("Save Workflow YAML",
                        System.IO.Path.Combine(Application.dataPath, "../.github/workflows"),
                        "game-ci-build.yml", "yml");
                    if (!string.IsNullOrEmpty(savePath))
                    {
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(savePath));
                        System.IO.File.WriteAllText(savePath, _generatedYaml);
                        Debug.Log($"[GameCI] Workflow saved to {savePath}");
                    }
                }
                EditorGUILayout.EndHorizontal();

                _outputScrollPos = EditorGUILayout.BeginScrollView(_outputScrollPos, GUILayout.MaxHeight(400));
                EditorGUILayout.TextArea(_generatedYaml, EditorStyles.textArea);
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawWorkflowSection()
        {
            EditorGUILayout.LabelField("Workflow", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _workflowName = EditorGUILayout.TextField("Name", _workflowName);
            _triggerIndex = EditorGUILayout.Popup("Trigger", _triggerIndex, _triggerOptions);
            if (_triggerIndex == 4) // Cron
            {
                _cronExpression = EditorGUILayout.TextField("Cron Expression", _cronExpression);
            }
            EditorGUI.indentLevel--;
        }

        private void DrawBuildSection()
        {
            EditorGUILayout.LabelField("Build", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _platformIndex = EditorGUILayout.Popup("Target Platform", _platformIndex, _platformOptions);
            _unityVersion = EditorGUILayout.TextField("Unity Version (blank=auto)", _unityVersion);
            _buildMethod = EditorGUILayout.TextField("Build Method (optional)", _buildMethod);
            if (!string.IsNullOrEmpty(_buildMethod))
            {
                _manualExit = EditorGUILayout.Toggle("Manual Exit", _manualExit);
            }
            EditorGUI.indentLevel--;
        }

        private void DrawProviderSection()
        {
            EditorGUILayout.LabelField("Provider", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _providerIndex = EditorGUILayout.Popup("Strategy", _providerIndex, _providerOptions);
            EditorGUI.indentLevel--;
        }

        private void DrawCacheSection()
        {
            EditorGUILayout.LabelField("Caching", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _skipCache = EditorGUILayout.Toggle("Skip Cache", _skipCache);
            if (!_skipCache)
            {
                _localCacheEnabled = EditorGUILayout.Toggle("Local Cache Enabled", _localCacheEnabled);
                if (_localCacheEnabled)
                {
                    _localCacheLibrary = EditorGUILayout.Toggle("Cache Library", _localCacheLibrary);
                    _localCacheLfs = EditorGUILayout.Toggle("Cache LFS", _localCacheLfs);
                }
            }
            EditorGUI.indentLevel--;
        }

        private void DrawLfsSection()
        {
            EditorGUILayout.LabelField("Git LFS", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _lfsEnabled = EditorGUILayout.Toggle("LFS Enabled", _lfsEnabled);
            if (_lfsEnabled)
            {
                _lfsTransferAgent = EditorGUILayout.TextField("Transfer Agent (optional)", _lfsTransferAgent);
                if (!string.IsNullOrEmpty(_lfsTransferAgent))
                {
                    _lfsStoragePaths = EditorGUILayout.TextField("Storage Paths", _lfsStoragePaths);
                }
            }
            EditorGUI.indentLevel--;
        }

        private void DrawHooksSection()
        {
            EditorGUILayout.LabelField("Git Hooks", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _gitHooksEnabled = EditorGUILayout.Toggle("Enable Hooks", _gitHooksEnabled);
            if (_gitHooksEnabled)
            {
                _gitHooksSkipList = EditorGUILayout.TextField("Skip List (comma-separated)", _gitHooksSkipList);
            }
            EditorGUI.indentLevel--;
        }

        private void DrawSecretsSection()
        {
            EditorGUILayout.LabelField("Secrets", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _secretSourceIndex = EditorGUILayout.Popup("Secret Source", _secretSourceIndex, _secretSourceOptions);
            EditorGUI.indentLevel--;
        }

        private void DrawSubmodulesSection()
        {
            EditorGUILayout.LabelField("Submodules", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _submoduleProfilePath = EditorGUILayout.TextField("Profile Path (optional)", _submoduleProfilePath);
            EditorGUI.indentLevel--;
        }

        private string GenerateYaml()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"name: {_workflowName}");
            sb.AppendLine();

            // Triggers
            sb.AppendLine("on:");
            switch (_triggerIndex)
            {
                case 0: // Push to main
                    sb.AppendLine("  push:");
                    sb.AppendLine("    branches: [main]");
                    break;
                case 1: // PR
                    sb.AppendLine("  pull_request:");
                    sb.AppendLine("    branches: [main]");
                    break;
                case 2: // Manual
                    sb.AppendLine("  workflow_dispatch: {}");
                    break;
                case 3: // Push + PR
                    sb.AppendLine("  push:");
                    sb.AppendLine("    branches: [main]");
                    sb.AppendLine("  pull_request:");
                    sb.AppendLine("    branches: [main]");
                    break;
                case 4: // Cron
                    sb.AppendLine("  schedule:");
                    sb.AppendLine($"    - cron: '{_cronExpression}'");
                    sb.AppendLine("  workflow_dispatch: {}");
                    break;
            }
            sb.AppendLine();

            // Jobs
            sb.AppendLine("jobs:");
            sb.AppendLine("  build:");
            sb.AppendLine("    runs-on: ubuntu-latest");
            sb.AppendLine("    steps:");
            sb.AppendLine("      - uses: actions/checkout@v4");
            sb.AppendLine("        with:");
            sb.AppendLine("          lfs: " + (_lfsEnabled ? "true" : "false"));
            sb.AppendLine();
            sb.AppendLine("      - uses: game-ci/unity-builder@v4");
            sb.AppendLine("        with:");
            sb.AppendLine($"          targetPlatform: {_platformOptions[_platformIndex]}");

            if (!string.IsNullOrEmpty(_unityVersion))
                sb.AppendLine($"          unityVersion: {_unityVersion}");

            if (!string.IsNullOrEmpty(_buildMethod))
            {
                sb.AppendLine($"          buildMethod: {_buildMethod}");
                if (_manualExit)
                    sb.AppendLine("          manualExit: true");
            }

            var provider = _providerOptions[_providerIndex];
            if (provider != "local")
                sb.AppendLine($"          providerStrategy: {provider}");

            if (_skipCache)
                sb.AppendLine("          skipCache: true");

            if (_localCacheEnabled)
            {
                sb.AppendLine("          localCacheEnabled: true");
                if (!_localCacheLibrary)
                    sb.AppendLine("          localCacheLibrary: false");
                if (_localCacheLfs)
                    sb.AppendLine("          localCacheLfs: true");
            }

            if (!string.IsNullOrEmpty(_lfsTransferAgent))
            {
                sb.AppendLine($"          lfsTransferAgent: {_lfsTransferAgent}");
                if (!string.IsNullOrEmpty(_lfsStoragePaths))
                    sb.AppendLine($"          lfsStoragePaths: '{_lfsStoragePaths}'");
            }

            if (_gitHooksEnabled)
            {
                sb.AppendLine("          gitHooksEnabled: true");
                if (!string.IsNullOrEmpty(_gitHooksSkipList))
                    sb.AppendLine($"          gitHooksSkipList: '{_gitHooksSkipList}'");
            }

            if (_secretSourceIndex > 0)
                sb.AppendLine($"          secretSource: {_secretSourceOptions[_secretSourceIndex]}");

            if (!string.IsNullOrEmpty(_submoduleProfilePath))
                sb.AppendLine($"          submoduleProfilePath: {_submoduleProfilePath}");

            if (_asyncOrchestrator)
                sb.AppendLine("          asyncOrchestrator: true");

            if (!string.IsNullOrEmpty(_providerExecutable))
                sb.AppendLine($"          providerExecutable: {_providerExecutable}");

            // Token
            sb.AppendLine("          gitPrivateToken: ${{ secrets.GITHUB_TOKEN }}");

            return sb.ToString();
        }
    }
}
