using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NvGet.Entities;
using NvGet.Helpers;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using Uno.Extensions;

#if WINDOWS_UWP
using System.Text.RegularExpressions;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using XmlDocument = Windows.Data.Xml.Dom.XmlDocument;
using XmlElement = Windows.Data.Xml.Dom.XmlElement;
using XmlNode = Windows.Data.Xml.Dom.IXmlNode;
#else
using XmlDocument = System.Xml.XmlDocument;
using XmlElement = System.Xml.XmlElement;
using XmlNode = System.Xml.XmlNode;
#endif

namespace NvGet.Extensions
{
	public static class XmlDocumentExtensions
	{
		/// <summary>
		/// Retrieves the UpdateProperties that need updating from the given XmlDocument.
		/// </summary>
		/// <param name="document"></param>
		/// <returns>A Dictionary where the key is the id of a package and the value its version.</returns>
		public static PackageIdentity[] GetUpdateProperties(this XmlDocument document, ICollection<(string PropertyName, string PackageId)> updateProperties)
		{
			var references = new List<PackageIdentity>();

			foreach(var prop in updateProperties)
			{
				var docProp = document.SelectElements(prop.PropertyName).FirstOrDefault();
				if(docProp is null)
				{
					continue;
				}

				var docPropIdentity = CreatePackageIdentity(prop.PackageId, docProp.InnerText);
				if(docPropIdentity is not null)
				{
					references.Add(docPropIdentity);
				}
			}

			return references
				.Trim()
				.ToArray();
		}

		/// <summary>
		/// Retrieves the PackageReferences from the given XmlDocument. If a package is present multiple time, only the first version will be returned.
		/// </summary>
		/// <param name="document"></param>
		/// <returns>A Dictionary where the key is the id of a package and the value its version.</returns>
		public static PackageIdentity[] GetPackageReferences(this XmlDocument document)
			=> document.GetPackageReferences(Array.Empty<(string PropertyName, string PackageId)>());

		/// <summary>
		/// Retrieves the PackageReferences from the given XmlDocument, without a name-derived reference for the
		/// properties listed in <paramref name="updateProperties"/>.
		/// </summary>
		/// <param name="updateProperties">The <c>--updateProperties=</c> pairs: <see cref="GetUpdateProperties"/>
		/// reads these properties under their listed package, which is then the only one updating them.</param>
		internal static PackageIdentity[] GetPackageReferences(this XmlDocument document, ICollection<(string PropertyName, string PackageId)> updateProperties)
		{
			var references = new List<PackageIdentity>();

			var packageReferences = document.SelectElements("PackageReference");
			var dotnetCliReferences = document.SelectElements("DotNetCliToolReference");
			var packageVersionReferences = document.SelectElements("PackageVersion");

			foreach(var packageReference in packageReferences.Concat(dotnetCliReferences).Concat(packageVersionReferences))
			{
				var packageId = new[] { "Include", "Update", "Remove" }
					.Select(packageReference.GetAttribute)
					.FirstOrDefault(x => !string.IsNullOrEmpty(x));
				var packageVersion = packageReference.GetAttribute("Version");

				if(packageVersion.HasValue())
				{
					references.Add(CreatePackageIdentity(packageId, packageReference.GetAttribute("Version")));
				}
				else
				{
					var node = packageReference.SelectNode("Version");
					if(node != null)
					{
						references.Add(CreatePackageIdentity(packageId, node.InnerText));
					}
				}
			}

			// find all nodes inside a PropertyGroup node that for which the name is ending by Version,
			// except the --updateProperties= ones: they would otherwise be written twice, once for their listed
			// package and once for the name-derived ID, which the property mappings may resolve to another
			// package. Matched like GetUpdateProperties finds them (exact name).
			var propertyGroupVersionReferences = document
				.SelectElements("PropertyGroup")
				.SelectMany(pg => pg.SelectNodes("*").OfType<XmlElement>())
				.Where(e => e.LocalName.EndsWith("Version", StringComparison.OrdinalIgnoreCase))
				.Where(e => !updateProperties.Any(p => string.Equals(p.PropertyName, e.LocalName, StringComparison.Ordinal)));

			foreach(var versionProperty in propertyGroupVersionReferences)
			{
				var packageName = VersionPropertyNames.ToPackageId(versionProperty.LocalName);

				if(!string.IsNullOrWhiteSpace(packageName))
				{
					if(NuGetVersion.TryParse(versionProperty.InnerText, out var nugetVersion))
					{
						references.Add(CreatePackageIdentity(packageName, versionProperty.InnerText));
					}
				}
			}

			return references
				.Trim()
				.ToArray();
		}

