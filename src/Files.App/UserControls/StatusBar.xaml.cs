// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT;

namespace Files.App.UserControls
{
	public sealed partial class StatusBar : UserControl
	{
		private const double SectionGapWidth = 8d;

		// Extra width required before expanding again, to avoid oscillation at the boundary
		private const double ExpandHysteresisWidth = 16d;

		// Ordered from fully expanded to fully collapsed
		private static readonly string[] _stateNames = ["NormalState", "CompactEncodingState", "CompactActionsState", "CompactState", "CompactIconsState", "MinimalState"];

		private int _currentStateRank;

		// Collapsed elements measure as zero, so the last visible widths are cached
		private double _lastInfoNaturalWidth;
		private double _lastActionsNaturalWidth;
		private double _lastStatusButtonWidth = 90d;
		private double _lastStatusIconWidth = 32d;
		private double _lastGitButtonWidth = 80d;
		private double _lastGitIconWidth = 32d;
		private double _lastEncodingWidth = 90d;
		private double _lastEncodingIconWidth = 32d;

		private bool _remeasureQueued;

		public ICommandManager Commands { get; } = Ioc.Default.GetRequiredService<ICommandManager>();

		public StatusBarViewModel? StatusBarViewModel
		{
			get => (StatusBarViewModel)GetValue(StatusBarViewModelProperty);
			set => SetValue(StatusBarViewModelProperty, value);
		}

		// Using a DependencyProperty as the backing store for StatusBarViewModel.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty StatusBarViewModelProperty =
			DependencyProperty.Register(nameof(StatusBarViewModel), typeof(StatusBarViewModel), typeof(StatusBar), new PropertyMetadata(null, OnViewModelChanged));

		public SelectedItemsPropertiesViewModel? SelectedItemsPropertiesViewModel
		{
			get => (SelectedItemsPropertiesViewModel)GetValue(SelectedItemsPropertiesViewModelProperty);
			set => SetValue(SelectedItemsPropertiesViewModelProperty, value);
		}

		public static readonly DependencyProperty SelectedItemsPropertiesViewModelProperty =
			DependencyProperty.Register(nameof(SelectedItemsPropertiesViewModel), typeof(SelectedItemsPropertiesViewModel), typeof(StatusBar), new PropertyMetadata(null, OnViewModelChanged));

		public bool ShowInfoText
		{
			get => (bool)GetValue(ShowInfoTextProperty);
			set => SetValue(ShowInfoTextProperty, value);
		}

		// Using a DependencyProperty as the backing store for HideInfoText.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty ShowInfoTextProperty =
			DependencyProperty.Register(nameof(ShowInfoText), typeof(bool), typeof(StatusBar), new PropertyMetadata(false));

		/// <summary>
		/// Gets the height of the status bar in pixels, derived from <see cref="StatusBarHeightMode"/>.
		/// </summary>
		public double StatusBarHeight
		{
			get => (double)GetValue(StatusBarHeightProperty);
			set => SetValue(StatusBarHeightProperty, value);
		}

		public static readonly DependencyProperty StatusBarHeightProperty =
			DependencyProperty.Register(nameof(StatusBarHeight), typeof(double), typeof(StatusBar), new PropertyMetadata(32d));

		/// <summary>
		/// Gets the height of status bar buttons in pixels, derived from <see cref="StatusBarHeightMode"/>.
		/// </summary>
		public double StatusBarButtonHeight
		{
			get => (double)GetValue(StatusBarButtonHeightProperty);
			set => SetValue(StatusBarButtonHeightProperty, value);
		}

		public static readonly DependencyProperty StatusBarButtonHeightProperty =
			DependencyProperty.Register(nameof(StatusBarButtonHeight), typeof(double), typeof(StatusBar), new PropertyMetadata(24d));

		/// <summary>
		/// Gets the height of status bar dividers in pixels, derived from <see cref="StatusBarHeightMode"/>.
		/// </summary>
		public double StatusBarDividerHeight
		{
			get => (double)GetValue(StatusBarDividerHeightProperty);
			set => SetValue(StatusBarDividerHeightProperty, value);
		}

		public static readonly DependencyProperty StatusBarDividerHeightProperty =
			DependencyProperty.Register(nameof(StatusBarDividerHeight), typeof(double), typeof(StatusBar), new PropertyMetadata(18d));

		private IUserSettingsService UserSettingsService { get; } = Ioc.Default.GetRequiredService<IUserSettingsService>();

		public StatusBar()
		{
			InitializeComponent();

			try
			{
				ApplyStatusBarHeightMode();
				UserSettingsService.AppearanceSettingsService.PropertyChanged += OnAppearanceSettingsChanged;
			}
			catch
			{
				// Settings may not be available during early initialization; use defaults
			}
		}

