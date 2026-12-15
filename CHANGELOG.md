# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Added tool allowing to display package dependencies
- Built-in property-to-package fallback mappings for Uno legacy base packages (`UnoMaterial` → `Uno.Material.WinUI`, `UnoThemes` → `Uno.Themes.WinUI`, `UnoExtensions` → `Uno.Extensions.Core`). The fallback is gated by a suspicion check (only fires when the standard lookup returns nothing or a version older than the local reference), keeping behavior safe for direct references to legacy IDs. See `specs/property-package-fallback-mappings/spec.md`.
- Uno.Sdk property mappings: `uno.*` version properties the name lookup can't resolve are mapped through the `versionProperty` field the latest `Uno.Sdk.Private` on the feeds publishes in its `packages.json`, so new Uno.Sdk properties are updated without an updater change. This table wins over the built-in list, which now also covers the current Uno.Sdk properties (`UnoCSharpMarkupVersion`, `UnoCoreLoggingSingletonVersion`, `UnoFontsVersion`, `UnoHotDesignVersion`, `UnoHotTestingVersion`, `UnoLoggingVersion`, `UnoMauiVersion`, `UnoReactorVersion`, `UnoRetargetVersion`, `UnoSettingsVersion`, `UnoAppMcpVersion`) for runs without an Uno.Sdk that has the field, and is frozen. The run log and the run summary say how many mappings were read and from which Uno.Sdk, or why they couldn't be (`Warning:`, also raised as a pipeline warning in an Azure Pipelines job). See `specs/uno-sdk-property-mappings/spec.md`.
- Property reader mappings: a version property that no earlier step maps is updated through the package the repository's own reference reads it for, when exactly one package reads it (`<PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" />`). It comes after the Uno.Sdk table and the built-in list, so properties they map are unchanged; the reference keeps reading the property. See `specs/property-reader-mappings/spec.md`.
### Changed
- Changed code structure to be able to share code between tools
- A version override on the package a version property is mapped to (built-in list or Uno.Sdk table) now applies to the property when the property is resolved through that package (its name-derived package is missing or older than the property), unless the property's own ID has an override. A plain `UpdatedVersion` is an exact pin. This also covers the 3 legacy rows. The override must be on the package the property is mapped to in that run: when the Uno.Sdk table is read, `UnoExtensionsVersion` maps to `Uno.Extensions.Authentication.WinUI` and `UnoThemesVersion` to `Uno.Material.WinUI` (the first package of their group); when it can't be read, to the built-in list's `Uno.Extensions.Core` and `Uno.Themes.WinUI`.
- Uno.Sdk properties 1.3 skipped are now updated, to the latest version of the package they map to. Before moving to 1.4, pin a mapped package whose newest build is not the one to use: `UnoLoggingVersion` maps to `Uno.Extensions.Logging.OSLog`, whose newest build (1.9.0-dev.2) is stale older work, so add `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }` to the version overrides file.
- A property listed in `--updateProperties=` is only updated through its listed package; the updater no longer also updates it through the package ID derived from its name. When the listed package can't be resolved (for example, filtered out by `--packageAuthor`), the property is left as is.
- Azure DevOps task: the `nugetUpdaterVersion` help names the right package, `Uno.NuGet.Updater.Tool`, and says a floating version such as `1.*` installs the latest 1.x release. The default stays `1.0.0`.
### Fixed
- Fixed issue where the UWP implementation was not properly checking for files' existence.
### Removed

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
