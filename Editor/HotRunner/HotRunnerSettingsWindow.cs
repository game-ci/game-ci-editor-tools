using System;
using UnityEditor;
using UnityEngine;
using GameCI.EditorTools.HotRunner.Models;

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

        private readonly string[] _transportOptions = { "WebSocket", "Named Pipe" };
        private readonly string[] _transportValues = { "websocket", "named-pipe" };
        private Vector2 _scrollPos;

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

            // Transport dropdown
            int currentTransportIndex = Array.IndexOf(_transportValues, settings.Transport);
            if (currentTransportIndex < 0) currentTransportIndex = 0;

            EditorGUI.BeginChangeCheck();
            var transportIndex = EditorGUILayout.Popup("Transport", currentTransportIndex, _transportOptions);
            if (EditorGUI.EndChangeCheck())
                settings.Transport = _transportValues[transportIndex];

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
                "- WebSocket: For remote orchestrators (accessible over network)\n" +
                "- Named Pipe: For local orchestrators on the same machine (lower latency)\n\n" +
                "The server auto-recycles after the configured max jobs to prevent memory leaks.",
                MessageType.Info);
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndScrollView();
        }
    }
}
