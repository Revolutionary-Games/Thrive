# Thrive

Thrive is an evolution simulation game. It uses Godot 4 and C# for presentation and gameplay,
ECS for most simulation, and native C++ for performance and the GDExtension.
`src/` groups code by stage. Shared code lives in `engine/`, `general/`, and `gui_common/`,
native C++ in `src/native/`, the GDExtension in `src/extension/`, and game definitions and balance
in `simulation_parameters/`. Large assets use Git LFS.

## Working in Thrive

`doc/` is the primary technical reference.
For implementation and review, follow all applicable routes. Read relevant passages once per task.
When reviewing changes or PRs, read and follow all [review rules](doc/review_rules.md) before assessing the diff.

When asked to create GitHub content, read [AI contribution rules](CONTRIBUTING.md#llm-and-other-ai-usage).

Keep edits focused. Follow nearby code and project conventions for assets and generated files.
Avoid unrelated formatting or refactoring, especially in generated files, imported Godot resources, and vendored dependencies.

- [Repository edits](doc/style_guide.md#git) — Never edit on `master`.
- [Source code](CONTRIBUTING.md#pull-requests) — Before editing, read relevant comments.
  Preserve them and update any made inaccurate by the change.
- [Code placement and stage ownership](doc/architecture.md#folder-structure)
- C# — [Introduction](doc/style_guide.md), [style](doc/style_guide.md#code-style-rules),
  [settings compatibility and project dictionary](doc/style_guide.md#other-recommended-approaches)
- [Non-code files](doc/style_guide.md#other-files)
- [Memory allocation](doc/style_guide.md#memory-allocation) in per-frame code, frequent callbacks, and native hot paths
- [Godot nodes, scenes, and resources](doc/style_guide.md#godot-usage) — Check existing Thrive patterns as the project extends Godot defaults.
  See [Learning Godot](doc/learning_godot.md) for unfamiliar workflows or editor behaviour.
- [GUI](doc/making_guis.md)
- [Input handling with Thrive’s custom system](doc/input_system.md)
- [Gameplay, simulation, and stage behaviour](doc/style_guide.md#gameplay-changes)
- [ECS and threaded simulation](doc/architecture.md#entity-component-system-ecs) — Keep components data-only
  and behaviour in systems or same-file helpers. Use `ThriveWorld.Create()`, declare system access and ordering,
  ensure thread safety, and use command buffers for structural changes during updates.
- [Serialization and saves](doc/saving_system.md), including [ECS persistence](doc/architecture.md#saving-and-loading).
  Preserve compatibility with older saves, using version changes and upgraders as needed.
- [Translations](doc/working_with_translations.md#how-the-translations-work) and [tools](doc/setup_instructions.md#localization-tools) —
  Use project localization APIs, re-extract keys when the set changes, and maintain `locale/en.po`.
- [Auto-Evo algorithms and tuning](doc/auto_evo.md)
- [Writing or changing tests](doc/style_guide.md#writing-tests).
- Check the [prerequisites](doc/testing.md#prerequisites) before running tests.
  Run `dotnet run --project Scripts -- test` for both suites. Add `--godot false` for code-only tests
  or `--godot true` for Godot tests. To narrow the run, add `--filter "FullyQualifiedName~ClassName"`.
- [Native C++](doc/architecture.md#native-code) and [C#/C++ interop](doc/architecture.md#c-interop-pinvoke).
  Follow `.clang-format` for C++.
- [Debug console commands](doc/debug_console.md)
- [Profiling workflows](doc/profiling.md)
- [Godot version changes](doc/updating_godot_version.md) and [required version](doc/setup_instructions.md#godot-net-version)
- C# builds, Godot tests and runs — [Godot .NET](doc/setup_instructions.md#godot-net-version), [C# compilation](doc/setup_instructions.md#compiling-c-code),
  [packages](doc/setup_instructions.md#c-packages). Code-only tests need only restored packages.
  Godot tests and runs also need [native libraries](doc/setup_instructions.md#native-libraries) and
  Godot .NET on `PATH` as `godot-mono` (preferred) or `godot`.
- [Format checks](doc/setup_instructions.md#running-the-format-checks) and [troubleshooting](doc/setup_instructions.md#additional-tips)
- When changing existing Godot assets’ import settings or adding C# dependencies, update
  [CI cache versions](CONTRIBUTING.md#continuous-integration-checks), including `writeTo`.
- [Binary assets](README.md#modellers-texture-and-gui-artists-and-sound-engineers) and [Git LFS](doc/setup_instructions.md#git-with-lfs)
- [Releases](doc/making_releases.md) and [exporting](doc/setup_instructions.md#exporting-the-game)

## Build and checks

To build the C# solution, run `dotnet build`.

For edits made in this task, run relevant checks and any applicable tests when the environment permits.
Report what ran and what could not. Checks cannot replace tests.

Before committing or handing off those edits, run `dotnet run --project Scripts -- check --diff-only` when possible.
A subset suffices if it covers the change. Append check names such as `files compile`.
The default pre-commit hook’s fixed subset cannot substitute for these checks.

`--diff-only` selects existing staged, unstaged, and untracked files, including prior changes.
Compilation still builds the solution. If no files qualify, report this run as skipped.
Use plain `dotnet run --project Scripts -- check` only on request or if unchanged files may break.

Checks and tests may write files. `rewrite` can edit C# and Godot can update generated files or create `.uid` files.
Inspect changes before cleanup, preserve existing work, and keep only task-related generated changes.
