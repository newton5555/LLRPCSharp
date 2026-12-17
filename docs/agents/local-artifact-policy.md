# Local artifact policy / 本地产物管理规范

Scope: local worktrees and CI staging for LLRPCSharp V3 maintenance. This is an organization and retention policy, not permission to delete files or change release scripts. Existing verified packaging paths remain supported until an explicitly reviewed migration.

## Directory convention

Paths are relative to the repository root; the following are preferred destinations for new custom outputs. Keep normal tool-managed caches where the build expects them.

| Path | Purpose | Retention |
|---|---|---|
| Project `bin/`, `obj/` | .NET build/restore cache | Rebuildable; do not track. Verify there is no user-created evidence inside before cleanup. |
| `src/LlrpCli.Tui/target/` | Rust Cargo build cache | Rebuildable; do not track. `vendor/` is source dependency material, not a cache. |
| `artifacts/release/<version>/` | Local release staging or retained archive copies | Keep candidate/tag, checksum and provenance; remove redundant copies only after verifying published assets or backup. |
| `artifacts/nupkgs/` | Local NuGet package staging | Existing consumer/publish paths remain valid; use exact version and avoid mixing old packages in a release candidate. |
| `artifacts/cli/` | C# client published outputs | Rebuildable after verification. |
| `artifacts/llrp-tui/` | Rust Reader Console + self-contained Host packages | Keep package layout intact; retain the exact accepted candidate and checksums until release verification. |
| `artifacts/msix/` | MSIX staging | Do not commit signing material, identity secrets or temporary signing outputs. |
| `artifacts/validation/<task-or-run>/` | Reproducible logs, test output, traces | Retain evidence until documented and verified; separate raw/private capture. |
| `artifacts/hardware/` | Real-reader snapshots, readbacks and evidence | Protect by default; backup and sanitize before sharing; never delete by blanket cleanup. |
| `artifacts/scratch/` | Disposable experiments | Confirm no unique work before removal. |

Some existing Release/CI scripts produce ZIPs or other files directly under `artifacts/`, and `Publish-InlineTui.ps1` uses its existing default `artifacts/llrp-tui/win-x64`. The convention does not move or rename those files, change outputs, or change the release artifact contract. New manual validation should prefer root-level task directories rather than accumulating custom outputs below source projects. Record command, commit, timestamp, device/firmware if relevant and result in retained evidence.

## Current tool behavior

- Root `Directory.Build.props` adds `artifacts/**` to `DefaultItemExcludes`, so project-local `artifacts/` files are excluded from default compile and content items. Temporary `.cs` or other files below a project's `artifacts/` directory are not compiled; this does not change `.gitignore` or build-cache locations.
- `Publish-InlineTui.ps1` copies the executable path reported by the Cargo build output (so `CARGO_TARGET_DIR` is honored), writes a mode-correct `README.txt`, and creates `build-manifest.json` in the publish directory with `version`, `commit`, `dirty`, `runtime`, `selfContained` and SHA-256 hashes for every published file. `-RequireClean` rejects a dirty working tree before and after the build; tagged release builds use it, and a HEAD change during the build is rejected. A commit SHA format check applies in the MSIX manifest validation.
- `Package-InlineTuiMsix.ps1` requires that manifest, rejects missing/malformed manifests, version mismatches, non-self-contained or non-`win-x64` input, missing or extra files, reparse points (junctions/symlinks) in the input or output path, and output paths inside the input directory. It copies to a private staging directory and re-verifies the staged payload hashes before `makeappx` runs. It does not change the existing output path or MSIX asset name.
- `Test-NuGetConsumer.ps1` removes its temporary workspace after a successful consumer run; a failed run retains the workspace for inspection, and `-KeepWorkspace` retains a successful one.
- `Test-InlineTui.ps1` uses `cargo` from `PATH` when present, falls back to the existing `F:\Tools\RustToolchain` only when no environment `cargo` exists, and accepts `-UseEnvironmentRust` or `-RustRoot <path>`.
- None of these changes move `.NET` `bin/`/`obj/`, move Rust `target/`, rename release archives, or alter published NuGet package names.

## Protect by default

- Tracked source, generated protocol files, `src/LlrpCli.Tui/vendor/`, definitions, screenshots, docs, accepted evidence, and release scripts.
- All untracked source or user-created config, `tests/**/appsettings.local.json`, device settings snapshots, actual reader addresses/credentials, raw captures, local proprietary definitions, standards PDFs, and legacy references. Ignored does not mean disposable.
- IDE/tool state (`.vs/`, `.reasonix/`, etc.) unless the maintainer specifically requests removal. Keep tool-managed and user-specific files out of Git.
- MSIX certificates, private keys and credentials. Never publish raw sensitive logs, configurations or unauthorized documents. Follow the repository's reference redistribution rules.

## Cleanup procedure

1. Confirm device/worktree/root and branch; inspect `git status --short` and `git status --short --ignored`. Check tracked files and real directory contents, not just names. Identify other worktrees and active builds or running consoles.
2. Classify paths into reproducible build cache, release staging, evidence/config, or unknown. Inventory size and record exact candidate deletion paths. `git clean -ndX` is a preview of ignored paths, not a deletion whitelist.
3. Resolve unknown/untracked source and unique evidence with the maintainer. Back up hardware snapshots, private inputs and locally retained artifacts as required. Validate backup readability. Leave protected or ambiguous directories untouched.
4. Obtain explicit cleanup approval for the proposed paths. Use explicit root-relative allowlisted paths; verify canonical paths remain in the intended worktree, skip reparse points/symlinks or linked directories, and check no tracked files are included. Never use repository-wide `git clean -xfd`, broad `git clean -fdX`, or recursive wildcard deletion of all ignored files.
5. Stop only approved related build processes if needed. Delete only confirmed rebuildable files; report actual removed/skipped paths, reclaimed bytes, final Git status, and any evidence preserved. Rebuild only if requested or needed for verification.

Legacy `LlrpVirtualReader*` remnants and old `codex-*` folders require content inspection even when absent from the solution and untracked. Do not remove a whole old source directory merely because its name is obsolete.

## Git and release boundaries

- Root `.gitignore` covers .NET outputs and all `artifacts/`; the Rust project ignores its own `target/`. Keep existing source/reference exceptions. Review new ignore rules against `git ls-files`.
- Do not commit binary build outputs, raw machine configuration, credentials or local caches. Track only intentionally maintained source, permitted references and selected sanitized evidence.
- Keep public release tags, exact archive names, package layout, CI staging and consumer gates unchanged without maintainer review. A local cleanup is not a release or package republish.
- This policy introduces no cleanup script and performs no deletion. A future cleanup helper must default to preview, require explicit execution, and exclude protected paths.
