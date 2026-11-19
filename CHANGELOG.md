# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [Unreleased] (2.0.0)

### Added
- Added tool allowing to display package dependencies
- Uno.Sdk property mappings: `uno.*` version properties the name lookup can't resolve (or resolves to an older version than the property's) are mapped through the `versionProperty` field the latest `Uno.Sdk.Private` on the feeds publishes in its `packages.json`, to the first package of the group. This covers every current Uno.Sdk property the name lookup can't resolve (`UnoCSharpMarkupVersion`, `UnoCoreLoggingSingletonVersion`, `UnoFontsVersion`, `UnoHotDesignVersion`, `UnoHotTestingVersion`, `UnoLoggingVersion`, `UnoMauiVersion`, `UnoReactorVersion`, `UnoRetargetVersion`, `UnoSettingsVersion`, `UnoAppMcpVersion`, and `UnoThemesVersion` → `Uno.Material.WinUI`, `UnoExtensionsVersion` → `Uno.Extensions.Authentication.WinUI`), and new Uno.Sdk properties are updated without an updater change. The run log and the run summary say how many mappings were read and from which Uno.Sdk, or why they couldn't be (`Warning:`, also raised as a pipeline warning in an Azure Pipelines job); without them, such a property is skipped. See `specs/uno-sdk-property-mappings/spec.md`.
### Changed
- Changed code structure to be able to share code between tools
- The Uno.Sdk properties 1.x skipped (listed above) are now updated to the latest version of the package they map to. Pin a mapped package whose newest build is not the one to use: `UnoLoggingVersion` maps to `Uno.Extensions.Logging.OSLog`, whose newest build (1.9.0-dev.2) is stale older work.
- A version override on the package the Uno.Sdk maps a version property to now applies to the property, unless the property's own ID has an override. A plain `UpdatedVersion` is an exact pin: `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }` sets `UnoLoggingVersion` to 1.7.0. The override must name the group's first package (`Uno.Extensions.Authentication.WinUI` for `UnoExtensionsVersion`, `Uno.Material.WinUI` for `UnoThemesVersion`). An existing pin on one of these packages now also pins its property.
- A property listed in `--updateProperties=` is only updated through its listed package; the updater no longer also updates it through the package ID derived from its name.
- Azure DevOps task: `nugetUpdaterVersion` defaults to `2.*` (the latest 2.x release) instead of `1.0.0`, and its help names the right package, `Uno.NuGet.Updater.Tool`.
### Fixed
- Fixed issue where the UWP implementation was not properly checking for files' existence.
### Removed
- **Breaking (2.0):** the built-in property-to-package list, which 1.3.x shipped with 3 rows (added in 1.3.1): `UnoMaterialVersion` → `Uno.Material.WinUI`, `UnoThemesVersion` → `Uno.Themes.WinUI`, `UnoExtensionsVersion` → `Uno.Extensions.Core`. Uno-specific pairs are no longer part of the tool: `UnoThemesVersion` and `UnoExtensionsVersion` are Uno.Sdk properties and now come from the Uno.Sdk mappings above (when the Uno.Sdk read has the field); any other pair goes in the `--updateProperties=` file (`useUpdateProperties` + `updatePropertiesFile` in the Azure DevOps task). To keep the 1.3.x behavior for `UnoMaterialVersion`, list it there:
  ```json
  [
    {
      "PropertyName": "UnoMaterialVersion",
      "PackageId": "Uno.Material.WinUI"
    }
  ]
  ```
  An unlisted property whose name-derived package is older (`uno.material` 5.x) is left as is, as before 1.3.1; with `--allowDowngrade` it is moved down to that older version.
- **Breaking (2.0):** the public `NvGet.Tools.Updater.Entities.PropertyPackageMappings` class and its `TryGetFallbackMapping` method.

The sections below are the history of nventive's NuGet.Updater, which this tool comes from. Their version numbers are not Uno.NuGet.Updater versions.

## Version 2.1 (nventive NuGet.Updater)

### Added
- Added NuGet.Downloader
- Added proper parsing of the versions read in the files

#### NuGet.Updater:
- Added option to do a dry run
- Added option to have a summary of the operations exectued, allowing to re-execute a specific run

### Changed
- Re-organized code to improve reusability
- Improved summary structure

### Fixed
- Fixed a double call of the method used to update the documents; this was causing the update to work but a wrong output.
- Fixed handling of multiple references of the same package in a nuspec file
- Fixed the author filter being used for private feeds

### Removed
- Removed the "IncludeNuGetOrg" parameter; the NuGet feed must be added to the feeds instead (PackageFeed.NuGetOrg).

## Version 1.0 (nventive NuGet.Updater)

### Added
- Added aliases for .Net Core application
- Added support for multiple target versions
- Added support for solution folders alongside sln files
- Added better error handling
- Added support for the "strict" parameter in the .Net Core app

### Changed
- Replaced package owner with package author
- Reworked internal logic of the updater: package list is now fetched from the files before being looked up online
- Updated sources handling to add support for any number of public or private package sources (it was previously limited to NuGet.org and any number of private package sources
- Set the current directory as the solution root if none is specified in the .Net Core application

### Removed
- Removed superfluous arguments
- Removed code used to update project.json files
