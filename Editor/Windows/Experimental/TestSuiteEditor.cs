using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.Windows.Experimental
{
    public class TestSuiteEditor : EditorWindow
    {
        [MenuItem("Window/Game CI/Experimental/Test Suite Editor")]
        public static void ShowWindow()
        {
            var window = GetWindow<TestSuiteEditor>("Test Suite Editor");
            window.minSize = new Vector2(550, 500);
        }

        [Serializable]
        private class TestRun
        {
            public string name = "new-run";
            public bool editMode = true;
            public bool playMode = false;
            public bool builtClient = false;
            public int timeoutSeconds = 300;
            public List<string> needs = new List<string>();

            // Taxonomy filters
            public int scopeIndex = 0;
            public int maturityIndex = 0;
            public int feedbackSpeedIndex = 0;
            public int rigorIndex = 0;
            public int determinismIndex = 0;
            public bool foldout = true;
        }

        private static readonly string[] ScopeOptions = { "(any)", "Unit", "Integration", "System", "End To End", "Unit,Integration", "Unit,Integration,System" };
        private static readonly string[] MaturityOptions = { "(any)", "Trusted", "Adolescent", "Experimental", "Trusted,Adolescent" };
        private static readonly string[] FeedbackSpeedOptions = { "(any)", "Fast", "Moderate", "Slow", "Fast,Moderate" };
        private static readonly string[] RigorOptions = { "(any)", "Strict", "Normal", "Relaxed" };
        private static readonly string[] DeterminismOptions = { "(any)", "Deterministic", "NonDeterministic" };

        private string _suiteName = "pull-request";
        private string _suiteDescription = "Fast feedback for pull requests";
        private List<TestRun> _runs = new List<TestRun>();
        private Vector2 _scrollPos;
        private Vector2 _outputScrollPos;
        private string _generatedYaml = "";
        private bool _showOutput = false;
        private int _dragFromIndex = -1;

        private void OnEnable()
        {
            if (_runs.Count == 0)
            {
                _runs.Add(new TestRun { name = "fast", editMode = true, scopeIndex = 5, maturityIndex = 1, feedbackSpeedIndex = 4 });
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Test Suite Editor", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "EXPERIMENTAL: Build YAML test suite definitions visually. Requires the Test Workflow Engine feature in unity-builder (not yet stable).",
                MessageType.Warning);
            EditorGUILayout.Space(4);

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            // Suite metadata
            _suiteName = EditorGUILayout.TextField("Suite Name", _suiteName);
            _suiteDescription = EditorGUILayout.TextField("Description", _suiteDescription);
            EditorGUILayout.Space(8);

            // Runs
            EditorGUILayout.LabelField($"Test Runs ({_runs.Count})", EditorStyles.boldLabel);

            for (int i = 0; i < _runs.Count; i++)
            {
                DrawTestRun(i);
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Add Run"))
            {
                _runs.Add(new TestRun { name = $"run-{_runs.Count + 1}" });
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);

            // Generate
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Generate YAML", GUILayout.Height(28)))
            {
                _generatedYaml = GenerateYaml();
                _showOutput = true;
            }
            if (GUILayout.Button("Load from File", GUILayout.Height(28)))
            {
                LoadFromFile();
            }
            EditorGUILayout.EndHorizontal();

            if (_showOutput && !string.IsNullOrEmpty(_generatedYaml))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy to Clipboard"))
                {
                    EditorGUIUtility.systemCopyBuffer = _generatedYaml;
                    Debug.Log("[GameCI] Test suite YAML copied to clipboard");
                }
                if (GUILayout.Button("Save to File"))
                {
                    var projectRoot = Path.GetDirectoryName(Application.dataPath);
                    var savePath = EditorUtility.SaveFilePanel("Save Test Suite",
                        Path.Combine(projectRoot, ".game-ci", "test-suites"),
                        $"{_suiteName}.yml", "yml");
                    if (!string.IsNullOrEmpty(savePath))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                        File.WriteAllText(savePath, _generatedYaml);
                        Debug.Log($"[GameCI] Test suite saved to {savePath}");
                    }
                }
                EditorGUILayout.EndHorizontal();

                _outputScrollPos = EditorGUILayout.BeginScrollView(_outputScrollPos, GUILayout.MaxHeight(300));
                EditorGUILayout.TextArea(_generatedYaml, EditorStyles.textArea);
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawTestRun(int index)
        {
            var run = _runs[index];

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            run.foldout = EditorGUILayout.Foldout(run.foldout, $"Run: {run.name}", true);

            // Reorder buttons
            EditorGUI.BeginDisabledGroup(index == 0);
            if (GUILayout.Button("\u25B2", GUILayout.Width(25)))
            {
                var temp = _runs[index];
                _runs[index] = _runs[index - 1];
                _runs[index - 1] = temp;
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(index == _runs.Count - 1);
            if (GUILayout.Button("\u25BC", GUILayout.Width(25)))
            {
                var temp = _runs[index];
                _runs[index] = _runs[index + 1];
                _runs[index + 1] = temp;
            }
            EditorGUI.EndDisabledGroup();

            if (GUILayout.Button("\u2715", GUILayout.Width(25)))
            {
                _runs.RemoveAt(index);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
                return;
            }
            EditorGUILayout.EndHorizontal();

            if (!run.foldout)
            {
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUI.indentLevel++;

            run.name = EditorGUILayout.TextField("Name", run.name);

            // Execution mode
            EditorGUILayout.LabelField("Execution Mode", EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            run.editMode = EditorGUILayout.ToggleLeft("EditMode", run.editMode, GUILayout.Width(100));
            run.playMode = EditorGUILayout.ToggleLeft("PlayMode", run.playMode, GUILayout.Width(100));
            run.builtClient = EditorGUILayout.ToggleLeft("Built Client", run.builtClient, GUILayout.Width(110));
            EditorGUILayout.EndHorizontal();

            run.timeoutSeconds = EditorGUILayout.IntField("Timeout (seconds)", run.timeoutSeconds);

            // Dependencies
            var availableNeeds = _runs.Where((r, i) => i < index).Select(r => r.name).ToArray();
            if (availableNeeds.Length > 0)
            {
                EditorGUILayout.LabelField("Depends on (needs)", EditorStyles.miniLabel);
                EditorGUILayout.BeginHorizontal();
                foreach (var dep in availableNeeds)
                {
                    var isSelected = run.needs.Contains(dep);
                    var newSelected = EditorGUILayout.ToggleLeft(dep, isSelected, GUILayout.Width(100));
                    if (newSelected && !isSelected) run.needs.Add(dep);
                    if (!newSelected && isSelected) run.needs.Remove(dep);
                }
                EditorGUILayout.EndHorizontal();
            }

            // Taxonomy filters
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Taxonomy Filters", EditorStyles.miniLabel);
            run.scopeIndex = EditorGUILayout.Popup("Scope", run.scopeIndex, ScopeOptions);
            run.maturityIndex = EditorGUILayout.Popup("Maturity", run.maturityIndex, MaturityOptions);
            run.feedbackSpeedIndex = EditorGUILayout.Popup("Feedback Speed", run.feedbackSpeedIndex, FeedbackSpeedOptions);
            run.rigorIndex = EditorGUILayout.Popup("Rigor", run.rigorIndex, RigorOptions);
            run.determinismIndex = EditorGUILayout.Popup("Determinism", run.determinismIndex, DeterminismOptions);

            EditorGUI.indentLevel--;
            EditorGUILayout.EndVertical();
        }

        private string GenerateYaml()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"name: {_suiteName}");
            sb.AppendLine($"description: {_suiteDescription}");
            sb.AppendLine("runs:");

            foreach (var run in _runs)
            {
                sb.AppendLine($"  - name: {run.name}");

                if (run.needs.Count > 0)
                    sb.AppendLine($"    needs: [{string.Join(", ", run.needs)}]");

                if (run.editMode)
                    sb.AppendLine("    editMode: true");
                if (run.playMode)
                    sb.AppendLine("    playMode: true");
                if (run.builtClient)
                    sb.AppendLine("    builtClient: true");

                sb.AppendLine($"    timeout: {run.timeoutSeconds}");

                // Filters
                var hasFilters = run.scopeIndex > 0 || run.maturityIndex > 0 ||
                                 run.feedbackSpeedIndex > 0 || run.rigorIndex > 0 || run.determinismIndex > 0;

                if (hasFilters)
                {
                    sb.AppendLine("    filters:");
                    if (run.scopeIndex > 0) sb.AppendLine($"      Scope: {ScopeOptions[run.scopeIndex]}");
                    if (run.maturityIndex > 0) sb.AppendLine($"      Maturity: {MaturityOptions[run.maturityIndex]}");
                    if (run.feedbackSpeedIndex > 0) sb.AppendLine($"      FeedbackSpeed: {FeedbackSpeedOptions[run.feedbackSpeedIndex]}");
                    if (run.rigorIndex > 0) sb.AppendLine($"      Rigor: {RigorOptions[run.rigorIndex]}");
                    if (run.determinismIndex > 0) sb.AppendLine($"      Determinism: {DeterminismOptions[run.determinismIndex]}");
                }
            }

            return sb.ToString();
        }

        private void LoadFromFile()
        {
            var path = EditorUtility.OpenFilePanel("Load Test Suite YAML", "", "yml,yaml");
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                var content = File.ReadAllText(path);
                Debug.Log($"[GameCI] Loaded test suite from {path}. Manual YAML parsing not yet implemented — file content logged for reference.\n{content}");
                EditorUtility.DisplayDialog("Load Test Suite",
                    "YAML parsing is not yet implemented in the editor. The file content has been logged to the console.",
                    "OK");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to load test suite: {ex.Message}");
            }
        }
    }
}
