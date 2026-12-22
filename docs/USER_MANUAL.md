# DotNetMigrator — Project manual

CLI that retargets supported .NET apps toward **net10.0**. It automates **project shape** (SDK-style, one TFM, packages, restore), a **small documented Roslyn catalog**, optional **capped AI** on leftover compiler errors, and optional **CI YAML SDK pins**. It does **not** rewrite arbitrary legacy apps into production-equivalent .NET 10.

Print the same contract from the CLI:

```powershell
dotnet run --project src\DotNetMigrator.CLI -- --contract
```

---

## 1. What it does vs what it does not

| Does | Does not |
|---|---|
| Classify SDK vs legacy, TFMs, packages.config, web/windows/library/test | Convert WebForms, ASMX, WCF, remoting, EF6 as a working port |
| Stop (no writes) when a project is **unsupported** | Fake a 1:1 `HttpContext.Current` / IIS / session / auth pipeline |
| Convert old csproj → SDK-style (Upgrade Assistant if needed, else built-in) | Keep multi-targeting (`net48;net6;net8`). **Collapses to one TFM** |
| Pin `net10.0` or `net10.0-windows` (including `Directory.Build.props`, `$(NetCoreFrameworks)`, `SetTargetFramework`) | Guarantee runtime / UX / security equivalence |
| `packages.config` → PackageReference; **pinned package map** (not latest-of-everything) | Put every NuGet package on nuget.org into the map |
| Central Package Management: versions stay in `Directory.Packages.props`; strip `Version` on `PackageReference` | |
| `dotnet restore` then stop if restore fails (before Roslyn/AI) | |
| Diagnostic-driven catalog (JSON): known using/type moves or **report-only** leftovers | Invent mappings for every missing API |
| Optional Minimal host stub + simple `appSettings` → `appsettings.json` | Full MVC5/Web API clone |
| `dotnet build`; `dotnet test` if test projects exist; rollback AI if tests fail | Rewrite test logic until tests pass |
| Capped OpenAI snippet fixes for **C# compiler errors** only | Use AI as the migrator; patch MSBuild `.targets` or CS2012 file locks |
| Pin SDK version in pipeline YAML when files exist; **missing YAML does not fail** | Treat YAML as the .NET migration |

**Success (exit 0):** supported repos restore, build, and (if tests exist and tests are enabled) pass tests on net10.0, with a leftover list. **Not** “the old site works the same in production.”

**Exit codes**

| Code | Meaning |
|---:|---|
| 0 | Analyze: all projects upgradable. Migrate: enabled gates passed. |
| 1 | Usage error, unsupported halt, dirty git, restore/build/test failure. Never a success. |

The process must not print SUCCESS when a gate is red (`GATES FAILED`).

---

## 2. End-to-end flow

```
--contract     → print contract, exit
--analyze      → Phase 1 only, no writes, exit 0/1
otherwise      → full pipeline per target (--path or --bulk)
```

Full pipeline (`MigrationPipeline.ExecuteAsync`):

1. **Analyze** — `ClassificationEngine`. If no projects or any **unsupported** → halt, no file changes.
2. **Git safety** — if `.git` exists, working tree must be clean. No git → skip (AI rollback is weaker).
3. **Phase 2 project system** — `ProjectSystemMigrator`  
   Upgrade Assistant on legacy csproj (install `dotnet tool install -g upgrade-assistant` if missing) → else `LegacySdkConverter` / Project2015To2017  
   Pin TFMs in `Directory.Build.props` + each `.csproj`  
   CPM + package map; packages.config conversion  
   Delete `bin`/`obj` → `dotnet restore`  
   NU1008 → strip PackageReference versions, retry restore  
   Restore fail → **stop** (no catalog/AI)
4. **Phase 3 catalog** — `SemanticCatalogPhase`: `dotnet build` → match `roslyn-rules.json` (+ recipe extras) → apply → loop (max 12).
5. **Phase 4 web** — only if `--scaffold-web` and analyze noted MVC/Web API.
6. **Phase 5** — `ValidationPhase`: build → optional tests → AI mop if `OPENAI_API_KEY` and not `--skip-ai` → git checkout / snapshot on failed patch; rollback AI if tests fail.
7. **Phase 6 YAML** — if `.yml`/`.yaml` pipelines exist, pin SDK versions. None found → note and **continue**.
8. **Dashboard** — analyze, SDK, TFM, packages, catalog, web, YAML, build, tests, AI, rollbacks, leftovers. Exit from `ProcessExitCodes.FromReport`.

`--dry-run`: same steps, no writes.

---

## 3. How to run

### Prerequisites

- **.NET 10 SDK** on PATH (`dotnet --version` starts with 10).
- **Git** recommended (clean tree + file rollback).
- Network the first time Upgrade Assistant is installed.
- Optional: `$env:OPENAI_API_KEY` for AI (do not use `--skip-ai`).
- Optional: `$env:OPENAI_MODEL` (default `gpt-4o-mini`).

