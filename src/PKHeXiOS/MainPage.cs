using System.Runtime.CompilerServices;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using PKHeX.Core;
#if IOS
using UIKit;
#endif

namespace PKHeXiOS;

/// <summary>
/// App shell with bottom navigation （盒子/队伍/数据库/背包/设置）.
/// No sidebar, no 训练家 bottom tab (trainer info lives in 设置）.
/// </summary>
public sealed class MainPage : ContentPage
{
	private readonly ContentView _content = new();
	private readonly Grid _navBar = new() { ColumnSpacing = 0, Padding = new Thickness(0, 20, 0, 26), HeightRequest = 86 };
	private int _tab;
	private BoxesView? _boxView;
	private PartyView? _partyView;
	// Cached like box/party: database tab/filters/search/results must
	// survive leaving to another bottom tab and coming back; only the
	// 手动重置 button on the database page clears them.
	private DatabaseView? _databaseView;
	private BagView? _bagView;
	private SettingsView? _settingsView;
	private readonly List<TapButton> _navButtons = [];

	private static readonly string[] TabNames = ["盒子", "队伍", "数据库", "背包", "设置"];

	public MainPage()
	{
		Title = "PKHeX iOS";
		Ui.ApplyPageTheme(this);
		SaveSession.EnsureLoaded();

		var navBorder = new Border { Content = _navBar, StrokeThickness = 0, Padding = 0 };
		navBorder.Themed(VisualElement.BackgroundColorProperty, Ui.Card);

		var root = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition(GridLength.Star),
				new RowDefinition(GridLength.Auto),
			},
		};
		// Bottom nav flush with the physical bottom edge: obey the
		// top safe area only, ignore the bottom one so the nav bar
		// background connects to the screen bottom with no gap
		// (its bottom padding clears the home indicator).
		root.SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.Container, SafeAreaRegions.Container, SafeAreaRegions.Container, SafeAreaRegions.None);
		root.Add(_content, 0, 0);
		root.Add(navBorder, 0, 1);
		Content = root;
		// Bottom nav built once; tab switches only recolor labels
		// (rebuilding 5 buttons + columns every tap flickered).
		for (int i = 0; i < TabNames.Length; i++)
		{
			int index = i;
			_navBar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			var button = new TapButton(TabNames[i], small: true)
			{
				FontSize = 15,
				BackgroundColor = Colors.Transparent,
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Center,
				HeightRequest = 40,
				Padding = new Thickness(0),
			};
			button.Clicked += (_, _) => ShowTab(index);
			_navButtons.Add(button);
			_navBar.Add(button, i, 0);
		}
		ShowTab(0);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		if (SaveSession.IncomingFilePath is { } path)
		{
			SaveSession.IncomingFilePath = null;
			try
			{
				var data = await File.ReadAllBytesAsync(path);
				await Flows.ImportDataAsync(this, data, Path.GetFileName(path));
			}
			catch (Exception ex)
			{
				await DisplayAlert("导入失败", ex.Message, "好");
			}
			_boxView = null;
			_partyView = null;
			ShowTab(_tab);
			return;
		}
		// Refresh data-backed tabs after returning from editor/pickers.
		RefreshData();
	}

	/// <summary>Rebuild the visible data-backed tab from the save.</summary>
	public void RefreshData()
	{
		if (_tab == 0) _boxView?.Refresh();
		if (_tab == 1) _partyView?.Refresh();
	}

	/// <summary>
	/// Show the box tab at a specific box. Used after a .bin / single-PKM
	/// import: the picker pops (and OnAppearing refreshes) before the
	/// import actually writes, so without this the imported Pokémon
	/// only appeared after manually switching boxes.
	/// </summary>
	public void ShowImportedBox(int box)
	{
		ShowTab(0);
		_boxView?.JumpToBox(box);
	}

	private void ShowTab(int tab)
	{
		bool sameTab = _tab == tab && _content.Content is not null;
		_tab = tab;
		for (int i = 0; i < _navButtons.Count; i++)
		{
			_navButtons[i].SetNavSelected(i == tab);
		}
		if (sameTab)
			return; // already showing it: no rebuild, no flicker

		try
		{
			_content.Content = tab switch
			{
				0 => _boxView ??= new BoxesView(this),
				1 => _partyView ??= new PartyView(this),
				2 => _databaseView ??= new DatabaseView(this),
				3 => _bagView ??= new BagView(this),
				_ => _settingsView ??= new SettingsView(this, () =>
				{
					_boxView = null;
					_partyView = null;
					_bagView = null;
				}),
			};
		}
		catch (Exception ex)
		{
			// Never crash on a tab rebuild (e.g. after template switch).
			_boxView = null;
			_partyView = null;
			var layout = Ui.PageLayout();
			layout.Add(Ui.Label("页面加载失败", 20, bold: true));
			var detail = Ui.Label(ex.Message, 14, color: Ui.Sub);
			detail.LineBreakMode = LineBreakMode.WordWrap;
			layout.Add(detail);
			_content.Content = new ScrollView { Content = layout };
			return;
		}
		if (tab == 0) _boxView?.Refresh();
		if (tab == 1) _partyView?.Refresh();
		if (tab == 4) _settingsView?.Refresh();
	}
}

