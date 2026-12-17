# Third-party notices

The keyboard's own code, layouts and emoji names are covered by the [MIT licence](LICENSE). The word lists are not: see below.

## Shipped in the installer

The installer carries the .NET runtime and the Windows Desktop runtime (WPF), so that the PC does not need .NET installed.

- **.NET runtime, Windows Desktop runtime (WPF)**: Copyright (c) .NET Foundation and Contributors. MIT licence. Source: <https://github.com/dotnet/runtime>, <https://github.com/dotnet/wpf>. Microsoft's own notices for the runtime: <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT>.

- **Word lists** (`Dictionaries\da.txt`, `en-GB.txt`, `en-US.txt`): [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Made from [FrequencyWords](https://github.com/hermitdave/FrequencyWords) by Hermit Dave (word counts of the [OpenSubtitles2018](http://opus.nlpl.eu/OpenSubtitles2018.php) corpus, CC BY-SA 4.0), the word forms of Den Danske Ordbog from [Det Danske Sprog- og Litteraturselskab](https://dsl.dk) ([DSL's terms](https://korpus.dsl.dk/resources/licences/dsl-open.html)), the English [SCOWL](https://wordlist.aspell.net) dictionaries by Kevin Atkinson, and this project's own lists. The full notices are in [Dictionaries/LICENSE.txt](src/OnScreenKeyboard.App/Dictionaries/LICENSE.txt), which is installed with the keyboard.

## Used by Windows, not shipped

The keyboard draws its text, icons and emoji with fonts that come with Windows (Segoe UI Variable, Segoe Fluent Icons and Segoe UI Emoji). None of them is included in this repository or the installer.

## Used only to build and test

These are downloaded by `dotnet` when you build or run the tests, and are not part of the installed keyboard:

- **xUnit.net** (`xunit`, `xunit.runner.visualstudio`): Apache License 2.0.
- **Microsoft.NET.Test.Sdk**: MIT licence.
- **.NET Framework 4.8 reference assemblies** (to build setup, when the targeting pack is not installed): MIT licence.
