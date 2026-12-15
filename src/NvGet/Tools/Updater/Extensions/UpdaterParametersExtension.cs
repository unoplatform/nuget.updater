using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using NvGet.Contracts;
using NvGet.Entities;
using NvGet.Extensions;
using NvGet.Helpers;
using NvGet.Tools.Updater.Entities;
using Uno.Extensions;

namespace NvGet.Tools.Updater.Extensions
{
	public static class UpdaterParametersExtension
	{
		// What a run without the Uno.Sdk's mappings does, for the warnings that say why they are missing.
		private const string WithoutUnoSdkMappings = "Using the built-in list only.";

		// How long the Uno.Sdk.Private lookup and download may take before the run goes on with the built-in list only.
		private static readonly TimeSpan UnoSdkMappingsTimeout = TimeSpan.FromMinutes(5);

		internal static IEnumerable<string> GetSummary(this UpdaterParameters parameters)
		{
			yield return $"## Configuration";

			yield return $"- Targeting solution {MarkdownHelper.CodeBlock(parameters.SolutionRoot)}";

			var files = parameters.UpdateTarget == FileType.All
				? Enum
					.GetValues(typeof(FileType))
					.Cast<FileType>()
					.Select(t => t.GetDescription())
					.Trim()
				: new[] { parameters.UpdateTarget.GetDescription() };

			yield return $"- Updating files of type {MarkdownHelper.CodeBlocksEnumeration(files)}";

			if(parameters.Feeds?.Any() ?? false)
			{
				yield return $"- Fetching packages from {MarkdownHelper.CodeBlocksEnumeration(parameters.Feeds.Select(s => s.Url.OriginalString))}";
			}

			if(parameters.PackageAuthors.HasValue())
			{
				yield return $"- Limiting to public packages authored by {MarkdownHelper.Bold(parameters.PackageAuthors)}";
			}

			yield return $"- Using {MarkdownHelper.CodeBlocksEnumeration(parameters.TargetVersions)} versions {(parameters.Strict ? "(exact match)" : "")}";

			if(parameters.IsDowngradeAllowed)
			{
				yield return $"- Downgrading packages if a lower version is found";
			}

			if(parameters.PackagesToUpdate?.Any() ?? false)
			{
				yield return $"- Updating only {MarkdownHelper.CodeBlocksEnumeration(parameters.PackagesToUpdate)}";
			}

			// The summary file is what people read when a property stops moving, so a run that needed the
			// Uno.Sdk's mappings says where they came from, or why it had none. Other runs keep their summary.
			if(parameters.LoadedUnoSdkMappings is { } sdkMappings)
			{
				yield return $"- {DescribeUnoSdkMappings(sdkMappings)}";
			}
		}

		public static UpdaterParameters Validate(this UpdaterParameters parameters)
		{
			if(parameters.SolutionRoot.IsNullOrEmpty())
			{
				throw new InvalidOperationException("The solution root must be specified");
			}

			return parameters;
		}

		/// <summary>
		/// Gets the latest version for the given reference by looking up first in a list of known packages.
		/// Useful in the cases where refernces to multiple versions of the same packages are found.
		/// </summary>
		public static async Task<FeedVersion> GetLatestVersion(
			this UpdaterParameters parameters,
			CancellationToken ct,
			IEnumerable<UpdaterPackage> knownPackages,
			PackageReference reference
		)
		{
			var knownVersion = knownPackages.FirstOrDefault(p => p.PackageId == reference.Identity.Id)?.Version;

			if(knownVersion == null)
			{
				knownVersion = await parameters.GetLatestVersion(ct, reference);
			}

			return knownVersion;
		}

