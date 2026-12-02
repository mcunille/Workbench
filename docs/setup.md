# Setup and installation

Use the per-worktree preview for local development and agent changes. Each checkout gets its own
SQL container, persistent SQL/blob volumes, network, credentials, and browser session cookies.
The API serves the built UI at one loopback URL. Closing the terminal leaves the preview running.
Operate only this checkout's environment; preserve other checkouts' state and resources.

## Client linting and compiler compatibility

Run `npm run lint --prefix src/Workbench.Client` for Oxlint. The client configuration
preserves the previous TypeScript, React Hooks, React Compiler and Vite Fast Refresh rule
severities and options, including the generated API and `dist` exclusions. Most rules run
natively. React Compiler `config` and `gating` validation retain `eslint-plugin-react-hooks`
through Oxlint's JavaScript plugin bridge, which is currently alpha. ESLint remains pinned
to satisfy that plugin's peer dependency; the lint command does not invoke ESLint.

Typechecking remains a separate `npm run typecheck --prefix src/Workbench.Client` step using
`tsc -b` and both client project references. The existing lint policy does not use type-aware
rules, so this migration does not add `oxlint-tsgolint` or change formatting.

As checked on 2026-10-19 for [issue #221](https://github.com/mcunille/Workbench/issues/221),
TypeScript remains at 5.9.3: released `openapi-typescript@7.13.0` requires TypeScript `^5.x`.
Replacing typescript-eslint removes the lint-tooling blocker, but does not make TypeScript
7.0.2 a supported compiler for the full toolchain. Retry the upgrade when a released API
generator supports TypeScript 7, then verify a clean locked install and valid peer graph,
lint, both TypeScript projects (including test types and Vite configuration), API generation
without declaration/schema drift, tests, production build, and the delivery gates. Do not
override peer requirements. See the [Oxlint migration guide](https://oxc.rs/docs/guide/usage/linter/migrate-from-eslint.html)
and [TypeScript 7 migration notes](https://devblogs.microsoft.com/typescript/announcing-typescript-7-0/).

## Credential use

Use the migration credential only for explicit migration commands; the web process must use the
web credential.

## Prerequisites

For Codex development, install the three shared user-level skills as described in
[skill installation and ownership](development-workflow.md#skill-installation-and-ownership).
They are agent workflow tools; application builds, tests, and previews do not require them.

The launcher currently supports **Windows, PowerShell 7.4 or later, Git, and Docker Desktop with a
running Linux-container engine** capable of running the pinned SQL Server amd64 image. Run commands
from the repository root in `pwsh`. Docker builds the pinned application toolchain; host .NET and
Node installations are needed for local tests, not for launching the preview.

```powershell
$PSVersionTable.PSVersion
git --version
docker version
docker compose version
docker info --format '{{.OSType}}'
```

The last command must return `linux`. The scripts locate Docker at
`$env:LOCALAPPDATA\Programs\DockerDesktop\resources\bin\docker.exe` when it is missing from PATH.
For manual checks on this Windows machine, invoke that path with PowerShell's `&` operator.
Use a clean shell without `COMPOSE_*` overrides. Do not copy another checkout's `.dev-environment`
directory; it records ownership of that checkout and its Docker resources.

## Start and test a preview

```powershell
./scripts/dev-up.ps1 -TenantName 'Local Workbench' -AdminEmail 'admin@example.test'
```

These are also the defaults, so `./scripts/dev-up.ps1` works without prompts. Tenant/email options
apply when creating an environment; subsequent starts preserve the saved identity and test data.
The command builds current source, initializes the database with the existing migration and
bootstrap commands, starts the API/UI, and checks readiness before printing its URL.
The migration installs the reviewed four-gem pilot catalog once. Later refreshes preserve
published changes; see [pilot distribution and installation](operations/database-migrations.md#pilot-catalog-distribution-and-installation).

Open the reported `http://localhost:<port>` address. Docker chooses an available loopback port;
SQL has no published host port. The initial login is stored privately in
the protected, ignored `.dev-environment/secrets/login.txt`. Read it privately for browser
verification; do not print or attach it to logs, chat, or pull requests. The command reports the
file path, not the password.

Sign in, exercise the changed workflow, and reload to confirm the saved state. Agents should
give the user the reported URL and describe what they actually tested. Readiness verifies the
server/database and built UI response; it does not replace testing the requested workflow.

## Refresh, inspect, and stop

```powershell
./scripts/dev-up.ps1
./scripts/dev-status.ps1
./scripts/dev-down.ps1
```

Rerun `dev-up` after source changes. The workflow uses **built previews**, without Vite HMR
or a background worker. Serving the built UI with the API avoids detached host-process ownership
and proxy or port coordination. The launcher reuses an unchanged ready build and preserves data
when refreshing.
Build inputs include tracked and untracked, non-ignored files under `src/Workbench.Server`,
`src/Workbench.Database`, and `src/Workbench.Client`, plus the Dockerfile and explicit root build
configuration. Generated outputs, `.env` files, and preview secrets are excluded. A source
fingerprint catches edits during the build and makes `dev-status` report stale source.

`dev-status` reports the environment ID, readiness, URL, source revision, dirty state, and whether
build inputs changed. Add `-Json` to any lifecycle command for version 1 structured output;
`dev-up` and `dev-status` return a nonzero exit code when the preview is not ready. Always use the
reported URL: the previous port is preferred on restart, but a conflict can require a new port.

`dev-down` stops only this environment's services and retains its volumes, credentials, and state.
Use `dev-up` to resume. Independent previews can remain signed in simultaneously in one browser.
The state directory is ignored and restricted to the local account; it is not a backup.
Dedicated SQL containers keep availability, schema experiments, and cleanup authority local to
each checkout. The September 2026 delivery check observed about 2.2 GiB for two previews on one
host, predominantly SQL Server. Treat that observation as historical, with capacity dependent
on the host and workload.

## Failures and deliberate deletion

On interrupted startup, preserve `.dev-environment` and rerun `dev-up` after resolving the reported
failure. Existing credentials and committed bootstrap state are reused. Newer or divergent database
migration history is rejected before migration. Do not edit migration-history rows, copy state
between worktrees, or delete unfamiliar Docker resources to make a retry succeed.

Development inspection uses the database owner to determine whether bootstrap has any tenant
rows. A workload principal can see an empty result under tenant RLS even when tenants exist.
Inspection reports which expected roles exist. The idempotent password-principal provisioning
command validates actual principal membership and permissions.

To remove this environment's database, blobs, containers, network, and local credentials, first
inspect `dev-status`, then supply its exact environment ID:

```powershell
./scripts/dev-destroy.ps1 -EnvironmentId 'dev-<exact-id-from-dev-status>'
```

This is destructive. Preserve any data you need before running it. Resource ownership is checked
before removal; a mismatch requires investigation. A later `dev-up` creates a fresh environment.
The lock file and a non-secret `destroyed` state record remain so concurrent commands cannot
acquire different locks. Docker's reusable image/build cache is also retained.

## Existing installations and verification

Existing `.env.dev` users can follow the retained [manual development workflow](operations/manual-development.md).
For a retained Windows QA service with worker and localhost HTTPS, use the automated
[local self-host installation](operations/local-self-host.md). For production requirements, start
with the [production operations audit](operations/production-readiness.md). Development SQL and
loopback previews are not production installations.

Tenant bootstrap does not create a service-admin identity. An installation operator provisions
that separate identity with `Workbench.Database service-admin provision`, passing protected
operator-connection and password files and the exact target database name. Follow the
[service-admin maintenance procedure](operations/database-principals.md#service-admin-identity-maintenance)
for provision, disable, password reset and session revocation. Never put an operator connection
into the web configuration or replace the tenant login with this separate identity.

For local verification, install the [contributor prerequisites](../CONTRIBUTING.md#development-prerequisites)
and install Playwright Chromium before browser tests:

```powershell
npm ci --prefix tests/Workbench.BrowserTests --ignore-scripts --no-audit --no-fund
if ($LASTEXITCODE -ne 0) { throw 'Browser dependency install failed.' }
node tests/Workbench.BrowserTests/node_modules/@playwright/test/cli.js install chromium
if ($LASTEXITCODE -ne 0) { throw 'Browser install failed.' }
```

When changing preview isolation, repeat browser acceptance with two ready disposable previews and
an evidence directory outside Git. Browsers share cookies across localhost ports, so run both
previews in one browser profile to catch collisions. In Development, the environment ID scopes the
session and antiforgery cookie names and the data-protection application name. The check writes
synthetic records and photos, stops and resumes the first preview, and verifies independent sign-out.

```powershell
node tests/Workbench.BuildTests/DevPreview.Browser.mjs <first-checkout> <second-checkout> <evidence-directory>
```

See [Contributing](../CONTRIBUTING.md) for focused iteration and delivery gates.
A successful preview does not establish that these gates passed.
