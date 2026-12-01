using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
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
        private const int MaxRequestBodyBytes = 1024 * 1024;
        private HttpListener _listener;
        private bool _isListening;
        private CancellationTokenSource _cts;
        private readonly ConcurrentDictionary<string, string> _resultsJson = new ConcurrentDictionary<string, string>();
        private readonly ConcurrentDictionary<string, byte> _acceptedJobs = new ConcurrentDictionary<string, byte>();
        private readonly ConcurrentQueue<Action> _editorActions = new ConcurrentQueue<Action>();
        private string _lastStatusJson = "{\"state\":\"starting\"}";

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
            EditorApplication.update += DrainEditorActions;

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
                    _ = Task.Run(() => HandleRequestAsync(context), token);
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
                    _editorActions.Enqueue(() => Debug.LogWarning($"[GameCI] HTTP accept error: {ex.Message}"));
                }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;

            try
            {
                var path = request.Url.AbsolutePath.TrimEnd('/');
                var route = path.ToLowerInvariant();

                switch (route)
                {
                    case "/health":
                        // Simple health check
                        WriteResponse(response, 200, "{\"status\":\"ok\"}");
                        break;

                    case "/status":
                        if (request.HttpMethod == "GET")
                        {
                            // Return last known status
                            WriteResponse(response, 200, _lastStatusJson);
                        }
                        else
                        {
                            WriteResponse(response, 405, "{\"error\":\"Method not allowed\"}");
                        }
                        break;

                    case "/job":
                        if (request.HttpMethod == "POST")
                        {
                            if (request.ContentLength64 > MaxRequestBodyBytes)
                            {
                                WriteResponse(response, 413, "{\"error\":\"Request body too large\"}");
                                break;
                            }
                            var body = ReadBody(request);
                            var jobRequest = await ParseJobOnEditorThreadAsync(body);

                            if (jobRequest == null || !HotRunnerJobRequest.IsValidJobId(jobRequest.jobId))
                            {
                                WriteResponse(response, 400, "{\"error\":\"Invalid job request\"}");
                            }
                            else
                            {
                                if (!_acceptedJobs.TryAdd(jobRequest.jobId, 0))
                                {
                                    WriteResponse(response, 409, "{\"error\":\"Duplicate job ID\"}");
                                    break;
                                }
                                WriteResponse(response, 202,
                                    $"{{\"accepted\":true,\"jobId\":\"{EscapeJson(jobRequest.jobId)}\",\"pollUrl\":\"/result/{EscapeJson(jobRequest.jobId)}\"}}");
                                _editorActions.Enqueue(() => OnJobReceived?.Invoke(jobRequest));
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
                            _editorActions.Enqueue(() => OnShutdownReceived?.Invoke());
                        }
                        else
                        {
                            WriteResponse(response, 405, "{\"error\":\"Method not allowed\"}");
                        }
                        break;

                    default:
                        // Check for /result/{jobId}
                        if (path.StartsWith("/result/", StringComparison.OrdinalIgnoreCase) && request.HttpMethod == "GET")
                        {
                            var jobId = path.Substring("/result/".Length);
                            if (!HotRunnerJobRequest.IsValidJobId(jobId))
                            {
                                WriteResponse(response, 400, "{\"error\":\"Invalid job ID\"}");
                            }
                            else if (_resultsJson.TryGetValue(jobId, out var resultJson))
                            {
                                WriteResponse(response, 200, resultJson);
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
            catch (InvalidDataException ex)
            {
                try { WriteResponse(response, 413, "{\"error\":\"Request body too large\"}"); }
                catch { }
                _editorActions.Enqueue(() => Debug.LogWarning($"[GameCI] Rejected HTTP request: {ex.Message}"));
            }
            catch (Exception ex)
            {
                try
                {
                    WriteResponse(response, 500, $"{{\"error\":\"{EscapeJson(ex.Message)}\"}}");
                }
                catch { }
                _editorActions.Enqueue(() => Debug.LogError($"[GameCI] HTTP request error: {ex.Message}"));
            }
        }

        private Task<HotRunnerJobRequest> ParseJobOnEditorThreadAsync(string body)
        {
            var completion = new TaskCompletionSource<HotRunnerJobRequest>();
            _editorActions.Enqueue(() =>
            {
                try { completion.TrySetResult(JsonUtility.FromJson<HotRunnerJobRequest>(body)); }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Rejected invalid HTTP job JSON: {ex.Message}");
                    completion.TrySetResult(null);
                }
            });
            return completion.Task;
        }

        private void DrainEditorActions()
        {
            while (_editorActions.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        private string ReadBody(HttpListenerRequest request)
        {
            using (var body = new MemoryStream())
            {
                var buffer = new byte[8192];
                var totalBytes = 0;
                int read;
                while ((read = request.InputStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > MaxRequestBodyBytes)
                        throw new InvalidDataException("Request body too large");
                    body.Write(buffer, 0, read);
                }
                return request.ContentEncoding.GetString(body.ToArray());
            }
        }

        private void WriteResponse(HttpListenerResponse response, int statusCode, string json)
        {
            response.StatusCode = statusCode;
            response.ContentType = "application/json";
            var buffer = Encoding.UTF8.GetBytes(json);
            response.ContentLength64 = buffer.Length;
            using (var stream = response.OutputStream) stream.Write(buffer, 0, buffer.Length);
        }

        private string EscapeJson(string text)
        {
            return text?.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") ?? "";
        }

        public void StopListening()
        {
            _isListening = false;
            EditorApplication.update -= DrainEditorActions;
            _cts?.Cancel();
            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
        }

        public Task SendStatusAsync(HotRunnerStatus status)
        {
            _lastStatusJson = JsonUtility.ToJson(status);
            return Task.CompletedTask;
        }

        public Task SendJobResultAsync(HotRunnerJobResult result)
        {
            if (result != null && HotRunnerJobRequest.IsValidJobId(result.jobId))
            {
                _resultsJson[result.jobId] = JsonUtility.ToJson(result);
            }
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            StopListening();
            _resultsJson.Clear();
            _acceptedJobs.Clear();
            while (_editorActions.TryDequeue(out _)) { }
        }
    }
}
