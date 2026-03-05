using System;
using System.Threading;
using System.Threading.Tasks;
using GameCI.EditorTools.HotRunner.Models;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// Transport abstraction for the hot runner worker. Implementations handle
    /// the specifics of WebSocket or Named Pipe communication while the server
    /// logic remains transport-agnostic.
    /// </summary>
    public interface IHotRunnerTransport : IDisposable
    {
        /// <summary>
        /// Start listening for incoming connections on the specified host and port.
        /// For named pipes, port is used as part of the pipe name.
        /// </summary>
        Task StartListeningAsync(string host, int port, CancellationToken cancellationToken);

        /// <summary>
        /// Stop listening and disconnect all clients.
        /// </summary>
        void StopListening();

        /// <summary>
        /// Whether the transport is currently listening for connections.
        /// </summary>
        bool IsListening { get; }

        /// <summary>
        /// Fired when a job request is received from a connected orchestrator.
        /// </summary>
        event Action<HotRunnerJobRequest> OnJobReceived;

        /// <summary>
        /// Fired when a status query is received. The string parameter is
        /// the request ID for correlation.
        /// </summary>
        event Action<string> OnStatusQueryReceived;

        /// <summary>
        /// Fired when a graceful shutdown is requested by the orchestrator.
        /// </summary>
        event Action OnShutdownReceived;

        /// <summary>
        /// Send the current status to all connected clients.
        /// </summary>
        Task SendStatusAsync(HotRunnerStatus status);

        /// <summary>
        /// Send a job result back to the orchestrator.
        /// </summary>
        Task SendJobResultAsync(HotRunnerJobResult result);
    }
}
