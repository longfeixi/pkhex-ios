using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>
/// Pokémon editor with pkhex.cn-style tabs:
/// 主界面 / 相遇 / 数值 / 招式 / 体貌 / 训练家.
/// Edits a clone; 取消 discards, save button writes via callback.
/// </summary>
public sealed class EditPage : ContentPage
{
	// Not readonly: 一键自动合法 may swap in a regenerated PKM.
	private PKM _pk;
	private readonly Func<PKM, Task<bool>> _onSave;
	private readonly bool _isParty;
	private readonly VerticalStackLayout _content = new() { Spacing = 10, Padding = new Thickness(16, 8, 16, 16) };
	private readonly HorizontalStackLayout _tabBar = new() { Spacing = 8, Padding = new Thickness(16, 8) };
	private readonly Label _headerName;
	private readonly Label _headerSub;
	private readonly Image _headerSprite;
	private readonly ScrollView _scroll;
	private readonly AbsoluteLayout _overlay;
	private Action? _overlayOnClose;
	private int _tab;
	private int _memoryTab;
	private string? _legalizeNote;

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
		_scroll = new ScrollView { Content = _content };
		root.Add(header, 0, 0);
		root.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _tabBar }, 0, 1);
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
		if (_legalizeNote is not null)
		{
			var note = Ui.Label(_legalizeNote, 13, color: Ui.Sub);
			note.LineBreakMode = LineBreakMode.WordWrap;
			stack.Add(note);
		}
		var recheck = Ui.Button("重新检查", small: true);
		recheck.Clicked += (_, _) => { _legalizeNote = null; Rebuild(); };
		if (issues.Count == 0)
		{
			stack.Add(recheck);
		}
		else
		{
			var buttons = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
				ColumnSpacing = 10,
			};
			var autofix = Ui.Button("一键自动合法", primary: true, small: true);
			autofix.Clicked += async (_, _) => await AutoLegalizeAsync(autofix);
			buttons.Add(recheck, 0, 0);
			buttons.Add(autofix, 1, 0);
			stack.Add(buttons);
		}
		_content.Add(Ui.CardView(stack));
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

		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		grid.Add(slotLabel, 0, 0);
		grid.Add(nameLabel, 1, 0);

		Border card = null!;
		if (!relearn)
		{
			var ppButton = Ui.Button($"PP {GetPP(index)}/{GetMaxPP(index)} ▾", small: true);
			ppButton.IsEnabled = move != 0;
			ppButton.VerticalOptions = LayoutOptions.Center;
			ppButton.Clicked += (_, _) => ShowPPDropdown(index, card);
			grid.Add(ppButton, 2, 0);
		}
		grid.Add(chevron, 3, 0);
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

		if (_pk.Format >= 6)
		{
			_content.Add(Ui.Label("遗传 / 回忆招式", 16, bold: true));
			for (int i = 0; i < 4; i++)
				_content.Add(MoveRow(i, relearn: true));
		}
	}


	// ---- 体貌 ----

	// Context of the opened save (falls back to the PKM's own context).
	// Per-game features key off this + the PKM type; there is no selector.
	private EntityContext SaveContext => SaveSession.Save?.Version.Context ?? _pk.Context;
	private bool InContext(EntityContext context) => SaveContext == context || _pk.Context == context;

	private void BuildCosmetic()
	{
		bool any = false;

		// ---- per-game features (auto-shown, no version selector) ----
		var perGame = new List<Border>();

		// 头目 (PLA / Z-A)
		if (_pk is IAlpha alpha && (InContext(EntityContext.Gen8a) || InContext(EntityContext.Gen9a)))
		{
			perGame.Add(SwitchRow("头目", alpha.IsAlpha, v =>
			{
				alpha.IsAlpha = v;
				// Keep the alpha mark in sync (legality expects them together).
				if (_pk is IRibbonSetMark9 mark9)
					mark9.RibbonMarkAlpha = v;
			}));
		}

		// 太晶属性 (SV)
		if (_pk is ITeraType tera && InContext(EntityContext.Gen9))
		{
			string teraLabel = (int)tera.TeraType == TeraTypeUtil.Stellar
				? "星晶"
				: Names.TypeName((int)tera.TeraType);
			perGame.Add(Ui.ValueRow("太晶属性", teraLabel, async () =>
			{
				var items = Enumerable.Range(0, 18)
					.Select(t => new PickerItem(t, Names.TypeName(t)))
					.Append(new PickerItem(TeraTypeUtil.Stellar, "星晶"))
					.ToList();
				await PickAsync("选择太晶属性", items, id => tera.SetTeraType((byte)id));
			}));
		}

		// 极巨化等级 + 超极巨化 (SwSh only; BDSP/PLA share the interfaces
		// via G8PKM/PA8 but must not show these)
		if (InContext(EntityContext.Gen8))
		{
			if (_pk is IDynamaxLevel dyna)
				perGame.Add(NumRow("极巨化等级 (0–10)", dyna.DynamaxLevel, 0, 10, v => dyna.DynamaxLevel = (byte)v));
			if (_pk is IGigantamax gmax)
				perGame.Add(SwitchRow("超极巨化", gmax.CanGigantamax, v => gmax.CanGigantamax = v));
		}

		// 华丽大赛 (BDSP)
		if (_pk is IContestStats contest && InContext(EntityContext.Gen8b))
		{
			perGame.Add(NumRow("华丽大赛 · 帅气", contest.ContestCool, 0, 255, v => contest.ContestCool = (byte)v));
			perGame.Add(NumRow("华丽大赛 · 美丽", contest.ContestBeauty, 0, 255, v => contest.ContestBeauty = (byte)v));
			perGame.Add(NumRow("华丽大赛 · 可爱", contest.ContestCute, 0, 255, v => contest.ContestCute = (byte)v));
			perGame.Add(NumRow("华丽大赛 · 聪明", contest.ContestSmart, 0, 255, v => contest.ContestSmart = (byte)v));
			perGame.Add(NumRow("华丽大赛 · 强壮", contest.ContestTough, 0, 255, v => contest.ContestTough = (byte)v));
			perGame.Add(NumRow("华丽大赛 · 光泽", contest.ContestSheen, 0, 255, v => contest.ContestSheen = (byte)v));
		}

		if (perGame.Count > 0)
		{
			any = true;
			_content.Add(Ui.Label("本作专属", 16, bold: true));
			foreach (var row in perGame)
				_content.Add(row);
		}

		// Z-A 甜甜圈 / 时装 are save-level data (SAV9ZA), not PKM fields.
		if (SaveSession.Save is SAV9ZA za)
		{
			any = true;
			BuildZAFeatures(za);
		}

		// ---- 证章 (marks dropdown, multi-select overlay) ----
		var marks = MarkEntries();
		if (marks.Count > 0)
		{
			any = true;
			_content.Add(MarksRow(marks));
		}

		// ---- HOME 追踪码 ----
		if (_pk is IHomeTrack home)
		{
			any = true;
			_content.Add(HomeTrackerRow(home));
		}

		// ---- 训练家回忆 ----
		if (_pk is ITrainerMemories memories)
		{
			any = true;
			BuildMemories(memories);
		}

		if (_pk is IScaledSize scaled)
		{
			any = true;
			_content.Add(NumRow("身高标量 (0–255)", scaled.HeightScalar, 0, 255, v => scaled.HeightScalar = (byte)v));
			_content.Add(NumRow("体重标量 (0–255)", scaled.WeightScalar, 0, 255, v => scaled.WeightScalar = (byte)v));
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

	// ---- Z-A save-level: 甜甜圈 / 时装 ----

	private void BuildZAFeatures(SAV9ZA za)
	{
		_content.Add(Ui.Label("Z-A 甜甜圈 / 时装（存档级，立即生效）", 16, bold: true));

		int donutCount = 0;
		try
		{
			for (int i = 0; i < DonutPocket9a.MaxCount; i++)
			{
				if (za.Donuts.GetDonut(i).MillisecondsSince1970 != 0)
					donutCount++;
			}
		}
		catch { }
		_content.Add(Ui.Row("甜甜圈数量", Ui.Label($"{donutCount} / {DonutPocket9a.MaxCount}", 15)));

		var donutButtons = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		async Task ConfirmDonuts(string title, string message, Action action)
		{
			if (!await DisplayAlert(title, message, "确定", "取消"))
				return;
			try
			{
				action();
				SaveSession.Edited = true;
				Rebuild();
			}
			catch (Exception ex)
			{
				await DisplayAlert("操作失败", ex.Message, "好");
			}
		}
		var shinyDonuts = Ui.Button("填满闪光甜甜圈", small: true);
		shinyDonuts.Clicked += async (_, _) => await ConfirmDonuts("填满闪光甜甜圈",
			"将甜甜圈口袋全部填为闪光模板（覆盖现有甜甜圈）。这是存档级修改，点「取消」编辑也不会撤销。",
			() => za.Donuts.SetAllAsShinyTemplate());
		var randomDonuts = Ui.Button("随机 Lv3 甜甜圈", small: true);
		randomDonuts.Clicked += async (_, _) => await ConfirmDonuts("随机 Lv3 甜甜圈",
			"将甜甜圈口袋全部填为随机 Lv3 口味（覆盖现有甜甜圈）。这是存档级修改，点「取消」编辑也不会撤销。",
			() => za.Donuts.SetAllRandomLv3());
		var clearDonuts = Ui.Button("清空甜甜圈", small: true);
		clearDonuts.Clicked += async (_, _) => await ConfirmDonuts("清空甜甜圈",
			"清空全部甜甜圈。这是存档级修改，点「取消」编辑也不会撤销。",
			() =>
			{
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
					za.Donuts.GetDonut(i).Clear();
			});
		donutButtons.Add(shinyDonuts, 0, 0);
		donutButtons.Add(randomDonuts, 1, 0);
		donutButtons.Add(clearDonuts, 2, 0);
		_content.Add(donutButtons);

		string fashionSummary;
		try
		{
			var fashion = za.PlayerFashion;
			fashionSummary = $"上衣 {fashion.UpperBody:X16}"[..11] + $"… · 下装 {fashion.LowerBody:X16}"[..11] + "…";
		}
		catch { fashionSummary = "（无法读取）"; }
		var fashionRight = new HorizontalStackLayout { Spacing = 8 };
		var fashionLabel = Ui.Label(fashionSummary, 13, color: Ui.Sub);
		fashionLabel.VerticalTextAlignment = TextAlignment.Center;
		fashionRight.Add(fashionLabel);
		var resetFashion = Ui.Button("重置时装", small: true);
		resetFashion.Clicked += async (_, _) =>
		{
			if (!await DisplayAlert("重置时装",
				"将主角时装重置为默认搭配。这是存档级修改，点「取消」编辑也不会撤销。", "确定", "取消"))
				return;
			try
			{
				za.PlayerFashion.Reset();
				SaveSession.Edited = true;
				Rebuild();
			}
			catch (Exception ex)
			{
				await DisplayAlert("操作失败", ex.Message, "好");
			}
		};
		fashionRight.Add(resetFashion);
		_content.Add(Ui.Row("时装", fashionRight));
	}

	// ---- 证章 ----

	private sealed record MarkEntry(string Label, Func<bool> Get, Action<bool> Set);

	/// <summary>All marks this PKM type can carry (Gen8 + Gen9 mark sets).</summary>
	private List<MarkEntry> MarkEntries()
	{
		var marks = new List<MarkEntry>();
		void Add(string label, Func<bool> get, Action<bool> set)
			=> marks.Add(new MarkEntry(label, get, set));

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
		if (_pk is IRibbonSetMark9 m9)
		{
			Add("巨大之证", () => m9.RibbonMarkJumbo, v => m9.RibbonMarkJumbo = v);
			Add("微小之证", () => m9.RibbonMarkMini, v => m9.RibbonMarkMini = v);
			Add("寻宝之证", () => m9.RibbonMarkItemfinder, v => m9.RibbonMarkItemfinder = v);
			Add("搭档之证", () => m9.RibbonMarkPartner, v => m9.RibbonMarkPartner = v);
			Add("美食之证", () => m9.RibbonMarkGourmand, v => m9.RibbonMarkGourmand = v);
			Add("头目之证", () => m9.RibbonMarkAlpha, v => m9.RibbonMarkAlpha = v);
			Add("最强之证", () => m9.RibbonMarkMightiest, v => m9.RibbonMarkMightiest = v);
			Add("霸主之证", () => m9.RibbonMarkTitan, v => m9.RibbonMarkTitan = v);
		}
		return marks;
	}

	/// <summary>Single 证章 dropdown row: 已选 N 个 + floating ✓ checklist.</summary>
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
			var list = new VerticalStackLayout { Spacing = 0 };
			foreach (var mark in marks)
			{
				var captured = mark;
				var check = Ui.Label(captured.Get() ? "✓" : "", 16, bold: true);
				check.TextColor = Ui.Green;
				check.WidthRequest = 28;
				check.HorizontalTextAlignment = TextAlignment.Center;
				check.VerticalTextAlignment = TextAlignment.Center;
				var label = Ui.Label(captured.Label, 15, bold: captured.Get());
				label.VerticalTextAlignment = TextAlignment.Center;
				var itemRow = new HorizontalStackLayout
				{
					Spacing = 4,
					Padding = new Thickness(6, 9),
				};
				itemRow.Add(check);
				itemRow.Add(label);
				var itemTap = new TapGestureRecognizer();
				itemTap.Tapped += (_, _) =>
				{
					bool now = !captured.Get();
					captured.Set(now);
					check.Text = now ? "✓" : "";
					label.FontAttributes = now ? FontAttributes.Bold : FontAttributes.None;
					RefreshCount();
					Ui.Haptic();
				};
				itemRow.GestureRecognizers.Add(itemTap);
				list.Add(itemRow);
			}
			var header = Ui.Label($"证章（点选切换，共 {marks.Count} 个）", 15, bold: true);
			var done = Ui.Button("完成", primary: true, small: true);
			done.Clicked += (_, _) => HideOverlay();
			var panelStack = new VerticalStackLayout { Spacing = 8 };
			panelStack.Add(header);
			panelStack.Add(new ScrollView { Content = list, HeightRequest = 330 });
			panelStack.Add(done);
			var panel = Ui.CardView(panelStack, 12);

			double pageWidth = Width > 0 ? Width : 390;
			double width = pageWidth - 32;
			var (x, y) = AnchorBelow(row, width, 430);
			// Rebuild on close so the 缎带/标记 toggles below reflect the picks.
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
		var clear = Ui.Button("清除", small: true);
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
