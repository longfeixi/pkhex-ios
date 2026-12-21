using Microsoft.Maui.ApplicationModel.DataTransfer;
using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Shared flows: import/export save, editor opening, add Pokémon.</summary>
public static class Flows
{
	public static async Task ImportSaveAsync(Page page)
	{
		try
		{
			var result = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "选择存档文件",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					{ DevicePlatform.iOS, new[] { "public.data" } },
				}),
			});
			if (result is null)
				return;
			using var stream = await result.OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			var data = ms.ToArray();

			// Single .pk file? Offer to place it in the box instead.
			var pk = SaveSession.ImportPk(data);
			if (pk is not null && pk.Species != 0 && data.Length < 4096)
			{
				bool place = await page.DisplayAlert("单只宝可梦文件",
					$"检测到 {Names.Species(pk.Species)} 的单只文件，选择写入位置吗？", "选择位置", "取消");
				if (place)
				{
					await page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async slot =>
					{
						SaveSession.SetSlot(slot, pk);
						await page.DisplayAlert("已写入", $"{Names.Species(pk.Species)} 已写入{slot.Describe()}。", "好");
					}));
				}
				return;
			}

			var error = SaveSession.Load(data, result.FileName);
			if (error is not null)
				await page.DisplayAlert("无法加载存档", error, "好");
			else
				await page.DisplayAlert("导入成功",
					$"{Names.VersionName(SaveSession.Save!.Version)} · 训练家 {SaveSession.Save.OT}\n原始备份已保存在 App 内。", "好");
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导入失败", ex.Message, "好");
		}
	}

	public static async Task ExportSaveAsync(Page page)
	{
		try
		{
			var bytes = SaveSession.ExportBytes();
			var path = Path.Combine(FileSystem.CacheDirectory, SaveSession.FileName);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出存档",
				File = new ShareFile(path),
			});
			SaveSession.Edited = false;
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导出失败", ex.Message, "好");
		}
	}

	public static async Task ExportPkAsync(Page page, PKM pk)
	{
		try
		{
			var bytes = SaveSession.ExportPkBytes(pk);
			var name = pk.FileName;
			var path = Path.Combine(FileSystem.CacheDirectory, name);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出宝可梦",
				File = new ShareFile(path),
			});
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导出失败", ex.Message, "好");
		}
	}

	/// <summary>Open editor for an existing slot.</summary>
	public static async Task EditSlotAsync(Page page, SlotRef slot)
	{
		var pk = SaveSession.SafeGetSlot(slot);
		if (pk is null)
			return;
		await page.Navigation.PushAsync(new EditPage(pk, slot.IsParty ? "保存到队伍" : "写入盒子", edited =>
		{
			SaveSession.SetSlot(slot, edited);
			return Task.FromResult(true);
		}, slot.IsParty));
	}

	/// <summary>
	/// Open editor for a new/generated PKM. With an explicit target slot it
	/// writes there; otherwise 写入盒子 opens the slot picker so the user
	/// chooses the exact box/slot (never a random/first-empty slot).
	/// </summary>
	public static async Task EditNewAsync(Page page, PKM pk, SlotRef? target = null)
	{
		await page.Navigation.PushAsync(new EditPage(pk, "写入盒子", async edited =>
		{
			if (target is { } slot)
			{
				SaveSession.SetSlot(slot, edited);
				await page.DisplayAlert("已写入", $"{Names.Species(edited.Species)} 已写入{slot.Describe()}。", "好");
				return true;
			}
			await page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async picked =>
			{
				SaveSession.SetSlot(picked, edited);
				await page.DisplayAlert("已写入", $"{Names.Species(edited.Species)} 已写入{picked.Describe()}。", "好");
				// Picker already popped itself; now pop the editor underneath.
				await page.Navigation.PopAsync();
			}));
			return false; // keep editor open under the picker
		}));
	}

	/// <summary>新增宝可梦： species picker with generation filter, then editor.</summary>
	public static async Task AddPokemonAsync(Page page, SlotRef? target = null)
	{
		await page.Navigation.PushAsync(new SpeciesPickerPage(async species =>
		{
			var pk = SaveSession.CreateBlank(species);
			await EditNewAsync(page, pk, target);
		}));
	}
}