### Build this tool

From `DotNetMigrator` (folder with `DotNetMigrator.sln`):

```powershell
dotnet build DotNetMigrator.sln
```

### Analyze first (no writes)

```powershell
dotnet run --project src\DotNetMigrator.CLI -- --analyze --path "C:\path\to\app"
```

### Full migrate (with AI)

```powershell
$env:OPENAI_API_KEY = "sk-..."   # your key

dotnet run --project src\DotNetMigrator.CLI -- `
  --path "C:\path\to\app" `
  --use-upgrade-assistant `
  --target-framework net10.0 `
  --upgrade-packages
```

YAML is modernized automatically **when pipeline YAML exists**. Missing YAML does not fail. Optional explicit flag: `--modernize-veracode-pipelines --sdk-version 10.0.x`.

### Without AI

Add `--skip-ai`.

### Wrapper script

```powershell
.\scripts\DotNetMigrator.ps1 --path "C:\path\to\app" --use-upgrade-assistant --target-framework net10.0 --upgrade-packages
```

### Recipe

CLI flags override `recipe.json`:

```powershell
dotnet run --project src\DotNetMigrator.CLI -- --path "C:\path\to\app" --recipe recipe.json
```

### Other flags

| Flag | Meaning |
|---|---|
| `--path` / `--application-path` | One repo folder |
| `--bulk` | Each subdirectory is a repo |
| `--project-name` | Only that `.csproj` name |
| `--dry-run` | No writes |
| `--no-upgrade-packages` | Keep existing package versions after packages.config conversion |
| `--skip-package-audit` | `NuGetAudit=false` on restore (not `nuget locals --clear`) |
| `--skip-tests` | Do not run `dotnet test` |
| `--scaffold-web` | Minimal host stub if MVC/Web API detected |

### Git / local folder

- **Git repo:** commit or stash before migrate; unclean tree stops the run.
- **No git:** allowed; prefer `--skip-ai` or accept weaker rollback.

---

## 4. Tech stack

| Piece | Technology |
|---|---|
| Runtime | .NET 10 (`net10.0`) |
| CLI | `CommandLineParser`, top-level `Program.cs` |
| Project conversion | `upgrade-assistant` (global tool), `Project2015To2017.Core`, custom SDK rewrite |
| XML | `System.Xml.Linq` on csproj / props |
| C# edits | `Microsoft.CodeAnalysis.CSharp` (syntax trees; **not** MSBuildWorkspace) |
| Build/test/restore | `dotnet` via `Process` (`ExternalProcess`) |
| AI | official `OpenAI` Chat client, snippet-only |
| Tests of the migrator | xUnit |

---

## 5. Solution layout and important files

```
DotNetMigrator.sln
recipe.json
docs/CONTRACT.md
docs/USER_MANUAL.md          ← this file
scripts/DotNetMigrator.ps1
fixtures/                    golden + CI YAML samples
src/DotNetMigrator.CLI/      entry
src/DotNetMigrator.Core/     phases, project system, catalog
src/DotNetMigrator.AI/       OpenAI client
tests/DotNetMigrator.Tests/
```

### CLI

| File | Role |
|---|---|
| `Program.cs` | Parse args, `--contract` / `--analyze` / `MigrationPipeline`, dashboard, exit code |
| `Options.cs` | CLI flags |

### Core — pipeline and phases

| File | Role |
|---|---|
| `Phases/MigrationPipeline.cs` | Orchestration |
| `Phases/AnalysisPhase.cs` | Render analyze report |
| `Phases/SafetyCheckPhase.cs` | Clean git gate |
| `Phases/StructuringPhase.cs` | Wraps Phase 2 |
| `Phases/SemanticCatalogPhase.cs` | Catalog loop |
| `Phases/WebScaffoldPhase.cs` | Optional host stub |
| `Phases/ValidationPhase.cs` | Build, tests, AI, rollback |
| `Phases/YamlModernizePhase.cs` | YAML SDK pin, non-blocking |
| `Phases/MutationPhase.cs` | Unused leftover rewriter (not the engine) |

### Core — project system (Phase 2)

| File | Role |
|---|---|
| `ProjectSystem/ProjectSystemMigrator.cs` | UA, SDK, TFM, packages, restore |
| `ProjectSystem/UpgradeAssistant.cs` | Install/run `upgrade-assistant` |
| `ProjectSystem/LegacySdkConverter.cs` | Simple Framework → SDK csproj |
| `ProjectSystem/SdkStyleFallbackConverter.cs` | Project2015To2017 |
| `ProjectSystem/TfmPinning.cs` | Pin TFM + `SetTargetFramework` |
| `ProjectSystem/DirectoryBuildPropsPinning.cs` | Pin `Directory.Build.props` |
| `ProjectSystem/CentralPackageManagement.cs` | CPM detect, strip versions, map `PackageVersion` |
| `ProjectSystem/PackageReferenceMapper.cs` | PackageReference map / remove |
| `ProjectSystem/PackagesConfigConverter.cs` | packages.config → PackageReference |
| `ProjectSystem/RestoreGate.cs` | `dotnet restore` |
| `ProjectSystem/IntermediateOutputCleaner.cs` | Delete bin/obj before restore |