/// <summary>
/// 盒子： import/export, box selector, 6x5 sprite grid, detail card.
/// Gestures: single tap select, double-tap edit, long-press drag to swap
/// (haptics on lift / hover-target change / drop).
/// </summary>
public sealed class BoxesView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private readonly ScrollView _scroll;
	private int _box;
	private SlotRef? _selected;
	private SlotRef? _moveSource;
	private Label? _moveHint;
	private readonly ContentView _detailHost = new();
	private bool _detailExpanded;
	private DateTime _lastNavigation = DateTime.MinValue;
	private readonly List<(SlotRef Slot, Border Cell)> _cellList = [];
	private SlotDragController? _controller;
	// Persistent skeleton (trainer row / selector / grid / detail),
	// built once and updated in place. Clearing and rebuilding the
	// whole layout on every box switch / drag swap caused the
	// blank-frame flicker and stutter the user recorded.
	private Grid? _grid;
	private readonly List<(BadgeIcons.BadgedSpriteView Sprite, Label Level)> _cellViews = [];
	private Label? _trainerLabel;
	private TapButton? _boxLabelButton;
	private Label? _emptyLabel;
	private View? _detailHint;
	private int _builtSlotCount = -1;
	private int _builtColumns = -1;
	// Box selector （‹ 盒子 X/N ▾ ›) pinned between the header and the
	// scroll area, so the box title is always visible/tappable.
	private readonly ContentView _selectorHost = new();
	private readonly Grid _rootGrid = new();

	public BoxesView(Page page)
	{
		_page = page;
		// Tight spacing; narrow side padding so the 6-column cells are
		// wide enough for the large (56pt) sprites to fill the cell.
		_layout.Padding = new Thickness(12, 10, 12, 16);
		_layout.Spacing = 8;
		_scroll = new ScrollView { Content = _layout };

		// Header pinned ABOVE the scroll area in its own grid row:
		// title + 导入/导出存档 never scroll away and never overlap the
		// content below (separate rows, opaque themed background).
		// The title keeps its own star column and never wraps/truncates
		// under the buttons.
		var header = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
			Padding = new Thickness(16, 10, 16, 8),
		};
		header.Themed(VisualElement.BackgroundColorProperty, Ui.Bg);
		var title = Ui.Label("PKHeX iOS", 24, bold: true);
		title.LineBreakMode = LineBreakMode.NoWrap;
		title.VerticalTextAlignment = TextAlignment.Center;
		header.Add(title, 0, 0);
		var import = Ui.Button("导入存档", primary: true, small: true);
		import.VerticalOptions = LayoutOptions.Center;
		import.Clicked += async (_, _) =>
		{
			await Flows.ImportSaveAsync(_page);
			_selected = null;
			_moveSource = null;
			Refresh();
		};
		var export = Ui.Button("导出存档", small: true);
		export.VerticalOptions = LayoutOptions.Center;
		export.Clicked += async (_, _) => await Flows.ExportSaveAsync(_page);
		header.Add(import, 1, 0);
		header.Add(export, 2, 0);

		_selectorHost.Padding = new Thickness(12, 0, 12, 8);
		_selectorHost.Themed(VisualElement.BackgroundColorProperty, Ui.Bg);

		var root = _rootGrid;
		root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
		root.Add(header, 0, 0);
		root.Add(_selectorHost, 0, 1);
		root.Add(_scroll, 0, 2);
		Content = root;
		Refresh();
	}

	/// <summary>Switch the visible box and rebuild (after an import).</summary>
	public void JumpToBox(int box)
	{
		var sav = SaveSession.EnsureLoaded();
		_box = Math.Clamp(box, 0, Math.Max(0, sav.BoxCount - 1));
		_selected = null;
		_moveSource = null;
		Refresh();
	}

	public void Refresh()
	{
		// Never mid-drag: scrolling must be on. This also clears any
		// stale ScrollLock left by an interrupted drag.
		ScrollLock.SetEnabled(_scroll, true);
		var sav = SaveSession.EnsureLoaded();
		// Drop queued legality checks for the previous box: computing
		// 30 stale checks in the background competes with painting.
		BadgeIcons.ClearPendingLegal();
		if (sav.BoxCount <= 0 || sav.BoxSlotCount <= 0)
		{
			_selectorHost.Content = null;
			_layout.Children.Clear();
			_builtSlotCount = -1;
			_emptyLabel ??= Ui.Label("当前存档没有盒子数据。", 15, color: Ui.Sub);
			_layout.Add(_emptyLabel);
			return;
		}
		_box = Math.Clamp(_box, 0, sav.BoxCount - 1);
		if (_selected is { } sel && (sel.Box >= sav.BoxCount || sel.Slot >= sav.BoxSlotCount))
			_selected = null;

		EnsureSkeleton(sav);
		UpdateTrainerText(sav);
		if (_boxLabelButton is not null)
		{
			string label = BoxLabelText(sav);
			if (_boxLabelButton.Text != label)
				_boxLabelButton.Text = label;
		}
		UpdateMoveHint();
		UpdateCells(sav);
		UpdateDetail();
		PreloadAdjacentBoxes(sav);
	}

	private void UpdateTrainerText(SaveFile sav)
	{
		if (_trainerLabel is null)
			return;
		var templateNote = SaveSession.IsTemplate ? "（空白模板）" : "";
		string text =
			$"{Names.VersionName(sav.Version)}{templateNote} · 训练家 {sav.OT} · TID {sav.DisplayTID}" +
			(SaveSession.Edited ? " · 有未导出修改" : "");
		// Guarded: box switch must not redraw unchanged text.
		if (_trainerLabel.Text != text)
			_trainerLabel.Text = text;
	}

	private void UpdateMoveHint()
	{
		if (_moveHint is null)
			return;
		_moveHint.IsVisible = _moveSource is not null;
		if (_moveSource is not null)
			_moveHint.Text = $"移动模式：点目标位置与{_moveSource.Describe()}交换，点原位置取消。";
	}

	/// <summary>Warm prev/next box sprites so switching is instant.</summary>
	private void PreloadAdjacentBoxes(SaveFile sav)
	{
		if (sav.BoxCount <= 1)
			return;
		var items = new List<(ushort, bool, byte)>();
		foreach (int box in new[] { (_box + 1) % sav.BoxCount, (_box - 1 + sav.BoxCount) % sav.BoxCount })
		{
			for (int slot = 0; slot < sav.BoxSlotCount; slot++)
			{
				if (SaveSession.SafeGetSlot(new SlotRef(false, box, slot)) is { } pk)
					items.Add((pk.Species, pk.IsShiny, pk.Form));
			}
		}
		Ui.PreloadPokemonSprites(items);
	}

	/// <summary>
	/// Build trainer row, selector, grid cells and detail host once
	/// (rebuilt only when slot count / column count changes, i.e. a
	/// different save generation). Cells are reused across boxes;
	/// their gestures resolve the slot from the current box.
	/// </summary>
	private void EnsureSkeleton(SaveFile sav)
	{
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		if (_grid is not null && _builtSlotCount == sav.BoxSlotCount && _builtColumns == columns)
			return;
		_builtSlotCount = sav.BoxSlotCount;
		_builtColumns = columns;
		_layout.Children.Clear();

		var trainerRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		_trainerLabel = Ui.Label("", 13, color: Ui.Sub);
		_trainerLabel.LineBreakMode = LineBreakMode.WordWrap;
		_trainerLabel.VerticalTextAlignment = TextAlignment.Center;
		trainerRow.Add(_trainerLabel, 0, 0);
		var add = Ui.Button("＋ 新增", primary: true, small: true);
		add.VerticalOptions = LayoutOptions.Center;
		add.Clicked += async (_, _) => await Flows.AddPokemonAsync(_page);
		trainerRow.Add(add, 1, 0);
		_layout.Add(trainerRow);

		_moveHint = Ui.Label("", 13);
		_moveHint.TextColor = Ui.Blue;
		_moveHint.LineBreakMode = LineBreakMode.WordWrap;
		_moveHint.IsVisible = false;
		_layout.Add(_moveHint);

		TapButton Chevron(string glyph)
		{
			var button = Ui.TapButton(glyph, small: true);
			button.WidthRequest = 52;
			button.HeightRequest = 44;
			button.FontSize = 36;
			button.Padding = new Thickness(0);
			button.VerticalOptions = LayoutOptions.Center;
			return button;
		}
		var prev = Chevron("‹");
		prev.Clicked += (_, _) =>
		{
			Ui.Haptic();
			var current = SaveSession.EnsureLoaded();
			_box = (_box - 1 + current.BoxCount) % current.BoxCount;
			_selected = null;
			Refresh();
		};
		_boxLabelButton = Ui.TapButton("", small: true);
		_boxLabelButton.HeightRequest = 44;
		_boxLabelButton.FontSize = 17;
		_boxLabelButton.Padding = new Thickness(14, 0);
		_boxLabelButton.VerticalOptions = LayoutOptions.Center;
		_boxLabelButton.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			await _page.Navigation.PushAsync(new BoxOverviewPage(_box, box =>
			{
				_box = box;
				_selected = null;
				Refresh();
			}));
		};
		var next = Chevron("›");
		next.Clicked += (_, _) =>
		{
			Ui.Haptic();
			var current = SaveSession.EnsureLoaded();
			_box = (_box + 1) % current.BoxCount;
			_selected = null;
			Refresh();
		};
		// Fixed columns, not a centered stack: the label width
		// changes with the box number/name, and a centered stack
		// shifted both chevrons sideways on every switch.
		var selectorButtons = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(new GridLength(52)),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(new GridLength(52)),
			},
			ColumnSpacing = 6,
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Center,
		};
		_boxLabelButton.HorizontalOptions = LayoutOptions.Fill;
		selectorButtons.Add(prev, 0, 0);
		selectorButtons.Add(_boxLabelButton, 1, 0);
		selectorButtons.Add(next, 2, 0);
		_selectorHost.Content = selectorButtons;

		// 6-column sprite grid. No floating sprite / overlay:
		// long-press drag swaps in-box with hover highlight only.
		int rows = (int)Math.Ceiling(sav.BoxSlotCount / (double)columns);
		var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
		for (int c = 0; c < columns; c++)
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int r = 0; r < rows; r++)
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		_grid = grid;

		_controller = new SlotDragController
		{
			Container = _rootGrid,
			Targets = () => _cellList,
			CanDrag = slot => SaveSession.SafeGetSlot(slot) is not null,
			OnTap = slot => { _ = OnCellTapped(slot); },
			OnDoubleTap = slot => { _ = OnCellDoubleTapped(slot); },
			OnSwap = (source, target) =>
			{
				try { SaveSession.SwapSlots(source, target); }
				catch (Exception ex) { _ = _page.DisplayAlert("移动失败", ex.Message, "好"); }
				_moveSource = null;
				UpdateMoveHint();
				// Only the two swapped cells change: no full refresh.
				UpdateCell(source.Slot);
				UpdateCell(target.Slot);
				UpdateTrainerText(SaveSession.EnsureLoaded());
				Select(target);
			},
			RestoreVisual = ApplyCellStroke,
			OnLift = () =>
			{
				_moveSource = null;
				if (_moveHint is not null)
					_moveHint.IsVisible = false;
				ScrollLock.SetEnabled(_scroll, false);
			},
			OnDragEnd = () => ScrollLock.SetEnabled(_scroll, true),
		};

		_cellList.Clear();
		_cellViews.Clear();
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			int captured = slot;
			var cell = new Border
			{
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
				StrokeThickness = 2,
				Padding = 2,
				HeightRequest = 78,
			};
			cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card);
			// Persistent cell content, updated in place on box switch:
			// recreating the sprite Image per switch re-decoded it and
			// flashed blank cells (labels first, sprites popping in).
			var spriteView = new BadgeIcons.BadgedSpriteView(Ui.BoxSpriteSize);
			spriteView.HorizontalOptions = LayoutOptions.Center;
			var level = Ui.Label(" ", 11, color: Ui.Sub);
			level.HorizontalTextAlignment = TextAlignment.Center;
			var stack = new VerticalStackLayout
				{ Spacing = 0, Padding = new Thickness(2), InputTransparent = true };
			stack.Add(spriteView);
			stack.Add(level);
			cell.Content = stack;
			_cellViews.Add((spriteView, level));
			_controller.Attach(cell, () => new SlotRef(false, _box, captured));
			_cellList.Add((new SlotRef(false, _box, slot), cell));
			grid.Add(cell, slot % columns, slot / columns);
		}
		var host = new Grid();
		host.Add(grid);
		_layout.Add(host);
		_layout.Add(_detailHost);
	}

	/// <summary>Refresh every cell's slot ref + content in place.</summary>
	private void UpdateCells(SaveFile sav)
	{
		for (int slot = 0; slot < _cellList.Count && slot < sav.BoxSlotCount; slot++)
		{
			var slotRef = new SlotRef(false, _box, slot);
			_cellList[slot] = (slotRef, _cellList[slot].Cell);
			UpdateCell(slot);
		}
	}

	private void UpdateCell(int slot)
	{
		if (slot < 0 || slot >= _cellList.Count)
			return;
		var slotRef = new SlotRef(false, _box, slot);
		var cell = _cellList[slot].Cell;
		_cellList[slot] = (slotRef, cell);
		var pk = SaveSession.SafeGetSlot(slotRef);
		if (slot < _cellViews.Count)
		{
			var (spriteView, level) = _cellViews[slot];
			spriteView.Update(pk);
			string text = pk is null ? " " : pk.IsEgg ? "蛋" : $"Lv.{pk.CurrentLevel}";
			if (level.Text != text)
				level.Text = text;
		}
		ApplyCellStroke(cell, slotRef);
	}

	private string BoxLabelText(SaveFile sav)
	{
		string name = "";
		try
		{
			if (sav is IBoxDetailNameRead named)
				name = named.GetBoxName(_box);
		}
		catch { /* number only */ }
		return (string.IsNullOrWhiteSpace(name)
			? $"盒子 {_box + 1} / {sav.BoxCount}"
			: $"盒子 {_box + 1} / {sav.BoxCount} · {name}") + " ▾";
	}

	private void ApplyCellStroke(Border cell, SlotRef slot)
	{
		// Constant thickness, color only: thickness changes relayout
		// the grid (flicker while selecting / dragging). Guarded:
		// re-applying the same stroke to all 30 cells on every box
		// switch (SetAppThemeColor included) redraws the whole grid.
		if (cell.StrokeThickness != 2)
			cell.StrokeThickness = 2;
		var desired = _selected == slot ? Ui.Blue : Ui.ThemedColor(Ui.Line);
		if (cell.Stroke is SolidColorBrush brush && brush.Color == desired)
			return;
		if (_selected == slot)
			cell.Stroke = Ui.Blue;
		else
			cell.Themed(Border.StrokeProperty, Ui.Line);
	}

	private void Select(SlotRef? slot)
	{
		_selected = slot;
		foreach (var (slotRef, cell) in _cellList)
			ApplyCellStroke(cell, slotRef);
		UpdateDetail();
		// Selecting must never leave the page unscrollable (a stale
		// ScrollLock from an interrupted drag would do exactly that).
		ScrollLock.SetEnabled(_scroll, true);
	}

	private void UpdateDetail()
	{
		if (_selected is { } selected && SaveSession.SafeGetSlot(selected) is { } pk)
			_detailHost.Content = DetailCard(selected, pk);
		else
		{
			if (_detailHint is null)
			{
				var hint = Ui.Label("点一只查看，双击编辑；长按拖动在盒子内交换位置；点盒子标题查看盒子一览；点空格新增。", 13, color: Ui.Sub);
				hint.LineBreakMode = LineBreakMode.WordWrap;
				_detailHint = hint;
			}
			if (!ReferenceEquals(_detailHost.Content, _detailHint))
				_detailHost.Content = _detailHint;
		}
	}

	/// <summary>Guard against double-tap pushing the same page twice.</summary>
	private bool TryBeginNavigation()
	{
		var now = DateTime.UtcNow;
		if (now - _lastNavigation < TimeSpan.FromMilliseconds(700))
			return false;
		_lastNavigation = now;
		return true;
	}

	private async Task OnCellTapped(SlotRef slotRef)
	{
		if (_moveSource is { } source)
		{
			_moveSource = null;
			if (source != slotRef)
			{
				try { SaveSession.SwapSlots(source, slotRef); }
				catch (Exception ex) { await _page.DisplayAlert("移动失败", ex.Message, "好"); }
			}
			UpdateMoveHint();
			if (source.Box == _box)
				UpdateCell(source.Slot);
			UpdateCell(slotRef.Slot);
			UpdateTrainerText(SaveSession.EnsureLoaded());
			Select(slotRef);
			return;
		}

		if (SaveSession.SafeGetSlot(slotRef) is null)
		{
			if (!TryBeginNavigation())
				return;
			await Flows.AddPokemonAsync(_page, slotRef);
			return;
		}
		// Tap once = select (blue frame), tap the same slot again = deselect.
		Select(_selected == slotRef ? null : slotRef);
		Ui.Haptic();
	}

	private async Task OnCellDoubleTapped(SlotRef slotRef)
	{
		if (_moveSource is not null)
			return;
		if (SaveSession.SafeGetSlot(slotRef) is null)
			return;
		if (!TryBeginNavigation())
			return;
		Select(slotRef);
		Ui.Haptic();
		await Flows.EditSlotAsync(_page, slotRef);
	}

	private Border DetailCard(SlotRef slot, PKM pk)
	{
		var header = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 12,
		};
		header.Add(BadgeIcons.BadgedSprite(pk, Ui.DetailSpriteSize), 0, 0);
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
		texts.Add(Ui.Label($"{Names.Species(pk.Species)}{(pk.IsShiny ? " ✦闪光" : "")}{(pk.IsEgg ? " · 蛋" : "")}", 19, bold: true));
		texts.Add(Ui.Label($"Lv.{pk.CurrentLevel} · {Names.NatureName((int)pk.Nature)} · {Names.Ability(pk.Ability)}", 13, color: Ui.Sub));
		if (pk.IsNicknamed && !string.IsNullOrWhiteSpace(pk.Nickname))
			texts.Add(Ui.Label($"昵称：{pk.Nickname}", 13, color: Ui.Sub));
		header.Add(texts, 1, 0);
		var toggle = Ui.Button(_detailExpanded ? "收起 ▴" : "展开 ▾", small: true);
		toggle.VerticalOptions = LayoutOptions.Center;
		toggle.Clicked += (_, _) =>
		{
			_detailExpanded = !_detailExpanded;
			Ui.Haptic();
			UpdateDetail();
		};
		header.Add(toggle, 2, 0);

		// Card text must not swallow scroll pans; buttons still work
		// (CascadeInputTransparent=false keeps children interactive).
		var stack = new VerticalStackLayout { Spacing = 10, InputTransparent = true, CascadeInputTransparent = false };
		stack.Add(header);
		if (_detailExpanded)
			stack.Add(DetailExpanded(slot, pk));

		var buttons = new Grid { ColumnSpacing = 6 };
		for (int i = 0; i < 5; i++)
			buttons.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		int buttonIndex = 0;
		void AddButton(string label, bool primary, Func<Task> action)
		{
			var button = Ui.Button(label, primary, small: true);
			button.HorizontalOptions = LayoutOptions.Fill;
			button.Clicked += async (_, _) => await action();
			buttons.Add(button, buttonIndex++, 0);
		}

		AddButton("编辑", true, async () => await Flows.EditSlotAsync(_page, slot));
		AddButton("写入", false, async () =>
		{
			await _page.Navigation.PushAsync(new SlotPickerPage("写入到…", _box, target =>
			{
				SaveSession.SetSlot(target, pk.Clone());
				_selected = target;
				_box = target.Box;
				Refresh();
				return Task.CompletedTask;
			}));
		});
		AddButton("移动", false, () =>
		{
			_moveSource = slot;
			Refresh();
			return Task.CompletedTask;
		});
		AddButton("删除", false, async () =>
		{
			bool confirm = await _page.DisplayAlert("删除宝可梦",
				$"删除{slot.Describe()}的{Names.Species(pk.Species)}？", "删除", "取消");
			if (!confirm)
				return;
			SaveSession.DeleteSlot(slot);
			_selected = null;
			Refresh();
		});
		AddButton("导出", false, async () => await Flows.ExportPkAsync(_page, pk));
		stack.Add(buttons);
		return Ui.CardView(stack);
	}

	/// <summary>Expanded detail: language/ball/version/OT/IDs/item/gender-form/met/IV/EV/moves/legality.</summary>
	private View DetailExpanded(SlotRef slot, PKM pk)
	{
		var stack = new VerticalStackLayout { Spacing = 8 };
		var divider = new BoxView { HeightRequest = 1 };
		divider.Themed(VisualElement.BackgroundColorProperty, Ui.Line);
		stack.Add(divider);

		var items = new List<View>
		{
			InfoItem("语言", LanguageAbbr(pk.Language)),
			InfoItem("精灵球", SpriteValue(Ui.BallSprite(pk.Ball, 26), Names.Ball(pk.Ball))),
			InfoItem("来源版本", Names.VersionName(pk.Version)),
			InfoItem("原训练家 OT", string.IsNullOrWhiteSpace(pk.OriginalTrainerName) ? "—" : pk.OriginalTrainerName),
			InfoItem("TID / SID", $"{pk.GetDisplayTID()} / {pk.GetDisplaySID()}"),
			InfoItem("携带道具", pk.HeldItem > 0
				? SpriteValue(Ui.ItemSprite(pk.HeldItem, 26), Names.Item(pk.HeldItem))
				: TextValue("（无）")),
			InfoItem("性别 / 形态", GenderForm(pk)),
		};
		if (VersionMarker(pk) is { } marker)
			items.Add(InfoItem(marker.Caption, marker.Value));
		int[] ivs = [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE];
		int[] evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE];
		items.Add(InfoItem("个体值 HP/攻/防/特攻/特防/速", $"{string.Join("/", ivs)}（{ivs.Sum()}）"));
		items.Add(InfoItem("努力值 HP/攻/防/特攻/特防/速", $"{string.Join("/", evs)}（{evs.Sum()}）"));

		var grid = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int i = 0; i < items.Count; i++)
		{
			if (i % 2 == 0)
				grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
			grid.Add(items[i], i % 2, i / 2);
		}
		stack.Add(grid);

		stack.Add(InfoItem("相遇", MetText(pk)));
		stack.Add(InfoItem("招式", MovesText(pk)));
		stack.Add(LegalityItem(slot, pk));
		return stack;
	}

	private static View InfoItem(string caption, string value)
		=> InfoItem(caption, TextValue(value));

	private static View InfoItem(string caption, View value)
	{
		var stack = new VerticalStackLayout { Spacing = 1 };
		stack.Add(Ui.Label(caption, 11, color: Ui.Sub));
		stack.Add(value);
		return stack;
	}

	private static Label TextValue(string value)
	{
		var label = Ui.Label(value, 14);
		label.LineBreakMode = LineBreakMode.WordWrap;
		return label;
	}

	private static View SpriteValue(Image sprite, string text)
	{
		var row = new HorizontalStackLayout { Spacing = 6 };
		sprite.VerticalOptions = LayoutOptions.Center;
		row.Add(sprite);
		var label = TextValue(text);
		label.VerticalTextAlignment = TextAlignment.Center;
		row.Add(label);
		return row;
	}

	/// <summary>Language abbreviation only (CHS etc.), never the full name.</summary>
	private static string LanguageAbbr(int language) => language switch
	{
		1 => "JPN",
		2 => "ENG",
		3 => "FRE",
		4 => "ITA",
		5 => "GER",
		7 => "SPA",
		8 => "KOR",
		9 => "CHS",
		10 => "CHT",
		11 => "SPA", // Spanish (LATAM)
		_ => "—",
	};

	private static string GenderForm(PKM pk)
	{
		var gender = pk.Gender switch { 0 => "♂ 雄性", 1 => "♀ 雌性", _ => "无性别" };
		return pk.Form > 0 ? $"{gender} · {Names.FormName(pk.Species, pk.Form, pk.Context)}" : gender;
	}

	/// <summary>
	/// Per-version marker row, following the CURRENT save's game (like
	/// the corner badge): alpha in Arceus/Z-A, dynamax in SwSh, tera
	/// type in SV — an alpha transferred into SV shows 太晶属性 here.
	/// </summary>
	private static (string Caption, View Value)? VersionMarker(PKM pk)
	{
		var context = SaveSession.Save?.Version.Context ?? pk.Context;
		switch (Names.CornerBadge(context, pk))
		{
			case Names.CornerBadgeKind.Alpha:
				return ("头目", TextValue("头目宝可梦"));
			case Names.CornerBadgeKind.Dynamax:
			{
				bool gmax = pk is IGigantamaxReadOnly { CanGigantamax: true };
				int level = pk is IDynamaxLevel dyna ? dyna.DynamaxLevel : 0;
				return ("极巨化", TextValue($"极巨化等级 {level}{(gmax ? " · 超极巨化" : "")}"));
			}
			case Names.CornerBadgeKind.Tera:
			{
				int type = pk is ITeraType tera
					? (byte)tera.TeraType
					: SafeType1(pk);
				var name = type == TeraTypeUtil.Stellar ? "星晶" : Names.TypeName(type);
				if (BadgeIcons.Gem(type) is { } gem)
				{
					var image = BadgeIcons.BadgeImage(gem);
					image.HorizontalOptions = LayoutOptions.Start;
					image.VerticalOptions = LayoutOptions.Center;
					return ("太晶属性", SpriteValue(image, name));
				}
				return ("太晶属性", TextValue(name));
			}
			default:
				return null;
		}
	}

	private static int SafeType1(PKM pk)
	{
		try { return pk.PersonalInfo.Type1; }
		catch { return 0; }
	}

	private static string MetText(PKM pk)
	{
		var parts = new List<string> { $"{Names.LocationName(pk, false)} · Lv.{pk.MetLevel}" };
		if (pk.MetDate is { } metDate)
			parts.Add(metDate.ToString("yyyy-MM-dd"));
		if (pk.FatefulEncounter)
			parts.Add("命运的相遇");
		var text = string.Join(" · ", parts);
		if (pk.IsEgg || pk.EggLocation > 0)
		{
			text += $"\n蛋：{Names.LocationName(pk, true)}";
			if (pk.EggMetDate is { } eggDate)
				text += $" · {eggDate:yyyy-MM-dd}";
		}
		return text;
	}

	private static string MovesText(PKM pk)
	{
		(ushort Move, int Pp)[] moves =
		[
			(pk.Move1, pk.Move1_PP), (pk.Move2, pk.Move2_PP),
			(pk.Move3, pk.Move3_PP), (pk.Move4, pk.Move4_PP),
		];
		var parts = moves.Where(m => m.Move != 0)
			.Select(m => $"{Names.Move(m.Move)}（PP {m.Pp}）")
			.ToList();
		return parts.Count == 0 ? "（无）" : string.Join(" / ", parts);
	}

	private View LegalityItem(SlotRef slot, PKM pk)
	{
		// Background: legality analysis on the UI thread froze the
		// expand animation. Placeholder first, result pops in.
		var stack = new VerticalStackLayout { Spacing = 1 };
		stack.Add(Ui.Label("合法性", 11, color: Ui.Sub));
		var body = new VerticalStackLayout { Spacing = 1 };
		body.Add(Ui.Label("检查中…", 14, color: Ui.Sub));
		stack.Add(body);
		var clone = pk.Clone();
		var sav = SaveSession.Save;
		_ = Task.Run(() =>
		{
			List<string> issues;
			try { issues = Names.LegalityIssues(clone, sav, slot.IsParty); }
			catch { issues = []; }
			MainThread.BeginInvokeOnMainThread(() =>
			{
				body.Children.Clear();
				if (issues.Count == 0)
				{
					var ok = Ui.Label("✓ 合法", 14, bold: true);
					ok.TextColor = Ui.Green;
					body.Add(ok);
				}
				else
				{
					var head = Ui.Label($"✗ 非法（{issues.Count} 项）", 14, bold: true);
					head.TextColor = Ui.Accent;
					body.Add(head);
					foreach (var issue in issues.Take(6))
					{
						var line = Ui.Label("· " + issue, 12, color: Ui.Sub);
						line.LineBreakMode = LineBreakMode.WordWrap;
						body.Add(line);
					}
					if (issues.Count > 6)
						body.Add(Ui.Label($"…还有 {issues.Count - 6} 项，点「编辑」查看全部。", 12, color: Ui.Sub));
				}
			});
		});
		return stack;
	}
}

/// <summary>
/// 盒子一览 (HOME-style): green cubes, box number in the middle,
/// Poké Ball on occupied boxes, occupancy count per box, mini
/// preview of one box pinned on top, cubes scrolling below it.
/// Tap a cube once to preview that box on top (stay on this page),
/// tap the same cube again to enter it (pop + onJump). The initial
/// preview is the current box.
///
/// Viewing only: no drag / cross-box / whole-box swap (removed
/// in v0.3.5 due to bugs). Preview-then-enter is unchanged.
/// </summary>
public sealed class BoxOverviewPage : ContentPage
{
	private readonly Action<int> _onJump;
	private readonly int _currentBox;
	private int _previewBox;
	private bool _entering;

