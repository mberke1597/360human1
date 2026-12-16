#if ANDROID
using Android.Views;
using Android.Views.Accessibility;
using AndroidX.Core.View;
using AndroidX.Core.View.Accessibility;
#endif

namespace Human360.Mobile.Controls;

/// <summary>
/// Android accessibility for <see cref="ChoiceTile"/>: role (radio button), checkable/checked state with a Turkish
/// state description, and a click action that runs the tile's command. Other platforms are not built (ADR-001).
/// </summary>
internal static class ChoiceTileAccessibility
{
	public const string SelectedText = "Seçili";
	public const string NotSelectedText = "Seçili değil";

	public static void Attach(ChoiceTile tile)
	{
#if ANDROID
		if (tile.Handler?.PlatformView is not Android.Views.View view) return;
		ViewCompat.SetAccessibilityDelegate(view, new TileDelegate(tile));
		view.ImportantForAccessibility = ImportantForAccessibility.Yes;
		AttachGroup(tile);
#endif
	}

	/// <summary>Removes the delegate from the platform view being replaced, so it does not keep the tile alive.</summary>
	public static void Detach(IElementHandler? oldHandler)
	{
#if ANDROID
		if (oldHandler?.PlatformView is Android.Views.View view) ViewCompat.SetAccessibilityDelegate(view, null);
#endif
	}

	/// <summary>Tells TalkBack the checked state changed, so the new state is spoken without moving focus.</summary>
	public static void NotifyStateChanged(ChoiceTile tile)
	{
#if ANDROID
		if (tile.Handler?.PlatformView is not Android.Views.View view) return;
		if (view.Context?.GetSystemService(Android.Content.Context.AccessibilityService) is not AccessibilityManager { IsEnabled: true }) return;

		// Content change type "state description": TalkBack speaks just the new state ("Seçili"), not the whole tile.
		// StateDescription needs API 30; older Android still gets the node info refresh on the next focus.
		if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
#pragma warning disable CA1422 // Obtain is deprecated from API 33, but still the only factory for all supported versions.
		var accessibilityEvent = AccessibilityEvent.Obtain(EventTypes.WindowContentChanged);
#pragma warning restore CA1422
		if (accessibilityEvent is null) return;
		accessibilityEvent.ContentChangeTypes = ContentChangeTypes.StateDescription;
		accessibilityEvent.SetSource(view);
		view.Parent?.RequestSendAccessibilityEvent(view, accessibilityEvent);
#endif
	}

#if ANDROID
	/// <summary>
	/// The tiles of one layout form a single-choice collection ("2 / 3"). Index and count are read from the parent's
	/// current children each time TalkBack asks, so a BindableLayout rebuild needs no bookkeeping.
	/// </summary>
	private static void AttachGroup(ChoiceTile tile)
	{
		if (tile.Parent is not Layout parent || parent.Handler?.PlatformView is not Android.Views.View groupView) return;
		if (ViewCompat.GetAccessibilityDelegate(groupView) is GroupDelegate) return;
		ViewCompat.SetAccessibilityDelegate(groupView, new GroupDelegate(parent));
	}

	private static int TileCount(Layout parent) => parent.Children.OfType<ChoiceTile>().Count();

	private sealed class GroupDelegate(Layout parent) : AccessibilityDelegateCompat
	{
		public override void OnInitializeAccessibilityNodeInfo(Android.Views.View? host, AccessibilityNodeInfoCompat? info)
		{
			base.OnInitializeAccessibilityNodeInfo(host, info);
			info?.SetCollectionInfo(AccessibilityNodeInfoCompat.CollectionInfoCompat.Obtain(
				1, TileCount(parent), false, AccessibilityNodeInfoCompat.CollectionInfoCompat.SelectionModeSingle));
		}
	}

	private sealed class TileDelegate(ChoiceTile tile) : AccessibilityDelegateCompat
	{
		public override void OnInitializeAccessibilityNodeInfo(Android.Views.View? host, AccessibilityNodeInfoCompat? info)
		{
			base.OnInitializeAccessibilityNodeInfo(host, info);
			if (info is null) return;

			info.ClassName = "android.widget.RadioButton";
			info.Checkable = true;
			info.Checked = tile.IsSelected ? 1 : 0; // AndroidX Core 1.1x: tri-state int (0 unchecked, 1 checked)
			info.Clickable = true;
			info.ScreenReaderFocusable = true;
			info.ContentDescription = tile.Text;
			info.StateDescription = tile.IsSelected ? SelectedText : NotSelectedText;
			info.AddAction(AccessibilityNodeInfoCompat.AccessibilityActionCompat.ActionClick);

			if (tile.Parent is Layout parent)
			{
				var tiles = parent.Children.OfType<ChoiceTile>().ToList();
				var index = tiles.IndexOf(tile);
				if (index >= 0)
				{
					info.SetCollectionItemInfo(AccessibilityNodeInfoCompat.CollectionItemInfoCompat.Obtain(
						0, 1, index, 1, false, tile.IsSelected));
				}
			}
		}

		public override bool PerformAccessibilityAction(Android.Views.View? host, int action, Android.OS.Bundle? args)
		{
			if (action == AccessibilityNodeInfoCompat.ActionClick)
			{
				tile.Activate();
				return true;
			}
			return base.PerformAccessibilityAction(host, action, args);
		}
	}
#endif
}
