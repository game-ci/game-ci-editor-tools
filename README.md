# Unity Builder Editor Tools

Unity Editor GUI for [Game CI](https://game.ci) Orchestrator -- manage builds, configure workflows, and trigger jobs without touching YAML.

## Features

- **Orchestrator Workbench** -- Editor window for viewing running builds, watching logs, and managing resources
- **Project Settings** -- Configure providers, caching, secrets, and workspace settings from the Unity Project Settings panel
- **CLI Integration** -- Async wrapper around unity-builder CLI commands
- **Storage Browser** -- Browse and manage build artifacts in S3/rclone storage

## Installation

### Via Git URL (UPM)

In Unity Package Manager, add package from git URL:

```
https://github.com/game-ci/unity-builder-editor-tools.git
```

### As Git Submodule

```bash
git submodule add https://github.com/game-ci/unity-builder-editor-tools.git Assets/_Engine/Submodules/GameCIEditorTools
```

## Hot Runner Worker

The Hot Runner Worker turns any Unity Editor instance into a persistent build and test worker. Instead of launching Unity fresh for every CI job (cold start with Library import), the editor stays open and accepts jobs over the network or local IPC.

### How It Works

1. **Enable the worker** via `Window > Game CI > Hot Runner Settings`, or set `HotRunnerSettings.instance.Enabled = true` via script.
2. The editor opens a transport listener and waits for job requests from a [unity-builder](https://github.com/game-ci/unity-builder) orchestrator.
3. When a job arrives, the worker executes it on the main thread (builds via `BuildPipeline` or a named static method, tests via `TestRunnerApi`), then sends the result back.
4. Health status (memory usage, uptime, job count, Library hash) is reported periodically to connected clients.
5. After a configurable number of jobs, the worker auto-recycles to prevent memory leaks.

### Transport Options

| Transport | Use Case | Endpoint Example | Availability |
|-----------|----------|------------------|--------------|
| **Named Pipe** | Local orchestrator on the same machine, lowest latency | `\\.\pipe\gameci-hotrunner-9090` | Always available |
| **File-Based** | Shared directory, containers, cross-platform | `%TEMP%/gameci-hotrunner/9090/` | Always available |
| **HTTP** | Simple remote access, curl-friendly, browser tools | `http://localhost:9090/` | Always available |
| **WebSocket** | Remote orchestrators, CI servers, multiple clients | `ws://0.0.0.0:9090/` | Requires `GAMECI_WEBSOCKETS` |
| **SignalR** | Central hub/coordinator, auto-reconnect, runner registration | `http://hub:9090/hot-runner` | Requires `GAMECI_SIGNALR` |

### Scripting Define Symbols

Some transports require optional dependencies and are gated behind scripting define symbols. Add these in Unity via **Edit > Project Settings > Player > Scripting Define Symbols**.

| Symbol | Transport | Dependency |
|--------|-----------|------------|
| `GAMECI_WEBSOCKETS` | WebSocket | `System.Net.WebSockets` (not available in all Unity configs, e.g., WebGL, older .NET profiles) |
| `GAMECI_SIGNALR` | SignalR | `Microsoft.AspNetCore.SignalR.Client` NuGet package |

Transports guarded by symbols are automatically registered with `TransportFactory` when the symbol is defined. No additional code is needed.

### Installing SignalR Client for Unity

To use the SignalR transport, install the Microsoft SignalR client:

1. Download `Microsoft.AspNetCore.SignalR.Client` from [NuGet](https://www.nuget.org/packages/Microsoft.AspNetCore.SignalR.Client)
2. Extract the `.nupkg` (rename to `.zip`) and copy the `netstandard2.1` DLLs to `Assets/Plugins/SignalR/`
3. Also copy dependencies: `Microsoft.Extensions.Logging.Abstractions`, `System.Threading.Channels`
4. Add `GAMECI_SIGNALR` to **Player Settings > Scripting Define Symbols**
5. Alternatively, use [NuGetForUnity](https://github.com/GlitchEnzo/NuGetForUnity) to install `Microsoft.AspNetCore.SignalR.Client` directly

> **Note:** SignalR transport is optional. Named Pipe, File-based, and HTTP transports work without any additional packages.

### Custom Transports

You can implement and register your own transports without modifying the package:

1. Implement `IHotRunnerTransport`:

```csharp
public class MyCustomTransport : IHotRunnerTransport
{
    public bool IsListening { get; private set; }
    public event Action<HotRunnerJobRequest> OnJobReceived;
    public event Action<string> OnStatusQueryReceived;
    public event Action OnShutdownReceived;

    public Task StartListeningAsync(string host, int port, CancellationToken cancellationToken)
    {
        // Your connection logic here
        IsListening = true;
        return Task.CompletedTask;
    }

    public void StopListening() { IsListening = false; }
    public Task SendStatusAsync(HotRunnerStatus status) => Task.CompletedTask;
    public Task SendJobResultAsync(HotRunnerJobResult result) => Task.CompletedTask;
    public void Dispose() { StopListening(); }
}
```

2. Register it with the factory (e.g., in an `[InitializeOnLoadMethod]`):

```csharp
[InitializeOnLoadMethod]
static void RegisterCustomTransport()
{
    TransportFactory.Register<MyCustomTransport>("my-transport");
}
```

The custom transport will then appear in the Hot Runner Settings dropdown and can be selected by name.

### Transport Comparison

| Feature | Named Pipe | File-Based | HTTP | WebSocket | SignalR |
|---------|-----------|------------|------|-----------|--------|
| Latency | Lowest | Low-Medium | Low | Low | Low |
| Network support | Local only | Shared directory | Remote | Remote | Remote |
| Multi-client | No | No | Yes | Yes | Yes (via hub) |
| Auto-reconnect | N/A | N/A | N/A | No | Yes |
| Runner registration | No | No | No | No | Yes |
| Dependencies | None | None | None | `GAMECI_WEBSOCKETS` | `GAMECI_SIGNALR` + NuGet |
| Container-friendly | No | Yes | Yes | Yes | Yes |
| Always available | Yes | Yes | Yes | No | No |

### Configuration

Open `Window > Game CI > Hot Runner Settings`:

- **Enabled** -- Master toggle for the worker
- **Transport** -- Select from available transports (unavailable ones shown with help text)
- **Host / Port** -- Network binding (`0.0.0.0` listens on all interfaces)
- **Watch Directory** -- (File-Based only) Custom directory path for job file exchange
- **Health Check Interval** -- How often to broadcast status (seconds)
- **Max Idle Time** -- Auto-shutdown after inactivity (seconds, 0 = disabled)
- **Max Jobs Before Recycle** -- Restart after N jobs to reclaim memory (0 = disabled)
- **Auto-Start on Domain Reload** -- Restart the worker automatically after script recompilation

### Protocol

The worker implements the Hot Runner Protocol defined in [unity-builder](https://github.com/game-ci/unity-builder). Messages are JSON-encoded `HotRunnerMessage` envelopes:

```json
{
  "type": "job_request",
  "payload": "{\"jobId\":\"abc123\",\"buildTarget\":\"StandaloneWindows64\",\"buildPath\":\"Builds/Win64\"}"
}
```

Message types: `job_request`, `job_result`, `status_query`, `status_response`, `shutdown`, `health_check`.

#### File-Based Protocol

The file-based transport uses a simple file exchange protocol:

- Orchestrator writes `job-{jobId}.json` to the watch directory
- Worker picks it up, deletes the file, executes the job
- Worker writes `result-{jobId}.json` back to the watch directory
- Worker writes `status/status.json` periodically
- Orchestrator writes `shutdown.signal` to request shutdown

#### HTTP Protocol

The HTTP transport exposes a REST API. All responses are `application/json` with CORS headers enabled.

```bash
# Check health
curl http://localhost:9090/health

# Submit a job
curl -X POST http://localhost:9090/job \
  -H "Content-Type: application/json" \
  -d '{"jobId":"test-1","buildTarget":"StandaloneWindows64","buildPath":"Builds/Win64"}'

# Poll for result
curl http://localhost:9090/result/test-1

# Get runner status
curl http://localhost:9090/status

# Request shutdown
curl -X POST http://localhost:9090/shutdown
```

### Job Types

- **Build jobs**: Specify a `buildTarget` for `BuildPipeline.BuildPlayer`, or a `buildMethod` (e.g., `MyNamespace.Builder.PerformBuild`) for custom static build methods.
- **Test jobs**: Set `testMode` to `editmode` or `playmode`. Requires the `com.unity.test-framework` package. Optionally filter with `testSuitePath`.

### Monitoring

The existing Hot Runner Monitor (`Window > Game CI > Experimental > Hot Runner Monitor`) shows the local server status alongside remote runner discovery.

## Requirements

- Unity 2021.3+
- [unity-builder](https://github.com/game-ci/unity-builder) cloned as a sibling project (for CLI commands)
- For WebSocket transport on Windows: may require `netsh http add urlacl` for non-admin binding
- For SignalR transport: `Microsoft.AspNetCore.SignalR.Client` NuGet package

## Related

- [unity-builder](https://github.com/game-ci/unity-builder) -- The GitHub Action and CLI
- [Game CI Documentation](https://game.ci/docs) -- Full documentation
