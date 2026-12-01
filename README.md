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
https://github.com/game-ci/game-ci-editor-tools.git
```

### As Git Submodule

```bash
git submodule add https://github.com/game-ci/game-ci-editor-tools.git Assets/_Engine/Submodules/GameCIEditorTools
```

## Hot Runner Worker Preview

The Hot Runner Worker is an experimental, editor-side preview for keeping a Unity Editor process warm between build jobs. It is not yet an Orchestrator provider and does not implement the current streaming runner protocol or workspace sync contract. Use it for local protocol evaluation only; do not treat it as a production CI worker.

Open `Window > Game CI > Hot Runner Settings`. The preview supports a file-based transport (recommended for first evaluation) and an unauthenticated HTTP API bound to `127.0.0.1` by default. HTTP is intentionally loopback-only unless you explicitly change the Host. Do not expose it to an untrusted network: requests can invoke project build methods.

The file-based transport uses `<watch-directory>/<port>/job-<jobId>.json`, writes results as `result-<jobId>.json`, and writes status to `status/status.json`. The default watch path is in the system temporary directory. HTTP endpoints are `/health`, `/status`, `POST /job`, `GET /result/<jobId>`, and `POST /shutdown`.

Build jobs may specify a Unity `buildTarget` or a parameterless static void `buildMethod`. Test jobs currently fail explicitly; asynchronous Test Framework result collection is not implemented. Runner discovery, authentication, workspace synchronization, artifact transfer, and CLI/Orchestrator dispatch are also not included in this preview.

## Requirements

- Unity 2021.3+
- [unity-builder](https://github.com/game-ci/unity-builder) cloned as a sibling project (for CLI commands)
- For WebSocket transport on Windows: may require `netsh http add urlacl` for non-admin binding
- For SignalR transport: `Microsoft.AspNetCore.SignalR.Client` NuGet package

## Related

- [unity-builder](https://github.com/game-ci/unity-builder) -- The GitHub Action and CLI
- [Game CI Documentation](https://game.ci/docs) -- Full documentation