		public static async Task<FeedVersion> GetLatestVersion(
			this UpdaterParameters parameters,
			CancellationToken ct,
			PackageReference reference
		)
		{
			if(parameters.VersionOverrides.TryGetValue(reference.Identity.Id, out var manualVersion) && manualVersion.forceVersion)
			{
				PackageFeed.Logger.LogInformation($"Overriding version for {reference.Identity.Id}");
				return new FeedVersion(manualVersion.range.MinVersion);
			}

			var authors = GetAuthors(parameters);

			var result = await ResolveLatestVersion(parameters, ct, reference, authors, manualVersion);

			// Safety net: when the property-name-derived package ID is not the package the property
			// controls (uno.material is a stale UWP package, uno.csharp.markup is no package at all), also look up
			// the package it maps to and prefer it when it returns a newer version.
			//
			// Suspicion gate: only consider the fallback if the standard lookup looks broken — either it
			// returned nothing, or it returned a version *older* than the reference's current version
			// (a strong signal that the local file is tracking the modern variant via property indirection
			// while the heuristic-derived package ID is a frozen/legacy line). When the standard lookup
			// returns a newer version than the local reference, the heuristic-derived package is still
			// alive and we must not overwrite it with the fallback's version — that would write a version
			// that doesn't exist for the original package ID and break the restore.
			//
			// Users who need explicit, non-fallback property→package mappings should use --updateProperties=.
			//
			// Three sources, in this order (the first that maps the property wins):
			//  1. UnoSdkPropertyMappings: the property names the latest Uno.Sdk.Private publishes in its
			//     packages.json (uno.* IDs only), so properties added to the Uno.Sdk later resolve without an
			//     updater change.
			//  2. PropertyPackageMappings: the frozen built-in list, for what the Uno.Sdk table doesn't map
			//     (Uno.Sdk versions without the versionProperty field, legacy base packages).
			//  3. PropertyReaderMappings: the package the repository's own reference reads the property for
			//     (<PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" />), when
			//     exactly one package reads it.
			var standardIsSuspicious = result == null || reference.Identity.Version > result.Version;
			if(standardIsSuspicious && await FindPropertyMapping(parameters, ct, reference.Identity.Id) is { } mapping)
			{
				var fallbackResult = await ResolveFallbackVersion(parameters, ct, reference, mapping.PackageId, authors, manualVersion);

				// A forced override on the mapped package (IsOverride) is a pin: it applies even when it is older
				// than what the name-derived ID returned.
				if(fallbackResult != null && (result == null || fallbackResult.Version > result.Version || fallbackResult.IsOverride))
				{
					PackageFeed.Logger.LogInformation($"Applied property fallback mapping: {reference.Identity.Id} -> {mapping.PackageId} ({mapping.Reason} Source: {mapping.Source}.)");
					result = fallbackResult;
				}
			}

			return result;
		}

		/// <summary>
		/// Finds the package a property-derived reference ID stands for: the Uno.Sdk's table first, then the
		/// built-in list, then the package the repository's own reference reads the property for.
		/// </summary>
		private static async Task<(string PackageId, string Reason, string Source)?> FindPropertyMapping(
			UpdaterParameters parameters,
			CancellationToken ct,
			string referenceId)
		{
			// The Uno.Sdk only maps Uno properties: other unresolved references (application.display, a package
			// filtered out by --packageAuthor, Uno.ShowMeTheXAML included) must not download it. A property's ID
			// comes from VersionPropertyNames.ToPackageId, which lowercases it, while a package reference keeps
			// its casing: only an all-lowercase uno.* ID can be a property.
			if(IsUnoPropertyId(referenceId))
			{
				var sdkMappings = await parameters
					.GetUnoSdkMappings(() => LoadSharedUnoSdkMappings(parameters))
					.WaitAsync(ct);

				if(sdkMappings.TryGetPackageId(referenceId, out var sdkPackageId, out var propertyName))
				{
					return (sdkPackageId, $"{propertyName} controls {sdkPackageId}.", sdkMappings.Source);
				}
			}

			if(PropertyPackageMappings.TryGetFallbackMapping(ConvertPackageIdToPropertyFragment(referenceId), out var builtInPackageId, out var builtInReason))
			{
				return (builtInPackageId, builtInReason, "built-in list");
			}

			// Last: the package the repository's own reference reads the property for (Version="$(Name)"). It comes
			// after the two tables so that a property they map keeps its package; it only maps properties that would
			// otherwise be skipped. Like the Uno.Sdk table, it only applies to a property's ID, which is all
			// lowercase: a package reference (Uno.ShowMeTheXAML) keeps its casing.
			if(!referenceId.Any(char.IsUpper)
				&& parameters.PropertyReaders?.TryGetReaders(referenceId, out var readProperty, out var readerPackageIds) == true)
			{
				if(readerPackageIds.Count == 1)
				{
					return (readerPackageIds[0], $"{readProperty} is the version the {readerPackageIds[0]} reference reads.", "the repository's references");
				}

				// Several packages read the property: none of them can say alone which version it holds.
				PackageFeed.Logger.LogInformation($"No property mapping for {referenceId}: {readProperty} is the version of several references ({string.Join(", ", readerPackageIds)}).");
			}

			return null;
		}