/// <summary>Species picker with generation chips + search （新增宝可梦）.</summary>
public sealed class SpeciesPickerPage : ContentPage
{
	private readonly Func<ushort, Task> _onPick;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _chips = new() { Spacing = 8, Padding = new Thickness(0, 4) };
	private readonly Entry _search;
	private int _generation; // 0 = all

	public SpeciesPickerPage(Func<ushort, Task> onPick)
	{
		_onPick = onPick;
		Title = "新增宝可梦";
		Ui.ApplyPageTheme(this);

		_search = Ui.Entry("", "搜索种类 / 编号，如 皮卡丘、25");
		_search.TextChanged += (_, _) => Refresh();

		var layout = Ui.PageLayout();
		layout.Add(_search);
		layout.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _chips });
		layout.Add(_list);
		layout.Add(Ui.Label("也可以从相遇数据库 / 配信数据库生成合法来源的宝可梦。", 13, color: Ui.Sub));
		Content = new ScrollView { Content = layout };
		RefreshChips();
		Refresh();
	}

	private void RefreshChips()
	{
		_chips.Children.Clear();
		for (int gen = 0; gen <= 9; gen++)
		{
			int captured = gen;
			var chip = Ui.Chip(gen == 0 ? "全部" : $"{gen}代", gen == _generation);
			chip.Clicked += (_, _) =>
			{
				_generation = captured;
				RefreshChips();
				Refresh();
			};
			_chips.Add(chip);
		}
	}

	private void Refresh()
	{
		_list.Children.Clear();
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
		var query = (_search.Text ?? "").Trim();
		int shown = 0;
		for (ushort i = 1; i <= max && shown < 150; i++)
		{
			if (_generation != 0 && Names.GenerationOfSpecies(i) != _generation)
				continue;
			var name = Names.Species(i);
			if (query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase) && i.ToString() != query)
				continue;
			shown++;

			var row = new HorizontalStackLayout { Spacing = 12 };
			row.Add(Ui.PokemonSprite(i, false, 48));
			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			texts.Add(Ui.Label(name, 16));
			texts.Add(Ui.Label($"#{i:0000} · 第{Names.GenerationOfSpecies(i)}世代", 13, color: Ui.Sub));
			row.Add(texts);
			var spacer = new BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand };
			row.Add(spacer);
			var create = Ui.Button("新建", primary: true, small: true);
			create.VerticalOptions = LayoutOptions.Center;
			ushort species = i;
			create.Clicked += async (_, _) =>
			{
				await Navigation.PopAsync();
				await _onPick(species);
			};
			row.Add(create);
			_list.Add(Ui.CardView(row, 10));
		}
		if (shown == 0)
			_list.Add(Ui.Label("没有匹配的种类。", 14, color: Ui.Sub));
		else if (shown >= 150)
			_list.Add(Ui.Label("只显示前 150 条，请输入关键词缩小范围。", 13, color: Ui.Sub));
	}
}

