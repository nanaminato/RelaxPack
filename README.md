# RelaxPack

RelaxPack is a standalone Windows application packaging and installer project, originally developed within [RelaxDesk](https://github.com/nanaminato/RelaxDesk).

> **Status: repository scaffold only.** The implementation has **not** been migrated yet. The existing source of truth is [RelaxDesk `codex/relaxpack` → `tools/RelaxPack/`](https://github.com/nanaminato/RelaxDesk/tree/codex/relaxpack/tools/RelaxPack).

## Planned migration

Move the contents of `tools/RelaxPack/` into this repository root, preserving the project structure, tests, examples, schema, localization resources, and workflows. Keep RelaxDesk-specific installer recipes and integrations in RelaxDesk, rather than making RelaxPack depend on RelaxDesk.

The current codebase includes a CLI, native installer Bootstrapper, compiler/core libraries, .NET integration, Windows deployment, optional WPF Studio, localization resources, examples, and tests.

## After migration

On Windows, consult the migrated `README.md` and `AGENTS.md` for the definitive build and acceptance process. The existing source uses .NET SDK 11 and Windows native build tools.

This repository has not yet selected a software license.
