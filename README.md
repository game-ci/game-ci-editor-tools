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

For HTTP, select HTTP in the settings window, start the server, and submit a build with curl:

```bash
curl http://127.0.0.1:9090/health

curl -X POST http://127.0.0.1:9090/job \
  -H "Content-Type: application/json" \
  -d '{"jobId":"local-001","buildTarget":"StandaloneLinux64","buildPath":"Builds/StandaloneLinux64"}'

curl http://127.0.0.1:9090/result/local-001
```

The job endpoint returns `202` after accepting the request. Poll `/result/<jobId>` until it returns `200`; a `404` response means the result is still pending. Job IDs may contain only letters, numbers, hyphens, underscores, and periods, with a maximum length of 128 characters.

The file-based transport watches the configured directory directly. When no custom directory is set, the default is `%TEMP%/gameci-hotrunner/<port>` on Windows or the system temporary directory on macOS/Linux. It reads `job-<jobId>.json`, writes results as `result-<jobId>.json`, and writes status to `status/status.json`. When using a shared directory, write the complete job to a temporary file and rename it to `job-<jobId>.json` only after the write finishes; this prevents the worker from seeing a partial request. Result and status files are published atomically. HTTP endpoints are `/health`, `/status`, `POST /job`, `GET /result/<jobId>`, and `POST /shutdown`.

Build jobs may specify a Unity `buildTarget` or a parameterless static void `buildMethod`. Test jobs currently fail explicitly; asynchronous Test Framework result collection is not implemented. Runner discovery, authentication, workspace synchronization, artifact transfer, and CLI/Orchestrator dispatch are also not included in this preview.

## Requirements

- Unity 2021.3+
- [unity-builder](https://github.com/game-ci/unity-builder) cloned as a sibling project (for CLI commands)
- The hot runner preview itself does not require a sibling `unity-builder` checkout; that checkout is used by the existing workbench CLI features.

## Related

- [unity-builder](https://github.com/game-ci/unity-builder) -- The GitHub Action and CLI
- [Game CI Documentation](https://game.ci/docs) -- Full documentation
