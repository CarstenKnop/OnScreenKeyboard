# Third-party notices

The keyboard's own code, layouts, word lists and emoji names are covered by the [MIT licence](LICENSE).

## Shipped in the installer

The installer carries the .NET runtime and the Windows Desktop runtime (WPF), so that the PC does not need .NET installed.

- **.NET runtime, Windows Desktop runtime (WPF)**: Copyright (c) .NET Foundation and Contributors. MIT licence. Source: <https://github.com/dotnet/runtime>, <https://github.com/dotnet/wpf>. Microsoft's own notices for the runtime: <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT>.

## Used by Windows, not shipped

The keyboard draws its text, icons and emoji with fonts that come with Windows (Segoe UI Variable, Segoe Fluent Icons and Segoe UI Emoji). None of them is included in this repository or the installer.

## Used only to build and test

These are downloaded by `dotnet` when you build or run the tests, and are not part of the installed keyboard:

- **xUnit.net** (`xunit`, `xunit.runner.visualstudio`): Apache License 2.0.
- **Microsoft.NET.Test.Sdk**: MIT licence.
- **.NET Framework 4.8 reference assemblies** (to build setup, when the targeting pack is not installed): MIT licence.