		/// <summary>
		/// Whether a reference ID can come from an Uno version property: <c>uno.</c>-prefixed and all lowercase, as
		/// <see cref="VersionPropertyNames.ToPackageId"/> writes it. A package reference (<c>Uno.ShowMeTheXAML</c>)
		/// keeps the casing it is declared with.
		/// </summary>
		internal static bool IsUnoPropertyId(string referenceId)
			=> referenceId.StartsWith("uno.", StringComparison.Ordinal) && !referenceId.Any(char.IsUpper);

		/// <summary>
		/// Resolves the version of the package a property was mapped to. A version override set on that
		/// package ID (for example a pin on Uno.Extensions.Logging.OSLog) applies to the property too,
		/// unless the property's own derived ID already has one.
		/// </summary>
		private static async Task<FeedVersion> ResolveFallbackVersion(
			UpdaterParameters parameters,
			CancellationToken ct,
			PackageReference reference,
			string fallbackPackageId,
			string[] authors,
			(bool forceVersion, UpgradePolicy upgradePolicy, VersionRange range) manualVersion)
		{
			var hasOwnOverride = parameters.VersionOverrides.ContainsKey(reference.Identity.Id);
			if(!hasOwnOverride && parameters.VersionOverrides.TryGetValue(fallbackPackageId, out var fallbackOverride))
			{
				if(fallbackOverride.forceVersion)
				{
					PackageFeed.Logger.LogInformation($"Overriding version for {reference.Identity.Id} with the override of {fallbackPackageId}");
					return new FeedVersion(fallbackOverride.range.MinVersion);
				}

				manualVersion = fallbackOverride;
			}

			var fallbackReference = new PackageReference(
				new PackageIdentity(fallbackPackageId, reference.Identity.Version),
				reference.Files
			);

			return await ResolveLatestVersion(parameters, ct, fallbackReference, authors, manualVersion);
		}

		/// <summary>
		/// Loads the Uno.Sdk mappings for the whole run.
		/// </summary>
		/// <remarks>
		/// The load is shared by every reference of the run, so it runs on its own timeout rather than on the
		/// token of the reference that happened to start it: a cancelled caller must not leave a cancelled
		/// table behind for the rest of the run.
		/// </remarks>
		private static async Task<UnoSdkPropertyMappings> LoadSharedUnoSdkMappings(UpdaterParameters parameters)
		{
			using var timeout = new CancellationTokenSource(UnoSdkMappingsTimeout);
			return await LoadUnoSdkMappings(parameters, timeout.Token);
		}

