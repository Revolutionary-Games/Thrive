Testing
=======

This document explains how to run the Thrive automated tests. For
the quick version see the [setup
instructions](setup_instructions.md#running-tests). For how tests
should be written see the [style guide](style_guide.md#writing-tests).

Kinds of tests
--------------

Thrive has two kinds of automated tests:

- **Code-only tests** in `test/code_tests` (the `ThriveTest.csproj`
  project). These use [xUnit](https://xunit.net/) and don't need
  Godot, so they are fast to run.
- **Godot tests** in the `test/*.tests` folders (for example
  `test/microbe_stage.tests`). These are part of the main
  `Thrive.csproj` project and use
  [gdUnit4](https://github.com/godot-gdunit-labs/gdUnit4Net). They
  run inside a headless Godot process, so they can use Godot types,
  `SimulationParameters`, and the native libraries. These tests are
  not included in release exports of the game.

There are also benchmarks in `test/code_benchmarks`, but those are not
ran as part of the tests.

Prerequisites
-------------

The code-only tests only need the [C#
packages](setup_instructions.md#c-packages) to be restored.

The Godot tests additionally need:

- Godot .NET to be in `PATH` as `godot-mono` or `godot` (see [Godot
  .NET version](setup_instructions.md#godot-net-version)).
  `godot-mono` is preferred if both exist.
- The debug variants of the [native
  libraries](setup_instructions.md#native-libraries) to be
  installed. `dotnet run --project Scripts -- native Fetch Install`
  installs them.
- The Godot assets to be imported. Test detection can fail if they are
  not, so open the project in the Godot editor once after cloning or
  after pulling asset changes. Alternatively run:
  ```sh
  dotnet run --project Scripts -- godot-test-import
  ```
  This import command often has problems and gives up after 7
  minutes. If it doesn't work, opening the project in the Godot editor
  is the more reliable way to import the assets.

Running from the command line
-----------------------------

The easiest way to run the tests is with the Thrive scripts. To run
all tests:

```sh
dotnet run --project Scripts -- test
```

To only run one kind of test:

```sh
# Code-only tests
dotnet run --project Scripts -- test --godot false

# Godot tests
dotnet run --project Scripts -- test --godot true
```

gdUnit can sometimes fail randomly to detect the tests in the
project. If that happens, the run can be automatically retried with
`--godot-reruns 1` (CI does this).

When running the Godot tests, the script generates a `.runsettings`
file in the Thrive folder that points the gdUnit test adapter to the
found Godot executable (with the `GODOT_BIN` setting), and then runs
`dotnet test` with it. The file is ignored by git and is overwritten
each time the Godot tests are ran by the script.

### Running only some tests

The `--filter` option runs only the tests matching a [`dotnet test`
filter
expression](https://learn.microsoft.com/en-us/dotnet/core/testing/selective-unit-tests).
The filter is applied to both kinds of tests, and a filter that
matches no tests of one kind is not an error. For example:

```sh
# Run all tests in a class with "DifficultyTests" in its name (a code-only test)
dotnet run --project Scripts -- test --godot false --filter "FullyQualifiedName~DifficultyTests"

# Run all tests in a class with "MicrobeSpeciesTests" in its name (a Godot test)
dotnet run --project Scripts -- test --godot true --filter "FullyQualifiedName~MicrobeSpeciesTests"
```

Selecting the kind of tests with `--godot` is not required, but it
skips building and starting the other test project for nothing.

`FullyQualifiedName` works for both kinds of tests. Note that the
code-only tests have namespaces (for example
`ThriveTest.General.DifficultyTests`) while the Godot tests don't, so
`~` (contains) is easier to use than `=` (exact match). The Godot
tests also support `Class=` (for example `Class=MicrobeSpeciesTests`)
but the code-only tests don't, and with them it will just not find
any tests.

Running from an IDE
-------------------

The code-only tests work out of the box in any IDE that supports
xUnit tests, for example the unit test explorers of Rider, Visual
Studio, and Visual Studio Code (with C# Dev Kit).

For the Godot tests, the IDE needs to use the gdUnit4 test adapter
with a `.runsettings` file that tells it where Godot is. The simplest
way to get the file is to run the Godot tests once with the script as
explained above. If you prefer to make the file yourself, it needs
the following settings (and changing the Godot path to be correct):

```xml
<?xml version="1.0" encoding="utf-8"?>
<RunSettings>
    <RunConfiguration>
        <MaxCpuCount>1</MaxCpuCount>
        <TestAdaptersPaths>.</TestAdaptersPaths>
        <ResultsDirectory>./TestResults</ResultsDirectory>
        <TestSessionTimeout>600000</TestSessionTimeout>
        <TreatNoTestsAsError>false</TreatNoTestsAsError>
        <EnvironmentVariables>
            <GODOT_BIN>/path/to/godot-mono</GODOT_BIN>
        </EnvironmentVariables>
    </RunConfiguration>
    <GdUnit4>
        <Parameters>--headless</Parameters>
        <DisplayName>FullyQualifiedName</DisplayName>
        <CaptureStdOut>true</CaptureStdOut>
        <CompileProcessTimeout>300000</CompileProcessTimeout>
        <GodotConnectTimeout>30000</GodotConnectTimeout>
    </GdUnit4>
</RunSettings>
```

Note that `TreatNoTestsAsError` must be `false` as not all projects
in the Thrive solution have tests. Also only one test run can happen
at once (`MaxCpuCount` of 1).

Then configure your IDE to use that file:

- **Rider**: in the settings, enable VSTest adapter support under
  `Build, Execution, Deployment > Unit Testing > VSTest`, and select
  the `.runsettings` file under `Build, Execution, Deployment > Unit
  Testing > Test Runner`. Rider 2024.2 or newer is needed for
  debugging the tests.
- **Visual Studio**: in the `Test` menu, select `Configure Run
  Settings` and then select the `.runsettings` file as the solution
  wide run settings file.
- **Visual Studio Code**: install C# Dev Kit and add the following to
  `.vscode/settings.json`: `"dotnet.unitTests.runSettingsPath":
  "./.runsettings"`.

Restart the IDE after changing these settings if the tests are not
detected. For more details see the [gdUnit4 test adapter
documentation](https://godot-gdunit-labs.github.io/gdUnit4/latest/csharp_project_setup/vstest-adapter/).

Running from the Godot editor
-----------------------------

The gdUnit4 editor plugin is enabled in the Thrive project, so the
Godot tests can also be ran from inside the Godot editor. Build the C#
code first, then use the GdUnit panel to run all tests, or right-click
a test folder or file in the FileSystem panel and select to run the
tests in it. See the [gdUnit4
documentation](https://godot-gdunit-labs.github.io/gdUnit4/latest/first_steps/how-to-run-tests/)
for all the ways to run tests in the editor.

Troubleshooting
---------------

- If no Godot tests are found or they fail to start, first make sure
  the Godot assets are imported and the native libraries are
  installed. Then try running the tests again, as test detection can
  randomly fail. If the test discovery times out, you can try to
  increase `TestSessionTimeout` or `GodotConnectTimeout` in the
  `.runsettings` file when not running the tests through the script.
- If a `--filter` runs no tests, check that the filter property is
  supported by the kind of test being ran (see [Running only some
  tests](#running-only-some-tests)).
- If you have an old `gdunit4_testadapter` folder in the Thrive
  folder, it will make the tests fail. The test script automatically
  deletes it.
- gdUnit can write test reports into the `reports` folder. That
  folder is ignored by git and can be deleted.
