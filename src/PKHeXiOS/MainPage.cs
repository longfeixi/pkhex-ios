using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>
/// App shell with bottom navigation （盒子/队伍/数据库/背包/设置）.
/// No sidebar, no 训练家 bottom tab (trainer info lives in 设置）.
/// </summary>
public sealed class MainPage : ContentPage
{
	private readonly ContentView _content = new();
	private readonly Grid _navBar = new() { ColumnSpacing = 0, Padding = new Thickness(0, 4, 0, 18), HeightRequest = 64 };
	private int _tab;
	private BoxesView? _boxView;
	private PartyView? _partyView;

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
				2 => new DatabaseView(this),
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

/// <summary>盒子： import/export, box selector, 6x5 sprite grid, detail card.</summary>
public sealed class BoxesView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private int _box;
	private SlotRef? _selected;
	private SlotRef? _moveSource;

	public BoxesView(Page page)
	{
		_page = page;
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	public void Refresh()
	{
		var sav = SaveSession.EnsureLoaded();
		_layout.Children.Clear();
		if (sav.BoxCount <= 0 || sav.BoxSlotCount <= 0)
		{
			_layout.Add(Ui.Label("当前存档没有盒子数据。", 15, color: Ui.Sub));
			return;
		}
		_box = Math.Clamp(_box, 0, sav.BoxCount - 1);
		if (_selected is { } sel && (sel.Box >= sav.BoxCount || sel.Slot >= sav.BoxSlotCount))
			_selected = null;

		// Header
		var header = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		header.Add(Ui.Label("PKHeX iOS", 26, bold: true), 0, 0);
		var import = Ui.Button("导入存档", primary: true, small: true);
		import.Clicked += async (_, _) =>
		{
			await Flows.ImportSaveAsync(_page);
			_selected = null;
			_moveSource = null;
			Refresh();
		};
		var export = Ui.Button("导出存档", small: true);
		export.Clicked += async (_, _) => await Flows.ExportSaveAsync(_page);
		header.Add(import, 1, 0);
		header.Add(export, 2, 0);
		_layout.Add(header);

		var templateNote = SaveSession.IsTemplate ? "（空白模板）" : "";
		_layout.Add(Ui.Label(
			$"{Names.VersionName(sav.Version)}{templateNote} · 训练家 {sav.OT} · TID {sav.DisplayTID}" +
			(SaveSession.Edited ? " · 有未导出修改" : ""), 13, color: Ui.Sub));

		// Box selector + add
		var selector = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		selector.Add(Ui.Label("盒子", 20, bold: true), 0, 0);
		var prev = Ui.Button("‹", small: true);
		prev.Clicked += (_, _) =>
		{
			_box = (_box - 1 + sav.BoxCount) % sav.BoxCount;
			_selected = null;
			Refresh();
		};
		var boxLabel = Ui.Button($"盒子 {_box + 1} / {sav.BoxCount}", small: true);
		boxLabel.Clicked += async (_, _) =>
		{
			var items = Enumerable.Range(0, sav.BoxCount)
				.Select(i => new PickerItem(i, $"盒子 {i + 1}"))
				.ToList();
			await _page.Navigation.PushAsync(new PickerPage("选择盒子", items, item =>
			{
				_box = item.Id;
				_selected = null;
				Refresh();
				return Task.CompletedTask;
			}));
		};
		var next = Ui.Button("›", small: true);
		next.Clicked += (_, _) =>
		{
			_box = (_box + 1) % sav.BoxCount;
			_selected = null;
			Refresh();
		};
		var selectorButtons = new HorizontalStackLayout { Spacing = 6 };
		selectorButtons.Add(prev);
		selectorButtons.Add(boxLabel);
		selectorButtons.Add(next);
		selector.Add(selectorButtons, 1, 0);
		var add = Ui.Button("＋ 新增", primary: true, small: true);
		add.Clicked += async (_, _) => await Flows.AddPokemonAsync(_page);
		selector.Add(add, 2, 0);
		_layout.Add(selector);

		if (_moveSource is not null)
		{
			var hint = Ui.Label($"移动模式：点目标位置与{_moveSource.Describe()}交换，点原位置取消。", 13);
			hint.TextColor = Ui.Blue;
			hint.LineBreakMode = LineBreakMode.WordWrap;
			_layout.Add(hint);
		}

		// 6-column sprite grid
		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		int rows = (int)Math.Ceiling(sav.BoxSlotCount / (double)columns);
		var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
		for (int c = 0; c < columns; c++)
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int r = 0; r < rows; r++)
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			var slotRef = new SlotRef(false, _box, slot);
			var pk = SaveSession.SafeGetSlot(slotRef);
			var cell = Cell(slotRef, pk);
			grid.Add(cell, slot % columns, slot / columns);
		}
		_layout.Add(grid);