		/// <summary>
		/// Reads the version property names published in the latest Uno.Sdk.Private on the configured feeds
		/// (or the version forced by an override on Uno.Sdk.Private). Never throws: any failure is logged as
		/// a warning and gives an empty table, so the run goes on with the built-in list only.
		/// </summary>
		/// <remarks>
		/// The package is trusted like every package the updater writes: it comes from the configured feeds.
		/// It is downloaded only from the feed that listed the chosen version, and the values read from it
		/// are validated (<see cref="UnoSdkPropertyMappings.Parse"/>).
		/// </remarks>
		internal static async Task<UnoSdkPropertyMappings> LoadUnoSdkMappings(UpdaterParameters parameters, CancellationToken ct)
		{
			var source = UnoSdkPropertyMappings.SdkPackageId;
			DirectoryInfo downloadFolder = null;

			try
			{
				var (sdkVersion, listedVersions, unlistedFeeds) = await FindUnoSdkVersion(parameters, ct);
				if(sdkVersion == null)
				{
					return UnoSdkMappingsUnavailable(DescribeMissingUnoSdk(parameters, listedVersions, unlistedFeeds));
				}

				var identity = new PackageIdentity(UnoSdkPropertyMappings.SdkPackageId, sdkVersion.Version);
				source = $"{identity.Id} {identity.Version.ToNormalizedString()}";

				// Only the feed that listed this version is trusted with the download: no fallback to the others.
				var feed = parameters.Feeds.First(f => f.Url == sdkVersion.FeedUri);

				downloadFolder = Directory.CreateTempSubdirectory("nvget-uno-sdk-");
				var package = await feed.DownloadPackage(ct, identity, downloadFolder.FullName);
				if(package?.Path == null || !File.Exists(package.Path))
				{
					return UnoSdkMappingsUnavailable($"could not download {source} from {feed.Url}");
				}

				var mappings = UnoSdkPropertyMappings.FromPackage(package.Path, source);

				if(mappings.SkippedGroups > 0)
				{
					PackageFeed.Logger.LogWarning($"Warning: Uno.Sdk property mappings: skipped {mappings.SkippedGroups} group(s) of {source} with a malformed property name or package ID.");
				}

				if(mappings.Count == 0)
				{
					WarnWithoutUnoSdkMappings(DescribeUnoSdkMappings(mappings));
				}
				else
				{
					PackageFeed.Logger.LogInformation(DescribeUnoSdkMappings(mappings));
				}

				return mappings;
			}
			catch(OperationCanceledException) when(ct.IsCancellationRequested)
			{
				return UnoSdkMappingsUnavailable($"reading {source} was cancelled or timed out");
			}
			catch(Exception ex)
			{
				// Catch-all on purpose: reading the Uno.Sdk must never fail the run. Its failures come from several
				// libraries (feed protocol, HTTP, zip, JSON), and any of them falls back to the built-in list.
				return UnoSdkMappingsUnavailable($"could not read {source} ({ex.GetBaseException().Message})");
			}
			finally
			{
				try
				{
					downloadFolder?.Delete(recursive: true);
				}
				catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
				{
					// Temporary folder; leaving it behind is harmless.
				}
			}
		}

		/// <summary>
		/// Picks the Uno.Sdk.Private version to read, with the feed that lists it. Also returns how many versions
		/// the feeds listed and which feeds failed to list it, for the reason given when none is picked.
		/// </summary>
		private static async Task<(FeedVersion Version, int ListedVersions, IReadOnlyCollection<Uri> UnlistedFeeds)> FindUnoSdkVersion(UpdaterParameters parameters, CancellationToken ct)
		{
			// Only names the package: the version is a placeholder.
			var sdkReference = new PackageReference(UnoSdkPropertyMappings.SdkPackageId, "0.0.0");
			var available = new List<FeedVersion>();
			var unlistedFeeds = new HashSet<Uri>();

			foreach(var feed in parameters.Feeds)
			{
				foreach(var author in GetAuthors(parameters))
				{
					// One failing feed must not hide the Uno.Sdk on the others.
					try
					{
						available.AddRange(await feed.GetPackageVersions(ct, sdkReference, author));
					}
					catch(Exception ex) when(!ct.IsCancellationRequested)
					{
						unlistedFeeds.Add(feed.Url);
						PackageFeed.Logger.LogWarning($"Warning: Uno.Sdk property mappings: could not list {UnoSdkPropertyMappings.SdkPackageId} on {feed.Url} ({NeutralizeLoggingCommands(ex.GetBaseException().Message)}).");
					}
				}
			}

			parameters.VersionOverrides.TryGetValue(UnoSdkPropertyMappings.SdkPackageId, out var sdkOverride);
			var listedVersions = available.Select(v => v.Version).Distinct().Count();

			// A forced version comes from no feed: read it from the first configured feed that lists it.
			// Otherwise, an upgrade policy is relative to the reference's version, a placeholder here, so Minor or
			// Patch would reject every version: only a version range on Uno.Sdk.Private applies.
			var version = sdkOverride.forceVersion
				? available.FirstOrDefault(v => v.Version.Equals(sdkOverride.range.MinVersion))
				: SelectLatestVersion(parameters, sdkReference, available, (false, UpgradePolicy.Major, sdkOverride.range));

			return (version, listedVersions, unlistedFeeds);
		}

