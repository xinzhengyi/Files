// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Data.Enums
{
	/// <summary>
	/// Represents the height mode of the status bar.
	/// </summary>
	public enum StatusBarHeightMode
	{
		/// <summary>
		/// Compact height (24px). Reduces vertical space for a denser layout.
		/// </summary>
		Compact,

		/// <summary>
		/// Normal height (32px). The default status bar height.
		/// </summary>
		Normal,

		/// <summary>
		/// Comfortable height (40px). Provides extra vertical padding for easier interaction.
		/// </summary>
		Comfortable,
	}
}
