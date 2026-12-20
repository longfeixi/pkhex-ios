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
					$"检测到 {Names.Species(pk.Species)} 的单只文件，写入盒子空位吗？", "写入盒子", "取消");
				if (place)
				{
					var slot = SaveSession.FirstEmptyBoxSlot();
					if (slot is null)
					{
						await page.DisplayAlert("盒子已满", "没有空位了。", "好");
						return;
					}
					SaveSession.SetSlot(slot, pk);
					await page.DisplayAlert("已写入", $"{Names.Species(pk.Species)} 已写入{slot.Describe()}。", "好");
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

	/// <summary>Open editor for a new/generated PKM; writes to target or first empty box slot.</summary>
	public static async Task EditNewAsync(Page page, PKM pk, SlotRef? target = null)
	{
		await page.Navigation.PushAsync(new EditPage(pk, "写入盒子", async edited =>
		{
			var slot = target ?? SaveSession.FirstEmptyBoxSlot();
			if (slot is null)
			{
				await page.DisplayAlert("盒子已满", "没有空位了，请先删除一些宝可梦。", "好");
				return false;
			}
			SaveSession.SetSlot(slot, edited);
			await page.DisplayAlert("已写入", $"{Names.Species(edited.Species)} 已写入{slot.Describe()}。", "好");
			return true;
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

/// <summary>数据库： 相遇数据库 / 配信数据库.</summary>
public sealed class DatabaseView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _tabs = new() { Spacing = 8 };
	private readonly Entry _search;
	private int _tab; // 0 encounter, 1 gift
	private List<MysteryGift>? _gifts;
	private bool _searching;

	public DatabaseView(Page page)
	{
		_page = page;
		_search = Ui.Entry("", "搜索宝可梦 / 地点 / 活动名");
		_search.Completed += async (_, _) => await SearchAsync();

		var layout = Ui.PageLayout();
		layout.Add(Ui.Label("数据库", 26, bold: true));
		layout.Add(_tabs);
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
		layout.Add(_list);
		Content = new ScrollView { Content = layout };
		RefreshTabs();
		ShowHint();
	}

	private void RefreshTabs()
	{
		_tabs.Children.Clear();
		for (int i = 0; i < 2; i++)
		{
			int index = i;
			var chip = Ui.Chip(i == 0 ? "相遇数据库" : "配信数据库", i == _tab);
			chip.Clicked += (_, _) =>
			{
				_tab = index;
				RefreshTabs();
				ShowHint();
			};
			_tabs.Add(chip);
		}
	}

	private void ShowHint()
	{
		_list.Children.Clear();
		var sav = SaveSession.EnsureLoaded();
		_list.Add(Ui.Label(_tab == 0
			? $"输入宝可梦名字搜索它在《{Names.VersionName(sav.Version)}》及同世代版本中的合法相遇（野生/传说/蛋等），点生成进入编辑页。"
			: "输入宝可梦名字或活动名搜索历代配信，点生成带配信信息进入编辑页。", 14, color: Ui.Sub));
	}

	private async Task SearchAsync()
	{
		if (_searching)
			return;
		var query = (_search.Text ?? "").Trim();
		if (query.Length == 0)
		{
			ShowHint();
			return;
		}
		_searching = true;
		_list.Children.Clear();
		_list.Add(Ui.Label("搜索中…", 14, color: Ui.Sub));
		try
		{
			if (_tab == 0)
				await SearchEncountersAsync(query);
			else
				await SearchGiftsAsync(query);
		}
		catch (Exception ex)
		{
			_list.Children.Clear();
			_list.Add(Ui.Label($"搜索失败：{ex.Message}", 14, color: Ui.Sub));
		}
		finally
		{
			_searching = false;
		}
	}

	private List<ushort> MatchSpecies(string query)
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
		var result = new List<ushort>();
		for (ushort i = 1; i <= max && result.Count < 12; i++)
		{
			if (Names.Species(i).Contains(query, StringComparison.OrdinalIgnoreCase) || i.ToString() == query)
				result.Add(i);
		}
		return result;
	}

	private async Task SearchEncountersAsync(string query)
	{
		var sav = SaveSession.EnsureLoaded();
		var species = MatchSpecies(query);
		var results = await Task.Run(() =>
		{
			var list = new List<IEncounterInfo>();
			foreach (var sp in species)
			{
				var template = sav.BlankPKM;
				template.Species = sp;
				template.Form = 0;
				template.Language = (int)LanguageID.ChineseS;
				try { template.SetGender(template.GetSaneGender()); } catch { }
				foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(
					template, ReadOnlyMemory<ushort>.Empty))
				{
					list.Add(enc);
					if (list.Count >= 60)
						break;
				}
				if (list.Count >= 60)
					break;
			}
			return list;
		});

		_list.Children.Clear();
		if (results.Count == 0)
		{
			_list.Add(Ui.Label("没有找到相遇数据。试试只输入宝可梦名字的一部分。", 14, color: Ui.Sub));
			return;
		}
		foreach (var enc in results)
		{
			var captured = enc;
			string[] lines;
			try { lines = [.. enc.GetTextLines(false, "zh-Hans")]; }
			catch { lines = [Names.Species(enc.Species)]; }
			var title = $"{Names.Species(enc.Species)}{(enc.Shiny == Shiny.Always ? " ★" : "")}";
			var subtitle = string.Join("\n", lines.Skip(1));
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

	private async Task SearchGiftsAsync(string query)
	{
		_gifts ??= await Task.Run(() => EncounterEvent.GetAllEvents().ToList());
		var matches = _gifts
			.Where(g => Names.Species(g.Species).Contains(query, StringComparison.OrdinalIgnoreCase)
				|| g.Species.ToString() == query
				|| g.CardTitle.Contains(query, StringComparison.OrdinalIgnoreCase))
			.Take(60)
			.ToList();

		_list.Children.Clear();
		if (matches.Count == 0)
		{
			_list.Add(Ui.Label("没有找到配信数据。", 14, color: Ui.Sub));
			return;
		}
		foreach (var gift in matches)
		{
			var captured = gift;
			var title = $"{Names.Species(gift.Species)}{(gift.Shiny == Shiny.Always ? " ★" : "")}";
			var subtitle = $"{gift.CardTitle}\n第{gift.Generation}世代 · Lv.{gift.LevelMin}{(gift.LevelMax != gift.LevelMin ? $"-{gift.LevelMax}" : "")}";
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
		var row = new HorizontalStackLayout { Spacing = 12 };
		row.Add(Ui.PokemonSprite(species, shiny, 56));
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label(title, 16, bold: true));
		var sub = Ui.Label(subtitle, 13, color: Ui.Sub);
		sub.LineBreakMode = LineBreakMode.WordWrap;
		texts.Add(sub);
		row.Add(texts);
		row.Add(new BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand });
		var generate = Ui.Button("生成", primary: true, small: true);
		generate.VerticalOptions = LayoutOptions.Center;
		generate.Clicked += async (_, _) => await onGenerate();
		row.Add(generate);
		return Ui.CardView(row, 12);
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
		var pouches = Bag.Pouches;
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
			_list.Add(Ui.Label("这个存档没有背包数据。", 14, color: Ui.Sub));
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
