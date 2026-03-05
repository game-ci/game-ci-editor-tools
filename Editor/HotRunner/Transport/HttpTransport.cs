using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameCI.EditorTools.HotRunner.Models;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// HTTP REST transport -- simple JSON API server.
    /// Always available, no optional dependencies.
    ///
    /// Endpoints:
    ///   POST /job          -- submit a job (HotRunnerJobRequest JSON body)
    ///   GET  /status       -- get current runner status
    ///   POST /shutdown     -- request graceful shutdown
    ///   GET  /health       -- simple health check (returns 200 OK)
    ///   GET  /result/{id}  -- poll for job result
    /// </summary>
    public class HttpTransport : IHotRunnerTransport
    {
        private HttpListener _listener;
        private bool _isListening;
        private CancellationTokenSource _cts;
        private readonly ConcurrentDictionary<string, HotRunnerJobResult> _results = new ConcurrentDictionary<string, HotRunnerJobResult>();
        private HotRunnerStatus _lastStatus;

        public bool IsListening => _isListening;
        public event Action<HotRunnerJobRequest> OnJobReceived;
        public event Action<string> OnStatusQueryReceived;
        public event Action OnShutdownReceived;

        public Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            var prefix = $"http://{(host == "0.0.0.0" ? "+" : host)}:{port}/";
            _listener = new HttpListener();
            _listener.Prefixes.Add(prefix);
            _listener.Start();
            _isListening = true;

            // Start accepting requests in background
            Task.Run(() => AcceptLoop(_cts.Token), _cts.Token);

            Debug.Log($"[GameCI] HTTP transport listening on {prefix}");
            return Task.CompletedTask;
        }

        private async Task AcceptLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _isListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    // Don't await -- handle each request independently
                    _ = Task.Run(() => HandleRequest(context), token);
                }
                catch (HttpListenerException) when (token.IsCancellationRequested || !_isListening)
                {
                    break; // Normal shutdown
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] HTTP accept error: {ex.Message}");
                }
            }
        }

        private void HandleRequest(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;

            try
            {
                var path = request.Url.AbsolutePath.TrimEnd('/').ToLowerInvariant();

                switch (path)
                {
                    case "/health":
                        // Simple health check
                        WriteResponse(response, 200, "{\"status\":\"ok\"}");
                        break;

                    case "/status":
                        if (request.HttpMethod == "GET")
                        {
                            OnStatusQueryReceived?.Invoke("http-query");
                            // Return last known status
                            var statusJson = _lastStatus != null
                                ? JsonUtility.ToJson(_lastStatus)
                                : "{\"state\":\"unknown\"}";
                            WriteResponse(response, 200, statusJson);
                        }
                        else
                        {
                            WriteResponse(response, 405, "{\"error\":\"Method not allowed\"}");
                        }
                        break;

                    case "/job":
                        if (request.HttpMethod == "POST")
                        {
                            var body = ReadBody(request);
                            var jobRequest = JsonUtility.FromJson<HotRunnerJobRequest>(body);

                            if (jobRequest == null || string.IsNullOrEmpty(jobRequest.jobId))
                            {
                                WriteResponse(response, 400, "{\"error\":\"Invalid job request\"}");
                            }
                            else
                            {
                                OnJobReceived?.Invoke(jobRequest);
                                WriteResponse(response, 202,
                                    $"{{\"accepted\":true,\"jobId\":\"{EscapeJson(jobRequest.jobId)}\",\"pollUrl\":\"/result/{EscapeJson(jobRequest.jobId)}\"}}");
                            }
                        }
                        else
                        {
                            WriteResponse(response, 405, "{\"error\":\"Method not allowed\"}");
                        }
                        break;

                    case "/shutdown":
                        if (request.HttpMethod == "POST")
                        {
                            WriteResponse(response, 200, "{\"shutting_down\":true}");
                            OnShutdownReceived?.Invoke();
                        }
                        else
                        {
                            WriteResponse(response, 405, "{\"error\":\"Method not allowed\"}");
                        }
                        break;

                    default:
                        // Check for /result/{jobId}
                        if (path.StartsWith("/result/") && request.HttpMethod == "GET")
                        {
                            var jobId = path.Substring("/result/".Length);
                            if (_results.TryGetValue(jobId, out var result))
                            {
                                WriteResponse(response, 200, JsonUtility.ToJson(result));
                            }
                            else
                            {
                                WriteResponse(response, 404,
                                    $"{{\"error\":\"Result not ready\",\"jobId\":\"{EscapeJson(jobId)}\",\"retry\":true}}");
                            }
                        }
                        else
                        {
                            WriteResponse(response, 404, "{\"error\":\"Not found\"}");
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                try
                {
                    WriteResponse(response, 500, $"{{\"error\":\"{EscapeJson(ex.Message)}\"}}");
                }
                catch { }
                Debug.LogError($"[GameCI] HTTP request error: {ex.Message}");
            }
        }

        private string ReadBody(HttpListenerRequest request)
        {
            using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
            {
                return reader.ReadToEnd();
            }
        }

        private void WriteResponse(HttpListenerResponse response, int statusCode, string json)
        {
            response.StatusCode = statusCode;
            response.ContentType = "application/json";
            response.Headers.Add("Access-Control-Allow-Origin", "*"); // CORS for browser-based tools
            var buffer = Encoding.UTF8.GetBytes(json);
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }

        private string EscapeJson(string text)
        {
            return text?.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") ?? "";
        }

        public void StopListening()
        {
            _isListening = false;
            _cts?.Cancel();
            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
        }

        public Task SendStatusAsync(HotRunnerStatus status)
        {
            _lastStatus = status; // Cache for GET /status requests
            return Task.CompletedTask;
        }

        public Task SendJobResultAsync(HotRunnerJobResult result)
        {
            if (result != null && !string.IsNullOrEmpty(result.jobId))
            {
                _results[result.jobId] = result;
            }
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            StopListening();
            _results.Clear();
        }
    }
}