### Core — catalog, packages, classify, report

| File | Role |
|---|---|
| `Data/package-map.json` | Pinned package IDs/versions/replacements/removals |
| `Data/roslyn-rules.json` | Catalog rules |
| `Packages/PackageMap.cs` | Load map |
| `Catalog/RoslynRuleCatalog.cs` | Match rules to diagnostics |
| `Validation/ClassificationEngine.cs` | Analyze projects/blockers |
| `Validation/DotNetBuildSandbox.cs` | `dotnet build` / `dotnet test` |
| `Validation/CompilerErrorParser.cs` | Parse MSBuild error lines |
| `Contract/MigrationContract.cs` | In/out of scope text |
| `Contract/ProcessExitCodes.cs` | Exit 0/1 |
| `Reporting/MigrationDashboard.cs` | Console summary |
| `Models/MigrationRecipe.cs` | recipe.json |
| `Models/MigrationSettings.cs` | Merged CLI + recipe |

### AI

| File | Role |
|---|---|
| `OpenAiSyntaxFixClient.cs` | Chat completion; returns replacement snippet only |
| `SyntaxFixRequest.cs` | Error code, message, snippet, TFM |

---

## 6. Methods / types to know

**Analyze:** `ClassificationEngine.AnalyzeRepository` / `ClassifyProject` → `ProjectClassification` (`IsUpgradable`, blockers, TFMs, CPM-related notes).

**Phase 2:** `ProjectSystemMigrator.Execute` → `UpgradeAssistant.TryUpgrade`, `TfmPinning.Pin`, `CentralPackageManagement.*`, `RestoreGate.Run`.

**Catalog:** `RoslynRuleCatalog.Match` then `SemanticCatalogPhase.ApplyRule` (`replace-using`, `add-using`, `replace-identifier`, `report-only`).

**Gates:** `ValidationPhase.ExecuteAsync` → `DotNetBuildSandbox.Build` / `Test` → `OpenAiSyntaxFixClient.RequestFixAsync` → `git checkout -- file` or snapshot.

**YAML:** `YamlModernizePhase.Execute` — never fails the run if YAML is missing.

---

## 7. Data files

**`src/DotNetMigrator.Core/Data/package-map.json`**

- `versions` — pin if `--upgrade-packages` (default via recipe)
- `replacements` — e.g. `System.Data.SqlClient` → `Microsoft.Data.SqlClient`
- `remove` — e.g. `System.Runtime` on net10

**`src/DotNetMigrator.Core/Data/roslyn-rules.json`**

Documented rules only (SqlClient using move; HttpContext.Current / BinaryFormatter / WebForms as report-only). Grow this file for **named** API moves; do not use it as “fix every CS0246.”

---

## 8. Multi-targeting

Input: `net48;net6.0;net8.0` or `$(NetCoreFrameworks)`.  
Output: **single** `<TargetFramework>net10.0</TargetFramework>` (windows apps: `net10.0-windows`).  
This is a **retarget**, not “keep publishing all TFMs.”

---

## 9. Tests of this repo (the migrator)

```powershell
dotnet test tests\DotNetMigrator.Tests\DotNetMigrator.Tests.csproj
```

Golden fixtures under `fixtures/`: net48 library, net8 SDK library, packages.config console, webforms report-only, CI YAML snapshot, mvc5 sample.

---

## 10. Dashboard fields

Analyze counts, git safety, SDK conversions, TFM pins, packages, restore, catalog applications, web stub files, YAML files touched, initial/final build, tests, AI attempts/accepts, git rollbacks, leftovers, **GATES PASSED / FAILED**.

If restore fails, only **error** lines are listed (not the first warning in the log).

---

## 11. Typical leftover messages (not bugs in the CLI)

| Message | Meaning |
|---|---|
| YAML skipped, application continues | No pipeline YAML; app still migrated |
| CS8632 nullable warning | Warning; catalog/AI do not treat warnings as work |
| CS2012 cannot open DLL | File lock (VS / testhost); not a code mapping |
| NETSDK1005 net8.0 assets | Stale `SetTargetFramework` or old `obj` (current CLI rewrites and cleans) |
| TargetFramework `''` | CLI writes `net10.0` into every SDK csproj, pins `Directory.Build.props`, and guards `IsTargetFrameworkCompatible($(TargetFramework))` when TFM is empty. |
| Catalog leftover HttpContext.Current | Out of scope by design |

---

## 12. Related docs

- `docs/CONTRACT.md` — in scope / out of scope / exit codes / golden fixtures  
- `fixtures/expected-outcomes.json` — expected fixture results  