		/// <summary>
		/// Why no Uno.Sdk.Private version was picked. It goes in the run summary and the pipeline warning, often
		/// the only lines people read, so it tells "not on the feeds" from "listed, but filtered out".
		/// </summary>
		private static string DescribeMissingUnoSdk(UpdaterParameters parameters, int listedVersions, IReadOnlyCollection<Uri> unlistedFeeds)
		{
			var sdkId = UnoSdkPropertyMappings.SdkPackageId;
			parameters.VersionOverrides.TryGetValue(sdkId, out var sdkOverride);

			var reason = sdkOverride.forceVersion
				? $"the forced {sdkId} {sdkOverride.range.MinVersion.ToNormalizedString()} is on none of the configured feeds"
				: listedVersions > 0
					? $"none of the {listedVersions} {sdkId} versions on the configured feeds matches the target versions ({string.Join(", ", parameters.TargetVersions)})"
						+ (sdkOverride.range is { } range && !range.Equals(VersionRange.All) ? $" and the version range {range}" : "")
					: $"no {sdkId} found on the configured feeds";

			return unlistedFeeds.Count > 0
				? $"{reason}; could not list it on {string.Join(", ", unlistedFeeds)}"
				: reason;
		}

		private static UnoSdkPropertyMappings UnoSdkMappingsUnavailable(string reason)
		{
			// The reason can hold a feed's or an exception's text, which is printed and goes in the summary file.
			var mappings = UnoSdkPropertyMappings.Unavailable(NeutralizeLoggingCommands(reason));
			WarnWithoutUnoSdkMappings(DescribeUnoSdkMappings(mappings));
			return mappings;
		}

		/// <summary>
		/// The line the run log and the run summary give for the Uno.Sdk mappings.
		/// </summary>
		private static string DescribeUnoSdkMappings(UnoSdkPropertyMappings mappings)
			=> mappings switch
			{
				{ UnavailableReason: { } reason } => $"Uno.Sdk property mappings unavailable: {reason}. {WithoutUnoSdkMappings}",
				{ Count: 0, Source: { } source, SkippedGroups: > 0 } => $"Uno.Sdk property mappings: 0 from {source} ({mappings.SkippedGroups} Uno group(s) skipped for a malformed property name or package ID). {WithoutUnoSdkMappings}",
				{ Count: 0, Source: { } source } => $"Uno.Sdk property mappings: 0 from {source} (no Uno group has a versionProperty). {WithoutUnoSdkMappings}",
				{ Count: 0 } => $"Uno.Sdk property mappings: none. {WithoutUnoSdkMappings}",
				_ => $"Uno.Sdk property mappings: {mappings.Count} from {mappings.Source}.",
			};

		/// <summary>
		/// Logs that the run goes on without the Uno.Sdk mappings.
		/// </summary>
		/// <remarks>
		/// The logger prints messages without their level, and the Azure DevOps task copies the tool's output as
		/// plain text: under Azure Pipelines the warning is also raised on the pipeline run, so a run that can only
		/// map the built-in list's properties doesn't look clean.
		/// </remarks>
		private static void WarnWithoutUnoSdkMappings(string message)
		{
			PackageFeed.Logger.LogWarning($"Warning: {message}");

			if(IsAzurePipelines())
			{
				// A logging command takes one line: an exception message can have several.
				PackageFeed.Logger.LogWarning($"##vso[task.logissue type=warning]{message.ReplaceLineEndings(" ")}");
			}
		}

		/// <summary>
		/// Breaks the Azure Pipelines logging commands (<c>##vso[</c>, <c>##[</c>) in text that comes from a feed or an
		/// exception. The agent runs a command found anywhere in an output line, so a feed's error message could
		/// otherwise set a pipeline variable: a run of <c>#</c> before <c>vso[</c> or <c>[</c> becomes a single one.
		/// </summary>
		internal static string NeutralizeLoggingCommands(string text)
			=> text == null ? null : LoggingCommand.Replace(text, "#");

