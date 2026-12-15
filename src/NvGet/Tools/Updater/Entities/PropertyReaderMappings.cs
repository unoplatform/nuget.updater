using System;
using System.Collections.Generic;
using System.Linq;

namespace NvGet.Tools.Updater.Entities
{
	/// <summary>
	/// The package a repository's own references read each version property for.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A repository that keeps a version in a property says which package it is for where it reads it:
	/// <c>&lt;PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" /&gt;</c>.
	/// Its name-derived ID (<c>_.uno_.xaml.merge_.task_</c>) is no package, and neither the Uno.Sdk table nor the
	/// built-in list maps it; this table gives the package to look up instead.
	/// </para>
	/// <para>
	/// A reference ID finds its property the way the updater writes it back
	/// (<c>XmlDocumentExtensions.UpdatePackageReferences</c>): the ID without its dots, followed by
	/// <c>Version</c>, compared case-insensitively like MSBuild property names. So the table only ever gives a
	/// package for the property the update then writes.
	/// </para>
	/// <para>
	/// A property read by several packages (<c>Version="$(UnoVersion)"</c> on <c>Uno.WinUI</c> and
	/// <c>Uno.WinUI.Lottie</c>) keeps all of them, so the caller can tell it apart from a property read by one
	/// package and leave it alone.
	/// </para>
	/// </remarks>
	internal sealed class PropertyReaderMappings
	{
		private readonly Dictionary<string, (string PropertyName, string[] PackageIds)> _readersByProperty;

		private PropertyReaderMappings(Dictionary<string, (string PropertyName, string[] PackageIds)> readersByProperty)
		{
			_readersByProperty = readersByProperty;
		}

		/// <summary>
		/// A table with no property.
		/// </summary>
		public static PropertyReaderMappings Empty { get; } = Create(Array.Empty<(string, string)>());

		/// <summary>
		/// Gets the number of properties the table maps, to one package or several.
		/// </summary>
		public int Count => _readersByProperty.Count;

		/// <summary>
		/// Creates the table from the <c>(PropertyName, PackageId)</c> pairs found in the repository's files.
		/// </summary>
		/// <remarks>
		/// Only properties whose name ends with <c>Version</c> become references, so only those are kept, with the
		/// same test the scan uses.
		/// </remarks>
		public static PropertyReaderMappings Create(IEnumerable<(string PropertyName, string PackageId)> readers)
		{
			var readersByProperty = readers
				.Where(r => !string.IsNullOrEmpty(r.PropertyName) && !string.IsNullOrEmpty(r.PackageId))
				.Where(r => r.PropertyName.EndsWith("Version", StringComparison.OrdinalIgnoreCase))
				.GroupBy(r => r.PropertyName, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(
					g => g.Key,
					g => (
						PropertyName: g.Key,
						// Sorted, so the packages are listed the same way whatever order the files were read in.
						PackageIds: g
							.Select(r => r.PackageId)
							.Distinct(StringComparer.OrdinalIgnoreCase)
							.OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
							.ToArray()),
					StringComparer.OrdinalIgnoreCase);

			return new PropertyReaderMappings(readersByProperty);
		}

		/// <summary>
		/// Finds the packages that read the property a reference ID was derived from.
		/// </summary>
		/// <returns><c>true</c> when the repository reads that property for at least one package.</returns>
		public bool TryGetReaders(string referenceId, out string propertyName, out IReadOnlyList<string> packageIds)
		{
			if(!string.IsNullOrEmpty(referenceId)
				&& _readersByProperty.TryGetValue(referenceId.Replace(".", string.Empty) + "Version", out var readers))
			{
				propertyName = readers.PropertyName;
				packageIds = readers.PackageIds;
				return true;
			}

			propertyName = null;
			packageIds = Array.Empty<string>();
			return false;
		}
	}
}
