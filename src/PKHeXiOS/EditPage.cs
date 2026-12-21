using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>
/// Pokémon editor with pkhex.cn-style tabs:
/// 主界面 / 相遇 / 数值 / 招式 / 体貌 / 训练家.
/// Edits a clone; 取消 discards, save button writes via callback.
/// </summary>
public sealed class EditPage : ContentPage
{
	private readonly PKM _pk;
	private readonly Func<PKM, Task<bool>> _onSave;
	private readonly bool _isParty;
	private readonly VerticalStackLayout _content = new() { Spacing = 10, Padding = new Thickness(16, 8, 16, 16) };
	private readonly HorizontalStackLayout _tabBar = new() { Spacing = 8, Padding = new Thickness(16, 8) };
	private readonly Label _headerName;
	private readonly Label _headerSub;
	private readonly Image _headerSprite;
	private int _tab;

	private static readonly string[] TabNames = ["主界面", "相遇", "数值", "招式", "体貌", "训练家"];
	private static readonly string[] StatNames = ["HP", "攻击", "防御", "特攻", "特防", "速度"];

	public EditPage(PKM pk, string saveLabel, Func<PKM, Task<bool>> onSave, bool isParty = false)
	{
		_pk = pk.Clone();
		_onSave = onSave;
		_isParty = isParty;
		Title = Names.Species(_pk.Species);
		Ui.ApplyPageTheme(this);

		_headerSprite = Ui.PokemonSprite(_pk.Species, _pk.IsShiny, 72);
		_headerName = Ui.Label("", 22, bold: true);
		_headerSub = Ui.Label("", 13, color: Ui.Sub);
		var headerTexts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		headerTexts.Add(_headerName);
		headerTexts.Add(_headerSub);
		var headerRow = new HorizontalStackLayout { Spacing = 12 };
		headerRow.Add(_headerSprite);
		headerRow.Add(headerTexts);
		var header = Ui.CardView(headerRow, 12);
		header.Margin = new Thickness(16, 12, 16, 0);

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
		root.Add(header, 0, 0);
		root.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _tabBar }, 0, 1);
		root.Add(new ScrollView { Content = _content }, 0, 2);
		root.Add(bottom, 0, 3);
		Content = root;

		RefreshHeader();
		ShowTab(0);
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
	}

	private void ShowTab(int tab)
	{
		_tab = tab;
		_tabBar.Children.Clear();
		for (int i = 0; i < TabNames.Length; i++)
		{
			int index = i;
			var chip = Ui.Chip(TabNames[i], i == tab);
			chip.Clicked += (_, _) => ShowTab(index);
			_tabBar.Add(chip);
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
			case 5: BuildTrainer(); break;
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

	private Border NumRow(string label, int value, int min, int max, Action<int> set)
		=> TextRow(label, value.ToString(), text =>
		{
			if (int.TryParse(text, out var v))
				set(Math.Clamp(v, min, max));
		}, Keyboard.Numeric);

	private Border SwitchRow(string label, bool value, Action<bool> set)
	{
		var sw = new Switch { IsToggled = value, OnColor = Ui.Accent };
		sw.Toggled += (_, e) => set(e.Value);
		return Ui.Row(label, sw);
	}

	private async Task PickAsync(string title, List<PickerItem> items, Action<int> set, string hint = "搜索名称 / 编号")
	{
		await Navigation.PushAsync(new PickerPage(title, items, item =>
		{
			set(item.Id);
			RefreshHeader();
			Rebuild();
			return Task.CompletedTask;
		}, hint));
	}

	private List<PickerItem> SpeciesItems()
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
		var items = new List<PickerItem>(max);
		for (ushort i = 1; i <= max; i++)
			items.Add(new PickerItem(i, Names.Species(i), $"#{i:0000} · 第{Names.GenerationOfSpecies(i)}世代", Species: i));
		return items;
	}

	private List<PickerItem> ItemItems(bool includeNone = true)
	{
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min(sav.MaxItemID, Names.Zh.itemlist.Length - 1);
		var items = new List<PickerItem>();
		if (includeNone)
			items.Add(new PickerItem(0, "（无）"));
		for (int i = 1; i <= max; i++)
		{
			if (!string.IsNullOrEmpty(Names.Zh.itemlist[i]) && Names.Zh.itemlist[i] != "---")
				items.Add(new PickerItem(i, Names.Item(i), $"#{i}", ItemId: i));
		}
		return items;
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
		_content.Add(NumRow("等级", _pk.CurrentLevel, 1, 100, v => { _pk.CurrentLevel = (byte)v; RefreshHeader(); }));
		_content.Add(NumRow("经验值", (int)Math.Min(_pk.EXP, int.MaxValue), 0, 2000000, v => _pk.EXP = (uint)v));

		_content.Add(Ui.ValueRow("性格", Names.NatureName((int)_pk.Nature), async () =>
			await PickAsync("选择性格",
				Names.Natures.Select((n, i) => new PickerItem(i, n)).ToList(),
				id =>
				{
					if (_pk.Format >= 8)
						_pk.Nature = (Nature)id;
					else
						_pk.SetNature((Nature)id);
				})));

		if (_pk.Format >= 8)
		{
			_content.Add(Ui.ValueRow("薄荷性格", Names.NatureName((int)_pk.StatAlignment), async () =>
				await PickAsync("选择薄荷性格",
					Names.Natures.Select((n, i) => new PickerItem(i, n)).ToList(),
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
			await PickAsync("选择携带道具", ItemItems(), id => _pk.HeldItem = id),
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
		var fresh = Ui.PokemonSprite(_pk.Species, _pk.IsShiny, 72);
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
		=> language >= 0 && language < Names.Zh.languageNames.Length && !string.IsNullOrEmpty(Names.Zh.languageNames[language])
			? Names.Zh.languageNames[language]
			: $"语言#{language}";

	private void BuildLegality()
	{
		var issues = Names.LegalityIssues(_pk, SaveSession.Save, _isParty);
		var stack = new VerticalStackLayout { Spacing = 4 };
		if (issues.Count == 0)
		{
			var ok = Ui.Label("✓ 合法性检查通过", 16, bold: true);
			ok.TextColor = Ui.Green;
			stack.Add(ok);
		}
		else
		{
			var head = Ui.Label($"✗ 合法性未通过（{issues.Count} 项）", 16, bold: true);
			head.TextColor = Ui.Accent;
			stack.Add(head);
			foreach (var issue in issues.Take(20))
			{
				var line = Ui.Label("· " + issue, 13, color: Ui.Sub);
				line.LineBreakMode = LineBreakMode.WordWrap;
				stack.Add(line);
			}
			if (issues.Count > 20)
				stack.Add(Ui.Label($"…还有 {issues.Count - 20} 项", 13, color: Ui.Sub));
		}
		var recheck = Ui.Button("重新检查", small: true);
		recheck.Clicked += (_, _) => Rebuild();
		stack.Add(recheck);
		_content.Add(Ui.CardView(stack));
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

	private void BuildStats()
	{
		int ivMax = _pk.Format <= 2 ? 15 : 31;
		int evMax = _pk.Format <= 2 ? 65535 : 252;
		_content.Spacing = 6;

		// Nature +/- (internal order ATK/DEF/SPE/SPA/SPD -> display H/A/B/C/D/S)
		var (up, dn) = _pk.StatAlignment.GetNatureModification();
		bool neutral = _pk.StatAlignment.IsNeutralOrInvalid(up, dn);
		int[] displayToInternal = [-1, 0, 1, 3, 4, 2];
		string NatureMark(int display)
		{
			if (neutral || display == 0)
				return "";
			int internalIndex = displayToInternal[display];
			return internalIndex == up ? " ▲" : internalIndex == dn ? " ▼" : "";
		}

		var head = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(new GridLength(2, GridUnitType.Star)),
				new ColumnDefinition(new GridLength(3, GridUnitType.Star)),
			},
		};
		head.Add(Ui.Label($"个体值 IV（0–{ivMax}）", 14, bold: true), 0, 0);
		head.Add(Ui.Label($"努力值 EV（0–{evMax}）· 拖动调整，带振动", 14, bold: true), 1, 0);
		_content.Add(head);

		var ivs = GetIVs();
		var evs = GetEVs();
		var statLabels = new Label[6];
		var judgeLabels = new Label[6];
		var evTotal = Ui.Label("", 14, bold: true);

		static string Judge(int iv, int max) => max <= 15
			? iv >= 15 ? "最棒" : iv >= 10 ? "了不起" : iv >= 5 ? "相当好" : "还行"
			: iv >= 31 ? "最棒" : iv >= 30 ? "了不起" : iv >= 26 ? "非常好" : iv >= 16 ? "相当好" : iv >= 1 ? "还行" : "不太行";

		void RefreshComputed()
		{
			try
			{
				_pk.ResetPartyStats();
				var stats = _pk.GetStats(_pk.PersonalInfo);
				int[] order = [0, 1, 2, 4, 5, 3];
				for (int i = 0; i < 6; i++)
					statLabels[i].Text = $"能力值 {stats[order[i]]}{NatureMark(i)}";
			}
			catch { }
			var currentIvs = GetIVs();
			for (int i = 0; i < 6; i++)
				judgeLabels[i].Text = Judge(currentIvs[i], ivMax);
			if (_pk.Format > 2)
			{
				int total = GetEVs().Sum();
				evTotal.Text = $"{total} / 510（剩余 {Math.Max(0, 510 - total)}）";
			}
		}

		for (int i = 0; i < 6; i++)
		{
			int index = i;
			var titleRow = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Auto),
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Auto),
				},
				ColumnSpacing = 8,
			};
			titleRow.Add(Ui.Label(StatNames[i] + NatureMark(i), 14, bold: true), 0, 0);
			judgeLabels[i] = Ui.Label("", 12, color: Ui.Sub);
			judgeLabels[i].VerticalTextAlignment = TextAlignment.Center;
			titleRow.Add(judgeLabels[i], 1, 0);
			statLabels[i] = Ui.Label("", 13, color: Ui.Sub);
			titleRow.Add(statLabels[i], 2, 0);
			_content.Add(titleRow);

			var ivValue = Ui.Label(ivs[i].ToString(), 14, bold: true);
			ivValue.WidthRequest = 30;
			ivValue.VerticalTextAlignment = TextAlignment.Center;
			var ivBar = new ValueBar(0, ivMax, ivs[i], Ui.Blue, height: 18);
			ivBar.ValueChanged += v => { SetIV(index, v); ivValue.Text = v.ToString(); RefreshComputed(); };

			var evValue = Ui.Label(evs[i].ToString(), 13, color: Ui.Sub);
			evValue.WidthRequest = 40;
			evValue.VerticalTextAlignment = TextAlignment.Center;
			var evBar = new ValueBar(0, evMax, evs[i], Ui.Green, height: 18);
			evBar.ValueChanged += v => { SetEV(index, v); evValue.Text = v.ToString(); RefreshComputed(); };

			var bars = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(new GridLength(2, GridUnitType.Star)),
					new ColumnDefinition(GridLength.Auto),
					new ColumnDefinition(new GridLength(3, GridUnitType.Star)),
					new ColumnDefinition(GridLength.Auto),
				},
				ColumnSpacing = 6,
			};
			bars.Add(ivBar, 0, 0);
			bars.Add(ivValue, 1, 0);
			bars.Add(evBar, 2, 0);
			bars.Add(evValue, 3, 0);
			_content.Add(bars);
		}

		if (_pk.Format > 2)
			_content.Add(Ui.Row("努力值总和", evTotal));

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

		if (_pk is IHyperTrain ht)
		{
			// Collapsible 王冠训练： collapsed by default so the whole page fits.
			var htBody = new VerticalStackLayout { Spacing = 6, IsVisible = false };
			string[] htNames = ["HP", "攻击", "防御", "特攻", "特防", "速度"];
			for (int i = 0; i < 6; i++)
			{
				int index = i;
				bool current = i switch
				{
					0 => ht.HT_HP, 1 => ht.HT_ATK, 2 => ht.HT_DEF,
					3 => ht.HT_SPA, 4 => ht.HT_SPD, _ => ht.HT_SPE,
				};
				var sw = new Switch { IsToggled = current, OnColor = Ui.Accent };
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
					RefreshComputed();
				};
				htBody.Add(Ui.Row(htNames[i], sw));
			}
			int htCount = new[] { ht.HT_HP, ht.HT_ATK, ht.HT_DEF, ht.HT_SPA, ht.HT_SPD, ht.HT_SPE }.Count(v => v);
			var header = Ui.ValueRow("王冠训练（极限特训）",
				htCount == 0 ? "未使用 ›" : $"已特训 {htCount} 项 ›", () =>
			{
				htBody.IsVisible = !htBody.IsVisible;
				return Task.CompletedTask;
			});
			_content.Add(header);
			_content.Add(htBody);
		}

		var buttons = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 10,
		};
		var sixV = Ui.Button("一键 6V");
		sixV.Clicked += (_, _) =>
		{
			for (int i = 0; i < 6; i++)
				SetIV(i, ivMax);
			Rebuild();
		};
		var clearEv = Ui.Button("努力值清零");
		clearEv.Clicked += (_, _) =>
		{
			for (int i = 0; i < 6; i++)
				SetEV(i, 0);
			Rebuild();
		};
		buttons.Add(sixV, 0, 0);
		buttons.Add(clearEv, 1, 0);
		_content.Add(buttons);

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

	/// <summary>One compact row per move: name left, PP + PP提升 stepper right.</summary>
	private Border MoveRow(int index, bool relearn)
	{
		ushort move = relearn
			? index switch { 0 => _pk.RelearnMove1, 1 => _pk.RelearnMove2, 2 => _pk.RelearnMove3, _ => _pk.RelearnMove4 }
			: GetMove(index);
		var learnable = Names.LearnableMoves(_pk, SaveSession.Save);
		bool canLearn = move != 0 && Names.CanLearn(learnable, move);

		var nameLabel = Ui.Label(
			$"{(relearn ? "遗传" : "招式")}{index + 1}  {Names.Move(move)}{(canLearn ? " · 可学" : "")}",
			15, bold: canLearn);
		if (canLearn)
			nameLabel.TextColor = Ui.Green;
		nameLabel.VerticalTextAlignment = TextAlignment.Center;
		nameLabel.LineBreakMode = LineBreakMode.TailTruncation;

		var right = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
		if (!relearn)
		{
			var pp = Ui.Label($"PP {GetPP(index)}/{GetMaxPP(index)}", 14, color: Ui.Sub);
			pp.VerticalTextAlignment = TextAlignment.Center;
			right.Add(pp);
			var minus = Ui.Button("−", small: true);
			minus.Clicked += (_, _) => { SetPPUps(index, Math.Max(0, GetPPUps(index) - 1)); Rebuild(); };
			var ups = Ui.Label($"提升{GetPPUps(index)}", 13, color: Ui.Sub);
			ups.VerticalTextAlignment = TextAlignment.Center;
			var plus = Ui.Button("＋", small: true);
			plus.Clicked += (_, _) => { SetPPUps(index, Math.Min(3, GetPPUps(index) + 1)); Rebuild(); };
			right.Add(minus);
			right.Add(ups);
			right.Add(plus);
		}
		var chevron = Ui.Label("›", 18, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		right.Add(chevron);

		var grid = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 8,
		};
		grid.Add(nameLabel, 0, 0);
		grid.Add(right, 1, 0);
		var card = Ui.CardView(grid, 12);
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) =>
		{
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
		card.GestureRecognizers.Add(tap);
		return card;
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

		if (_pk.Format >= 6)
		{
			_content.Add(Ui.Label("遗传 / 回忆招式", 16, bold: true));
			for (int i = 0; i < 4; i++)
				_content.Add(MoveRow(i, relearn: true));
		}
	}


	// ---- 体貌 ----

	private void BuildCosmetic()
	{
		bool any = false;

		if (_pk is IScaledSize scaled)
		{
			any = true;
			_content.Add(NumRow("身高标量 (0–255)", scaled.HeightScalar, 0, 255, v => scaled.HeightScalar = (byte)v));
			_content.Add(NumRow("体重标量 (0–255)", scaled.WeightScalar, 0, 255, v => scaled.WeightScalar = (byte)v));
		}
		if (_pk is IDynamaxLevel dyna)
		{
			any = true;
			_content.Add(NumRow("极巨化等级 (0–10)", dyna.DynamaxLevel, 0, 10, v => dyna.DynamaxLevel = (byte)v));
		}
		if (_pk is IGigantamax gmax)
		{
			any = true;
			_content.Add(SwitchRow("超极巨化", gmax.CanGigantamax, v => gmax.CanGigantamax = v));
		}
		if (_pk is ITeraType tera)
		{
			any = true;
			_content.Add(Ui.ValueRow("太晶属性", Names.TypeName((int)tera.TeraType), async () =>
			{
				var items = Enumerable.Range(0, 18)
					.Select(t => new PickerItem(t, Names.TypeName(t)))
					.ToList();
				await PickAsync("选择太晶属性", items, id => tera.SetTeraType((byte)id));
			}));
		}

		var ribbons = RibbonRows();
		if (ribbons.Count > 0)
		{
			any = true;
			_content.Add(Ui.Label("缎带 / 标记", 16, bold: true));
			foreach (var row in ribbons)
				_content.Add(row);
		}

		if (!any)
			_content.Add(Ui.Label("这个世代没有体貌相关字段。", 14, color: Ui.Sub));
	}

	/// <summary>Manual ribbon toggles via interfaces (avoids reflection under iOS trimming).</summary>
	private List<Border> RibbonRows()
	{
		var rows = new List<Border>();
		void Add(string label, Func<bool> get, Action<bool> set)
			=> rows.Add(SwitchRow(label, get(), set));

		if (_pk is IRibbonSetCommon6 r6)
		{
			Add("卡洛斯冠军缎带", () => r6.RibbonChampionKalos, v => r6.RibbonChampionKalos = v);
			Add("丰缘冠军缎带", () => r6.RibbonChampionG6Hoenn, v => r6.RibbonChampionG6Hoenn = v);
			Add("最佳好友缎带", () => r6.RibbonBestFriends, v => r6.RibbonBestFriends = v);
			Add("训练缎带", () => r6.RibbonTraining, v => r6.RibbonTraining = v);
			Add("对战高手缎带", () => r6.RibbonBattlerSkillful, v => r6.RibbonBattlerSkillful = v);
			Add("对战专家缎带", () => r6.RibbonBattlerExpert, v => r6.RibbonBattlerExpert = v);
			Add("华丽大赛明星缎带", () => r6.RibbonContestStar, v => r6.RibbonContestStar = v);
			Add("帅气大师缎带", () => r6.RibbonMasterCoolness, v => r6.RibbonMasterCoolness = v);
			Add("美丽大师缎带", () => r6.RibbonMasterBeauty, v => r6.RibbonMasterBeauty = v);
			Add("可爱大师缎带", () => r6.RibbonMasterCuteness, v => r6.RibbonMasterCuteness = v);
			Add("聪明大师缎带", () => r6.RibbonMasterCleverness, v => r6.RibbonMasterCleverness = v);
			Add("强壮大师缎带", () => r6.RibbonMasterToughness, v => r6.RibbonMasterToughness = v);
		}
		if (_pk is IRibbonSetCommon7 r7)
		{
			Add("阿罗拉冠军缎带", () => r7.RibbonChampionAlola, v => r7.RibbonChampionAlola = v);
			Add("皇家对战缎带", () => r7.RibbonBattleRoyale, v => r7.RibbonBattleRoyale = v);
			Add("对战树高手缎带", () => r7.RibbonBattleTreeGreat, v => r7.RibbonBattleTreeGreat = v);
			Add("对战树大师缎带", () => r7.RibbonBattleTreeMaster, v => r7.RibbonBattleTreeMaster = v);
		}
		if (_pk is IRibbonSetCommon8 r8)
		{
			Add("伽勒尔冠军缎带", () => r8.RibbonChampionGalar, v => r8.RibbonChampionGalar = v);
			Add("对战塔高手缎带", () => r8.RibbonTowerMaster, v => r8.RibbonTowerMaster = v);
			Add("大师级缎带", () => r8.RibbonMasterRank, v => r8.RibbonMasterRank = v);
		}
		if (_pk is IRibbonSetMark8 m8)
		{
			Add("午餐之证", () => m8.RibbonMarkLunchtime, v => m8.RibbonMarkLunchtime = v);
			Add("困倦之证", () => m8.RibbonMarkSleepyTime, v => m8.RibbonMarkSleepyTime = v);
			Add("黄昏之证", () => m8.RibbonMarkDusk, v => m8.RibbonMarkDusk = v);
			Add("拂晓之证", () => m8.RibbonMarkDawn, v => m8.RibbonMarkDawn = v);
			Add("阴云之证", () => m8.RibbonMarkCloudy, v => m8.RibbonMarkCloudy = v);
			Add("雨天之证", () => m8.RibbonMarkRainy, v => m8.RibbonMarkRainy = v);
			Add("暴风雨之证", () => m8.RibbonMarkStormy, v => m8.RibbonMarkStormy = v);
			Add("下雪之证", () => m8.RibbonMarkSnowy, v => m8.RibbonMarkSnowy = v);
			Add("暴雪之证", () => m8.RibbonMarkBlizzard, v => m8.RibbonMarkBlizzard = v);
			Add("干旱之证", () => m8.RibbonMarkDry, v => m8.RibbonMarkDry = v);
			Add("沙尘之证", () => m8.RibbonMarkSandstorm, v => m8.RibbonMarkSandstorm = v);
			Add("浓雾之证", () => m8.RibbonMarkMisty, v => m8.RibbonMarkMisty = v);
			Add("命运之证", () => m8.RibbonMarkDestiny, v => m8.RibbonMarkDestiny = v);
			Add("钓起之证", () => m8.RibbonMarkFishing, v => m8.RibbonMarkFishing = v);
			Add("咖喱之证", () => m8.RibbonMarkCurry, v => m8.RibbonMarkCurry = v);
			Add("不振之证", () => m8.RibbonMarkUncommon, v => m8.RibbonMarkUncommon = v);
			Add("稀有之证", () => m8.RibbonMarkRare, v => m8.RibbonMarkRare = v);
			Add("粗暴之证", () => m8.RibbonMarkRowdy, v => m8.RibbonMarkRowdy = v);
			Add("恍惚之证", () => m8.RibbonMarkAbsentMinded, v => m8.RibbonMarkAbsentMinded = v);
			Add("紧张之证", () => m8.RibbonMarkJittery, v => m8.RibbonMarkJittery = v);
			Add("兴奋之证", () => m8.RibbonMarkExcited, v => m8.RibbonMarkExcited = v);
			Add("领袖之证", () => m8.RibbonMarkCharismatic, v => m8.RibbonMarkCharismatic = v);
			Add("冷静之证", () => m8.RibbonMarkCalmness, v => m8.RibbonMarkCalmness = v);
			Add("激动之证", () => m8.RibbonMarkIntense, v => m8.RibbonMarkIntense = v);
			Add("发呆之证", () => m8.RibbonMarkZonedOut, v => m8.RibbonMarkZonedOut = v);
			Add("喜悦之证", () => m8.RibbonMarkJoyful, v => m8.RibbonMarkJoyful = v);
			Add("愤怒之证", () => m8.RibbonMarkAngry, v => m8.RibbonMarkAngry = v);
			Add("微笑之证", () => m8.RibbonMarkSmiley, v => m8.RibbonMarkSmiley = v);
			Add("哭泣之证", () => m8.RibbonMarkTeary, v => m8.RibbonMarkTeary = v);
			Add("幸福之证", () => m8.RibbonMarkUpbeat, v => m8.RibbonMarkUpbeat = v);
			Add("不快之证", () => m8.RibbonMarkPeeved, v => m8.RibbonMarkPeeved = v);
			Add("理性之证", () => m8.RibbonMarkIntellectual, v => m8.RibbonMarkIntellectual = v);
			Add("倦怠之证", () => m8.RibbonMarkFerocious, v => m8.RibbonMarkFerocious = v);
			Add("狡猾之证", () => m8.RibbonMarkCrafty, v => m8.RibbonMarkCrafty = v);
			Add("皱眉之证", () => m8.RibbonMarkScowling, v => m8.RibbonMarkScowling = v);
			Add("温柔之证", () => m8.RibbonMarkKindly, v => m8.RibbonMarkKindly = v);
			Add("慌张之证", () => m8.RibbonMarkFlustered, v => m8.RibbonMarkFlustered = v);
			Add("热血之证", () => m8.RibbonMarkPumpedUp, v => m8.RibbonMarkPumpedUp = v);
			Add("无力之证", () => m8.RibbonMarkZeroEnergy, v => m8.RibbonMarkZeroEnergy = v);
			Add("自命不凡之证", () => m8.RibbonMarkPrideful, v => m8.RibbonMarkPrideful = v);
			Add("不安之证", () => m8.RibbonMarkUnsure, v => m8.RibbonMarkUnsure = v);
			Add("谦逊之证", () => m8.RibbonMarkHumble, v => m8.RibbonMarkHumble = v);
			Add("带刺之证", () => m8.RibbonMarkThorny, v => m8.RibbonMarkThorny = v);
			Add("活力之证", () => m8.RibbonMarkVigor, v => m8.RibbonMarkVigor = v);
			Add("低迷之证", () => m8.RibbonMarkSlump, v => m8.RibbonMarkSlump = v);
		}
		if (_pk is IRibbonSetCommon9 r9)
		{
			Add("帕底亚冠军缎带", () => r9.RibbonChampionPaldea, v => r9.RibbonChampionPaldea = v);
			Add("一生一次缎带", () => r9.RibbonOnceInALifetime, v => r9.RibbonOnceInALifetime = v);
			Add("伙伴缎带", () => r9.RibbonPartner, v => r9.RibbonPartner = v);
		}
		return rows;
	}

	// ---- 训练家 ----

	private void BuildTrainer()
	{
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
		_content.Add(NumRow("亲密度", _pk.OriginalTrainerFriendship, 0, 255,
			v => _pk.OriginalTrainerFriendship = (byte)v));
		_content.Add(NumRow("当前亲密度", _pk.CurrentFriendship, 0, 255,
			v => _pk.CurrentFriendship = (byte)v));

		if (_pk is IAffection affection)
		{
			_content.Add(NumRow("好感度（原训练家）", affection.OriginalTrainerAffection, 0, 255,
				v => affection.OriginalTrainerAffection = (byte)v));
			_content.Add(NumRow("好感度（现持有人）", affection.HandlingTrainerAffection, 0, 255,
				v => affection.HandlingTrainerAffection = (byte)v));
		}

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
}