/// <summary>数据库： 相遇数据库 / 配信数据库 with filters + autocomplete.</summary>
public sealed class DatabaseView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly VerticalStackLayout _suggestions = new() { Spacing = 6 };
	private readonly HorizontalStackLayout _tabs = new() { Spacing = 8 };
	private readonly Entry _search;
	private readonly Button _filterButton;
	private int _tab; // 0 encounter, 1 gift
	private Names.DbFilters _filters = new();
	private CancellationTokenSource? _debounce;
	private int _searchGeneration;

	public DatabaseView(Page page)
	{
		_page = page;
		_search = Ui.Entry("", "搜索宝可梦 / 地点 / 活动名");
		_search.TextChanged += (_, _) =>
		{
			RefreshSuggestions();
			DebounceSearch();
		};
		_search.Completed += async (_, _) => await SearchAsync();

		var layout = Ui.PageLayout();
		layout.Add(Ui.Label("数据库", 26, bold: true));
		layout.Add(_tabs);
		// 查询条件 prominent at the very top (above search + results):
		// full-width primary button so it can't be missed.
		_filterButton = Ui.Button("⚙ 查询条件：任意 ›", primary: true);
		_filterButton.HorizontalOptions = LayoutOptions.Fill;
		_filterButton.HeightRequest = 52;
		_filterButton.FontSize = 17;
		_filterButton.Clicked += async (_, _) =>
		{
			await _page.Navigation.PushAsync(new DbFilterPage(_tab == 0, _filters, async filters =>
			{
				_filters = filters;
				RefreshFilterButton();
				await SearchAsync();
			}));
		};
		layout.Add(_filterButton);
		var searchRow = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 8,
		};
		searchRow.Add(_search, 0, 0);
		var searchButton = Ui.Button("搜索", primary: true, small: true);
		searchButton.Clicked += async (_, _) => await SearchAsync();
		searchRow.Add(searchButton, 1, 0);
		layout.Add(searchRow);
		layout.Add(_suggestions);
		layout.Add(_list);
		Content = new ScrollView { Content = layout };
		RefreshTabs();
		RefreshFilterButton();
		ShowHint();
	}

	private void RefreshFilterButton()
		=> _filterButton.Text = $"⚙ 查询条件：{_filters.Describe()} ›";

	private void RefreshTabs()
	{
		_tabs.Children.Clear();
		for (int i = 0; i < 2; i++)
		{
			int index = i;
			var chip = Ui.Chip(i == 0 ? "相遇数据库" : "配信数据库", i == _tab);
			chip.Clicked += async (_, _) =>
			{
				_tab = index;
				RefreshTabs();
				if ((_search.Text ?? "").Trim().Length > 0 || !_filters.IsDefault)
					await SearchAsync();
				else
					ShowHint();
			};
			_tabs.Add(chip);
		}
	}

	private void ShowHint()
	{
		_list.Children.Clear();
		_list.Add(Ui.Label(_tab == 0
			? "输入宝可梦名字（会实时联想并搜索），查询它在全部世代/版本中的合法相遇（野生/传说/蛋/配信），点生成进入编辑页，再选择写入位置。"
			: "输入宝可梦名字或活动名搜索全部配信，点生成带配信信息进入编辑页，再选择写入位置。", 14, color: Ui.Sub));
	}

	private void RefreshSuggestions()
	{
		_suggestions.Children.Clear();
		var query = (_search.Text ?? "").Trim();
		if (query.Length == 0)
			return;
		foreach (var species in Names.SpeciesSuggestions(query, 8))
		{
			var row = new HorizontalStackLayout { Spacing = 10 };
			row.Add(Ui.PokemonSprite(species, false, 36));
			var label = Ui.Label($"{Names.Species(species)}  #{species:0000}", 15);
			label.VerticalTextAlignment = TextAlignment.Center;
			row.Add(label);
			var card = Ui.CardView(row, 8);
			var tap = new TapGestureRecognizer();
			var captured = species;
			tap.Tapped += async (_, _) =>
			{
				_search.Text = Names.Species(captured);
				_suggestions.Children.Clear();
				await SearchAsync();
			};
			card.GestureRecognizers.Add(tap);
			_suggestions.Add(card);
		}
	}

	private void DebounceSearch()
	{
		_debounce?.Cancel();
		var cts = new CancellationTokenSource();
		_debounce = cts;
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(700, cts.Token);
				if (!cts.IsCancellationRequested)
					MainThread.BeginInvokeOnMainThread(async () => await SearchAsync());
			}
			catch (TaskCanceledException) { }
		});
	}

	private async Task SearchAsync()
	{
		var query = (_search.Text ?? "").Trim();
		if (query.Length == 0 && _filters.Species == 0)
		{
			ShowHint();
			return;
		}
		int generation = ++_searchGeneration;
		_list.Children.Clear();
		_list.Add(Ui.Label("搜索中…", 14, color: Ui.Sub));
		try
		{
			if (_tab == 0)
				await SearchEncountersAsync(query, generation);
			else
				await SearchGiftsAsync(query, generation);
		}
		catch (Exception ex)
		{
			if (generation != _searchGeneration)
				return;
			_list.Children.Clear();
			_list.Add(Ui.Label($"搜索失败：{ex.Message}", 14, color: Ui.Sub));
		}
	}

	private async Task SearchEncountersAsync(string query, int generation)
	{
		var filters = _filters.Clone();
		var species = filters.Species != 0
			? new List<ushort> { filters.Species }
			: Names.SpeciesSuggestions(query, 6);
		if (species.Count == 0)
		{
			_list.Children.Clear();
			_list.Add(Ui.Label("没有匹配的宝可梦名字。", 14, color: Ui.Sub));
			return;
		}
		var results = await Task.Run(() => Names.SearchEncounters(species, filters));
		if (generation != _searchGeneration)
			return;

		_list.Children.Clear();
		if (results.Count == 0)
		{
			_list.Add(Ui.Label("没有找到相遇数据。试试放宽查询条件。", 14, color: Ui.Sub));
			return;
		}
		_list.Add(Ui.Label($"共 {results.Count} 条（全部世代）", 13, color: Ui.Sub));
		foreach (var enc in results)
		{
			var captured = enc;
			var title = $"{Names.Species(enc.Species)}{(enc.Shiny == Shiny.Always ? " ★" : "")}";
			var subtitle = string.Join("\n", Names.EncounterDetailLines(enc));
			_list.Add(ResultCard(enc.Species, enc.Shiny == Shiny.Always, title, subtitle, async () =>
			{
				try
				{
					var pk = captured.ConvertToPKM(SaveSession.EnsureLoaded());
					await Flows.EditNewAsync(_page, pk);
				}
				catch (Exception ex)
				{
					await _page.DisplayAlert("生成失败", ex.Message, "好");
				}
			}));
		}
	}

	private async Task SearchGiftsAsync(string query, int generation)
	{
		var filters = _filters.Clone();
		var matches = await Task.Run(() => Names.SearchGifts(query, filters));
		if (generation != _searchGeneration)
			return;

		_list.Children.Clear();
		if (matches.Count == 0)
		{
			_list.Add(Ui.Label("没有找到配信数据。试试放宽查询条件。", 14, color: Ui.Sub));
			return;
		}
		_list.Add(Ui.Label($"共 {matches.Count} 条（配信库共 {Names.AllGifts().Count} 条）", 13, color: Ui.Sub));
		foreach (var gift in matches)
		{
			var captured = gift;
			var title = $"{Names.Species(gift.Species)}{(gift.Shiny == Shiny.Always ? " ★" : "")}";
			var subtitle = string.Join("\n", Names.GiftDetailLines(gift));
			_list.Add(ResultCard(gift.Species, gift.Shiny == Shiny.Always, title, subtitle, async () =>
			{
				try
				{
					var pk = captured.ConvertToPKM(SaveSession.EnsureLoaded());
					await Flows.EditNewAsync(_page, pk);
				}
				catch (Exception ex)
				{
					await _page.DisplayAlert("生成失败", ex.Message, "好");
				}
			}));
		}
	}

	private Border ResultCard(ushort species, bool shiny, string title, string subtitle, Func<Task> onGenerate)
	{
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label(title, 16, bold: true));
		var sub = Ui.Label(subtitle, 13, color: Ui.Sub);
		sub.LineBreakMode = LineBreakMode.WordWrap;
		texts.Add(sub);

		var generate = Ui.Button("生成", primary: true, small: true);
		generate.WidthRequest = 72;
		generate.VerticalOptions = LayoutOptions.Center;
		generate.Clicked += async (_, _) => await onGenerate();

		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 12,
		};
		grid.Add(Ui.PokemonSprite(species, shiny, 56), 0, 0);
		grid.Add(texts, 1, 0);
		grid.Add(generate, 2, 0);
		return Ui.CardView(grid, 12);
	}
}

