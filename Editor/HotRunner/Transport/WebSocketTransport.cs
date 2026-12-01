#if GAMECI_WEBSOCKETS
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameCI.EditorTools.HotRunner.Models;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// WebSocket-based transport for the hot runner worker. Uses HttpListener to accept
    /// WebSocket upgrade requests and maintains a set of connected clients. Messages are
    /// JSON-encoded HotRunnerMessage envelopes.
    /// </summary>
    public class WebSocketTransport : IHotRunnerTransport
    {
        private HttpListener _httpListener;
        private CancellationTokenSource _cts;
        private readonly ConcurrentDictionary<string, WebSocket> _clients = new ConcurrentDictionary<string, WebSocket>();
        private bool _isListening;
        private bool _disposed;

        private const int ReceiveBufferSize = 8192;

        public bool IsListening => _isListening;

        public event Action<HotRunnerJobRequest> OnJobReceived;
        public event Action<string> OnStatusQueryReceived;
        public event Action OnShutdownReceived;

        public async Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
        {
            if (_isListening)
                throw new InvalidOperationException("WebSocket transport is already listening.");

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            _httpListener = new HttpListener();
            var prefix = $"http://{host}:{port}/";
            _httpListener.Prefixes.Add(prefix);

            try
            {
                _httpListener.Start();
                _isListening = true;
                Debug.Log($"[GameCI] WebSocket transport listening on {prefix}");
            }
            catch (HttpListenerException ex)
            {
                Debug.LogError($"[GameCI] Failed to start HttpListener on {prefix}: {ex.Message}");
                Debug.LogError("[GameCI] On Windows, you may need to run: netsh http add urlacl url=" + prefix + " user=Everyone");
                throw;
            }

            // Start accept loop in background
            _ = AcceptClientsAsync(_cts.Token);
        }

        public void StopListening()
        {
            _isListening = false;
            _cts?.Cancel();

            // Close all connected clients
            foreach (var kvp in _clients)
            {
                try
                {
                    if (kvp.Value.State == WebSocketState.Open || kvp.Value.State == WebSocketState.CloseReceived)
                    {
                        kvp.Value.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server shutting down", CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                    // Best effort close
                }
            }
            _clients.Clear();

            try
            {
                _httpListener?.Stop();
                _httpListener?.Close();
            }
            catch (Exception)
            {
                // Best effort cleanup
            }
            _httpListener = null;
        }

        public async Task SendStatusAsync(HotRunnerStatus status)
        {
            var message = new HotRunnerMessage
            {
                type = "status_response",
                payload = JsonUtility.ToJson(status)
            };
            await BroadcastMessageAsync(message);
        }

        public async Task SendJobResultAsync(HotRunnerJobResult result)
        {
            var message = new HotRunnerMessage
            {
                type = "job_result",
                payload = JsonUtility.ToJson(result)
            };
            await BroadcastMessageAsync(message);
        }

        private async Task AcceptClientsAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested && _isListening)
            {
                try
                {
                    var context = await _httpListener.GetContextAsync();

                    if (!context.Request.IsWebSocketRequest)
                    {
                        // Return a simple health check response for non-WebSocket requests
                        context.Response.StatusCode = 200;
                        var responseBytes = Encoding.UTF8.GetBytes("{\"status\":\"ok\",\"type\":\"hot-runner-worker\"}");
                        context.Response.ContentType = "application/json";
                        context.Response.ContentLength64 = responseBytes.Length;
                        await context.Response.OutputStream.WriteAsync(responseBytes, 0, responseBytes.Length, cancellationToken);
                        context.Response.Close();
                        continue;
                    }

                    var wsContext = await context.AcceptWebSocketAsync(null);
                    var clientId = Guid.NewGuid().ToString("N").Substring(0, 8);
                    _clients.TryAdd(clientId, wsContext.WebSocket);
                    Debug.Log($"[GameCI] WebSocket client connected: {clientId}");

                    // Handle this client in the background
                    _ = HandleClientAsync(clientId, wsContext.WebSocket, cancellationToken);
                }
                catch (ObjectDisposedException)
                {
                    // HttpListener was closed, exit gracefully
                    break;
                }
                catch (HttpListenerException)
                {
                    // Listener stopped, exit gracefully
                    break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Error accepting WebSocket client: {ex.Message}");
                }
            }
        }

        private async Task HandleClientAsync(string clientId, WebSocket webSocket, CancellationToken cancellationToken)
        {
            var buffer = new byte[ReceiveBufferSize];
            var messageBuilder = new StringBuilder();

            try
            {
                while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
                {
                    messageBuilder.Clear();
                    WebSocketReceiveResult result;

                    // Read complete message (may span multiple frames)
                    do
                    {
                        result = await webSocket.ReceiveAsync(
                            new ArraySegment<byte>(buffer), cancellationToken);

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            Debug.Log($"[GameCI] WebSocket client disconnected: {clientId}");
                            await webSocket.CloseAsync(
                                WebSocketCloseStatus.NormalClosure, "Client disconnected", CancellationToken.None);
                            RemoveClient(clientId);
                            return;
                        }

                        messageBuilder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    }
                    while (!result.EndOfMessage);

                    var json = messageBuilder.ToString();
                    ProcessMessage(json);
                }
            }
            catch (WebSocketException ex)
            {
                Debug.LogWarning($"[GameCI] WebSocket error for client {clientId}: {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Unexpected error handling client {clientId}: {ex.Message}");
            }
            finally
            {
                RemoveClient(clientId);
            }
        }

        private void ProcessMessage(string json)
        {
            try
            {
                var message = JsonUtility.FromJson<HotRunnerMessage>(json);
                if (message == null || string.IsNullOrEmpty(message.type))
                {
                    Debug.LogWarning("[GameCI] Received malformed message (no type field).");
                    return;
                }

                switch (message.type)
                {
                    case "job_request":
                        var jobRequest = JsonUtility.FromJson<HotRunnerJobRequest>(message.payload);
                        if (jobRequest != null)
                            OnJobReceived?.Invoke(jobRequest);
                        else
                            Debug.LogWarning("[GameCI] Failed to deserialize job_request payload.");
                        break;

                    case "status_query":
                        OnStatusQueryReceived?.Invoke(message.payload ?? "");
                        break;

                    case "shutdown":
                        OnShutdownReceived?.Invoke();
                        break;

                    case "health_check":
                        // Health checks are handled by responding with current status
                        OnStatusQueryReceived?.Invoke("health_check");
                        break;

                    default:
                        Debug.LogWarning($"[GameCI] Unknown message type: {message.type}");
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Error processing message: {ex.Message}");
            }
        }

        private async Task BroadcastMessageAsync(HotRunnerMessage message)
        {
            var json = JsonUtility.ToJson(message);
            var bytes = Encoding.UTF8.GetBytes(json);
            var segment = new ArraySegment<byte>(bytes);

            foreach (var kvp in _clients)
            {
                try
                {
                    if (kvp.Value.State == WebSocketState.Open)
                    {
                        await kvp.Value.SendAsync(segment, WebSocketMessageType.Text, true, CancellationToken.None);
                    }
                    else
                    {
                        RemoveClient(kvp.Key);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Failed to send to client {kvp.Key}: {ex.Message}");
                    RemoveClient(kvp.Key);
                }
            }
        }

        private void RemoveClient(string clientId)
        {
            if (_clients.TryRemove(clientId, out var ws))
            {
                try { ws.Dispose(); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopListening();
            _cts?.Dispose();
        }
    }
}
#endif
