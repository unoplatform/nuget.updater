using System;
using System.Text.RegularExpressions;
using Uno.Extensions;

namespace NvGet.Helpers
{
	/// <summary>
	/// Turns an MSBuild version property name into the package ID the updater looks up.
	/// </summary>
	internal static class VersionPropertyNames
	{
		/// <summary>
		/// Strips the trailing "Version" and splits before each capital that follows a non-capital,
		/// then lowercases: <c>UnoThemesVersion</c> → <c>uno.themes</c>,
		/// <c>UnoCSharpMarkupVersion</c> → <c>uno.csharp.markup</c>.
		/// </summary>
		/// <remarks>
		/// This is the name-based guess used for every <c>*Version</c> property found in a
		/// <c>PropertyGroup</c>. When the guessed package doesn't exist or is older than the property, the
		/// updater falls back to the Uno.Sdk's own manifest (<c>UnoSdkPropertyMappings</c>, keyed by the ID this
		/// method produces), then to <c>PropertyPackageMappings</c> (keyed by the property name without
		/// "Version", compared case-insensitively, which this ID matches once its dots are removed), then to the
		/// package the repository's own reference reads the property for (<c>PropertyReaderMappings</c>, found
		/// the same way).
		/// </remarks>
		internal static string ToPackageId(string versionPropertyName)
		{
			if(string.IsNullOrEmpty(versionPropertyName))
			{
				return versionPropertyName;
			}

			return WordBoundary.Replace(versionPropertyName.TrimEnd("Version"), ".").ToLowerInvariant();
		}

		// A capital letter that follows a non-capital: where a dot goes.
		private static readonly Regex WordBoundary = new Regex(@"(?<=\P{Lu})(?=\p{Lu})", RegexOptions.CultureInvariant);
	}
}
