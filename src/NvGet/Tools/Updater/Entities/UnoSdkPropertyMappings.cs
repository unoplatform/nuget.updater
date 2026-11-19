using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using NuGet.Packaging;
using NvGet.Helpers;

namespace NvGet.Tools.Updater.Entities
{
	/// <summary>
	/// Version property → package mappings read from the Uno.Sdk itself.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each group in the Uno.Sdk's <c>packages.json</c> names the MSBuild property that overrides its
	/// version (<c>"versionProperty": "UnoCSharpMarkupVersion"</c> on the CSharpMarkup group, added in
	/// unoplatform/uno#26611). A project that sets such a property gets a reference whose name-derived ID
	/// (<c>uno.csharp.markup</c>) doesn't exist on any feed; this table gives the package to look up
	/// instead (<c>Uno.WinUI.Markup</c>, the first package of the group). New Uno.Sdk properties are
	/// picked up without an updater change.
	/// </para>
	/// <para>
	/// Only groups whose packages are Uno packages (ID starting with <c>Uno.</c>) are kept: third-party
	/// groups (SkiaSharp, Microsoft.WindowsAppSDK, AndroidX…) follow the Uno.Sdk and are not floated by
	/// the canaries. Groups of an Uno.Sdk release ship together, so the first package stands for the group.
	/// </para>
	/// <para>
	/// The manifest comes from a package on the configured feeds, so its values are validated before
	/// use: a group whose property name or package ID is malformed is skipped.
	/// </para>
	/// <para>
	/// Older Uno.Sdk versions don't have the field: the table is then empty, and a property whose name
	/// matches no package is skipped unless <c>--updateProperties=</c> maps it.
	/// </para>
	/// </remarks>
	internal sealed class UnoSdkPropertyMappings
	{
		/// <summary>Package whose manifest is read. The public Uno.Sdk carries the same groups.</summary>
		internal const string SdkPackageId = "Uno.Sdk.Private";

		/// <summary>Location of the manifest inside the Uno.Sdk package.</summary>
		internal const string ManifestEntryPath = "targets/netstandard2.0/packages.json";

		/// <summary>Largest manifest read (the Uno.Sdk's is about 10 KB).</summary>
		internal const int MaxManifestBytes = 1024 * 1024;

		// An MSBuild property name. \z rather than $, which would also accept a trailing newline.
		private static readonly Regex PropertyNamePattern = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant);

		internal static UnoSdkPropertyMappings Empty { get; } = new UnoSdkPropertyMappings(new Dictionary<string, (string, string)>(), source: null, skippedGroups: 0);

		// Key: name-derived package ID of the property (uno.csharp.markup), case-insensitive.
		private readonly IReadOnlyDictionary<string, (string PackageId, string PropertyName)> _mappings;

		private UnoSdkPropertyMappings(IReadOnlyDictionary<string, (string, string)> mappings, string source, int skippedGroups, string unavailableReason = null)
		{
			_mappings = mappings;
			Source = source;
			SkippedGroups = skippedGroups;
			UnavailableReason = unavailableReason;
		}

		/// <summary>
		/// An empty table for a run that couldn't read the Uno.Sdk, keeping the reason for the run summary.
		/// </summary>
		internal static UnoSdkPropertyMappings Unavailable(string reason)
			=> new UnoSdkPropertyMappings(new Dictionary<string, (string, string)>(), source: null, skippedGroups: 0, unavailableReason: reason);

		/// <summary>Where the mappings come from, for logs (for example "Uno.Sdk.Private 7.1.0-dev.500").</summary>
		internal string Source { get; }

		/// <summary>Why the Uno.Sdk couldn't be read, or <c>null</c> when it was (see <see cref="Unavailable"/>).</summary>
		internal string UnavailableReason { get; }

		internal int Count => _mappings.Count;

		/// <summary>Uno groups that named a property but were skipped because a value is malformed.</summary>
		internal int SkippedGroups { get; }