		/// <summary>
		/// Finds the version properties the package references of the given XmlDocument read: a
		/// <c>PackageReference</c>, <c>PackageVersion</c> or <c>DotNetCliToolReference</c> whose whole version is
		/// <c>$(Name)</c>, as in <c>&lt;PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" /&gt;</c>.
		/// </summary>
		/// <returns>The property name and the package ID of each such reference.</returns>
		internal static (string PropertyName, string PackageId)[] GetVersionPropertyReaders(this XmlDocument document)
		{
			var readers = new List<(string PropertyName, string PackageId)>();

			var references = document.SelectElements("PackageReference")
				.Concat(document.SelectElements("DotNetCliToolReference"))
				.Concat(document.SelectElements("PackageVersion"));

			foreach(var reference in references)
			{
				// A Remove item reads no version.
				var packageId = new[] { "Include", "Update" }
					.Select(reference.GetAttribute)
					.FirstOrDefault(x => !string.IsNullOrEmpty(x))
					?.Trim();

				var version = reference.GetAttribute("Version");
				if(string.IsNullOrEmpty(version))
				{
					version = reference.SelectNode("Version")?.InnerText;
				}

				if(packageId is not null
					&& PlainPackageId.IsMatch(packageId)
					&& version is not null
					&& WholePropertyReference.Match(version.Trim()) is { Success: true } match)
				{
					readers.Add((match.Groups["name"].Value, packageId));
				}
			}

			return readers.ToArray();
		}

		// A version made of one property only. A range ([$(Name)]) or a composed value ($(Major).$(Minor)) doesn't
		// tell which version the property holds.
		private static readonly System.Text.RegularExpressions.Regex WholePropertyReference = new System.Text.RegularExpressions.Regex(
			@"^\$\((?<name>[A-Za-z_][A-Za-z0-9_\-]*)\)$",
			System.Text.RegularExpressions.RegexOptions.CultureInvariant);

		// One package ID, not a list (A;B), an item transform (@(Items)) or a property ($(Id)).
		private static readonly System.Text.RegularExpressions.Regex PlainPackageId = new System.Text.RegularExpressions.Regex(
			@"^[A-Za-z0-9_][A-Za-z0-9_.\-]*$",
			System.Text.RegularExpressions.RegexOptions.CultureInvariant);

		/// <summary>
		/// Retrieves the dependency elements from the given XmlDocument. If a package is present multiple time, only the first version will be returned.
		/// </summary>
		/// <param name="document"></param>
		/// <returns>A Dictionary where the key is the id of a package and the value its version.</returns>
		public static PackageIdentity[] GetDependencies(this XmlDocument document)
			=> document
				.SelectElements("dependency")
				.Select(e => CreatePackageIdentity(e.GetAttribute("id"), e.GetAttribute("version")))
				.Trim()
				.ToArray();

		private static PackageIdentity CreatePackageIdentity(string id, string version)
		{
			if(NuGetVersion.TryParse(version, out var parsedVersion))
			{
				return new PackageIdentity(id, parsedVersion);
			}

			return default;
		}

