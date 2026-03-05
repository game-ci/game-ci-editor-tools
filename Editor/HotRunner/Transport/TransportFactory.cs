using System;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// Creates the appropriate transport implementation based on the configured transport type.
    /// </summary>
    public static class TransportFactory
    {
        /// <summary>
        /// Create a transport instance based on the transport type string.
        /// </summary>
        /// <param name="transportType">One of: "websocket", "named-pipe"</param>
        /// <returns>A new transport instance ready to start listening.</returns>
        /// <exception cref="ArgumentException">Thrown when the transport type is not recognized.</exception>
        public static IHotRunnerTransport Create(string transportType)
        {
            switch (transportType?.ToLowerInvariant())
            {
                case "websocket":
                    return new WebSocketTransport();
                case "named-pipe":
                    return new NamedPipeTransport();
                default:
                    throw new ArgumentException(
                        $"Unknown transport type: '{transportType}'. Supported types: websocket, named-pipe",
                        nameof(transportType));
            }
        }
    }
}
