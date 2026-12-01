using System;

namespace GameCI.EditorTools.HotRunner.Models
{
    /// <summary>
    /// Configuration for the hot runner worker. Maps to HotRunnerConfig in unity-builder protocol.
    /// </summary>
    [Serializable]
    public class HotRunnerConfig
    {
        public bool enabled;
        public string transport = "named-pipe"; // named-pipe, file-based, http, websocket, signalr
        public string host = "localhost";
        public int port = 9090;
        public int healthCheckIntervalSeconds = 30;
        public int maxIdleTimeSeconds = 3600;
        public int maxJobsBeforeRecycle = 100;
    }

    /// <summary>
    /// Current status of a hot runner instance. Reported periodically via health checks.
    /// Maps to HotRunnerStatus in unity-builder protocol.
    /// </summary>
    [Serializable]
    public class HotRunnerStatus
    {
        public string id;
        public string state; // idle, busy, starting, stopping, unhealthy
        public string unityVersion;
        public string platform;
        public string currentJob;
        public string lastJobCompleted;
        public double uptimeSeconds;
        public int jobsCompleted;
        public string lastHealthCheck;
        public long memoryUsageMB;
        public string libraryHash;
    }

    /// <summary>
    /// A build or test job request from the orchestrator.
    /// Maps to HotRunnerJobRequest in unity-builder protocol.
    /// </summary>
    [Serializable]
    public class HotRunnerJobRequest
    {
        public string jobId;
        public string buildMethod;
        public string buildTarget;
        public string buildPath;
        public string customParametersJson; // JSON string of key-value pairs
        public int timeoutSeconds = 600;
        public string testMode; // null, "editmode", "playmode"
        public string testSuitePath;

        /// <summary>
        /// Job IDs are used in transport file names and HTTP result paths. Keep them
        /// deliberately small and path-safe across Windows, macOS, and Linux.
        /// </summary>
        public static bool IsValidJobId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 128 || value == "." || value == "..")
                return false;

            foreach (var character in value)
            {
                if ((character >= 'a' && character <= 'z') ||
                    (character >= 'A' && character <= 'Z') ||
                    (character >= '0' && character <= '9') ||
                    character == '-' || character == '_' || character == '.')
                    continue;

                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Result of a completed job, sent back to the orchestrator.
    /// Maps to HotRunnerJobResult in unity-builder protocol.
    /// </summary>
    [Serializable]
    public class HotRunnerJobResult
    {
        public string jobId;
        public bool success;
        public int exitCode;
        public double durationSeconds;
        public string output;
        public string[] artifacts;
        public string testResultsPath;
    }

    /// <summary>
    /// Envelope wrapper for JSON messages over transport.
    /// All messages are wrapped in this type with a discriminator for routing.
    /// </summary>
    [Serializable]
    public class HotRunnerMessage
    {
        public string type; // "job_request", "job_result", "status_query", "status_response", "shutdown", "health_check"
        public string payload; // JSON string of the inner message
    }
}