		// Detail card
		if (_selected is { } selected && SaveSession.SafeGetSlot(selected) is { } selectedPk)
			_layout.Add(DetailCard(selected, selectedPk));
		else
			_layout.Add(Ui.Label("点一只宝可梦查看，点空格新增。", 13, color: Ui.Sub));
	}

	private Border Cell(SlotRef slotRef, PKM? pk)
	{
		var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(2) };
		if (pk is null)
		{
			var plus = Ui.Label("+", 24, color: Ui.Sub);
			plus.HorizontalTextAlignment = TextAlignment.Center;
			plus.HeightRequest = 62;
			plus.VerticalTextAlignment = TextAlignment.Center;
			stack.Add(plus);
		}
		else
		{
			var sprite = Ui.PokemonSprite(pk.Species, pk.IsShiny, 52);
			sprite.HorizontalOptions = LayoutOptions.Center;
			stack.Add(sprite);
			var bottom = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			};
			bottom.Add(Ui.Label(pk.IsEgg ? "蛋" : $"Lv.{pk.CurrentLevel}", 11, color: Ui.Sub), 0, 0);
			if (pk.IsShiny)
			{
				var star = Ui.Label("★", 12);
				star.TextColor = Ui.Gold;
				bottom.Add(star, 1, 0);
			}
			stack.Add(bottom);
		}

		var cell = new Border
		{
			Content = stack,
			StrokeThickness = _selected == slotRef ? 2.5 : 1,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
			Padding = 2,
			HeightRequest = 84,
		};
		cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card);
		if (_selected == slotRef)
			cell.Stroke = Ui.Blue;
		else
			cell.Themed(Border.StrokeProperty, Ui.Line);

		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await OnCellTapped(slotRef);
		cell.GestureRecognizers.Add(tap);
		return cell;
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
			await Flows.AddPokemonAsync(_page, slotRef);
			return;
		}
		_selected = slotRef;
		Ui.Haptic();
		Refresh();
	}

	private Border DetailCard(SlotRef slot, PKM pk)
	{
		var row = new HorizontalStackLayout { Spacing = 12 };
		row.Add(Ui.PokemonSprite(pk.Species, pk.IsShiny, 64));
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label($"{Names.Species(pk.Species)}{(pk.IsShiny ? " ★闪光" : "")}", 19, bold: true));
		texts.Add(Ui.Label($"Lv.{pk.CurrentLevel} · {Names.NatureName((int)pk.Nature)} · {Names.Ability(pk.Ability)}", 13, color: Ui.Sub));
		row.Add(texts);

		var buttons = new HorizontalStackLayout { Spacing = 8 };
		void AddButton(string label, bool primary, Func<Task> action)
		{
			var button = Ui.Button(label, primary, small: true);
			button.HorizontalOptions = LayoutOptions.FillAndExpand;
			button.Clicked += async (_, _) => await action();
			buttons.Add(button);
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

		var stack = new VerticalStackLayout { Spacing = 10 };
		stack.Add(row);
		stack.Add(buttons);
		return Ui.CardView(stack);
	}
}

