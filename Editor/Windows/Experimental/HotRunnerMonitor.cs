using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using GameCI.EditorTools.HotRunner;
using GameCI.EditorTools.HotRunner.Models;

namespace GameCI.EditorTools.Windows.Experimental
{
    public class HotRunnerMonitor : EditorWindow
    {
        [MenuItem("Window/Game CI/Experimental/Hot Runner Monitor")]
        public static void ShowWindow()
        {
            var window = GetWindow<HotRunnerMonitor>("Hot Runners");
            window.minSize = new Vector2(500, 350);
        }

        private enum RunnerStatus { Idle, Busy, Offline, Unknown }

        [Serializable]
        private struct RunnerEntry
        {
            public string id;
            public string name;
            public RunnerStatus status;
            public string[] labels;
            public string platform;
            public string unityVersion;
            public string lastHeartbeat;
            public string currentJob;
        }

        private List<RunnerEntry> _runners = new List<RunnerEntry>();
        private Vector2 _scrollPos;
        private bool _isRefreshing = false;
        private string _errorMessage = "";
        private string _lastRefresh = "Never";
        private string _coordinatorEndpoint = "";
        private int _transportIndex = 0;
        private readonly string[] _transportOptions = { "GitHub Runners", "WebSocket/SignalR", "File-based", "Local Network" };
        private bool _cliAvailable = false;
        private bool _checkedCli = false;

        private void OnEnable()
        {
            CheckCliAvailability();
        }

        private async void CheckCliAvailability()
        {
            try
            {
                // Check if unity-builder CLI is available via the GameCiCli wrapper
                var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync("npx", "lefthook --version");
                _cliAvailable = true;
            }
            catch
            {
                _cliAvailable = false;
            }
            _checkedCli = true;
            Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Hot Runner Monitor", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "EXPERIMENTAL: Monitor and manage hot runners — persistent Unity editor processes that accept build/test jobs. " +
                "This feature requires the Hot Runner Protocol in unity-builder (not yet stable).",
                MessageType.Warning);
            EditorGUILayout.Space(4);

