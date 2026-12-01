using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using GameCI.EditorTools.HotRunner.Models;
using GameCI.EditorTools.HotRunner.Transport;

namespace GameCI.EditorTools.HotRunner
{
    /// <summary>
    /// Periodically reports health status to connected clients via the transport layer.
    /// Uses EditorApplication.update as the timer since Unity Editor does not support
    /// real threading timers safely.
    /// </summary>
    public class HealthReporter
    {
        private readonly IHotRunnerTransport _transport;
        private readonly string _runnerId;
        private readonly DateTime _startTime;
        private int _jobsCompleted;
        private string _currentJob;
        private string _lastCompletedJob;
        private double _lastCheckTime;
        private int _intervalSeconds;
        private bool _running;
        private double _lastJobActivityTime;

        public int JobsCompleted => _jobsCompleted;
        public string CurrentJob => _currentJob;

        public HealthReporter(IHotRunnerTransport transport, string runnerId, int intervalSeconds)
        {
            _transport = transport;
            _runnerId = runnerId;
            _intervalSeconds = intervalSeconds;
            _startTime = DateTime.UtcNow;
            _lastJobActivityTime = EditorApplication.timeSinceStartup;
        }

        public void Start()
        {
            _running = true;
            _lastCheckTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += OnEditorUpdate;
        }

        public void Stop()
        {
            _running = false;
            EditorApplication.update -= OnEditorUpdate;
        }

        public void OnJobStarted(string jobId)
        {
            _currentJob = jobId;
            _lastJobActivityTime = EditorApplication.timeSinceStartup;
        }

        public void OnJobCompleted()
        {
            _lastCompletedJob = _currentJob;
            _currentJob = null;
            _jobsCompleted++;
            _lastJobActivityTime = EditorApplication.timeSinceStartup;
        }

        public bool HasExceededIdleTimeout(int idleTimeoutSeconds)
        {
            return idleTimeoutSeconds > 0 && _currentJob == null &&
                   EditorApplication.timeSinceStartup - _lastJobActivityTime >= idleTimeoutSeconds;
        }

        private async void OnEditorUpdate()
        {
            if (!_running) return;

            var now = EditorApplication.timeSinceStartup;
            if (now - _lastCheckTime < _intervalSeconds) return;
            _lastCheckTime = now;

            var status = BuildStatus();
            if (HotRunnerSettings.instance.MaxIdleTimeSeconds > 0 &&
                HasExceededIdleTimeout(HotRunnerSettings.instance.MaxIdleTimeSeconds))
            {
                Stop();
                EditorApplication.delayCall += HotRunnerServer.Stop;
                return;
            }
            try
            {
                await _transport.SendStatusAsync(status);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Health report failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Build a snapshot of the current runner status. Public so the server
        /// and UI can also call it on demand.
        /// </summary>
        public HotRunnerStatus BuildStatus()
        {
            return new HotRunnerStatus
            {
                id = _runnerId,
                state = _currentJob != null ? "busy" : "idle",
                unityVersion = Application.unityVersion,
                platform = EditorUserBuildSettings.activeBuildTarget.ToString(),
                currentJob = _currentJob,
                lastJobCompleted = _lastCompletedJob,
                uptimeSeconds = (DateTime.UtcNow - _startTime).TotalSeconds,
                jobsCompleted = _jobsCompleted,
                lastHealthCheck = DateTime.UtcNow.ToString("O"),
                memoryUsageMB = Profiler.GetTotalReservedMemoryLong() / (1024 * 1024),
                libraryHash = ComputeLibraryHash()
            };
        }

        /// <summary>
        /// Fast fingerprint of the Library folder. Uses ArtifactDB file size and
        /// modification time as a proxy for whether the Library has changed, avoiding
        /// expensive hashing of the full folder.
        /// </summary>
        private static string ComputeLibraryHash()
        {
            var artifactDb = System.IO.Path.Combine(Application.dataPath, "..", "Library", "ArtifactDB");
            if (!System.IO.File.Exists(artifactDb))
                return "unknown";

            try
            {
                var info = new System.IO.FileInfo(artifactDb);
                return $"{info.Length}-{info.LastWriteTimeUtc.Ticks}";
            }
            catch
            {
                return "error";
            }
        }
    }
}