/// <summary>队伍： party list with edit / write-to-box / move / delete.</summary>
public sealed class PartyView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();

	public PartyView(Page page)
	{
		_page = page;
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	public void Refresh()
	{
		var sav = SaveSession.EnsureLoaded();
		_layout.Children.Clear();
		_layout.Add(Ui.Label("队伍", 26, bold: true));
		_layout.Add(Ui.Label("点一只查看或编辑", 13, color: Ui.Sub));

		if (!sav.HasParty)
		{
			_layout.Add(Ui.Label("这个版本没有队伍（宝可梦都在盒子里）。", 14, color: Ui.Sub));
			return;
		}

		for (int i = 0; i < 6; i++)
		{
			var slot = new SlotRef(true, 0, i);
			var pk = i < Math.Clamp(sav.PartyCount, 0, 6) ? SaveSession.SafeGetSlot(slot) : null;
			_layout.Add(PartyRow(slot, pk));
		}
	}

	private Border PartyRow(SlotRef slot, PKM? pk)
	{
		if (pk is null)
		{
			var empty = Ui.Label("＋ 空位（从盒子移入）", 15, color: Ui.Sub);
			var card = Ui.CardView(empty);
			var tap = new TapGestureRecognizer();
			tap.Tapped += async (_, _) => await PickBoxSlotAsync(slot, swap: false);
			card.GestureRecognizers.Add(tap);
			return card;
		}

		var row = new HorizontalStackLayout { Spacing = 12 };
		row.Add(Ui.PokemonSprite(pk.Species, pk.IsShiny, 60));
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label($"{Names.Species(pk.Species)}{(pk.IsShiny ? " ★" : "")}", 17, bold: true));
		texts.Add(Ui.Label($"Lv.{pk.CurrentLevel} · {Names.Ability(pk.Ability)}", 13, color: Ui.Sub));
		row.Add(texts);
		row.Add(new Microsoft.Maui.Controls.BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand });
		var chevron = Ui.Label("›", 22, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		row.Add(chevron);

		var stack = new VerticalStackLayout { Spacing = 8 };
		stack.Add(row);
		var buttons = new HorizontalStackLayout { Spacing = 8 };
		void AddButton(string label, bool primary, Func<Task> action)
		{
			var button = Ui.Button(label, primary, small: true);
			button.HorizontalOptions = LayoutOptions.FillAndExpand;
			button.Clicked += async (_, _) => await action();
			buttons.Add(button);
		}
		AddButton("编辑", true, async () => await Flows.EditSlotAsync(_page, slot));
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
			bool confirm = await _page.DisplayAlert("删除宝可梦",
				$"删除队伍里的{Names.Species(pk.Species)}？", "删除", "取消");
			if (!confirm)
				return;
			SaveSession.DeleteSlot(slot);
			Refresh();
		});
		stack.Add(buttons);
		return Ui.CardView(stack);
	}

	private async Task PickBoxSlotAsync(SlotRef partySlot, bool swap)
	{
		var sav = SaveSession.EnsureLoaded();
		var items = new List<PickerItem>();
		for (int box = 0; box < sav.BoxCount; box++)
		{
			for (int slot = 0; slot < sav.BoxSlotCount; slot++)
			{
				var pk = SaveSession.SafeGetSlot(new SlotRef(false, box, slot));
				if (pk is null && swap)
					continue;
				items.Add(new PickerItem(box * 100 + slot,
					pk is null ? "（空位）" : Names.Species(pk.Species),
					$"盒子 {box + 1} · 位置 {slot + 1}{(pk is null ? "" : $" · Lv.{pk.CurrentLevel}")}",
					Species: pk?.Species ?? 0, Shiny: pk?.IsShiny ?? false));
				if (items.Count >= 400)
					break;
			}
			if (items.Count >= 400)
				break;
		}
		await _page.Navigation.PushAsync(new PickerPage(swap ? "选择盒子宝可梦交换" : "选择盒子宝可梦移入", items, item =>
		{
			var boxSlot = new SlotRef(false, item.Id / 100, item.Id % 100);
			try { SaveSession.SwapSlots(partySlot, boxSlot); }
			catch { /* party compaction edge cases */ }
			Refresh();
			return Task.CompletedTask;
		}));
	}
}

/// <summary>设置： template version switching, defaults, trainer info, appearance.</summary>
public sealed class SettingsView : ContentView
{
	private readonly Page _page;
	private readonly Action _onSaveChanged;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();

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

		_layout.Add(Ui.Label("PKHeX iOS v0.2.1 · 基于 PKHeX.Core（GPL-3.0）\n导入时自动在 App 内备份原始存档。修改前请自行备份。", 12, color: Ui.Sub));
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
