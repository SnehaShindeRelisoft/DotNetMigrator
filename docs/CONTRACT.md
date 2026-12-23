# DotNetMigrator — Phase 0 contract

Later phases are judged against this document, not against “convert every legacy app.”

Print the same text from the CLI:

`dotnet run --project src/DotNetMigrator.CLI -- --contract`

## Success

Supported repositories **restore, build, and (when tests exist and tests are enabled) pass tests on `net10.0`**, with a **named leftover list**.

This is **not** a guarantee of production behavior equivalence.

Exit code **0** only if every **enabled** gate passed. The process **must not** print `SUCCESS` (or a success banner) when the build or any enabled gate is red.

## In scope vs out of scope

| Automate | Do not automate |
|---|---|
| Classify / refuse unsupported | WebForms, ASMX, WCF, remoting |
| SDK-style + net10 TFM + restore | “Latest” NuGet as strategy |
| Maintained package map | Full MVC5 → Core behavior |
| Diagnostic-driven Roslyn catalog | Semantic-unaware string replace as core |
| Simple config + host stub | Auth / modules / session / IIS 1:1 |
| Build + test gates | Runtime / prod equivalence |
| Pre-migration baseline build/test comparison | Guaranteeing baseline tooling on every legacy machine |
| Capped AI + file rollback | AI as the migrator |
| Leftover report + CI fixtures | 100% of arbitrary legacy apps |
| Veracode / YAML (phase 6) | Treating YAML as the migration |

### In scope

- Class libraries (legacy csproj and SDK-style)
- Console applications
- Test projects
- SDK-style apps already on net6.0 / net7.0 / net8.0 / net9.0 (TFM and package pin to net10.0)
- Simple .NET Framework libraries without web/WCF/remoting stacks

### Best effort

- ASP.NET MVC 5 / Web API 2: optional host stub and leftover API report, not a full rewrite

### Out of scope (detect and report; do not fake a conversion)

- WebForms (`.aspx`, viewstate, page lifecycle)
- ASMX
- WCF (especially sessions, transactions, wsHttp)
- Remoting, AppDomains, Code Access Security
- Faithful HttpModules / HttpHandlers / Global.asax → ASP.NET Core pipeline
- `HttpContext.Current` / ambient static context as a 1:1 port
- Closed-source Framework-only assemblies with no net10 build
- Runtime, security, and UX equivalence without human review

## Exit codes

| Code | Meaning |
|---:|---|
| 0 | Analyze: all discovered projects are upgradable. Migrate: every enabled gate passed (restore, build, tests when enabled). |
| 1 | Usage error, no projects, unsupported halt, safety failure, restore failure, or an enabled gate failed. **Never treat this as success.** |

## Golden fixtures

See `fixtures/` and `fixtures/expected-outcomes.json`.

## Baseline (pre-migration)

Before writing files, the pipeline attempts a build (and tests when possible) on a **temporary copy** of the repository. The baseline is **best effort**:

- SDK-style projects use `dotnet build` / `dotnet test`.
- Legacy projects use `msbuild /restore` when Visual Studio Build Tools is available.
- If the toolchain is unavailable, the reason is recorded and migration continues.
- Baseline vs migrated comparison (build errors, failed test names) is performed **only when the baseline was captured**; a pre-existing failure is reported separately from a migration regression.

| Fixture | Role |
|---|---|
| `net48-library` | Legacy net48 class library (old csproj) |
| `net8-sdk-library` | Already SDK-style net8.0 library (TFM bump only) |
| `packages-config-console` | Old csproj console + `packages.config` |
| `webforms-report-only` | Unsupported WebForms sample; analyze must **stop**, not convert |

## Build order (do not skip)

1. Phase 0 fixtures + contract
2. Phase 1 analyze
3. Phase 2 restore / TFM / package-map until a **library builds on net10 without AI**
4. Phase 3 catalog Roslyn
5. Phase 5 tests + AI mop
6. Phase 4 web only if needed
7. Phase 6 YAML
8. Phase 7 recipe / CLI polish

Do not start by growing namespace maps or AI. That automates guessing, not upgrading.

## AI

Capped last-resort compiler mop with git rollback, using Gemini or OpenAI. **Not** the migrator. Static `System.Web` string replace is **not** the main engine.
