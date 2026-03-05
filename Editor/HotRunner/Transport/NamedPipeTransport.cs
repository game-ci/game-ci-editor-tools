using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameCI.EditorTools.HotRunner.Models;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// Named pipe transport for the hot runner worker. Uses NamedPipeServerStream for
    /// low-latency local IPC. Handles one client at a time and automatically reconnects
    /// when a client disconnects. Messages are line-delimited JSON.
    /// </summary>
    public class NamedPipeTransport : IHotRunnerTransport
    {
        private NamedPipeServerStream _pipeServer;
        private StreamReader _reader;
        private StreamWriter _writer;
        private CancellationTokenSource _cts;
        private string _pipeName;
        private bool _isListening;
        private bool _disposed;
        private bool _clientConnected;
        private readonly object _writeLock = new object();

        public bool IsListening => _isListening;

        public event Action<HotRunnerJobRequest> OnJobReceived;
        public event Action<string> OnStatusQueryReceived;
        public event Action OnShutdownReceived;

        public async Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
        {
            if (_isListening)
                throw new InvalidOperationException("Named pipe transport is already listening.");

            _pipeName = $"gameci-hotrunner-{port}";
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _isListening = true;

            Debug.Log($"[GameCI] Named pipe transport listening on: \\\\.\\pipe\\{_pipeName}");

            // Start the accept loop in the background
            _ = AcceptClientsLoopAsync(_cts.Token);

            await Task.CompletedTask;
        }

        public void StopListening()
        {
            _isListening = false;
            _clientConnected = false;
            _cts?.Cancel();

            CleanupCurrentConnection();
        }

        public async Task SendStatusAsync(HotRunnerStatus status)
        {
            var message = new HotRunnerMessage
            {
                type = "status_response",
                payload = JsonUtility.ToJson(status)
            };
            await SendMessageAsync(message);
        }

        public async Task SendJobResultAsync(HotRunnerJobResult result)
        {
            var message = new HotRunnerMessage
            {
                type = "job_result",
                payload = JsonUtility.ToJson(result)
            };
            await SendMessageAsync(message);
        }

        private async Task AcceptClientsLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested && _isListening)
            {
                try
                {
                    CleanupCurrentConnection();

                    _pipeServer = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.InOut,
                        1, // maxNumberOfServerInstances - single client
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    Debug.Log("[GameCI] Named pipe waiting for client connection...");

                    await WaitForConnectionAsync(_pipeServer, cancellationToken);

                    if (cancellationToken.IsCancellationRequested) break;

                    _clientConnected = true;
                    _reader = new StreamReader(_pipeServer, Encoding.UTF8);
                    _writer = new StreamWriter(_pipeServer, Encoding.UTF8) { AutoFlush = true };

                    Debug.Log("[GameCI] Named pipe client connected.");

                    await HandleClientAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException ex)
                {
                    Debug.LogWarning($"[GameCI] Named pipe IO error: {ex.Message}");
                    // Brief pause before reconnect attempt
                    try { await Task.Delay(500, cancellationToken); }
                    catch (OperationCanceledException) { break; }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameCI] Named pipe error: {ex.Message}");
                    try { await Task.Delay(1000, cancellationToken); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }

        private async Task HandleClientAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (_pipeServer.IsConnected && !cancellationToken.IsCancellationRequested)
                {
                    var line = await ReadLineAsync(_reader, cancellationToken);
                    if (line == null)
                    {
                        Debug.Log("[GameCI] Named pipe client disconnected (end of stream).");
                        break;
                    }

                    ProcessMessage(line);
                }
            }
            catch (IOException)
            {
                Debug.Log("[GameCI] Named pipe client disconnected.");
            }
            finally
            {
                _clientConnected = false;
            }
        }

        private void ProcessMessage(string json)
        {
            try
            {
                var message = JsonUtility.FromJson<HotRunnerMessage>(json);
                if (message == null || string.IsNullOrEmpty(message.type))
                {
                    Debug.LogWarning("[GameCI] Received malformed message on named pipe (no type field).");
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
                        OnStatusQueryReceived?.Invoke("health_check");
                        break;

                    default:
                        Debug.LogWarning($"[GameCI] Unknown message type on named pipe: {message.type}");
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameCI] Error processing named pipe message: {ex.Message}");
            }
        }

        private async Task SendMessageAsync(HotRunnerMessage message)
        {
            if (!_clientConnected || _writer == null) return;

            var json = JsonUtility.ToJson(message);
            try
            {
                // Named pipe writes are not thread-safe, so we serialize them
                lock (_writeLock)
                {
                    _writer.WriteLine(json);
                }
                await Task.CompletedTask;
            }
            catch (IOException ex)
            {
                Debug.LogWarning($"[GameCI] Failed to send on named pipe: {ex.Message}");
                _clientConnected = false;
            }
        }

        private void CleanupCurrentConnection()
        {
            _clientConnected = false;

            try { _reader?.Dispose(); } catch { }
            _reader = null;

            try { _writer?.Dispose(); } catch { }
            _writer = null;

            try { _pipeServer?.Dispose(); } catch { }
            _pipeServer = null;
        }

        /// <summary>
        /// Wraps WaitForConnectionAsync to support cancellation on older .NET versions
        /// where the CancellationToken overload may not be available.
        /// </summary>
        private static async Task WaitForConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            var connectTask = pipe.WaitForConnectionAsync(cancellationToken);
            await connectTask;
        }

        /// <summary>
        /// Reads a line asynchronously with cancellation support.
        /// Returns null when the stream ends.
        /// </summary>
        private static async Task<string> ReadLineAsync(StreamReader reader, CancellationToken cancellationToken)
        {
            var readTask = reader.ReadLineAsync();
            var cancelTask = Task.Delay(Timeout.Infinite, cancellationToken);

            var completed = await Task.WhenAny(readTask, cancelTask);
            if (completed == cancelTask)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await readTask;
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
