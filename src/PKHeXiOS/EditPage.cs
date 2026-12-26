using PKHeX.Core;
#if IOS
using Foundation;
using ObjCRuntime;
using UIKit;
#endif

namespace PKHeXiOS;

/// <summary>
/// Pokémon editor with desktop-PKHeX-style tabs (v0.3.0):
/// 主界面 / 相遇 / 数值 / 招式 / 体貌 / 初训家·杂项.
/// 体貌 carries 来源标记/体型/奖章/证章/回忆/华丽大赛 like the desktop
/// Cosmetic tab; 初训家·杂项 carries OT/HT/HOME/加密常数.
/// Edits a clone; 取消 discards, save button writes via callback.
/// </summary>
public sealed class EditPage : ContentPage
{
	// Not readonly: 一键自动合法 may swap in a regenerated PKM.
	private PKM _pk;
	private readonly Func<PKM, Task<bool>> _onSave;
	private readonly bool _isParty;
	private SlotRef? _slot;
	private readonly Action<SlotRef>? _onSlotChanged;
	private HorizontalStackLayout? _headerRow;
	private readonly VerticalStackLayout _content = new() { Spacing = 10, Padding = new Thickness(16, 8, 16, 16) };
	private readonly HorizontalStackLayout _tabBar = new() { Spacing = 8, Padding = new Thickness(16, 8) };
	private readonly Label _headerName;
	private readonly Label _headerSub;
	private Image _headerSprite;
	private readonly Grid _headerGrid = new() { InputTransparent = true };
	private readonly ScrollView _scroll;
	private readonly AbsoluteLayout _overlay;
	private Action? _overlayOnClose;
	private int _tab;
	private readonly List<TapButton> _tabChips = [];
	private int _legalityGeneration;
	private int _memoryTab;
	// 王冠训练 expanded state lives outside the rebuilt content: toggling
	// IsVisible on a stack inside the ScrollView left the section
	// overlapping the buttons below (and switch toggles rebuild the tab).
	private bool _hyperExpanded;
	private string? _legalizeNote;

	// Uniform large header sprite for every species/form (incl.
	// Eternal Floette 670-5 and its shiny variant 670-5s).
	private const double HeaderSpriteSize = 88;
	private static readonly string[] TabNames = ["主界面", "相遇", "数值", "招式", "体貌", "初训家·杂项"];
	private static readonly string[] StatNames = ["HP", "攻击", "防御", "特攻", "特防", "速度"];

	public EditPage(PKM pk, string saveLabel, Func<PKM, Task<bool>> onSave, bool isParty = false,
		SlotRef? slot = null, Action<SlotRef>? onSlotChanged = null)
	{
		_pk = pk.Clone();
		_onSave = onSave;
		_isParty = isParty;
		_slot = slot;
		_onSlotChanged = onSlotChanged;
		Title = Names.Species(_pk.Species);
		Ui.ApplyPageTheme(this);

		_headerSprite = Ui.PokemonSprite(_pk.Species, _pk.IsShiny, HeaderSpriteSize, _pk.Form);
		_headerSprite.WidthRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		_headerSprite.HeightRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		_headerSprite.Aspect = Aspect.AspectFit;
		_headerSprite.VerticalOptions = LayoutOptions.Center;
		_headerName = Ui.Label("", 22, bold: true);
		_headerSub = Ui.Label("", 13, color: Ui.Sub);
		var headerTexts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		headerTexts.Add(_headerName);
		headerTexts.Add(_headerSub);
		var headerRow = new HorizontalStackLayout { Spacing = 12 };
		_headerRow = headerRow;
		// Children must not swallow the card swipe (native recognizer
		// sits on the card itself).
		_headerSprite.InputTransparent = true;
		headerTexts.InputTransparent = true;
		// Header badges sync with the box (v0.3.18): shiny star/square
		// top-left, alpha/dynamax/tera top-right, held item (HD icon)
		// bottom-right, illegal warning bottom-left.
		_headerGrid.WidthRequest = HeaderSpriteSize;
		_headerGrid.HeightRequest = HeaderSpriteSize;
		_headerGrid.VerticalOptions = LayoutOptions.Center;
		_headerSprite.HorizontalOptions = LayoutOptions.Center;
		_headerSprite.VerticalOptions = LayoutOptions.Center;
		_headerGrid.Add(_headerSprite);
		BadgeIcons.AddBadges(_headerGrid, _pk, _isParty,
			BadgeIcons.SizeFor(HeaderSpriteSize));
		headerRow.Add(_headerGrid);
		headerRow.Add(headerTexts);
		var header = Ui.CardView(headerRow, 12);
		header.Margin = new Thickness(16, 12, 16, 0);
		AttachCardSwipe(header);

		var cancel = Ui.Button("取消");
		cancel.Clicked += async (_, _) => await Navigation.PopAsync();
		var save = Ui.Button(saveLabel, primary: true);
		save.Clicked += async (_, _) =>
		{
			try
			{
				_pk.ResetPartyStats();
				_pk.RefreshChecksum();
				if (await _onSave(_pk))
					await Navigation.PopAsync();
			}
			catch (Exception ex)
			{
				await DisplayAlert("保存失败", ex.Message, "好");
			}
		};
		var bottom = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 10,
			Padding = new Thickness(16, 8, 16, 20),
		};
		bottom.Add(cancel, 0, 0);
		bottom.Add(save, 1, 0);

