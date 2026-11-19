using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
		private const string WithoutUnoSdkMappings = "Unresolved uno.* properties are skipped unless --updateProperties= maps them.";

		// How long the Uno.Sdk.Private lookup and download may take before the run goes on without its mappings.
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

			// When the property-name-derived package ID is not the package the property controls (uno.themes is
			// a stale UWP package, uno.csharp.markup is no package at all), also look up the package the Uno.Sdk
			// maps the property to (UnoSdkPropertyMappings: the versionProperty field of the latest
			// Uno.Sdk.Private's packages.json, uno.* IDs only) and prefer it when it returns a newer version.
			// A property the Uno.Sdk doesn't map keeps the name-derived result (skipped when it found nothing).
			//
			// Suspicion gate: only consider the mapping if the standard lookup looks broken — either it
			// returned nothing, or it returned a version *older* than the reference's current version
			// (a strong signal that the local file is tracking the modern variant via property indirection
			// while the heuristic-derived package ID is a frozen/legacy line). When the standard lookup
			// returns a newer version than the local reference, the heuristic-derived package is still
			// alive and we must not overwrite it with the mapped package's version — that would write a version
			// that doesn't exist for the original package ID and break the restore.
			//
			// Any other property→package pair (a property the Uno.Sdk doesn't own) belongs in --updateProperties=.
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
		/// Finds the package a property-derived reference ID stands for in the Uno.Sdk's table, or <c>null</c>.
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
		/// a warning and gives an empty table, so the run goes on without the mappings.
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
				var sdkVersion = await FindUnoSdkVersion(parameters, ct);
				if(sdkVersion == null)
				{
					return UnoSdkMappingsUnavailable(parameters.VersionOverrides.TryGetValue(UnoSdkPropertyMappings.SdkPackageId, out var sdkOverride) && sdkOverride.forceVersion
						? $"the forced {UnoSdkPropertyMappings.SdkPackageId} {sdkOverride.range.MinVersion.ToNormalizedString()} is on none of the configured feeds"
						: $"no {UnoSdkPropertyMappings.SdkPackageId} found on the configured feeds");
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
				// libraries (feed protocol, HTTP, zip, JSON), and any of them leaves the run without the mappings.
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
		/// Picks the Uno.Sdk.Private version to read, with the feed that lists it.
		/// </summary>
		private static async Task<FeedVersion> FindUnoSdkVersion(UpdaterParameters parameters, CancellationToken ct)
		{
			// Only names the package: the version is a placeholder.
			var sdkReference = new PackageReference(UnoSdkPropertyMappings.SdkPackageId, "0.0.0");
			var available = new List<FeedVersion>();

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
						PackageFeed.Logger.LogWarning($"Warning: Uno.Sdk property mappings: could not list {UnoSdkPropertyMappings.SdkPackageId} on {feed.Url} ({ex.GetBaseException().Message}).");
					}
				}
			}

			parameters.VersionOverrides.TryGetValue(UnoSdkPropertyMappings.SdkPackageId, out var sdkOverride);

			if(sdkOverride.forceVersion)
			{
				// A forced version comes from no feed: read it from the first configured feed that lists it.
				return available.FirstOrDefault(v => v.Version.Equals(sdkOverride.range.MinVersion));
			}

			// An upgrade policy is relative to the reference's version, a placeholder here, so Minor or Patch
			// would reject every version: only a version range on Uno.Sdk.Private applies.
			return SelectLatestVersion(parameters, sdkReference, available, (false, UpgradePolicy.Major, sdkOverride.range));
		}

		private static UnoSdkPropertyMappings UnoSdkMappingsUnavailable(string reason)
		{
			var mappings = UnoSdkPropertyMappings.Unavailable(reason);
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
				{ Count: 0, Source: { } source } => $"Uno.Sdk property mappings: 0 from {source} (no Uno group has a versionProperty). {WithoutUnoSdkMappings}",
				{ Count: 0 } => $"Uno.Sdk property mappings: none. {WithoutUnoSdkMappings}",
				_ => $"Uno.Sdk property mappings: {mappings.Count} from {mappings.Source}.",
			};

		/// <summary>
		/// Logs that the run goes on without the Uno.Sdk mappings.
		/// </summary>
		/// <remarks>
		/// The logger prints messages without their level, and the Azure DevOps task copies the tool's output as
		/// plain text: under Azure Pipelines the warning is also raised on the pipeline run, so a run that skips
		/// Uno.Sdk properties doesn't look clean.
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