            // Local Hot Runner Server Status
            EditorGUILayout.LabelField("Local Hot Runner Server", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            if (HotRunnerServer.IsRunning)
            {
                var health = HotRunnerServer.Health;
                var status = health?.BuildStatus();
                EditorGUILayout.LabelField("Status: Running", EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"Runner ID: {HotRunnerSettings.instance.RunnerId}");
                EditorGUILayout.LabelField($"Transport: {HotRunnerSettings.instance.Transport}://{HotRunnerSettings.instance.Host}:{HotRunnerSettings.instance.Port}");
                if (status != null)
                {
                    EditorGUILayout.LabelField($"State: {status.state}");
                    EditorGUILayout.LabelField($"Jobs Completed: {status.jobsCompleted}");
                    EditorGUILayout.LabelField($"Memory: {status.memoryUsageMB} MB");
                    EditorGUILayout.LabelField($"Uptime: {TimeSpan.FromSeconds(status.uptimeSeconds):hh\\:mm\\:ss}");
                }
                if (GUILayout.Button("Stop Hot Runner")) HotRunnerServer.Stop();
            }
            else
            {
                EditorGUILayout.LabelField("Status: Stopped");
                if (GUILayout.Button("Start Hot Runner")) HotRunnerServer.Start();
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(8);

            // Transport configuration
            EditorGUILayout.LabelField("Runner Transport", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            _transportIndex = EditorGUILayout.Popup("Transport", _transportIndex, _transportOptions);

            switch (_transportIndex)
            {
                case 0: // GitHub
                    DrawGitHubRunners();
                    break;
                case 1: // WebSocket
                    _coordinatorEndpoint = EditorGUILayout.TextField("Coordinator Endpoint", _coordinatorEndpoint);
                    DrawWebSocketRunners();
                    break;
                case 2: // File-based
                    _coordinatorEndpoint = EditorGUILayout.TextField("Watch Directory", _coordinatorEndpoint);
                    DrawFileBasedRunners();
                    break;
                case 3: // Local Network
                    DrawLocalNetworkRunners();
                    break;
            }
            EditorGUI.indentLevel--;
        }

        private void DrawGitHubRunners()
        {
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(_isRefreshing);
            if (GUILayout.Button(_isRefreshing ? "Loading..." : "Refresh from GitHub"))
            {
                RefreshGitHubRunners();
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField($"Last refresh: {_lastRefresh}", EditorStyles.miniLabel);

            if (!string.IsNullOrEmpty(_errorMessage))
            {
                EditorGUILayout.HelpBox(_errorMessage, MessageType.Error);
            }

            if (_runners.Count == 0 && !_isRefreshing)
            {
                EditorGUILayout.HelpBox(
                    "No self-hosted runners found.\n\n" +
                    "To register a hot runner as a GitHub runner:\n" +
                    "1. Go to your repo Settings \u2192 Actions \u2192 Runners\n" +
                    "2. Add a new self-hosted runner\n" +
                    "3. Configure with labels matching your build targets",
                    MessageType.Info);
                return;
            }

            DrawRunnerList();
        }

        private void DrawWebSocketRunners()
        {
            EditorGUILayout.Space(4);

            if (string.IsNullOrEmpty(_coordinatorEndpoint))
            {
                EditorGUILayout.HelpBox(
                    "Enter a WebSocket/SignalR coordinator endpoint to discover connected runners.\n\n" +
                    "Example: wss://build.example.com/runners",
                    MessageType.Info);
                return;
            }

            EditorGUILayout.HelpBox(
                "WebSocket transport discovery is not yet implemented.\n\n" +
                "The Hot Runner Protocol defines a JSON-based registration protocol. " +
                "Once a coordinator is running, this panel will show connected runners.",
                MessageType.Info);
        }

        private void DrawFileBasedRunners()
        {
            EditorGUILayout.Space(4);

            if (string.IsNullOrEmpty(_coordinatorEndpoint))
            {
                EditorGUILayout.HelpBox(
                    "Enter a shared directory path where runners watch for job files.\n\n" +
                    "Example: /mnt/shared/build-jobs/",
                    MessageType.Info);
                return;
            }

            if (!System.IO.Directory.Exists(_coordinatorEndpoint))
            {
                EditorGUILayout.HelpBox($"Directory does not exist: {_coordinatorEndpoint}", MessageType.Warning);
                return;
            }

            EditorGUILayout.HelpBox(
                "File-based transport discovery is not yet implemented.\n\n" +
                "Runners will write registration JSON files to this directory. " +
                "This panel will scan for active registrations and show runner status.",
                MessageType.Info);
        }

        private void DrawLocalNetworkRunners()
        {
            EditorGUILayout.Space(4);

            EditorGUILayout.HelpBox(
                "Local network discovery (mDNS/Bonjour) is not yet implemented.\n\n" +
                "Once available, this panel will automatically discover hot runners on your local network " +
                "and show their status, labels, and capabilities.",
                MessageType.Info);
        }

        private async void RefreshGitHubRunners()
        {
            _isRefreshing = true;
            _errorMessage = "";
            _runners.Clear();

            try
            {
                var result = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync(
                    "gh", "api repos/{owner}/{repo}/actions/runners --jq \".runners[] | {id: .id, name: .name, status: .status, labels: [.labels[].name], busy: .busy}\"");

                if (result.Item1 != 0)
                {
                    // Try simpler command
                    var listResult = await GameCI.EditorTools.Utilities.EditorSystem.RunProcessAsync(
                        "gh", "runner list --json name,id,status,busy,labels");

                    if (listResult.Item1 != 0)
                    {
                        _errorMessage = "Failed to fetch runners. Ensure 'gh' is installed and authenticated.\n\nNote: Self-hosted runner listing requires repo admin access.";
                        _isRefreshing = false;
                        Repaint();
                        return;
                    }
                }

                _lastRefresh = DateTime.Now.ToString("HH:mm:ss");
                // Note: actual parsing would go here
                if (_runners.Count == 0)
                {
                    // Show placeholder message
                }
            }
            catch (Exception ex)
            {
                _errorMessage = $"Error: {ex.Message}";
            }

            _isRefreshing = false;
            Repaint();
        }

        private void DrawRunnerList()
        {
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            foreach (var runner in _runners)
            {
                DrawRunnerEntry(runner);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawRunnerEntry(RunnerEntry runner)
        {
            var bgColor = GUI.backgroundColor;
            switch (runner.status)
            {
                case RunnerStatus.Idle:
                    GUI.backgroundColor = new Color(0.2f, 0.6f, 0.2f, 0.3f);
                    break;
                case RunnerStatus.Busy:
                    GUI.backgroundColor = new Color(0.7f, 0.5f, 0.1f, 0.3f);
                    break;
                case RunnerStatus.Offline:
                    GUI.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 0.3f);
                    break;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUI.backgroundColor = bgColor;

            EditorGUILayout.BeginHorizontal();
            var statusDot = runner.status == RunnerStatus.Idle ? "\u25CF" : runner.status == RunnerStatus.Busy ? "\u25C9" : "\u25CB";
            EditorGUILayout.LabelField($"{statusDot} {runner.name}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(runner.status.ToString(), EditorStyles.miniLabel, GUILayout.Width(60));
            EditorGUILayout.EndHorizontal();

            if (runner.labels != null && runner.labels.Length > 0)
            {
                EditorGUILayout.LabelField($"Labels: {string.Join(", ", runner.labels)}", EditorStyles.miniLabel);
            }

            if (!string.IsNullOrEmpty(runner.currentJob))
            {
                EditorGUILayout.LabelField($"Job: {runner.currentJob}", EditorStyles.miniLabel);
            }

            EditorGUILayout.LabelField($"Last heartbeat: {runner.lastHeartbeat}", EditorStyles.miniLabel);

            EditorGUILayout.EndVertical();
        }
    }
}
