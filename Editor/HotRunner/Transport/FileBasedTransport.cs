using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using GameCI.EditorTools.HotRunner.Models;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// File-based transport -- watches a shared directory for job files.
    /// Always available, no optional dependencies.
    ///
    /// Protocol:
    /// - Client writes job-{jobId}.json to the watch directory
    /// - Worker picks it up, deletes the file, executes the job
    /// - Worker writes result-{jobId}.json
    /// - Worker writes status.json periodically
    /// - Client writes shutdown.signal to request shutdown
    /// </summary>
    public class FileBasedTransport : IHotRunnerTransport
    {
        private string _watchDirectory;
        private FileSystemWatcher _watcher;
        private FileSystemWatcher _shutdownWatcher;
        private bool _isListening;
        private CancellationTokenSource _cts;
        private string _statusDirectory;
        private readonly ConcurrentQueue<Action> _editorActions = new ConcurrentQueue<Action>();

        public bool IsListening => _isListening;
        public string WatchDirectory => _watchDirectory;
        public event Action<HotRunnerJobRequest> OnJobReceived;
        public event Action<string> OnStatusQueryReceived;
        public event Action OnShutdownReceived;

        public Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
        {
            // For file-based transport, a configured host is the exact watch directory.
            // The default path includes the port so multiple runners can use separate folders.
            _watchDirectory = ResolveWatchDirectory(host, port);

            _statusDirectory = Path.Combine(_watchDirectory, "status");

            Directory.CreateDirectory(_watchDirectory);
            Directory.CreateDirectory(_statusDirectory);

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            EditorApplication.update += DrainEditorActions;

            _watcher = new FileSystemWatcher(_watchDirectory, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = false
            };
            _watcher.Created += OnFileCreated;
            _watcher.Renamed += OnFileCreated;
            _watcher.EnableRaisingEvents = true;

            // Also watch for shutdown signal
            _shutdownWatcher = new FileSystemWatcher(_watchDirectory, "shutdown.signal")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
            };
            _shutdownWatcher.Created += OnShutdownSignal;
            _shutdownWatcher.Renamed += OnShutdownSignal;
            _shutdownWatcher.EnableRaisingEvents = true;

            // Process any existing job files (in case they were written before we started)
            foreach (var file in Directory.GetFiles(_watchDirectory, "job-*.json"))
            {
                ProcessJobFile(file);
            }

            _isListening = true;
            Debug.Log($"[GameCI] File-based transport watching: {_watchDirectory}");

            return Task.CompletedTask;
        }

        public static string ResolveWatchDirectory(string configuredDirectory, int port)
        {
            return string.IsNullOrEmpty(configuredDirectory) || configuredDirectory == "0.0.0.0" || configuredDirectory == "localhost"
                ? Path.Combine(Path.GetTempPath(), "gameci-hotrunner", port.ToString())
                : configuredDirectory;
        }

        private void OnFileCreated(object sender, FileSystemEventArgs e)
        {
            if (e.Name.StartsWith("job-"))
            {
                // Small delay to ensure file is fully written
                Task.Delay(100).ContinueWith(_ =>
                {
                    if (_cts == null || _cts.IsCancellationRequested) return;
                    _editorActions.Enqueue(() => ProcessJobFile(e.FullPath));
                });
            }
            else if (e.Name == "status-query.json")
            {
                try
                {
                    var content = ReadFileWithRetry(e.FullPath);
                    File.Delete(e.FullPath);
                    _editorActions.Enqueue(() => OnStatusQueryReceived?.Invoke(content));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Failed to process status query: {ex.Message}");
                }
            }
        }

        private void ProcessJobFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;

                var json = ReadFileWithRetry(filePath);
                File.Delete(filePath); // Acknowledge receipt by deleting

                var request = JsonUtility.FromJson<HotRunnerJobRequest>(json);
                if (request != null && HotRunnerJobRequest.IsValidJobId(request.jobId))
                    OnJobReceived?.Invoke(request);
                else
                    Debug.LogWarning($"[GameCI] Ignoring job file with an invalid job ID: {Path.GetFileName(filePath)}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to process job file {filePath}: {ex.Message}");
            }
        }

        private void OnShutdownSignal(object sender, FileSystemEventArgs e)
        {
            try { File.Delete(e.FullPath); } catch { }
            _editorActions.Enqueue(() => OnShutdownReceived?.Invoke());
        }

        private void DrainEditorActions()
        {
            while (_editorActions.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        private string ReadFileWithRetry(string path, int maxRetries = 3)
        {
            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException) when (i < maxRetries - 1)
                {
                    Thread.Sleep(50 * (i + 1));
                }
            }
            return File.ReadAllText(path);
        }

        public void StopListening()
        {
            _isListening = false;
            EditorApplication.update -= DrainEditorActions;
            _watcher?.Dispose();
            _watcher = null;
            _shutdownWatcher?.Dispose();
            _shutdownWatcher = null;
        }

        public Task SendStatusAsync(HotRunnerStatus status)
        {
            if (!_isListening || _statusDirectory == null) return Task.CompletedTask;

            try
            {
                var json = JsonUtility.ToJson(status, true);
                var path = Path.Combine(_statusDirectory, "status.json");
                WriteAtomically(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Failed to write status file: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        public Task SendJobResultAsync(HotRunnerJobResult result)
        {
            if (!_isListening || _watchDirectory == null) return Task.CompletedTask;
            if (result == null || !HotRunnerJobRequest.IsValidJobId(result.jobId))
            {
                Debug.LogError("[GameCI] Cannot write a file-based job result with an invalid job ID.");
                return Task.CompletedTask;
            }

            try
            {
                var json = JsonUtility.ToJson(result, true);
                var path = Path.Combine(_watchDirectory, $"result-{result.jobId}.json");
                WriteAtomically(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameCI] Failed to write result file: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        private static void WriteAtomically(string path, string contents)
        {
            var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, contents);
                if (!File.Exists(path))
                {
                    File.Move(temporaryPath, path);
                    return;
                }

                try
                {
                    File.Replace(temporaryPath, path, null);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Delete(path);
                    File.Move(temporaryPath, path);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        public void Dispose()
        {
            StopListening();
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            while (_editorActions.TryDequeue(out _)) { }
        }
    }
}
