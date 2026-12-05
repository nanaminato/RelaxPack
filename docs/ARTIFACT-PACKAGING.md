# RelaxPack artifact packaging design

[简体中文](zh-CN/ARTIFACT-PACKAGING.md)

RelaxPack packages one or more prebuilt Windows output directories into an installer for agents and CI. The upstream application owns its build, publish, and dependency restore.

## Distribution modes

- The default tools bundle includes a prebuilt CLI, optional Studio, and a Native AOT Bootstrapper for the matching architecture. The CLI requires .NET 11 Runtime, Studio requires .NET 11 Desktop Runtime, and building RelaxPack from source requires the SDK.
- Use `publish-tools.ps1 -SelfContained` to produce an optional tools bundle that includes the runtime. Both bundles use the same native Bootstrapper. Project configuration determines the application's runtime requirements in the generated Setup.
- Windows x64 and ARM64 CI publishes and verifies the framework-dependent tools bundle by default. A manual workflow run can also publish and verify the self-contained bundle. Initial acceptance uses Windows with the required runtime already configured.

## First phase

- Keep the existing JSON configuration, compiler, and installation transaction. Express multiple applications through source mappings and explicit shortcut, service, and launch settings.
- The CLI's `init` command creates a project from a directory. Use `--entry` to select an EXE in that directory and infer framework requirements from its adjacent runtimeconfig. Studio uses the same model when importing a folder and can explicitly import runtime requirements from an EXE. Inspection only reads the published artifacts.
- Remove source-project inspection, import, and publishing. Old CLI invocations return `USAGE` and migration guidance. Test scripts build fixtures before calling RelaxPack.
- `compile PROJECT OUTPUT` finds the Bootstrapper near the CLI or in the tools bundle's engine directory. `compile PROJECT ENGINE OUTPUT` still lets scripts pin an engine. The output path must be unused.
- Add machine-readable `capabilities` for discovering commands and configuration versions. Preserve existing JSON output shapes, diagnostics, and exit codes.

## Further acceptance

Extend multi-directory scanning and candidate application reporting, and complete the versioned contracts for configuration and command output. Use the deployment plan to describe installation side effects. Continue verifying silent install, upgrade, repair, and uninstall, and keep graphical setup available for users.

On Windows with the required .NET Runtime configured, extract the default tools bundle and verify `init`, `validate`, `plan`, `compile`, and package hashes with a plain-files directory, then exercise the silent lifecycle. Expand the matrix to self-contained WPF, .NET Framework, native EXEs, multiple applications, and Windows services. Compare SHA-256 values from two builds with fixed unsigned inputs and engine bytes. Verify signed artifacts separately. RelaxDesk maintains its verification recipes outside RelaxPack and separately verifies that the source export builds.
