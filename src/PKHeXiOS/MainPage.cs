using System.IO.Compression;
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
	private readonly Grid _navBar = new() { ColumnSpacing = 0, Padding = new Thickness(0, 2, 0, 20), HeightRequest = 68 };
	private int _tab;
	private BoxesView? _boxView;
	private PartyView? _partyView;
	// Cached like box/party: database tab/filters/search/results must
	// survive leaving to another bottom tab and coming back; only the
	// 手动重置 button on the database page clears them.
	private DatabaseView? _databaseView;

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
				var error = SaveSession.Load(data, Path.GetFileName(path));
				if (error is not null)
					await DisplayAlert("无法加载存档", error, "好");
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
		if (_tab == 0) _boxView?.Refresh();
		if (_tab == 1) _partyView?.Refresh();
	}

	private void ShowTab(int tab)
	{
		_tab = tab;
		_navBar.Children.Clear();
		_navBar.ColumnDefinitions.Clear();
		for (int i = 0; i < TabNames.Length; i++)
		{
			int index = i;
			_navBar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			var button = new Button
			{
				Text = TabNames[i],
				FontSize = 15,
				FontAttributes = i == tab ? FontAttributes.Bold : FontAttributes.None,
				BackgroundColor = Colors.Transparent,
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Fill,
				Padding = new Thickness(0, 8),
			};
			if (i == tab)
				button.TextColor = Ui.Accent;
			else
				button.Themed(Button.TextColorProperty, Ui.Sub);
			button.Clicked += (_, _) => ShowTab(index);
			_navBar.Add(button, i, 0);
		}

		try
		{
			_content.Content = tab switch
			{
				0 => _boxView ??= new BoxesView(this),
				1 => _partyView ??= new PartyView(this),
				2 => _databaseView ??= new DatabaseView(this),
				3 => new BagView(this),
				_ => new SettingsView(this, () =>
				{
					_boxView = null;
					_partyView = null;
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
	private ContentView? _detailHost;
	private bool _detailExpanded;
	private DateTime _lastNavigation = DateTime.MinValue;
	private readonly List<(SlotRef Slot, Border Cell)> _cellList = [];
	private SlotDragController? _controller;
	// Kept so a cross-box drag can swap the visible box in place
	// (rebuilding the whole page would kill the in-flight drag).
	private Grid? _grid;
	private Button? _boxLabel;
	// Box selector （‹ 盒子 X/N ▾ ›) pinned between the header and the
	// scroll area, so the box title is always visible/tappable and a
	// drag can reach the title area to switch boxes mid-drag.
	private readonly ContentView _selectorHost = new();
	// Floating carried Pokémon lives in an overlay spanning the
	// WHOLE main screen (header + selector + grid), never clipped
	// by the ScrollView: long-press lifts it here, then it can be
	// dragged to a slot or carried into the HOME overview.
	private readonly Grid _rootGrid = new();
	private readonly AbsoluteLayout _dragOverlay = new() { InputTransparent = true };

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
		Grid.SetRowSpan(_dragOverlay, 3);
		root.Add(_dragOverlay, 0, 0);
		Content = root;
		Refresh();
	}

	public void Refresh()
	{
		_controller?.ClearCarry(); // rebuild drops any floating carry
		// A rebuild is never mid-drag: scrolling must be on. This also
		// clears any stale ScrollLock left by an interrupted drag, so
		// the page stays scrollable with a Pokémon selected.
		ScrollLock.SetEnabled(_scroll, true);
		var sav = SaveSession.EnsureLoaded();
		_layout.Children.Clear();
		_cellList.Clear();
		_moveHint = null;
		if (sav.BoxCount <= 0 || sav.BoxSlotCount <= 0)
		{
			_selectorHost.Content = null;
			_layout.Add(Ui.Label("当前存档没有盒子数据。", 15, color: Ui.Sub));
			return;
		}
		_box = Math.Clamp(_box, 0, sav.BoxCount - 1);
		if (_selected is { } sel && (sel.Box >= sav.BoxCount || sel.Slot >= sav.BoxSlotCount))
			_selected = null;

		var templateNote = SaveSession.IsTemplate ? "（空白模板）" : "";
		var trainerRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		var trainer = Ui.Label(
			$"{Names.VersionName(sav.Version)}{templateNote} · 训练家 {sav.OT} · TID {sav.DisplayTID}" +
			(SaveSession.Edited ? " · 有未导出修改" : ""), 13, color: Ui.Sub);
		trainer.LineBreakMode = LineBreakMode.WordWrap;
		trainer.VerticalTextAlignment = TextAlignment.Center;
		trainerRow.Add(trainer, 0, 0);
		var add = Ui.Button("＋ 新增", primary: true, small: true);
		add.VerticalOptions = LayoutOptions.Center;
		add.Clicked += async (_, _) => await Flows.AddPokemonAsync(_page);
		trainerRow.Add(add, 1, 0);
		_layout.Add(trainerRow);

		// Box selector: 盒子 X/N centered, prev/next exactly the same height
		// as the label, chevron glyph large enough to fill the button.

		Button Chevron(string glyph)
		{
			var button = Ui.Button(glyph, small: true);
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
			_box = (_box - 1 + sav.BoxCount) % sav.BoxCount;
			_selected = null;
			Refresh();
		};
		var boxLabel = Ui.Button(BoxLabelText(sav), small: true);
		_boxLabel = boxLabel;
		boxLabel.HeightRequest = 44;
		boxLabel.FontSize = 17;
		boxLabel.Padding = new Thickness(14, 0);
		boxLabel.VerticalOptions = LayoutOptions.Center;
		// Tap the box title: HOME-style green numbered cube grid
		// (BoxOverviewPage) to switch boxes — not a text list.
		boxLabel.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			// Carrying a lifted Pokémon: take it into the HOME
			// overview floating, tap a box there to drop it in.
			var carried = _controller?.CarriedSlot;
			await _page.Navigation.PushAsync(new BoxOverviewPage(_box, box =>
			{
				_box = box;
				_selected = null;
				Refresh();
			}, enableDrag: true, carriedSlot: carried,
				onCarriedResolved: () => { _controller?.ClearCarry(); Refresh(); }));
		};
		var next = Chevron("›");
		next.Clicked += (_, _) =>
		{
			Ui.Haptic();
			_box = (_box + 1) % sav.BoxCount;
			_selected = null;
			Refresh();
		};
		var selectorButtons = new HorizontalStackLayout
		{
			Spacing = 6,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
		};
		selectorButtons.Add(prev);
		selectorButtons.Add(boxLabel);
		selectorButtons.Add(next);
		// Pinned above the scroll area (see _selectorHost): the title
		// stays tappable and reachable by a cross-box drag. Tapping it
		// opens the cube grid, so no separate 盒子一览 button is needed.
		_selectorHost.Content = selectorButtons;

		if (_moveSource is not null)
		{
			_moveHint = Ui.Label($"移动模式：点目标位置与{_moveSource.Describe()}交换，点原位置取消。", 13);
			_moveHint.TextColor = Ui.Blue;
			_moveHint.LineBreakMode = LineBreakMode.WordWrap;
			_layout.Add(_moveHint);
		}

		// 6-column sprite grid + drag overlay (floating sprite follows finger).
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		int rows = (int)Math.Ceiling(sav.BoxSlotCount / (double)columns);
		var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
		for (int c = 0; c < columns; c++)
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int r = 0; r < rows; r++)
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

		var host = new Grid();
		host.Add(grid);
		_grid = grid;

		_controller = new SlotDragController
		{
			Container = _rootGrid,
			Overlay = _dragOverlay,
			Targets = () => _cellList,
			CanDrag = slot => SaveSession.SafeGetSlot(slot) is not null,
			FloatingSize = 64,
			FloatingContent = slot => SaveSession.SafeGetSlot(slot) is { } pk
				? BadgeIcons.BadgedSprite(pk, 64)
				: new BoxView { WidthRequest = 64, HeightRequest = 64, Color = Colors.Transparent },
			OnTap = slot => { _ = OnCellTapped(slot); },
			OnDoubleTap = slot => { _ = OnCellDoubleTapped(slot); },
			OnSwap = (source, target) =>
			{
				try { SaveSession.SwapSlots(source, target); }
				catch (Exception ex) { _ = _page.DisplayAlert("移动失败", ex.Message, "好"); }
				_selected = target;
				_moveSource = null;
				Refresh();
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
			// Drag to the left/right edge (or up over the pinned box
			// title / ‹ › area) and hold: switch box mid-drag, then
			// drop into a slot of the new box.
			OnEdgeHover = SwitchBoxDuringDrag,
			// Dropped while still over the title/edge after switching:
			// put it in the first empty slot of the now-visible box.
			OnDropNoTarget = DropIntoCurrentBox,
		};

		BuildCells(sav, columns);
		_layout.Add(host);

		// Detail card (host kept so selection can update without a full
		// rebuild, which would break double-tap recognition).
		_detailHost = new ContentView();
		_layout.Add(_detailHost);
		UpdateDetail();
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

	/// <summary>(Re)build the slot cells for the current box in place.</summary>
	private void BuildCells(SaveFile sav, int columns)
	{
		if (_grid is null)
			return;
		_grid.Children.Clear();
		_cellList.Clear();
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			var slotRef = new SlotRef(false, _box, slot);
			var pk = SaveSession.SafeGetSlot(slotRef);
			var cell = Cell(slotRef, pk);
			_cellList.Add((slotRef, cell));
			_grid.Add(cell, slot % columns, slot / columns);
		}
	}

	/// <summary>
	/// Edge-hover during a drag: switch the visible box WITHOUT a full
	/// Refresh (the drag controller, floating sprite and source slot
	/// must survive). Clamps at the first/last box (no wrap while
	/// dragging). Returns false when already at the end.
	/// </summary>
	private bool SwitchBoxDuringDrag(int direction)
	{
		var sav = SaveSession.EnsureLoaded();
		int next = _box + direction;
		if (next < 0 || next >= sav.BoxCount)
			return false;
		_box = next;
		_selected = null;
		if (_boxLabel is not null)
			_boxLabel.Text = BoxLabelText(sav);
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		BuildCells(sav, columns);
		UpdateDetail();
		return true;
	}

	/// <summary>
	/// Cross-box drag dropped over the title/edge zone (no slot under
	/// the finger) after the visible box already switched: swap into
	/// the first empty slot of the current box; if it is full, keep
	/// the Pokémon where it was and say so.
	/// </summary>
	private void DropIntoCurrentBox(SlotRef source)
	{
		var sav = SaveSession.EnsureLoaded();
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			var target = new SlotRef(false, _box, slot);
			if (target == source || SaveSession.SafeGetSlot(target) is not null)
				continue;
			try { SaveSession.SwapSlots(source, target); }
			catch (Exception ex) { _ = _page.DisplayAlert("移动失败", ex.Message, "好"); }
			_selected = target;
			_moveSource = null;
			Ui.Haptic();
			Refresh();
			return;
		}
		_selected = null;
		Refresh();
		_ = _page.DisplayAlert("盒子已满", $"盒子 {_box + 1} 没有空位，宝可梦留在原位置。", "好");
	}

	private Border Cell(SlotRef slotRef, PKM? pk)
	{
		// Content transparent so touches/scroll starting on the sprite
		// reach the cell gestures and the ScrollView, not the labels.
		var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(2), InputTransparent = true };
		if (pk is null)
		{
			var plus = Ui.Label("+", 24, color: Ui.Sub);
			plus.HorizontalTextAlignment = TextAlignment.Center;
			plus.HeightRequest = Ui.BoxSpriteSize;
			plus.VerticalTextAlignment = TextAlignment.Center;
			stack.Add(plus);
			var spacer = Ui.Label(" ", 11, color: Ui.Sub);
			spacer.HorizontalTextAlignment = TextAlignment.Center;
			stack.Add(spacer);
		}
		else
		{
			// Fixed 56x56 display box for every species/form (base and
			// form sprites alike), ~filling the cell width. Badges:
			// tera/alpha/dynamax top-right, held item bottom-right.
			var sprite = BadgeIcons.BadgedSprite(pk, Ui.BoxSpriteSize);
			sprite.HorizontalOptions = LayoutOptions.Center;
			stack.Add(sprite);
			var level = Ui.Label(pk.IsEgg ? "蛋" : $"Lv.{pk.CurrentLevel}", 11, color: Ui.Sub);
			level.HorizontalTextAlignment = TextAlignment.Center;
			stack.Add(level);
		}

		var cell = new Border
		{
			Content = stack,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
			Padding = 2,
			HeightRequest = 78,
		};
		cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card);
		ApplyCellStroke(cell, slotRef);
		_controller?.Attach(cell, slotRef);
		return cell;
	}

	private void ApplyCellStroke(Border cell, SlotRef slot)
	{
		if (_selected == slot)
		{
			cell.Stroke = Ui.Blue;
			cell.StrokeThickness = 2.5;
		}
		else
		{
			cell.StrokeThickness = 1;
			cell.Themed(Border.StrokeProperty, Ui.Line);
		}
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
		if (_detailHost is null)
			return;
		if (_selected is { } selected && SaveSession.SafeGetSlot(selected) is { } pk)
			_detailHost.Content = DetailCard(selected, pk);
		else
		{
			var hint = Ui.Label("点一只查看，双击编辑；长按宝可梦浮起悬浮，拖到格子或点目标格交换，浮起后点盒子标题可带到一览放进别的盒子；点空格新增。", 13, color: Ui.Sub);
			hint.LineBreakMode = LineBreakMode.WordWrap;
			_detailHost.Content = hint;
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
			_selected = slotRef;
			Refresh();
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
		// Computed lazily: only when the card is expanded.
		var issues = Names.LegalityIssues(pk, SaveSession.Save, slot.IsParty);
		var stack = new VerticalStackLayout { Spacing = 1 };
		stack.Add(Ui.Label("合法性", 11, color: Ui.Sub));
		if (issues.Count == 0)
		{
			var ok = Ui.Label("✓ 合法", 14, bold: true);
			ok.TextColor = Ui.Green;
			stack.Add(ok);
		}
		else
		{
			var head = Ui.Label($"✗ 非法（{issues.Count} 项）", 14, bold: true);
			head.TextColor = Ui.Accent;
			stack.Add(head);
			foreach (var issue in issues.Take(6))
			{
				var line = Ui.Label("· " + issue, 12, color: Ui.Sub);
				line.LineBreakMode = LineBreakMode.WordWrap;
				stack.Add(line);
			}
			if (issues.Count > 6)
				stack.Add(Ui.Label($"…还有 {issues.Count - 6} 项，点「编辑」查看全部。", 12, color: Ui.Sub));
		}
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
/// With enableDrag (main box page only): HOME video-style long-press
/// drag — drag a Pokémon from the preview onto another box cube to
/// move it into that box's first empty slot, drag it within the
/// preview to swap slots, or drag a whole box cube onto another
/// cube to swap the two boxes. Other callers (export / box layout /
/// slot picker) keep drag off but still get preview-then-enter.
/// </summary>
public sealed class BoxOverviewPage : ContentPage
{
	private enum DragKind { None, Pokemon, Box }

	private const int LongPressMs = 450;
	private const double MoveCancelThreshold = 14;

	private readonly Action<int> _onJump;
	private readonly int _currentBox;
	private readonly bool _enableDrag;
	private int _previewBox;
	private bool _entering;

	private readonly Grid _root = new();
	private readonly ScrollView _scroll = new();
	private readonly AbsoluteLayout _overlay = new() { InputTransparent = true };
	private readonly ContentView _previewHost = new();
	private readonly Label _previewTitle = Ui.Label("", 15, bold: true);
	private readonly Grid _cubeGrid = new() { ColumnSpacing = 8, RowSpacing = 8 };
	private readonly List<(int Slot, Border Cell)> _previewCells = [];
	private readonly List<(int Box, Border Cube)> _cubes = [];

	// Long-press drag state (enableDrag only).
	private DragKind _pressKind = DragKind.None;
	private int _pressIndex = -1; // preview slot (Pokemon) or box (Box)
	private Border? _pressView;
	private Point _pressPoint;
	private Point _currentPoint;
	private bool _pressed;
	private bool _pressMoved;
	private bool _panRunning;
	private bool _dragging;
	private bool _carried;
	private SlotRef? _carriedFromMain;
	private readonly Action? _onCarriedResolved;
	private int _pressId;
	private CancellationTokenSource? _timer;
	private DateTime _suppressTapUntil = DateTime.MinValue;
	private View? _floating;
	private double _floatingSize = 64;
	private int? _hoverSlot;
	private int? _hoverBox;
	private Border? _hoverView;

	private static SaveFile Sav => SaveSession.EnsureLoaded();

	public BoxOverviewPage(int currentBox, Action<int> onJump,
		string title = "盒子一览", string? hintText = null,
		bool enableDrag = false, SlotRef? carriedSlot = null,
		Action? onCarriedResolved = null)
	{
		Title = title;
		Ui.ApplyPageTheme(this);
		_onJump = onJump;
		_enableDrag = enableDrag;
		_carriedFromMain = carriedSlot;
		_onCarriedResolved = onCarriedResolved;
		var sav = Sav;
		_currentBox = Math.Clamp(currentBox, 0, Math.Max(0, sav.BoxCount - 1));
		_previewBox = _currentBox;

		// Preview fixed on top, cubes scroll below, floating drag
		// visual in an overlay spanning the whole page.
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
			: enableDrag
				? "点盒子预览，再点同一盒子进入。长按宝可梦/盒子浮起悬浮：松手保持悬浮，点目标盒子/格子放下（也可拖过去松手）；点原位置取消。"
				: "点盒子预览，再点同一盒子进入；有宝可梦的盒子带精灵球标记。";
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

		Grid.SetRowSpan(_overlay, 2);
		_root.Add(_overlay, 0, 0);
		Content = _root;

		RefreshPreview();
		RefreshCubes();
		if (_carriedFromMain is { } carried)
		{
			// Carried in floating from the main screen: pin it over
			// this page; tap a box cube to drop it into that box,
			// tap a preview slot to swap, tap ✕ hint area title to
			// cancel via back. Resolved -> main clears its carry.
			_pressKind = DragKind.Pokemon;
			_pressIndex = carried.Slot;
			_previewBox = carried.Box;
			RefreshPreview();
			UpdateCubeHighlights();
			_floating = BuildFloating(DragKind.Pokemon, carried.Slot);
			if (_floating is not null)
			{
				_dragging = true;
				_carried = true;
				_overlay.Add(_floating);
				_currentPoint = new Point(200, 120);
				PositionFloating();
				_previewTitle.Text = "悬浮中：点下方盒子放进该盒子，点预览格子交换，返回取消";
			}
		}
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_timer?.Cancel();
		if (_dragging)
			EndDrag(commit: false); // also resolves main carry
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

	/// <summary>Rebuild the pinned preview grid for the previewed box.</summary>
	private void RefreshPreview()
	{
		UpdatePreviewTitle();
		_previewCells.Clear();
		var sav = Sav;
		if (sav.BoxCount <= 0 || sav.BoxSlotCount <= 0)
		{
			_previewHost.Content = null;
			return;
		}
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		var preview = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
		for (int c = 0; c < columns; c++)
			preview.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			if (slot % columns == 0)
				preview.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
			int captured = slot;
			var pk = SaveSession.SafeGetSlot(new SlotRef(false, _previewBox, slot));
			View content;
			if (pk is null)
			{
				var plus = Ui.Label("+", 20, color: Ui.Sub);
				plus.HorizontalTextAlignment = TextAlignment.Center;
				plus.VerticalTextAlignment = TextAlignment.Center;
				plus.InputTransparent = true;
				content = plus;
			}
			else
			{
				var sprite = BadgeIcons.BadgedSprite(pk, 50);
				sprite.HorizontalOptions = LayoutOptions.Center;
				sprite.VerticalOptions = LayoutOptions.Center;
				content = sprite;
			}
			var cell = new Border
			{
				Content = content,
				HeightRequest = 56,
				Padding = new Thickness(2),
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
			};
			cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card2);
			ApplyPreviewStroke(cell);
			if (_enableDrag)
			{
				AttachDrag(cell, DragKind.Pokemon, captured);
				var tap = new TapGestureRecognizer();
				tap.Tapped += (_, _) => OnPreviewCellTapped(captured);
				cell.GestureRecognizers.Add(tap);
			}
			_previewCells.Add((captured, cell));
			preview.Add(cell, slot % columns, slot / columns);
		}
		_previewHost.Content = Ui.CardView(preview, 10);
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

	/// <summary>
	/// RefreshCubes after a drop, keeping the cube list scrolled
	/// where the user dropped (rebuilding children can otherwise
	/// bounce the ScrollView back to the top).
	/// </summary>
	private void RefreshCubesPreservingScroll()
	{
		double scrollY = _scroll.ScrollY;
		RefreshCubes();
		if (scrollY > 0)
			_ = RestoreScrollAsync(scrollY);
	}

	private async Task RestoreScrollAsync(double scrollY)
	{
		// Let the rebuilt grid lay out before scrolling back.
		await Task.Delay(50);
		try { await _scroll.ScrollToAsync(0, scrollY, animated: false); }
		catch { /* page already gone */ }
	}

	private Border BuildCube(int box)
	{
		var sav = Sav;
		int count = CountInBox(box);
		bool occupied = count > 0;

		var cubeContent = new Grid { InputTransparent = true };
		var number = new Label
		{
			Text = (box + 1).ToString(),
			FontSize = 22,
			FontAttributes = FontAttributes.Bold,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
		};
		cubeContent.Add(number);
		if (occupied)
		{
			var ball = Ui.BallSprite(4, 20);
			ball.HorizontalOptions = LayoutOptions.End;
			ball.VerticalOptions = LayoutOptions.Start;
			ball.InputTransparent = true;
			cubeContent.Add(ball);
		}
		var countLabel = new Label
		{
			Text = $"{count}/{sav.BoxSlotCount}",
			FontSize = 11,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalOptions = LayoutOptions.End,
		};
		cubeContent.Add(countLabel);

		var cube = new Border
		{
			Content = cubeContent,
			HeightRequest = 68,
			Padding = new Thickness(4),
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
			// HOME green cubes: occupied = rich green, empty = pale green.
			BackgroundColor = occupied
				? Color.FromArgb("#2E9E4F")
				: Color.FromArgb("#9CCB86"),
		};
		ApplyCubeStroke(box, cube);

		int captured = box;
		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, _) => OnCubeTapped(captured);
		cube.GestureRecognizers.Add(tap);
		if (_enableDrag)
			AttachDrag(cube, DragKind.Box, captured);
		return cube;
	}

	private void ApplyCubeStroke(int box, Border cube)
	{
		// Previewed box is highlighted; every other cube keeps the
		// plain dark-green outline.
		bool isPreview = box == _previewBox;
		cube.StrokeThickness = isPreview ? 3 : 1;
		cube.Stroke = isPreview ? Ui.Accent : Color.FromArgb("#1E7A34");
	}

	private void UpdateCubeHighlights()
	{
		foreach (var (box, cube) in _cubes)
			ApplyCubeStroke(box, cube);
	}

	private void OnPreviewCellTapped(int slot)
	{
		if (!_carried || DateTime.UtcNow < _suppressTapUntil)
			return;
		if (_pressKind != DragKind.Pokemon)
			return;
		if (slot == _pressIndex && _carriedFromMain is null)
			EndDrag(commit: false); // tap source = cancel
		else
		{
			_hoverSlot = slot;
			_hoverBox = null;
			EndDrag(commit: true);
		}
	}

	/// <summary>
	/// Tap once = preview that box on top and stay; tap the same
	/// (already previewed) cube again = enter it.
	/// </summary>
	private async void OnCubeTapped(int box)
	{
		if (_carried && DateTime.UtcNow >= _suppressTapUntil)
		{
			// Tap target box while floating = drop there.
			if (_pressKind == DragKind.Box && box == _pressIndex)
				EndDrag(commit: false);
			else
			{
				_hoverBox = box;
				_hoverSlot = null;
				EndDrag(commit: true);
			}
			return;
		}
		if (_dragging || _entering || DateTime.UtcNow < _suppressTapUntil)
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

	// ---- HOME long-press drag (enableDrag only) ----

	private void AttachDrag(Border view, DragKind kind, int index)
	{
		var pointer = new PointerGestureRecognizer();
		pointer.PointerPressed += (_, e) => OnPressed(view, kind, index, e);
		pointer.PointerMoved += (_, e) => OnPointerMoved(kind, index, e);
		pointer.PointerReleased += (_, _) => OnReleased(kind, index);
		view.GestureRecognizers.Add(pointer);

		var pan = new PanGestureRecognizer();
		pan.PanUpdated += (_, e) => OnPan(kind, index, e);
		view.GestureRecognizers.Add(pan);

#if IOS
		// Same scroll fix as SlotDragController: the pan recognizer on
		// a cube must not win over the ScrollView's pan before the
		// long-press lifts (movement then = scrolling, cancels lift);
		// once lifted, the ScrollView is locked and the pan drags.
		void MakeSimultaneous()
		{
			if (view.Handler?.PlatformView is not UIView platform)
				return;
			foreach (var recognizer in platform.GestureRecognizers ?? [])
			{
				recognizer.CancelsTouchesInView = false;
				if (recognizer is UIPanGestureRecognizer)
					recognizer.ShouldRecognizeSimultaneously = (_, _) => true;
			}
		}
		view.HandlerChanged += (_, _) => MakeSimultaneous();
		MakeSimultaneous();
#endif
	}

	private bool CanDrag(DragKind kind, int index) => kind switch
	{
		DragKind.Pokemon => SaveSession.SafeGetSlot(
			new SlotRef(false, _previewBox, index)) is not null,
		DragKind.Box => index >= 0 && index < Sav.BoxCount,
		_ => false,
	};

	private void OnPressed(Border view, DragKind kind, int index, PointerEventArgs e)
	{
		if (!_enableDrag || _dragging || _carried || !CanDrag(kind, index))
			return;
		_pressKind = kind;
		_pressIndex = index;
		_pressView = view;
		_pressed = true;
		_pressMoved = false;
		_panRunning = false;
		var bounds = BoundsInRoot(view);
		_pressPoint = e.GetPosition(_root)
			?? new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
		_currentPoint = _pressPoint;
		_timer?.Cancel();
		var cts = new CancellationTokenSource();
		_timer = cts;
		int pressId = ++_pressId;
		_ = LongPressTimerAsync(kind, index, pressId, cts.Token);
	}

	private async Task LongPressTimerAsync(DragKind kind, int index,
		int pressId, CancellationToken token)
	{
		try { await Task.Delay(LongPressMs, token); }
		catch (TaskCanceledException) { return; }
		MainThread.BeginInvokeOnMainThread(() =>
		{
			if (token.IsCancellationRequested)
				return;
			if (_pressed && !_pressMoved && !_dragging && _pressId == pressId
				&& _pressKind == kind && _pressIndex == index && CanDrag(kind, index))
				Lift(kind, index);
		});
	}

	private void OnPointerMoved(DragKind kind, int index, PointerEventArgs e)
	{
		if (_pressKind != kind || _pressIndex != index || !_pressed)
			return;
		if (e.GetPosition(_root) is not { } point)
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
		// Backup tracking while dragging (pan is primary).
		PositionFloating();
		UpdateHover();
	}

	private void OnReleased(DragKind kind, int index)
	{
		if (_pressKind != kind || _pressIndex != index)
			return;
		_pressed = false;
		_timer?.Cancel();
		if (_dragging && !_panRunning && !_carried)
			FinishRelease();
	}

	private void FinishRelease()
	{
		double dx = _currentPoint.X - _pressPoint.X;
		double dy = _currentPoint.Y - _pressPoint.Y;
		bool moved = Math.Sqrt(dx * dx + dy * dy) > 24;
		bool hasTarget = _hoverSlot is { } slot && slot != _pressIndex
			|| _hoverBox is { } box && box != (_pressKind == DragKind.Box ? _pressIndex : _previewBox);
		if (moved && hasTarget)
			EndDrag(commit: true);
		else
			EnterCarry();
	}

	private void EnterCarry()
	{
		_carried = true;
		_pressed = false;
		_suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600);
		ScrollLock.SetEnabled(_scroll, true);
		if (_root.Width > 0)
			_currentPoint = new Point(_root.Width / 2, 120);
		PositionFloating();
		_previewTitle.Text = _pressKind == DragKind.Box
			? $"盒子 {_pressIndex + 1} 悬浮中：点另一个盒子整盒交换，点原盒子取消"
			: "宝可梦悬浮中：点下方盒子放进该盒子，点预览格子交换，点原位置取消";
		TouchFeedback.Click();
	}

	private void OnPan(DragKind kind, int index, PanUpdatedEventArgs e)
	{
		if (_pressKind != kind || _pressIndex != index)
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
				if (_dragging && !_carried)
					FinishRelease();
				break;
			case GestureStatus.Canceled:
				_panRunning = false;
				if (_dragging && !_carried)
					EnterCarry();
				break;
		}
	}

	private void UpdatePoint(PanUpdatedEventArgs e)
	{
		_currentPoint = new Point(_pressPoint.X + e.TotalX, _pressPoint.Y + e.TotalY);
		if (!_dragging)
		{
			if (Math.Sqrt(e.TotalX * e.TotalX + e.TotalY * e.TotalY) > MoveCancelThreshold)
			{
				_pressMoved = true;
				_timer?.Cancel();
			}
			return;
		}
		PositionFloating();
		UpdateHover();
	}

	private void Lift(DragKind kind, int index)
	{
		_floating = BuildFloating(kind, index);
		if (_floating is null)
			return;
		_dragging = true;
		TouchFeedback.Lift();
		ScrollLock.SetEnabled(_scroll, false);
		if (_pressView is not null)
			_pressView.Opacity = 0.35;
		_overlay.Add(_floating);
		PositionFloating();
		// Start hovered on the source itself (drop there = no-op).
		if (kind == DragKind.Pokemon)
			SetHover(slot: index, box: null, _pressView, haptic: false);
		else
			SetHover(slot: null, box: index, _pressView, haptic: false);
		UpdateDragStatus();
	}

	private View? BuildFloating(DragKind kind, int index)
	{
		var shadow = new Shadow
		{
			Brush = new SolidColorBrush(Colors.Black),
			Offset = new Point(0, 4),
			Radius = 10,
			Opacity = 0.35f,
		};
		if (kind == DragKind.Pokemon)
		{
			var pk = SaveSession.SafeGetSlot(new SlotRef(false, _previewBox, index));
			if (pk is null)
				return null;
			_floatingSize = 64;
			return new Border
			{
				Content = BadgeIcons.BadgedSprite(pk, 64),
				WidthRequest = 64,
				HeightRequest = 64,
				Padding = new Thickness(0),
				BackgroundColor = Colors.Transparent,
				Stroke = Colors.Transparent,
				StrokeThickness = 0,
				Opacity = 0.92,
				Scale = 1.05,
				InputTransparent = true,
				Shadow = shadow,
			};
		}
		// Whole-box drag: a floating mini cube.
		_floatingSize = 68;
		int count = CountInBox(index);
		var content = new Grid { InputTransparent = true };
		content.Add(new Label
		{
			Text = (index + 1).ToString(),
			FontSize = 22,
			FontAttributes = FontAttributes.Bold,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
		});
		content.Add(new Label
		{
			Text = $"{count}/{Sav.BoxSlotCount}",
			FontSize = 11,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalOptions = LayoutOptions.End,
		});
		return new Border
		{
			Content = content,
			WidthRequest = 68,
			HeightRequest = 68,
			Padding = new Thickness(4),
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
			Stroke = Ui.Blue,
			StrokeThickness = 3,
			BackgroundColor = count > 0
				? Color.FromArgb("#2E9E4F")
				: Color.FromArgb("#9CCB86"),
			Opacity = 0.92,
			Scale = 1.05,
			InputTransparent = true,
			Shadow = shadow,
		};
	}

	private void PositionFloating()
	{
		if (_floating is null)
			return;
		AbsoluteLayout.SetLayoutBounds(_floating, new Rect(
			_currentPoint.X - _floatingSize / 2,
			_currentPoint.Y - _floatingSize / 2,
			_floatingSize, _floatingSize));
	}

	/// <summary>
	/// Bounds in page-root coordinates: walk the parents summing X/Y,
	/// subtracting each ScrollView ancestor's scroll offset (the cube
	/// grid's MAUI coordinates do not include how far it is scrolled).
	/// </summary>
	private Rect BoundsInRoot(VisualElement view)
	{
		double x = 0, y = 0;
		VisualElement? current = view;
		while (current is not null && current != _root)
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

	private static bool Contains(Rect rect, Point point)
		=> point.X >= rect.X && point.X <= rect.X + rect.Width
			&& point.Y >= rect.Y && point.Y <= rect.Y + rect.Height;

	/// <summary>
	/// Hit-test the finger (root coordinates): preview cells first for
	/// a Pokémon drag (swap within the preview), then box cubes
	/// inside the ScrollView viewport (move to box / swap boxes).
	/// Gaps fall back to the nearest centre inside that grid.
	/// </summary>
	private (int? Slot, int? Box, Border? View) HitTest(Point point)
	{
		if (_pressKind == DragKind.Pokemon
			&& Contains(BoundsInRoot(_previewHost), point))
		{
			foreach (var (slot, cell) in _previewCells)
			{
				if (Contains(BoundsInRoot(cell), point))
					return (slot, null, cell);
			}
			var nearest = Nearest(_previewCells.Select(c => (c.Slot, c.Cell)), point);
			if (nearest is { } hit)
				return (hit.Index, null, hit.View);
			return (null, null, null);
		}

		// Cubes only count inside the visible ScrollView viewport:
		// scrolled-away cubes' root bounds can overlap the preview.
		if (Contains(BoundsInRoot(_scroll), point))
		{
			foreach (var (box, cube) in _cubes)
			{
				if (Contains(BoundsInRoot(cube), point))
					return (null, box, cube);
			}
			if (Contains(BoundsInRoot(_cubeGrid), point))
			{
				var nearest = Nearest(_cubes.Select(c => (c.Box, c.Cube)), point);
				if (nearest is { } hit)
					return (null, hit.Index, hit.View);
			}
		}
		return (null, null, null);
	}

	private (int Index, Border View)? Nearest(
		IEnumerable<(int Index, Border View)> items, Point point)
	{
		(int Index, Border View)? best = null;
		double bestDistance = double.MaxValue;
		foreach (var item in items)
		{
			var bounds = BoundsInRoot(item.View);
			double dx = bounds.X + bounds.Width / 2 - point.X;
			double dy = bounds.Y + bounds.Height / 2 - point.Y;
			double distance = dx * dx + dy * dy;
			if (distance < bestDistance)
			{
				bestDistance = distance;
				best = item;
			}
		}
		return best;
	}

	private void UpdateHover()
	{
		var (slot, box, view) = HitTest(_currentPoint);
		SetHover(slot, box, view);
	}

	private void SetHover(int? slot, int? box, Border? view, bool haptic = true)
	{
		if (slot == _hoverSlot && box == _hoverBox && view == _hoverView)
			return;
		RestoreHover();
		_hoverSlot = slot;
		_hoverBox = box;
		_hoverView = view;
		if (view is not null)
		{
			// Red outline = this target box is full (drop will alert).
			bool full = _pressKind == DragKind.Pokemon && box is { } target
				&& target != _previewBox
				&& CountInBox(target) >= Sav.BoxSlotCount;
			view.Stroke = full ? Ui.Accent : Ui.Blue;
			view.StrokeThickness = 4;
			if (haptic)
				TouchFeedback.Click();
		}
		UpdateDragStatus();
	}

	private void RestoreHover()
	{
		if (_hoverView is null)
			return;
		if (_hoverBox is { } box)
			ApplyCubeStroke(box, _hoverView);
		else
			ApplyPreviewStroke(_hoverView);
	}

	/// <summary>Drag status in the pinned title row while lifted.</summary>
	private void UpdateDragStatus()
	{
		if (!_dragging)
			return;
		_previewTitle.Text = _pressKind switch
		{
			DragKind.Pokemon when _hoverSlot is { } slot && slot != _pressIndex
				=> $"松手与预览位置 {slot + 1} 交换",
			DragKind.Pokemon when _hoverBox is { } box && box != _previewBox
				=> CountInBox(box) >= Sav.BoxSlotCount
					? $"盒子 {box + 1} 已满，松手取消"
					: $"松手移入盒子 {box + 1} 的第一个空位",
			DragKind.Box when _hoverBox is { } box && box != _pressIndex
				=> $"松手交换盒子 {_pressIndex + 1} ↔ 盒子 {box + 1}",
			_ => _pressKind == DragKind.Box
				? "拖到另一个盒子上松手，整盒交换"
				: "拖到下方盒子移入，或拖到预览内交换位置",
		};
	}

	private void EndDrag(bool commit)
	{
		var kind = _pressKind;
		int source = _pressIndex;
		int previewBox = _carriedFromMain?.Box ?? _previewBox;
		bool wasCarriedFromMain = _carriedFromMain is not null;
		_carriedFromMain = null;
		_carried = false;
		int? hoverSlot = _hoverSlot;
		int? hoverBox = _hoverBox;

		_dragging = false;
		_pressed = false;
		_timer?.Cancel();
		// The tap recognizer fires on release; swallow it after a drag
		// so dropping on a cube does not also preview/enter it.
		_suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600);
		if (_floating is not null)
		{
			_overlay.Remove(_floating);
			_floating = null;
		}
		if (_pressView is not null)
			_pressView.Opacity = 1;
		RestoreHover();
		_hoverSlot = null;
		_hoverBox = null;
		_hoverView = null;
		_pressKind = DragKind.None;
		_pressIndex = -1;
		_pressView = null;
		ScrollLock.SetEnabled(_scroll, true);
		UpdatePreviewTitle();

		if (!commit)
		{
			if (wasCarriedFromMain)
				_onCarriedResolved?.Invoke();
			return;
		}

		try
		{
			if (kind == DragKind.Pokemon && hoverSlot is { } slot && slot != source)
			{
				// Within the preview: swap slots (either may be empty).
				SaveSession.SwapSlots(
					new SlotRef(false, previewBox, source),
					new SlotRef(false, previewBox, slot));
				TouchFeedback.Click();
				RefreshPreview();
				RefreshCubesPreservingScroll();
			}
			else if (kind == DragKind.Pokemon && hoverBox is { } targetBox
				&& targetBox != previewBox)
			{
				// Onto another box cube: first empty slot there;
				// a non-null message (e.g. box full) is alerted.
				string? message = Names.MoveBoxSlotToBox(
					Sav, previewBox, source, targetBox);
				if (message is null)
				{
					SaveSession.Edited = true;
					TouchFeedback.Click();
					RefreshPreview();
					RefreshCubesPreservingScroll();
				}
				else
				{
					_ = DisplayAlert("无法移动", message, "好");
				}
			}
			else if (kind == DragKind.Box && hoverBox is { } otherBox
				&& otherBox != source)
			{
				// Cube onto cube: swap the two whole boxes
				// (Names.SwapBoxes is void; failures throw and are
				// alerted by the catch below).
				Names.SwapBoxes(Sav, source, otherBox);
				SaveSession.Edited = true;
				TouchFeedback.Click();
				RefreshPreview();
				RefreshCubesPreservingScroll();
			}
		}
		catch (Exception ex)
		{
			_ = DisplayAlert("移动失败", ex.Message, "好");
			RefreshPreview();
			RefreshCubesPreservingScroll();
		}
		if (wasCarriedFromMain)
			_onCarriedResolved?.Invoke();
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

	public PartyView(Page page)
	{
		_page = page;
		_scroll = new ScrollView { Content = _layout };
		Content = _scroll;
		Refresh();
	}

	public void Refresh()
	{
		_controller?.ClearCarry();
		ScrollLock.SetEnabled(_scroll, true); // never leave a stale drag lock
		var sav = SaveSession.EnsureLoaded();
		_layout.Children.Clear();
		_rowList.Clear();
		_layout.Add(Ui.Label("队伍", 26, bold: true));
		_layout.Add(Ui.Label("双击直接编辑，长按拖动交换位置", 13, color: Ui.Sub));

		if (!sav.HasParty)
		{
			_layout.Add(Ui.Label("这个版本没有队伍（宝可梦都在盒子里）。", 14, color: Ui.Sub));
			return;
		}

		var partyList = new VerticalStackLayout { Spacing = 8 };
		var overlay = new AbsoluteLayout { InputTransparent = true };
		var host = new Grid();
		host.Add(partyList);
		host.Add(overlay);

		_controller = new SlotDragController
		{
			Container = host,
			Overlay = overlay,
			Targets = () => _rowList,
			CanDrag = slot => SaveSession.SafeGetSlot(slot) is not null,
			FloatingSize = Ui.PartySpriteSize,
			FloatingContent = slot => SaveSession.SafeGetSlot(slot) is { } pk
				? BadgeIcons.BadgedSprite(pk, Ui.PartySpriteSize, isParty: true)
				: new BoxView { WidthRequest = Ui.PartySpriteSize, HeightRequest = Ui.PartySpriteSize, Color = Colors.Transparent },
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
				Refresh();
			},
			RestoreVisual = (cell, _) =>
			{
				cell.StrokeThickness = 1;
				cell.Themed(Border.StrokeProperty, Ui.Line);
			},
			OnLift = () => ScrollLock.SetEnabled(_scroll, false),
			OnDragEnd = () => ScrollLock.SetEnabled(_scroll, true),
		};

		for (int i = 0; i < 6; i++)
		{
			var slot = new SlotRef(true, 0, i);
			var pk = i < Math.Clamp(sav.PartyCount, 0, 6) ? SaveSession.SafeGetSlot(slot) : null;
			var row = PartyRow(slot, pk);
			_rowList.Add((slot, row));
			partyList.Add(row);
		}
		_layout.Add(host);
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

	private Border PartyRow(SlotRef slot, PKM? pk)
	{
		if (pk is null)
		{
			var empty = Ui.Label("＋ 空位（从盒子移入）", 15, color: Ui.Sub);
			var card = Ui.CardView(empty);
			_controller?.Attach(card, slot);
			return card;
		}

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
		var partyCard = Ui.CardView(stack);
		_controller?.Attach(partyCard, slot);
		return partyCard;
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

	private void Refresh()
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

		// 保存箱子信息: export every box, or one chosen box, as a zip
		// of single-Pokémon files (one .pk* per occupied slot).
		_layout.Add(Ui.ValueRow("保存箱子信息",
			boxOccupied > 0 ? $"全部盒子 / 选择一个盒子 · 共 {boxOccupied} 只" : "盒子为空",
			async () =>
			{
				if (boxOccupied == 0)
				{
					await _page.DisplayAlert("保存箱子信息", "盒子里没有宝可梦，无可导出。", "好");
					return;
				}
				string choice = await _page.DisplayActionSheet(
					"保存箱子信息", "取消", null, "全部盒子", "选择一个盒子");
				if (choice == "全部盒子")
				{
					await ExportBoxesZipAsync(sav, null);
				}
				else if (choice == "选择一个盒子")
				{
					await _page.Navigation.PushAsync(new BoxOverviewPage(0,
						box => { _ = ExportBoxesZipAsync(sav, box); },
						title: "选择要导出的盒子",
						hintText: "点一个绿色盒子，导出该盒子的全部宝可梦（zip）。"));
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

		// 图鉴完成度
		try
		{
			if (sav.HasPokeDex)
			{
				// Per current game's own dex (regional dex total),
				// not the national MaxSpeciesID / raw SeenCount.
				var (seen, caught, total) = Names.DexCompletion(sav);
				if (total > 0)
				{
					_layout.Add(Ui.ValueRow("图鉴完成度",
						$"见过 {seen} · 捕获 {caught} / {total}",
						async () => await _page.DisplayAlert("图鉴完成度",
							$"见过 {seen}/{total}（{seen * 100.0 / total:F1}%）\n" +
							$"捕获 {caught}/{total}（{caught * 100.0 / total:F1}%）", "好")));
				}
				else
				{
					_layout.Add(Ui.ValueRow("图鉴完成度", "此版本无图鉴数据", () => Task.CompletedTask));
				}
			}
			else
			{
				_layout.Add(Ui.ValueRow("图鉴完成度", "此版本无图鉴数据", () => Task.CompletedTask));
			}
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
	/// 保存箱子信息 implementation (no shared helper existed): zip of
	/// one .pk* file per occupied slot — all boxes when
	/// <paramref name="onlyBox"/> is null, else just that box — shared
	/// via the system share sheet, same as 保存BAK/导出存档.
	/// Entry names are box/slot-prefixed so they never collide.
	/// </summary>
	private async Task ExportBoxesZipAsync(SaveFile sav, int? onlyBox)
	{
		try
		{
			int firstBox = onlyBox ?? 0;
			int lastBox = onlyBox ?? sav.BoxCount - 1;
			string fileName = onlyBox is { } b
				? $"PKHeX-box-{b + 1}.zip"
				: "PKHeX-boxes-all.zip";
			string path = Path.Combine(FileSystem.CacheDirectory, fileName);
			int count = 0;
			using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
			using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
			{
				for (int box = firstBox; box <= lastBox; box++)
				{
					for (int slot = 0; slot < sav.BoxSlotCount; slot++)
					{
						var pk = SaveSession.SafeGetSlot(new SlotRef(false, box, slot));
						if (pk is null)
							continue;
						string entryName =
							$"box{box + 1:00}/slot{slot + 1:00}-{Names.Species(pk.Species)}.{pk.Extension}";
						foreach (var c in Path.GetInvalidFileNameChars())
						{
							if (c != '/')
								entryName = entryName.Replace(c, '_');
						}
						var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
						using var entryStream = entry.Open();
						var bytes = SaveSession.ExportPkBytes(pk);
						await entryStream.WriteAsync(bytes);
						count++;
					}
				}
			}
			if (count == 0)
			{
				await _page.DisplayAlert("保存箱子信息", "所选盒子没有宝可梦，无可导出。", "好");
				return;
			}
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = onlyBox is { } bb ? $"保存盒子 {bb + 1} 信息（{count} 只）" : $"保存全部盒子信息（{count} 只）",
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
	/// <summary>Every badge renders at exactly this size (pt), everywhere.</summary>
	public const double Size = 18;

	private static ImageSource? _alpha;
	private static ImageSource? _dyna;
	private static ImageSource? _shinyStar;
	private static ImageSource? _shinySquare;
	private static readonly ImageSource?[] _gems = new ImageSource?[19];

	public static ImageSource Alpha => _alpha ??= Decode(AlphaBase64);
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

	public static Image BadgeImage(ImageSource source) => new()
	{
		Source = source,
		WidthRequest = Size,
		HeightRequest = Size,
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
	public static void AddBadges(Grid grid, PKM pk, bool isParty = false)
	{
		if (pk.IsShiny)
		{
			var shiny = BadgeImage(Names.IsSquareShiny(pk) ? ShinySquare : ShinyStar);
			shiny.HorizontalOptions = LayoutOptions.Start;
			grid.Add(shiny);
		}
		if (TopRight(pk) is { } badge)
			grid.Add(BadgeImage(badge));
		if (pk.HeldItem > 0)
		{
			var item = Ui.ItemSprite(pk.HeldItem, Size);
			item.HorizontalOptions = LayoutOptions.End;
			item.VerticalOptions = LayoutOptions.End;
			item.InputTransparent = true;
			grid.Add(item);
		}
		AddIllegalBadge(grid, pk, isParty);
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

	private static void AddIllegalBadge(Grid grid, PKM pk, bool isParty)
	{
		if (pk.Species == 0 || pk.IsEgg)
			return;
		var badge = new Border
		{
			Content = new Label
			{
				Text = "⚠",
				FontSize = 11,
				FontAttributes = FontAttributes.Bold,
				TextColor = Colors.White,
				HorizontalTextAlignment = TextAlignment.Center,
				VerticalTextAlignment = TextAlignment.Center,
			},
			BackgroundColor = Color.FromArgb("#E67E00"),
			StrokeThickness = 0,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = Size / 2 },
			WidthRequest = Size,
			HeightRequest = Size,
			Padding = 0,
			HorizontalOptions = LayoutOptions.Start,
			VerticalOptions = LayoutOptions.End,
			InputTransparent = true,
			IsVisible = false,
		};
		grid.Add(badge);

		ulong key = LegalKey(pk, isParty);
		lock (LegalCache)
		{
			if (LegalCache.TryGetValue(key, out bool legal))
			{
				badge.IsVisible = !legal;
				return;
			}
			if (!LegalPending.Add(key))
			{
				// Same PKM already queued: queue a second badge update
				// only (worker re-checks the cache before computing).
				LegalQueue.Enqueue((key, pk.Clone(), isParty, badge));
			}
			else
			{
				LegalQueue.Enqueue((key, pk.Clone(), isParty, badge));
			}
			if (_legalWorkerRunning)
				return;
			_legalWorkerRunning = true;
		}
		_ = Task.Run(LegalWorker);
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
				MainThread.BeginInvokeOnMainThread(() => badge.IsVisible = true);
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
		AddBadges(grid, pk, isParty);
		return grid;
	}

	private const string ShinyStarBase64 = "iVBORw0KGgoAAAANSUhEUgAAADwAAAA8CAYAAAA6/NlyAAACLUlEQVR42u2ZwUtUURTGz5ViRqZARZQWbaJNRBmCGC0icKubQKyVm/6B2hbNJgiiVSiCEOEyt7WdhZtE0dBUsEUQlIIJulCcGcG5rrrzK95Dh/HJPOa7q995c9679+N8czjzxlkDL292EeEz8PhfcGb7tTyzxZpsNZ3gCw1+PgfuB0+qwhKcTktnA7W29gQulS5XW7nfVYUlOD2WfhSoUrkWed3sjSoswQlb2pt1I7yKKWIBOe3V8cLlkP8QHTgfuFzmFi9CiuNsYh9x7x6uH8rSzbJcQpYeRDiMzUaRU7VfNnsL9r4RuFg8ebNMBmrcdwwn68j6IkurS9e3roBvxuSMogNnIru02WswO/8u7n0e2aXNDsAVWVqWrm/dB9+JGkic2RaGhBLyPyD/KFzN5aaqZj14FZ7j/YQqLMEJDB7erAvhGrgT/AQbvz/FMy/hjccyhooHsPQvVViCk+nS+Rgbc72EXQuw98+Y71v4G8UXi3P4aE8VluA6urQ360DYA34KHqpx7x/gt+BPONyGKizBNVram40gvg3uBd8Ft53j+b6CV8HvYPtFVViC/x08VhBvgZdieADcd0bn+A2eARfAO+BNVViCE/h56M0eIxwDd5zi9omoOdyZbavCEtwYbzyGEU7HpH3GxkOqsAQ3sKX/s/d8zHByDxvPqsISnMwsncTiDHwdvKIKS3A6Lc2fk/PozPuqsASn09J8I7GoCktw+i39B/xNFZbg81vH2RRzk6hwx0MAAAAASUVORK5CYII=";
	private const string ShinySquareBase64 = "iVBORw0KGgoAAAANSUhEUgAAADwAAAA8CAYAAAA6/NlyAAACQElEQVR42u2YMUhVURjHvxtKoQklkTi0RItEKYIYDSG46hJIOYiLq6BOgqGLGqQ4RE8heIq4WGutDi1FklJqUEMQaKIFOfQMUV+3yXN+hhd82JV3ef8z/b77vnfO+fP97+E7N7A8HqFZMcIecOoAArNMLnOesQIbBSe4KM/3F4DrwU9VYQlOpqXPeXMH1f74DsuQs6UKS3ByLH3fUW/vVccjI/75/v4jVViCY7Z0aFaB8Aq6iHfIuYicUkclJXcdt7UNOB4a8tnZ7AM3Tyrln29vP8Ocv8C7snShjCAmSzchbMFi7cih/W446uqqcjw2hp1GbLWvz/Pw8Gf88gn8WpbWKX2yUQm+HpHTDj7raHzcn9IbGw8dz8z4k7+z0/fPk5Pw9KHX5Df4jywtS59s3AHXHNWQBGabyNnxLcLulMufnc36l6Ry2nE6Pejm2dubUIUlOIbGIzS7jPAj+BK4AwunjzHneYQfwA2YZ1UVluB4TumBCBtz9MOuc7Dl14j3LYP8txFXP1VYgnM9pUOzcoTV4G5wc45rfwGPgl9gc99UYQnO0dKh2T3EN8G14FvgC6e4v0XwCvgxbL+gCkvw4cZjGTGvbO8juBFc95/2sQZ+BZ4D/wSvq8ISHMP1MDRrRfgEXH6Mv08c1YcHZj9UYQnOjy8eLQifR6S9xMLNqrAE57Gl/7H3fERzchsLv1GFJTieXjqOwR74GnhZFZbgZFqa18l5nMwZVViCk2lpfpFYUIUlOPmW/g5eUoUl+PTGX6R9cbe3EiuKAAAAAElFTkSuQmCC";
	private const string AlphaBase64 = "iVBORw0KGgoAAAANSUhEUgAAADwAAAA8CAYAAAA6/NlyAAAEm0lEQVR42u2aS2hTWRjH7yMPk9TWph3UEcEWwYL4SkdXhQ50IxXqZhY2VMRS3YhutC7UbV2YFhniRlHcqBVcRRxXFqqOMGOd+tqICMFi+jKm1bR53dwcV+d/vsCJNdQy4D139U/uuSffOed3v/s/342urfDBGFvPdSEeHyXfo423ufl3rnVdn1rJeAzNYYfjBuxa6R/Ix+NPuJ4+d66J6xJBev3AwBNySbNaYTXgFUaaMbaWfOwgGfWWrL2dyQxznejvFxin09L+ZwcHm2TXmn5/d4V4wuTjCIlnRq2wQvo7DiuR+Ivr5PBwK/DL5YC34fWOIxtHIgfQ5v17Mbs+n7R/2mYmGj1A0P0bOp8PoU0k0st1fXf3f6Sr39QKK6S/IzOnbt/eyfXi3bsCv2IRaPm3bTvEdebRI7QxK2BcNut+P3T28WPo+a1b/8T3r1+bXC/cu4c27o0bd8pirpSxFdI/+6FXOlGyrDNcT/b3DyBjx+MCe11+ueEid4quV7ufFDEUi/KgSRt3EzyL9mskchYxuN3n1QqrLE3NwPz8Pq6Ls7PihGmK2SKaolg1xmW86kveGsy2xdckthKJWdM0hbRCmjHm4To9MrKDoCJmKBBYEsUf9wyR96mTW6lIYsu+fLlDNhZd1wsKaadm6V3ww8+fg13dEPPCCgWBlsfzvwRNYyiR2BZIzDUdHbvIJf8qpB2JtJ3N/oHsNzEhECJbvFXbt0MXnj0TeLvdS3rsqpM09dUEY+/u3dC5V69ExiaVEzoWhbRjkS4mkyjKWYmENBMGjx5NIZNv2lTH9dzNm3ADJjUnRpVzWiqJeBYXoevCYRjo1Xv3fub6w7FjQWA8OSmQJmNRXtqxSGdfvGhBps3lxKyQIpvB2D9c1/f0DBPsr8MA3LnjkiGqueS7UUYqGzQz1x48iBMN4fBh3G4zM92kfadI2TnpWBTSzvXSmYyLbK9EkcOyhNmYmNjDtWfdun2k/TuuAy0tKF5/ikZ/Qdb98kVgTH7WrEOy1xqOH//ItT8U6iJbPNxK6adPL+ICEht9yc7IWBTSjkVar60VfNg2zDEtmi0+eNAIhCzrErk8Ar8dCl2GbmtDrTgdi+kypH1tbYxgfJmcmiJeGr/1cWiokcQpkCZao2NRSDvoKNvH2ZnMINfJaPQkjMToqHQb6N68GdqzYQOwtFMp9Ft480aTVU7K7bMwJ94W4ReMhgZGfDL6tN6+FTGTLO1rb4dee+LEEJ4Cfv8phbQjkS7DzLYvwDxcvQq80/fvG7KHflkNmaBreL3yNmVmmlQ28nnpVrH82SIeLjWdnWjU2NcHjA3TPK1WWCGtVSKO7UfGfvjwBlC/cqUG9NHXMWQ7uawX4tms6GbNGuG3jxxZQPWjvb2H+O2YWmGFtFYtceIv/db0NBBKXbuGYnFubEyT+fBKFQ+N/peDvBlctQc7US3Y2ztGtqX7CcZTaoXVgJeB9DdQR5EtMz4O0/I5FhPbyVRKXvEIBsWurqsricpJa+tpgu51tcJqwFVWPJZ1bxDkGGPo1wgEgGVpbq5GhrRRXw8j4duy5cKPxlgh7aTjK7TLwGpaf60SAAAAAElFTkSuQmCC";
	private const string DynaBase64 = "iVBORw0KGgoAAAANSUhEUgAAADwAAAA8CAYAAAA6/NlyAAADTUlEQVR42u1aXUhUQRTeXXfdxR9WrVxdjchEAyVTM/8qC8vIlJBeIjIli7IQokjQTNDMBwntwcqIgiR6VCILy4cCxdUSWVyShNTSTHMtWzF1dfX29p0JrtBiWuH5nr5z78yZGc43Z8/MXoWCwWAwGAwGY4WgXOyFVPNwLYzW1h3gXV3N6Gxu+erMYFKTyRWGSkWTSI6ddcpPROIaGBERO8ETElrg88yxMbm+qtUWYRVLWk5CGZkkm+7ufHoh9YGnpRXDaWWpTdZPeNxRGpmGVlpMj2Tb5xXoYTQ2lgrbIQg8LKwCfupqmznCLGknIeXkesOoa3gA7nCkgRv9izBAT2c5+ho21stKeqQvA21CogrxYni4DFyjbgA/fCgLfe9Wj3OEecFLkPSiUg+Jvgejv/cEuF5vBrfbN8h21mo/gttsW8E3Bd/HRN915HCEecErKOlf5B2dVA3D3HkOfH7BIdvBRaUGj9yGvsqOl3kcYV7wvyBpSfKAsSWxEtzSeUp26IioO7QFWi5QbaKc4gjzgv9W4eHm6yUc30zgXvoqKjB0aUItPU/FxvgrKlS809HkvXkv/CsUGmHScxxhXrA81EuSsbsvHRVn7I1UYMxtpufTlIH3pWSCT0/phGPgNSo8gq7Dv9X6BDK2DaVzhHnBy3HjERBKMh4ZeU4yno8RWlEW1bgiuyoCAreDu2o0QqVCl3JW6yUh29cJNyo2IcM/FqTezxHmBTuZpaX8EpLxrduCjB2CjIW6V6lyE248ruLxB8ubRbZJEgxPzw5wf38J/HU7FTAenkdobqUH4L+ieJwjzFn6dyRtCH4KY3Q4VciuQk27QFnXa91n8LO5kRisvHBU1v+kg4qQlNTT4O2mG0IxQ7clShfair5+z/D4S+9BjjBLejEZB4bS3yifBo9TIaElael0k6TohWE6BmovY4BvA/VOFTbGEKq3bd8LKDRqP3D7jCf47AzJO2B9LcYd6sniCK96SUsxe87DGBy4Au7mXgNuMLwAj4t9C0dVZWPLOVHpYjF9c2JqC6NfjdH94BMTJ8GNxhLMzdxykyW9aiQthcdTxvPxSQbfFd+ERmVFP/6HxUjZ2fRZlKV/Nx1FdW0saQaDwWAwGAzGH8ZPUEXxuFurk4wAAAAASUVORK5CYII=";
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
/// While dragging, a floating sprite follows the finger, the hovered
/// target slot is highlighted, and haptics fire on lift, on every
/// hover-target change, and on drop. Cell bounds and pointer positions
/// are both in Container coordinates (the grid/list sits at its origin).
/// </summary>
internal sealed class SlotDragController
{
	public required View Container { get; init; }
	public required AbsoluteLayout Overlay { get; init; }
	public required Func<IReadOnlyList<(SlotRef Slot, Border Cell)>> Targets { get; init; }
	public required Func<SlotRef, bool> CanDrag { get; init; }
	public required Func<SlotRef, View> FloatingContent { get; init; }
	public required Action<SlotRef> OnTap { get; init; }
	public required Action<SlotRef> OnDoubleTap { get; init; }
	public required Action<SlotRef, SlotRef> OnSwap { get; init; }
	public required Action<Border, SlotRef> RestoreVisual { get; init; }
	public Action? OnLift { get; init; }
	public Action? OnDragEnd { get; init; }
	/// <summary>
	/// Cross-box drag: called with -1/+1 when the finger dwells at the
	/// left/right edge (or over the ‹ / › header area above the grid)
	/// during a drag. Return true if the visible box switched; the
	/// drag (source slot, floating sprite) continues into the new box
	/// and the drop swaps source &lt;-&gt; target across boxes.
	/// </summary>
	public Func<int, bool>? OnEdgeHover { get; init; }
	/// <summary>
	/// Called on drop when the box switched mid-drag but the finger
	/// is over no slot (title/edge zone): the owner puts the Pokémon
	/// into the now-visible box (e.g. first empty slot).
	/// </summary>
	public Action<SlotRef>? OnDropNoTarget { get; init; }
	/// <summary>Floating sprite size; must match FloatingContent's size.</summary>
	public double FloatingSize { get; init; } = 64;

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
	private bool _carried;
	private SlotRef? _hover;
	private View? _floating;
	private CancellationTokenSource? _timer;
	private DateTime _suppressTapUntil = DateTime.MinValue;
	private int _edgeDirection;
	private readonly List<View> _dragHintViews = [];
	private BoxView? _leftEdgeHint;
	private BoxView? _rightEdgeHint;
	private Label? _dragHintLabel;
	private bool _switchedBoxDuringDrag;
	private DateTime _edgeSince = DateTime.MinValue;
	private DateTime _lastEdgeSwitch = DateTime.MinValue;
	private CancellationTokenSource? _edgeTimer;

	/// <summary>True while dragging and briefly after drop (ignore taps/clicks).</summary>
	public bool SuppressActions => _dragging || DateTime.UtcNow < _suppressTapUntil;

	/// <summary>
	/// Carry mode: long-press lifts the Pokémon into a floating
	/// overlay on the main screen and it STAYS floating after the
	/// finger lifts (pinned top-center). Tap a target slot to drop
	/// /swap, tap the source slot to cancel, or (box page) tap the
	/// box title to carry it into the HOME overview. Dragging and
	/// releasing over a target still drops immediately.
	/// </summary>
	public SlotRef? CarriedSlot => _carried ? _pressSlot : null;

	public void ClearCarry()
	{
		if (_carried)
			EndDrag(commit: false);
	}

	public void Attach(Border cell, SlotRef slot)
	{
		var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
		tap.Tapped += (_, _) =>
		{
			if (_carried && DateTime.UtcNow >= _suppressTapUntil)
			{
				if (slot == _pressSlot)
					EndDrag(commit: false); // tap source = cancel carry
				else
				{
					_hover = slot;
					EndDrag(commit: true); // tap target = drop/swap
				}
				return;
			}
			if (!SuppressActions)
				OnTap(slot);
		};
		cell.GestureRecognizers.Add(tap);

		var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
		doubleTap.Tapped += (_, _) =>
		{
			if (!SuppressActions)
				OnDoubleTap(slot);
		};
		cell.GestureRecognizers.Add(doubleTap);

		var pointer = new PointerGestureRecognizer();
		pointer.PointerPressed += (_, e) => OnPressed(cell, slot, e);
		pointer.PointerMoved += (_, e) => OnPointerMoved(slot, e);
		pointer.PointerReleased += (_, _) => OnReleased(slot);
		cell.GestureRecognizers.Add(pointer);

		var pan = new PanGestureRecognizer();
		pan.PanUpdated += (_, e) => OnPan(slot, e);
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
		if (_carried || _pressSlot != slot || !_pressed)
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
		// e.g. holding over the pinned title area).
		PositionFloating();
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
		// Lifted but released without moving: pan never ran.
		// Stay floating in carry mode instead of cancelling.
		if (_dragging && !_panRunning && !_carried)
			FinishRelease();
	}

	private void FinishRelease()
	{
		double dx = _currentPoint.X - _pressPoint.X;
		double dy = _currentPoint.Y - _pressPoint.Y;
		bool moved = Math.Sqrt(dx * dx + dy * dy) > 24;
		if (moved && _hover is { } hover && hover != _pressSlot)
			EndDrag(commit: true);
		else if (moved && _switchedBoxDuringDrag && _hover is null)
			EndDrag(commit: true); // drop into switched-to box
		else
			EnterCarry();
	}

	private void EnterCarry()
	{
		_carried = true;
		_pressed = false;
		_edgeTimer?.Cancel();
		HideCrossBoxHint();
		_suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600);
		OnDragEnd?.Invoke(); // unlock scrolling while carried
		if (Container.Width > 0)
			_currentPoint = new Point(Container.Width / 2, 124);
		PositionFloating();
		TouchFeedback.Click();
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
				if (_dragging && !_carried)
					FinishRelease();
				break;
			case GestureStatus.Canceled:
				_panRunning = false;
				if (_dragging && !_carried)
					EnterCarry();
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
		PositionFloating();
		UpdateHover();
	}

	private void Lift(SlotRef slot)
	{
		_dragging = true;
		_switchedBoxDuringDrag = false;
		_hover = slot;
		TouchFeedback.Lift();
		OnLift?.Invoke();
		if (_pressCell is not null)
			_pressCell.Opacity = 0.35;
		if (OnEdgeHover is not null)
			ShowCrossBoxHint();
		_floating = FloatingContent(slot);
		_floating.Opacity = 0.9;
		_floating.InputTransparent = true;
		Overlay.Add(_floating);
		PositionFloating();
		HighlightHover();
		StartEdgeWatcher();
	}

	/// <summary>
	/// Polls the finger position while dragging (holding still at an
	/// edge produces no pan updates, so a timer is required): dwell
	/// ~350ms in an edge/title zone switches box, then a short
	/// cooldown before the next switch so holding at the edge walks
	/// box by box.
	/// </summary>
	private void StartEdgeWatcher()
	{
		if (OnEdgeHover is null)
			return;
		_edgeTimer?.Cancel();
		var cts = new CancellationTokenSource();
		_edgeTimer = cts;
		_edgeDirection = 0;
		_ = EdgeWatcherAsync(cts.Token);
	}

	private async Task EdgeWatcherAsync(CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			try { await Task.Delay(80, token); }
			catch (TaskCanceledException) { return; }
			MainThread.BeginInvokeOnMainThread(() =>
			{
				if (token.IsCancellationRequested || !_dragging || OnEdgeHover is null)
					return;
				int direction = EdgeDirection(_currentPoint);
				UpdateEdgeHint(direction, _currentPoint);
				var now = DateTime.UtcNow;
				if (direction == 0)
				{
					_edgeDirection = 0;
					return;
				}
				if (direction != _edgeDirection)
				{
					_edgeDirection = direction;
					_edgeSince = now;
					return;
				}
				if (now - _edgeSince < TimeSpan.FromMilliseconds(350)
					|| now - _lastEdgeSwitch < TimeSpan.FromMilliseconds(500))
					return;
				_edgeSince = now; // next switch needs a fresh dwell
				if (OnEdgeHover(direction))
				{
					_lastEdgeSwitch = now;
					_switchedBoxDuringDrag = true;
					if (_dragHintLabel is not null)
						_dragHintLabel.Text = "已切换盒子，拖到目标位置松手";
					_hover = null; // old cells are gone
					TouchFeedback.Click(); // haptic on box switch
					PositionFloating();
					UpdateHover(); // re-hit-test against the new box
				}
			});
		}
	}

	/// <summary>-1 = prev-box zone, +1 = next-box zone, 0 = neither.</summary>
	private int EdgeDirection(Point point)
	{
		double width = Container.Width;
		if (width <= 0)
			return 0;
		// Left/right edges of the grid (prev/next), any height.
		// Wide 56pt zones so they are easy to hit and hold.
		const double edge = 56;
		if (point.X <= edge)
			return -1;
		if (point.X >= width - edge)
			return 1;
		// Up over the pinned box-title area (‹ left, title center,
		// › right): left half = previous box, right half = next box.
		// Y is relative to the grid, so Y < 10 (at/above the grid's
		// top edge, toward the title row) already counts — no need
		// to push far up over the title itself.
		if (point.Y < 130)
			return point.X < width / 2 ? -1 : 1;
		return 0;
	}

	/// <summary>
	/// Visible cross-box drag hint while lifted (main box page only,
	/// i.e. whenever OnEdgeHover is set): translucent 56pt edge zones
	/// matching EdgeDirection, a top strip, and an instruction pill.
	/// The edge zone the finger is dwelling in brightens.
	/// </summary>
	private void ShowCrossBoxHint()
	{
		HideCrossBoxHint();
		double width = Container.Width;
		double height = Container.Height;
		if (width <= 0 || height <= 0)
			return;
		var zone = Color.FromArgb("#26007AFF");
		_leftEdgeHint = new BoxView { Color = zone, InputTransparent = true };
		AbsoluteLayout.SetLayoutBounds(_leftEdgeHint, new Rect(0, 0, 56, height));
		_rightEdgeHint = new BoxView { Color = zone, InputTransparent = true };
		AbsoluteLayout.SetLayoutBounds(_rightEdgeHint, new Rect(width - 56, 0, 56, height));
		var topStrip = new BoxView { Color = zone, InputTransparent = true };
		AbsoluteLayout.SetLayoutBounds(topStrip, new Rect(0, 0, width, 130));

		_dragHintLabel = new Label
		{
			Text = "◀ 拖到左右边缘或上方停留，切换盒子 ▶",
			FontSize = 13,
			FontAttributes = FontAttributes.Bold,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.TailTruncation,
			InputTransparent = true,
		};
		var pill = new Border
		{
			Content = _dragHintLabel,
			Padding = new Thickness(12, 6),
			BackgroundColor = Color.FromArgb("#CC181E2C"),
			Stroke = Colors.Transparent,
			StrokeThickness = 0,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 },
			InputTransparent = true,
		};
		double pillWidth = Math.Min(width - 16, 360);
		AbsoluteLayout.SetLayoutBounds(pill,
			new Rect((width - pillWidth) / 2, 6, pillWidth, 34));

		foreach (var view in new View[] { _leftEdgeHint, _rightEdgeHint, topStrip, pill })
		{
			_dragHintViews.Add(view);
			Overlay.Add(view);
		}
	}

	private void UpdateEdgeHint(int direction, Point point)
	{
		// Brighten only the edge strip the finger is actually in
		// (a top-zone dwell also has a direction, but no strip).
		var active = Color.FromArgb("#59007AFF");
		var inactive = Color.FromArgb("#26007AFF");
		if (_leftEdgeHint is not null)
			_leftEdgeHint.Color = direction < 0 && point.X <= 56 ? active : inactive;
		if (_rightEdgeHint is not null)
			_rightEdgeHint.Color = direction > 0 && point.X >= Container.Width - 56
				? active : inactive;
	}

	private void HideCrossBoxHint()
	{
		foreach (var view in _dragHintViews)
			Overlay.Remove(view);
		_dragHintViews.Clear();
		_leftEdgeHint = null;
		_rightEdgeHint = null;
		_dragHintLabel = null;
	}

	private void PositionFloating()
	{
		if (_floating is null)
			return;
		AbsoluteLayout.SetLayoutBounds(_floating, new Rect(
			_currentPoint.X - FloatingSize / 2,
			_currentPoint.Y - FloatingSize / 2,
			FloatingSize, FloatingSize));
	}

	/// <summary>
	/// Cell bounds in Container coordinates (walk parents, subtract
	/// ScrollView offsets). Container may be the whole main screen
	/// while cells live inside the scrolled grid — using raw cell
	/// X/Y there was the drag disorder (floating/hover offset from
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
		var targets = Targets()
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
			cell.Stroke = Ui.Accent;
			cell.StrokeThickness = 3;
		}
	}

	private void RestoreHover()
	{
		if (_hover is { } hover && FindCell(hover) is { } cell)
			RestoreVisual(cell, hover);
	}

	private void EndDrag(bool commit)
	{
		_edgeTimer?.Cancel();
		_edgeDirection = 0;
		var source = _pressSlot;
		var hover = _hover;
		_dragging = false;
		_carried = false;
		_pressed = false;
		_timer?.Cancel();
		// The tap recognizer fires on release; swallow it after a drag.
		_suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600);
		if (_floating is not null)
		{
			Overlay.Remove(_floating);
			_floating = null;
		}
		HideCrossBoxHint();
		if (_pressCell is not null)
		{
			_pressCell.Opacity = 1;
			if (source is { } s)
				RestoreVisual(_pressCell, s);
		}
		if (hover is { } h && h != source && FindCell(h) is { } hoverCell)
			RestoreVisual(hoverCell, h);
		bool switchedBox = _switchedBoxDuringDrag;
		_switchedBoxDuringDrag = false;
		_hover = null;
		_pressSlot = null;
		_pressCell = null;
		OnDragEnd?.Invoke();
		if (commit && source is { } from && hover is { } to && from != to)
		{
			TouchFeedback.Click(); // haptic on drop
			OnSwap(from, to);
		}
		else if (commit && switchedBox && hover is null
			&& source is { } dropped && OnDropNoTarget is not null)
		{
			// Released over the title/edge after switching boxes:
			// drop into the now-visible box instead of cancelling.
			TouchFeedback.Click();
			OnDropNoTarget(dropped);
		}
	}
}