	private readonly Grid _root = new();
	private readonly ScrollView _scroll = new();
	private readonly ContentView _previewHost = new();
	private readonly Label _previewTitle = Ui.Label("", 15, bold: true);
	private readonly Grid _cubeGrid = new() { ColumnSpacing = 8, RowSpacing = 8 };
	private readonly List<(int Slot, Border Cell)> _previewCells = [];
	private Grid? _previewGrid;
	private int _previewSlotCount = -1;
	private readonly List<(int Box, Border Cube)> _cubes = [];

	private static SaveFile Sav => SaveSession.EnsureLoaded();

	public BoxOverviewPage(int currentBox, Action<int> onJump,
		string title = "盒子一览", string? hintText = null)
	{
		Title = title;
		Ui.ApplyPageTheme(this);
		_onJump = onJump;
		var sav = Sav;
		_currentBox = Math.Clamp(currentBox, 0, Math.Max(0, sav.BoxCount - 1));
		_previewBox = _currentBox;

		// Preview fixed on top, cubes scroll below.
		_root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		_root.RowDefinitions.Add(new RowDefinition(GridLength.Star));

		var top = new VerticalStackLayout
		{
			Padding = new Thickness(12, 12, 12, 6),
			Spacing = 6,
		};
		top.Add(Ui.Label(title, 22, bold: true));
		string hint = hintText is not null
			? hintText + " 点一次先预览，再点同一盒子确认。"
			: "点盒子预览，再点同一盒子进入。图标：打开的方块=空盒，打开的方块上有精灵球=有宝可梦未满，闭合的绿方块=已满。";
		var hintLabel = Ui.Label(hint, 13, color: Ui.Sub);
		hintLabel.LineBreakMode = LineBreakMode.WordWrap;
		top.Add(hintLabel);
		_previewTitle.LineBreakMode = LineBreakMode.TailTruncation;
		top.Add(_previewTitle);
		top.Add(_previewHost);
		_root.Add(top, 0, 0);

		var cubeLayout = new VerticalStackLayout
		{
			Padding = new Thickness(12, 8, 12, 16),
			Spacing = 8,
		};
		cubeLayout.Add(_cubeGrid);
		_scroll.Content = cubeLayout;
		_root.Add(_scroll, 0, 1);

		Content = _root;

		RefreshPreview();
		RefreshCubes();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		ScrollLock.SetEnabled(_scroll, true);
	}

	private int CountInBox(int box)
	{
		var sav = Sav;
		int count = 0;
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			if (SaveSession.SafeGetSlot(new SlotRef(false, box, slot)) is not null)
				count++;
		}
		return count;
	}

	private void UpdatePreviewTitle()
	{
		var sav = Sav;
		if (sav.BoxCount <= 0)
		{
			_previewTitle.Text = "当前存档没有盒子数据。";
			return;
		}
		string name = "";
		try
		{
			if (sav is IBoxDetailNameRead named)
				name = named.GetBoxName(_previewBox);
		}
		catch { /* number only */ }
		_previewTitle.Text =
			$"预览：盒子 {_previewBox + 1} · {CountInBox(_previewBox)}/{sav.BoxSlotCount}" +
			(string.IsNullOrWhiteSpace(name) ? "" : $" · {name}") +
			(_previewBox == _currentBox ? "（当前盒子）" : "") +
			" · 再点该盒子进入";
	}

	/// <summary>
	/// Update the pinned preview grid in place: cells are built once
	/// and only their content changes per previewed box (rebuilding
	/// 30 cells + sprites on every cube tap flickered).
	/// </summary>
	private void RefreshPreview()
	{
		UpdatePreviewTitle();
		var sav = Sav;
		if (sav.BoxCount <= 0 || sav.BoxSlotCount <= 0)
		{
			_previewHost.Content = null;
			_previewGrid = null;
			_previewSlotCount = -1;
			return;
		}
		BadgeIcons.ClearPendingLegal();
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		if (_previewGrid is null || _previewSlotCount != sav.BoxSlotCount)
		{
			_previewSlotCount = sav.BoxSlotCount;
			_previewCells.Clear();
			var preview = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
			for (int c = 0; c < columns; c++)
				preview.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			for (int slot = 0; slot < sav.BoxSlotCount; slot++)
			{
				if (slot % columns == 0)
					preview.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
				var cell = new Border
				{
					HeightRequest = 56,
					Padding = new Thickness(2),
					StrokeThickness = 1,
					StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
				};
				cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card2);
				ApplyPreviewStroke(cell);
				_previewCells.Add((slot, cell));
				preview.Add(cell, slot % columns, slot / columns);
			}
			_previewGrid = preview;
			_previewHost.Content = Ui.CardView(preview, 10);
		}
		foreach (var (slot, cell) in _previewCells)
		{
			var pk = SaveSession.SafeGetSlot(new SlotRef(false, _previewBox, slot));
			if (pk is null)
			{
				var plus = Ui.Label("+", 20, color: Ui.Sub);
				plus.HorizontalTextAlignment = TextAlignment.Center;
				plus.VerticalTextAlignment = TextAlignment.Center;
				plus.InputTransparent = true;
				cell.Content = plus;
			}
			else
			{
				var sprite = BadgeIcons.BadgedSprite(pk, 50);
				sprite.HorizontalOptions = LayoutOptions.Center;
				sprite.VerticalOptions = LayoutOptions.Center;
				cell.Content = sprite;
			}
		}
	}

	private static void ApplyPreviewStroke(Border cell)
	{
		cell.StrokeThickness = 1;
		cell.Themed(Border.StrokeProperty, Ui.Line);
	}

	/// <summary>Rebuild the scrolling green-cube grid (counts / balls).</summary>
	private void RefreshCubes()
	{
		_cubes.Clear();
		_cubeGrid.Children.Clear();
		_cubeGrid.RowDefinitions.Clear();
		_cubeGrid.ColumnDefinitions.Clear();
		var sav = Sav;
		const int columns = 5;
		for (int c = 0; c < columns; c++)
			_cubeGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int box = 0; box < sav.BoxCount; box++)
		{
			if (box % columns == 0)
				_cubeGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
			var cube = BuildCube(box);
			_cubes.Add((box, cube));
			_cubeGrid.Add(cube, box % columns, box / columns);
		}
	}

	private Border BuildCube(int box)
	{
		var sav = Sav;
		int count = CountInBox(box);
		bool occupied = count > 0;
		bool full = sav.BoxSlotCount > 0 && count >= sav.BoxSlotCount;

		// HOME-style state icon (not text): empty = open cube
		// (no Pokémon), partial = open cube with a Poké Ball,
		// full = closed green cube.
		var cubeContent = new Grid { InputTransparent = true };
		cubeContent.RowDefinitions.Add(new RowDefinition(GridLength.Star));
		cubeContent.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		var visual = BuildBoxStateVisual(occupied, full);
		visual.HorizontalOptions = LayoutOptions.Center;
		visual.VerticalOptions = LayoutOptions.Center;
		cubeContent.Add(visual, 0, 0);
		var countLabel = new Label
		{
			Text = $"{box + 1} · {count}/{sav.BoxSlotCount}",
			FontSize = 12,
			FontAttributes = FontAttributes.Bold,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
		};
		cubeContent.Add(countLabel, 0, 1);

		var cube = new Border
		{
			Content = cubeContent,
			HeightRequest = 84,
			StrokeThickness = 3,
			Padding = new Thickness(4),
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
			BackgroundColor = full
				? Color.FromArgb("#1E7A34")
				: occupied ? Color.FromArgb("#2E9E4F") : Color.FromArgb("#9CCB86"),
		};
		ApplyCubeStroke(box, cube);

		int captured = box;
		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, _) => OnCubeTapped(captured);
		cube.GestureRecognizers.Add(tap);
		return cube;
	}

	/// <summary>
	/// HOME box state icon drawn with polygons: empty = open
	/// cube (no ball); partial = open cube with a Poké Ball;
	/// full = closed green cube.
	/// </summary>
	private static Grid BuildBoxStateVisual(bool occupied, bool full)
	{
		var grid = new Grid
		{
			WidthRequest = 56,
			HeightRequest = 52,
			InputTransparent = true,
		};
		Microsoft.Maui.Controls.Shapes.Polygon Poly(string fill, params Point[] points)
		{
			var polygon = new Microsoft.Maui.Controls.Shapes.Polygon
			{
				Fill = new SolidColorBrush(Color.FromArgb(fill)),
				Stroke = new SolidColorBrush(Colors.White),
				StrokeThickness = 1,
				InputTransparent = true,
			};
			polygon.Points = new PointCollection(points);
			return polygon;
		}
		if (full)
		{
			// Full: closed cube (top / left / right faces).
			grid.Add(Poly("#7AC74F", new Point(28, 4), new Point(48, 14), new Point(28, 24), new Point(8, 14)));
			grid.Add(Poly("#2E9E4F", new Point(8, 14), new Point(28, 24), new Point(28, 48), new Point(8, 38)));
			grid.Add(Poly("#1E7A34", new Point(28, 24), new Point(48, 14), new Point(48, 38), new Point(28, 48)));
			return grid;
		}
		// Open cube (empty or partial): flaps, dark interior, walls.
		grid.Add(Poly("#7AC74F", new Point(10, 28), new Point(0, 18), new Point(14, 10), new Point(28, 18)));
		grid.Add(Poly("#66BB6A", new Point(46, 28), new Point(56, 18), new Point(42, 10), new Point(28, 18)));
		grid.Add(Poly("#14532D", new Point(28, 18), new Point(46, 28), new Point(28, 38), new Point(10, 28)));
		grid.Add(Poly("#2E9E4F", new Point(10, 28), new Point(28, 38), new Point(28, 52), new Point(10, 42)));
		grid.Add(Poly("#1E7A34", new Point(28, 38), new Point(46, 28), new Point(46, 42), new Point(28, 52)));
		if (occupied)
		{
			// Partial: ball = has Pokémon, not full.
			var ball = Ui.BallSprite(4, 28);
			ball.HorizontalOptions = LayoutOptions.Center;
			ball.VerticalOptions = LayoutOptions.Start;
			ball.InputTransparent = true;
			grid.Add(ball);
		}
		return grid;
	}

	private void ApplyCubeStroke(int box, Border cube)
	{
		// Previewed box is highlighted; every other cube keeps the
		// plain dark-green outline.
		bool isPreview = box == _previewBox;
		cube.StrokeThickness = 3; // constant: thickness relayouts
		cube.Stroke = isPreview ? Ui.Accent : Color.FromArgb("#1E7A34");
	}

	private void UpdateCubeHighlights()
	{
		foreach (var (box, cube) in _cubes)
			ApplyCubeStroke(box, cube);
	}

	/// <summary>
	/// Tap once = preview that box on top and stay; tap the same
	/// (already previewed) cube again = enter it.
	/// </summary>
	private async void OnCubeTapped(int box)
	{
		if (_entering)
			return;
		Ui.Haptic();
		if (box != _previewBox)
		{
			_previewBox = box;
			RefreshPreview();
			UpdateCubeHighlights();
			return;
		}
		_entering = true;
		try
		{
			await Navigation.PopAsync();
			_onJump(box);
		}
		catch
		{
			_entering = false;
		}
	}

}

/// <summary>
/// 队伍： party list with edit / write-to-box / move / delete.
/// Double-tap a row to edit; long-press drag to swap party positions.
/// </summary>
public sealed class PartyView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private readonly ScrollView _scroll;
	private readonly List<(SlotRef Slot, Border Cell)> _rowList = [];
	private SlotDragController? _controller;
	private DateTime _lastNavigation = DateTime.MinValue;
	private VerticalStackLayout? _partyList;
	private Label? _partyEmptyLabel;

	public PartyView(Page page)
	{
		_page = page;
		_scroll = new ScrollView { Content = _layout };
		Content = _scroll;
		Refresh();
	}

	public void Refresh()
	{
		ScrollLock.SetEnabled(_scroll, true); // never leave a stale drag lock
		var sav = SaveSession.EnsureLoaded();
		BadgeIcons.ClearPendingLegal();
		if (_partyList is null)
		{
			// Skeleton once; rows reused across refreshes/swaps.
			_layout.Add(Ui.Label("队伍", 26, bold: true));
			_layout.Add(Ui.Label("双击直接编辑，长按拖动交换位置", 13, color: Ui.Sub));
			_partyEmptyLabel = Ui.Label("这个版本没有队伍（宝可梦都在盒子里）。", 14, color: Ui.Sub);
			_layout.Add(_partyEmptyLabel);
			_partyList = new VerticalStackLayout { Spacing = 8 };
			var host = new Grid();
			host.Add(_partyList);
			_layout.Add(host);

			_controller = new SlotDragController
			{
				Container = host,
				Targets = () => _rowList,
				CanDrag = slot => SaveSession.SafeGetSlot(slot) is not null,
				OnTap = slot =>
				{
					if (SaveSession.SafeGetSlot(slot) is null)
						_ = PickBoxSlotAsync(slot, swap: false);
				},
				OnDoubleTap = slot =>
				{
					if (SaveSession.SafeGetSlot(slot) is not null)
						_ = OpenEditAsync(slot);
				},
				OnSwap = (source, target) =>
				{
					try { SaveSession.SwapSlots(source, target); }
					catch (Exception ex) { _ = _page.DisplayAlert("移动失败", ex.Message, "好"); }
					UpdateRow(source.Slot);
					UpdateRow(target.Slot);
				},
				RestoreVisual = (cell, _) =>
				{
					cell.StrokeThickness = 2;
					cell.Themed(Border.StrokeProperty, Ui.Line);
				},
				OnLift = () => ScrollLock.SetEnabled(_scroll, false),
				OnDragEnd = () => ScrollLock.SetEnabled(_scroll, true),
			};
			for (int i = 0; i < 6; i++)
			{
				int captured = i;
				var card = Ui.CardView(new Label());
				card.StrokeThickness = 2;
				_controller.Attach(card, () => new SlotRef(true, 0, captured));
				_rowList.Add((new SlotRef(true, 0, i), card));
				_partyList.Add(card);
			}
		}
		bool hasParty = sav.HasParty;
		if (_partyEmptyLabel is not null)
			_partyEmptyLabel.IsVisible = !hasParty;
		_partyList.IsVisible = hasParty;
		if (!hasParty)
			return;
		for (int i = 0; i < 6; i++)
			UpdateRow(i);
	}

	private void UpdateRow(int index)
	{
		if (index < 0 || index >= _rowList.Count)
			return;
		var sav = SaveSession.EnsureLoaded();
		var slot = new SlotRef(true, 0, index);
		var pk = index < Math.Clamp(sav.PartyCount, 0, 6) ? SaveSession.SafeGetSlot(slot) : null;
		var card = _rowList[index].Cell;
		card.Content = PartyRowContent(slot, pk);
		if (card.StrokeThickness != 2)
			card.StrokeThickness = 2;
		if (card.Stroke is not SolidColorBrush brush || brush.Color != Ui.ThemedColor(Ui.Line))
			card.Themed(Border.StrokeProperty, Ui.Line);
	}

	/// <summary>Guard against double-tap pushing the same page twice.</summary>
	private bool TryBeginNavigation()
	{
		var now = DateTime.UtcNow;
		if (now - _lastNavigation < TimeSpan.FromMilliseconds(700))
			return false;
		_lastNavigation = now;
		return true;
	}

	private async Task OpenEditAsync(SlotRef slot)
	{
		if (!TryBeginNavigation())
			return;
		Ui.Haptic();
		await Flows.EditSlotAsync(_page, slot);
	}

	private View PartyRowContent(SlotRef slot, PKM? pk)
	{
		if (pk is null)
			return Ui.Label("＋ 空位（从盒子移入）", 15, color: Ui.Sub);

		// Sprite/texts transparent so scroll & drag gestures starting
		// on them reach the card / ScrollView; buttons stay tappable
		// via CascadeInputTransparent=false on the outer stack.
		var row = new HorizontalStackLayout { Spacing = 12, InputTransparent = true };
		row.Add(BadgeIcons.BadgedSprite(pk, Ui.PartySpriteSize, isParty: true));
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
		texts.Add(Ui.Label($"{Names.Species(pk.Species)}{(pk.IsShiny ? " ✦" : "")}", 17, bold: true));
		texts.Add(Ui.Label($"Lv.{pk.CurrentLevel} · {Names.NatureName((int)pk.Nature)} · {Names.Ability(pk.Ability)}", 13, color: Ui.Sub));
		row.Add(texts);
		row.Add(new Microsoft.Maui.Controls.BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand });
		var chevron = Ui.Label("›", 22, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		row.Add(chevron);

		var stack = new VerticalStackLayout { Spacing = 8, InputTransparent = true, CascadeInputTransparent = false };
		stack.Add(row);
		// Weighted columns: 与盒子交换 gets the widest share so its
		// final 换 is never truncated (equal quarters clipped it).
		var buttons = new Grid { ColumnSpacing = 6 };
		foreach (double weight in new[] { 0.85, 1.25, 1.65, 0.85 })
			buttons.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(weight, GridUnitType.Star)));
		int buttonIndex = 0;
		void AddButton(string label, bool primary, Func<Task> action)
		{
			var button = Ui.Button(label, primary, small: true);
			button.FontSize = 13;
			button.Padding = new Thickness(2, 7);
			button.HorizontalOptions = LayoutOptions.Fill;
			button.Clicked += async (_, _) =>
			{
				// A drag ending over a button must not also click it.
				if (_controller?.SuppressActions == true)
					return;
				await action();
			};
			buttons.Add(button, buttonIndex++, 0);
		}
		AddButton("编辑", true, async () => await OpenEditAsync(slot));
		AddButton("写入盒子", false, async () =>
		{
			await _page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async target =>
			{
				SaveSession.SetSlot(target, pk.Clone());
				await _page.DisplayAlert("已写入", $"{Names.Species(pk.Species)} 已写入{target.Describe()}。", "好");
			}));
		});
		AddButton("与盒子交换", false, async () => await PickBoxSlotAsync(slot, swap: true));
		AddButton("删除", false, async () =>
		{
			// The party must always keep at least one Pokémon.
			if (!await EnsurePartyKeepsOneAsync("删除"))
				return;
			bool confirm = await _page.DisplayAlert("删除宝可梦",
				$"删除队伍里的{Names.Species(pk.Species)}？", "删除", "取消");
			if (!confirm)
				return;
			if (!await EnsurePartyKeepsOneAsync("删除"))
				return;
			SaveSession.DeleteSlot(slot);
			Refresh();
		});
		stack.Add(buttons);
		return stack;
	}

	/// <summary>Occupied party slots (PartyCount can include gaps).</summary>
	private static int PartyOccupiedCount()
	{
		int count = 0;
		for (int i = 0; i < 6; i++)
		{
			if (SaveSession.SafeGetSlot(new SlotRef(true, 0, i)) is not null)
				count++;
		}
		return count;
	}

	/// <summary>
	/// Party must keep at least 1 Pokémon: the last one cannot be
	/// deleted or moved out to a box. Shows a prompt and returns
	/// false when the action would empty the party. (写入盒子 copies
	/// and 与盒子交换 with an occupied slot keep the count, so they
	/// are not blocked.)
	/// </summary>
	private async Task<bool> EnsurePartyKeepsOneAsync(string action)
	{
		if (PartyOccupiedCount() > 1)
			return true;
		await _page.DisplayAlert("队伍至少保留一只",
			$"队伍里只剩最后一只宝可梦，不能{action}。先从盒子移入另一只，再{action}它。", "好");
		return false;
	}

	/// <summary>
	/// Party &lt;-&gt; box picker: paged by box like the home page
	/// (SlotPickerPage prev/next), NOT one long list of every box.
	/// Swap mode: only occupied slots are tappable. Move-in mode
	/// (empty party slot): pick an occupied box slot to move in.
	/// </summary>
	private async Task PickBoxSlotAsync(SlotRef partySlot, bool swap)
	{
		if (!TryBeginNavigation())
			return;
		await _page.Navigation.PushAsync(new SlotPickerPage(
			swap ? "选择盒子宝可梦交换" : "选择盒子宝可梦移入", 0,
			async boxSlot =>
			{
				// Swapping the last party Pokémon into an EMPTY box
				// slot would move it out and empty the party: block.
				// (Picker only enables occupied slots today; this
				// keeps the invariant if that ever changes.)
				if (swap && SaveSession.SafeGetSlot(boxSlot) is null
					&& !await EnsurePartyKeepsOneAsync("移出队伍"))
					return;
				try { SaveSession.SwapSlots(partySlot, boxSlot); }
				catch (Exception ex) { _ = _page.DisplayAlert("交换失败", ex.Message, "好"); }
				Refresh();
			},
			slotEnabled: pk => pk is not null,
			confirmOverwrite: false,
			hint: swap
				? "用 ‹ › 翻盒子，点一只宝可梦与队伍交换（空位不可选）。"
				: "用 ‹ › 翻盒子，点一只宝可梦移入队伍空位（空位不可选）。"));
	}

}