		private void OnAppearanceSettingsChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(IAppearanceSettingsService.StatusBarHeightMode))
				DispatcherQueue.TryEnqueue(ApplyStatusBarHeightMode);
		}

		private void ApplyStatusBarHeightMode()
		{
			var mode = UserSettingsService.AppearanceSettingsService.StatusBarHeightMode;
			(StatusBarHeight, StatusBarButtonHeight, StatusBarDividerHeight) = mode switch
			{
				StatusBarHeightMode.Compact => (24d, 20d, 14d),
				StatusBarHeightMode.Comfortable => (40d, 32d, 24d),
				_ => (32d, 24d, 18d),
			};
		}

		public Visibility ToVisibility(bool value)
			=> value ? Visibility.Visible : Visibility.Collapsed;

		public Visibility GetOpenRepoInIDEItemVisibility(bool showOpenInIDEButton, string? gitBranchDisplayName)
			=> ToVisibility(showOpenInIDEButton && gitBranchDisplayName is not null);

		public Visibility GetActionsAreaVisibility(bool showOpenInIDEButton, string? gitBranchDisplayName)
			=> ToVisibility(showOpenInIDEButton || gitBranchDisplayName is not null);

		public Visibility GetEncodingDividerVisibility(bool isZipEncodingSelectorVisible, bool showOpenInIDEButton, string? gitBranchDisplayName)
			=> ToVisibility(isZipEncodingSelectorVisible && (showOpenInIDEButton || gitBranchDisplayName is not null));

		private void Content_SizeChanged(object sender, SizeChangedEventArgs e)
			=> UpdateResponsiveState();

		private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var statusBar = (StatusBar)d;

			if (e.OldValue is INotifyPropertyChanged oldViewModel)
				oldViewModel.PropertyChanged -= statusBar.ViewModel_PropertyChanged;
			if (e.NewValue is INotifyPropertyChanged newViewModel)
				newViewModel.PropertyChanged += statusBar.ViewModel_PropertyChanged;

			statusBar.QueueRemeasure();
		}

		private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
			=> QueueRemeasure();

		private void QueueRemeasure()
		{
			if (_remeasureQueued)
				return;

			_remeasureQueued = true;

			// Deferred so bindings apply the changed content before measuring
			var enqueued = DispatcherQueue.TryEnqueue(() =>
			{
				_remeasureQueued = false;

				if (!IsLoaded)
					return;

				// UpdateLayout throws COMException when the pane hosting the bar is being
				// torn down; skipping leaves the bar in its previous, still-valid state
				SafetyExtensions.IgnoreExceptions(() =>
				{
					// Reveal everything to measure the new content, then re-decide;
					// no frame renders in between
					VisualStateManager.GoToState(this, _stateNames[0], false);
					UpdateLayout();
					UpdateResponsiveState();
				}, App.Logger);
			});

			// TryEnqueue returns false once the dispatcher shuts down at app close
			if (!enqueued)
				_remeasureQueued = false;
		}

		private void UpdateResponsiveState()
		{
			// The info panel's own size is clamped by its star column, so sum its children
			if (InfoTextPanel.Visibility == Visibility.Visible)
			{
				var visibleChildren = InfoTextPanel.Children.Where(child => child.Visibility == Visibility.Visible).ToList();
				_lastInfoNaturalWidth = visibleChildren.Sum(child => child.DesiredSize.Width) + InfoTextPanel.Spacing * Math.Max(0, visibleChildren.Count - 1);
			}

			if (StandardActions.Visibility == Visibility.Visible)
				_lastActionsNaturalWidth = StandardActions.DesiredSize.Width;
			if (StatusButton.Visibility == Visibility.Visible && StatusButton.DesiredSize.Width > 0)
			{
				if (StatusButtonLabel.Visibility == Visibility.Visible)
					_lastStatusButtonWidth = StatusButton.DesiredSize.Width;
				else
					_lastStatusIconWidth = StatusButton.DesiredSize.Width;
			}
			if (GitOverflowButton.Visibility == Visibility.Visible && GitOverflowButton.DesiredSize.Width > 0)
			{
				if (GitOverflowButtonLabel.Visibility == Visibility.Visible)
					_lastGitButtonWidth = GitOverflowButton.DesiredSize.Width;
				else
					_lastGitIconWidth = GitOverflowButton.DesiredSize.Width;
			}
			if (ZipEncodingSelector.Visibility == Visibility.Visible && ZipEncodingSelector.DesiredSize.Width > 0)
			{
				if (ZipEncodingLabel.Visibility == Visibility.Visible)
					_lastEncodingWidth = ZipEncodingSelector.DesiredSize.Width;
				else
					_lastEncodingIconWidth = ZipEncodingSelector.DesiredSize.Width;
			}

			var hasActions = GetActionsAreaVisibility(StatusBarViewModel?.ShowOpenInIDEButton ?? false, StatusBarViewModel?.GitBranchDisplayName) == Visibility.Visible;
			var hasEncoding = EncodingArea.Visibility == Visibility.Visible;
			var infoWidth = ShowInfoText ? _lastInfoNaturalWidth : 0d;
			var statusButtonWidth = ShowInfoText ? _lastStatusButtonWidth : 0d;
			var statusIconWidth = ShowInfoText ? _lastStatusIconWidth : 0d;
			var actionsWidth = hasActions ? _lastActionsNaturalWidth : 0d;
			var gitButtonWidth = hasActions ? _lastGitButtonWidth : 0d;
			var gitIconWidth = hasActions ? _lastGitIconWidth : 0d;
			var encodingWidth = hasEncoding ? _lastEncodingWidth : 0d;
			var encodingIconWidth = hasEncoding ? _lastEncodingIconWidth : 0d;

			// The widest state that fits wins; expanding also requires the hysteresis width
			double[] requiredWidths =
			[
				infoWidth + SectionGapWidth + actionsWidth + encodingWidth,
				infoWidth + SectionGapWidth + actionsWidth + encodingIconWidth,
				infoWidth + SectionGapWidth + gitButtonWidth + encodingIconWidth,
				statusButtonWidth + SectionGapWidth + gitButtonWidth + encodingIconWidth,
				statusIconWidth + SectionGapWidth + gitIconWidth + encodingIconWidth,
				0d,
			];

			var availableWidth = Math.Max(0d, ActualWidth - RootGrid.Padding.Left - RootGrid.Padding.Right);
			var targetRank = Enumerable.Range(0, requiredWidths.Length).First(rank =>
				requiredWidths[rank] + (rank < _currentStateRank ? ExpandHysteresisWidth : 0d) <= availableWidth);

			_currentStateRank = targetRank;
			VisualStateManager.GoToState(this, _stateNames[targetRank], false);
		}

		private void GitBranchCompact_Click(object sender, RoutedEventArgs e)
		{
			ActionsOverflowFlyout.Hide();

			// ShowAt throws ArgumentException when a queued remeasure expanded the bar and
			// removed the anchor from the tree between the click and this handler
			SafetyExtensions.IgnoreExceptions(() => BranchesFlyout.ShowAt(GitOverflowButton), App.Logger);
		}

		private void GitNetworkActionsCompact_Click(object sender, RoutedEventArgs e)
		{
			ActionsOverflowFlyout.Hide();

			// Same anchor-removed ArgumentException risk as in GitBranchCompact_Click
			SafetyExtensions.IgnoreExceptions(() => GitNetworkActions?.Flyout?.ShowAt(GitOverflowButton), App.Logger);
		}

		private async void BranchesFlyout_Opening(object _, object e)
		{
			if (StatusBarViewModel is null)
				return;

			StatusBarViewModel.IsBranchesFlyoutExpanded = true;
			StatusBarViewModel.ShowLocals = true;
			await StatusBarViewModel.LoadBranches();
			StatusBarViewModel.SelectedBranchIndex = StatusBarViewModel.ACTIVE_BRANCH_INDEX;
		}

		private async void ZipEncodingFlyout_Opening(object _, object e)
		{
			if (StatusBarViewModel is null)
				return;

			await StatusBarViewModel.UpdateZipEncodingStateAsync();
			if (StatusBarViewModel.SelectedZipEncoding is not null)
				ZipEncodingList.SelectedItem = StatusBarViewModel.SelectedZipEncoding;
		}

		private void BranchesList_ItemClick(object sender, ItemClickEventArgs e)
		{
			BranchesFlyout.Hide();
		}

		private void ZipEncodingList_ItemClick(object sender, ItemClickEventArgs e)
		{
			ZipEncodingFlyout.Hide();
		}

		private void BranchesFlyout_Closing(object _, object e)
		{
			if (StatusBarViewModel is null)
				return;

			StatusBarViewModel.IsBranchesFlyoutExpanded = false;
		}

		[DynamicWindowsRuntimeCast(typeof(Button))]
		private async void DeleteBranch_Click(object sender, RoutedEventArgs e)
		{
			if (StatusBarViewModel is null)
				return;

			BranchesFlyout.Hide();
			await StatusBarViewModel.ExecuteDeleteBranch(((BranchItem)((Button)sender).DataContext).Name);
		}
	}
}