/// <summary>
/// 查询条件 dialog (pkhex.cn style): 闪光/蛋 tri-state, species, moves 1-4,
/// source version, include egg/gift toggles, 确定/重置条件/取消.
/// </summary>
public sealed class DbFilterPage : ContentPage
{
	private readonly bool _encounter;
	private readonly Names.DbFilters _filters;
	private readonly Func<Names.DbFilters, Task> _onApply;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();

	public DbFilterPage(bool encounter, Names.DbFilters current, Func<Names.DbFilters, Task> onApply)
	{
		_encounter = encounter;
		_filters = current.Clone();
		_onApply = onApply;
		Title = encounter ? "相遇数据库 · 查询条件" : "配信数据库 · 查询条件";
		Ui.ApplyPageTheme(this);
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	private void Refresh()
	{
		_layout.Children.Clear();
		_layout.Add(Ui.Label(_encounter ? "相遇数据库" : "配信数据库", 22, bold: true));

		_layout.Add(TriStateRow("闪光", _filters.ShinyOnly, v => { _filters.ShinyOnly = v; Refresh(); }));
		_layout.Add(TriStateRow("蛋", _filters.EggOnly, v => { _filters.EggOnly = v; Refresh(); }));

		_layout.Add(Ui.ValueRow("宝可梦",
			_filters.Species == 0 ? "任意" : Names.Species(_filters.Species), async () =>
		{
			var items = new List<PickerItem> { new(0, "任意") };
			int max = Names.Zh.specieslist.Length - 1;
			for (ushort i = 1; i <= max; i++)
				items.Add(new PickerItem(i, Names.Species(i), $"#{i:0000}", Species: i));
			await Navigation.PushAsync(new PickerPage("选择宝可梦", items, item =>
			{
				_filters.Species = (ushort)item.Id;
				Refresh();
				return Task.CompletedTask;
			}));
		}));

		for (int i = 0; i < 4; i++)
		{
			int index = i;
			_layout.Add(Ui.ValueRow($"招式{index + 1}",
				_filters.Moves[index] == 0 ? "任意" : Names.Move(_filters.Moves[index]), async () =>
			{
				var items = new List<PickerItem> { new(0, "任意") };
				int max = Names.Zh.movelist.Length - 1;
				for (ushort m = 1; m <= max; m++)
				{
					if (!string.IsNullOrEmpty(Names.Zh.movelist[m]))
						items.Add(new PickerItem(m, Names.Move(m), $"#{m}"));
				}
				await Navigation.PushAsync(new PickerPage($"选择招式{index + 1}", items, item =>
				{
					_filters.Moves[index] = (ushort)item.Id;
					Refresh();
					return Task.CompletedTask;
				}));
			}));
		}

		_layout.Add(Ui.ValueRow("来源版本",
			_filters.Version is { } v ? Names.VersionName(v) : "任意", async () =>
		{
			var items = new List<PickerItem> { new(-1, "任意") };
			items.AddRange(Names.TemplateVersions.Select(t => new PickerItem((int)t.Version, t.Label)));
			await Navigation.PushAsync(new PickerPage("选择来源版本", items, item =>
			{
				_filters.Version = item.Id < 0 ? null : (GameVersion)item.Id;
				Refresh();
				return Task.CompletedTask;
			}));
		}));

		if (_encounter)
		{
			_layout.Add(SwitchRow("宝可梦的蛋", _filters.IncludeEgg, v => _filters.IncludeEgg = v));
			_layout.Add(SwitchRow("宝可梦的配信", _filters.IncludeGift, v => _filters.IncludeGift = v));
		}

		var buttons = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 10,
		};
		var confirm = Ui.Button("确定", primary: true);
		confirm.Clicked += async (_, _) =>
		{
			await Navigation.PopAsync();
			await _onApply(_filters.Clone());
		};
		var reset = Ui.Button("重置条件");
		reset.Clicked += (_, _) =>
		{
			var fresh = new Names.DbFilters();
			_filters.ShinyOnly = fresh.ShinyOnly;
			_filters.EggOnly = fresh.EggOnly;
			_filters.Species = fresh.Species;
			_filters.Moves = fresh.Moves;
			_filters.Version = fresh.Version;
			_filters.IncludeEgg = fresh.IncludeEgg;
			_filters.IncludeGift = fresh.IncludeGift;
			Refresh();
		};
		var cancel = Ui.Button("取消");
		cancel.Clicked += async (_, _) => await Navigation.PopAsync();
		buttons.Add(confirm, 0, 0);
		buttons.Add(reset, 1, 0);
		buttons.Add(cancel, 2, 0);
		_layout.Add(buttons);
	}