		private static readonly Regex LoggingCommand = new Regex(@"#+(?=(?:vso)?\[)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		/// <summary>Whether the tool runs in an Azure Pipelines job, which sets <c>TF_BUILD</c> to <c>True</c>.</summary>
		internal static bool IsAzurePipelines()
			=> string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase);

		private static string[] GetAuthors(UpdaterParameters parameters)
			=> parameters.PackageAuthors?.Split(',') is { Length: > 0 } value
				? value
				: new string[] { null }; // Invoke GetPackageVersions with a null parameter

		private static async Task<FeedVersion> ResolveLatestVersion(
			UpdaterParameters parameters,
			CancellationToken ct,
			PackageReference reference,
			string[] authors,
			(bool forceVersion, UpgradePolicy upgradePolicy, VersionRange range) manualVersion)
		{
			var availableVersions = await Task.WhenAll(parameters
				.Feeds
				.SelectMany(f => authors.Select(author => f.GetPackageVersions(ct, reference, author)))
			);

			return SelectLatestVersion(parameters, reference, availableVersions.SelectMany(x => x), manualVersion);
		}

		private static FeedVersion SelectLatestVersion(
			UpdaterParameters parameters,
			PackageReference reference,
			IEnumerable<FeedVersion> availableVersions,
			(bool forceVersion, UpgradePolicy upgradePolicy, VersionRange range) manualVersion)
		{
			var versionsPerTarget = availableVersions
				.Where(v => manualVersion
					.range?.Satisfies(v.Version) ?? true)
				.Where(v => IsUpgradable(manualVersion.upgradePolicy, reference, v.Version))
				.OrderByDescending(v => v)
				.GroupBy(version => parameters
					.TargetVersions
					.FirstOrDefault(
						t => version.IsMatchingVersion(t, parameters.Strict)))
				.Where(g => g.Key.HasValue());

			return versionsPerTarget
				.Select(g => g.FirstOrDefault())
				.OrderByDescending(v => v.Version)
				.FirstOrDefault();
		}

		/// <summary>
		/// Best-effort title-casing of a dot-separated lowercase package ID into a property-name
		/// fragment, used as a lookup key against <c>PropertyPackageMappings.WellKnownMappings</c>.
		/// </summary>
		/// <remarks>
		/// This is NOT a true inverse of the property-name → package-id rule in
		/// <see cref="VersionPropertyNames.ToPackageId"/>: that rule lowercases everything, so the casing of
		/// the original name is lost (<c>UnoCSharpMarkupVersion</c> → <c>uno.csharp.markup</c> →
		/// <c>UnoCsharpMarkup</c>). Only the casing is lost, though: without its dots, the ID has the letters of
		/// the property name. The table compares keys case-insensitively, so it is keyed by the property names
		/// themselves (<c>UnoCSharpMarkup</c>) and every entry matches; <c>UnoWinUIVersion</c> and
		/// <c>UnoWinuiVersion</c> hit the same entry.
		/// </remarks>
		internal static string ConvertPackageIdToPropertyFragment(string packageId)
		{
			if(string.IsNullOrEmpty(packageId))
			{
				return packageId;
			}

			var parts = packageId.Split('.', StringSplitOptions.RemoveEmptyEntries);
			return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
		}

		private static bool IsUpgradable(
			UpgradePolicy upgradePolicy
			, PackageReference reference
			, NuGetVersion version)
		{
			if (upgradePolicy == UpgradePolicy.Major)
			{
				return true;
			}
			else if (upgradePolicy == UpgradePolicy.Minor)
			{
				return version.Version < new Version(reference.Identity.Version.Major + 1, 0, 0);
			}
			else if (upgradePolicy == UpgradePolicy.Patch)
			{
				return version.Version < new Version(reference.Identity.Version.Major, reference.Identity.Version.Minor + 1, 0);
			}
			else
			{
				throw new NotSupportedException($"Upgrade policy {upgradePolicy} is not supported");
			}
		}
	}
}
