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

The Hot Runner Worker is an experimental, editor-side preview for keeping a Unity Editor process warm between build jobs. It is not yet an Orchestrator provider and does not implement the current streaming runner protocol or workspace sync contract. Use it for local evaluation and custom integrations that implement the documented preview protocol; do not treat it as a production CI worker.

Open `Window > Game CI > Hot Runner Settings`, choose a transport, and click **Start Server**. File-Based is the default and recommended for first evaluation. HTTP is unauthenticated and binds to `127.0.0.1` by default. Keep it on loopback: requests can invoke project build methods, including a configured `buildMethod`.

### HTTP first use

For HTTP, select HTTP in the settings window, start the server, and submit a build with curl:

```bash
curl http://127.0.0.1:9090/health

curl -X POST http://127.0.0.1:9090/job \
  -H "Content-Type: application/json" \
  -d '{"jobId":"local-001","buildTarget":"StandaloneLinux64","buildPath":"Builds/StandaloneLinux64"}'

curl http://127.0.0.1:9090/result/local-001
```

The job endpoint returns `202` after accepting the request. Poll `/result/<jobId>` until it returns `200`; a `404` response means the result is still pending. Job IDs may contain only letters, numbers, hyphens, underscores, and periods, with a maximum length of 128 characters. A repeated job ID returns `409`. `buildTarget` must name a build target available in the open Unity installation, and `buildPath` is relative to the Unity project unless an absolute path is supplied.

### File-based first use

The file transport watches the configured directory directly. When it is empty, the default is `%TEMP%/gameci-hotrunner/<port>` on Windows or `<system-temp>/gameci-hotrunner/<port>` on macOS/Linux. The settings window shows the active watch directory. It reads `job-<jobId>.json`, writes results as `result-<jobId>.json`, and writes status to `status/status.json`.

On Windows, set `$watch` to the directory shown in the settings window and submit a job like this:

```powershell
$watch = "$env:TEMP\gameci-hotrunner\9090"
$job = @{ jobId = "local-001"; buildTarget = "StandaloneWindows64"; buildPath = "Builds/StandaloneWindows64" } | ConvertTo-Json
$temporary = Join-Path $watch "job-local-001.json.tmp"
$jobPath = Join-Path $watch "job-local-001.json"
[System.IO.File]::WriteAllText($temporary, $job)
[System.IO.File]::Move($temporary, $jobPath)
```

Wait for `result-local-001.json` in the watch directory. Result and status files are published atomically. Write each job completely to a temporary file, then rename it to the `job-<jobId>.json` name; the worker watches both new files and renamed files.

HTTP endpoints are `/health`, `/status`, `POST /job`, `GET /result/<jobId>`, and `POST /shutdown`.

Build jobs may specify a Unity `buildTarget` or a public parameterless static void `buildMethod`. The worker currently runs one build at a time. Test jobs return an explicit unsupported result; asynchronous Test Framework result collection is not implemented. `timeoutSeconds` and `customParametersJson` are reserved fields and are not currently applied. The worker does not perform runner discovery, authentication, workspace synchronization, artifact transfer, or CLI/Orchestrator dispatch. The current CLI hot-runner service uses a different transport and data contract; these preview endpoints are not compatible with it.

## Requirements

- Unity 2021.3+
- [unity-builder](https://github.com/game-ci/unity-builder) cloned as a sibling project (for CLI commands)
- The hot runner preview itself does not require a sibling `unity-builder` checkout; that checkout is used by the existing workbench CLI features.

## Related

- [unity-builder](https://github.com/game-ci/unity-builder) -- The GitHub Action and CLI
- [Game CI Documentation](https://game.ci/docs) -- Full documentation
