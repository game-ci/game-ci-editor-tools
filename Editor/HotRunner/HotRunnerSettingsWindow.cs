using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using GameCI.EditorTools.HotRunner.Models;
using GameCI.EditorTools.HotRunner.Transport;

namespace GameCI.EditorTools.HotRunner
{
    /// <summary>
    /// Editor window for configuring and monitoring the hot runner worker.
    /// Provides transport selection, connection settings, and live status display.
    /// </summary>
    public class HotRunnerSettingsWindow : EditorWindow
    {
        [MenuItem("Window/Game CI/Hot Runner Settings")]
        public static void ShowWindow()
        {
            var window = GetWindow<HotRunnerSettingsWindow>("Hot Runner Settings");
            window.minSize = new Vector2(420, 500);
        }

        private Vector2 _scrollPos;

        // All known transports for display purposes (even when not available)
        private static readonly (string value, string label, string defineSymbol, string dependency)[] AllTransports =
        {
            ("named-pipe", "Named Pipe", null, null),
            ("file-based", "File-Based", null, null),
            ("http", "HTTP", null, null),
            ("websocket", "WebSocket", "GAMECI_WEBSOCKETS", "System.Net.WebSockets"),
            ("signalr", "SignalR", "GAMECI_SIGNALR", "Microsoft.AspNetCore.SignalR.Client NuGet package"),
        };

