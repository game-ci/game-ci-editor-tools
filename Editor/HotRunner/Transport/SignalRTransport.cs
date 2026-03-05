#if GAMECI_SIGNALR
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using GameCI.EditorTools.HotRunner.Models;
using UnityEditor;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// SignalR transport -- connects to a central hub/coordinator.
    /// Requires: Microsoft.AspNetCore.SignalR.Client NuGet package.
    /// Enable by adding GAMECI_SIGNALR to Scripting Define Symbols.
    /// </summary>
    public class SignalRTransport : IHotRunnerTransport
    {
        private HubConnection _connection;
        private bool _isListening;
        private CancellationTokenSource _cts;

        public bool IsListening => _isListening;
        public event Action<HotRunnerJobRequest> OnJobReceived;
        public event Action<string> OnStatusQueryReceived;
        public event Action OnShutdownReceived;

        public async Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            var url = host.StartsWith("http") ? $"{host}:{port}/hot-runner" : $"http://{host}:{port}/hot-runner";

            _connection = new HubConnectionBuilder()
                .WithUrl(url)
                .WithAutomaticReconnect(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) })
                .Build();

            // Register hub methods
            _connection.On<string>("ReceiveJob", json =>
            {
                try
                {
                    var request = JsonUtility.FromJson<HotRunnerJobRequest>(json);
                    OnJobReceived?.Invoke(request);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[GameCI] Failed to parse job request: {ex.Message}");
                }
            });

            _connection.On<string>("QueryStatus", requestId =>
            {
                OnStatusQueryReceived?.Invoke(requestId);
            });

            _connection.On("Shutdown", () =>
            {
                OnShutdownReceived?.Invoke();
            });

            _connection.Reconnecting += error =>
            {
                Debug.LogWarning($"[GameCI] SignalR reconnecting: {error?.Message}");
                return Task.CompletedTask;
            };

            _connection.Reconnected += connectionId =>
            {
                Debug.Log($"[GameCI] SignalR reconnected: {connectionId}");
                return Task.CompletedTask;
            };

            _connection.Closed += error =>
            {
                if (error != null)
                    Debug.LogWarning($"[GameCI] SignalR connection closed: {error.Message}");
                _isListening = false;
                return Task.CompletedTask;
            };

            await _connection.StartAsync(_cts.Token);
            _isListening = true;

            // Register this runner with the hub
            await _connection.InvokeAsync("RegisterRunner",
                HotRunnerSettings.instance.RunnerId,
                Application.unityVersion,
                EditorUserBuildSettings.activeBuildTarget.ToString(),
                _cts.Token);

            Debug.Log($"[GameCI] SignalR transport connected to {url}");
        }

        public void StopListening()
        {
            _isListening = false;
            _cts?.Cancel();
            if (_connection != null)
            {
                try
                {
                    _connection.InvokeAsync("UnregisterRunner", HotRunnerSettings.instance.RunnerId)
                        .ContinueWith(_ => _connection.StopAsync())
                        .ContinueWith(_ => _connection.DisposeAsync());
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Error during SignalR shutdown: {ex.Message}");
                }
            }
        }

        public async Task SendStatusAsync(HotRunnerStatus status)
        {
            if (_connection?.State != HubConnectionState.Connected) return;
            var json = JsonUtility.ToJson(status);
            await _connection.InvokeAsync("ReportStatus", json);
        }

        public async Task SendJobResultAsync(HotRunnerJobResult result)
        {
            if (_connection?.State != HubConnectionState.Connected) return;
            var json = JsonUtility.ToJson(result);
            await _connection.InvokeAsync("ReportJobResult", json);
        }

        public void Dispose()
        {
            StopListening();
        }
    }
}
#endif