		/// <summary>
		/// Looks up the package to use for a property-derived reference ID.
		/// </summary>
		/// <param name="derivedPackageId">The ID the property name produced (see <see cref="VersionPropertyNames.ToPackageId"/>).</param>
		internal bool TryGetPackageId(string derivedPackageId, out string packageId, out string propertyName)
		{
			if(derivedPackageId != null && _mappings.TryGetValue(derivedPackageId, out var mapping))
			{
				(packageId, propertyName) = mapping;
				return true;
			}

			packageId = null;
			propertyName = null;
			return false;
		}

		/// <summary>
		/// Builds the mappings from the contents of a Uno.Sdk <c>packages.json</c>.
		/// </summary>
		internal static UnoSdkPropertyMappings Parse(string packagesJson, string source)
		{
			var mappings = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
			var skippedGroups = 0;

			using var document = JsonDocument.Parse(packagesJson.TrimStart('\uFEFF'));

			foreach(var group in document.RootElement.EnumerateArray())
			{
				if(group.ValueKind != JsonValueKind.Object
					|| !group.TryGetProperty("versionProperty", out var propertyElement)
					|| propertyElement.ValueKind != JsonValueKind.String
					|| !group.TryGetProperty("packages", out var packagesElement)
					|| packagesElement.ValueKind != JsonValueKind.Array)
				{
					continue;
				}

				var propertyName = propertyElement.GetString();
				var packageId = packagesElement
					.EnumerateArray()
					.Where(p => p.ValueKind == JsonValueKind.String)
					.Select(p => p.GetString())
					.FirstOrDefault();

				if(string.IsNullOrWhiteSpace(propertyName)
					|| string.IsNullOrWhiteSpace(packageId)
					|| !packageId.StartsWith("Uno.", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				if(!PropertyNamePattern.IsMatch(propertyName) || !PackageIdValidator.IsValidPackageId(packageId))
				{
					skippedGroups++;
					continue;
				}

				// A property can drive several groups (MauiVersion); the first one wins.
				var derivedId = VersionPropertyNames.ToPackageId(propertyName);
				if(!mappings.ContainsKey(derivedId))
				{
					mappings[derivedId] = (packageId, propertyName);
				}
			}

			return new UnoSdkPropertyMappings(mappings, source, skippedGroups);
		}

		/// <summary>
		/// Reads the mappings from a downloaded Uno.Sdk package (.nupkg).
		/// </summary>
		/// <exception cref="InvalidDataException">The package has no manifest, or one larger than <see cref="MaxManifestBytes"/>.</exception>
		internal static UnoSdkPropertyMappings FromPackage(string nupkgPath, string source)
		{
			using var archive = ZipFile.OpenRead(nupkgPath);

			var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), ManifestEntryPath, StringComparison.OrdinalIgnoreCase));
			if(entry == null)
			{
				throw new InvalidDataException($"{source} has no {ManifestEntryPath}");
			}

			return Parse(ReadManifest(entry, source), source);
		}

		private static string ReadManifest(ZipArchiveEntry entry, string source)
		{
			var tooLarge = $"{ManifestEntryPath} in {source} is larger than {MaxManifestBytes} bytes";

			if(entry.Length > MaxManifestBytes)
			{
				throw new InvalidDataException(tooLarge);
			}

			// The size in the zip header is not trusted: stop reading once the limit is passed.
			using var entryStream = entry.Open();
			using var content = new MemoryStream();
			var chunk = new byte[81920];
			int read;
			while((read = entryStream.Read(chunk, 0, chunk.Length)) > 0)
			{
				if(content.Length + read > MaxManifestBytes)
				{
					throw new InvalidDataException(tooLarge);
				}

				content.Write(chunk, 0, read);
			}

			content.Position = 0;
			using var reader = new StreamReader(content);
			return reader.ReadToEnd();
		}
	}
}