        private void OnEnable()
        {
            // Repaint periodically to keep status display fresh
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private double _lastRepaintTime;

        private void OnEditorUpdate()
        {
            // Repaint once per second when running to show live status
            if (!HotRunnerServer.IsRunning) return;
            if (EditorApplication.timeSinceStartup - _lastRepaintTime < 1.0) return;
            _lastRepaintTime = EditorApplication.timeSinceStartup;
            Repaint();
        }

        private void OnGUI()
        {
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            var settings = HotRunnerSettings.instance;

            // -- Status Section --
            EditorGUILayout.LabelField("Server Status", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            if (HotRunnerServer.IsRunning)
            {
                var health = HotRunnerServer.Health;
                var status = health?.BuildStatus();

                EditorGUILayout.LabelField("Status", "Running");
                EditorGUILayout.LabelField("Runner ID", settings.RunnerId);
                EditorGUILayout.LabelField("Endpoint",
                    $"{settings.Transport}://{settings.Host}:{settings.Port}");

                if (status != null)
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField("State", status.state);
                    EditorGUILayout.LabelField("Unity Version", status.unityVersion);
                    EditorGUILayout.LabelField("Platform", status.platform);
                    EditorGUILayout.LabelField("Jobs Completed", status.jobsCompleted.ToString());
                    EditorGUILayout.LabelField("Memory",
                        $"{status.memoryUsageMB} MB");
                    EditorGUILayout.LabelField("Uptime",
                        TimeSpan.FromSeconds(status.uptimeSeconds).ToString(@"hh\:mm\:ss"));

                    if (!string.IsNullOrEmpty(status.currentJob))
                    {
                        EditorGUILayout.LabelField("Current Job", status.currentJob);
                    }

                    if (!string.IsNullOrEmpty(status.lastJobCompleted))
                    {
                        EditorGUILayout.LabelField("Last Completed", status.lastJobCompleted);
                    }

                    EditorGUILayout.LabelField("Library Hash", status.libraryHash);
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Stop Server"))
                {
                    HotRunnerServer.Stop();
                }
                if (GUILayout.Button("Copy Runner ID"))
                {
                    EditorGUIUtility.systemCopyBuffer = settings.RunnerId;
                    Debug.Log($"[GameCI] Copied runner ID to clipboard: {settings.RunnerId}");
                }
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                EditorGUILayout.LabelField("Status", "Stopped");
                EditorGUILayout.LabelField("Runner ID", settings.RunnerId);

                EditorGUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Start Server"))
                {
                    settings.Enabled = true;
                    HotRunnerServer.Start();
                }
                if (GUILayout.Button("Copy Runner ID"))
                {
                    EditorGUIUtility.systemCopyBuffer = settings.RunnerId;
                    Debug.Log($"[GameCI] Copied runner ID to clipboard: {settings.RunnerId}");
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(12);

            // -- Configuration Section --
            EditorGUILayout.LabelField("Configuration", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // Enabled toggle
            EditorGUI.BeginChangeCheck();
            var enabled = EditorGUILayout.Toggle("Enabled", settings.Enabled);
            if (EditorGUI.EndChangeCheck())
                settings.Enabled = enabled;

            // Transport dropdown -- dynamic from registry + show unavailable greyed out
            DrawTransportSelector(settings);

            // Transport-specific configuration
            DrawTransportSpecificSettings(settings);

            // Host field
            EditorGUI.BeginChangeCheck();
            var host = EditorGUILayout.TextField("Host", settings.Host);
            if (EditorGUI.EndChangeCheck())
                settings.Host = host;

            // Port field
            EditorGUI.BeginChangeCheck();
            var port = EditorGUILayout.IntField("Port", settings.Port);
            if (EditorGUI.EndChangeCheck())
                settings.Port = Mathf.Clamp(port, 1, 65535);

            EditorGUILayout.Space(4);

            // Health check interval
            EditorGUI.BeginChangeCheck();
            var healthInterval = EditorGUILayout.IntField(
                "Health Check Interval (sec)", settings.HealthCheckIntervalSeconds);
            if (EditorGUI.EndChangeCheck())
                settings.HealthCheckIntervalSeconds = Mathf.Max(5, healthInterval);

            // Max idle time
            EditorGUI.BeginChangeCheck();
            var maxIdle = EditorGUILayout.IntField(
                "Max Idle Time (sec)", settings.MaxIdleTimeSeconds);
            if (EditorGUI.EndChangeCheck())
                settings.MaxIdleTimeSeconds = Mathf.Max(0, maxIdle);

            // Max jobs before recycle
            EditorGUI.BeginChangeCheck();
            var maxJobs = EditorGUILayout.IntField(
                "Max Jobs Before Recycle", settings.MaxJobsBeforeRecycle);
            if (EditorGUI.EndChangeCheck())
                settings.MaxJobsBeforeRecycle = Mathf.Max(0, maxJobs);

            EditorGUILayout.Space(4);

            // Auto-start toggle
            EditorGUI.BeginChangeCheck();
            var autoStart = EditorGUILayout.Toggle(
                "Auto-Start on Domain Reload", settings.AutoStartOnDomainReload);
            if (EditorGUI.EndChangeCheck())
                settings.AutoStartOnDomainReload = autoStart;

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(12);

            // -- Runner ID Section --
            EditorGUILayout.LabelField("Runner Identity", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Runner ID", settings.RunnerId);
            EditorGUILayout.HelpBox(
                "The runner ID uniquely identifies this Unity editor instance to the orchestrator. " +
                "Regenerate if you cloned this project from another machine to avoid ID collisions.",
                MessageType.Info);
            if (GUILayout.Button("Regenerate Runner ID"))
            {
                if (EditorUtility.DisplayDialog("Regenerate Runner ID",
                    "This will generate a new unique ID for this runner. " +
                    "The orchestrator will see this as a new runner. Continue?",
                    "Regenerate", "Cancel"))
                {
                    settings.RegenerateRunnerId();
                    Debug.Log($"[GameCI] New runner ID: {settings.RunnerId}");
                }
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(12);

            // -- Help Section --
            EditorGUILayout.LabelField("Help", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.HelpBox(
                "The Hot Runner Worker turns this Unity Editor into a persistent build/test worker. " +
                "When started, it listens for job requests from a unity-builder orchestrator and " +
                "executes builds or tests without restarting Unity.\n\n" +
                "Transport Options:\n" +
                "- Named Pipe: Local orchestrator on the same machine (lowest latency, always available)\n" +
                "- File-Based: Shared directory polling (always available, works across containers)\n" +
                "- HTTP: REST API server, curl-friendly (always available, no dependencies)\n" +
                "- WebSocket: Remote orchestrators over network (requires GAMECI_WEBSOCKETS)\n" +
                "- SignalR: Hub-based coordination (requires GAMECI_SIGNALR + NuGet package)\n\n" +
                "Register custom transports via TransportFactory.Register<T>(\"name\").\n\n" +
                "The server auto-recycles after the configured max jobs to prevent memory leaks.",
                MessageType.Info);
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndScrollView();
        }

        private void DrawTransportSelector(HotRunnerSettings settings)
        {
            // Build display list: available transports first, then unavailable ones
            var availableTransports = new List<string>(TransportFactory.GetAvailableTransports());
            var displayLabels = new List<string>();
            var displayValues = new List<string>();

            // Add available transports
            foreach (var transport in AllTransports)
            {
                if (availableTransports.Contains(transport.value))
                {
                    displayLabels.Add(transport.label);
                    displayValues.Add(transport.value);
                }
            }

            // Add any custom registered transports not in our known list
            foreach (var name in availableTransports)
            {
                if (!AllTransports.Any(t => string.Equals(t.value, name, StringComparison.OrdinalIgnoreCase)))
                {
                    displayLabels.Add($"{name} (custom)");
                    displayValues.Add(name);
                }
            }

            int currentIndex = displayValues.IndexOf(settings.Transport);
            if (currentIndex < 0) currentIndex = 0;

            EditorGUI.BeginChangeCheck();
            var transportIndex = EditorGUILayout.Popup("Transport", currentIndex, displayLabels.ToArray());
            if (EditorGUI.EndChangeCheck() && transportIndex >= 0 && transportIndex < displayValues.Count)
                settings.Transport = displayValues[transportIndex];

            // Show unavailable transports as help text
            foreach (var transport in AllTransports)
            {
                if (!string.IsNullOrEmpty(transport.defineSymbol) && !availableTransports.Contains(transport.value))
                {
                    EditorGUILayout.HelpBox(
                        $"{transport.label}: Add {transport.defineSymbol} to Scripting Define Symbols to enable." +
                        (transport.dependency != null ? $" Requires {transport.dependency}." : ""),
                        MessageType.None);
                }
            }
        }

        private void DrawTransportSpecificSettings(HotRunnerSettings settings)
        {
            if (string.Equals(settings.Transport, "file-based", StringComparison.OrdinalIgnoreCase))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("File-Based Transport Settings", EditorStyles.miniLabel);

                EditorGUI.BeginChangeCheck();
                var watchDir = EditorGUILayout.TextField("Watch Directory", settings.FileBasedWatchDirectory);
                if (EditorGUI.EndChangeCheck())
                    settings.FileBasedWatchDirectory = watchDir;

                if (string.IsNullOrEmpty(settings.FileBasedWatchDirectory))
                {
                    var defaultPath = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "gameci-hotrunner", settings.Port.ToString());
                    EditorGUILayout.HelpBox(
                        $"Using default directory: {defaultPath}\n" +
                        "Set a custom path for shared/network directory scenarios.",
                        MessageType.Info);
                }

                EditorGUILayout.Space(4);
            }
            else if (string.Equals(settings.Transport, "http", StringComparison.OrdinalIgnoreCase))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(
                    $"HTTP REST API will be available at:\n" +
                    $"http://{settings.Host}:{settings.Port}/\n\n" +
                    "Endpoints:\n" +
                    "  POST /job         - Submit a build/test job\n" +
                    "  GET  /status      - Get runner status\n" +
                    "  GET  /result/{id} - Poll for job result\n" +
                    "  GET  /health      - Health check\n" +
                    "  POST /shutdown    - Request shutdown",
                    MessageType.Info);
                EditorGUILayout.Space(4);
            }
            else if (string.Equals(settings.Transport, "signalr", StringComparison.OrdinalIgnoreCase))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(
                    "SignalR transport connects to a hub at http://{host}:{port}/hot-runner. " +
                    "Ensure the hub server is running and accessible.",
                    MessageType.Info);
                EditorGUILayout.Space(4);
            }
        }
    }
}
