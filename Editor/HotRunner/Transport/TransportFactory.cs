using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameCI.EditorTools.HotRunner.Transport
{
    /// <summary>
    /// Registry-based transport factory. Built-in transports are registered automatically.
    /// Users can register custom transports via TransportFactory.Register().
    /// </summary>
    public static class TransportFactory
    {
        private static readonly Dictionary<string, Type> _registry = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        private static bool _initialized;

        static TransportFactory()
        {
            RegisterBuiltInTransports();
        }

        /// <summary>
        /// Register a custom transport. The type must implement IHotRunnerTransport
        /// and have a parameterless constructor.
        /// </summary>
        public static void Register(string name, Type transportType)
        {
            if (!typeof(IHotRunnerTransport).IsAssignableFrom(transportType))
                throw new ArgumentException($"Type {transportType.Name} must implement IHotRunnerTransport");

            _registry[name] = transportType;
            Debug.Log($"[GameCI] Registered hot runner transport: {name} -> {transportType.Name}");
        }

        /// <summary>
        /// Register a custom transport via generic type parameter.
        /// </summary>
        public static void Register<T>(string name) where T : IHotRunnerTransport, new()
        {
            Register(name, typeof(T));
        }

        /// <summary>
        /// Unregister a transport by name.
        /// </summary>
        public static void Unregister(string name)
        {
            _registry.Remove(name);
        }

        /// <summary>
        /// Create a transport instance by name.
        /// </summary>
        public static IHotRunnerTransport Create(string transportName)
        {
            if (string.IsNullOrEmpty(transportName))
                transportName = GetDefaultTransport();

            if (!_registry.TryGetValue(transportName, out var type))
            {
                var available = string.Join(", ", _registry.Keys);
                throw new InvalidOperationException(
                    $"Unknown transport '{transportName}'. Available transports: {available}. " +
                    $"Check Scripting Define Symbols or register a custom transport via TransportFactory.Register().");
            }

            return (IHotRunnerTransport)Activator.CreateInstance(type);
        }

        /// <summary>
        /// Get all registered transport names.
        /// </summary>
        public static IEnumerable<string> GetAvailableTransports()
        {
            return _registry.Keys;
        }

        /// <summary>
        /// Check if a transport is available.
        /// </summary>
        public static bool IsAvailable(string name)
        {
            return _registry.ContainsKey(name);
        }

        private static string GetDefaultTransport()
        {
            // Prefer in order: named-pipe (local, fast), file-based (always works), http (simple remote), websocket, signalr
            if (_registry.ContainsKey("named-pipe")) return "named-pipe";
            if (_registry.ContainsKey("file-based")) return "file-based";
            if (_registry.ContainsKey("http")) return "http";
            if (_registry.ContainsKey("websocket")) return "websocket";
            if (_registry.ContainsKey("signalr")) return "signalr";

            throw new InvalidOperationException(
                "No hot runner transports available. Add GAMECI_WEBSOCKETS or GAMECI_SIGNALR to Scripting Define Symbols, " +
                "or register a custom transport via TransportFactory.Register().");
        }

        private static void RegisterBuiltInTransports()
        {
            // Always available
            Register("named-pipe", typeof(NamedPipeTransport));
            Register("file-based", typeof(FileBasedTransport));
            Register("http", typeof(HttpTransport));

            // Conditionally available
#if GAMECI_WEBSOCKETS
            Register("websocket", typeof(WebSocketTransport));
#endif
#if GAMECI_SIGNALR
            Register("signalr", typeof(SignalRTransport));
#endif
        }
    }
}
