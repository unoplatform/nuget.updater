# Uno.Sdk Property Mappings

## Status
Implemented in 1.4.0. Tracking issue: [#45](https://github.com/unoplatform/nuget.updater/issues/45).

## Summary
Read the version property → package pairs from the Uno.Sdk itself, so a property the Uno.Sdk adds later is updated by the canaries without an updater change. The built-in list from [`property-package-fallback-mappings`](../property-package-fallback-mappings/spec.md) gains the Uno.Sdk properties that exist today, for runs where no Uno.Sdk with the pairs is available, and is frozen from then on.

## Motivation

The updater turns a version property into a package ID from its name (`UnoCSharpMarkupVersion` → `uno.csharp.markup`). For 11 Uno.Sdk properties that ID matches no package, so the updater logs `Skipping [uno.csharp.markup]: no dev or stable version found.` and the property never moves:

| Property | Name-derived ID | Package it controls |
|---|---|---|
| `UnoCSharpMarkupVersion` | `uno.csharp.markup` | `Uno.WinUI.Markup` (+ `Uno.Extensions.Markup.Generators`) |
| `UnoCoreLoggingSingletonVersion` | `uno.core.logging.singleton` | `Uno.Core.Extensions.Logging.Singleton` |
| `UnoFontsVersion` | `uno.fonts` | `Uno.Fonts.OpenSans` (+ `.Fluent`, `.Roboto`) |
| `UnoHotDesignVersion` | `uno.hot.design` | `Uno.UI.HotDesign` |
| `UnoHotTestingVersion` | `uno.hot.testing` | `Uno.HotTesting` (+ `Uno.HotTesting.Extensions`) |
| `UnoLoggingVersion` | `uno.logging` | `Uno.Extensions.Logging.OSLog` (+ `.WebAssembly.Console`) |
| `UnoMauiVersion` | `uno.maui` | `Uno.Maui.Embedding` (+ `.Handlers`) |
| `UnoReactorVersion` | `uno.reactor` | `Uno.Microsoft.UI.Reactor` |
| `UnoRetargetVersion` | `uno.retarget` | `Uno.WinUI.Retarget` |
| `UnoSettingsVersion` | `uno.settings` | `Uno.Settings.DevServer` |
| `UnoAppMcpVersion` | `uno.app.mcp` | `Uno.UI.App.Mcp` |

Pins the canaries left behind because of this: `UnoCSharpMarkupVersion` 6.3.19 in a private repository, 5.2.14 in the uno.extensions MauiEmbedding sample.

Adding names to the built-in list by hand doesn't keep up: the Uno.Sdk adds properties regularly, and each fix needs an updater release plus a `nugetUpdaterVersion` bump in every canary pipeline.

## Design

### Source of truth
The Uno.Sdk owns the pairing (`ImplicitPackagesResolver` in unoplatform/uno). [unoplatform/uno#26611](https://github.com/unoplatform/uno/pull/26611) writes it into each group of `packages.json`, with a CI check that keeps it in sync with the code:

```json
{ "group": "CSharpMarkup", "version": "7.0.1", "packages": [ "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators" ], "versionProperty": "UnoCSharpMarkupVersion" }
```

[unoplatform/uno.templates#2444](https://github.com/unoplatform/uno.templates/pull/2444) keeps the field in the public `Uno.Sdk`'s `packages.json`.

### Precedence
For a version property, the first of these that gives a package wins:

1. **`--updateProperties=`.** A property listed there is resolved only through the listed package: the updater doesn't create a name-derived reference for it, so nothing below applies and the property is written once.
2. **The name-derived ID**, when it returns a version at least as new as the property's (unchanged from 1.3).
3. Only when it returns nothing or an older version (the suspicion gate of `UpdaterParametersExtension.GetLatestVersion`):
   1. **The Uno.Sdk table** (`UnoSdkPropertyMappings`), for `uno.*` IDs only. A property maps to the first package of its group; groups of one Uno.Sdk release ship together.
   2. **The built-in list** (`PropertyPackageMappings`): the 3 legacy entries plus the 11 properties above, for what the Uno.Sdk table doesn't map. It is frozen: later Uno.Sdk properties come from the table.
   3. Otherwise the name-derived result stands (the property is skipped when it found nothing).

The mapped package's version is used when it is newer than what the name-derived ID returned, or when it is pinned (see below).

### Which Uno.Sdk is read
The latest `Uno.Sdk.Private` on the configured feeds that matches the run's target versions (`dev`, `stable`…), not the version the project uses:

- The same run moves `global.json` to that latest `Uno.Sdk.Private`, so its table describes the Uno.Sdk the project builds with after the run.
- The table only supplies package IDs. The ID behind a property doesn't differ between Uno.Sdk lines today, so the latest table serves every line, including projects on a line without the field.
- One download per run, whatever the number of projects or lines in the repository.

A forced override on `Uno.Sdk.Private` (`"UpdatedVersion": "7.0.29"`) reads that version instead, and a version range on it limits the choice. An `UpgradePolicy` on it is ignored: the lookup has no current version to apply it to.

The built-in list serves runs where that latest `Uno.Sdk.Private` has no `versionProperty` field yet (for example a canary whose channel has no Uno.Sdk with the field), and runs where it can't be read.

### When it is read
Once per run, the first time a reference whose ID starts with `uno.` fails the name lookup. Other unresolved references (`application.display`, packages removed by `--packageAuthor`) never download it. Every later reference of the run uses the same table; the load runs on its own 5-minute timeout, not on the token of the reference that started it, so a cancelled caller doesn't leave an empty table behind.

Only groups whose first package starts with `Uno.` are used: third-party groups (SkiaSharp, Microsoft.WindowsAppSDK, AndroidX, MAUI…) are not floated by the canaries, and with an empty `--packageAuthor` they would otherwise start moving.

### Trust
`Uno.Sdk.Private` is trusted like every package the updater writes into a repository: it comes from the feeds the run is configured with. Within that:

- It is downloaded only from the feed that listed the chosen version, with no fallback to the other feeds (a forced version, which no feed chose: from the first configured feed that lists it).
- It goes to a new temporary folder (`Directory.CreateTempSubdirectory`), deleted afterwards.
- A `packages.json` entry larger than 1 MB is rejected (the Uno.Sdk's is about 10 KB); the size in the zip header is not trusted, the read stops at the limit.
- A group whose package ID is not a valid NuGet ID or whose property name doesn't match `^[A-Za-z_][A-Za-z0-9_]*$` is skipped, with a warning.

A tampered table can at worst point a `uno.*` property at another `Uno.*` package of the same feeds.

### Logging
Reading the Uno.Sdk never fails the run. Every outcome is one line in the run log:

- `Uno.Sdk property mappings: 12 from Uno.Sdk.Private 7.1.0-dev.500.`
- `Warning: Uno.Sdk property mappings: 0 from Uno.Sdk.Private 7.0.29 (no Uno group has a versionProperty). Using the built-in list only.`
- `Warning: Uno.Sdk property mappings unavailable: <reason>. Using the built-in list only.`, where the reason names the package and the feed, with the base exception message (no package found, none of the listed versions matching the target versions or the range, feeds that could not list it, download failed, no `packages.json`, entry too large, broken JSON, timeout).
- `Warning: Uno.Sdk property mappings: 0 from Uno.Sdk.Private 7.1.0-dev.500 (2 Uno group(s) skipped for a malformed property name or package ID). Using the built-in list only.`

Text from a feed or an exception has its Azure Pipelines logging commands broken (`##vso[` becomes `#vso[`) before it is printed: the agent runs a command found anywhere in an output line.

A feed that fails to list `Uno.Sdk.Private` adds its own warning and doesn't stop the others. The logger prints messages without their level, hence the `Warning:` prefix. Each applied mapping names its source: `Applied property fallback mapping: uno.csharp.markup -> Uno.WinUI.Markup (UnoCSharpMarkupVersion controls Uno.WinUI.Markup. Source: Uno.Sdk.Private 7.1.0-dev.500.)` or `Source: built-in list.`

The same line goes in the run summary (`--outputFile=`, the canaries' `Canary.md`) when the run needed the mappings, as `- Uno.Sdk property mappings: …`; a run that never looked them up keeps its summary as before. In an Azure Pipelines job (`TF_BUILD` is `True`), the two warnings above are also raised on the pipeline run (`##vso[task.logissue type=warning]`): the Azure DevOps task copies the tool's output as plain text, so without it a run that can only map the built-in list's properties looks clean. The run still succeeds.

Only an all-lowercase `uno.*` ID can come from a version property (the name-derived ID is lowercased; a package reference keeps its casing), so an unresolved package reference such as `Uno.ShowMeTheXAML` doesn't download the Uno.Sdk.

### Version overrides on the mapped package
A version override set on the mapped package ID now applies to the property too when the mapping is consulted (the name-derived ID returns nothing or an older version), unless the property's own ID has one. A plain version in a version overrides file is an exact pin (forced), not a cap, and a pin applies even when it is older than what the name-derived ID returned.

Example: uno.extensions pins `Uno.Extensions.Logging.OSLog` at 1.7.0 (`{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }`) because its newest build (1.9.0-dev.2) is stale older work. A repository that sets `UnoLoggingVersion` gets the same pin from the same entry.

This also covers the 3 legacy rows (`UnoMaterial`, `UnoThemes`, `UnoExtensions`), a change from 1.3. The override must be on the package the property is mapped to in that run, so for these two properties it depends on whether the Uno.Sdk could be read. With an Uno.Sdk that has the field, its table wins: `UnoExtensionsVersion` maps to `Uno.Extensions.Authentication.WinUI` and `UnoThemesVersion` to `Uno.Material.WinUI` (the first package of their group), not to the built-in list's `Uno.Extensions.Core` and `Uno.Themes.WinUI`. Those packages ship in lockstep, so the version found is the same; only the package an override must name changes.

## Test plan
`src/NvGet.Tests/Tools/Updater/UnoSdkPropertyMappingsTests.cs`:
- each of the 11 properties, from the real property name through the name-derived ID to its package, through the built-in list and through the Uno.Sdk table (a fixture with the Uno groups of the real `packages.json`), the derived ID absent from the feed;
- `UnoThemesVersion` and `UnoExtensionsVersion`, whose derived IDs are stale packages, resolve through the Uno.Sdk table to the first package of their group (`Uno.Material.WinUI`, `Uno.Extensions.Authentication.WinUI`);
- parsing: Uno groups only, groups without the field, a byte-order mark, the first of two groups sharing a property, malformed values skipped;
- precedence: a property the built-in list doesn't know is resolved from the Uno.Sdk table; the table wins when the two disagree; the list still serves a property the table doesn't map; a property nobody maps is still skipped; a current name-derived package still wins;
- the name-derived ID: a dot before each capital that follows a non-capital (`UnoCSharpMarkupVersion` → `uno.csharp.markup`);
- no load for non-Uno references (an unknown property, author-filtered packages, `Uno.ShowMeTheXAML` included);
- the suspicion gate: an equal name-derived version wins; a mapped package older than the name-derived result doesn't replace it; nothing is found when neither package exists; a forced override on the property's own ID ends the lookup;
- overrides on the mapped package: pin, range, a pin older than the name-derived result, a legacy row, a pin on the group's first package for a stale derived ID, and the property's own override winning;
- loading: latest `Uno.Sdk.Private`, a forced override, a range, an upgrade policy ignored, never failing (no package, download error, broken JSON, no `packages.json`, oversized entry) with the warning lines, the package on the second feed only, no download from a feed that didn't list the version, a feed failing to list, one load per run, a cancelled first caller, the pipeline warning raised under Azure Pipelines only, the reason when versions are listed but none matches, when no feed could list it, and when every Uno group is malformed, and a feed's error text that can't run a pipeline command;
- the run summary: no line when no reference needed the mappings, the Uno.Sdk they came from, the reason they are unavailable.

`src/NvGet.Tests/Tools/Updater/NuGetUpdaterTests.cs`: a property listed in `--updateProperties=` is written by its listed package only; a property the Uno.Sdk table maps (`UnoCSharpMarkupVersion` → `Uno.WinUI.Markup`) is written, and the summary file names the Uno.Sdk.

Canary simulation: 1.3.1 and this build on every canary branch with its own pipeline arguments, against a feed holding a `Uno.Sdk.Private` with the field (see the PR).

Real feeds (2026-12-11): the 1.4 build on the `canaries/dev` branches of Uno.Themes, uno.toolkit.ui and Uno.Gallery, with their pipeline arguments and no local feed, read `Uno.Sdk.Private` 7.2.0-dev.164 from nuget.org and the dev feed (18 mappings, one per group led by an `Uno.*` package) and applied them (`UnoCSharpMarkupVersion`, `UnoCoreLoggingSingletonVersion`, `UnoThemesVersion` → `Uno.Material.WinUI`); each run summary names that Uno.Sdk. Uno.Gallery needed none.

## Rollout
1. Merge unoplatform/uno#26611, then unoplatform/uno.templates#2444 (both merged), then this.
2. Before any canary moves to the new updater: each canary that sets `UnoLoggingVersion` gets the version override `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }` (an exact pin). `UnoLoggingVersion` now resolves through `Uno.Extensions.Logging.OSLog`, whose newest build (1.9.0-dev.2) is stale older work.
3. Release 1.4.0 (`version.json` on `main` is `1.4-dev.{height}`). Nothing is removed and the Azure DevOps task inputs are unchanged, so the task stays `unoplatformCanaryUpdater@1` and `nugetUpdaterVersion` still defaults to `1.0.0`.
4. Canary pipelines: `nugetUpdaterVersion: '1.*'` instead of a fixed version (1.3.1 in December 2026), once per repository. `dotnet tool install --version "1.*"` installs the newest stable 1.x (checked: it installs 1.3.1 today), so later updater releases reach every canary without a pipeline change. The Uno.Sdk table only maps properties once the `Uno.Sdk.Private` a canary's target versions select has the field: a canary that targets `dev` reads 7.2.0-dev.140 or later; one limited to `stable` or to a feature tag uses the built-in list until a release with the field ships. In December 2026 every canary targets `dev`, except one on a feature tag whose properties don't need the table.
5. Rollback: nuget.org versions can't be replaced, so a 1.4.x release that writes wrong versions is unlisted and followed by a fixed 1.4.x, or the affected canaries pin 1.3.1 meanwhile.

## Not covered
- Properties that are not Uno.Sdk properties (`_Uno_XamlMerge_Task_Version` in Uno.Themes): fix the name in the repository, or use `--updateProperties=`.
- Packages whose nuspec author is their own ID (`Uno.ShowMeTheXAML`, `Uno.UITest.*`): skipped by the `--packageAuthor` filter, not by the name lookup.

## Future work
Raised in review, left for later:

- 2.0: remove the built-in list and its public API (`PropertyPackageMappings.TryGetFallbackMapping`), so the tool carries no Uno-specific pairs. It waits until each canary that relies on the list declares its pairs in `--updateProperties=` (for example `UnoMaterialVersion` → `Uno.Material.WinUI`, which is not an Uno.Sdk property).
- The Uno.Sdk table only applies to `uno.*` IDs: the `uno.` prefix is hardcoded. Dropping it would leave `.+Version` as the only match, which is too weak and likely to collide with unrelated properties, so removing the prefix needs another way to tell which properties the table may map. One direction: keep the property name on the reference where it is read, and key the table by the exact property names the Uno.Sdk declares; the prefix would then only decide when to download the Uno.Sdk.
- With `UnoExtensionsVersion` and `UnoThemesVersion`, the package an override must name depends on whether the Uno.Sdk could be read. Honoring an override on either source's package (or on any package of the group) would make pins independent of the feed.
- A property whose mapping isn't applied logs no line of its own (no mapping, or the mapped package has no newer version): only `Skipping [uno.x]` names the derived ID.
- Reasons drop the exception type, the run's cancellation token doesn't reach the shared load (it matters to library callers, not to the CLI), and the pipeline warning is raised from version resolution rather than from the logger.
- An ignore (`--ignore=`) on the mapped package doesn't stop its property: only the property's own derived ID is checked.
- An override applies to a property only when it names the package the property is mapped to, with that casing. Matching any package of the Uno.Sdk group would keep pins working if the Uno.Sdk reorders a group.
- The downloaded `Uno.Sdk.Private` package has no size limit (its `packages.json` entry has one).
- `--updateProperties=` read from a URL, rather than a file, is parsed into another shape and likely maps nothing; it also accepts `http://`. The Azure DevOps task passes a file.
