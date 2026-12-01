# Hot Runner Follow-up Roadmap

This roadmap records work implied by the editor-side Hot Runner preview. It is a planning document, not a claim that the worker is already an Orchestrator provider.

## Current boundary

The merged worker supports local build-job evaluation through file-based and loopback HTTP transports. It does not currently register with or dispatch through GameCI Orchestrator. Test execution, workspace synchronization, artifact transfer, authentication, and runner discovery are not implemented. See the [preview usage guide](../README.md#hot-runner-worker-preview).

The editor package and CLI currently describe different contracts. For example, the package exposes `file-based` and `http` transports, while the CLI Hot Runner types currently name `websocket`, `grpc`, and `named-pipe`; their status, timeout, custom-parameter, and result fields also differ. The CLI implementation lives under [`plugins/orchestrator` Hot Runner services](https://github.com/game-ci/cli/tree/main/plugins/orchestrator/src/model/orchestrator/services/hot-runner). The [Streaming Runner documentation](https://github.com/game-ci/documentation/blob/main/docs/03-github-orchestrator/07-advanced-topics/12-hot-runner-protocol.mdx) describes capabilities beyond this preview.

## Recommended sequence

### 1. Agree on and publish one protocol

Do this with the CLI/Orchestrator owners before wiring production dispatch.

- Choose the source of truth for request, result, status, error, and capability schemas.
- Decide whether the editor package adapts to the CLI contract or the CLI adds an explicit adapter for this worker.
- Select supported transports and define their framing, authentication expectations, and configuration names.
- Specify startup registration, health/readiness, job acceptance and rejection, status polling, completion, shutdown, reconnects, retry behavior, and job-ID idempotency.
- Version the contract and define how incompatible worker/client versions fail clearly.

**Exit criteria:** a reviewed protocol specification, canonical JSON examples, and shared fixtures that both TypeScript and C# can parse and validate. No production compatibility claim until both sides pass the same fixtures.

### 2. Add repeatable worker and transport tests

- Cover job-ID validation, malformed and oversized HTTP bodies, duplicate IDs, result lookup, and busy-runner behavior.
- Exercise file creation and atomic rename, pre-existing queued jobs, status publication, shutdown, and malformed job files.
- Test start/stop, domain reload auto-start, idle shutdown, and job-count recycling.
- Run package compilation and supported editor tests on the declared Unity LTS versions in CI.
- Keep an end-to-end test client or sample that submits a job and checks the final result through each supported transport.

**Exit criteria:** these checks run automatically on pull requests and catch protocol or lifecycle regressions without a maintainer performing a manual editor session.

### 3. Complete job execution semantics

- Implement or remove reserved request fields such as timeout and custom parameters; define cancellation behavior for builds already running in Unity.
- Add Test Framework execution only when asynchronous completion, test result files, logs, and exit codes can be reported reliably.
- Define build-target availability checks and a stable mapping from Unity build reports to result codes and artifacts.
- Bound queued work and retained results, and document what happens to accepted jobs if the editor exits or reloads.

**Exit criteria:** every accepted request has documented semantics for success, failure, timeout, cancellation, and worker shutdown.

### 4. Define workspace and artifact ownership

- Decide whether a worker uses a persistent checkout, an isolated worktree/project per job, or another explicit workspace model.
- Specify full and incremental synchronization, dirty-worktree handling, Library/cache reuse, and cleanup after interrupted jobs.
- Specify artifact collection, paths, retention, transfer, test-result handling, and ownership of uploads.
- Keep workspace mutation out of the worker until the protocol can identify the expected revision and safely recover after a partial sync.

**Exit criteria:** an end-to-end job can identify its source revision, execute in the intended workspace, return discoverable outputs, and leave the next job in a known state.

### 5. Set a production security and operations bar

- Keep HTTP loopback-only for local evaluation. Before supporting remote use, define authentication, TLS or a trusted transport boundary, authorization, and credential handling.
- Review arbitrary `buildMethod` invocation and decide whether production mode needs an allowlist or a narrower job surface.
- Add readiness and unhealthy states, actionable logs, bounded resource use, shutdown behavior, and recovery guidance.
- Document the threat model for shared directories and network transports.

**Exit criteria:** remote operation has a reviewed threat model and does not rely on an unauthenticated endpoint that can invoke project code.

### 6. Integrate, document, and release together

- Wire the agreed contract into CLI/Orchestrator runner selection and dispatch, including Unity version, platform, labels/capabilities, and result propagation.
- Add cross-repository integration coverage using a real Unity worker and the CLI client.
- Update GameCI documentation to distinguish the implemented feature set from planned streaming-runner capabilities.
- Define supported Unity versions, transport support, package installation/versioning, upgrades, and a support policy.
- Remove “preview” only after the protocol, security, workspace, artifact, and CI exit criteria above are met.

**Exit criteria:** users can configure a supported runner through the documented Orchestrator path and complete a build or test with outputs and failures visible in the normal workflow.

## Immediate next work

1. Review this roadmap with CLI/Orchestrator maintainers and assign ownership for the shared protocol.
2. Draft protocol fixtures and a compatibility table before implementing an adapter.
3. Add automated package tests and Unity CI coverage for the currently supported local preview.
4. Decide whether the first integrated use case is local HTTP, shared-file workers, or a different transport already supported by Orchestrator.