		var root = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Star),
				new RowDefinition(GridLength.Auto),
			},
		};
		_scroll = new ScrollView { Content = _content };
		root.Add(header, 0, 0);
		root.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _tabBar }, 0, 1);
		root.Add(_scroll, 0, 2);
		root.Add(bottom, 0, 3);

		// Floating overlay layer (PP dropdown / 证章 checklist): sits on top of
		// the page so opening it never shifts the rows underneath. Tapping the
		// dim area closes it.
		_overlay = new AbsoluteLayout { IsVisible = false };
		var dim = new BoxView { Color = Color.FromArgb("#66000000") };
		AbsoluteLayout.SetLayoutBounds(dim, new Microsoft.Maui.Graphics.Rect(0, 0, 1, 1));
		AbsoluteLayout.SetLayoutFlags(dim, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
		var dimTap = new TapGestureRecognizer();
		dimTap.Tapped += (_, _) => HideOverlay();
		dim.GestureRecognizers.Add(dimTap);
		_overlay.Add(dim);

		var pageRoot = new AbsoluteLayout();
		AbsoluteLayout.SetLayoutBounds(root, new Microsoft.Maui.Graphics.Rect(0, 0, 1, 1));
		AbsoluteLayout.SetLayoutFlags(root, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
		pageRoot.Add(root);
		AbsoluteLayout.SetLayoutBounds(_overlay, new Microsoft.Maui.Graphics.Rect(0, 0, 1, 1));
		AbsoluteLayout.SetLayoutFlags(_overlay, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
		pageRoot.Add(_overlay);
		Content = pageRoot;

		RefreshHeader();
		ShowTab(0);
	}


	// ---- swipe card to switch Pokémon within the same box/party ----
	// Left swipe = next slot (+1), right swipe = previous slot (-1),
	// wrapping around (slot 30 left -> slot 1, slot 1 right -> slot 30)
	// and skipping empty slots. Native UIPanGestureRecognizer (not
	// UISwipe): a slow drag must switch too, and MAUI
	// SwipeGestureRecognizer on the Border was swallowed by child
	// views on device (v0.3.8/0.3.9 swipe never fired).
	private bool _cardPanFired;

	private void AttachCardSwipe(Border header)
	{
#if IOS
		void Attach()
		{
			if (header.Handler?.PlatformView is not UIView view)
				return;
			if (view.GestureRecognizers?.Any(r => r is UIPanGestureRecognizer) == true)
				return;
			view.UserInteractionEnabled = true;
			var pan = new UIPanGestureRecognizer(rec =>
			{
				if (rec.State == UIGestureRecognizerState.Began)
					_cardPanFired = false;
				else if (rec.State == UIGestureRecognizerState.Changed && !_cardPanFired)
				{
					var t = rec.TranslationInView(view);
					if (Math.Abs(t.X) >= 56 && Math.Abs(t.X) > Math.Abs(t.Y) * 1.5)
					{
						_cardPanFired = true;
						// Dragging left (t.X < 0) advances to the next slot.
						SwitchSlot(t.X < 0 ? 1 : -1);
					}
				}
			})
			{
				MaximumNumberOfTouches = 1,
				CancelsTouchesInView = false,
			};
			view.AddGestureRecognizer(pan);
		}
		header.HandlerChanged += (_, _) => Attach();
		Attach();
#else
		foreach (var dir in new[] { SwipeDirection.Left, SwipeDirection.Right })
		{
			var swipe = new SwipeGestureRecognizer { Direction = dir };
			swipe.Swiped += (_, e) => SwitchSlot(e.Direction == SwipeDirection.Left ? 1 : -1);
			header.GestureRecognizers.Add(swipe);
		}
#endif
	}

	private void SwitchSlot(int delta)
	{
		if (_slot is not { } current)
			return;
		var sav = SaveSession.EnsureLoaded();
		int count = current.IsParty ? sav.PartyCount : sav.BoxSlotCount;
		if (count <= 1)
			return;
		for (int step = 1; step < count; step++)
		{
			int next = ((current.Slot + delta * step) % count + count) % count;
			var candidate = new SlotRef(current.IsParty, current.Box, next);
			if (SaveSession.SafeGetSlot(candidate) is { } pk)
			{
				_slot = candidate;
				_onSlotChanged?.Invoke(candidate);
				_pk = pk.Clone();
				_legalizeNote = null;
				HideOverlay(invokeOnClose: false);
				Ui.Haptic();
				RefreshHeader();
				ShowTab(_tab);
				return;
			}
		}
	}

	// ---- no swipe back on the editor ----
	// Return only via the top-left back button / 取消. Two system
	// gestures must both be disabled:
	//  1. interactivePopGestureRecognizer (left-edge swipe, all iOS)
	//  2. interactiveContentPopGestureRecognizer (iOS 26+: rightward
	//     drag ANYWHERE in the content pops) -- v0.3.10 disabled only
	//     (1), so on iOS 26 the editor still swiped back to the menu.
	// The MAUI page handler's PlatformView is a UIViewController, NOT
	// a UIView -- casting it to UIView (v0.3.8/0.3.9) never found the
	// navigation controller either.
#if IOS
	private sealed class NoPopDelegate : UIGestureRecognizerDelegate
	{
		public override bool ShouldBegin(UIGestureRecognizer recognizer) => false;
	}

	private readonly NoPopDelegate _noPopDelegate = new();
	private readonly List<(UIGestureRecognizer Gesture, IUIGestureRecognizerDelegate? Delegate)> _popGestures = [];
#endif
#if IOS
	private UINavigationController? FindNavController()
	{
		try
		{
			if (Handler?.PlatformView is UIViewController vc)
			{
				if (vc.NavigationController is { } nav)
					return nav;
				for (var parent = vc.ParentViewController; parent is not null; parent = parent.ParentViewController)
					if (parent is UINavigationController parentNav)
						return parentNav;
			}
			// Fallback: walk the key window's controller tree.
			var root = UIApplication.SharedApplication.KeyWindow?.RootViewController;
			var queue = new Queue<UIViewController>();
			if (root is not null)
				queue.Enqueue(root);
			while (queue.Count > 0)
			{
				var c = queue.Dequeue();
				if (c is UINavigationController nav)
					return nav;
				foreach (var child in c.ChildViewControllers)
					queue.Enqueue(child);
				if (c.PresentedViewController is { } presented)
					queue.Enqueue(presented);
			}
		}
		catch { }
		return null;
	}

	private void SetInteractivePop(bool enabled)
	{
		try
		{
			if (FindNavController() is not { } nav)
				return;
			var gestures = new List<UIGestureRecognizer>();
			if (nav.InteractivePopGestureRecognizer is { } edge)
				gestures.Add(edge);
			// iOS 26 content pop: via selector so it also compiles/runs
			// where the binding or OS does not have it yet.
			var selector = new Selector("interactiveContentPopGestureRecognizer");
			if (nav.RespondsToSelector(selector) &&
				nav.ValueForKey(new NSString("interactiveContentPopGestureRecognizer")) is UIGestureRecognizer content)
				gestures.Add(content);

			foreach (var gesture in gestures)
			{
				if (!enabled)
				{
					if (_popGestures.All(p => p.Gesture != gesture))
						_popGestures.Add((gesture, gesture.Delegate));
					gesture.Delegate = _noPopDelegate;
					gesture.Enabled = false;
				}
				else
				{
					var saved = _popGestures.FirstOrDefault(p => p.Gesture == gesture);
					gesture.Delegate = saved.Delegate;
					gesture.Enabled = true;
				}
			}
			if (enabled)
				_popGestures.Clear();
		}
		catch { }
	}
#endif

	protected override void OnAppearing()
	{
		base.OnAppearing();
#if IOS
		SetInteractivePop(false);
		// Handler/nav may not be wired on the first appearing pass, and
		// MAUI's navigation renderer can re-enable the pop gestures
		// after the push transition -- re-assert after it settles.
		Dispatcher.Dispatch(() => SetInteractivePop(false));
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => SetInteractivePop(false));
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () => SetInteractivePop(false));
#endif
	}

	protected override void OnDisappearing()
	{
#if IOS
		SetInteractivePop(true);
#endif
		base.OnDisappearing();
	}

	private void RefreshHeader()
	{
		var shiny = _pk.IsShiny ? " ★闪光" : "";
		_headerName.Text = $"{Names.Species(_pk.Species)}{shiny}";
		var types = "";
		try
		{
			var pi = _pk.PersonalInfo;
			types = pi.Type1 == pi.Type2
				? Names.TypeName(pi.Type1)
				: $"{Names.TypeName(pi.Type1)} / {Names.TypeName(pi.Type2)}";
		}
		catch { }
		_headerSub.Text = $"#{_pk.Species:0000} · {types} · Lv.{_pk.CurrentLevel} · 第 {_pk.Format} 世代";
		Title = Names.Species(_pk.Species);
		// Sprite + badges follow the current Pokémon (card swipe
		// switching, shiny/alpha/held-item edits).
		var sprite = Ui.PokemonSprite(_pk.Species, _pk.IsShiny, HeaderSpriteSize, _pk.Form);
		sprite.WidthRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		sprite.HeightRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		sprite.Aspect = Aspect.AspectFit;
		sprite.HorizontalOptions = LayoutOptions.Center;
		sprite.VerticalOptions = LayoutOptions.Center;
		sprite.InputTransparent = true;
		_headerSprite = sprite;
		_headerGrid.Children.Clear();
		_headerGrid.Add(sprite);
		BadgeIcons.AddBadges(_headerGrid, _pk, _isParty,
			BadgeIcons.SizeFor(HeaderSpriteSize));
	}

	// ---- floating overlay (dropdowns) ----

	/// <summary>Show <paramref name="panel"/> floating at page coords (x, y).</summary>
	private void ShowOverlay(View panel, double x, double y, double width, double height = -1, Action? onClose = null)
	{
		while (_overlay.Children.Count > 1)
			_overlay.Children.RemoveAt(_overlay.Children.Count - 1);
		_overlayOnClose = onClose;
		AbsoluteLayout.SetLayoutBounds(panel,
			new Microsoft.Maui.Graphics.Rect(x, y, width, height < 0 ? AbsoluteLayout.AutoSize : height));
		AbsoluteLayout.SetLayoutFlags(panel, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
		_overlay.Add(panel);
		_overlay.IsVisible = true;
	}

	private void HideOverlay(bool invokeOnClose = true)
	{
		if (!_overlay.IsVisible)
			return;
		_overlay.IsVisible = false;
		while (_overlay.Children.Count > 1)
			_overlay.Children.RemoveAt(_overlay.Children.Count - 1);
		var onClose = _overlayOnClose;
		_overlayOnClose = null;
		if (invokeOnClose)
			onClose?.Invoke();
	}

	/// <summary>
	/// Page coordinates just below <paramref name="anchor"/> (which lives in the
	/// scrolling content). If the panel would run off the bottom, it flips to
	/// just above the anchor instead. Rows underneath never move either way.
	/// </summary>
	private (double X, double Y) AnchorBelow(View anchor, double panelWidth, double panelHeight, bool alignRight = false)
	{
		double x = 0, y = _scroll.Bounds.Y - _scroll.ScrollY;
		for (View? v = anchor; v is not null && v != _content; v = v.Parent as View)
		{
			x += v.Bounds.X;
			y += v.Bounds.Y;
		}
		double pageWidth = Width > 0 ? Width : 390;
		double pageHeight = Height > 0 ? Height : 844;
		double px = alignRight ? pageWidth - 16 - panelWidth : Math.Clamp(x, 16, Math.Max(16, pageWidth - 16 - panelWidth));
		double below = y + anchor.Height + 4;
		double py = below + panelHeight <= pageHeight - 8
			? below
			: Math.Max(8, y - panelHeight - 4);
		return (px, py);
	}

	private void ShowTab(int tab)
	{
		// Tab switch rebuilds everything anyway; skip the overlay's
		// close callback (it would rebuild the old tab first).
		HideOverlay(invokeOnClose: false);
		if (tab != 2)
			_hyperExpanded = false;
		_tab = tab;
		// Tab chips built once, recolored in place.
		if (_tabChips.Count == 0)
		{
			for (int i = 0; i < TabNames.Length; i++)
			{
				int index = i;
				var chip = Ui.Chip(TabNames[i], i == tab);
				chip.Clicked += (_, _) => ShowTab(index);
				_tabChips.Add(chip);
				_tabBar.Add(chip);
			}
		}
		else
		{
			for (int i = 0; i < _tabChips.Count; i++)
				Ui.SetChipSelected(_tabChips[i], i == tab);
		}
		_content.Children.Clear();
		_content.Spacing = 10;
		switch (tab)
		{
			case 0: BuildMain(); break;
			case 1: BuildMet(); break;
			case 2: BuildStats(); break;
			case 3: BuildMoves(); break;
			case 4: BuildCosmetic(); break;
			case 5: BuildOtMisc(); break;
		}
	}

	private void Rebuild() => ShowTab(_tab);

	// ---- shared row builders ----

	private Border TextRow(string label, string value, Action<string> set, Keyboard? keyboard = null)
	{
		var entry = Ui.Entry(value, label, keyboard);
		entry.WidthRequest = 190;
		entry.HorizontalTextAlignment = TextAlignment.End;
		entry.Unfocused += (_, _) => set(entry.Text ?? "");
		entry.Completed += (_, _) => set(entry.Text ?? "");
		return Ui.Row(label, entry);
	}

	/// <summary>
	/// Numeric row that clamps on unfocus/enter AND rewrites the entry
	/// text to the clamped value (typing 50000 in a 0-255 scalar field
	/// stored 255 but kept displaying 50000 before this fix).
	/// Unparseable input resets to the last good value.
	/// </summary>
	private Border NumRow(string label, int value, int min, int max, Action<int> set)
	{
		int lastGood = Math.Clamp(value, min, max);
		var entry = Ui.Entry(lastGood.ToString(), label, Keyboard.Numeric);
		entry.WidthRequest = 190;
		entry.HorizontalTextAlignment = TextAlignment.End;
		void Commit()
		{
			if (int.TryParse(entry.Text, out var v))
				lastGood = Math.Clamp(v, min, max);
			set(lastGood);
			entry.Text = lastGood.ToString();
		}
		entry.Unfocused += (_, _) => Commit();
		entry.Completed += (_, _) => Commit();
		return Ui.Row(label, entry);
	}

	/// <summary>
	/// 等级 / 经验值 rows with realtime two-way sync: typing a level
	/// immediately rewrites 经验值 (and the header), typing 经验值
	/// immediately rewrites 等级. CurrentLevel is derived from EXP in
	/// PKHeX.Core, so each side just sets one and reads back the other.
	/// The guard stops the programmatic rewrite of the other entry from
	/// feeding back into the entry being typed in.
	/// </summary>
	private void AddLevelExpRows()
	{
		var levelEntry = Ui.Entry(_pk.CurrentLevel.ToString(), "等级", Keyboard.Numeric);
		levelEntry.WidthRequest = 190;
		levelEntry.HorizontalTextAlignment = TextAlignment.End;
		var expEntry = Ui.Entry(_pk.EXP.ToString(), "经验值", Keyboard.Numeric);
		expEntry.WidthRequest = 190;
		expEntry.HorizontalTextAlignment = TextAlignment.End;

		bool syncing = false;
		levelEntry.TextChanged += (_, e) =>
		{
			if (syncing || !int.TryParse(e.NewTextValue, out var level))
				return;
			_pk.CurrentLevel = (byte)Math.Clamp(level, 1, 100);
			syncing = true;
			expEntry.Text = _pk.EXP.ToString();
			syncing = false;
			RefreshHeader();
		};
		expEntry.TextChanged += (_, e) =>
		{
			if (syncing || !uint.TryParse(e.NewTextValue, out var exp))
				return;
			_pk.EXP = Math.Min(exp, 2000000u);
			syncing = true;
			levelEntry.Text = _pk.CurrentLevel.ToString();
			syncing = false;
			RefreshHeader();
		};
		// Normalize both fields when editing ends (clamped values etc.).
		void Normalize()
		{
			syncing = true;
			levelEntry.Text = _pk.CurrentLevel.ToString();
			expEntry.Text = _pk.EXP.ToString();
			syncing = false;
		}
		levelEntry.Unfocused += (_, _) => Normalize();
		expEntry.Unfocused += (_, _) => Normalize();

		_content.Add(Ui.Row("等级", levelEntry));
		_content.Add(Ui.Row("经验值", expEntry));
	}

	private Border SwitchRow(string label, bool value, Action<bool> set)
	{
		var sw = new Switch { IsToggled = value, OnColor = Ui.Accent };
		sw.Toggled += (_, e) => set(e.Value);
		return Ui.Row(label, sw);
	}

	private async Task PickAsync(string title, List<PickerItem> items, Action<int> set, string hint = "搜索名称 / 编号", IReadOnlyList<string>? categories = null)
	{
		await Navigation.PushAsync(new PickerPage(title, items, item =>
		{
			set(item.Id);
			RefreshHeader();
			// Defer tab rebuild until pop transition settles:
			// clearing+rebuilding mid-transition left black page.
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(320), Rebuild);
			return Task.CompletedTask;
		}, hint, categories));
	}

	private static readonly Dictionary<int, List<PickerItem>> SpeciesItemsCache = new();
	private static readonly Dictionary<string, (List<PickerItem> Items, List<string> Categories)> ItemItemsCache = new();

	private List<PickerItem> SpeciesItems()
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
		if (SpeciesItemsCache.TryGetValue(max, out var cached))
			return cached;
		var items = new List<PickerItem>(max);
		for (ushort i = 1; i <= max; i++)
			items.Add(new PickerItem(i, Names.Species(i), $"#{i:0000} · 第{Names.GenerationOfSpecies(i)}世代", Species: i));
		return SpeciesItemsCache[max] = items;
	}

	private List<PickerItem> ItemItems(bool includeNone = true)
		=> ItemItemsCategorized(includeNone).Items;

	/// <summary>
	/// All named items plus bag-like categories (v0.3.19): the held-item
	/// picker was one long ID-order list where balls/items/berries were
	/// indistinguishable. Categories mirror the bag pouches of the
	/// current save (same order and names as the bag page), built once
	/// from each pouch's legal item set; items in no pouch go to 其他
	/// so nothing previously selectable disappears. PCItems/FreeSpace
	/// are skipped (their legal sets duplicate other pouches). TM rows
	/// show the move they teach via Names.ItemDisplayName.
	/// Cache key includes save type + version: category mapping depends
	/// on the game, not just MaxItemID, so switching saves must not
	/// reuse another game's categories.
	///
	/// holdableOnly (held-item picker, v0.3.21): per-item filter,
	/// not per-pouch — only items this Pokémon can legally hold
	/// (ItemRestrictions.IsHeldItemAllowed, the same check legality
	/// uses). A pouch/category (重要道具 included) appears only if
	/// it contains at least one such item, and then lists just
	/// those. Machines (TM/HM/TR) that pass the held table (SV)
	/// are further limited to moves this Pokémon can learn.
	/// Contexts with no held items (Gen1/LGPE/PLA) list only （无）.
	/// The memory-argument item picker keeps the full list.
	/// </summary>
	private (List<PickerItem> Items, List<string> Categories) ItemItemsCategorized(bool includeNone = true, bool holdableOnly = false)
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min(sav.MaxItemID, Names.Zh.itemlist.Length - 1);
		string cacheKey = $"{sav.GetType().Name}|{sav.Version}|{max}|{(includeNone ? 1 : 0)}|{(holdableOnly ? $"{_pk.Context}|{_pk.Species}|{_pk.Form}" : "all")}";
		if (ItemItemsCache.TryGetValue(cacheKey, out var cached))
			return cached;

		bool Named(int i) => i >= 1 && i <= max
			&& !string.IsNullOrEmpty(Names.Zh.itemlist[i]) && Names.Zh.itemlist[i] != "---";

		bool[]? learnable = null;
		bool Holdable(int i)
		{
			if (!holdableOnly)
				return true;
			if (!ItemRestrictions.IsHeldItemAllowed(i, _pk.Context))
				return false;
			// Machines: only if this Pokémon can learn the move.
			ushort move = Names.TmMove(sav, i);
			if (move == 0)
				return true;
			learnable ??= Names.LearnableMoves(_pk, sav);
			return Names.CanLearn(learnable, move);
		}

		// First-wins category assignment in bag pouch order.
		var categoryOf = new Dictionary<int, int>();
		var pouchTypes = new List<InventoryType>();
		try
		{
			var bag = sav.Inventory;
			foreach (var pouch in bag.Pouches)
			{
				if (pouch.Type is InventoryType.None or InventoryType.FreeSpace or InventoryType.PCItems)
					continue;
				int category = pouchTypes.Count + 1; // 0 = 全部
				bool any = false;
				try
				{
					foreach (var id in bag.Info.GetItems(pouch.Type))
					{
						if (Named(id) && Holdable(id) && !categoryOf.ContainsKey(id))
						{
							categoryOf[id] = category;
							any = true;
						}
					}
				}
				catch { /* pouch type unsupported by this storage */ }
				if (any)
					pouchTypes.Add(pouch.Type);
				else
				{
					// Roll back assignments from an empty/failed pouch so
					// later pouch indexes stay aligned with pouchTypes.
					foreach (var id in categoryOf.Where(kv => kv.Value == category).Select(kv => kv.Key).ToList())
						categoryOf.Remove(id);
				}
			}
		}
		catch { /* blank template without inventory: no categories */ }

		var categories = new List<string> { "全部" };
		categories.AddRange(pouchTypes.Select(t => BagView.PouchNames.GetValueOrDefault(t, t.ToString())));
		int otherCategory = categories.Count;
		bool hasOther = false;
		for (int i = 1; i <= max; i++)
		{
			if (Named(i) && Holdable(i) && !categoryOf.ContainsKey(i))
			{
				hasOther = true;
				break;
			}
		}
		if (hasOther && pouchTypes.Count > 0)
			categories.Add("其他");
		else
			otherCategory = 0;

		var items = new List<PickerItem>();
		if (includeNone)
			items.Add(new PickerItem(0, "（无）"));
		for (int i = 1; i <= max; i++)
		{
			if (Named(i) && Holdable(i))
				items.Add(new PickerItem(i, Names.ItemDisplayName(sav, i), $"#{i}", ItemId: i,
					Category: categoryOf.GetValueOrDefault(i, otherCategory)));
		}
		return ItemItemsCache[cacheKey] = (items, categories);
	}

	// ---- 主界面 ----

	private void BuildMain()
	{
		_content.Add(Ui.ValueRow("种类", Names.Species(_pk.Species), async () =>
			await PickAsync("选择种类", SpeciesItems(), id =>
			{
				bool wasNicknamed = _pk.IsNicknamed;
				_pk.Species = (ushort)id;
				_pk.Form = 0;
				try { _pk.SetGender(_pk.GetSaneGender()); } catch { }
				try { _pk.RefreshAbility(0); } catch { }
				if (!wasNicknamed)
				{
					try { _pk.SetNickname(SpeciesName.GetSpeciesNameGeneration((ushort)id, _pk.Language, _pk.Format)); }
					catch { }
				}
				_headerSprite.Source = null;
				_ = ReloadSprite();
			})));

		int formCount = 1;
		try { formCount = Math.Max(1, (int)_pk.PersonalInfo.FormCount); } catch { }
		if (formCount > 1)
		{
			_content.Add(Ui.ValueRow("形态", Names.FormName(_pk.Species, _pk.Form, _pk.Context), async () =>
			{
				var items = Enumerable.Range(0, formCount)
					.Select(f => new PickerItem(f, Names.FormName(_pk.Species, (byte)f, _pk.Context), $"形态 {f}", Species: _pk.Species))
					.ToList();
				await PickAsync("选择形态", items, id =>
				{
					_pk.Form = (byte)id;
					try { _pk.RefreshAbility(_pk.AbilityNumber >> 1); } catch { }
					// Header shows the form sprite (e.g. Eternal
					// Floette 670-5 / shiny 670-5s), no form label.
					_headerSprite.Source = null;
					_ = ReloadSprite();
				});
			}));
		}

		_content.Add(TextRow("昵称", _pk.Nickname, text =>
		{
			var nick = text.Trim();
			if (nick.Length > _pk.MaxStringLengthNickname)
				nick = nick[.._pk.MaxStringLengthNickname];
			try { _pk.SetNickname(nick); } catch { _pk.Nickname = nick; }
		}));
		AddLevelExpRows();

		_content.Add(Ui.ValueRow("性格", $"{Names.NatureName((int)_pk.Nature)}（{Names.NatureEffectLabel((int)_pk.Nature)}）", async () =>
			await PickAsync("选择性格",
				Names.Natures.Select((n, i) => new PickerItem(i, n, Names.NatureEffectLabel(i))).ToList(),
				id =>
				{
					if (_pk.Format >= 8)
						_pk.Nature = (Nature)id;
					else
						_pk.SetNature((Nature)id);
				})));

		if (_pk.Format >= 8)
		{
			_content.Add(Ui.ValueRow("薄荷性格", $"{Names.NatureName((int)_pk.StatAlignment)}（{Names.NatureEffectLabel((int)_pk.StatAlignment)}）", async () =>
				await PickAsync("选择薄荷性格",
					Names.Natures.Select((n, i) => new PickerItem(i, n, Names.NatureEffectLabel(i))).ToList(),
					id => _pk.StatAlignment = (Nature)id)));
		}

		// Ability options from personal data
		var abilityItems = new List<PickerItem>();
		try
		{
			var pi = _pk.PersonalInfo;
			for (int i = 0; i < pi.AbilityCount; i++)
			{
				int id = pi.GetAbilityAtIndex(i);
				if (abilityItems.Any(a => a.Id == id))
					continue;
				var kind = i == 0 ? "特性1" : i == 1 ? "特性2" : "隐藏特性";
				abilityItems.Add(new PickerItem(id, Names.Ability(id), kind));
			}
		}
		catch { }
		if (abilityItems.Count == 0)
			abilityItems.Add(new PickerItem(_pk.Ability, Names.Ability(_pk.Ability), "当前"));
		_content.Add(Ui.ValueRow("特性", Names.Ability(_pk.Ability), async () =>
			await PickAsync("选择特性", abilityItems, id =>
			{
				try { _pk.SetAbility(id); } catch { _pk.Ability = id; }
			})));

		_content.Add(Ui.ValueRow("携带道具", Names.Item(_pk.HeldItem), async () =>
		{
			var (items, categories) = ItemItemsCategorized(holdableOnly: true);
			await PickAsync("选择携带道具", items, id => _pk.HeldItem = id, categories: categories);
		},
			leading: _pk.HeldItem > 0 ? Ui.ItemSprite(_pk.HeldItem, 32) : null));

		_content.Add(Ui.ValueRow("精灵球", Names.Ball(_pk.Ball), async () =>
		{
			var items = Enumerable.Range(0, Names.Zh.balllist.Length)
				.Where(i => !string.IsNullOrEmpty(Names.Zh.balllist[i]))
				.Select(i => new PickerItem(i, Names.Ball(i), SpritePath: Names.BallSlug(i) is { } s ? $"items/{s}.png" : null))
				.ToList();
			await PickAsync("选择精灵球", items, id => _pk.Ball = (byte)id);
		}, leading: Ui.BallSprite(_pk.Ball, 32)));

		_content.Add(Ui.ValueRow("语言", LanguageLabel(_pk.Language), async () =>
		{
			var items = new List<PickerItem>();
			for (int i = 1; i < Names.Zh.languageNames.Length; i++)
			{
				if (!string.IsNullOrEmpty(Names.Zh.languageNames[i]))
					items.Add(new PickerItem(i, Names.Zh.languageNames[i]));
			}
			await PickAsync("选择语言", items, id => _pk.Language = id);
		}));

		_content.Add(Ui.ValueRow("性别", _pk.Gender switch { 0 => "♂ 雄性", 1 => "♀ 雌性", _ => "无性别" }, async () =>
			await PickAsync("选择性别",
				[new PickerItem(0, "♂ 雄性"), new PickerItem(1, "♀ 雌性"), new PickerItem(2, "无性别")],
				id => { try { _pk.SetGender((byte)id); } catch { _pk.Gender = (byte)id; } })));

		_content.Add(SwitchRow("闪光", _pk.IsShiny, v =>
		{
			try { _pk.SetIsShiny(v); } catch { }
			RefreshHeader();
			_ = ReloadSprite();
		}));
		_content.Add(SwitchRow("蛋", _pk.IsEgg, v => _pk.IsEgg = v));
		_content.Add(Ui.ValueRow("宝可病毒",
			_pk.IsPokerusCured ? "已治愈" : _pk.IsPokerusInfected ? "感染中" : "无", async () =>
			await PickAsync("宝可病毒",
				[new PickerItem(0, "无"), new PickerItem(1, "感染中"), new PickerItem(2, "已治愈")],
				id =>
				{
					if (id == 0) { _pk.PokerusStrain = 0; _pk.PokerusDays = 0; }
					else if (id == 1) { _pk.PokerusStrain = Math.Max(_pk.PokerusStrain, 1); _pk.PokerusDays = Math.Max(_pk.PokerusDays, 1); }
					else { _pk.PokerusStrain = Math.Max(_pk.PokerusStrain, 1); _pk.PokerusDays = 0; }
				})));

		var pidRow = new HorizontalStackLayout { Spacing = 8 };
		var pidLabel = Ui.Label(_pk.PID.ToString("X8"), 15);
		pidLabel.VerticalTextAlignment = TextAlignment.Center;
		pidRow.Add(pidLabel);
		var reroll = Ui.Button("重新生成", small: true);
		reroll.Clicked += (_, _) =>
		{
			_pk.PID = (uint)Random.Shared.NextInt64(0, uint.MaxValue);
			RefreshHeader();
			Rebuild();
		};
		pidRow.Add(reroll);
		_content.Add(Ui.Row("PID", pidRow));

		BuildLegality();
	}

	private async Task ReloadSprite()
	{
		var fresh = Ui.PokemonSprite(_pk.Species, _pk.IsShiny, HeaderSpriteSize, _pk.Form);
		_headerSprite.WidthRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		_headerSprite.HeightRequest = HeaderSpriteSize * Ui.PokemonArtworkScale;
		// SpriteImage loads async into itself; mirror by swapping source later.
		await Task.Delay(50);
		_headerSprite.Source = fresh.Source;
		// If still loading, poll briefly (cache makes this fast after first load).
		for (int i = 0; i < 20 && _headerSprite.Source is null; i++)
		{
			await Task.Delay(100);
			_headerSprite.Source = fresh.Source;
		}
	}

	private static string LanguageLabel(int language)
		=> language <= 0
			? "（无）"
			: language < Names.Zh.languageNames.Length && !string.IsNullOrEmpty(Names.Zh.languageNames[language])
				? Names.Zh.languageNames[language]
				: $"语言#{language}";

	private void BuildLegality()
	{
		// Background analysis with placeholder: running it inline
		// froze tab switches / swipe-switching to the main tab.
		int generation = ++_legalityGeneration;
		var host = new VerticalStackLayout { Spacing = 4 };
		host.Add(Ui.Label("合法性检查中…", 15, color: Ui.Sub));
		_content.Add(Ui.CardView(host));
		var clone = _pk.Clone();
		var sav = SaveSession.Save;
		bool isParty = _isParty;
		string? note = _legalizeNote;
		_ = Task.Run(() =>
		{
			List<string> issues;
			try { issues = Names.LegalityIssues(clone, sav, isParty); }
			catch { issues = []; }
			MainThread.BeginInvokeOnMainThread(() =>
			{
				if (generation != _legalityGeneration)
					return; // a newer tab/Pokémon superseded this check
				host.Children.Clear();
				if (issues.Count == 0)
				{
					var ok = Ui.Label("✓ 合法性检查通过", 16, bold: true);
					ok.TextColor = Ui.Green;
					host.Add(ok);
				}
				else
				{
					var head = Ui.Label($"✗ 合法性未通过（{issues.Count} 项）", 16, bold: true);
					head.TextColor = Ui.Accent;
					host.Add(head);
					foreach (var issue in issues.Take(20))
					{
						var line = Ui.Label("· " + issue, 13, color: Ui.Sub);
						line.LineBreakMode = LineBreakMode.WordWrap;
						host.Add(line);
					}
					if (issues.Count > 20)
						host.Add(Ui.Label($"…还有 {issues.Count - 20} 项", 13, color: Ui.Sub));
				}
				if (note is not null)
				{
					var noteLabel = Ui.Label(note, 13, color: Ui.Sub);
					noteLabel.LineBreakMode = LineBreakMode.WordWrap;
					host.Add(noteLabel);
				}
				var recheck = Ui.Button("重新检查", small: true);
				recheck.Clicked += (_, _) => { Ui.Haptic(); _legalizeNote = null; Rebuild(); };
				if (issues.Count == 0)
				{
					host.Add(recheck);
				}
				else
				{
					var buttons = new Grid
					{
						ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
						ColumnSpacing = 10,
					};
					var autofix = Ui.Button("一键自动合法", primary: true, small: true);
					autofix.Clicked += async (_, _) => { Ui.Haptic(); await AutoLegalizeAsync(autofix); };
					buttons.Add(recheck, 0, 0);
					buttons.Add(autofix, 1, 0);
					host.Add(buttons);
				}
			});
		});
	}

	/// <summary>Invalid-result count for a candidate (int.MaxValue on throw).</summary>
	private int IssueCount(PKM pk)
	{
		try
		{
			var sav = SaveSession.Save;
			var origin = _isParty ? StorageSlotType.Party : StorageSlotType.Box;
			var la = sav is null
				? new LegalityAnalysis(pk, origin)
				: new LegalityAnalysis(pk, sav.Personal, origin);
			return la.Valid ? 0 : Math.Max(1, la.Results.Count(r => !r.Valid));
		}
		catch { return int.MaxValue; }
	}

	private async Task AutoLegalizeAsync(Button button)
	{
		bool go = await DisplayAlert("一键自动合法",
			"将尽量保留种类、形态、闪光、等级、性格和个体值，重新生成相遇信息并修正招式、精灵球等不合法项。原训练家等信息可能改变。继续吗？",
			"开始修复", "取消");
		if (!go)
			return;
		button.IsEnabled = false;
		button.Text = "修复中…";
		try
		{
			var (fixedPk, message) = await Task.Run(TryAutoLegalize);
			if (fixedPk is not null)
			{
				_pk = fixedPk;
				try { _pk.ResetPartyStats(); _pk.RefreshChecksum(); } catch { }
				_headerSprite.Source = null;
				_ = ReloadSprite();
			}
			_legalizeNote = message;
			RefreshHeader();
			Rebuild();
			await DisplayAlert("一键自动合法", message, "好");
		}
		catch (Exception ex)
		{
			_legalizeNote = $"自动合法失败：{ex.Message}";
			Rebuild();
		}
	}

	/// <summary>
	/// Best-effort AutoMod-style legalize. Never throws: returns the best
	/// candidate found (fully legal if possible) plus a report message, or
	/// (null, reason) when nothing improved on the original.
	/// </summary>
	private (PKM? Fixed, string Message) TryAutoLegalize()
	{
		var orig = _pk;
		int origIssues = IssueCount(orig);
		if (origIssues == 0)
			return (null, "已经是合法的，无需修复。");
		var sav = SaveSession.EnsureLoaded();

		// Snapshot what we try to preserve.
		ushort species = orig.Species;
		byte form = orig.Form;
		bool shiny = orig.IsShiny;
		byte level = orig.CurrentLevel;
		var nature = orig.Nature;
		var statNature = orig.StatAlignment;
		int[] ivs = GetIVs();
		int[] evs = GetEVs();
		ushort[] moves = [orig.Move1, orig.Move2, orig.Move3, orig.Move4];
		bool nicknamed = orig.IsNicknamed;
		string nickname = orig.Nickname;
		int heldItem = orig.HeldItem;
		byte ball = orig.Ball;
		byte friendship = orig.OriginalTrainerFriendship;

		PKM? best = null;
		int bestIssues = origIssues;

		void Consider(PKM candidate)
		{
			int issues = IssueCount(candidate);
			if (issues < bestIssues)
			{
				best = candidate;
				bestIssues = issues;
			}
		}

		// 1) Cheap in-place fixes on a clone: suggested moves/relearn, PP heal,
		//    sane ball. Keeps everything else untouched when that suffices.
		try
		{
			var clone = orig.Clone();
			FixMoves(clone, moves);
			if (clone.Ball == 0)
				clone.Ball = 4; // 精灵球
			clone.HealPP();
			Consider(clone);
			if (bestIssues == 0)
				return (best, "修复完成：已修正招式/PP 等问题，现在合法了。");
		}
		catch { /* fall through to regeneration */ }

		// 2) Regenerate from a legal encounter for this species/form.
		var criteria = new EncounterCriteria
		{
			Shiny = shiny ? Shiny.Always : Shiny.Never,
			Nature = (int)nature < 25 ? nature : Nature.Random,
			IV_HP = (sbyte)Math.Clamp(ivs[0], 0, 31),
			IV_ATK = (sbyte)Math.Clamp(ivs[1], 0, 31),
			IV_DEF = (sbyte)Math.Clamp(ivs[2], 0, 31),
			IV_SPA = (sbyte)Math.Clamp(ivs[3], 0, 31),
			IV_SPD = (sbyte)Math.Clamp(ivs[4], 0, 31),
			IV_SPE = (sbyte)Math.Clamp(ivs[5], 0, 31),
		};
		int tried = 0;

		void ConsiderEncounter(IEncounterable enc, ITrainerInfo trainer)
		{
			if (bestIssues == 0 || tried >= 140)
				return;
			if (enc.Species != species || enc.Form != form)
				return;
			if (enc is not IEncounterConvertible convertible)
				return;
			tried++;
			PKM generated;
			try { generated = convertible.ConvertToPKM(trainer, criteria); }
			catch { return; }
			if (generated.Species != species)
				return;
			// Bring cross-generation results into the current format
			// (e.g. a SwSh encounter for a Pokémon now in SV via HOME).
			if (generated.GetType() != orig.GetType())
			{
				PKM? converted;
				try { converted = EntityConverter.ConvertToType(generated, orig.GetType(), out _); }
				catch { return; }
				if (converted is null)
					return;
				generated = converted;
			}
			bool transferred = enc.Context != orig.Context;

			// Variants: preserve original ball or keep generated; force shiny
			// when the encounter ignored the criteria. Legality decides.
			foreach (bool preserveBall in new[] { true, false })
			{
				foreach (bool forceShiny in new[] { false, true })
				{
					if (bestIssues == 0)
						return;
					if (forceShiny && generated.IsShiny == shiny)
						continue;
					var candidate = generated.Clone();
					try
					{
						ApplyPreserved(candidate, level, statNature, ivs, evs, moves,
							nicknamed, nickname, heldItem, friendship);
						if (preserveBall && ball != 0)
							candidate.Ball = ball;
						if (forceShiny)
						{
							try { candidate.SetIsShiny(shiny); } catch { }
						}
						if (transferred)
						{
							// HOME transfer bookkeeping legality expects:
							// a tracker code and the current save as handler.
							if (candidate is IHomeTrack home && home.Tracker == 0)
							{
								ulong tracker = 0;
								while (tracker == 0)
									tracker = ((ulong)(uint)Random.Shared.NextInt64(0, uint.MaxValue) << 32)
										| (uint)Random.Shared.NextInt64(0, uint.MaxValue);
								home.Tracker = tracker;
							}
							try
							{
								candidate.HandlingTrainerName = sav.OT;
								candidate.CurrentHandler = 1;
							}
							catch { }
						}
						candidate.HealPP();
					}
					catch { continue; }
					Consider(candidate);
				}
			}
		}

		// 2a) Same context first: current save's version, then the PKM's own
		//     version, then every version of its context.
		try
		{
			// Template must be the PKM's own format/context (the save may be a
			// different game than the Pokémon's origin).
			var template = orig.Clone();
			template.Species = species;
			template.Form = form;

			var versions = new List<GameVersion>();
			foreach (var v in new[] { sav.Version, orig.Version })
			{
				if (v.Context == orig.Context && !versions.Contains(v))
					versions.Add(v);
			}
			try
			{
				foreach (var v in GameUtil.GetVersionsInGeneration(orig.Context, orig.Version))
				{
					if (!versions.Contains(v))
						versions.Add(v);
				}
			}
			catch { }

			foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(
				template, ReadOnlyMemory<ushort>.Empty, versions.ToArray()))
			{
				if (bestIssues == 0 || tried >= 80)
					break;
				ConsiderEncounter(enc, sav);
			}
		}
		catch { /* fall through to cross-generation search */ }

		// 2b) Cross-generation: species with no encounter in this game
		//     (transfer-only, e.g. legendaries) regenerate in their origin
		//     game and convert forward. OT identity is preserved via a blank
		//     trainer of that context; the current save becomes the handler.
		if (bestIssues > 0)
		{
			try
			{
				var encounters = Names.SearchEncounters([species], new Names.DbFilters(), 300)
					.Where(e => e.Context != orig.Context)
					.OrderByDescending(e => e.Generation)
					.ToList();
				foreach (var enc in encounters)
				{
					if (bestIssues == 0 || tried >= 140)
						break;
					ITrainerInfo trainer = sav;
					try
					{
						string otName = string.IsNullOrWhiteSpace(orig.OriginalTrainerName)
							? "PKHeX" : orig.OriginalTrainerName;
						var blank = BlankSaveFile.Get(enc.Context, otName,
							(LanguageID)Math.Clamp(orig.Language, 1, 10));
						blank.SetDisplayID(orig.GetDisplayTID(), orig.GetDisplaySID());
						// OT must differ from the current save's trainer, or
						// legality reads the transfer as same-person.
						if (blank.OT == sav.OT && blank.GetDisplayTID() == sav.GetDisplayTID())
							blank.SetDisplayID(orig.GetDisplayTID() + 1, orig.GetDisplaySID());
						trainer = blank;
					}
					catch { /* keep sav as trainer */ }
					ConsiderEncounter(enc, trainer);
				}
			}
			catch { /* best-effort only; report below */ }
		}

		if (best is null)
			return (null, $"未能自动修复（仍有 {origIssues} 项问题）。可以尝试在数据库里重新生成这只宝可梦。");
		return bestIssues == 0
			? (best, "修复完成：已按合法相遇重新生成，现在合法了。")
			: (best, $"已尽量修复：问题从 {origIssues} 项减少到 {bestIssues} 项，剩余问题见上方列表。");
	}

	/// <summary>Replace unlearnable/duplicate moves with suggested legal ones.</summary>
	private void FixMoves(PKM pk, ushort[] preferred)
	{
		try
		{
			var sav = SaveSession.Save;
			var origin = _isParty ? StorageSlotType.Party : StorageSlotType.Box;
			var la = sav is null
				? new LegalityAnalysis(pk, origin)
				: new LegalityAnalysis(pk, sav.Personal, origin);
			Span<ushort> suggested = stackalloc ushort[4];
			la.GetSuggestedCurrentMoves(suggested);
			var learnable = Names.LearnableMoves(pk, sav);
			var chosen = new ushort[4];
			var used = new HashSet<ushort>();
			int slot = 0;
			foreach (var move in preferred)
			{
				if (slot >= 4)
					break;
				if (move != 0 && Names.CanLearn(learnable, move) && used.Add(move))
					chosen[slot++] = move;
			}
			foreach (var move in suggested)
			{
				if (slot >= 4)
					break;
				if (move != 0 && used.Add(move))
					chosen[slot++] = move;
			}
			pk.Move1 = chosen[0];
			pk.Move2 = chosen[1];
			pk.Move3 = chosen[2];
			pk.Move4 = chosen[3];
			if (pk.Format >= 6)
			{
				Span<ushort> relearn = stackalloc ushort[4];
				try
				{
					la.GetSuggestedRelearnMovesFromEncounter(relearn);
					pk.RelearnMove1 = relearn[0];
					pk.RelearnMove2 = relearn[1];
					pk.RelearnMove3 = relearn[2];
					pk.RelearnMove4 = relearn[3];
				}
				catch { }
			}
		}
		catch { }
		// Z-A: current moves need their 加强招式 (plus) flags or legality fails.
		Names.ApplyLegalPlusFlags(pk);
		pk.HealPP();
	}

	private void ApplyPreserved(PKM pk, byte level, Nature statNature, int[] ivs, int[] evs,
		ushort[] moves, bool nicknamed, string nickname, int heldItem, byte friendship)
	{
		// IVs: only force when the encounter didn't fix different ones — the
		// legality re-check decides; hyper-training flags cover 31s in gen8+.
		pk.IV_HP = ivs[0]; pk.IV_ATK = ivs[1]; pk.IV_DEF = ivs[2];
		pk.IV_SPA = ivs[3]; pk.IV_SPD = ivs[4]; pk.IV_SPE = ivs[5];
		pk.EV_HP = evs[0]; pk.EV_ATK = evs[1]; pk.EV_DEF = evs[2];
		pk.EV_SPA = evs[3]; pk.EV_SPD = evs[4]; pk.EV_SPE = evs[5];
		if (pk.Format >= 8 && (int)statNature < 25)
		{
			try { pk.StatAlignment = statNature; } catch { }
		}
		if (heldItem > 0 && heldItem <= pk.MaxItemID)
			pk.HeldItem = heldItem;
		try { pk.OriginalTrainerFriendship = friendship; } catch { }
		if (nicknamed && nickname.Length > 0)
		{
			try { pk.SetNickname(nickname); } catch { }
		}
		FixMoves(pk, moves);
		if (level > pk.CurrentLevel)
			pk.CurrentLevel = level;
	}

	// ---- 相遇 ----

	private void BuildMet()
	{
		_content.Add(Ui.ValueRow("相遇地点", Names.LocationName(_pk, false), async () =>
			await PickLocation(false)));
		_content.Add(NumRow("相遇等级", _pk.MetLevel, 0, 100, v => _pk.MetLevel = (byte)v));
		_content.Add(DateRow("相遇日期", _pk.MetDate, d => _pk.MetDate = d));
		_content.Add(Ui.ValueRow("蛋地点", Names.LocationName(_pk, true), async () =>
			await PickLocation(true)));
		_content.Add(DateRow("蛋日期", _pk.EggMetDate, d => _pk.EggMetDate = d));
		_content.Add(Ui.ValueRow("来源游戏", Names.VersionName(_pk.Version), async () =>
		{
			var items = Names.TemplateVersions
				.Select(v => new PickerItem((int)v.Version, v.Label))
				.ToList();
			await PickAsync("选择来源游戏", items, id => _pk.Version = (GameVersion)id);
		}));
		_content.Add(SwitchRow("命运的相遇", _pk.FatefulEncounter, v => _pk.FatefulEncounter = v));
		_content.Add(NumRow("相遇地点编号", _pk.MetLocation, 0, 65535, v => _pk.MetLocation = (ushort)v));
		_content.Add(NumRow("蛋地点编号", _pk.EggLocation, 0, 65535, v => _pk.EggLocation = (ushort)v));
	}

	private async Task PickLocation(bool egg)
	{
		var locations = Names.Locations(_pk.Generation, _pk.Version);
		if (locations.Count == 0)
		{
			await DisplayAlert("无地点数据", "这个世代没有地点列表，请直接填编号。", "好");
			return;
		}
		var items = locations.Select(l => new PickerItem(l.Id, l.Name, $"#{l.Id}")).ToList();
		await PickAsync(egg ? "选择蛋地点" : "选择相遇地点", items, id =>
		{
			if (egg) _pk.EggLocation = (ushort)id;
			else _pk.MetLocation = (ushort)id;
		});
	}

	private Border DateRow(string label, DateOnly? value, Action<DateOnly?> set)
	{
		var picker = new DatePicker
		{
			Date = value?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today,
			Format = "yyyy-MM-dd",
		};
		picker.Themed(DatePicker.TextColorProperty, Ui.Text);
		picker.DateSelected += (_, e) => set(DateOnly.FromDateTime(e.NewDate ?? DateTime.Today));
		return Ui.Row(label, picker);
	}

	// ---- 数值 ----

	private int[] GetIVs() => [_pk.IV_HP, _pk.IV_ATK, _pk.IV_DEF, _pk.IV_SPA, _pk.IV_SPD, _pk.IV_SPE];
	private int[] GetEVs() => [_pk.EV_HP, _pk.EV_ATK, _pk.EV_DEF, _pk.EV_SPA, _pk.EV_SPD, _pk.EV_SPE];

	private void SetIV(int i, int v)
	{
		switch (i)
		{
			case 0: _pk.IV_HP = v; break;
			case 1: _pk.IV_ATK = v; break;
			case 2: _pk.IV_DEF = v; break;
			case 3: _pk.IV_SPA = v; break;
			case 4: _pk.IV_SPD = v; break;
			case 5: _pk.IV_SPE = v; break;
		}
	}

	private void SetEV(int i, int v)
	{
		switch (i)
		{
			case 0: _pk.EV_HP = v; break;
			case 1: _pk.EV_ATK = v; break;
			case 2: _pk.EV_DEF = v; break;
			case 3: _pk.EV_SPA = v; break;
			case 4: _pk.EV_SPD = v; break;
			case 5: _pk.EV_SPE = v; break;
		}
	}

	// PLA 奋斗等级 (Ganbaru values, stored 0..10-bias) / LGPE 觉醒值
	// (Awakening values 0-200), display order H/A/B/C/D/S like IV/EV.
	private int GetGV(int i) => _pk is IGanbaru g ? i switch
	{
		0 => g.GV_HP, 1 => g.GV_ATK, 2 => g.GV_DEF,
		3 => g.GV_SPA, 4 => g.GV_SPD, _ => g.GV_SPE,
	} : 0;
	private void SetGV(int i, int v)
	{
		if (_pk is not IGanbaru g)
			return;
		byte b = (byte)Math.Clamp(v, 0, 10);
		switch (i)
		{
			case 0: g.GV_HP = b; break;
			case 1: g.GV_ATK = b; break;
			case 2: g.GV_DEF = b; break;
			case 3: g.GV_SPA = b; break;
			case 4: g.GV_SPD = b; break;
			case 5: g.GV_SPE = b; break;
		}
	}
	private int GetAV(int i) => _pk is IAwakened a ? i switch
	{
		0 => a.AV_HP, 1 => a.AV_ATK, 2 => a.AV_DEF,
		3 => a.AV_SPA, 4 => a.AV_SPD, _ => a.AV_SPE,
	} : 0;
	private void SetAV(int i, int v)
	{
		if (_pk is not IAwakened a)
			return;
		byte b = (byte)Math.Clamp(v, 0, AwakeningUtil.AwakeningMax);
		switch (i)
		{
			case 0: a.AV_HP = b; break;
			case 1: a.AV_ATK = b; break;
			case 2: a.AV_DEF = b; break;
			case 3: a.AV_SPA = b; break;
			case 4: a.AV_SPD = b; break;
			case 5: a.AV_SPE = b; break;
		}
	}

	/// <summary>
	/// 一键 6V. When the encounter/gift fixed some IVs below 31 (fixed-IV
	/// mystery gift, GO transfer, PID-correlated encounter...), forcing 31
	/// would make it illegal, so those stats get 极限特训 (hyper training)
	/// instead and their natural IVs stay untouched; unfixed stats are set
	/// to 31 normally. Detection: (1) fixed-IV gift template values, else
	/// (2) clone probe - set all 31 on a clone and see whether IV legality
	/// errors appear that were not there before. Returns a user message
	/// when hyper training was used, else null.
	/// </summary>
	private string? ApplySixV(int ivMax)
	{
		var ivs = GetIVs();
		bool[] fixedStat = new bool[6];
		if (_pk is IHyperTrain ht)
		{
			try
			{
				var la = new LegalityAnalysis(_pk);
				if (la.EncounterMatch is MysteryGift gift && gift.HasFixedIVs)
				{
					Span<int> giftIvs = stackalloc int[6];
					gift.GetIVs(giftIvs);
					// Gift IV order is H/A/B/S/C/D; display is H/A/B/C/D/S.
					int[] displayToGift = [0, 1, 2, 4, 5, 3];
					for (int i = 0; i < 6; i++)
					{
						int v = giftIvs[displayToGift[i]];
						// >31 = random / flawless-count flag, not fixed.
						fixedStat[i] = v is >= 0 and <= 31;
					}
				}
				if (!fixedStat.Any(f => f))
				{
					static int IvErrors(PKM pk)
					{
						try
						{
							return new LegalityAnalysis(pk).Results
								.Count(r => !r.Valid && r.Identifier == CheckIdentifier.IVs);
						}
						catch { return 0; }
					}
					var clone = _pk.Clone();
					clone.IV_HP = clone.IV_ATK = clone.IV_DEF
						= clone.IV_SPA = clone.IV_SPD = clone.IV_SPE = ivMax;
					if (IvErrors(clone) > IvErrors(_pk))
						fixedStat = [true, true, true, true, true, true];
				}
			}
			catch { /* detection failed: plain 6V below */ }

			bool anyFixedBelowMax = fixedStat
				.Where((f, i) => f && ivs[i] < ivMax).Any();
			if (anyFixedBelowMax)
			{
				int trained = 0;
				for (int i = 0; i < 6; i++)
				{
					bool train = fixedStat[i] && ivs[i] < ivMax;
					switch (i)
					{
						case 0: ht.HT_HP = train; break;
						case 1: ht.HT_ATK = train; break;
						case 2: ht.HT_DEF = train; break;
						case 3: ht.HT_SPA = train; break;
						case 4: ht.HT_SPD = train; break;
						case 5: ht.HT_SPE = train; break;
					}
					if (train)
						trained++;
					else if (!fixedStat[i])
						SetIV(i, ivMax);
				}
				return $"这只宝可梦的个体值由配信/相遇固定，不能直接改成 31，已对 {trained} 项使用极限特训（黄色条），效果等同 6V 且保持合法。";
			}
			// Plain 6V: natural 31s cannot stay hyper-trained.
			ht.HT_HP = ht.HT_ATK = ht.HT_DEF = ht.HT_SPA = ht.HT_SPD = ht.HT_SPE = false;
		}
		for (int i = 0; i < 6; i++)
			SetIV(i, ivMax);
		return null;
	}

	private void BuildStats()
	{
		int ivMax = _pk.Format <= 2 ? 15 : 31;
		int evMax = _pk.Format <= 2 ? 65535 : 252;
		// PLA has no EVs (奋斗等级 instead), LGPE has 觉醒值 instead.
		bool isPla = _pk is IGanbaru;
		bool isLgpe = _pk is IAwakened;
		string effortLabel = isPla ? "奋斗等级" : isLgpe ? "觉醒值" : "努力值";
		_content.Spacing = 6;

		// Nature +/- (internal order ATK/DEF/SPE/SPA/SPD -> display H/A/B/C/D/S)
		var (up, dn) = _pk.StatAlignment.GetNatureModification();
		bool neutral = _pk.StatAlignment.IsNeutralOrInvalid(up, dn);
		int[] displayToInternal = [-1, 0, 1, 3, 4, 2];
		int NatureDir(int display)
		{
			if (neutral || display == 0)
				return 0;
			int internalIndex = displayToInternal[display];
			return internalIndex == up ? 1 : internalIndex == dn ? -1 : 0;
		}
		string NatureMark(int display) => NatureDir(display) switch
		{
			1 => " ▲",
			-1 => " ▼",
			_ => "",
		};
		// Boosted stat green, lowered stat red (name + 能力值 both).
		Color? NatureColor(int display) => NatureDir(display) switch
		{
			1 => Ui.Green,
			-1 => Ui.Accent,
			_ => null,
		};

		// Base stats （种族值） in display order H/A/B/C/D/S.
		int[] baseStats = [0, 0, 0, 0, 0, 0];
		try
		{
			var pi = _pk.PersonalInfo;
			baseStats = [pi.HP, pi.ATK, pi.DEF, pi.SPA, pi.SPD, pi.SPE];
		}
		catch { }

		bool HyperTrained(int i) => _pk is IHyperTrain ht && i switch
		{
			0 => ht.HT_HP, 1 => ht.HT_ATK, 2 => ht.HT_DEF,
			3 => ht.HT_SPA, 4 => ht.HT_SPD, _ => ht.HT_SPE,
		};

		// Table columns: 能力 | 种族值 | 个体值条+值 | 努力值条+值 | 能力值
		static Grid StatGrid() => new()
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(new GridLength(52)),
				new ColumnDefinition(new GridLength(38)),
				new ColumnDefinition(new GridLength(2, GridUnitType.Star)),
				new ColumnDefinition(new GridLength(58)),
				new ColumnDefinition(new GridLength(2, GridUnitType.Star)),
				new ColumnDefinition(new GridLength(36)),
				new ColumnDefinition(new GridLength(44)),
			},
			ColumnSpacing = 4,
		};

		var head = StatGrid();
		foreach (var (text, col) in new[] { ("", 0), ("种族值", 1), ("个体值", 2), (effortLabel, 4), ("能力值", 6) })
		{
			var label = Ui.Label(text, 12, bold: true, color: Ui.Sub);
			label.HorizontalTextAlignment = col == 6 ? TextAlignment.End : TextAlignment.Start;
			head.Add(label, col, 0);
		}
		_content.Add(head);

		var ivs = GetIVs();
		var evs = GetEVs();
		var statLabels = new Label[6];
		var sumBase = Ui.Label("", 14, bold: true);
		var sumIv = Ui.Label("", 14, bold: true);
		var sumEv = Ui.Label("", 14, bold: true);
		var sumStat = Ui.Label("", 14, bold: true);
		sumStat.HorizontalTextAlignment = TextAlignment.End;
		var evTotal = Ui.Label("", 14, bold: true);

		void RefreshComputed()
		{
			int statSum = 0;
			try
			{
				_pk.ResetPartyStats();
				var stats = _pk.GetStats(_pk.PersonalInfo);
				int[] order = [0, 1, 2, 4, 5, 3];
				for (int i = 0; i < 6; i++)
				{
					statLabels[i].Text = stats[order[i]].ToString();
					statSum += stats[order[i]];
				}
			}
			catch { }
			sumBase.Text = baseStats.Sum().ToString();
			sumIv.Text = GetIVs().Sum().ToString();
			int evSum = GetEVs().Sum();
			sumEv.Text = isPla
				? Enumerable.Range(0, 6).Sum(i => Math.Min(10, GetGV(i) + GanbaruExtensions.GetBias(GetIVs()[i]))).ToString()
				: isLgpe
					? Enumerable.Range(0, 6).Sum(GetAV).ToString()
					: evSum.ToString();
			sumStat.Text = statSum.ToString();
			if (_pk.Format > 2 && !isPla && !isLgpe)
				evTotal.Text = $"{evSum} / 510（剩余 {Math.Max(0, 510 - evSum)}）";
		}

		for (int i = 0; i < 6; i++)
		{
			int index = i;
			bool trained = HyperTrained(i);
			var row = StatGrid();
			row.HeightRequest = 30;

			var name = Ui.Label(StatNames[i] + NatureMark(i), 14, bold: true);
			if (NatureColor(i) is { } nameColor)
				name.TextColor = nameColor;
			name.VerticalTextAlignment = TextAlignment.Center;
			row.Add(name, 0, 0);

			var baseLabel = Ui.Label(baseStats[i].ToString(), 14, color: Ui.Sub);
			baseLabel.VerticalTextAlignment = TextAlignment.Center;
			row.Add(baseLabel, 1, 0);

			// Hyper-trained （极限特训）: yellow full bar, value fixed at
			// 31 and locked against dragging until the training is
			// cancelled below; a natural 31 is a blue bar. No extra
			// text (it truncated in the narrow value column).
			var ivValue = Ui.Label(
				trained ? ivMax.ToString() : ivs[i].ToString(), 13, bold: true);
			if (trained)
				ivValue.TextColor = Ui.Gold;
			ivValue.VerticalTextAlignment = TextAlignment.Center;
			var ivBar = new ValueBar(0, ivMax, trained ? ivMax : ivs[i],
				trained ? Ui.Gold : Ui.Blue, height: 18)
			{
				Editable = !trained,
			};
			ivBar.VerticalOptions = LayoutOptions.Center;
			ivBar.ValueChanged += v =>
			{
				SetIV(index, v);
				ivValue.Text = v.ToString();
				RefreshComputed();
			};
			row.Add(ivBar, 2, 0);
			row.Add(ivValue, 3, 0);

			var evValue = Ui.Label(evs[i].ToString(), 13, color: Ui.Sub);
			evValue.VerticalTextAlignment = TextAlignment.Center;
			ValueBar evBar;
			if (isPla)
			{
				// Bar shows the effective effort level (stored GV + IV
				// bias, max 10) like the game; dragging stores
				// GV = level - bias, clamped to the legal stored max.
				int bias = GanbaruExtensions.GetBias(ivs[i]);
				int level = Math.Min(10, GetGV(i) + bias);
				evValue.Text = level.ToString();
				evBar = new ValueBar(0, 10, level, Ui.Green, height: 18);
				evBar.ValueChanged += v =>
				{
					int b = GanbaruExtensions.GetBias(GetIVs()[index]);
					SetGV(index, Math.Clamp(v - b, 0, 10 - b));
					evValue.Text = Math.Min(10, GetGV(index) + b).ToString();
					RefreshComputed();
				};
			}
			else if (isLgpe)
			{
				evValue.Text = GetAV(i).ToString();
				evBar = new ValueBar(0, AwakeningUtil.AwakeningMax, GetAV(i), Ui.Green, height: 18);
				evBar.ValueChanged += v => { SetAV(index, v); evValue.Text = v.ToString(); RefreshComputed(); };
			}
			else
			{
				evBar = new ValueBar(0, evMax, evs[i], Ui.Green, height: 18);
				if (_pk.Format > 2)
				{
					// Total cap 510 while dragging: stop at the remaining amount.
					evBar.DynamicMax = () => Names.EvCapForStat(GetEVs(), index, evMax);
				}
				evBar.ValueChanged += v => { SetEV(index, v); evValue.Text = v.ToString(); RefreshComputed(); };
			}
			evBar.VerticalOptions = LayoutOptions.Center;
			row.Add(evBar, 4, 0);
			row.Add(evValue, 5, 0);

			statLabels[i] = Ui.Label("", 14, bold: true);
			if (NatureColor(i) is { } statColor)
				statLabels[i].TextColor = statColor;
			statLabels[i].HorizontalTextAlignment = TextAlignment.End;
			statLabels[i].VerticalTextAlignment = TextAlignment.Center;
			row.Add(statLabels[i], 6, 0);
			_content.Add(row);
		}

		// 合计 row (base / IV / EV / total), aligned to the columns.
		var sumRow = StatGrid();
		sumRow.Add(Ui.Label("合计", 14, bold: true), 0, 0);
		sumRow.Add(sumBase, 1, 0);
		sumRow.Add(sumIv, 3, 0);
		sumRow.Add(sumEv, 5, 0);
		sumRow.Add(sumStat, 6, 0);
		_content.Add(sumRow);

		if (_pk.Format > 2 && !isPla && !isLgpe)
			_content.Add(Ui.Row("努力值总和", evTotal));
		if (isPla)
			_content.Add(Ui.Label("奋斗等级含个体值加成，最高 10；拖动条即可调整。", 12, color: Ui.Sub));
		if (isLgpe)
			_content.Add(Ui.Label("觉醒值每项最高 200，直接加到能力值上。", 12, color: Ui.Sub));

		// Characteristic + IV potential summary (compact, one line)
		try
		{
			int characteristic = _pk.Characteristic;
			string potential = _pk.PotentialRating switch
			{
				3 => "潜力：最棒",
				2 => "潜力：了不起",
				1 => "潜力：相当好",
				_ => "潜力：还行",
			};
			_content.Add(Ui.Label(
				characteristic >= 0 ? $"{potential} · 个性编号 {characteristic}" : potential,
				12, color: Ui.Sub));
		}
		catch { }

		// Per-game adjustment on the stats page: SV 太晶属性， SwSh 极巨化等级.
		if (_pk is ITeraType tera)
		{
			_content.Add(Ui.Label("太晶属性", 16, bold: true));
			string TeraName(int type) => type == TeraTypeUtil.Stellar
				? "星晶"
				: Names.TypeName(type);
			List<PickerItem> TeraItems(bool includeFollow)
			{
				var items = new List<PickerItem>();
				if (includeFollow)
					items.Add(new PickerItem(TeraTypeUtil.OverrideNone, "跟随原始"));
				for (int t = 0; t <= TeraTypeUtil.MaxType; t++)
					items.Add(new PickerItem(t, Names.TypeName(t)));
				items.Add(new PickerItem(TeraTypeUtil.Stellar, "星晶"));
				return items;
			}
			_content.Add(Ui.ValueRow("原始太晶属性", TeraName((byte)tera.TeraTypeOriginal), async () =>
				await PickAsync("选择原始太晶属性", TeraItems(false),
					id => tera.TeraTypeOriginal = (MoveType)id)));
			byte overrideType = (byte)tera.TeraTypeOverride;
			_content.Add(Ui.ValueRow("修正太晶属性",
				overrideType == TeraTypeUtil.OverrideNone ? "跟随原始" : TeraName(overrideType),
				async () => await PickAsync("选择修正太晶属性", TeraItems(true),
					id => tera.TeraTypeOverride = (MoveType)id)));
		}
		if (_pk is IDynamaxLevel dynamax)
		{
			_content.Add(Ui.Label("极巨化", 16, bold: true));
			var levelBar = new ValueBar(0, 10, dynamax.DynamaxLevel, Ui.Accent, height: 18);
			var levelValue = Ui.Label(dynamax.DynamaxLevel.ToString(), 14, bold: true);
			levelValue.WidthRequest = 36;
			levelValue.VerticalTextAlignment = TextAlignment.Center;
			levelBar.ValueChanged += v =>
			{
				dynamax.DynamaxLevel = (byte)v;
				levelValue.Text = v.ToString();
			};
			var levelRow = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Auto),
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Auto),
				},
				ColumnSpacing = 8,
			};
			var levelName = Ui.Label("极巨化等级（0–10）", 14);
			levelName.VerticalTextAlignment = TextAlignment.Center;
			levelRow.Add(levelName, 0, 0);
			levelRow.Add(levelBar, 1, 0);
			levelRow.Add(levelValue, 2, 0);
			_content.Add(Ui.CardView(levelRow, 12));
		}

		if (_pk is IHyperTrain ht)
		{
			// Collapsible 王冠训练： collapsed by default so the whole page
			// fits. Expand/collapse rebuilds the tab from _hyperExpanded
			// instead of toggling IsVisible in place, which stacked the
			// switches over the buttons below on device.
			var htBody = new VerticalStackLayout { Spacing = 6 };
			string[] htNames = ["HP", "攻击", "防御", "特攻", "特防", "速度"];
			var hyperTrainable = Names.HyperTrainableStats(_pk);
			for (int i = 0; i < 6; i++)
			{
				int index = i;
				bool current = HyperTrained(i);
				// Natural IV already 31 = maxed, cannot hyper-train:
				// switch disabled/greyed (unless already trained, so it
				// can still be cancelled).
				bool canTrain = current || hyperTrainable[i];
				var sw = new Switch
				{
					IsToggled = current,
					OnColor = Ui.Accent,
					IsEnabled = canTrain,
					Opacity = canTrain ? 1 : 0.35,
				};
				sw.Toggled += (_, e) =>
				{
					switch (index)
					{
						case 0: ht.HT_HP = e.Value; break;
						case 1: ht.HT_ATK = e.Value; break;
						case 2: ht.HT_DEF = e.Value; break;
						case 3: ht.HT_SPA = e.Value; break;
						case 4: ht.HT_SPD = e.Value; break;
						case 5: ht.HT_SPE = e.Value; break;
					}
					// Rebuild so the IV bar turns yellow+locked / back to
					// blue+editable; _hyperExpanded keeps this section open.
					Rebuild();
				};
				htBody.Add(Ui.Row(canTrain ? htNames[i]
					: $"{htNames[i]}（个体31，不可特训）", sw));
			}
			int htCount = new[] { ht.HT_HP, ht.HT_ATK, ht.HT_DEF, ht.HT_SPA, ht.HT_SPD, ht.HT_SPE }.Count(v => v);
			string htSummary = htCount == 0 ? "未使用" : $"已特训 {htCount} 项";
			var header = Ui.ValueRow("王冠训练（极限特训）",
				$"{htSummary} {(_hyperExpanded ? "⌄" : "›")}", () =>
			{
				Ui.Haptic();
				_hyperExpanded = !_hyperExpanded;
				Rebuild();
				return Task.CompletedTask;
			});
			_content.Add(header);
			if (_hyperExpanded)
				_content.Add(htBody);
		}

		var buttons = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 10,
		};
		var sixV = Ui.Button("一键 6V");
		sixV.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			string? note = ApplySixV(ivMax);
			Rebuild();
			if (note is not null)
				await DisplayAlert("一键 6V", note, "好");
		};
		var clearEv = Ui.Button(isPla ? "奋斗等级清零" : isLgpe ? "觉醒值清零" : "努力值清零");
		clearEv.Clicked += (_, _) =>
		{
			Ui.Haptic();
			for (int i = 0; i < 6; i++)
			{
				if (isPla) SetGV(i, 0);
				else if (isLgpe) SetAV(i, 0);
				else SetEV(i, 0);
			}
			Rebuild();
		};
		buttons.Add(sixV, 0, 0);
		buttons.Add(clearEv, 1, 0);
		_content.Add(buttons);

		if (isPla && _pk is IGanbaru ganbaru)
		{
			var maxGv = Ui.Button("奋斗等级全满");
			maxGv.Clicked += (_, _) =>
			{
				Ui.Haptic();
				ganbaru.SetSuggestedGanbaruValues(_pk);
				Rebuild();
			};
			_content.Add(maxGv);
		}
		if (isLgpe && _pk is IAwakened awakened)
		{
			var avButtons = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
				ColumnSpacing = 10,
			};
			var maxAv = Ui.Button("觉醒力量（全满）");
			maxAv.Clicked += (_, _) =>
			{
				Ui.Haptic();
				awakened.AwakeningMaximize();
				Rebuild();
			};
			var randomAv = Ui.Button("随机觉醒值");
			randomAv.Clicked += (_, _) =>
			{
				Ui.Haptic();
				awakened.AwakeningSetRandom();
				Rebuild();
			};
			avButtons.Add(maxAv, 0, 0);
			avButtons.Add(randomAv, 1, 0);
			_content.Add(avButtons);
		}

		RefreshComputed();
	}


	// ---- 招式 ----

	private ushort GetMove(int i) => i switch { 0 => _pk.Move1, 1 => _pk.Move2, 2 => _pk.Move3, _ => _pk.Move4 };
	private void SetMove(int i, ushort v)
	{
		switch (i)
		{
			case 0: _pk.Move1 = v; break;
			case 1: _pk.Move2 = v; break;
			case 2: _pk.Move3 = v; break;
			case 3: _pk.Move4 = v; break;
		}
		_pk.HealPP();
	}
	private int GetPPUps(int i) => i switch { 0 => _pk.Move1_PPUps, 1 => _pk.Move2_PPUps, 2 => _pk.Move3_PPUps, _ => _pk.Move4_PPUps };
	private void SetPPUps(int i, int v)
	{
		switch (i)
		{
			case 0: _pk.Move1_PPUps = v; break;
			case 1: _pk.Move2_PPUps = v; break;
			case 2: _pk.Move3_PPUps = v; break;
			case 3: _pk.Move4_PPUps = v; break;
		}
		_pk.HealPP();
	}
	private int GetPP(int i) => i switch { 0 => _pk.Move1_PP, 1 => _pk.Move2_PP, 2 => _pk.Move3_PP, _ => _pk.Move4_PP };

	private List<PickerItem> MoveItems(bool includeNone = true)
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxMoveID, Names.Zh.movelist.Length - 1);
		var learnable = Names.LearnableMoves(_pk, sav);
		var items = new List<PickerItem>();
		if (includeNone)
			items.Add(new PickerItem(0, "（无）"));
		for (ushort i = 1; i <= max; i++)
		{
			if (!string.IsNullOrEmpty(Names.Zh.movelist[i]))
				items.Add(new PickerItem(i, Names.Move(i), $"#{i}", Highlight: Names.CanLearn(learnable, i)));
		}
		return items;
	}

	private int GetMaxPP(int i)
	{
		try { return _pk.GetMovePP(GetMove(i), GetPPUps(i)); }
		catch { return GetPP(i); }
	}

	/// <summary>
	/// One compact row per move: fixed 招式1-4 label, name (green = learnable,
	/// no extra text), PP dropdown button on the right. The dropdown options
	/// float in the page overlay over the rows below; rows never shift.
	/// </summary>
	private Border MoveRow(int index, bool relearn)
	{
		ushort move = relearn
			? index switch { 0 => _pk.RelearnMove1, 1 => _pk.RelearnMove2, 2 => _pk.RelearnMove3, _ => _pk.RelearnMove4 }
			: GetMove(index);
		var learnable = Names.LearnableMoves(_pk, SaveSession.Save);
		bool canLearn = move != 0 && Names.CanLearn(learnable, move);

		var slotLabel = Ui.Label(relearn ? $"遗传{index + 1}" : $"招式{index + 1}", 13, color: Ui.Sub);
		slotLabel.VerticalTextAlignment = TextAlignment.Center;
		slotLabel.WidthRequest = 52;

		var nameLabel = Ui.Label(Names.Move(move), 15, bold: canLearn);
		if (canLearn)
			nameLabel.TextColor = Ui.Green;
		nameLabel.VerticalTextAlignment = TextAlignment.Center;
		nameLabel.LineBreakMode = LineBreakMode.TailTruncation;

		var chevron = Ui.Label("›", 18, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;

		bool showPlus = !relearn && _pk is IPlusRecord;
		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		grid.Add(slotLabel, 0, 0);
		grid.Add(nameLabel, 1, 0);

		Border card = null!;
		if (showPlus)
		{
			// Z-A 加强招式 toggle for this slot's move.
			bool plusOn = Names.GetPlusFlag(_pk, move);
			var plusButton = Ui.Button(plusOn ? "加强 ✓" : "加强", small: true);
			plusButton.IsEnabled = move != 0;
			if (plusOn)
			{
				plusButton.BackgroundColor = Ui.Green;
				plusButton.TextColor = Colors.White;
			}
			plusButton.VerticalOptions = LayoutOptions.Center;
			plusButton.Clicked += (_, _) =>
			{
				Ui.Haptic();
				Names.SetPlusFlag(_pk, move, !Names.GetPlusFlag(_pk, move));
				Rebuild();
			};
			grid.Add(plusButton, 2, 0);
		}
		if (!relearn)
		{
			var ppButton = Ui.Button($"PP {GetPP(index)}/{GetMaxPP(index)} ▾", small: true);
			ppButton.IsEnabled = move != 0;
			ppButton.VerticalOptions = LayoutOptions.Center;
			ppButton.Clicked += (_, _) => ShowPPDropdown(index, card);
			grid.Add(ppButton, 3, 0);
		}
		grid.Add(chevron, 4, 0);
		card = Ui.CardView(grid, 12);

		// Tap targets for picking the move: label + name + chevron only, so the
		// PP dropdown button never also opens the move picker.
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) =>
		{
			HideOverlay();
			await PickAsync(relearn ? $"选择遗传招式 {index + 1}" : $"选择招式 {index + 1}",
				MoveItems(), id =>
				{
					if (relearn)
					{
						switch (index)
						{
							case 0: _pk.RelearnMove1 = (ushort)id; break;
							case 1: _pk.RelearnMove2 = (ushort)id; break;
							case 2: _pk.RelearnMove3 = (ushort)id; break;
							case 3: _pk.RelearnMove4 = (ushort)id; break;
						}
					}
					else
					{
						SetMove(index, (ushort)id);
					}
				});
		};
		slotLabel.GestureRecognizers.Add(tap);
		nameLabel.GestureRecognizers.Add(tap);
		chevron.GestureRecognizers.Add(tap);
		return card;
	}

	/// <summary>Floating PP-up options: base PP scaled by 0-3 PP Ups.</summary>
	private void ShowPPDropdown(int index, View anchor)
	{
		ushort move = GetMove(index);
		if (move == 0)
			return;
		int currentUps = GetPPUps(index);
		var stack = new VerticalStackLayout { Spacing = 2 };
		for (int ups = 0; ups <= 3; ups++)
		{
			int captured = ups;
			// PKHeX.Core: GetMovePP = basePP * (5 + ups) / 5
			// e.g. base 8 -> 8/9/11/12, base 20 -> 20/24/28/32.
			int value = _pk.GetMovePP(move, ups);
			var row = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
				Padding = new Thickness(10, 8),
			};
			var text = Ui.Label(ups == 0 ? $"{value}/{value}  默认" : $"{value}/{value}  PP提升+{ups}",
				15, bold: ups == currentUps);
			if (ups == currentUps)
				text.TextColor = Ui.Green;
			row.Add(text, 0, 0);
			if (ups == currentUps)
			{
				var check = Ui.Label("✓", 15, bold: true);
				check.TextColor = Ui.Green;
				row.Add(check, 1, 0);
			}
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) =>
			{
				// Sets PP Ups and heals current PP to the new maximum.
				SetPPUps(index, captured);
				HideOverlay();
				Rebuild();
			};
			row.GestureRecognizers.Add(tap);
			stack.Add(row);
		}
		var panel = Ui.CardView(stack, 6);
		const double width = 210;
		var (x, y) = AnchorBelow(anchor, width, 190, alignRight: true);
		ShowOverlay(panel, x, y, width);
	}

	private void BuildMoves()
	{
		_content.Spacing = 8;
		_content.Add(Ui.Label("当前招式（绿色 = 能合法学会）", 16, bold: true));
		for (int i = 0; i < 4; i++)
			_content.Add(MoveRow(i, relearn: false));

		var suggest = Ui.Button("填入推荐招式");
		suggest.Clicked += async (_, _) =>
		{
			try
			{
				var la = new LegalityAnalysis(_pk, SaveSession.EnsureLoaded().Personal,
					_isParty ? StorageSlotType.Party : StorageSlotType.Box);
				Span<ushort> moves = stackalloc ushort[4];
				la.GetSuggestedCurrentMoves(moves);
				for (int i = 0; i < 4; i++)
					SetMove(i, moves[i]);
				Rebuild();
			}
			catch (Exception ex)
			{
				await DisplayAlert("无法生成推荐招式", ex.Message, "好");
			}
		};
		_content.Add(suggest);

		var recordButtons = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 10,
		};
		if (_pk is IPlusRecord)
		{
			var plusPick = Ui.Button("加强招式自选");
			plusPick.Clicked += (_, _) =>
			{
				Ui.Haptic();
				ShowMoveRecordList("加强招式记录器", Names.PlusRecordEntries(_pk), plusPick);
			};
			var plusAll = Ui.Button("一键加强招式");
			plusAll.Clicked += async (_, _) =>
			{
				Ui.Haptic();
				int count = Names.ApplyLegalPlusFlags(_pk);
				Rebuild();
				await DisplayAlert("一键加强招式", $"已设置 {count} 个加强招式标志。", "好");
			};
			recordButtons.Add(plusPick, 0, 0);
			recordButtons.Add(plusAll, 1, 0);
		}
		else
		{
			var relearnPick = Ui.Button("回忆招式自选");
			relearnPick.Clicked += async (_, _) =>
			{
				Ui.Haptic();
				var entries = Names.RelearnRecordEntries(_pk);
				if (entries.Count == 0)
				{
					await DisplayAlert("回忆招式自选", "这个版本没有可自选的回忆招式记录。", "好");
					return;
				}
				ShowMoveRecordList("回忆招式记录器", entries, relearnPick);
			};
			var relearnAll = Ui.Button("一键回忆招式");
			relearnAll.Clicked += async (_, _) =>
			{
				Ui.Haptic();
				string message = Names.UnlockAllRelearn(_pk);
				Rebuild();
				await DisplayAlert("一键回忆招式", message, "好");
			};
			recordButtons.Add(relearnPick, 0, 0);
			recordButtons.Add(relearnAll, 1, 0);
		}
		_content.Add(recordButtons);

		if (_pk.Format >= 6)
		{
			_content.Add(Ui.Label("遗传 / 回忆招式", 16, bold: true));
			for (int i = 0; i < 4; i++)
				_content.Add(MoveRow(i, relearn: true));
		}
	}

	// Standard type colors for the move-record type chips.
	private static readonly string[] TypeColors =
	[
		"#A8A77A", "#EE8130", "#6390F0", "#F7D02C", "#7AC74C", "#96D9D6",
		"#C22E28", "#A33EA1", "#E2BF65", "#A98FF3", "#F95587", "#A6B91A",
		"#B6A136", "#735797", "#6F35FC", "#705746", "#B7B7CE", "#D685AD",
	];

	/// <summary>
	/// 加强/回忆招式记录器 self-select list (pkhex.cn style): checkbox,
	/// index, type chip, move name; green tint = learnable/legal,
	/// red tint = not. Search filters by name/index. Tapping a row
	/// toggles its flag immediately.
	/// </summary>
	private void ShowMoveRecordList(string title,
		List<Names.MoveRecordEntry> entries, View anchor)
	{
		var countLabel = Ui.Label("", 14, color: Ui.Sub);
		void RefreshCount() =>
			countLabel.Text = $"已选 {entries.Count(e => e.Get())} / {entries.Count}（绿色可学，红色不可学）";
		RefreshCount();
		var header = Ui.Label(title, 16, bold: true);
		var search = Ui.Entry("", "搜索招式名 / 编号");
		var list = new VerticalStackLayout { Spacing = 2 };

		void BuildRows(string filter)
		{
			list.Children.Clear();
			foreach (var entry in entries)
			{
				string moveName = Names.Move(entry.Move);
				if (filter.Length > 0
					&& !moveName.Contains(filter, StringComparison.OrdinalIgnoreCase)
					&& !entry.Index.ToString("000").Contains(filter))
					continue;
				var captured = entry;
				var check = Ui.Label(captured.Get() ? "☑" : "☐", 18, bold: true);
				check.TextColor = captured.Legal ? Ui.Green : Ui.Accent;
				check.WidthRequest = 30;
				check.HorizontalTextAlignment = TextAlignment.Center;
				check.VerticalTextAlignment = TextAlignment.Center;

				var indexLabel = Ui.Label(captured.Index.ToString("000"), 13, color: Ui.Sub);
				indexLabel.WidthRequest = 36;
				indexLabel.VerticalTextAlignment = TextAlignment.Center;

				int type = 0;
				try { type = MoveInfo.GetType(captured.Move, _pk.Context); } catch { }
				var typeLabel = Ui.Label(Names.TypeName(type), 12, bold: true);
				typeLabel.TextColor = Colors.White;
				typeLabel.HorizontalTextAlignment = TextAlignment.Center;
				typeLabel.VerticalTextAlignment = TextAlignment.Center;
				var typeChip = new Border
				{
					Content = typeLabel,
					WidthRequest = 44,
					HeightRequest = 26,
					Padding = 0,
					StrokeThickness = 0,
					StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
					BackgroundColor = Color.FromArgb(
						TypeColors[Math.Clamp(type, 0, TypeColors.Length - 1)]),
					VerticalOptions = LayoutOptions.Center,
				};

				var name = Ui.Label(moveName, 15, bold: captured.Get());
				name.VerticalTextAlignment = TextAlignment.Center;

				var row = new HorizontalStackLayout
				{
					Spacing = 6,
					Padding = new Thickness(6, 6),
				};
				row.Themed(VisualElement.BackgroundColorProperty,
					captured.Legal ? Ui.LegalBg : Ui.IllegalBg);
				row.Add(check);
				row.Add(indexLabel);
				row.Add(typeChip);
				row.Add(name);
				var tap = new TapGestureRecognizer();
				tap.Tapped += (_, _) =>
				{
					bool now = !captured.Get();
					captured.Set(now);
					check.Text = now ? "☑" : "☐";
					name.FontAttributes = now ? FontAttributes.Bold : FontAttributes.None;
					RefreshCount();
					Ui.Haptic();
				};
				row.GestureRecognizers.Add(tap);
				list.Add(row);
			}
			if (list.Children.Count == 0)
				list.Add(Ui.Label("没有符合的招式。", 14, color: Ui.Sub));
		}
		BuildRows("");
		search.TextChanged += (_, e) => BuildRows(e.NewTextValue?.Trim() ?? "");

		// Desktop-style footer: 获得全部 (legal ones) / 全部清除 / 完成.
		var footer = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var getAll = Ui.Button("获得全部", small: true);
		getAll.Clicked += (_, _) =>
		{
			Ui.Haptic();
			foreach (var entry in entries)
				entry.Set(entry.Legal);
			BuildRows(search.Text?.Trim() ?? "");
			RefreshCount();
		};
		var clearAll = Ui.Button("全部清除", small: true);
		clearAll.Clicked += (_, _) =>
		{
			Ui.Haptic();
			foreach (var entry in entries)
				entry.Set(false);
			BuildRows(search.Text?.Trim() ?? "");
			RefreshCount();
		};
		var done = Ui.Button("完成", primary: true, small: true);
		done.Clicked += (_, _) => HideOverlay();
		footer.Add(getAll, 0, 0);
		footer.Add(clearAll, 1, 0);
		footer.Add(done, 2, 0);
		var panelStack = new VerticalStackLayout { Spacing = 8 };
		panelStack.Add(header);
		panelStack.Add(countLabel);
		panelStack.Add(search);
		panelStack.Add(new ScrollView { Content = list, HeightRequest = 400 });
		panelStack.Add(footer);
		var panel = Ui.CardView(panelStack, 12);

		double pageWidth = Width > 0 ? Width : 390;
		double width = pageWidth - 32;
		var (x, y) = AnchorBelow(anchor, width, 560);
		ShowOverlay(panel, x, y, width, onClose: Rebuild);
	}


	// ---- 体貌 ----

	// Context of the opened save (falls back to the PKM's own context).
	// Per-game features key off this + the PKM type; there is no selector.
	private EntityContext SaveContext => SaveSession.Save?.Version.Context ?? _pk.Context;
	private bool InContext(EntityContext context) => SaveContext == context || _pk.Context == context;

	/// <summary>
	/// 体貌 (desktop Cosmetic): 来源标记 (colored origin-game icon), 体型 scalars with
	/// actual size + size class, 奖章 editor, 证章， 训练家回忆， 华丽大赛，
	/// plus per-game rows (PLA/Z-A 头目/王， LGPE 心情/干劲/CP).
	/// </summary>
	private void BuildCosmetic()
	{
		BuildMarkingsSection();

		_content.Add(Ui.Label("体型", 16, bold: true));
		bool any = false;
		if (_pk is IScaledSize scaled)
		{
			any = true;
			_content.Add(NumRow("身高标量 (0–255)", scaled.HeightScalar, 0, 255,
				v => { if (v != scaled.HeightScalar) { scaled.HeightScalar = (byte)v; Rebuild(); } }));
			_content.Add(NumRow("体重标量 (0–255)", scaled.WeightScalar, 0, 255,
				v => { if (v != scaled.WeightScalar) { scaled.WeightScalar = (byte)v; Rebuild(); } }));
		}
		if (_pk is IScaledSize3 scale3)
		{
			any = true;
			_content.Add(NumRow("体型标量 (0–255)", scale3.Scale, 0, 255,
				v => { if (v != scale3.Scale) { scale3.Scale = (byte)v; Rebuild(); } }));
		}
		if (any)
		{
			// Size class (XXXS..XXXL) from the height/scale scalar, using
			// PKHeX.Core's own thresholds; actual height/weight when the
			// format can calculate them.
			byte scalar = _pk is IScaledSize s ? s.HeightScalar
				: _pk is IScaledSize3 s3 ? s3.Scale : (byte)0;
			string sizeClass = PokeSizeDetailedUtil.GetSizeRating(scalar).ToString();
			string actual = "";
			if (_pk is IScaledSizeValue sized)
			{
				try
				{
					actual = $" · 实际身高约 {sized.CalcHeightAbsolute:0.00} m"
						+ $" · 实际体重约 {sized.CalcWeightAbsolute:0.0} kg";
				}
				catch { }
			}
			var note = Ui.Label($"体型等级 {sizeClass}{actual}", 13, color: Ui.Sub);
			note.LineBreakMode = LineBreakMode.WordWrap;
			_content.Add(note);
		}
		else
		{
			_content.Add(Ui.Label("这个世代没有体型标量字段。", 14, color: Ui.Sub));
		}

		if (_pk is IAlpha alpha)
			_content.Add(SwitchRow("头目", alpha.IsAlpha, v =>
			{
				alpha.IsAlpha = v;
				if (v)
					Names.ApplyAlphaScalars(_pk);
				RefreshHeader();
				Rebuild();
			}));
		if (_pk is INoble noble)
			_content.Add(SwitchRow("王", noble.IsNoble, v => noble.IsNoble = v));

		if (_pk is PB7 pb7)
		{
			_content.Add(Ui.Label("心情 / 干劲 / CP", 16, bold: true));
			_content.Add(NumRow("心情 (0–255)", pb7.Mood, 0, 255, v => pb7.Mood = (byte)v));
			_content.Add(NumRow("干劲 (0–255)", pb7.Spirit, 0, 255, v => pb7.Spirit = (byte)v));
			_content.Add(NumRow("CP", pb7.Stat_CP, 0, 10000, v => pb7.Stat_CP = v));
			var resetCp = Ui.Button("按当前数值重算 CP", small: true);
			resetCp.Clicked += (_, _) => { Ui.Haptic(); pb7.ResetCP(); Rebuild(); };
			_content.Add(resetCp);
		}

		BuildRibbonsSection();
		BuildMarksSection();

		if (_pk is ITrainerMemories memories)
			BuildMemories(memories);

		if (_pk is IContestStats contest)
		{
			_content.Add(Ui.Label("华丽大赛数值", 16, bold: true));
			_content.Add(NumRow("帅气", contest.ContestCool, 0, 255, v => contest.ContestCool = (byte)v));
			_content.Add(NumRow("美丽", contest.ContestBeauty, 0, 255, v => contest.ContestBeauty = (byte)v));
			_content.Add(NumRow("可爱", contest.ContestCute, 0, 255, v => contest.ContestCute = (byte)v));
			_content.Add(NumRow("聪明", contest.ContestSmart, 0, 255, v => contest.ContestSmart = (byte)v));
			_content.Add(NumRow("强壮", contest.ContestTough, 0, 255, v => contest.ContestTough = (byte)v));
			_content.Add(NumRow("光泽", contest.ContestSheen, 0, 255, v => contest.ContestSheen = (byte)v));
		}
	}

	// ---- 来源标记 (origin mark) ----
	// The marking shown here is the Pokémon's own origin-game mark
	// (OriginMarkUtil over its Version), NOT the current save game.
	// Colored original-shape icons are embedded in OriginMarkIcons;
	// generations that never had an origin mark (Gen3-5 originals)
	// and HOME use colored abbreviation badges instead. There is no
	// box-marking shape row (○△□♡☆◇) anymore.

	private sealed record OriginOption(
		OriginMark Mark, int Generation, string Label, string Detail,
		GameVersion Version, string Badge, string Color);

	private static readonly OriginOption[] OriginOptions =
	[
		new(OriginMark.GameBoy, 1, "初代 / 第2世代 VC", "红 / 绿 / 蓝 / 黄 / 金 / 银 / 水晶（VC）", GameVersion.RD, "GB", "#7A8450"),
		new(OriginMark.None, 3, "第3世代", "红宝石 / 蓝宝石 / 绿宝石 / 火红 / 叶绿", GameVersion.E, "G3", "#D35400"),
		new(OriginMark.GameBoyAdvance, 3, "第3世代 VC", "火红 / 叶绿（Switch VC）", GameVersion.FRX, "GBA", "#3F51B5"),
		new(OriginMark.None, 4, "第4世代", "钻石 / 珍珠 / 白金 / 心金 / 魂银", GameVersion.Pt, "G4", "#2471A3"),
		new(OriginMark.None, 5, "第5世代", "黑 / 白 / 黑2 / 白2", GameVersion.W, "G5", "#424242"),
		new(OriginMark.Gen6Pentagon, 6, "第6世代", "X / Y / 欧米伽红宝石 / 阿尔法蓝宝石", GameVersion.X, "G6", "#1E88C7"),
		new(OriginMark.Gen7Clover, 7, "第7世代", "太阳 / 月亮 / 究极之日 / 究极之月", GameVersion.SN, "G7", "#EA7B1E"),
		new(OriginMark.LetsGo, 7, "去吧！皮卡丘 / 伊布", "Let's Go", GameVersion.GP, "LGPE", "#D9A400"),
		new(OriginMark.GO, 0, "Pokémon GO", "GO", GameVersion.GO, "GO", "#0E9BB5"),
		new(OriginMark.Gen8Galar, 8, "剑 / 盾", "伽勒尔", GameVersion.SW, "G8", "#C21847"),
		new(OriginMark.Gen8Trio, 8, "晶灿钻石 / 明亮珍珠", "神奥重制", GameVersion.BD, "BDSP", "#E06BA7"),
		new(OriginMark.Gen8Arc, 8, "传说 阿尔宙斯", "洗翠", GameVersion.PLA, "PLA", "#4A7C9B"),
		new(OriginMark.Gen9Paldea, 9, "朱 / 紫", "帕底亚", GameVersion.SL, "SV", "#9333A6"),
		new(OriginMark.Gen9ZA, 9, "传说 Z-A", "密阿雷市", GameVersion.ZA, "ZA", "#00A651"),
	];

	/// <summary>Origin option matching this Pokémon's own origin.</summary>
	private OriginOption CurrentOriginOption()
	{
		var mark = OriginMarkUtil.GetOriginMark(_pk);
		if (mark != OriginMark.None)
			return OriginOptions.First(o => o.Mark == mark);
		// No origin mark: Gen1/2 originals and Gen3-5, by generation.
		return _pk.Generation switch
		{
			1 => new OriginOption(OriginMark.None, 1, "第1世代", "红 / 绿 / 蓝 / 黄", GameVersion.RBY, "GB", "#7A8450"),
			2 => new OriginOption(OriginMark.None, 2, "第2世代", "金 / 银 / 水晶", GameVersion.GSC, "GBC", "#8E6BA8"),
			3 or 4 or 5 => OriginOptions.First(o => o.Mark == OriginMark.None && o.Generation == _pk.Generation),
			_ => new OriginOption(OriginMark.None, 0, "无来源标记", "未知来源", _pk.Version, "—", "#8A8A8A"),
		};
	}

	private bool IsCurrentOrigin(OriginOption option)
	{
		var mark = OriginMarkUtil.GetOriginMark(_pk);
		if (option.Mark != OriginMark.None)
			return option.Mark == mark;
		return mark == OriginMark.None && option.Generation == _pk.Generation;
	}

	/// <summary>True when this format actually stores the given origin
	/// version (Gen1/2 formats have a fixed Version, GC formats remap).</summary>
	private bool CanSetOrigin(GameVersion version)
	{
		try
		{
			var clone = _pk.Clone();
			clone.Version = version;
			return clone.Version == version;
		}
		catch { return false; }
	}

	/// <summary>Colored origin icon (original shape), or a colored
	/// abbreviation badge for generations without an origin mark.</summary>
	private static View OriginMarkView(OriginOption option, double size)
	{
		if (option.Mark != OriginMark.None
			&& OriginMarkIcons.Base64.TryGetValue(option.Mark.ToString(), out var b64))
		{
			var bytes = Convert.FromBase64String(b64);
			return new Image
			{
				WidthRequest = size,
				HeightRequest = size,
				Aspect = Aspect.AspectFit,
				VerticalOptions = LayoutOptions.Center,
				Source = ImageSource.FromStream(() => new MemoryStream(bytes)),
			};
		}
		return AbbreviationBadge(option.Badge, option.Color, size);
	}

	private static Border AbbreviationBadge(string text, string color, double size)
	{
		var label = new Label
		{
			Text = text,
			FontSize = Math.Max(9, Math.Min(size * 0.36, size * 1.35 / Math.Max(1, text.Length))),
			FontAttributes = FontAttributes.Bold,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
		};
		return new Border
		{
			Content = label,
			WidthRequest = size,
			HeightRequest = size,
			Padding = 0,
			StrokeThickness = 0,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = size * 0.25 },
			BackgroundColor = Color.FromArgb(color),
			VerticalOptions = LayoutOptions.Center,
		};
	}

	private void BuildMarkingsSection()
	{
		_content.Add(Ui.Label("来源标记", 16, bold: true));
		var option = CurrentOriginOption();
		bool editable = OriginOptions.Any(o => !IsCurrentOrigin(o) && CanSetOrigin(o.Version));

		var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label(option.Label, 15, bold: true));
		texts.Add(Ui.Label($"来源游戏：{Names.VersionName(_pk.Version)}", 12, color: Ui.Sub));
		var right = new HorizontalStackLayout { Spacing = 8 };
		right.Add(OriginMarkView(option, 36));
		right.Add(texts);
		// HOME is not an origin game (transferred Pokémon keep their
		// origin mark); show it as an extra badge when a HOME tracker
		// is present.
		if (_pk is IHomeTrack { Tracker: not 0 })
			right.Add(AbbreviationBadge("HOME", "#E3350D", 36));
		if (editable)
		{
			var chevron = Ui.Label("›", 18, color: Ui.Sub);
			chevron.VerticalTextAlignment = TextAlignment.Center;
			right.Add(chevron);
		}
		var row = Ui.Row("来源标记", right);
		if (editable)
		{
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) => { Ui.Haptic(); ShowOriginMarkPicker(); };
			row.GestureRecognizers.Add(tap);
		}
		_content.Add(row);
		var note = Ui.Label(editable
			? "按宝可梦自身的来源游戏显示，与当前存档无关；点按可修改来源标记。"
			: "按宝可梦自身的来源游戏显示，与当前存档无关；当前格式来源固定，不可修改。",
			12, color: Ui.Sub);
		note.LineBreakMode = LineBreakMode.WordWrap;
		_content.Add(note);
	}

	/// <summary>
	/// Origin-mark selector: every generation's colored icon/badge,
	/// current origin checked. Picking one sets the Pokémon's Version
	/// to that origin's representative game (exact version can still
	/// be changed on the 相遇 tab); origins this format cannot store
	/// are dimmed.
	/// </summary>
	private void ShowOriginMarkPicker()
	{
		var warning = Ui.Label("", 14);
		warning.TextColor = Colors.OrangeRed;
		warning.LineBreakMode = LineBreakMode.WordWrap;
		warning.IsVisible = false;
		var list = new VerticalStackLayout { Spacing = 2 };
		foreach (var option in OriginOptions)
		{
			var captured = option;
			bool current = IsCurrentOrigin(captured);
			bool canSet = CanSetOrigin(captured.Version);
			var check = Ui.Label(current ? "✓" : "", 16, bold: true);
			check.TextColor = Ui.Green;
			check.WidthRequest = 24;
			check.HorizontalTextAlignment = TextAlignment.Center;
			check.VerticalTextAlignment = TextAlignment.Center;
			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			texts.Add(Ui.Label(captured.Label, 15, bold: current));
			texts.Add(Ui.Label(captured.Detail, 12, color: Ui.Sub));
			var itemRow = new HorizontalStackLayout
			{
				Spacing = 8,
				Padding = new Thickness(6, 6),
				Opacity = canSet || current ? 1 : 0.4,
			};
			if (current)
				itemRow.Themed(VisualElement.BackgroundColorProperty, Ui.LegalBg);
			itemRow.Add(check);
			itemRow.Add(OriginMarkView(captured, 32));
			itemRow.Add(texts);
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) =>
			{
				Ui.Haptic();
				if (current)
				{
					HideOverlay();
					return;
				}
				if (!canSet)
				{
					warning.Text = "⚠ 当前格式不能设置这个来源标记。";
					warning.IsVisible = true;
					return;
				}
				var old = _pk.Version;
				try { _pk.Version = captured.Version; } catch { }
				if (_pk.Version != captured.Version)
				{
					try { _pk.Version = old; } catch { }
					warning.Text = "⚠ 当前格式不能设置这个来源标记。";
					warning.IsVisible = true;
					return;
				}
				HideOverlay();
			};
			itemRow.GestureRecognizers.Add(tap);
			list.Add(itemRow);
		}
		// HOME row: informational only, HOME keeps the origin mark.
		bool hasHome = _pk is IHomeTrack { Tracker: not 0 };
		var homeCheck = Ui.Label(hasHome ? "✓" : "", 16, bold: true);
		homeCheck.TextColor = Ui.Green;
		homeCheck.WidthRequest = 24;
		homeCheck.HorizontalTextAlignment = TextAlignment.Center;
		homeCheck.VerticalTextAlignment = TextAlignment.Center;
		var homeTexts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
		homeTexts.Add(Ui.Label("Pokémon HOME", 15, bold: hasHome));
		homeTexts.Add(Ui.Label(hasHome
			? "已经过 HOME（有追踪码），来源标记保持原游戏"
			: "经 HOME 传输时保留原来源标记，追踪码在「初训家·杂项」", 12, color: Ui.Sub));
		var homeRow = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(6, 6) };
		homeRow.Add(homeCheck);
		homeRow.Add(AbbreviationBadge("HOME", "#E3350D", 32));
		homeRow.Add(homeTexts);
		list.Add(homeRow);

		var header = Ui.Label("来源标记（点选修改）", 16, bold: true);
		var sub = Ui.Label("修改来源标记会同时修改来源游戏，可能影响合法性；具体版本可在「相遇」页改。", 12, color: Ui.Sub);
		sub.LineBreakMode = LineBreakMode.WordWrap;
		var done = Ui.Button("完成", primary: true, small: true);
		done.Clicked += (_, _) => HideOverlay();
		var panelStack = new VerticalStackLayout { Spacing = 8 };
		panelStack.Add(header);
		panelStack.Add(sub);
		panelStack.Add(warning);
		panelStack.Add(new ScrollView { Content = list, HeightRequest = 420 });
		panelStack.Add(done);
		var panel = Ui.CardView(panelStack, 12);
		double pageWidth = Width > 0 ? Width : 390;
		ShowOverlay(panel, 16, 60, pageWidth - 32, onClose: Rebuild);
	}

	/// <summary>奖章 row: 已获得 N 个 + floating all-generations editor.</summary>
	private void BuildRibbonsSection()
	{
		var entries = Names.RibbonEntries(_pk);
		_content.Add(Ui.Label("奖章", 16, bold: true));
		if (entries.Count == 0)
		{
			_content.Add(Ui.Label("这个世代没有奖章字段。", 14, color: Ui.Sub));
			return;
		}
		int owned = entries.Count(e => e.Get(_pk));
		var row = Ui.ValueRow("奖章", $"已获得 {owned} 个 ›", () =>
		{
			Ui.Haptic();
			ShowRibbonEditor(entries);
			return Task.CompletedTask;
		});
		_content.Add(row);
		var legalRibbons = Ui.Button("一键奖章合法", primary: true);
		legalRibbons.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			int set = Names.ApplyAllLegalRibbons(_pk);
			Rebuild();
			await DisplayAlert("一键奖章合法",
				set > 0
					? $"已设置 {set} 个合法可获得的奖章，不合法的已清除。"
					: "这只宝可梦没有可合法获得的奖章，不合法的已清除。",
				"好");
		};
		_content.Add(legalRibbons);
	}

	/// <summary>
	/// All-generations ribbon editor: icon + name one-to-one, green =
	/// legally obtainable for this Pokémon (RibbonVerifier probe, so
	/// transferred/GO ribbons are green), red = illegal. Footer
	/// 获得全部（合法）/ 全部清除 / 完成. Marks are edited separately
	/// below and untouched here.
	/// </summary>
	private void ShowRibbonEditor(List<Names.RibbonEntry> entries)
	{
		var legal = Names.LegalRibbons(_pk, entries);
		var countLabel = Ui.Label("", 14, color: Ui.Sub);
		void RefreshCount() => countLabel.Text =
			$"已获得 {entries.Count(e => e.Get(_pk))} / {entries.Count}（绿色底合法可获得，红色底不合法）";
		RefreshCount();
		var warning = Ui.Label("", 14);
		warning.TextColor = Colors.OrangeRed;
		warning.LineBreakMode = LineBreakMode.WordWrap;
		warning.IsVisible = false;
		var list = new VerticalStackLayout { Spacing = 2 };

		void BuildRows()
		{
			list.Children.Clear();
			string? group = null;
			foreach (var entry in entries)
			{
				if (entry.Group != group)
				{
					group = entry.Group;
					list.Add(Ui.Label(group, 14, bold: true, color: Ui.Sub));
				}
				var captured = entry;
				bool isLegal = legal.Contains(captured.Property);
				bool on = captured.Get(_pk);
				var check = Ui.Label(on ? "✓" : "", 16, bold: true);
				check.TextColor = isLegal ? Ui.Green : Ui.Accent;
				check.WidthRequest = 24;
				check.HorizontalTextAlignment = TextAlignment.Center;
				check.VerticalTextAlignment = TextAlignment.Center;
				var icon = new Image
				{
					WidthRequest = 28,
					HeightRequest = 28,
					Aspect = Aspect.AspectFit,
					VerticalOptions = LayoutOptions.Center,
					Opacity = on ? 1 : 0.45,
				};
				if (RibbonIcons.Base64.TryGetValue(captured.IconKey, out var b64))
				{
					var bytes = Convert.FromBase64String(b64);
					icon.Source = ImageSource.FromStream(() => new MemoryStream(bytes));
				}
				string name = Names.RibbonName(captured.Property);
				if (captured.IsCount)
					name += $"（最高 {captured.MaxCount}）";
				var label = Ui.Label(name, 15, bold: on);
				label.VerticalTextAlignment = TextAlignment.Center;
				var itemRow = new HorizontalStackLayout
				{
					Spacing = 4,
					Padding = new Thickness(6, 6),
				};
				itemRow.Themed(VisualElement.BackgroundColorProperty,
					isLegal ? Ui.LegalBg : Ui.IllegalBg);
				itemRow.Add(check);
				itemRow.Add(icon);
				itemRow.Add(label);
				var tap = new TapGestureRecognizer();
				tap.Tapped += (_, _) =>
				{
					bool now = !captured.Get(_pk);
					captured.Set(_pk, now);
					check.Text = now ? "✓" : "";
					label.FontAttributes = now ? FontAttributes.Bold : FontAttributes.None;
					icon.Opacity = now ? 1 : 0.45;
					warning.Text = now && !isLegal
						? "⚠ 这个奖章对当前宝可梦不可合法获得，选上会不合法。"
						: "";
					warning.IsVisible = warning.Text.Length > 0;
					RefreshCount();
					Ui.Haptic();
				};
				itemRow.GestureRecognizers.Add(tap);
				list.Add(itemRow);
			}
		}
		BuildRows();

		var footer = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var getAll = Ui.Button("获得全部", small: true);
		getAll.Clicked += (_, _) =>
		{
			Ui.Haptic();
			foreach (var entry in entries)
				entry.Set(_pk, legal.Contains(entry.Property));
			warning.IsVisible = false;
			BuildRows();
			RefreshCount();
		};
		var clearAll = Ui.Button("全部清除", small: true);
		clearAll.Clicked += (_, _) =>
		{
			Ui.Haptic();
			foreach (var entry in entries)
				entry.Set(_pk, false);
			warning.IsVisible = false;
			BuildRows();
			RefreshCount();
		};
		var done = Ui.Button("完成", primary: true, small: true);
		done.Clicked += (_, _) => HideOverlay();
		footer.Add(getAll, 0, 0);
		footer.Add(clearAll, 1, 0);
		footer.Add(done, 2, 0);

		var header = Ui.Label("奖章（全部世代，点选切换）", 16, bold: true);
		var panelStack = new VerticalStackLayout { Spacing = 8 };
		panelStack.Add(header);
		panelStack.Add(countLabel);
		panelStack.Add(warning);
		panelStack.Add(new ScrollView { Content = list, HeightRequest = 420 });
		panelStack.Add(footer);
		var panel = Ui.CardView(panelStack, 12);
		double pageWidth = Width > 0 ? Width : 390;
		double width = pageWidth - 32;
		ShowOverlay(panel, 16, 90, width, onClose: Rebuild);
	}

	// ---- 证章 entries (Gen8 + Gen9 mark sets) ----

	private sealed record MarkEntry(string Label, RibbonIndex Index, Func<bool> Get, Action<bool> Set);

	/// <summary>All marks this PKM type can carry (Gen8 + Gen9 mark sets).</summary>
	private List<MarkEntry> MarkEntries()
	{
		var marks = new List<MarkEntry>();
		void Add(string label, RibbonIndex index, Func<bool> get, Action<bool> set)
			=> marks.Add(new MarkEntry(label, index, get, set));

		if (_pk is IRibbonSetMark8 m8)
		{
			Add("午餐之证", RibbonIndex.MarkLunchtime, () => m8.RibbonMarkLunchtime, v => m8.RibbonMarkLunchtime = v);
			Add("困倦之证", RibbonIndex.MarkSleepyTime, () => m8.RibbonMarkSleepyTime, v => m8.RibbonMarkSleepyTime = v);
			Add("黄昏之证", RibbonIndex.MarkDusk, () => m8.RibbonMarkDusk, v => m8.RibbonMarkDusk = v);
			Add("拂晓之证", RibbonIndex.MarkDawn, () => m8.RibbonMarkDawn, v => m8.RibbonMarkDawn = v);
			Add("阴云之证", RibbonIndex.MarkCloudy, () => m8.RibbonMarkCloudy, v => m8.RibbonMarkCloudy = v);
			Add("雨天之证", RibbonIndex.MarkRainy, () => m8.RibbonMarkRainy, v => m8.RibbonMarkRainy = v);
			Add("暴风雨之证", RibbonIndex.MarkStormy, () => m8.RibbonMarkStormy, v => m8.RibbonMarkStormy = v);
			Add("下雪之证", RibbonIndex.MarkSnowy, () => m8.RibbonMarkSnowy, v => m8.RibbonMarkSnowy = v);
			Add("暴雪之证", RibbonIndex.MarkBlizzard, () => m8.RibbonMarkBlizzard, v => m8.RibbonMarkBlizzard = v);
			Add("干旱之证", RibbonIndex.MarkDry, () => m8.RibbonMarkDry, v => m8.RibbonMarkDry = v);
			Add("沙尘之证", RibbonIndex.MarkSandstorm, () => m8.RibbonMarkSandstorm, v => m8.RibbonMarkSandstorm = v);
			Add("浓雾之证", RibbonIndex.MarkMisty, () => m8.RibbonMarkMisty, v => m8.RibbonMarkMisty = v);
			Add("命运之证", RibbonIndex.MarkDestiny, () => m8.RibbonMarkDestiny, v => m8.RibbonMarkDestiny = v);
			Add("钓起之证", RibbonIndex.MarkFishing, () => m8.RibbonMarkFishing, v => m8.RibbonMarkFishing = v);
			Add("咖喱之证", RibbonIndex.MarkCurry, () => m8.RibbonMarkCurry, v => m8.RibbonMarkCurry = v);
			Add("不振之证", RibbonIndex.MarkUncommon, () => m8.RibbonMarkUncommon, v => m8.RibbonMarkUncommon = v);
			Add("稀有之证", RibbonIndex.MarkRare, () => m8.RibbonMarkRare, v => m8.RibbonMarkRare = v);
			Add("粗暴之证", RibbonIndex.MarkRowdy, () => m8.RibbonMarkRowdy, v => m8.RibbonMarkRowdy = v);
			Add("恍惚之证", RibbonIndex.MarkAbsentMinded, () => m8.RibbonMarkAbsentMinded, v => m8.RibbonMarkAbsentMinded = v);
			Add("紧张之证", RibbonIndex.MarkJittery, () => m8.RibbonMarkJittery, v => m8.RibbonMarkJittery = v);
			Add("兴奋之证", RibbonIndex.MarkExcited, () => m8.RibbonMarkExcited, v => m8.RibbonMarkExcited = v);
			Add("领袖之证", RibbonIndex.MarkCharismatic, () => m8.RibbonMarkCharismatic, v => m8.RibbonMarkCharismatic = v);
			Add("冷静之证", RibbonIndex.MarkCalmness, () => m8.RibbonMarkCalmness, v => m8.RibbonMarkCalmness = v);
			Add("激动之证", RibbonIndex.MarkIntense, () => m8.RibbonMarkIntense, v => m8.RibbonMarkIntense = v);
			Add("发呆之证", RibbonIndex.MarkZonedOut, () => m8.RibbonMarkZonedOut, v => m8.RibbonMarkZonedOut = v);
			Add("喜悦之证", RibbonIndex.MarkJoyful, () => m8.RibbonMarkJoyful, v => m8.RibbonMarkJoyful = v);
			Add("愤怒之证", RibbonIndex.MarkAngry, () => m8.RibbonMarkAngry, v => m8.RibbonMarkAngry = v);
			Add("微笑之证", RibbonIndex.MarkSmiley, () => m8.RibbonMarkSmiley, v => m8.RibbonMarkSmiley = v);
			Add("哭泣之证", RibbonIndex.MarkTeary, () => m8.RibbonMarkTeary, v => m8.RibbonMarkTeary = v);
			Add("幸福之证", RibbonIndex.MarkUpbeat, () => m8.RibbonMarkUpbeat, v => m8.RibbonMarkUpbeat = v);
			Add("不快之证", RibbonIndex.MarkPeeved, () => m8.RibbonMarkPeeved, v => m8.RibbonMarkPeeved = v);
			Add("理性之证", RibbonIndex.MarkIntellectual, () => m8.RibbonMarkIntellectual, v => m8.RibbonMarkIntellectual = v);
			Add("倦怠之证", RibbonIndex.MarkFerocious, () => m8.RibbonMarkFerocious, v => m8.RibbonMarkFerocious = v);
			Add("狡猾之证", RibbonIndex.MarkCrafty, () => m8.RibbonMarkCrafty, v => m8.RibbonMarkCrafty = v);
			Add("皱眉之证", RibbonIndex.MarkScowling, () => m8.RibbonMarkScowling, v => m8.RibbonMarkScowling = v);
			Add("温柔之证", RibbonIndex.MarkKindly, () => m8.RibbonMarkKindly, v => m8.RibbonMarkKindly = v);
			Add("慌张之证", RibbonIndex.MarkFlustered, () => m8.RibbonMarkFlustered, v => m8.RibbonMarkFlustered = v);
			Add("热血之证", RibbonIndex.MarkPumpedUp, () => m8.RibbonMarkPumpedUp, v => m8.RibbonMarkPumpedUp = v);
			Add("无力之证", RibbonIndex.MarkZeroEnergy, () => m8.RibbonMarkZeroEnergy, v => m8.RibbonMarkZeroEnergy = v);
			Add("自命不凡之证", RibbonIndex.MarkPrideful, () => m8.RibbonMarkPrideful, v => m8.RibbonMarkPrideful = v);
			Add("不安之证", RibbonIndex.MarkUnsure, () => m8.RibbonMarkUnsure, v => m8.RibbonMarkUnsure = v);
			Add("谦逊之证", RibbonIndex.MarkHumble, () => m8.RibbonMarkHumble, v => m8.RibbonMarkHumble = v);
			Add("带刺之证", RibbonIndex.MarkThorny, () => m8.RibbonMarkThorny, v => m8.RibbonMarkThorny = v);
			Add("活力之证", RibbonIndex.MarkVigor, () => m8.RibbonMarkVigor, v => m8.RibbonMarkVigor = v);
			Add("低迷之证", RibbonIndex.MarkSlump, () => m8.RibbonMarkSlump, v => m8.RibbonMarkSlump = v);
		}
		if (_pk is IRibbonSetMark9 m9)
		{
			Add("巨大之证", RibbonIndex.MarkJumbo, () => m9.RibbonMarkJumbo, v => m9.RibbonMarkJumbo = v);
			Add("微小之证", RibbonIndex.MarkMini, () => m9.RibbonMarkMini, v => m9.RibbonMarkMini = v);
			Add("寻宝之证", RibbonIndex.MarkItemfinder, () => m9.RibbonMarkItemfinder, v => m9.RibbonMarkItemfinder = v);
			Add("搭档之证", RibbonIndex.MarkPartner, () => m9.RibbonMarkPartner, v => m9.RibbonMarkPartner = v);
			Add("美食之证", RibbonIndex.MarkGourmand, () => m9.RibbonMarkGourmand, v => m9.RibbonMarkGourmand = v);
			Add("头目之证", RibbonIndex.MarkAlpha, () => m9.RibbonMarkAlpha, v => m9.RibbonMarkAlpha = v);
			Add("最强之证", RibbonIndex.MarkMightiest, () => m9.RibbonMarkMightiest, v => m9.RibbonMarkMightiest = v);
			Add("霸主之证", RibbonIndex.MarkTitan, () => m9.RibbonMarkTitan, v => m9.RibbonMarkTitan = v);
		}
		return marks;
	}

	/// <summary>证章 row: 已选 N 个 + floating checklist synced with the
	/// 奖章 editor （获得全部/全部清除/完成 footer, green/red legality rows).</summary>
	private Border MarksRow(List<MarkEntry> marks)
	{
		var countLabel = Ui.Label("", 15);
		countLabel.VerticalTextAlignment = TextAlignment.Center;
		void RefreshCount() => countLabel.Text = $"已选 {marks.Count(m => m.Get())} 个";
		RefreshCount();

		var right = new HorizontalStackLayout { Spacing = 6 };
		right.Add(countLabel);
		var chevron = Ui.Label("▾", 16, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		right.Add(chevron);
		var row = Ui.Row("证章", right);

		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, _) =>
		{
			// Every row tinted: legally obtainable = light green
			// background, illegal/unobtainable = light red background.
			var legal = Names.LegalMarks(_pk);
			var warning = Ui.Label("", 14);
			warning.TextColor = Colors.OrangeRed;
			warning.LineBreakMode = LineBreakMode.WordWrap;
			warning.IsVisible = false;
			void Warn(string? text)
			{
				warning.Text = text ?? "";
				warning.IsVisible = text is not null;
			}
			var panelCount = Ui.Label("", 14, color: Ui.Sub);
			void RefreshPanelCount() => panelCount.Text =
				$"已选 {marks.Count(m => m.Get())} / {marks.Count}（绿色底合法可获得，红色底不合法，相遇证章只能选一个）";
			RefreshPanelCount();
			var list = new VerticalStackLayout { Spacing = 2 };
			void BuildRows()
			{
			list.Children.Clear();
			foreach (var mark in marks)
			{
				var captured = mark;
				bool isLegal = legal.Contains(captured.Index);
				var check = Ui.Label(captured.Get() ? "✓" : "", 16, bold: true);
				check.TextColor = isLegal ? Ui.Green : Ui.Accent;
				check.WidthRequest = 24;
				check.HorizontalTextAlignment = TextAlignment.Center;
				check.VerticalTextAlignment = TextAlignment.Center;
				var icon = new Image
				{
					WidthRequest = 28,
					HeightRequest = 28,
					Aspect = Aspect.AspectFit,
					VerticalOptions = LayoutOptions.Center,
				};
				string iconKey = captured.Index.ToString()
					.Replace("Mark", "").ToLowerInvariant();
				if (MarkIcons.Base64.TryGetValue(iconKey, out var b64))
				{
					var bytes = Convert.FromBase64String(b64);
					icon.Source = ImageSource.FromStream(() => new MemoryStream(bytes));
				}
				var label = Ui.Label(captured.Label, 15, bold: captured.Get());
				label.VerticalTextAlignment = TextAlignment.Center;
				var itemRow = new HorizontalStackLayout
				{
					Spacing = 4,
					Padding = new Thickness(6, 7),
				};
				itemRow.Themed(VisualElement.BackgroundColorProperty,
					isLegal ? Ui.LegalBg : Ui.IllegalBg);
				itemRow.Add(check);
				itemRow.Add(icon);
				itemRow.Add(label);
				var itemTap = new TapGestureRecognizer();
				itemTap.Tapped += (_, _) =>
				{
					bool now = !captured.Get();
					if (now)
					{
						var selected = marks.Where(m => m.Get())
							.Select(m => m.Index).ToList();
						string? block = Names.MarkConflictWarning(
							captured.Index, selected, legal, blockOnly: true);
						if (block is not null)
						{
							Warn("⚠ " + block);
							Ui.Haptic();
							return;
						}
						Warn(Names.MarkConflictWarning(
							captured.Index, selected, legal, blockOnly: false)
							is string w ? "⚠ " + w : null);
					}
					else
					{
						Warn(null);
					}
					captured.Set(now);
					check.Text = now ? "✓" : "";
					label.FontAttributes = now ? FontAttributes.Bold : FontAttributes.None;
					RefreshCount();
					RefreshPanelCount();
					Ui.Haptic();
				};
				itemRow.GestureRecognizers.Add(itemTap);
				list.Add(itemRow);
			}
			}
			BuildRows();
			var header = Ui.Label("证章（点选切换）", 16, bold: true);
			var footer = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Star),
				},
				ColumnSpacing = 8,
			};
			// 获得全部 = every legally-obtainable mark (one encounter
			// mark kept), illegal marks cleared; synced with 奖章 editor.
			var getAll = Ui.Button("获得全部", small: true);
			getAll.Clicked += (_, _) =>
			{
				Ui.Haptic();
				Names.ApplyLegalMarks(_pk);
				Warn(null);
				BuildRows();
				RefreshCount();
				RefreshPanelCount();
			};
			var clearAll = Ui.Button("全部清除", small: true);
			clearAll.Clicked += (_, _) =>
			{
				Ui.Haptic();
				foreach (var mark in marks)
					mark.Set(false);
				Warn(null);
				BuildRows();
				RefreshCount();
				RefreshPanelCount();
			};
			var done = Ui.Button("完成", primary: true, small: true);
			done.Clicked += (_, _) => HideOverlay();
			footer.Add(getAll, 0, 0);
			footer.Add(clearAll, 1, 0);
			footer.Add(done, 2, 0);
			var panelStack = new VerticalStackLayout { Spacing = 8 };
			panelStack.Add(header);
			panelStack.Add(panelCount);
			panelStack.Add(warning);
			panelStack.Add(new ScrollView { Content = list, HeightRequest = 330 });
			panelStack.Add(footer);
			var panel = Ui.CardView(panelStack, 12);

			double pageWidth = Width > 0 ? Width : 390;
			double width = pageWidth - 32;
			var (x, y) = AnchorBelow(row, width, 520);
			ShowOverlay(panel, x, y, width, onClose: Rebuild);
		};
		row.GestureRecognizers.Add(tap);
		return row;
	}

	// ---- HOME 追踪码 ----

	private Border HomeTrackerRow(IHomeTrack home)
	{
		var value = Ui.Label(home.Tracker == 0 ? "（无）" : home.Tracker.ToString("X16"), 14);
		value.VerticalTextAlignment = TextAlignment.Center;
		var right = new HorizontalStackLayout { Spacing = 6 };
		right.Add(value);
		var random = Ui.Button("随机生成", small: true);
		random.Clicked += (_, _) =>
		{
			ulong tracker = 0;
			while (tracker == 0)
				tracker = ((ulong)(uint)Random.Shared.NextInt64(0, uint.MaxValue) << 32)
					| (uint)Random.Shared.NextInt64(0, uint.MaxValue);
			home.Tracker = tracker;
			Rebuild();
		};
		var clear = Ui.TapButton("清除", small: true);
		clear.Clicked += (_, _) => { home.Tracker = 0; Rebuild(); };
		right.Add(random);
		right.Add(clear);
		return Ui.Row("HOME追踪码", right);
	}

	// ---- 训练家回忆 ----

	private void BuildMemories(ITrainerMemories mem)
	{
		_content.Add(Ui.Label("训练家回忆", 16, bold: true));
		var tabs = new HorizontalStackLayout { Spacing = 8 };
		for (int i = 0; i < 2; i++)
		{
			int index = i;
			var chip = Ui.Chip(i == 0 ? "与初训练家的回忆" : "与持有人的回忆", _memoryTab == i);
			chip.Clicked += (_, _) => { _memoryTab = index; Rebuild(); };
			tabs.Add(chip);
		}
		_content.Add(tabs);

		bool ot = _memoryTab == 0;
		// Memory generation: OT memories date from the origin generation,
		// HT memories from the current format (matches PKHeX WinForms).
		int memoryGen = ot ? (_pk.Generation == 0 ? _pk.Format : _pk.Generation) : _pk.Format;
		byte memory = ot ? mem.OriginalTrainerMemory : mem.HandlingTrainerMemory;
		byte intensity = ot ? mem.OriginalTrainerMemoryIntensity : mem.HandlingTrainerMemoryIntensity;
		byte feeling = ot ? mem.OriginalTrainerMemoryFeeling : mem.HandlingTrainerMemoryFeeling;
		ushort variable = ot ? mem.OriginalTrainerMemoryVariable : mem.HandlingTrainerMemoryVariable;

		void SetMemory(byte v)
		{
			if (ot) mem.OriginalTrainerMemory = v; else mem.HandlingTrainerMemory = v;
		}
		void SetIntensity(byte v)
		{
			if (ot) mem.OriginalTrainerMemoryIntensity = v; else mem.HandlingTrainerMemoryIntensity = v;
		}
		void SetFeeling(byte v)
		{
			if (ot) mem.HandlingTrainerMemoryFeeling = v; else mem.HandlingTrainerMemoryFeeling = v;
		}
		void SetVariable(ushort v)
		{
			if (ot) mem.OriginalTrainerMemoryVariable = v; else mem.HandlingTrainerMemoryVariable = v;
		}

		_content.Add(NumRow("亲密度",
			ot ? _pk.OriginalTrainerFriendship : _pk.CurrentFriendship, 0, 255,
			v =>
			{
				if (ot) _pk.OriginalTrainerFriendship = (byte)v;
				else _pk.CurrentFriendship = (byte)v;
			}));

		var memoryNames = Names.Zh.memories;
		_content.Add(Ui.ValueRow("回忆类型",
			memory == 0 ? "（无回忆）" : MemoryShortLabel(memory), async () =>
			{
				var items = new List<PickerItem> { new(0, "（无回忆）") };
				for (int i = 1; i < memoryNames.Length; i++)
				{
					if (!string.IsNullOrWhiteSpace(memoryNames[i]))
						items.Add(new PickerItem(i, MemoryShortLabel(i), $"回忆 #{i}"));
				}
				await PickAsync("选择回忆类型", items, id =>
				{
					SetMemory((byte)id);
					if (id == 0)
					{
						SetIntensity(0);
						SetFeeling(0);
						SetVariable(0);
					}
					else if (intensity == 0)
					{
						SetIntensity(1);
					}
				});
			}));

		if (memory != 0)
		{
			var intensities = Names.Zh.intensity;
			_content.Add(Ui.ValueRow("强度",
				intensity < intensities.Length && !string.IsNullOrEmpty(intensities[intensity])
					? intensities[intensity] : $"强度 #{intensity}", async () =>
				{
					var items = Enumerable.Range(0, intensities.Length)
						.Select(i => new PickerItem(i,
							i == 0 || string.IsNullOrEmpty(intensities[i]) ? "（无）" : intensities[i]))
						.ToList();
					await PickAsync("选择强度", items, id => SetIntensity((byte)id));
				}));

			var feelings = memoryGen >= 8 ? Names.Zh.feeling8 : Names.Zh.feeling6;
			_content.Add(Ui.ValueRow("感受",
				feeling < feelings.Length && !string.IsNullOrEmpty(feelings[feeling])
					? feelings[feeling] : $"感受 #{feeling}", async () =>
				{
					var items = Enumerable.Range(0, feelings.Length)
						.Where(i => !string.IsNullOrEmpty(feelings[i]))
						.Select(i => new PickerItem(i, feelings[i]))
						.ToList();
					await PickAsync("选择感受", items, id => SetFeeling((byte)id));
				}));

			// Variable argument (location / species / move / item), if any.
			MemoryArgType argType;
			try { argType = Memories.GetMemoryArgType(memory, memoryGen); }
			catch { argType = MemoryArgType.None; }
			if (argType != MemoryArgType.None)
			{
				string argLabel = argType switch
				{
					MemoryArgType.Species => "宝可梦",
					MemoryArgType.Move => "招式",
					MemoryArgType.Item => "道具",
					_ => "地点",
				};
				_content.Add(Ui.ValueRow(argLabel, MemoryArgText(argType, variable), async () =>
				{
					var items = MemoryArgItems(argType);
					await PickAsync($"选择{argLabel}", items, id => SetVariable((ushort)id));
				}));
			}
		}

		// Sentence preview from the localized memory template.
		var sentence = Ui.Label(MemorySentence(ot, memory, variable, feeling, intensity, memoryGen),
			14, color: Ui.Sub);
		sentence.LineBreakMode = LineBreakMode.WordWrap;
		_content.Add(Ui.CardView(sentence, 12));
	}

	/// <summary>Memory template with placeholders replaced by readable words.</summary>
	private string MemoryShortLabel(int memory)
	{
		var names = Names.Zh.memories;
		if (memory <= 0 || memory >= names.Length || string.IsNullOrWhiteSpace(names[memory]))
			return $"回忆 #{memory}";
		return names[memory]
			.Replace("{0}", "宝可梦")
			.Replace("{1}", "训练家")
			.Replace("{2}", "…")
			.Replace("{3}", "…")
			.Replace("{4}", "…");
	}

	private string MemoryArgText(MemoryArgType type, ushort variable) => type switch
	{
		MemoryArgType.Species => Names.Species(variable),
		MemoryArgType.Move => Names.Move(variable),
		MemoryArgType.Item => Names.Item(variable),
		MemoryArgType.GeneralLocation => variable < Names.Zh.genloc.Length
			&& !string.IsNullOrEmpty(Names.Zh.genloc[variable])
			? Names.Zh.genloc[variable] : $"地点 #{variable}",
		_ => $"地点 #{variable}",
	};

	private List<PickerItem> MemoryArgItems(MemoryArgType type)
	{
		var sav = SaveSession.EnsureLoaded();
		switch (type)
		{
			case MemoryArgType.Species:
			{
				int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
				return Enumerable.Range(0, max + 1)
					.Select(i => new PickerItem(i, Names.Species((ushort)i), $"#{i:0000}", Species: (ushort)i))
					.ToList();
			}
			case MemoryArgType.Move:
			{
				int max = Math.Min((int)sav.MaxMoveID, Names.Zh.movelist.Length - 1);
				return Enumerable.Range(0, max + 1)
					.Where(i => i == 0 || !string.IsNullOrEmpty(Names.Zh.movelist[i]))
					.Select(i => new PickerItem(i, Names.Move((ushort)i), $"#{i}"))
					.ToList();
			}
			case MemoryArgType.Item:
				return ItemItems();
			default:
			{
				var genloc = Names.Zh.genloc;
				return Enumerable.Range(0, genloc.Length)
					.Where(i => !string.IsNullOrEmpty(genloc[i]))
					.Select(i => new PickerItem(i, genloc[i], $"#{i}"))
					.ToList();
			}
		}
	}

	private string MemorySentence(bool ot, byte memory, ushort variable, byte feeling, byte intensity, int memoryGen)
	{
		string nickname = string.IsNullOrEmpty(_pk.Nickname) ? Names.Species(_pk.Species) : _pk.Nickname;
		string trainer = ot
			? (string.IsNullOrEmpty(_pk.OriginalTrainerName) ? "初训练家" : _pk.OriginalTrainerName)
			: (string.IsNullOrEmpty(_pk.HandlingTrainerName) ? "持有人" : _pk.HandlingTrainerName);
		var templates = Names.Zh.memories;
		try
		{
			if (memory == 0)
				return templates.Length > 0 ? string.Format(templates[0], nickname) : $"{nickname}似乎没有什么特别的回忆。";
			if (memory >= templates.Length || string.IsNullOrWhiteSpace(templates[memory]))
				return $"{nickname}和{trainer}之间有一段回忆（#{memory}）。";
			MemoryArgType argType;
			try { argType = Memories.GetMemoryArgType(memory, memoryGen); }
			catch { argType = MemoryArgType.None; }
			var feelings = memoryGen >= 8 ? Names.Zh.feeling8 : Names.Zh.feeling6;
			string feelingText = feeling < feelings.Length ? feelings[feeling] : "";
			var intensities = Names.Zh.intensity;
			string intensityText = intensity < intensities.Length ? intensities[intensity] : "";
			// Template args: {0} nickname, {1} trainer, {2} variable,
			// {3} feeling, {4} intensity (same order as PKHeX WinForms).
			return string.Format(templates[memory], nickname, trainer,
				MemoryArgText(argType, variable), feelingText, intensityText);
		}
		catch
		{
			return MemoryShortLabel(memory);
		}
	}

	// ---- 初训家·杂项 ----

	private void BuildOtMisc()
	{
		// ---- 初训练家 OT ----
		_content.Add(Ui.Label("初训练家 OT", 16, bold: true));
		_content.Add(TextRow("原训练家 OT", _pk.OriginalTrainerName, text =>
		{
			try { _pk.OriginalTrainerName = text.Trim(); } catch { }
		}));
		_content.Add(NumRow("TID", (int)_pk.GetDisplayTID(), 0, 999999, v =>
			_pk.SetDisplayID((uint)v, _pk.GetDisplaySID())));
		_content.Add(NumRow("SID", (int)_pk.GetDisplaySID(), 0, 999999, v =>
			_pk.SetDisplayID(_pk.GetDisplayTID(), (uint)v)));
		_content.Add(Ui.ValueRow("训练家性别", _pk.OriginalTrainerGender == 0 ? "男" : "女", async () =>
			await PickAsync("训练家性别",
				[new PickerItem(0, "男"), new PickerItem(1, "女")],
				id => _pk.OriginalTrainerGender = (byte)id)));
		_content.Add(NumRow("亲密度（初训练家）", _pk.OriginalTrainerFriendship, 0, 255,
			v => _pk.OriginalTrainerFriendship = (byte)v));

		// ---- 持有人 HT (Gen6+ formats store handler data) ----
		if (_pk.Format >= 6)
		{
		_content.Add(Ui.Label("持有人 HT", 16, bold: true));
		_content.Add(TextRow("持有人 HT", _pk.HandlingTrainerName, text =>
		{
			try { _pk.HandlingTrainerName = text.Trim(); } catch { }
		}));
		_content.Add(Ui.ValueRow("持有人性别", _pk.HandlingTrainerGender == 0 ? "男" : "女", async () =>
			await PickAsync("持有人性别",
				[new PickerItem(0, "男"), new PickerItem(1, "女")],
				id => { try { _pk.HandlingTrainerGender = (byte)id; } catch { } })));
		_content.Add(Ui.ValueRow("当前持有人",
			_pk.CurrentHandler == 0 ? "初训练家 OT" : "持有人 HT", async () =>
			await PickAsync("当前持有人",
				[new PickerItem(0, "初训练家 OT"), new PickerItem(1, "持有人 HT")],
				id => { try { _pk.CurrentHandler = (byte)id; } catch { } })));
		_content.Add(NumRow("亲密度（持有人）", _pk.CurrentFriendship, 0, 255,
			v => _pk.CurrentFriendship = (byte)v));
		if (_pk is IHandlerLanguage handlerLanguage)
		{
			// HT language is meaningless while the handler is the OT
			// (and language 0 means none): show （无）, never 语言#0.
			_content.Add(Ui.ValueRow("持有人语言",
				_pk.CurrentHandler == 0 ? "（无）" : LanguageLabel(handlerLanguage.HandlingTrainerLanguage), async () =>
			{
				var items = new List<PickerItem> { new(0, "（无）") };
				for (int i = 1; i < Names.Zh.languageNames.Length; i++)
				{
					if (!string.IsNullOrEmpty(Names.Zh.languageNames[i]))
						items.Add(new PickerItem(i, Names.Zh.languageNames[i]));
				}
				await PickAsync("选择持有人语言", items,
					id => handlerLanguage.HandlingTrainerLanguage = (byte)id);
			}));
		}

		}

		if (_pk is IAffection affection)
		{
			_content.Add(NumRow("好感度（原训练家）", affection.OriginalTrainerAffection, 0, 255,
				v => affection.OriginalTrainerAffection = (byte)v));
			_content.Add(NumRow("好感度（现持有人）", affection.HandlingTrainerAffection, 0, 255,
				v => affection.HandlingTrainerAffection = (byte)v));
		}

		if (_pk is IHomeTrack home)
			_content.Add(HomeTrackerRow(home));

		// 加密常数 (Encryption Constant), desktop OT/Misc field.
		_content.Add(Ui.Label("杂项", 16, bold: true));
		var ecRow = new HorizontalStackLayout { Spacing = 8 };
		var ecLabel = Ui.Label(_pk.EncryptionConstant.ToString("X8"), 15);
		ecLabel.VerticalTextAlignment = TextAlignment.Center;
		ecRow.Add(ecLabel);
		var ecReroll = Ui.Button("重新生成", small: true);
		ecReroll.Clicked += (_, _) =>
		{
			Ui.Haptic();
			_pk.EncryptionConstant = (uint)Random.Shared.NextInt64(0, uint.MaxValue);
			Rebuild();
		};
		ecRow.Add(ecReroll);
		_content.Add(Ui.Row("加密常数", ecRow));
	}

	// ---- 证章 (section inside 体貌, desktop-style) ----

	private void BuildMarksSection()
	{
		var marks = MarkEntries();
		_content.Add(Ui.Label("证章", 16, bold: true));
		if (marks.Count == 0)
		{
			_content.Add(Ui.Label("这个世代没有证章。", 14, color: Ui.Sub));
			return;
		}
		var note = Ui.Label("绿色底为合法可获得，红色底为不合法。", 13, color: Ui.Sub);
		note.LineBreakMode = LineBreakMode.WordWrap;
		_content.Add(note);
		_content.Add(MarksRow(marks));
		var legalMarks = Ui.Button("一键合法证章", primary: true);
		legalMarks.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			int set = Names.ApplyLegalMarks(_pk);
			Rebuild();
			await DisplayAlert("一键合法证章",
				set > 0
					? $"已设置 {set} 个合法证章（相遇证章只能保留一个），不合法的已清除。"
					: "这只宝可梦没有可合法获得的证章，不合法的已清除。",
				"好");
		};
		_content.Add(legalMarks);
	}
}
