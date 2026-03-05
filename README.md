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
2. The editor opens a transport listener (WebSocket or Named Pipe) and waits for job requests from a [unity-builder](https://github.com/game-ci/unity-builder) orchestrator.
3. When a job arrives, the worker executes it on the main thread (builds via `BuildPipeline` or a named static method, tests via `TestRunnerApi`), then sends the result back.
4. Health status (memory usage, uptime, job count, Library hash) is reported periodically to connected clients.
5. After a configurable number of jobs, the worker auto-recycles to prevent memory leaks.

### Transport Options

| Transport | Use Case | Endpoint Example |
|-----------|----------|------------------|
| **WebSocket** | Remote orchestrators, CI servers, multiple clients | `ws://0.0.0.0:9090/` |
| **Named Pipe** | Local orchestrator on the same machine, lowest latency | `\\.\pipe\gameci-hotrunner-9090` |

### Configuration

Open `Window > Game CI > Hot Runner Settings`:

- **Enabled** -- Master toggle for the worker
- **Transport** -- WebSocket or Named Pipe
- **Host / Port** -- Network binding (`0.0.0.0` listens on all interfaces)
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

### Job Types

- **Build jobs**: Specify a `buildTarget` for `BuildPipeline.BuildPlayer`, or a `buildMethod` (e.g., `MyNamespace.Builder.PerformBuild`) for custom static build methods.
- **Test jobs**: Set `testMode` to `editmode` or `playmode`. Requires the `com.unity.test-framework` package. Optionally filter with `testSuitePath`.

### Monitoring

The existing Hot Runner Monitor (`Window > Game CI > Experimental > Hot Runner Monitor`) shows the local server status alongside remote runner discovery.

## Requirements

- Unity 2021.3+
- [unity-builder](https://github.com/game-ci/unity-builder) cloned as a sibling project (for CLI commands)
- For WebSocket transport on Windows: may require `netsh http add urlacl` for non-admin binding

## Related

- [unity-builder](https://github.com/game-ci/unity-builder) -- The GitHub Action and CLI
- [Game CI Documentation](https://game.ci/docs) -- Full documentation