/// <summary>设置： template version switching, defaults, trainer info, appearance.</summary>
public sealed class SettingsView : ContentView
{
	private readonly Page _page;
	private readonly Action _onSaveChanged;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private int _layoutBox;
	private bool _validatingAll;

	public SettingsView(Page page, Action onSaveChanged)
	{
		_page = page;
		_onSaveChanged = onSaveChanged;
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	public void Refresh()
	{
		var sav = SaveSession.EnsureLoaded();
		_layout.Children.Clear();
		_layout.Add(Ui.Label("设置", 26, bold: true));

		// Template version
		_layout.Add(Ui.Label("存档模板", 18, bold: true));
		_layout.Add(Ui.Label("空白存档版本：随时切换，重新生成空白模板；已导入的存档切换后会被替换（请先导出）。", 13, color: Ui.Sub));
		var currentLabel = Names.TemplateVersions
			.FirstOrDefault(v => v.Version == SaveSession.TemplateVersion).Label
			?? Names.VersionName(SaveSession.TemplateVersion);
		_layout.Add(Ui.ValueRow("空白存档版本", currentLabel, async () =>
		{
			var items = Names.TemplateVersions
				.Select(v => new PickerItem((int)v.Version, v.Label,
					v.Version == SaveSession.TemplateVersion ? "当前" : null))
				.ToList();
			await _page.Navigation.PushAsync(new PickerPage("选择存档版本", items, async item =>
			{
				var version = (GameVersion)item.Id;
				if (!SaveSession.IsTemplate || SaveSession.Edited)
				{
					bool confirm = await _page.DisplayAlert("切换版本",
						"当前存档会被空白模板替换，未导出的修改会丢失。继续吗？", "切换", "取消");
					if (!confirm)
						return;
				}
				SaveSession.LoadTemplate(version);
				_onSaveChanged();
				Refresh();
			}));
		}));

		// Save page （存档）: file menu + checks + dex + box layout.
		AddSaveSection(sav);

		// Defaults for new Pokémon
		_layout.Add(Ui.Label("训练家信息（新建宝可梦默认）", 18, bold: true));
		_layout.Add(EntryRow("OT 名称", SaveSession.DefaultOT, v => SaveSession.DefaultOT = v));
		_layout.Add(EntryRow("TID", SaveSession.DefaultTID.ToString(),
			v => { if (uint.TryParse(v, out var n)) SaveSession.DefaultTID = n; }, Keyboard.Numeric));
		_layout.Add(EntryRow("SID", SaveSession.DefaultSID.ToString(),
			v => { if (uint.TryParse(v, out var n)) SaveSession.DefaultSID = n; }, Keyboard.Numeric));

		// Current save trainer info
		_layout.Add(Ui.Label("当前存档训练家", 18, bold: true));
		_layout.Add(EntryRow("名字", sav.OT, v => { sav.OT = v.Trim(); SaveSession.Edited = true; }));
		_layout.Add(EntryRow("TID", sav.DisplayTID.ToString(), v =>
		{
			if (uint.TryParse(v, out var n)) { sav.DisplayTID = n; SaveSession.Edited = true; }
		}, Keyboard.Numeric));
		_layout.Add(EntryRow("SID", sav.DisplaySID.ToString(), v =>
		{
			if (uint.TryParse(v, out var n)) { sav.DisplaySID = n; SaveSession.Edited = true; }
		}, Keyboard.Numeric));
		_layout.Add(Ui.ValueRow("性别", sav.Gender == 0 ? "男" : "女", async () =>
		{
			await _page.Navigation.PushAsync(new PickerPage("训练家性别",
				[new PickerItem(0, "男"), new PickerItem(1, "女")], item =>
				{
					sav.Gender = (byte)item.Id;
					SaveSession.Edited = true;
					Refresh();
					return Task.CompletedTask;
				}));
		}));
		// Money accessor throws on some blank templates (Z-A / SV / PLA):
		// guard it so switching version in 设置 never crashes.
		try
		{
			_layout.Add(EntryRow("金钱", sav.Money.ToString(), v =>
			{
				try
				{
					if (uint.TryParse(v, out var n))
					{
						sav.Money = Math.Min(n, (uint)Math.Max(sav.MaxMoney, 0));
						SaveSession.Edited = true;
					}
				}
				catch { /* unsupported on this template */ }
			}, Keyboard.Numeric));
		}
		catch
		{
			_layout.Add(Ui.ValueRow("金钱", "此版本模板不支持", () => Task.CompletedTask));
		}

		AddTrainerExtras(sav);

		// Appearance
		_layout.Add(Ui.Label("外观", 18, bold: true));
		var appearance = new HorizontalStackLayout { Spacing = 8 };
		string[] labels = ["跟随系统", "浅色", "深色"];
		for (int i = 0; i < 3; i++)
		{
			int index = i;
			var chip = Ui.Chip(labels[i], SaveSession.Appearance == i);
			chip.Clicked += (_, _) =>
			{
				SaveSession.Appearance = index;
				App.ApplyAppearance();
				Refresh();
			};
			appearance.Add(chip);
		}
		_layout.Add(appearance);
		_layout.Add(Ui.ValueRow("语言", "简体中文", () => Task.CompletedTask));

		_layout.Add(Ui.Label($"PKHeX iOS v{AppInfo.Current.VersionString} · 基于 PKHeX.Core（GPL-3.0）\n导入时自动在 App 内备份原始存档。修改前请自行备份。", 12, color: Ui.Sub));
	}


	/// <summary>
	/// 存档 section (desktop save-page functions, per-version guarded):
	/// 读取存档 / 保存SAV / 保存PKM / 验证校验值 / 校验所有宝可梦 /
	/// 保存BAK / 图鉴完成度 / 盒子布局（改名+壁纸）.
	/// </summary>
	private void AddSaveSection(SaveFile sav)
	{
		_layout.Add(Ui.Label("存档", 18, bold: true));
		_layout.Add(Ui.Label(
			$"{Names.VersionName(sav.Version)} · 第 {sav.Generation} 世代 · 盒子 {sav.BoxCount} 个" +
			(SaveSession.IsTemplate ? " · 空白模板" : $" · {SaveSession.FileName}"),
			13, color: Ui.Sub));

		_layout.Add(Ui.ValueRow("读取存档", "选择文件", async () =>
		{
			await Flows.ImportSaveAsync(_page);
			_onSaveChanged();
			Refresh();
		}));
		_layout.Add(Ui.ValueRow("保存SAV", "导出存档", async () =>
		{
			await Flows.ExportSaveAsync(_page);
			Refresh();
		}));

		// 保存PKM: open the box picker and export the chosen Pokémon
		// (occupied slots only), instead of silently taking the first.
		int boxOccupied = 0;
		for (int box = 0; box < sav.BoxCount; box++)
		{
			for (int slot = 0; slot < sav.BoxSlotCount; slot++)
			{
				if (SaveSession.SafeGetSlot(new SlotRef(false, box, slot)) is not null)
					boxOccupied++;
			}
		}
		_layout.Add(Ui.ValueRow("保存PKM（单只）",
			boxOccupied > 0 ? "选择盒子里的宝可梦" : "盒子为空",
			async () =>
			{
				if (boxOccupied == 0)
				{
					await _page.DisplayAlert("保存PKM",
						"盒子里没有宝可梦。队伍里的宝可梦可先在「队伍」页「写入盒子」，再到这里保存。", "好");
					return;
				}
				await _page.Navigation.PushAsync(new SlotPickerPage(
					"选择要保存的宝可梦", 0,
					async slot =>
					{
						if (SaveSession.SafeGetSlot(slot) is { } pk)
							await Flows.ExportPkAsync(_page, pk);
					},
					slotEnabled: pk => pk is not null,
					confirmOverwrite: false,
					hint: "用 ‹ › 翻盒子，点标题打开盒子一览，点一只宝可梦保存为单只文件（空位不可选）。"));
			}));

		// 保存箱子信息: desktop format .bin — all boxes pcdata.bin,
		// one box boxdata {name}.bin (concatenated box slots).
		_layout.Add(Ui.ValueRow("保存箱子信息",
			$"全部盒子 / 选择一个盒子 · 共 {boxOccupied} 只 · .bin",
			async () =>
			{
				string choice = await _page.DisplayActionSheet(
					"保存箱子信息", "取消", null, "全部盒子", "选择一个盒子");
				if (choice == "全部盒子")
				{
					await ExportBoxesBinAsync(sav, null);
				}
				else if (choice == "选择一个盒子")
				{
					await _page.Navigation.PushAsync(new BoxOverviewPage(0,
						box => { _ = ExportBoxesBinAsync(sav, box); },
						title: "选择要导出的盒子",
						hintText: "点一个绿色盒子，导出该盒子为 .bin 文件。"));
				}
			}));

		// 验证校验值
		string checksumText;
		try { checksumText = sav.ChecksumsValid ? "✓ 有效" : "✗ 无效（导出时会自动重算）"; }
		catch { checksumText = "此版本不支持"; }
		_layout.Add(Ui.ValueRow("验证校验值", checksumText, async () =>
		{
			string info;
			try
			{
				info = (sav.ChecksumsValid ? "校验值有效。\n" : "校验值无效，导出 SAV 时 PKHeX 会自动重算修复。\n")
					+ sav.ChecksumInfo;
			}
			catch (Exception ex) { info = $"无法读取校验信息：{ex.Message}"; }
			await _page.DisplayAlert("验证校验值", info, "好");
		}));

		// 校验所有宝可梦 (background: a full box set can be 1000+ checks)
		_layout.Add(Ui.ValueRow("校验所有宝可梦", _validatingAll ? "校验中…" : "开始校验", async () =>
		{
			if (_validatingAll)
				return;
			_validatingAll = true;
			Refresh();
			try
			{
				var result = await Task.Run(() =>
				{
					int total = 0;
					var illegal = new List<string>();
					void Check(SlotRef slot, bool isParty)
					{
						var pk = SaveSession.SafeGetSlot(slot);
						if (pk is null)
							return;
						total++;
						var issues = Names.LegalityIssues(pk, sav, isParty);
						if (issues.Count > 0)
							illegal.Add($"{slot.Describe()} {Names.Species(pk.Species)}（{issues.Count} 项）");
					}
					if (sav.HasParty)
					{
						for (int i = 0; i < Math.Clamp(sav.PartyCount, 0, 6); i++)
							Check(new SlotRef(true, 0, i), true);
					}
					for (int box = 0; box < sav.BoxCount; box++)
					{
						for (int slot = 0; slot < sav.BoxSlotCount; slot++)
							Check(new SlotRef(false, box, slot), false);
					}
					return (total, illegal);
				});
				string message = result.illegal.Count == 0
					? $"共 {result.total} 只，全部合法 ✓"
					: $"共 {result.total} 只，非法 {result.illegal.Count} 只：\n"
						+ string.Join("\n", result.illegal.Take(20))
						+ (result.illegal.Count > 20 ? $"\n…还有 {result.illegal.Count - 20} 只" : "");
				await _page.DisplayAlert("校验所有宝可梦", message, "好");
			}
			catch (Exception ex)
			{
				await _page.DisplayAlert("校验失败", ex.Message, "好");
			}
			finally
			{
				_validatingAll = false;
				Refresh();
			}
		}));

		// 保存BAK: original imported backup if we have one, else current bytes.
		_layout.Add(Ui.ValueRow("保存BAK（备份）",
			SaveSession.BackupPath is not null ? "导入时的原始备份" : "当前存档副本",
			async () =>
			{
				try
				{
					string path;
					if (SaveSession.BackupPath is { } backup && File.Exists(backup))
					{
						path = Path.Combine(FileSystem.CacheDirectory, SaveSession.FileName + ".bak");
						File.Copy(backup, path, overwrite: true);
					}
					else
					{
						path = Path.Combine(FileSystem.CacheDirectory, SaveSession.FileName + ".bak");
						await File.WriteAllBytesAsync(path, SaveSession.ExportBytes());
					}
					await Share.Default.RequestAsync(new ShareFileRequest
					{
						Title = "保存BAK",
						File = new ShareFile(path),
					});
				}
				catch (Exception ex)
				{
					await _page.DisplayAlert("保存BAK失败", ex.Message, "好");
				}
			}));

		// 图鉴完成度： per section (本体 / DLC / 其他), not just total.
		try
		{
			if (sav.HasPokeDex)
			{
				var sections = Names.DexSections(sav);
				var perSection = sections
					.Select(sec => (sec.Name, Names.DexSectionCompletion(sav, sec)))
					.Where(x => x.Item2.Total > 0)
					.ToList();
				var (seen, caught, total) = Names.DexCompletion(sav);
				if (total > 0 && perSection.Count > 0)
				{
					// Short label on the row; per-section detail on tap.
					string summary = $"捕获 {caught}/{total}";
					string detail = string.Join("\n", perSection.Select(x =>
						$"{x.Name}：见过 {x.Item2.Seen}/{x.Item2.Total} · 捕获 {x.Item2.Caught}/{x.Item2.Total} · 闪光 {x.Item2.Shiny}/{x.Item2.Total}"))
						+ $"\n全部：见过 {seen}/{total}（{seen * 100.0 / total:F1}%）· 捕获 {caught}/{total}（{caught * 100.0 / total:F1}%）";
					_layout.Add(Ui.ValueRow("图鉴完成度", summary,
						async () => await _page.DisplayAlert("图鉴完成度", detail, "好")));
				}
				else
					_layout.Add(Ui.ValueRow("图鉴完成度", "此版本无图鉴数据", () => Task.CompletedTask));
			}
			else
				_layout.Add(Ui.ValueRow("图鉴完成度", "此版本无图鉴数据", () => Task.CompletedTask));
		}
		catch
		{
			_layout.Add(Ui.ValueRow("图鉴完成度", "此版本不支持", () => Task.CompletedTask));
		}

		// 盒子布局： rename / wallpaper for a chosen box (per-version interfaces).
		if (sav.BoxCount > 0 && (sav is IBoxDetailName || sav is IBoxDetailWallpaper))
		{
			_layoutBox = Math.Clamp(_layoutBox, 0, sav.BoxCount - 1);
			_layout.Add(Ui.ValueRow("盒子布局 · 选择盒子", $"盒子 {_layoutBox + 1} / {sav.BoxCount}", async () =>
			{
				await _page.Navigation.PushAsync(new BoxOverviewPage(_layoutBox, box =>
				{
					_layoutBox = box;
					Refresh();
				}));
			}));
			if (sav is IBoxDetailName named)
			{
				string currentName = "";
				try { currentName = named.GetBoxName(_layoutBox); }
				catch { /* leave blank */ }
				_layout.Add(EntryRow($"盒子 {_layoutBox + 1} 名称", currentName, v =>
				{
					try
					{
						named.SetBoxName(_layoutBox, v.Trim());
						SaveSession.Edited = true;
					}
					catch { /* name length/encoding limits per version */ }
				}));
			}
			if (sav is IBoxDetailWallpaper wallpaper)
			{
				int currentWallpaper = 0;
				try { currentWallpaper = wallpaper.GetBoxWallpaper(_layoutBox); }
				catch { /* leave 0 */ }
				_layout.Add(EntryRow($"盒子 {_layoutBox + 1} 壁纸编号", currentWallpaper.ToString(), v =>
				{
					try
					{
						if (int.TryParse(v, out var n))
						{
							wallpaper.SetBoxWallpaper(_layoutBox, Math.Clamp(n, 0, 99));
							SaveSession.Edited = true;
						}
					}
					catch { /* unsupported range on this version */ }
				}, Keyboard.Numeric));
			}
		}
	}

	/// <summary>
	/// 保存箱子信息, desktop PKHeX format: all boxes = pcdata.bin
	/// (SaveFile.GetPCBinary), one box = boxdata {name}.bin
	/// (SaveFile.GetBoxBinary) — concatenated fixed-size box slots,
	/// empty slots included, NOT a zip of single files.
	/// </summary>
	private async Task ExportBoxesBinAsync(SaveFile sav, int? onlyBox)
	{
		try
		{
			byte[] bytes;
			string fileName;
			int count = 0;
			if (onlyBox is { } b)
			{
				bytes = sav.GetBoxBinary(b);
				string boxName = $"Box {b + 1}";
				try
				{
					if (sav is IBoxDetailNameRead named)
						boxName = named.GetBoxName(b);
				}
				catch { /* keep default name */ }
				foreach (var c in Path.GetInvalidFileNameChars())
					boxName = boxName.Replace(c, '_');
				fileName = $"boxdata {boxName}.bin";
				for (int slot = 0; slot < sav.BoxSlotCount; slot++)
					if (SaveSession.SafeGetSlot(new SlotRef(false, b, slot)) is not null)
						count++;
			}
			else
			{
				bytes = sav.GetPCBinary();
				fileName = "pcdata.bin";
				for (int box = 0; box < sav.BoxCount; box++)
					for (int slot = 0; slot < sav.BoxSlotCount; slot++)
						if (SaveSession.SafeGetSlot(new SlotRef(false, box, slot)) is not null)
							count++;
			}
			string path = Path.Combine(FileSystem.CacheDirectory, fileName);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = onlyBox is { } bb
					? $"保存盒子 {bb + 1} 信息（{count} 只，.bin）"
					: $"保存全部盒子信息（{count} 只，.bin）",
				File = new ShareFile(path),
			});
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("保存箱子信息失败", ex.Message, "好");
		}
	}

	/// <summary>
	/// 训练家信息 expanded fields: language, play time, and the
	/// per-version currency （联盟点数/BP/节庆币） where the concrete
	/// save type exposes one. Every accessor is guarded — blank
	/// templates of some versions throw on unsupported fields.
	/// </summary>
	private void AddTrainerExtras(SaveFile sav)
	{
		// Language
		try
		{
			int language = sav.Language;
			if (language >= 0)
			{
				(string Label, int Id)[] languages =
				[
					("日语 JPN", 1), ("英语 ENG", 2), ("法语 FRE", 3), ("意大利语 ITA", 4),
					("德语 GER", 5), ("西班牙语 SPA", 7), ("韩语 KOR", 8),
					("简体中文 CHS", 9), ("繁体中文 CHT", 10),
				];
				string current = languages.FirstOrDefault(l => l.Id == language).Label ?? $"语言 {language}";
				_layout.Add(Ui.ValueRow("训练家语言", current, async () =>
				{
					var items = languages.Select(l => new PickerItem(l.Id, l.Label)).ToList();
					await _page.Navigation.PushAsync(new PickerPage("训练家语言", items, item =>
					{
						try
						{
							sav.Language = item.Id;
							SaveSession.Edited = true;
						}
						catch { /* unsupported on this template */ }
						Refresh();
						return Task.CompletedTask;
					}));
				}));
			}
		}
		catch { /* no language field on this version */ }

		// Play time
		try
		{
			int hours = sav.PlayedHours;
			int minutes = sav.PlayedMinutes;
			int seconds = sav.PlayedSeconds;
			_layout.Add(Ui.ValueRow("游戏时间", $"{hours}:{minutes:00}:{seconds:00}", () => Task.CompletedTask));
			_layout.Add(EntryRow("游戏时间 · 小时", hours.ToString(), v =>
			{
				try
				{
					if (int.TryParse(v, out var n))
					{
						sav.PlayedHours = Math.Clamp(n, 0, 9999);
						SaveSession.Edited = true;
					}
				}
				catch { /* unsupported */ }
			}, Keyboard.Numeric));
			_layout.Add(EntryRow("游戏时间 · 分钟", minutes.ToString(), v =>
			{
				try
				{
					if (int.TryParse(v, out var n))
					{
						sav.PlayedMinutes = Math.Clamp(n, 0, 59);
						SaveSession.Edited = true;
					}
				}
				catch { /* unsupported */ }
			}, Keyboard.Numeric));
		}
		catch { /* no play-time field on this version */ }

		// Per-version currency (BP etc.) via concrete save types.
		try
		{
			switch (sav)
			{
				case SAV9SV sv:
					_layout.Add(EntryRow("联盟点数 LP", sv.LeaguePoints.ToString(), v =>
					{
						try
						{
							if (uint.TryParse(v, out var n)) { sv.LeaguePoints = n; SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
				case SAV8SWSH swsh:
					_layout.Add(EntryRow("BP（对战点数）", swsh.Misc.BP.ToString(), v =>
					{
						try
						{
							if (int.TryParse(v, out var n)) { swsh.Misc.BP = Math.Max(n, 0); SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
				case SAV8BS bdsp:
					_layout.Add(EntryRow("BP（对战点数）", bdsp.BattleTower.BP.ToString(), v =>
					{
						try
						{
							if (uint.TryParse(v, out var n)) { bdsp.BattleTower.BP = n; SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
				case SAV6AO ao:
					_layout.Add(EntryRow("BP（对战点数）", ao.Misc.BP.ToString(), v =>
					{
						try
						{
							if (int.TryParse(v, out var n)) { ao.Misc.BP = Math.Max(n, 0); SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
				case SAV6XY xy:
					_layout.Add(EntryRow("BP（对战点数）", xy.Misc.BP.ToString(), v =>
					{
						try
						{
							if (int.TryParse(v, out var n)) { xy.Misc.BP = Math.Max(n, 0); SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
				case SAV7 festa:
					_layout.Add(EntryRow("节庆币 FC", festa.Festa.FestaCoins.ToString(), v =>
					{
						try
						{
							if (int.TryParse(v, out var n)) { festa.Festa.FestaCoins = Math.Max(n, 0); SaveSession.Edited = true; }
						}
						catch { /* unsupported */ }
					}, Keyboard.Numeric));
					break;
			}
		}
		catch { /* currency block unavailable on this template */ }
	}

	private Border EntryRow(string label, string value, Action<string> set, Keyboard? keyboard = null)
	{
		var entry = Ui.Entry(value, label, keyboard);
		entry.WidthRequest = 190;
		entry.HorizontalTextAlignment = TextAlignment.End;
		entry.Unfocused += (_, _) => set(entry.Text ?? "");
		entry.Completed += (_, _) => set(entry.Text ?? "");
		return Ui.Row(label, entry);
	}
}

/// <summary>Haptic feedback for gestures (MAUI HapticFeedback, as in Ui.Haptic).</summary>
internal static class TouchFeedback
{
	public static void Click() => Ui.Haptic();

	public static void Lift()
	{
		try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
		catch { /* simulator / unsupported */ }
	}
}

/// <summary>Disable ScrollView scrolling while a drag is in progress (iOS).</summary>
internal static class ScrollLock
{
	public static void SetEnabled(ScrollView scroll, bool enabled)
	{
#if IOS
		if (scroll.Handler?.PlatformView is UIScrollView platform)
			platform.ScrollEnabled = enabled;
#endif
	}
}

/// <summary>
/// Uniform-size corner badges for box/party/detail sprites.
/// Shiny top-left: original PKHeX rare_icon.png （星闪） / rare_icon_2.png
/// （方闪， ShinyXor == 0), same rendered size as the top-right badge.
/// Top-right: original PKHeX icons, following the CURRENT save's
/// game (Names.CornerBadge) — alpha （头目） in Arceus/Z-A, dynamax
/// in SwSh, tera type gem in SV. An alpha transferred into SV
/// therefore shows the tera gem, not the alpha icon.
/// Icons are small PNGs embedded as base64 so the change stays text-only:
/// rare_icon.png / rare_icon_2.png / alpha_alt.png / dyna.png (20px,
/// nearest-upscaled to 60px) and gem_00..17 + gem_99 stellar (60px,
/// downscaled to 48px, palette-quantized) from
/// PKHeX.Drawing.PokeSprite / PKHeX.Drawing.Misc resources.
/// </summary>
internal static class BadgeIcons
{
	/// <summary>Default small desktop-style badge size (pt). Box cells
	/// use 14pt; larger party/detail sprites scale to at most 18pt.
	/// Badges sit in the margin around the shrunken Pokemon artwork
	/// and must not cover it (v0.3.17).</summary>
	public const double Size = 14;

	public static double SizeFor(double spriteSize)
		=> Math.Clamp(spriteSize * 0.25, 12, 18);

	private static ImageSource? _alpha;
	private static ImageSource? _egg;
	private static ImageSource? _dyna;
	private static ImageSource? _shinyStar;
	private static ImageSource? _shinySquare;
	private static readonly ImageSource?[] _gems = new ImageSource?[19];

	public static ImageSource Alpha => _alpha ??= Decode(AlphaBase64);
	/// <summary>Original PKHeX egg sprite a_egg.png (trimmed), for egg encounters in the database.</summary>
	public static ImageSource Egg => _egg ??= Decode("iVBORw0KGgoAAAANSUhEUgAAABoAAAAcCAYAAAB/E6/TAAAFBUlEQVR42p1Wa2xTZRh+vnN6Oaf3y9qVzo7BWEcWuXXdkjHuoAyNJigGMVGJI/rDP4SIQRITEyMx8QciiVHibyEkhqgbaCYEx4agXKbbRBA613W0rFvXbu3p9ZzPH6yl7Va68SZvzsn3vXmf73m/9/IRlBBKae6fEAKe52UAXABWAlCwLDvA8/zvwWAwkW9PCJnTnwylhbjdbqpQKKDT6V53udZ8vGfPq9WNjS6wrAwDAwM4der0WG9v72eJROIYISSTf7h5CaUUlFLwPG9uanJ/f+bMd2I6k6CSlCzSFL1woUvavHnrJZ7XOIojUQ6EAADHccbGRteg1zskSlJqDpBHOjExJm3YsMWnUumq832UZQOAbWlp6Rge9pQFyWooNC61tbXdAKAsyyprYDQa3+jq+lmaL0hW+/v7JIvFcnheIeQ4Ttfe3u5dCEC+Hv7g0BTHcYvLsrFarcfv3LklPSnQ+HhAqnc6zxWzYrILhBCwLGvdteult5ctqy1zmaW3TSYj2bv3ze0ajWYNISQHxuQbGUyml90vViv+DFxESkzOCTAR9+Nu6CbCiWBJsH3tb8FkNO5ubW0lBYyy1VzXUP2Co86CB9Eh9PnPzzp5PBPFH75z8IT6cGXkB6Sl5EMbQiBSCSkxBYCB2WImmzZtfJ7n+ZzvXGdQcgq5c6VjrShKAIDJeADhxBgMnCUvziwUjBIpKQkDZwXLKBAUvPCE+hFJPAAFBceqUWtywdXoajh96PAiSul9AEQ2U1xUqVSsrnHadY/6G4PpZKgASCnjsHHJbsQzUWgURgQFL66PdoEhDAACAoKkGMfg2CXYayoYtUq90eFwnBwZGXkUOk6tXW21mwpiZVLZZ8WfZWTQKAwAgMD00AxI0U0SBhobA0nMrPL5fABAZYSQh2khZlY5a5dDz2vAyTR4SueEWq59bO4xhC25lxQjUGu1tZORCAghBd1b37R4O/R63bybr4GzYXTq3zn3YuEYVLxaW5B186mPOUocNm0NeLlm1k46kUY8nAZQVLAAIIqiIAjCgsYJS2RotLdBxsgL1v2eMciJCoIQyzlksi2dZdkbXq93oZMLKrkG7qodUMv1AICQfxLxiTRUGSOEWOxuPiMKAFNTUz0D/QN4EtEpzWhdvBPL+CbwQRtWWtbjvi+AdCbTm51PTN6MH+zpuexZ2D3N8JIoAr4AHvwdglFZCbAEf92+FRHi8V+yJrL8ptp59uw3P/acPGJfaiYahQFVurpczZSS6FQUnn/uIhwM5daEaAzd3d3fiqIYy9Zp8fH167Y0eT78ep+JUoBSCfUVzagxrsjdSfYTm47Ce28Y4/6xwnHAMPjixFep890Xl09OTg7NyucsK5PZ8uxzr7R0PLOzWa5UKcDIGdRXNMOuqUMqnkBsOorwRAhCTMjP3pz8erkXR788/k44EjlRsnCyYBUWy/6dr206uvxpByRKQakEV+VWyFj5Y8N4+949fPTpJ8f8Af/+x04wSinJtqRFVfb3mtc2HFm3ebW8Ul8Fh7a+5OMwk8mgs+sn6Uxnx+f/DQ+/TykVix+TpNSTixBCtVptva3SdnT7tm071q9rpfaKSgJp5kXKMghGQvTKb1fJ950dN4Z9I+8uXbLk6uDgIM0/cDkgAEBDQwMsFgu5fu3aCpVKtcVqtbrNBqMThJDpaNQzen/0piAIXYustr5oQpAOHjxIDxw4MCfr/wFLjwnOuxewsQAAAABJRU5ErkJggg==");
	public static ImageSource Dyna => _dyna ??= Decode(DynaBase64);
	/// <summary>星闪 rare_icon.png.</summary>
	public static ImageSource ShinyStar => _shinyStar ??= Decode(ShinyStarBase64);
	/// <summary>方闪 rare_icon_2.png.</summary>
	public static ImageSource ShinySquare => _shinySquare ??= Decode(ShinySquareBase64);

	/// <summary>Tera gem for a type byte (0-17, 99 = stellar). Null if invalid.</summary>
	public static ImageSource? Gem(int teraType)
	{
		int index = teraType == TeraTypeUtil.Stellar ? 18 : teraType;
		if (index < 0 || index > 18)
			return null;
		return _gems[index] ??= Decode(GemBase64[index]);
	}

	private static ImageSource Decode(string base64)
	{
		var bytes = Convert.FromBase64String(base64);
		return ImageSource.FromStream(() => new MemoryStream(bytes));
	}

	public static Image BadgeImage(ImageSource source, double size = Size) => new()
	{
		Source = source,
		WidthRequest = size,
		HeightRequest = size,
		Aspect = Aspect.AspectFit,
		HorizontalOptions = LayoutOptions.End,
		VerticalOptions = LayoutOptions.Start,
		InputTransparent = true,
	};

	/// <summary>Top-right badge for the current save's game, or null.</summary>
	public static ImageSource? TopRight(PKM pk)
	{
		var context = SaveSession.Save?.Version.Context ?? pk.Context;
		return Names.CornerBadge(context, pk) switch
		{
			Names.CornerBadgeKind.Alpha => Alpha,
			Names.CornerBadgeKind.Dynamax => Dyna,
			Names.CornerBadgeKind.Tera => Gem(pk is ITeraType tera
				? (byte)tera.TeraType
				: SafeType1(pk)),
			_ => null,
		};
	}

	private static int SafeType1(PKM pk)
	{
		try { return pk.PersonalInfo.Type1; }
		catch { return 0; }
	}

	/// <summary>Eternal Floette = species 670 form 5. No label is shown for it anywhere (real form sprite).</summary>
	public static bool IsEternalFloette(PKM pk) => pk.Species == 670 && pk.Form == 5;

	/// <summary>
	/// Corner badges on a sprite grid:
	/// top-left shiny (star/square), top-right per-version
	/// (alpha/dynamax/tera — tera gem stays top-right in SV),
	/// bottom-right held-item icon, bottom-left illegal warning
	/// (⚠, lazily computed + cached). No form text label: form
	/// sprites are embedded now, incl. Eternal Floette.
	/// </summary>
	public static void AddBadges(Grid grid, PKM pk, bool isParty = false, double badgeSize = Size)
	{
		if (pk.IsShiny)
		{
			var shiny = BadgeImage(Names.IsSquareShiny(pk) ? ShinySquare : ShinyStar, badgeSize);
			shiny.HorizontalOptions = LayoutOptions.Start;
			grid.Add(shiny);
		}
		if (TopRight(pk) is { } badge)
			grid.Add(BadgeImage(badge, badgeSize));
		if (pk.HeldItem > 0)
		{
			var item = Ui.ItemSprite(pk.HeldItem, badgeSize);
			item.HorizontalOptions = LayoutOptions.End;
			item.VerticalOptions = LayoutOptions.End;
			item.InputTransparent = true;
			grid.Add(item);
		}
		AddIllegalBadge(grid, pk, isParty, badgeSize);
	}

	// ---- Illegal warning: legality is too heavy to run synchronously
	// for a whole box on every Refresh, so results are cached by a
	// hash of the PKM's raw data (+ context/party origin) and cache
	// misses are computed one-by-one on a background queue; the ⚠
	// badge pops in when ready. Edits change the data hash, so stale
	// results are never reused. Unknown/error => no badge.
	private static readonly Dictionary<ulong, bool> LegalCache = new();
	private static readonly HashSet<ulong> LegalPending = new();
	private static readonly Queue<(ulong Key, PKM Pk, bool IsParty, Border Badge)> LegalQueue = new();
	private static bool _legalWorkerRunning;

	/// <summary>
	/// Drop queued (not yet computed) legality checks, e.g. when the
	/// visible box changes: stale results only burn CPU while the
	/// new box paints. Cached results are kept.
	/// </summary>
	public static void ClearPendingLegal()
	{
		lock (LegalCache)
		{
			LegalQueue.Clear();
			LegalPending.Clear();
		}
	}

	private static ulong LegalKey(PKM pk, bool isParty)
	{
		// FNV-1a over the raw stored data.
		ulong hash = 14695981039346656037UL;
		try
		{
			foreach (byte b in pk.Data)
			{
				hash ^= b;
				hash *= 1099511628211UL;
			}
		}
		catch { /* fall through with species-only key below */ }
		hash ^= (ulong)pk.Species << 32 | pk.Form;
		hash ^= (ulong)(int)pk.Context << 8 | (isParty ? 1UL : 0UL);
		// Legality is judged against the current save's game/personal table.
		hash ^= (ulong)(int)(SaveSession.Save?.Version ?? 0) << 16;
		return hash;
	}

	private static readonly ConditionalWeakTable<Border, StrongBox<ulong>> IllegalBadgeKeys = new();

	private static Border MakeIllegalBadge(double badgeSize) => new Border
		{
			Content = new Label
			{
				Text = "⚠",
				FontSize = Math.Max(8, badgeSize * 0.62),
				FontAttributes = FontAttributes.Bold,
				TextColor = Colors.White,
				HorizontalTextAlignment = TextAlignment.Center,
				VerticalTextAlignment = TextAlignment.Center,
			},
			BackgroundColor = Color.FromArgb("#E67E00"),
			StrokeThickness = 0,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = badgeSize / 2 },
			WidthRequest = badgeSize,
			HeightRequest = badgeSize,
			Padding = 0,
			HorizontalOptions = LayoutOptions.Start,
			VerticalOptions = LayoutOptions.End,
			InputTransparent = true,
			IsVisible = false,
		};

	/// <summary>Point a (possibly reused) illegal badge at a PKM.
	/// The badge's current key is recorded so a stale queued check
	/// for the previous box's Pokémon cannot flash ⚠ on this one.</summary>
	private static void UpdateIllegalBadge(Border badge, PKM? pk, bool isParty)
	{
		if (pk is null || pk.Species == 0 || pk.IsEgg)
		{
			IllegalBadgeKeys.GetOrCreateValue(badge).Value = 0;
			badge.IsVisible = false;
			return;
		}
		ulong key = LegalKey(pk, isParty);
		IllegalBadgeKeys.GetOrCreateValue(badge).Value = key;
		lock (LegalCache)
		{
			if (LegalCache.TryGetValue(key, out bool legal))
			{
				badge.IsVisible = !legal;
				return;
			}
			badge.IsVisible = false;
			LegalPending.Add(key);
			LegalQueue.Enqueue((key, pk.Clone(), isParty, badge));
			if (_legalWorkerRunning)
				return;
			_legalWorkerRunning = true;
		}
		_ = Task.Run(LegalWorker);
	}


	private static void AddIllegalBadge(Grid grid, PKM pk, bool isParty, double badgeSize = Size)
	{
		if (pk.Species == 0 || pk.IsEgg)
			return;
		var badge = MakeIllegalBadge(badgeSize);
		grid.Add(badge);
		UpdateIllegalBadge(badge, pk, isParty);
	}

	private static void LegalWorker()
	{
		while (true)
		{
			(ulong Key, PKM Pk, bool IsParty, Border Badge) item;
			lock (LegalCache)
			{
				if (LegalQueue.Count == 0)
				{
					_legalWorkerRunning = false;
					return;
				}
				item = LegalQueue.Dequeue();
			}
			bool? legal = null;
			lock (LegalCache)
			{
				if (LegalCache.TryGetValue(item.Key, out bool cached))
					legal = cached;
			}
			if (legal is null)
			{
				try
				{
					var issues = Names.LegalityIssues(item.Pk, SaveSession.Save, item.IsParty);
					// A thrown check is "unknown", not illegal: no badge.
					if (!issues.Any(i => i.StartsWith("合法性检查失败")))
						legal = issues.Count == 0;
				}
				catch { legal = null; }
				if (legal is { } result)
				{
					lock (LegalCache)
					{
						if (LegalCache.Count > 4000)
							LegalCache.Clear();
						LegalCache[item.Key] = result;
					}
				}
			}
			lock (LegalCache)
				LegalPending.Remove(item.Key);
			if (legal == false)
			{
				var badge = item.Badge;
				ulong key = item.Key;
				MainThread.BeginInvokeOnMainThread(() =>
				{
					if (IllegalBadgeKeys.TryGetValue(badge, out var current)
						&& current.Value == key)
						badge.IsVisible = true;
				});
			}
		}
	}

	/// <summary>
	/// Sprite with corner badges, in a fixed square grid of exactly
	/// <paramref name="size"/> pt — same display box for base and
	/// form sprites regardless of source PNG dimensions.
	/// InputTransparent so scroll/drag starting on it reaches the
	/// cell gestures and the ScrollView.
	/// </summary>
	public static Grid BadgedSprite(PKM pk, double size, bool isParty = false)
	{
		var grid = new Grid { WidthRequest = size, HeightRequest = size, InputTransparent = true };
		var sprite = Ui.PokemonSprite(pk.Species, pk.IsShiny, size, pk.Form);
		sprite.HorizontalOptions = LayoutOptions.Center;
		sprite.VerticalOptions = LayoutOptions.Center;
		grid.Add(sprite);
		AddBadges(grid, pk, isParty, SizeFor(size));
		return grid;
	}

	/// <summary>
	/// Reusable badged sprite for box cells: every child control is
	/// created once and updated in place on box switch (source /
	/// visibility / text only). Recreating the cell content per
	/// switch made each sprite Image re-decode asynchronously —
	/// blank cells with Lv labels, then sprites popping in
	/// (the box-switch flicker in the user's video).
	/// </summary>
	public sealed class BadgedSpriteView : Grid
	{
		private readonly double _size;
		private readonly Image _sprite;
		private readonly Image _shiny;
		private readonly Image _topRight;
		private readonly Image _held;
		private readonly Border _illegal;
		private readonly Label _plus;
		private int _heldItem = -1;

		public BadgedSpriteView(double size)
		{
			_size = size;
			WidthRequest = size;
			HeightRequest = size;
			InputTransparent = true;
			double badge = SizeFor(size);
			_sprite = Ui.SpriteImage(null, size, artworkScale: Ui.PokemonArtworkScale);
			_sprite.HorizontalOptions = LayoutOptions.Center;
			_sprite.VerticalOptions = LayoutOptions.Center;
			Add(_sprite);
			_plus = Ui.Label("+", 24, color: Ui.Sub);
			_plus.HorizontalTextAlignment = TextAlignment.Center;
			_plus.VerticalTextAlignment = TextAlignment.Center;
			_plus.IsVisible = false;
			Add(_plus);
			_shiny = BadgeImage(ShinyStar, badge);
			_shiny.HorizontalOptions = LayoutOptions.Start;
			_shiny.IsVisible = false;
			Add(_shiny);
			_topRight = BadgeImage(Alpha, badge);
			_topRight.IsVisible = false;
			Add(_topRight);
			_held = Ui.SpriteImage(null, badge);
			_held.HorizontalOptions = LayoutOptions.End;
			_held.VerticalOptions = LayoutOptions.End;
			_held.IsVisible = false;
			Add(_held);
			_illegal = MakeIllegalBadge(badge);
			Add(_illegal);
		}

		public void Update(PKM? pk)
		{
			if (pk is null)
			{
				Ui.SetPokemonSprite(_sprite, 0, false);
				_sprite.IsVisible = false;
				_plus.IsVisible = true;
				_shiny.IsVisible = false;
				_topRight.IsVisible = false;
				_held.IsVisible = false;
				_heldItem = -1;
				UpdateIllegalBadge(_illegal, null, false);
				return;
			}
			_plus.IsVisible = false;
			_sprite.IsVisible = true;
			Ui.SetPokemonSprite(_sprite, pk.Species, pk.IsShiny, pk.Form);
			if (pk.IsShiny)
			{
				var source = Names.IsSquareShiny(pk) ? ShinySquare : ShinyStar;
				if (!ReferenceEquals(_shiny.Source, source))
					_shiny.Source = source;
				_shiny.IsVisible = true;
			}
			else
				_shiny.IsVisible = false;
			if (TopRight(pk) is { } badge)
			{
				if (!ReferenceEquals(_topRight.Source, badge))
					_topRight.Source = badge;
				_topRight.IsVisible = true;
			}
			else
				_topRight.IsVisible = false;
			if (pk.HeldItem > 0)
			{
				if (_heldItem != pk.HeldItem)
				{
					_heldItem = pk.HeldItem;
					Ui.SetItemSprite(_held, pk.HeldItem);
				}
				_held.IsVisible = true;
			}
			else
			{
				_held.IsVisible = false;
				_heldItem = -1;
			}
			UpdateIllegalBadge(_illegal, pk, false);
		}
	}

	private const string ShinyStarBase64 = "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";
	private const string ShinySquareBase64 = "iVBORw0KGgoAAAANSUhEUgAAAHgAAAB4CAYAAAA5ZDbSAAAffUlEQVR42u2dyY4k2XWmv2uDD+ZTjBmVVRLQUJFSs9iNFgQuBGnB2ugJ9A56Be1YSUHPoa1eQCuuJGhNUAuxQLQoilB1VWZGpHuEz+bmZvf2wu51P37dPNwjM3KIrDDA4BE+mtl/zzn/GU3xuFVuBhTrHUArMDve2wXOgAu7nwAt+9k5cAO8BC6BV8BQwfKW3wQwu37vLlv0COW9bQ6cAAjtruxjYHf1rg/qEeD7BViCKwEOBcDqEeCHD3Bkd2UfpRQ/SvADttUhQRABMVCzz+VAhNbR+1DTjwC/GbBr6a3VQooixpgaQdDAmAagUEqjdY0wjAiCkOUyAJT8/H2QqUeAX1/t3gauewwwJiQMY7RuoFQDpZpWYg1B0CAIalaKQyHxZsfvbb3mfvOui+ER4MNBrgJEvieyarkBtDCmbSXYAE2Mqdv3BK+zqB4l+N0ibowP+HIZEAQlwEol1g8OMMagdROlatY+q7VQvl31/AjwG4Is1KcBAquCG4ADOAQKoIExNbQO9gVN7nsLHqE6OIChTJX6VGqXmk7s3gQ21fNPf2rE56rYuPpeA2zsxb5tv0fXR8kgxeq7lVrv3a67ls5FalhgG3av2edDGg3Fl18iv2MHuJXnctdzCx4iuLdI2Z0uxB0u1gbY5quvgg3pbbeVCHDU7F4XuwM4ol4vgx72s0ZrxVdf+QBvnE/VcR66mIOPUJ2+jQW0/T6t1+/L80hIb+wBXBMAx2gd8fXX4caXff21+mAvyAcmyfcWODBrtewetd1L9lu6P+V7G43PmM//J/B/gP8F/AA4t5+9Af4L+Br4NXH8G7rd/1aDwRjAGKMqtIQRu2Ttdz6/6AGLqnnL36+9i1psrgDjFlnAfF5KbBDUiaJSao2pWVVcx5gGed7AmDrLZZ1+v2YgUJts2rxJQOPRTTpQG8gLq5QyRmutwtBgzApYsYVWDTcJwyaNRoNarUEQNCywIcakFEWTxSIhTRNBvmIDS1VqhRXp2gB287ekTT54AUTfVyB3ETRTJtq1Y7gqisyKLRt57U1gbWsLaFOvt2m3WyRJQhiW4crSN26yXCbM5y20bpNlHaANTC1W2YqsBQFb4JaaQmaiDBwu3t9XCa6ye5uXVmujwnAbXPf355/H/Pa3CdADjuh0uhwfd2i1Eur1MvZsTMhy2WCxSIiiDkXRYzDo2c9MAW1++lOt/vVf8w23y5jV75k1DwjWwrtpo3evZ1T0PQd3N+F89kyZokDVauughLvof/3XNX7xi4SyVOeEIDih0znm6KhDr5fQbDYIwxrGBCyXdWazhDjukOdHDAYnwJCylEdzdaVNUUxXmkKoa1MUCqWqjteI526Lj38vJdhsmrLK1w3Pnm3KtNagNeZHPyrBXSy6wDFwTrt9RqdzzMlJh5OThCSpEcdl5CrLYsbjBkHQIcuOubk5ZTQaAymQ8/vfa/7wDwu0nnuRsc3j2b1/nCr6EH/VJyIVxGQrJbd6j7OHQYDJc4VSZaTq66+d5JbgBsEFrdY57fYJvV6X8/MGnU5ErRaglCJNIxqNBsa0mc+P6HbPSNMZRbGgKHJmM81spg1AUWR89ZXh2TOjgsCoIHDHV9h4t/lo04UVOVjfdipfQu90URyD9diyVZMuiNEEOpRVk+fAJyTJU1qtC7rdU05OupydNTk+jmg2FUrBbBZSr9fQus1sdsL19YzZLGMyySkK7UninJ//POPnP8/x3DKllN7Brh82wKaaEMkAROAB7C6aC0wUh4C78fcuV8gHN4o+o9H4jHb7Ke32GUdHXc7OGpydRbTbpRaYTALiuE6et5hMThgMMiYTTVFossx4CzQCZtY+FxvHJHnA9jF+eADf0aGXoPqVi4EXAXKg5nbXvGbQwLonDesKrdUyfAJ8SrP5Gd3up/R6T+j1Tjk66nB6WufiIqDTgTCE8TggDGPStMXNjeH4uGAygaIwZBnM5zJs7Co+nLuWfdSBDrMtsbJiMRZ/Sx/RAZtacA8Lx/pMea2S29atOaYsbv8EeEqz+Rm93lOOjy84PT3h6KjH8XHCyUnM6WlAr1cC3GyCMSGTSYObm4Dh0DCfBxQFFAXkuWK5VN65hUBoSmlerPzyj1FFIysW18DKYH7sVr0FdGF3J8VVi0ZKPnz+OfzgB3BzE/Af/xHR78ciiOEk9xQ4p17/hHb7Kb3eU05OLri4OOXJkx6npwnHxzFHRwFHR4putwQ4ispqj8kkZjgMmUwgywKUMkRR+fpwqJhMIrSus04xNoEJkJqjo4yf/CTn008LZjPN735n+OUvA493VLFq81BIViBUmEyoy2Q6FtC5PfFMSLYMGMg8banmv/kGLi8DjAlYLMpFFEV1wrBFHB+h1DG12imNxhmt1hPa7Sf0ek84Pj7l4qLHp5+2ePKkzukpHB1BpwNJUv6sUoosU5yeKqbTgCxrAhDHmiQxdDowHIaMx3XG44Qsa1MUXYwZkmVj8nzOZJLxq19l/Nu/FWSZZrHQXsCjsLv23MAHAfAucF3Ir2mfNxbUyJ7o3FPPIRcXdUajHkXRQ+sueV4m4/O8BBcCiiIiDGPq9TqNRptGo0eSHNFsHtNuH9PtntDpnNDrnXB83OP8POHios7Tp3B2VoLbaKzZfK0G7TacnECWgTERcZyQJIZeD3q9gJubmNEoYTTqMpsdM59fs1iMmM0mTKcztF4wGi1RqmTXeV4AhihyWqp8bbl0QDvgdfTA1LMDuG1V55FVo3V7QqldDEtgzGa+O2Q6TcjzY7T+BGPO7Hc0MSYiz8OVnVcqJgjq1Ost2u0unU6XXq/L0VGHk5M2x8fl48lJwtlZnfNzOD4uQUySUjXLrdEoqz60hjiGJAnpdJoW4JDBoM5g0CZJjhgOzxgOh8CExWKCUnOMWaB1BuRona94RvlchlILjMnseefSg3jnAFf4s+YAkENheyXxObEgNez3TO2Jzex713bq6dOQ6+smYXgEfEJRfGbtahuta9bXVRgTEkURYVgnihKbRGhzdJRwdtbg/LzBxUWd8/Ma5+cxZ2fQ65VkKkmgXq9gOhG0WqXb1GiUEt1qRXQ6TZIkpF6vE4Zt4JiimJFlU+bzKUEwIwjmLJeZAHCJMUsgw5iUMJwDc7ROCYIFWkuQi/cuwRvRo2pwq1S0JD/HFnRtJTmzsd7ahgTneemPFkUHrU9QyrV69iirHtetJSXYNcIwIY4T6vUmSdKg2404OQl58iTg4iLkk08Up6drqY0iKb2b7D2O1wAnCUSRWoUzi6JGmibM5znT6YJarQROqbnVSpsAOyIZBFOUmgHlYtA6tefvpLx4KCxaukh1IcVOTScW4MBKcdNK/BrgoggwJrKJeKkFjuz/0eq3jAlRqoZSTYKgSRQ1qNVi6vWQJCklsNcr1W67DY2GuTVxUXY3lACXQCuyDBYLxWQS0mqFNJsx9XpBHMcEQUwQ1FCqvgJ4DW5mAZ4DIcYENvChhCAsHxLAeAEOn2y1LFguwJGwrmQMdlx4I4IivovhGKre2l15jdbKJh/Kx6Io9VCwp8RN6/VjuRv73Jr5liHJQ/d9iQjzkPzgYIcv3BQSvBBuUE1IJShlUCpHqRSlJlaNN+2FcC6Tsio6tK0mTYxJ0Dohz+sslzHzech0GjIclgkFCEgSRRyX0rmppl1gQpHnsFxCnpfRq5sbw2hUMJ2W+2JRsFwuyfMMY+YYk2KMU9GLFVsuJTizz89RagpMLRlLhfR+MBK8L6dZ1Tnvl6c2LMAOXFmqqizR0UynC2CEMVdWVWfW3aqhVGjBKFU01CmKhDxvk2Vt5vOE0ahJvV42li2XdebzOpOJotdTtFqlut5k0WVKsiggTWE6LffRCAaDguvrjH5/wWAwZzhcMJ3OWSxmLJdTtJ4CM5QqAVZquQJ5TbIWq0VQ2l+3EFZ+cfQeQX0dCa4KVzpp1h7gqyiXAcXLl5pWa85yeY3WAUplwDXQJAhiIemlHdO6QVG0WC47TKddwrCLMV3yvMt02uXmpku/D6enitPTiLOzUjrDsGTSouqS5RImE+j33a7p9zOur2fc3IwZjUbc3IwZDkdMJiPSdEieT9B6itZzgmBBECxXbpJSxcpdKslXhlIZRbEUAQ/9vv3gQ90kbolFxyImbQTAshbZGcaCRmMODMjzFK1HFEVrJb1RtGbbxpRtoFnWYjLpofURi8Uxk8kJ19enJMkZ7XZBtwvn54onTwLStPyder1kys5dMsapZHjxAr79Fi4vM169mjEYDBmPB0wmrxiP+0ynA9L0mvn8miwbofUYY1KUWhCGMtBh0FoTBAalymCHUjlFUfi2+SHbYH83nkRv2mDI6fednR4LVyqkVlMkicEYxWwWkKYRWdZA64TF4oibm2Pi+IQoekK9PqPZXNJuG3o9xWgE87kC6jQaofVxIY4VQWBI07X0Pn8O33yT8d13My4vR/T7A8bjF0wmL5jNXjKdXqF1n6IYADek6YSiSGk0Fpyf50RRwXyumUwMk0m5GDdTo9ovZniIsehdCQcjgK3JTJPaZM2skutuS1NYLFYSZ6AEuIwbD+0+tp/JiGNNt1vGndO01EDNpqbXa9DrhbTbijCEMFRMJnB9bej3DZeXOc+fT/nmmzEvXlzz6tUlo9FzRqNvyfPnrMcsXdvfnAAL/vZvM/X3f6/XZQwPI5tUqaIr8sTSv4uFjW16CQcsaap7IAevcWA5MHHpOrtnqwjRclkClqblITebcHysubkxDId12u0YY5TNB8P1tabfX/LqVcrl5YiXL/u8fHnJ1dVz0vQ74FvghQV44BaUKn8X/u7v9rtgHxjAe0cjmM0wpfR9HbBtsTuAl2x29EUilbgnpGaqDlKbUoqo9DunU8PNjeH62jAcaoZDxWCgqNcDlsuIICgZ89VVTr+fMhiM6Pf79PuXXF87cL+z4L4E+sAImKzA9Y/PmAcB8L4YtRKqOfR83pYAtmsfY5EubPpEa084dN9K1GadmZJaR1uQsTZRMRxGDAZlNmo2i1AKJhPN1dWSfn/K9fU1o9EVo9EL5nMJ7qUAd8Y9VHJ8SCr6kExSLGLQbeu7unRhIqQ0Y7urr2Zfz2+VXq+iw9tchQhbAGeZIk0V02nEzU2DJGmidZPhsI5SMJ1qBoOMwWDCaDRgNLpkPn9OUXwHPK8Cd2sx+sf0ECs6KuZeGCHFMjTZ9sBtiMVS85h0LFR1vkNzBDaLZPw+IfeowJgyS+MX9IHWIWkaM5kkjEY9arUeWZYTx2VsfD4vGI8XDAYThsMBs9kli4VTyc7mjmwMPcMYQxhuq2Tzer1oH1R/sLIlrqLrzgiC1fBsb2IlNaxg2ZEX7YoNBN4UgMB4wRJT7qGBwPzsZ4HROjBFoQgCVBhqFQRL/uZv5vzJn4w5O7smjvvAJVl2xXQ6YDgc8epVyosXOc+fa777zvDyZc7VVcr19YTR6IbZ7BV5fgVcUatd02oN+fM/n2LMQkWRVnFsCAKM1sr87GeBO05TnkPNPob2+ap9Y9JB9AHYWbXHRgZeor9jbW9in9/lTsXic3XLhP0Ky0DEoM2Gjf2nf4IvvzR8+aW2cWzQGvUP/7A0y6XhL/8SfvWrkOUyIk07zGZn3NysS2zCcInWhuUyI03njMdjxuNrJpO+dYUG9HpD/vRPp/ziFwsVRWbFlI1tCy4bw2UUD7b7k3xPZKPFJXgXoHqjBvyDDrArb4cddinCRBCrjkjxVUW8Ii8R4VR5zHap7dZsDEAxnyv+8R/LuRxZpqSqVFGU81d/NafRGANl5Gk0uuHmZsyrV1MuL1MuLzMuLxdcXaX0+zOGwxHT6ZDl8tqq5Ru0nvIXf7FQUaQrL90XX+xqVdkFLv7r6m1Kqt+Z7hEnWQlZUKpl7X1PG/gDyo75PwZ+BPwQ+CPWM5nllgLfAP8J/F+7/6d9brAKVJT22IgFpDzbavjiC8WPfwxffKF59kyrKNIbdtAYTJlxagH/g1brR3Q6/5s4/jFR9EcodYoxEVoPWS6/Ict+w3j8axaL3wC/t/Z3rpTKpL3f+P5185nyzKneE+Y175pkHcqY/a1e4fd27EWt7Tgxp9JlUn/MegC3AzJfxag3VV558b7+ujyu3/2uVJVaV7HYpWW+U9J0ijEz4nhuU5ILjMltA/iMopiyWExsdGqKaz5zkamKbgU7JkKST181V/KYt86i9zR5+V19ruzT/0DNS+j7zDnaY7NbrAvWnW9ZiLwqIvNSdZzhCuRf/jJYNYZv+8hlbrYoUtI0ZbFYZ3fKiouFyO26PcXv7l8X3Ad4/VQC+jtPx3tnJMs7qHxX64roZm8JQtVlu0x2VzbKMe6OBXcqkuay3GXLJFSYmVAsGtfMtiFhCrRpNJbM50tb8CYT7mYrUV+rZXQ6SzUYlKUc6yEsCG5gqhbUa7lJhwwVu+suydU+l6jipdhKqSuqO7GPXQu6L70+g3Sf7+G6EeCJ/bsnPr9PCozQNlukkK++UkZrZQeh5X6inc3mt3z1WK/n/PCHuRdY8b//oGt4FwlWr2lDK6sxzGaiAA5sVjalxLguPgfOmQW5x7oGetexSfWcexc5tdI8srti/wiEKoZebv/8z4Znz/QqJi3Ioqf6tQC+QCnN0ZF+V5ozorrH9jZw9/1vKkiTn6rbtdWtGj5lfQcTJ31HVjLjPYEbB7D0HQurlseUc6uu7fcs7pCP3uQO//IvpQYsCkOnIwGW1Y8BXhkri4Wm01n1ISulJLVylaHGN22vG0uP7sB094FrKp5zF0e7uVB7pLdt1fEFZRffJwLg23xfH+CAdaWHshd8atNw13Yf7wG4amj3NshliY8R4KYrZl0ex4x16WvBYmH49a83GLPHn1f+7X3dVsfcopJ2+Vpqv7bd8t32bY4Urftvy8dzK71tqkthfQmORAbK9SktrHtyY/3ha2Bq51SNDzA/0keuWtS5/Q1nAq7F8Yy9LJG27LwqFn+wOTsYYHWAs/wGW2E80lBBWpSVzFMrrRfAUyG9rj1FFrObWxZa4P3t7O+JtedSeo3VHAsvkSC/Wx/AuEtww/AGYy5RKraAlhJszCtgZAet5O8yPPzW3SR3YUx1XbPswz23UvsH9vGpfe7YSq8LNao7aJVAkDanHSYWcFfikwjpyoS/vGK/+1SlgtS0WiW4eR6j1BJjOpSNbClaDwiCPsaMybLFHj5iHhTAG4GDzVnKLRHI6AqAP7P7EwtKx8sc+dGcfebCder37G+4CxyLSJdL102FzVwIP3b/9pOfDPj3f4+YzwuUGmNMy7aV5Cg1IQyv0XoIpGrHd1beKuAthxDvKzbtgg+y9dP1BfmzLySxarNZyB56cWN1gBeAlcqxVc9XNg7sCtxckduN3Uf2vSvAD5qVoRTmz/4s5vnzLvN5yw4fDVFKEwQZeT4jSaZcXe0E2I/jPwiAzTouLLNBbiTCqbWNp9Y+Or/XBTZcUELejoYdtvK2UfjaI0GSbL2yf78SfzugXWXjTB3mUpVAf/55nfE4sjXWijguePmyoKzW0PsSNfc5STe6ZzBVBZP1KzGOKgB1QJ/Y16VLdB/3MQhEeNONRZJTAtzvNbzdHf/UrNX2Qu0p/1G//a2rxFzFlg+VyvsekxwZ2b+zLdlBxXN+7lQm2CNha2WxnAS4t0Nij+xrklC9wVrbOp91B/+6bkuC6io7/OI+p64daAuzjmlvjUxgu/OvKsK34Q697TufdXeAJqsdwq1YbHX1RCz+D70LJgnVkVDNx0JqXTIheAOW6SfD/XOLK47TnWckeMKRIF9zwbAXYpe9QDLRIBMOVS2fG2HNQ+Y/v8mdz47YrHDw3ZmQzZlUofdYE6qs5r3Xf11WRvZEpkimAQ+5M5g5kFzdptpr3oIwrGPhPcGo5164ceFlpySoCy9rlbHZ8ikXgftf9ikfZAbvmi48rpBKqa5km6bfDyRrnmQ9cuQtiLgC7ITNcpoahxap7yeKh4Dvzr8uCJtzndIdUlqI5+cVIMrXUtb535nngqUeWTS3AfcmGSWnoqV9CgUQPvGQNcfSjjXZ7M2V9jio+P6qBrLwnkC9a2uqA1nZ82qzmeLTno3NBHgOrCqA5xZU1+gme5zwgyl3OOc7q+iWB0AkwJN375IAStATtu/yVWOzwC2oAMG/q4m6B8l93QBMXQRhqmy5dLcyIZUOyKVno13CQXYxurEQUp2/9Vu/+0RDAixBbApV6j8vI1KJJ8Wve+DmnkG97Taud02KaLZ7kP0hKamIvLlAi1PTfmXnBxOLPnTy+H2sSrMHlLsCa+5R8gMv6FL1/YFnmgLew92/HcBLQSBCLwQoV5phc0xvVZmKfGxQXfl4qPrVXrxZvabE7hvhf9dtbqNbE6uCZxVsOhNq2mfcVXMl3yrAc7bnX0gAnV3xGXWd7bLWllDVfv/um6pXcw8gv64Ea0GsHLDjHQBLG+vs8Mh+bl7BzPdOpZf15a/jB08qVIoDMsW/997miAQZqWp5ACfCv/XdoUMk+D6zKuo1wV0IQjXzWPFYgCalU4Ls14FNPL/aL9t9HV6yF+Aph83BCD3/NmazRaTpgSv7eCXYLfH+cI+tq4pG3QXUu0i9ERdeujsuqyTV8lD8L8cHau8xEyBPdkix4S2HKqc7yIEfuZISHnkLwfeHnWpuC9Xd9gL8bjHImyf7hCR8w/MLblG5klMsveDFzAtQTLx95AUudoUlc89vnlUsiLdaYeluAiGTC/7QMckag4rAfcT2fKqGF39uegC7gvaOeL1+BxdrX0WH2mNPfVBnAjyZ+JeP8vlJBVgF2+MRix1hTDkR9q1LcLrDL/Trpnbd8ST07HLshSSb3qOLP/dEBkkC3hFagjcAeddnJLBOGoesE/5jkUGSwYxU7BLcJdWzI2GzJlrGoe/MpN+kbDaruEBVoFYFCJQXIInYHlbmEzKZ9D8R+6k9eakZDskW3YU8SeLjaqRfUY5QcI/DHVkkf5zvcocd9XudtAe0rpD2t+4H71Jz++7zV+XUQ/Xtb5yku54jV9VxhpsHVZ6sJHL1OwRD9oHsEgWyPvqKcpSCG6dwxbqaw+WAq3x9yYD1LS6ZHwyqmhD71vPB+R0u0q4gv5R4vUfanT0eClvmCuFCL3TqMltV7PiufqwEd2ABfUk5COW5/VsCPBPq119Mmuq88y7TUVl7rt5FoEPtXn1vaxubTffClakqT807bdBiuys/ODADI+2ua125tuA+pxxh5B5fWjV9QzmnaslHsL2XKTsKZmZbvQUVoVFXKdFkM0N1G5iqguSkHrj+dDlXYTmgnDCn+Ui29zZGSUFqyovuM3Ppyjg/0lV9SN9YsbvRze0uaOEI1ZWV2G+A/2eBdTMzhsD0YwL3vQJst5TtCTK6IuSXi+Ot38IJjPcdmbC7r6wa/taC6+Z2uOjUXL3jtpKPHmBVFpylbN9YsqiI1cYieBLuiDEbL5Axs4RpYKX3hVDP39nXZP0UjwDf/+ZuR2fYrjx0trkm3KsO2/lYCXAhwoPu3gx9wZqdS9RnfZ+lqgk/99ph8N4ANvebhK7yo6X75LsLLk22NNWOfyiCI0fWd16yOaOjasHILgbXteD83L61uyPlMXFTMebJ3FLn/Dqex7teMNEdfd5D/WLpH0uwfd+xEB/KzaYPrURg5MgGRFzwYdeUHUesHGv2wXV9SGO1283y53ipW3zZ27JVlZOG3rVmeNsq2uwJTmw8b8cSSeJVtwzaNYe5wEiy49hdUdzMU82XbE51TXdJl9kdDr3t73cVQ7hXgA+5p6DZ44veaQhLBfGqWWBdyakLIbpeoqrfdsz5RkjvpQhizPawZe1F4/QO83KXBf7e1HSk7lBRf4cFYG5xY3zVvcuOyqSAq4hwVRTu7t6B93tasGcnwRuqmT1dglaKC3Gsb5zSe59ELXrLB2lueaIc9Fk9Qc6YzbSeA1qWyeSsy3+UZ4PlRJ0B65nMh45QkP3H+iEz6ffpJq2kz1QE4StAlkl5l8arKgwohB0eC9W+GoJiqkuAqjI7D9pFep8A7yo891WhLHmRlRUu4e7KfXw/WOZ9Ze1ULioUgwqOsDXO6KH7wcEHfnxa+LVzD7D1WKLN9zuAZQuJuxeC3sETFB/p9r4AruqM0GzXBxshxb6adlJZeNIrQ5WrXiHJnFV1R8aW1KqPQEW/TwneqHDYMZxUeSD7VY6ONFXFsP06qF2LrJJMfgzgvk8bvCGle+7XIIlT6oHsyFYkXKQtoKuiVuq172PyCPB9oO/PCNEVhGvmsWmNd3NkGbSQfvzHIp0fOsDmFmCVp6IlM5YF6a6kVc6kzCqA3mDv3kwM9Qjw2wF3q0hNVd+fYFehuixMd12R8pbocq5G1Q1CHiX4/WvqjZpi2T0/9/xiN4vKB3jpSbB5BPg9b2ozreaX8MjeW+k2uffOBMiyPWSf7TWPAL8HoM22FDui5ZMtR8b8lpJD2jPNowR/GBGtXSDPBcC+/V0xaPU9VM8PBWBzi6peCICVANjvoL8N5EcJ/sABTlkX4VW1Z36vt3cO8B0jSOaOAO+UYLW/QME8AvxhuEw+m053qOhVg/X3kT0/NBXt99jKjnlXv6UE4NkdVPSjDf4AJdiPS5s3APhRgj9AkiUZdE0ALAepyBkYjwC/J+DuKsH+UJOUdSZJieeqwpTfK3L1UCTYv6V51dSaWEhwtotFP0rww1DRVXY4W3tgK3Yth6M82uAHBHIV2cqFm1SV7H+U4Ae0+ZIsXSfF9s2ZeZTghyfBZodvrCok91FFP0AJ9t0mLQCWQ8YeAQb+P9DpAXImTUfcAAAAAElFTkSuQmCC";
	private const string AlphaBase64 = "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";
	private const string DynaBase64 = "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";
	// Index 0-17 = type, 18 = stellar (tera type 99).
	private static readonly string[] GemBase64 =
	[
		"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",
	];
}

/// <summary>
/// Tap / double-tap / long-press-drag-swap gestures for a set of slots
/// (box grid cells or party rows). MAUI has no built-in long-press, so it
/// is timer-based: PointerPressed starts a 450ms timer, early movement
/// (scroll intent) cancels it, PanGestureRecognizer tracks the drag.
/// While dragging (no floating sprite), the hovered
/// target slot is highlighted, and haptics fire on lift, on every
/// hover-target change, and on drop. Cell bounds and pointer positions
/// are both in Container coordinates (the grid/list sits at its origin).
/// </summary>
internal sealed class SlotDragController
{
	public required View Container { get; init; }
	public required Func<IReadOnlyList<(SlotRef Slot, Border Cell)>> Targets { get; init; }
	public required Func<SlotRef, bool> CanDrag { get; init; }
	public required Action<SlotRef> OnTap { get; init; }
	public required Action<SlotRef> OnDoubleTap { get; init; }
	public required Action<SlotRef, SlotRef> OnSwap { get; init; }
	public required Action<Border, SlotRef> RestoreVisual { get; init; }
	public Action? OnLift { get; init; }
	public Action? OnDragEnd { get; init; }

	private const int LongPressMs = 450;
	private const double MoveCancelThreshold = 14;

	private SlotRef? _pressSlot;
	private Border? _pressCell;
	private Point _pressPoint;
	private Point _currentPoint;
	private bool _pressed;
	private bool _pressMoved;
	private bool _panRunning;
	private bool _dragging;
	private SlotRef? _hover;
	private CancellationTokenSource? _timer;
	private DateTime _suppressTapUntil = DateTime.MinValue;
	// Cell bounds snapshot at lift: cells do not move during a drag
	// (scroll locked), so per-move hit tests must not re-walk the
	// visual tree / allocate lists at touch frequency.
	private List<(SlotRef Slot, Rect Bounds)>? _dragBounds;

	/// <summary>True while dragging and briefly after drop (ignore taps/clicks).</summary>
	public bool SuppressActions => _dragging || DateTime.UtcNow < _suppressTapUntil;

	public void Attach(Border cell, SlotRef slot) => Attach(cell, () => slot);

	/// <summary>
	/// Attach with a slot resolved at gesture time, so reused cells
	/// (box grid kept across box switches) always act on the
	/// currently displayed box instead of the box they were built for.
	/// </summary>
	public void Attach(Border cell, Func<SlotRef> getSlot)
	{
		var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
		tap.Tapped += (_, _) =>
		{
			if (!SuppressActions)
				OnTap(getSlot());
		};
		cell.GestureRecognizers.Add(tap);

		var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
		doubleTap.Tapped += (_, _) =>
		{
			if (!SuppressActions)
				OnDoubleTap(getSlot());
		};
		cell.GestureRecognizers.Add(doubleTap);

#if IOS
		// Native iOS long-press + pan (restore earlier in-box drag):
		// MAUI Pointer/Pan recognizers lose to the ScrollView pan on
		// device (long-press timer cancelled / touches cancelled, so
		// drag never lifts -- v0.3.6 video). UILongPressGestureRecognizer
		// is not cancelled by scrolling intent the same way, and its
		// pan keeps tracking after lift while ScrollLock stops scroll.
		void AttachNative()
		{
			if (cell.Handler?.PlatformView is not UIView view)
				return;
			if (view.GestureRecognizers?.Any(r => r is UILongPressGestureRecognizer) == true)
				return;
			var longPress = new UILongPressGestureRecognizer(rec =>
			{
				if (Container.Handler?.PlatformView is not UIView containerView)
					return;
				var loc = rec.LocationInView(containerView);
				var slot = getSlot();
				switch (rec.State)
				{
					case UIGestureRecognizerState.Began:
						if (_dragging || !CanDrag(slot))
							return;
						_pressSlot = slot;
						_pressCell = cell;
						_pressed = true;
						_pressMoved = false;
						_pressPoint = new Point(loc.X, loc.Y);
						_currentPoint = _pressPoint;
						Lift(slot);
						break;
					case UIGestureRecognizerState.Changed:
						if (_dragging && _pressSlot == slot)
						{
							_currentPoint = new Point(loc.X, loc.Y);
							UpdateHover();
						}
						break;
					case UIGestureRecognizerState.Ended:
						if (_dragging && _pressSlot == slot)
						{
							_currentPoint = new Point(loc.X, loc.Y);
							FinishRelease();
						}
						break;
					case UIGestureRecognizerState.Cancelled:
					case UIGestureRecognizerState.Failed:
						if (_dragging && _pressSlot == slot)
							EndDrag(commit: false);
						break;
				}
			})
			{
				MinimumPressDuration = 0.35,
				AllowableMovement = 30,
				CancelsTouchesInView = true,
			};
			longPress.ShouldRecognizeSimultaneously = (_, _) => true;
			view.AddGestureRecognizer(longPress);
			// Taps must wait for long-press to fail, else release after
			// a drag also selects/edits.
			foreach (var r in view.GestureRecognizers ?? [])
				if (r is UITapGestureRecognizer tapRec)
					tapRec.RequireGestureRecognizerToFail(longPress);
		}
		cell.HandlerChanged += (_, _) => AttachNative();
		AttachNative();
		return;
#endif
		var pointer = new PointerGestureRecognizer();
		pointer.PointerPressed += (_, e) => OnPressed(cell, getSlot(), e);
		pointer.PointerMoved += (_, e) => OnPointerMoved(getSlot(), e);
		pointer.PointerReleased += (_, _) => OnReleased(getSlot());
		cell.GestureRecognizers.Add(pointer);

		var pan = new PanGestureRecognizer();
		pan.PanUpdated += (_, e) => OnPan(getSlot(), e);
		cell.GestureRecognizers.Add(pan);

#if IOS
		// Scroll fix: a UIPanGestureRecognizer on every cell otherwise
		// wins over the ScrollView's pan, so the box page cannot be
		// scrolled starting on a cell (very visible once a Pokémon is
		// selected and the detail card makes the page overflow).
		// Recognize simultaneously with the scroll pan and don't
		// cancel touches: before the long-press lifts, movement is
		// scrolling (and cancels the lift); once lifted, OnLift locks
		// the ScrollView so the same pan becomes the drag.
		void MakeSimultaneous()
		{
			if (cell.Handler?.PlatformView is not UIView view)
				return;
			foreach (var recognizer in view.GestureRecognizers ?? [])
			{
				recognizer.CancelsTouchesInView = false;
				if (recognizer is UIPanGestureRecognizer)
					recognizer.ShouldRecognizeSimultaneously = (_, _) => true;
			}
		}
		cell.HandlerChanged += (_, _) => MakeSimultaneous();
		MakeSimultaneous();
#endif
	}

	private void OnPointerMoved(SlotRef slot, PointerEventArgs e)
	{
		if (_pressSlot != slot || !_pressed)
			return;
		if (e.GetPosition(Container) is not { } point)
			return;
		_currentPoint = point;
		if (!_dragging)
		{
			// Movement before the long-press fires = scroll intent.
			double dx = point.X - _pressPoint.X;
			double dy = point.Y - _pressPoint.Y;
			if (Math.Sqrt(dx * dx + dy * dy) > MoveCancelThreshold)
			{
				_pressMoved = true;
				_timer?.Cancel();
			}
			return;
		}
		// Backup tracking while dragging (pan is primary; pointer
		// moved keeps hover/floating current if pan updates pause,
		// e.g. holding still).
		UpdateHover();
	}

	private void UpdateHover()
	{
		var target = HitTest(_currentPoint);
		if (target == _hover)
			return;
		RestoreHover();
		_hover = target;
		HighlightHover();
		if (target is not null)
			TouchFeedback.Click();
	}

	private void OnPressed(Border cell, SlotRef slot, PointerEventArgs e)
	{
		if (_dragging)
			return;
		_pressSlot = slot;
		_pressCell = cell;
		_pressed = true;
		_pressMoved = false;
		_panRunning = false;
		_pressPoint = e.GetPosition(Container)
			?? new Point(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
		_currentPoint = _pressPoint;
		_timer?.Cancel();
		var cts = new CancellationTokenSource();
		_timer = cts;
		_ = LongPressTimerAsync(slot, cts.Token);
	}

	private async Task LongPressTimerAsync(SlotRef slot, CancellationToken token)
	{
		try { await Task.Delay(LongPressMs, token); }
		catch (TaskCanceledException) { return; }
		MainThread.BeginInvokeOnMainThread(() =>
		{
			if (token.IsCancellationRequested)
				return;
			if (_pressed && !_pressMoved && !_dragging && _pressSlot == slot && CanDrag(slot))
				Lift(slot);
		});
	}

	private void OnReleased(SlotRef slot)
	{
		if (_pressSlot != slot)
			return;
		_pressed = false;
		_timer?.Cancel();
		if (_dragging)
			FinishRelease();
	}

	private void FinishRelease()
	{
		if (!_dragging)
			return;
		UpdateHover();
		double dx = _currentPoint.X - _pressPoint.X;
		double dy = _currentPoint.Y - _pressPoint.Y;
		bool moved = Math.Sqrt(dx * dx + dy * dy) > 24;
		// In-box swap only: release over another slot swaps,
		// anything else cancels. No floating carry / cross-box.
		EndDrag(commit: moved && _hover is { } hover && hover != _pressSlot);
	}

	private void OnPan(SlotRef slot, PanUpdatedEventArgs e)
	{
		if (_pressSlot != slot)
			return;
		switch (e.StatusType)
		{
			case GestureStatus.Started:
				_panRunning = true;
				UpdatePoint(e);
				break;
			case GestureStatus.Running:
				UpdatePoint(e);
				break;
			case GestureStatus.Completed:
				_panRunning = false;
				if (_dragging)
				{
					UpdatePoint(e);
					FinishRelease();
				}
				break;
			case GestureStatus.Canceled:
				_panRunning = false;
				if (_dragging)
					EndDrag(commit: false);
				break;
		}
	}

	private void UpdatePoint(PanUpdatedEventArgs e)
	{
		_currentPoint = new Point(_pressPoint.X + e.TotalX, _pressPoint.Y + e.TotalY);
		if (!_dragging)
		{
			// Movement before the long-press fires = scroll intent; cancel lift.
			if (Math.Sqrt(e.TotalX * e.TotalX + e.TotalY * e.TotalY) > MoveCancelThreshold)
			{
				_pressMoved = true;
				_timer?.Cancel();
			}
			return;
		}
		UpdateHover();
	}

	private void Lift(SlotRef slot)
	{
		_dragging = true;
		_hover = slot;
		_dragBounds = Targets()
			.Select(t => (t.Slot, Bounds: BoundsInContainer(t.Cell)))
			.ToList();
		TouchFeedback.Lift();
		OnLift?.Invoke();
		if (_pressCell is not null)
			_pressCell.Opacity = 0.35;
		// No floating sprite / overlay at all (user: 不用浮起).
		// The overlay in the root grid shifted the whole layout on
		// long-press; drag feedback is source dim + hover highlight.
		HighlightHover();
	}


	/// <summary>
	/// Cell bounds in Container coordinates (walk parents, subtract
	/// ScrollView offsets). Container may be the whole main screen
	/// while cells live inside the scrolled grid — using raw cell
	/// X/Y there was the drag disorder (hover offset from
	/// the finger by the header + scroll amount).
	/// </summary>
	private Rect BoundsInContainer(VisualElement view)
	{
		double x = 0, y = 0;
		VisualElement? current = view;
		while (current is not null && current != Container)
		{
			x += current.X;
			y += current.Y;
			if (current.Parent is ScrollView scroll)
			{
				x -= scroll.ScrollX;
				y -= scroll.ScrollY;
			}
			current = current.Parent as VisualElement;
		}
		return new Rect(x, y, view.Width, view.Height);
	}

	private SlotRef? HitTest(Point point)
	{
		var targets = _dragBounds ?? Targets()
			.Select(t => (t.Slot, Bounds: BoundsInContainer(t.Cell)))
			.ToList();
		if (targets.Count == 0)
			return null;
		foreach (var (slot, bounds) in targets)
		{
			if (point.X >= bounds.X && point.X <= bounds.X + bounds.Width
				&& point.Y >= bounds.Y && point.Y <= bounds.Y + bounds.Height)
				return slot;
		}
		// In a gap between cells but still over the grid/list: nearest center.
		double minX = targets.Min(t => t.Bounds.X);
		double minY = targets.Min(t => t.Bounds.Y);
		double maxX = targets.Max(t => t.Bounds.X + t.Bounds.Width);
		double maxY = targets.Max(t => t.Bounds.Y + t.Bounds.Height);
		if (point.X < minX || point.X > maxX || point.Y < minY || point.Y > maxY)
			return null;
		return targets
			.OrderBy(t =>
			{
				double dx = t.Bounds.X + t.Bounds.Width / 2 - point.X;
				double dy = t.Bounds.Y + t.Bounds.Height / 2 - point.Y;
				return dx * dx + dy * dy;
			})
			.First().Slot;
	}

	private Border? FindCell(SlotRef slot)
		=> Targets().FirstOrDefault(t => t.Slot == slot).Cell;

	private void HighlightHover()
	{
		if (_hover is { } hover && FindCell(hover) is { } cell)
		{
			// Color only: changing StrokeThickness relayouts the
			// whole grid on every hover change (visible flicker).
			cell.Stroke = Ui.Accent;
		}
	}

	private void RestoreHover()
	{
		if (_hover is { } hover && FindCell(hover) is { } cell)
			RestoreVisual(cell, hover);
	}

	private void EndDrag(bool commit)
	{
		var source = _pressSlot;
		var hover = _hover;
		_dragging = false;
		_pressed = false;
		_timer?.Cancel();
		// The tap recognizer fires on release; swallow it after a drag.
		_suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600);
		if (_pressCell is not null)
		{
			_pressCell.Opacity = 1;
			if (source is { } s)
				RestoreVisual(_pressCell, s);
		}
		if (hover is { } h && h != source && FindCell(h) is { } hoverCell)
			RestoreVisual(hoverCell, h);
		_hover = null;
		_pressSlot = null;
		_pressCell = null;
		_dragBounds = null;
		OnDragEnd?.Invoke();
		if (commit && source is { } from && hover is { } to && from != to)
		{
			TouchFeedback.Click(); // haptic on drop
			OnSwap(from, to);
		}
	}
}