	private Border TriStateRow(string label, bool? value, Action<bool?> set)
	{
		var row = new HorizontalStackLayout { Spacing = 8 };
		void AddChip(string text, bool? chipValue)
		{
			var chip = Ui.Chip(text, value == chipValue);
			chip.Clicked += (_, _) => set(chipValue);
			row.Add(chip);
		}
		AddChip("任意", null);
		AddChip("是", true);
		AddChip("否", false);
		return Ui.Row(label, row);
	}

	private Border SwitchRow(string label, bool value, Action<bool> set)
	{
		var sw = new Switch { IsToggled = value, OnColor = Ui.Accent };
		sw.Toggled += (_, e) => set(e.Value);
		return Ui.Row(label, sw);
	}
}

/// <summary>背包： pouches with matching item icons, counts, add/delete.</summary>
public sealed class BagView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _pouchChips = new() { Spacing = 8, Padding = new Thickness(0, 4) };
	private readonly Entry _search;
	private InventoryType _pouch = InventoryType.Items;

	private static readonly Dictionary<InventoryType, string> PouchNames = new()
	{
		[InventoryType.Items] = "道具",
		[InventoryType.Balls] = "精灵球",
		[InventoryType.Medicine] = "药品",
		[InventoryType.Berries] = "树果",
		[InventoryType.KeyItems] = "重要道具",
		[InventoryType.TMHMs] = "招式学习器",
		[InventoryType.BattleItems] = "战斗道具",
		[InventoryType.MailItems] = "邮件",
		[InventoryType.PCItems] = "电脑道具",
		[InventoryType.FreeSpace] = "自由空间",
		[InventoryType.ZCrystals] = "Z纯晶",
		[InventoryType.Candy] = "糖果",
		[InventoryType.Treasure] = "贵重道具",
		[InventoryType.Ingredients] = "食材",
		[InventoryType.MegaStones] = "超级石",
	};

	public BagView(Page page)
	{
		_page = page;
		_search = Ui.Entry("", "搜索道具");
		_search.TextChanged += (_, _) => RefreshList();

		var layout = Ui.PageLayout();
		var header = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
		};
		header.Add(Ui.Label("背包", 26, bold: true), 0, 0);
		var add = Ui.Button("添加道具", primary: true, small: true);
		add.Clicked += async (_, _) => await AddItemAsync();
		header.Add(add, 1, 0);
		layout.Add(header);
		layout.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _pouchChips });
		layout.Add(_search);
		layout.Add(_list);
		layout.Add(Ui.Label("点数量可直接输入 · 双击删除", 13, color: Ui.Sub));
		Content = new ScrollView { Content = layout };
		RefreshPouches();
		RefreshList();
	}

	private PlayerBag Bag => SaveSession.EnsureLoaded().Inventory;

	private void RefreshPouches()
	{
		_pouchChips.Children.Clear();
		IReadOnlyList<InventoryPouch> pouches;
		try { pouches = Bag.Pouches; }
		catch { return; } // e.g. PLA blank template inventory throws
		if (pouches.Count > 0 && pouches.All(p => p.Type != _pouch))
			_pouch = pouches[0].Type;
		foreach (var pouch in pouches)
		{
			var type = pouch.Type;
			var chip = Ui.Chip(PouchNames.GetValueOrDefault(type, type.ToString()), type == _pouch);
			chip.Clicked += (_, _) =>
			{
				_pouch = type;
				RefreshPouches();
				RefreshList();
			};
			_pouchChips.Add(chip);
		}
	}

	private void Persist()
	{
		try
		{
			Bag.CopyTo(SaveSession.EnsureLoaded());
			SaveSession.Edited = true;
		}
		catch { /* pouch edits already mutate backing data in most gens */ }
	}

	private void RefreshList()
	{
		_list.Children.Clear();
		InventoryPouch pouch;
		try { pouch = Bag.GetPouch(_pouch); }
		catch
		{
			_list.Add(Ui.Label("这个版本/模板没有可编辑的背包数据。", 14, color: Ui.Sub));
			return;
		}

		var query = (_search.Text ?? "").Trim();
		int shown = 0;
		for (int i = 0; i < pouch.Items.Length && shown < 200; i++)
		{
			var item = pouch.Items[i];
			if (item.Index == 0 || item.Count <= 0)
				continue;
			var name = Names.Item(item.Index);
			if (query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase))
				continue;
			shown++;
			_list.Add(ItemRow(pouch, i));
		}
		if (shown == 0)
			_list.Add(Ui.Label("这个口袋是空的，点「添加道具」添加。", 14, color: Ui.Sub));
	}

	private Border ItemRow(InventoryPouch pouch, int slotIndex)
	{
		var item = pouch.Items[slotIndex];
		var row = new HorizontalStackLayout { Spacing = 12 };
		row.Add(Ui.ItemSprite(item.Index, 40));
		var name = Ui.Label(Names.Item(item.Index), 16);
		name.VerticalTextAlignment = TextAlignment.Center;
		row.Add(name);
		row.Add(new BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand });

		var minus = Ui.Button("−", small: true);
		var countEntry = Ui.Entry(item.Count.ToString(), "", Keyboard.Numeric);
		countEntry.WidthRequest = 76;
		countEntry.HorizontalTextAlignment = TextAlignment.Center;
		var plus = Ui.Button("＋", small: true);

		void SetCount(int count)
		{
			count = Math.Clamp(count, 0, Math.Max(pouch.MaxCount, 1));
			item.Count = count;
			if (count == 0)
				item.Clear();
			Persist();
			RefreshList();
		}

		minus.Clicked += (_, _) => SetCount(item.Count - 1);
		plus.Clicked += (_, _) => SetCount(item.Count + 1);
		countEntry.Completed += (_, _) =>
		{
			if (int.TryParse(countEntry.Text, out var v))
				SetCount(v);
		};
		countEntry.Unfocused += (_, _) =>
		{
			if (int.TryParse(countEntry.Text, out var v) && v != item.Count)
				SetCount(v);
		};

		row.Add(minus);
		row.Add(countEntry);
		row.Add(plus);

		var card = Ui.CardView(row, 10);
		var longPress = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
		longPress.Tapped += async (_, _) =>
		{
			bool delete = await _page.DisplayAlert("删除道具", $"删除 {Names.Item(item.Index)} ×{item.Count}？", "删除", "取消");
			if (delete)
				SetCount(0);
		};
		card.GestureRecognizers.Add(longPress);
		return card;
	}

	private async Task AddItemAsync()
	{
		InventoryPouch pouch;
		try { pouch = Bag.GetPouch(_pouch); }
		catch { return; }

		var legalIds = Bag.Info.GetItems(_pouch).ToArray();
		var items = legalIds
			.Where(id => id > 0 && id < Names.Zh.itemlist.Length && !string.IsNullOrEmpty(Names.Zh.itemlist[id]))
			.Select(id => new PickerItem(id, Names.Item(id), $"#{id}", ItemId: id))
			.ToList();
		if (items.Count == 0)
		{
			await _page.DisplayAlert("无可添加道具", "这个口袋没有可添加的道具。", "好");
			return;
		}

		await _page.Navigation.PushAsync(new PickerPage("添加道具", items, async picked =>
		{
			// Merge into existing slot if present, else first empty slot.
			var existing = pouch.Items.FirstOrDefault(it => it.Index == picked.Id && it.Count > 0);
			if (existing is not null)
			{
				existing.Count = Math.Min(existing.Count + 1, Math.Max(pouch.MaxCount, 1));
			}
			else
			{
				var empty = pouch.Items.FirstOrDefault(it => it.Index == 0 || it.Count <= 0);
				if (empty is null)
				{
					await _page.DisplayAlert("口袋已满", "没有空位了。", "好");
					return;
				}
				empty.Index = picked.Id;
				empty.SetNewDetails(1);
			}
			Persist();
			RefreshList();
		}));
	}
}
