# .NET development

This folder contains the commands-discord and user-notifier applications and their shared libraries.

## Tests

Commands-discord and user-notifier have integration tests requiring Docker running Linux containers and the exact SDK pinned in [`global.json`](./global.json). See the [commands-discord](./Program.Commands.Discord/test/TaylorBot.Net.Commands.Discord.IntegrationTests/README.md) and [user-notifier](./Program.UserNotifier/test/TaylorBot.Net.UserNotifier.IntegrationTests/README.md) guides. Shared Core/Commands unit tests remain in their `test` folders.

Use [Discord's OpenAPI specification](https://github.com/discord/discord-api-spec) to cross-check REST fixtures; follow the [developer docs](https://docs.discord.com/developers/intro) for Gateway events and when the preview specification disagrees.

Run an application's integration and shared tests from this folder:

```pwsh
dotnet test TaylorBot.Net.Commands.Discord.slnx
dotnet test TaylorBot.Net.UserNotifier.slnx
```

CI validates tests, formatting, coverage, and production images. See [the shared pipeline](./build-test-publish-dotnet-docker.yml) for configuration.

For synthetic Gateway load, constrained-container memory measurements, and optional local profiling, see the [user-notifier load-testing guide](./Program.UserNotifier/test/TaylorBot.Net.UserNotifier.LoadTests/README.md).

## Docker builds

Use the application build scripts, which read `global.json` and supply Docker's `DOTNET_SDK_VERSION` build argument. Direct Docker builds must supply that argument too; the copied pin prevents a mismatched SDK from building. CI and the Linux test runner use the same pin.

Private versions in the [central package manifest](./Directory.Packages.props) require authenticated access to the TaylorBot Azure Artifacts feed. For local .NET commands, use the Azure Artifacts credential provider and set `USE_TAYLORBOT_FEED=true`; `dotnet restore -p:UseTaylorBotFeed=true --interactive` can complete sign-in when needed. The [source mappings](./NuGet.Config) cover the complete Discord.Net package family.

The application build scripts and isolated test/load runners use public sources and require publicly available package versions. For Docker builds using private packages, enable the feed with `--build-arg USE_TAYLORBOT_FEED=true` and pass its token through `--secret id=FEED_ACCESS_TOKEN,env=FEED_ACCESS_TOKEN`, as CI does. Docker builds require BuildKit; credentials are mounted only for restore-capable steps, not stored in image environment variables or credential-provider caches.

## Azure deployment

The [shared deployment script](./Deploy-TaylorBotNetComponent.ps1) accepts optional `TerminationGracePeriodSeconds` in `AzureConfigJson` or `AzureConfigFile`, as illustrated by the [commands-discord](./Program.Commands.Discord/template.commands-discord.Azure.json) and [user-notifier](./Program.UserNotifier/template.user-notifier.Azure.json) templates. Set it in each application's pipeline configuration to apply it on deployment; template changes alone do not update existing pipeline values. Omitting the property retains the previous deployment behavior.

Allow more time for [Azure's forced termination](https://learn.microsoft.com/en-us/azure/container-apps/application-lifecycle-management#shutdown) than the application's [cooperative shutdown budget](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.hosting.hostoptions.shutdowntimeout), leaving room for signal handling, cleanup, and process exit. Choose the margin from observed shutdown durations under load; increasing Azure's grace period does not extend the application's work-drain budget or guarantee recovery after a crash. Updating this revision-scoped setting causes a rollout.

## Code style

Prefer collection expressions (`[]`), then target-typed `new()`, and use `var` otherwise. Name numeric/boolean literal arguments unless excluded by analyzer configuration. Avoid blank lines between consecutive closing braces. Follow [`.editorconfig`](./.editorconfig), build analyzers, and the formatter checks defined in the shared pipeline.

## Background work

Both applications check per-shard Gateway health independently of scheduled jobs, logging initial status, health transitions, and periodic summaries with connection state, heartbeat freshness, latency, and the last observed readiness and disconnect details. Disconnected shards and stale heartbeats produce warnings; recovery returns to informational logging. These summaries do not include message payloads or prove that an individual moderation report was delivered. See the [health service](./Core/src/TaylorBot.Net.Core.Program/DiscordGatewayHealthService.cs) for cadence and warning thresholds.

User-notifier's [Gateway watchdog](./Program.UserNotifier/src/TaylorBot.Net.UserNotifier.Program/UserNotifierGatewayWatchdog.cs) requests graceful shutdown with a non-zero process result when any required shard misses its startup deadline or remains unhealthy. Recovery resets the affected shard's failure window, including successful session resumption. The container platform is responsible for restarting the process; there is no application-level restart cap. Commands-discord reports health without this exit policy.

Register finite detached work with [`BackgroundTasks.Run`](./Core/src/TaylorBot.Net.Core/Tasks/BackgroundTasks.cs) to start inline or `Queue` to use the thread pool. Shutdown drains registered work, including nested tasks; failures are logged without abandoning siblings. A shutdown deadline cancels the wait, not the work. Do not register infinite producers.

User-notifier's [job coordinator](./Program.UserNotifier/src/TaylorBot.Net.UserNotifier.Program/Jobs/UserNotifierJobs.cs) owns scheduled loops separately, starting them once after Gateway readiness. Shutdown interrupts idle scheduling and feed polling between checkers, allowing an in-progress checker to finish delivery and save its checkpoint. Other active cycles drain normally, then queued tracking is flushed after Gateway and finite work have stopped. Cycles retain their own cadence and retry decisions; managed delays use `TimeProvider`.

Queued tracking uses bounded, set-based PostgreSQL writes with consistent lock ordering. Redis batches remain pending until their updates and PostgreSQL checkpoint commit, allowing safe persistence retries without duplicate increments. Recovery depends on Redis retaining queued data. See [tracking persistence](./Program.UserNotifier/src/TaylorBot.Net.MessagesTracker.Infrastructure/TrackingBatchPersistence.cs) and [queue recovery](./Program.UserNotifier/src/TaylorBot.Net.MessagesTracker.Infrastructure/TrackingQueueRecovery.cs) for implementation details.
