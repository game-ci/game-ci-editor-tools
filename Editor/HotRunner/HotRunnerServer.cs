using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using GameCI.EditorTools.HotRunner.Models;
using GameCI.EditorTools.HotRunner.Transport;

namespace GameCI.EditorTools.HotRunner
{
    /// <summary>
    /// Main entry point for the hot runner worker. Ties together transport, health
    /// reporting, and job execution into a single server that runs inside the Unity Editor.
    ///
    /// Uses [InitializeOnLoad] to auto-start after domain reload when configured.
    /// The server listens for incoming job requests from a unity-builder orchestrator,
    /// executes them on the main thread, and reports results back.
    /// </summary>
    [InitializeOnLoad]
    public static class HotRunnerServer
    {
        private static IHotRunnerTransport _transport;
        private static HealthReporter _healthReporter;
        private static CancellationTokenSource _cancellationTokenSource;
        private static bool _isRunning;

        public static bool IsRunning => _isRunning;
        public static HealthReporter Health => _healthReporter;

        static HotRunnerServer()
        {
            // Only auto-start if both enabled and auto-start are configured
            var settings = HotRunnerSettings.instance;
            if (!settings.Enabled || !settings.AutoStartOnDomainReload)
                return;

            // Delay to let the editor finish loading
            EditorApplication.delayCall += () => Start();
        }

        /// <summary>
        /// Start the hot runner server with current settings.
        /// </summary>
        public static async void Start()
        {
            if (_isRunning)
            {
                Debug.LogWarning("[GameCI] Hot runner is already running.");
                return;
            }

            var settings = HotRunnerSettings.instance;
            _cancellationTokenSource = new CancellationTokenSource();

            _transport = TransportFactory.Create(settings.Transport);
            _healthReporter = new HealthReporter(
                _transport, settings.RunnerId, settings.HealthCheckIntervalSeconds);

            // Wire up event handlers
            _transport.OnJobReceived += OnJobReceived;
            _transport.OnStatusQueryReceived += OnStatusQuery;
            _transport.OnShutdownReceived += OnShutdownRequested;

            try
            {
                // For file-based transport, use the watch directory as the host parameter
                var host = string.Equals(settings.Transport, "file-based", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(settings.FileBasedWatchDirectory)
                    ? settings.FileBasedWatchDirectory
                    : settings.Host;

                await _transport.StartListeningAsync(
                    host, settings.Port, _cancellationTokenSource.Token);
                _isRunning = true;
                _healthReporter.Start();
                Debug.Log(
                    $"[GameCI] Hot runner started: {settings.Transport}://{settings.Host}:{settings.Port} " +
                    $"(ID: {settings.RunnerId})");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to start hot runner: {ex.Message}");
                Cleanup();
            }
        }

        /// <summary>
        /// Stop the hot runner server and release all resources.
        /// </summary>
        public static void Stop()
        {
            if (!_isRunning) return;
            Debug.Log("[GameCI] Hot runner stopping...");
            Cleanup();
            Debug.Log("[GameCI] Hot runner stopped.");
        }

        private static void Cleanup()
        {
            _isRunning = false;

            if (_healthReporter != null)
            {
                _healthReporter.Stop();
                _healthReporter = null;
            }

            if (_transport != null)
            {
                _transport.OnJobReceived -= OnJobReceived;
                _transport.OnStatusQueryReceived -= OnStatusQuery;
                _transport.OnShutdownReceived -= OnShutdownRequested;
                _transport.StopListening();
                _transport.Dispose();
                _transport = null;
            }

            if (_cancellationTokenSource != null)
            {
                _cancellationTokenSource.Cancel();
                _cancellationTokenSource.Dispose();
                _cancellationTokenSource = null;
            }
        }

        private static async void OnJobReceived(HotRunnerJobRequest request)
        {
            Debug.Log(
                $"[GameCI] Job received: {request.jobId} " +
                $"(build: {request.buildTarget ?? "N/A"}, method: {request.buildMethod ?? "N/A"}, " +
                $"test: {request.testMode ?? "N/A"})");

            _healthReporter.OnJobStarted(request.jobId);

            HotRunnerJobResult result;
            try
            {
                // Build and test operations must run on the main thread.
                // We use a TaskCompletionSource with EditorApplication.update to
                // marshal execution back to the main thread.
                var tcs = new TaskCompletionSource<HotRunnerJobResult>();
                bool executed = false;

                EditorApplication.CallbackFunction callback = null;
                callback = () =>
                {
                    if (executed) return;
                    executed = true;
                    EditorApplication.update -= callback;

                    try
                    {
                        var jobResult = JobExecutor.ExecuteJob(request);
                        tcs.TrySetResult(jobResult);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(new HotRunnerJobResult
                        {
                            jobId = request.jobId,
                            success = false,
                            exitCode = 1,
                            output = $"Job execution failed: {ex.Message}\n{ex.StackTrace}"
                        });
                    }
                };
                EditorApplication.update += callback;

                result = await tcs.Task;
            }
            catch (Exception ex)
            {
                result = new HotRunnerJobResult
                {
                    jobId = request.jobId,
                    success = false,
                    exitCode = 1,
                    output = $"Job execution failed: {ex.Message}"
                };
            }

            _healthReporter.OnJobCompleted();

            // Send result back to orchestrator
            try
            {
                await _transport.SendJobResultAsync(result);
                Debug.Log(
                    $"[GameCI] Job {request.jobId} completed: " +
                    $"success={result.success}, duration={result.durationSeconds:F1}s");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to send job result for {request.jobId}: {ex.Message}");
            }

            // Check if we should recycle after reaching max jobs
            var settings = HotRunnerSettings.instance;
            if (settings.MaxJobsBeforeRecycle > 0 &&
                _healthReporter != null &&
                _healthReporter.JobsCompleted >= settings.MaxJobsBeforeRecycle)
            {
                Debug.Log(
                    $"[GameCI] Max jobs ({settings.MaxJobsBeforeRecycle}) reached. " +
                    "Recycling hot runner.");
                Stop();
                // Restart after a brief delay to allow cleanup
                EditorApplication.delayCall += () => Start();
            }
        }

        private static async void OnStatusQuery(string requestId)
        {
            if (_healthReporter == null) return;

            var status = _healthReporter.BuildStatus();
            try
            {
                await _transport.SendStatusAsync(status);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Failed to send status response: {ex.Message}");
            }
        }

        private static void OnShutdownRequested()
        {
            Debug.Log("[GameCI] Shutdown requested by orchestrator.");
            Stop();
        }
    }
}