		/// <summary>
		/// Opens the XML files where package references were found.
		/// </summary>
		/// <param name="references"></param>
		/// <param name="ct"></param>
		/// <returns></returns>
		public static async Task<Dictionary<string, DocumentReference>> OpenFiles(
			this IEnumerable<PackageReference> references,
			CancellationToken ct
		)
		{
			var files = references
				.SelectMany(r => r.Files)
				.SelectMany(g => g.Value.Select(file => (fileType: g.Key, file: file)))
				.Distinct();

			var documents = new Dictionary<string, DocumentReference>();

			foreach(var file in files)
			{
				if(file.fileType == Contracts.FileType.GlobalJson)
				{
					documents.Add(file.file, new JsonDocumentReference(System.IO.File.ReadAllText(file.file)));
				}
				else
				{
					documents.Add(file.file, new XmlDocumentReference(await file.file.LoadDocument(ct)));
				}
			}

			return documents;
		}

		#region Utilities

		/// <summary>
		/// Loads an XmlDocument from the given path.
		/// </summary>
		/// <param name="path"></param>
		/// <param name="ct"></param>
		/// <returns></returns>
		public static async Task<XmlDocument> LoadDocument(this string path, CancellationToken ct)
		{
#if WINDOWS_UWP
			var file = await StorageFile
				.GetFileFromPathAsync(path)
				.AsTask(ct);

			var document = await XmlDocument
				.LoadFromFileAsync(file, new XmlLoadSettings { ElementContentWhiteSpace = true })
				.AsTask(ct);
#else
			var document = new XmlDocument()
			{
				PreserveWhitespace = true,
			};

			try
			{
				document.Load(path);
			}
			catch(Exception e)
			{
				throw new Exception($"Failed to parse file {path}", e);
			}
#endif

			return document;
		}

		/// <summary>
		/// Save the given XmlDocument at the given path.
		/// </summary>
		/// <param name="document"></param>
		/// <param name="ct"></param>
		/// <param name="path"></param>
		/// <returns></returns>
		public static async Task Save(this XmlDocument document, CancellationToken ct, string path)
		{
#if WINDOWS_UWP
			var xml = document.GetXml();

			xml = Regex.Replace(xml, @"(<\? ?xml)(?<declaration>.+)( ?\?>)", x => !x.Groups["declaration"].Value.Contains("encoding", StringComparison.OrdinalIgnoreCase)
				? x.Result("$1${declaration} encoding=\"utf-8\"$2") // restore encoding declaration that is stripped by `GetXml`
				: x.Value
			);
			xml = Regex.Replace(xml, "(\\?>)(<)", "$1\n$2"); // xml declaration should follow by a new line
			xml = Regex.Replace(xml, "([^ ])(/>)", "$1 $2"); // self-enclosing tag should end with a space

			await FileIO.WriteTextAsync(await StorageFile.GetFileFromPathAsync(path).AsTask(ct), xml);
#else
			document.Save(path);
#endif
		}

		/// <summary>
		/// Select the XmlElements matching the given element name in the XmlDocument.
		/// </summary>
		/// <param name="document"></param>
		/// <param name="elementName">Name of the XML tags to look for.</param>
		/// <param name="filter">Addtional xpath filter to apply.</param>
		/// <returns></returns>
		public static IEnumerable<XmlElement> SelectElements(this XmlDocument document, string elementName, string filter = null) => document
			.SelectNodes($"//*[local-name() = '{elementName}']{filter}") //Using local-name to avoid having to deal with namespaces
			.OfType<XmlElement>();

		/// <summary>
		/// Select the first child node with the given of an element.
		/// </summary>
		/// <param name="element"></param>
		/// <param name="name"></param>
		/// <returns></returns>
		public static XmlNode SelectNode(this XmlElement element, string name) => element
			.ChildNodes
			.OfType<XmlElement>()
			.FirstOrDefault(e => e.LocalName.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)); //LocalName is not a string in UWP
		#endregion
	}
}
